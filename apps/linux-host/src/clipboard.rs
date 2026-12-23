//! Clipboard transport, independent of the video engine.
use rustls::{ServerConnection, StreamOwned};
use std::{
    fs,
    io::{self, Read, Write},
    net::{Shutdown, TcpStream},
    path::Path,
    process::{Command, Stdio},
    thread::{self, JoinHandle},
    time::Duration,
};

const MAX_BYTES: usize = 16 * 1024 * 1024;
const MAX_PIXELS: u64 = 40_000_000;
const MIME_TEXT: &str = "text/plain;charset=utf-8";
const MIME_PNG: &str = "image/png";

#[derive(Clone, Debug, PartialEq, Eq)]
struct Item {
    kind: u8,
    bytes: Vec<u8>,
}

fn invalid() -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, "invalid clipboard frame")
}

impl Item {
    fn new(kind: u8, bytes: Vec<u8>) -> io::Result<Self> {
        if bytes.is_empty() || bytes.len() > MAX_BYTES {
            return Err(invalid());
        }
        match kind {
            1 if std::str::from_utf8(&bytes).is_ok() && !bytes.contains(&0) => {}
            2 if bytes.len() >= 33 && bytes.starts_with(b"\x89PNG\r\n\x1a\n\0\0\0\x0dIHDR") => {
                let width = u32::from_be_bytes(bytes[16..20].try_into().unwrap());
                let height = u32::from_be_bytes(bytes[20..24].try_into().unwrap());
                if width == 0 || height == 0 || u64::from(width) * u64::from(height) > MAX_PIXELS {
                    return Err(invalid());
                }
            }
            _ => return Err(invalid()),
        }
        Ok(Self { kind, bytes })
    }

    fn mime(&self) -> &'static str {
        if self.kind == 1 {
            MIME_TEXT
        } else {
            MIME_PNG
        }
    }
}

fn read_frame(stream: &mut impl Read) -> io::Result<Option<Item>> {
    let mut header = [0; 5];
    stream.read_exact(&mut header)?;
    let size = u32::from_be_bytes(header[1..].try_into().unwrap()) as usize;
    match (header[0], size) {
        (0, 0) => Ok(None),
        (kind @ (1 | 2), 1..=MAX_BYTES) => {
            let mut bytes = vec![0; size];
            stream.read_exact(&mut bytes)?;
            Item::new(kind, bytes).map(Some)
        }
        _ => Err(invalid()),
    }
}

fn write_frame(stream: &mut impl Write, item: Option<&Item>) -> io::Result<()> {
    match item {
        Some(item) => {
            stream.write_all(&[item.kind])?;
            stream.write_all(&(item.bytes.len() as u32).to_be_bytes())?;
            stream.write_all(&item.bytes)?;
        }
        None => stream.write_all(&[0; 5])?,
    }
    stream.flush()
}

fn read_selection() -> io::Result<Option<Item>> {
    let types = Command::new("/usr/bin/timeout")
        .args(["2s", "/usr/bin/wl-paste", "--list-types"])
        .stderr(Stdio::null())
        .output()?;
    if !types.status.success() {
        return Ok(None);
    }
    let types = String::from_utf8_lossy(&types.stdout);
    // wl-copy --sensitive and password managers can advertise this hint.
    if types
        .lines()
        .any(|mime| mime.to_ascii_lowercase().contains("passwordmanagerhint"))
    {
        return Ok(None);
    }
    let offer = |mime: &str| types.lines().any(|line| line == mime);
    if offer("text/uri-list") || offer("x-special/gnome-copied-files") {
        return Ok(None);
    }
    let (kind, mime) = if offer(MIME_PNG) {
        (2, MIME_PNG)
    } else if offer(MIME_TEXT) {
        (1, MIME_TEXT)
    } else if offer("text/plain") {
        (1, "text/plain")
    } else if offer("UTF8_STRING") {
        (1, "UTF8_STRING")
    } else {
        return Ok(None);
    };
    let mut child = Command::new("/usr/bin/timeout")
        .args(["3s", "/usr/bin/wl-paste", "--no-newline", "--type", mime])
        .stdout(Stdio::piped())
        .stderr(Stdio::null())
        .spawn()?;
    let mut bytes = Vec::new();
    let result = child
        .stdout
        .take()
        .unwrap()
        .take((MAX_BYTES + 1) as u64)
        .read_to_end(&mut bytes);
    if result.is_err() || bytes.len() > MAX_BYTES {
        let _ = child.kill();
    }
    let status = child.wait()?;
    result?;
    if !status.success() {
        return Ok(None);
    }
    Ok(Item::new(kind, bytes).ok())
}

fn apply_selection(item: &Item) -> io::Result<()> {
    let mut child = Command::new("/usr/bin/timeout")
        .args(["3s", "/usr/bin/wl-copy", "--type", item.mime()])
        .stdin(Stdio::piped())
        .stdout(Stdio::null())
        .stderr(Stdio::null())
        .spawn()?;
    let result = child.stdin.take().unwrap().write_all(&item.bytes);
    let status = child.wait()?;
    result?;
    if !status.success() {
        return Err(io::Error::other("clipboard unavailable"));
    }
    Ok(())
}

/// The peer sends one frame per round. A concurrent Windows change takes
/// precedence. Comparing the applied bytes with the next local selection
/// prevents an echo and leaves unsupported selections untouched.
fn synchronize(stream: &mut (impl Read + Write)) -> io::Result<()> {
    if !crate::power::desktop_unlocked() {
        return Ok(());
    }
    let mut previous = read_selection()?;
    // The initial empty response is a readiness barrier; neither old clipboard
    // is sent automatically when the link opens.
    if read_frame(stream)?.is_some() {
        return Err(invalid());
    }
    write_frame(stream, None)?;
    loop {
        let received = read_frame(stream)?;
        if !crate::power::desktop_unlocked() {
            return Ok(());
        }
        let current = read_selection()?;
        if let Some(item) = received {
            if !crate::power::desktop_unlocked() {
                return Ok(());
            }
            if current.as_ref() != Some(&item) {
                apply_selection(&item)?;
            }
            previous = Some(item);
            write_frame(stream, None)?;
        } else {
            let outgoing = if previous != current {
                current.as_ref()
            } else {
                None
            };
            if !crate::power::desktop_unlocked() {
                return Ok(());
            }
            write_frame(stream, outgoing)?;
            previous = current;
        }
    }
}

pub struct Session {
    socket: TcpStream,
    worker: Option<JoinHandle<()>>,
}

impl Session {
    pub fn start(connection: ServerConnection, socket: TcpStream) -> io::Result<Self> {
        socket.set_read_timeout(Some(Duration::from_secs(10)))?;
        socket.set_write_timeout(Some(Duration::from_secs(10)))?;
        let cancel = socket.try_clone()?;
        let worker = thread::Builder::new()
            .name("clipboard".into())
            .spawn(move || {
                let mut stream = StreamOwned::new(connection, socket);
                let _ = synchronize(&mut stream);
            })?;
        Ok(Self {
            socket: cancel,
            worker: Some(worker),
        })
    }

    pub fn finished(&self) -> bool {
        self.worker.as_ref().is_none_or(JoinHandle::is_finished)
    }
}

impl Drop for Session {
    fn drop(&mut self) {
        let _ = self.socket.shutdown(Shutdown::Both);
        if let Some(worker) = self.worker.take() {
            let _ = worker.join();
        }
    }
}

// Tied to the exact current token hash, so a new pairing can never inherit
// consent granted to a previous credential.
pub fn enabled(directory: &Path, digest: Option<[u8; 32]>) -> bool {
    digest.is_some_and(|digest| {
        fs::read(directory.join("clipboard-enabled")).is_ok_and(|data| data == digest)
    })
}

pub fn enable(directory: &Path, digest: [u8; 32]) -> io::Result<()> {
    use std::os::unix::fs::OpenOptionsExt;
    let mut file = fs::OpenOptions::new()
        .write(true)
        .create(true)
        .truncate(true)
        .mode(0o600)
        .custom_flags(libc::O_NOFOLLOW)
        .open(directory.join("clipboard-enabled"))?;
    file.write_all(&digest)?;
    file.sync_all()
}

pub fn disable(directory: &Path) -> io::Result<()> {
    match fs::remove_file(directory.join("clipboard-enabled")) {
        Err(error) if error.kind() == io::ErrorKind::NotFound => Ok(()),
        result => result,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn frame_round_trip_and_limits() {
        let item = Item::new(1, "Hola 🌎\nsegunda línea\n".as_bytes().to_vec()).unwrap();
        let mut wire = Vec::new();
        write_frame(&mut wire, Some(&item)).unwrap();
        write_frame(&mut wire, None).unwrap();
        let mut reader = wire.as_slice();
        assert_eq!(read_frame(&mut reader).unwrap(), Some(item));
        assert_eq!(read_frame(&mut reader).unwrap(), None);
        for wire in [
            [1, 1, 0, 0, 1],
            [0, 0, 0, 0, 1],
            [3, 0, 0, 0, 1],
            [1, 0, 0, 0, 0],
        ] {
            assert!(read_frame(&mut wire.as_slice()).is_err());
        }
        assert!(Item::new(1, vec![0xff]).is_err());
        assert!(Item::new(1, vec![0]).is_err());
    }

    #[test]
    fn image_header_bounds() {
        let mut png = b"\x89PNG\r\n\x1a\n\0\0\0\x0dIHDR".to_vec();
        png.extend_from_slice(&1920u32.to_be_bytes());
        png.extend_from_slice(&1080u32.to_be_bytes());
        png.extend_from_slice(&[0; 9]);
        assert!(Item::new(2, png.clone()).is_ok());
        png[16..20].copy_from_slice(&u32::MAX.to_be_bytes());
        assert!(Item::new(2, png).is_err());
    }

    #[test]
    fn permission_is_bound_to_current_link() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path();
        assert!(!enabled(path, Some([1; 32])));
        enable(path, [1; 32]).unwrap();
        assert!(enabled(path, Some([1; 32])));
        assert!(!enabled(path, Some([2; 32])));
        assert!(!enabled(path, None));
        disable(path).unwrap();
        assert!(!enabled(path, Some([1; 32])));
    }
}
