//! File clipboard channel. Only the authenticated, separately opted-in peer
//! can negotiate it; text/PNG retain their existing framing and worker.
mod storage;

use crate::clipboard::{
    wayland::{Selection, FILE_MARKER_PREFIX},
    PUBLISH_LOCK,
};
use ring::digest::{Context, SHA256};
use rustls::{ServerConnection, StreamOwned};
use serde::{Deserialize, Serialize};
use std::{
    fs,
    io::{self, Read, Write},
    net::{Shutdown, TcpStream},
    path::{Path, PathBuf},
    sync::{
        atomic::{AtomicBool, Ordering},
        Arc, Mutex,
    },
    thread::{self, JoinHandle},
    time::{Duration, Instant},
};
use storage::{Batch, Cache, Source};

const MAX_FILES: usize = 100;
const MAX_TOTAL: u64 = 1024 * 1024 * 1024;
const BLOCK: usize = 256 * 1024;
const MAX_CONTROL: usize = 64 * 1024;
const MAX_SELECTION: usize = 512 * 1024;
const GNOME: &str = "x-special/gnome-copied-files";
const URI_LIST: &str = "text/uri-list";
const RATE: u64 = 8 * 1024 * 1024;

fn invalid(message: &'static str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, message)
}
fn cancelled() -> io::Error {
    io::Error::new(io::ErrorKind::Interrupted, "file transfer cancelled")
}

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(deny_unknown_fields)]
struct FileInfo {
    name: String,
    size: u64,
}

#[derive(Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(tag = "type", rename_all = "snake_case", deny_unknown_fields)]
enum Message {
    Hello {},
    Ready {},
    Poll {},
    Idle {},
    Offer { id: String, files: Vec<FileInfo> },
    Accept {},
    Reject { reason: RejectReason },
    Continue {},
    FileEnd { sha256: String },
    Finish {},
    Complete {},
}

#[derive(Clone, Copy, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "snake_case")]
enum RejectReason {
    InvalidManifest,
    Capacity,
    Unavailable,
}

struct Wire<S> {
    stream: S,
    reset: fn(&mut S),
}

impl<S: Read + Write> Wire<S> {
    fn send(&mut self, kind: u8, bytes: &[u8]) -> io::Result<()> {
        (self.reset)(&mut self.stream);
        let length = u32::try_from(bytes.len()).map_err(|_| invalid("invalid frame length"))?;
        self.stream.write_all(&[kind])?;
        self.stream.write_all(&length.to_be_bytes())?;
        self.stream.write_all(bytes)?;
        self.stream.flush()
    }

    fn receive(&mut self, kind: u8, maximum: usize, exact: Option<usize>) -> io::Result<Vec<u8>> {
        (self.reset)(&mut self.stream);
        let mut head = [0u8; 5];
        self.stream.read_exact(&mut head)?;
        let length = u32::from_be_bytes(head[1..].try_into().unwrap()) as usize;
        if head[0] != kind
            || length == 0
            || length > maximum
            || exact.is_some_and(|size| size != length)
        {
            return Err(invalid("invalid file frame"));
        }
        let mut data = vec![0u8; length];
        self.stream.read_exact(&mut data)?;
        Ok(data)
    }

    fn message(&mut self, message: &Message) -> io::Result<()> {
        let bytes =
            serde_json::to_vec(message).map_err(|_| invalid("invalid file control frame"))?;
        if bytes.len() > MAX_CONTROL {
            return Err(invalid("file manifest too large"));
        }
        self.send(1, &bytes)
    }

    fn next(&mut self) -> io::Result<Message> {
        serde_json::from_slice(&self.receive(1, MAX_CONTROL, None)?)
            .map_err(|_| invalid("invalid file control frame"))
    }

    fn expect(&mut self, expected: Message) -> io::Result<()> {
        if self.next()? != expected {
            return Err(invalid("unexpected file control message"));
        }
        Ok(())
    }
}

#[derive(Clone, Copy, Debug, Serialize)]
pub struct Status {
    pub state: &'static str,
    pub transferred: u64,
    pub total: u64,
}

impl Status {
    pub fn idle() -> Self {
        Self {
            state: "idle",
            transferred: 0,
            total: 0,
        }
    }
}

type Progress = Arc<Mutex<Status>>;

fn report(progress: &Progress, state: &'static str, transferred: u64, total: u64) {
    *progress.lock().unwrap() = Status {
        state,
        transferred,
        total,
    };
}

struct Pace {
    next: Instant,
}
impl Pace {
    fn new() -> Self {
        Self {
            next: Instant::now(),
        }
    }
    fn advance(
        &mut self,
        count: usize,
        check: &mut impl FnMut() -> io::Result<()>,
    ) -> io::Result<()> {
        let duration = Duration::from_secs_f64(count as f64 / RATE as f64);
        self.next = self.next.max(Instant::now()) + duration;
        while let Some(delay) = self.next.checked_duration_since(Instant::now()) {
            if delay.is_zero() {
                break;
            }
            check()?;
            thread::sleep(delay.min(Duration::from_millis(50)));
        }
        Ok(())
    }
}

fn hash_text(hash: ring::digest::Digest) -> String {
    hash.as_ref().iter().map(|b| format!("{b:02x}")).collect()
}

fn send_batch<S: Read + Write>(
    wire: &mut Wire<S>,
    sources: &mut [Source],
    total: u64,
    progress: &Progress,
    mut check: impl FnMut() -> io::Result<()>,
) -> io::Result<()> {
    let mut transferred = 0;
    let mut pace = Pace::new();
    let mut buffer = vec![0u8; BLOCK];
    report(progress, "sending", 0, total);
    for source in sources.iter_mut() {
        check()?;
        source.verify()?;
        let mut hash = Context::new(&SHA256);
        let mut remaining = source.info.size;
        while remaining > 0 {
            check()?;
            let count = remaining.min(BLOCK as u64) as usize;
            source.verify()?;
            source.file.read_exact(&mut buffer[..count])?;
            source.verify()?;
            hash.update(&buffer[..count]);
            check()?;
            wire.send(2, &buffer[..count])?;
            wire.expect(Message::Continue {})?;
            remaining -= count as u64;
            transferred += count as u64;
            report(progress, "sending", transferred, total);
            pace.advance(count, &mut check)?;
        }
        source.verify()?;
        check()?;
        wire.message(&Message::FileEnd {
            sha256: hash_text(hash.finish()),
        })?;
        wire.expect(Message::Continue {})?;
    }
    for source in sources {
        source.verify()?;
    }
    check()?;
    wire.message(&Message::Finish {})?;
    wire.expect(Message::Complete {})?;
    report(progress, "sent", total, total);
    Ok(())
}

fn receive_batch<S: Read + Write>(
    wire: &mut Wire<S>,
    batch: &Batch,
    files: &[FileInfo],
    total: u64,
    progress: &Progress,
    mut check: impl FnMut() -> io::Result<()>,
) -> io::Result<()> {
    let mut transferred = 0;
    let mut pace = Pace::new();
    report(progress, "receiving", 0, total);
    for info in files {
        check()?;
        let mut file = batch.create(&info.name)?;
        let mut hash = Context::new(&SHA256);
        let mut remaining = info.size;
        while remaining > 0 {
            let count = remaining.min(BLOCK as u64) as usize;
            let data = wire.receive(2, BLOCK, Some(count))?;
            check()?;
            file.write_all(&data)?;
            hash.update(&data);
            remaining -= count as u64;
            transferred += count as u64;
            report(progress, "receiving", transferred, total);
            pace.advance(count, &mut check)?;
            check()?;
            wire.message(&Message::Continue {})?;
        }
        wire.expect(Message::FileEnd {
            sha256: hash_text(hash.finish()),
        })?;
        file.sync_all()?;
        check()?;
        wire.message(&Message::Continue {})?;
    }
    wire.expect(Message::Finish {})?;
    check()
}

#[derive(Clone)]
enum FileSelection {
    Other,
    Private,
    Invalid,
    Paths(Vec<PathBuf>),
    Applied(Vec<PathBuf>),
}
impl FileSelection {
    fn cache_paths(&self) -> Option<&[PathBuf]> {
        match self {
            Self::Other => Some(&[]),
            Self::Paths(paths) | Self::Applied(paths) => Some(paths),
            Self::Private | Self::Invalid => None,
        }
    }
}

fn capture(selection: &mut Selection) -> io::Result<FileSelection> {
    let types = selection.types()?;
    if types
        .iter()
        .any(|mime| mime.to_ascii_lowercase().contains("passwordmanagerhint"))
    {
        return Ok(FileSelection::Private);
    }
    // A KDE cut marker isn't supported by this adapter. Never downgrade such a
    // selection to a plain URI list or to text.
    if types
        .iter()
        .any(|mime| mime == "application/x-kde-cutselection")
    {
        return Ok(FileSelection::Invalid);
    }
    let mime = [GNOME, URI_LIST]
        .into_iter()
        .find(|mime| types.iter().any(|offered| offered == mime));
    let Some(mime) = mime else {
        return Ok(
            if types
                .iter()
                .any(|mime| mime == "application/vnd.portal.filetransfer")
            {
                FileSelection::Invalid
            } else {
                FileSelection::Other
            },
        );
    };
    let data = selection.read(mime, MAX_SELECTION)?;
    if data.len() > MAX_SELECTION {
        return Ok(FileSelection::Invalid);
    }
    Ok(match storage::parse_selection(&data, mime == GNOME) {
        Ok(Some(paths))
            if types
                .iter()
                .any(|mime| mime.starts_with(FILE_MARKER_PREFIX)) =>
        {
            FileSelection::Applied(paths)
        }
        Ok(Some(paths)) => FileSelection::Paths(paths),
        Ok(None) => FileSelection::Invalid,
        Err(_) => FileSelection::Invalid,
    })
}

struct Desktop {
    selection: Arc<Mutex<Selection>>,
    generation: u64,
    current: FileSelection,
    cancelled: Arc<AtomicBool>,
    owned_paths: Vec<PathBuf>,
    unlocked: fn() -> bool,
}

impl Desktop {
    fn open(cancelled: Arc<AtomicBool>) -> io::Result<Self> {
        Self::open_at(None, cancelled, crate::power::desktop_unlocked)
    }
    fn open_at(
        socket: Option<&Path>,
        cancelled: Arc<AtomicBool>,
        unlocked: fn() -> bool,
    ) -> io::Result<Self> {
        Ok(Self {
            selection: Arc::new(Mutex::new(Selection::open(socket)?)),
            generation: 0,
            current: FileSelection::Other,
            cancelled,
            owned_paths: Vec::new(),
            unlocked,
        })
    }
    fn access(&self) -> io::Result<()> {
        if self.cancelled.load(Ordering::Acquire)
            || crate::STOP.load(Ordering::Relaxed)
            || !(self.unlocked)()
            || self.cancelled.load(Ordering::Acquire)
            || crate::STOP.load(Ordering::Relaxed)
        {
            return Err(cancelled());
        }
        Ok(())
    }
    fn snapshot(&mut self) -> io::Result<u64> {
        self.access()?;
        let mut selection = self.selection.lock().unwrap();
        let generation = selection.refresh()?;
        if self.generation != generation {
            self.current = capture(&mut selection)?;
            self.generation = generation;
        }
        Ok(generation)
    }
    fn check(&mut self, generation: u64) -> io::Result<()> {
        self.access()?;
        if self.selection.lock().unwrap().refresh()? != generation {
            return Err(cancelled());
        }
        Ok(())
    }
    fn publish(
        &mut self,
        generation: u64,
        paths: &[PathBuf],
        committed: impl FnOnce(),
    ) -> io::Result<()> {
        let _guard = PUBLISH_LOCK.lock().unwrap();
        self.access()?;
        let gnome = storage::clipboard_payload(paths);
        let mut uris = Vec::new();
        for byte in &gnome[b"copy\n".len()..] {
            if *byte == b'\n' {
                uris.push(b'\r');
            }
            uris.push(*byte);
        }
        let marker = format!("{FILE_MARKER_PREFIX}{}", storage::random_id()?);
        let cancelled = self.cancelled.clone();
        let owned_paths = &mut self.owned_paths;
        let unlocked = self.unlocked;
        self.selection.lock().unwrap().publish_files(
            generation,
            marker,
            gnome,
            uris,
            (
                || unlocked(),
                || !cancelled.load(Ordering::Acquire) && !crate::STOP.load(Ordering::Relaxed),
            ),
            || {
                *owned_paths = paths.to_vec();
                committed();
            },
        )
    }
}

fn synchronize<S: Read + Write>(
    wire: &mut Wire<S>,
    cache: &Cache,
    progress: &Progress,
    desktop: &mut Desktop,
) -> io::Result<()> {
    desktop.access()?;
    wire.expect(Message::Hello {})?;
    let mut previous = desktop.snapshot()?;
    cache.maintain(desktop.current.cache_paths())?;
    let mut last_maintenance = Instant::now();
    wire.message(&Message::Ready {})?;
    report(progress, "idle", 0, 0);
    loop {
        let message = wire.next()?;
        let old = desktop.generation;
        let old_paths = desktop.current.cache_paths().map(<[PathBuf]>::to_vec);
        let current = desktop.snapshot()?;
        if current != old {
            if let Some(paths) = old_paths {
                cache.touch(&paths);
            }
        }
        if last_maintenance.elapsed() >= Duration::from_secs(60) || current != previous {
            cache.maintain(desktop.current.cache_paths())?;
            last_maintenance = Instant::now();
        }
        match message {
            Message::Poll {} => {
                if current == previous {
                    wire.message(&Message::Idle {})?;
                    continue;
                }
                previous = current;
                let FileSelection::Paths(paths) = desktop.current.clone() else {
                    if matches!(desktop.current, FileSelection::Invalid) {
                        report(progress, "invalid_selection", 0, 0);
                    }
                    wire.message(&Message::Idle {})?;
                    continue;
                };
                desktop.access()?;
                let sources = paths
                    .into_iter()
                    .map(Source::open)
                    .collect::<io::Result<Vec<_>>>();
                let Ok(mut sources) = sources else {
                    report(progress, "invalid_selection", 0, 0);
                    wire.message(&Message::Idle {})?;
                    continue;
                };
                let files: Vec<_> = sources.iter().map(|source| source.info.clone()).collect();
                let Ok(total) = storage::validate_manifest(&files) else {
                    report(progress, "invalid_selection", 0, 0);
                    wire.message(&Message::Idle {})?;
                    continue;
                };
                desktop.check(current)?;
                wire.message(&Message::Offer {
                    id: storage::random_id()?,
                    files,
                })?;
                match wire.next()? {
                    Message::Accept {} => send_batch(wire, &mut sources, total, progress, || {
                        desktop.check(current)
                    })?,
                    Message::Reject { reason } => report(
                        progress,
                        if reason == RejectReason::Capacity {
                            "capacity"
                        } else {
                            "rejected"
                        },
                        0,
                        total,
                    ),
                    _ => return Err(invalid("invalid offer response")),
                }
            }
            Message::Offer { id, files } => {
                if !storage::valid_id(&id) || storage::validate_manifest(&files).is_err() {
                    wire.message(&Message::Reject {
                        reason: RejectReason::InvalidManifest,
                    })?;
                    continue;
                }
                let total = storage::validate_manifest(&files)?;
                let mut batch = match cache.stage(total, files.len()) {
                    Ok(batch) => batch,
                    Err(error) => {
                        let reason = if error.kind() == io::ErrorKind::StorageFull {
                            RejectReason::Capacity
                        } else {
                            RejectReason::Unavailable
                        };
                        report(
                            progress,
                            if reason == RejectReason::Capacity {
                                "capacity"
                            } else {
                                "error"
                            },
                            0,
                            total,
                        );
                        wire.message(&Message::Reject { reason })?;
                        continue;
                    }
                };
                desktop.check(current)?;
                wire.message(&Message::Accept {})?;
                receive_batch(wire, &batch, &files, total, progress, || {
                    desktop.check(current)
                })?;
                let paths = batch.finish(&files)?;
                desktop.check(current)?;
                // Keep verified bytes once the Wayland commit is issued, even if
                // its acknowledgement is subsequently lost.
                desktop.publish(current, &paths, || batch.preserve())?;
                let applied = desktop.snapshot()?;
                previous = if matches!(&desktop.current, FileSelection::Applied(value) if value == &paths)
                {
                    applied
                } else {
                    current
                };
                wire.message(&Message::Complete {})?;
                report(progress, "ready", total, total);
            }
            _ => return Err(invalid("invalid clipboard file round")),
        }
    }
}

// Bound each entire frame, including rustls' internal socket reads and writes.
struct TimedSocket {
    stream: TcpStream,
    deadline: Instant,
    cancelled: Arc<AtomicBool>,
    selection: Option<Arc<Mutex<Selection>>>,
}
impl TimedSocket {
    fn service_clipboard(&self) -> io::Result<()> {
        if let Some(selection) = &self.selection {
            selection.lock().unwrap().service_pending()?;
        }
        Ok(())
    }
    fn check(&self) -> io::Result<()> {
        if self.cancelled.load(Ordering::Acquire) || crate::STOP.load(Ordering::Relaxed) {
            return Err(io::Error::new(
                io::ErrorKind::ConnectionAborted,
                "file channel cancelled",
            ));
        }
        if Instant::now() >= self.deadline {
            return Err(io::Error::new(
                io::ErrorKind::TimedOut,
                "file frame deadline",
            ));
        }
        Ok(())
    }
}
impl Read for TimedSocket {
    fn read(&mut self, data: &mut [u8]) -> io::Result<usize> {
        loop {
            self.check()?;
            match self.stream.read(data) {
                Err(error)
                    if matches!(
                        error.kind(),
                        io::ErrorKind::WouldBlock
                            | io::ErrorKind::TimedOut
                            | io::ErrorKind::Interrupted
                    ) =>
                {
                    self.service_clipboard()?;
                    continue;
                }
                result => return result,
            }
        }
    }
}
impl Write for TimedSocket {
    fn write(&mut self, data: &[u8]) -> io::Result<usize> {
        loop {
            self.check()?;
            match self.stream.write(data) {
                Err(error)
                    if matches!(
                        error.kind(),
                        io::ErrorKind::WouldBlock
                            | io::ErrorKind::TimedOut
                            | io::ErrorKind::Interrupted
                    ) =>
                {
                    self.service_clipboard()?;
                    continue;
                }
                result => return result,
            }
        }
    }
    fn flush(&mut self) -> io::Result<()> {
        self.check()?;
        self.stream.flush()
    }
}

pub struct Session {
    socket: TcpStream,
    cancelled: Arc<AtomicBool>,
    progress: Progress,
    worker: Option<JoinHandle<()>>,
}
impl Session {
    pub fn start(
        connection: ServerConnection,
        socket: TcpStream,
        cache_root: PathBuf,
    ) -> io::Result<Self> {
        Self::spawn(socket, move |socket, worker_cancel, worker_progress| {
            let mut desktop = Desktop::open(worker_cancel.clone())?;
            let cache = Cache::open(cache_root)?;
            let stream = StreamOwned::new(
                connection,
                TimedSocket {
                    stream: socket,
                    deadline: Instant::now() + Duration::from_secs(10),
                    cancelled: worker_cancel,
                    selection: Some(desktop.selection.clone()),
                },
            );
            let mut wire = Wire {
                stream,
                reset: |stream| stream.sock.deadline = Instant::now() + Duration::from_secs(10),
            };
            let result = synchronize(&mut wire, &cache, &worker_progress, &mut desktop);
            drop(wire);
            let paths = desktop.owned_paths;
            if let Ok(selection) = Arc::try_unwrap(desktop.selection) {
                selection
                    .into_inner()
                    .unwrap()
                    .retain_source(move || cache.touch(&paths));
            }
            result
        })
    }

    fn spawn(
        socket: TcpStream,
        run: impl FnOnce(TcpStream, Arc<AtomicBool>, Progress) -> io::Result<()> + Send + 'static,
    ) -> io::Result<Self> {
        socket.set_read_timeout(Some(Duration::from_millis(100)))?;
        socket.set_write_timeout(Some(Duration::from_millis(100)))?;
        let cancel_socket = socket.try_clone()?;
        let end_socket = socket.try_clone()?;
        let cancelled = Arc::new(AtomicBool::new(false));
        let progress = Arc::new(Mutex::new(Status::idle()));
        let worker_progress = progress.clone();
        let worker_cancel = cancelled.clone();
        let worker = thread::Builder::new()
            .name("clipboard-files".into())
            .spawn(move || {
                let result = run(socket, worker_cancel.clone(), worker_progress.clone());
                // A descriptor remains in Session for local cancellation. Closing
                // only the worker descriptor would leave the peer waiting for its
                // frame timeout before it could remove its partial files.
                let _ = end_socket.shutdown(Shutdown::Both);
                if let Err(error) = result {
                    let state = if worker_cancel.load(Ordering::Acquire)
                        || error.kind() == io::ErrorKind::Interrupted
                    {
                        "cancelled"
                    } else {
                        "error"
                    };
                    let current = *worker_progress.lock().unwrap();
                    report(&worker_progress, state, current.transferred, current.total);
                }
            })?;
        Ok(Self {
            socket: cancel_socket,
            cancelled,
            progress,
            worker: Some(worker),
        })
    }
    #[cfg(test)]
    pub(crate) fn blocked_fixture(socket: TcpStream) -> io::Result<Self> {
        Self::spawn(socket, |stream, cancelled, _| {
            let mut socket = TimedSocket {
                stream,
                deadline: Instant::now() + Duration::from_secs(10),
                cancelled,
                selection: None,
            };
            socket.read_exact(&mut [0u8; 5])
        })
    }

    pub fn finished(&self) -> bool {
        self.worker.as_ref().is_none_or(JoinHandle::is_finished)
    }
    pub fn status(&self) -> Status {
        *self.progress.lock().unwrap()
    }
}
impl Drop for Session {
    fn drop(&mut self) {
        self.cancelled.store(true, Ordering::Release);
        let _ = self.socket.shutdown(Shutdown::Both);
        if let Some(worker) = self.worker.take() {
            let _ = worker.join();
        }
    }
}

/// Periodic cleanup also runs while an opted-in peer is offline. Only read
/// file reference metadata on an unlocked desktop with effective consent.
pub struct Maintenance {
    cancelled: Arc<AtomicBool>,
    worker: Option<JoinHandle<()>>,
}
impl Maintenance {
    pub fn start(root: PathBuf) -> io::Result<Self> {
        let cancelled = Arc::new(AtomicBool::new(false));
        let worker_cancel = cancelled.clone();
        let worker = thread::Builder::new()
            .name("clipboard-file-cache".into())
            .spawn(move || {
                let result = (|| {
                    let cache = Cache::existing(root)?;
                    let mut desktop = Desktop::open(worker_cancel)?;
                    desktop.snapshot()?;
                    desktop.access()?;
                    cache.maintain(desktop.current.cache_paths())
                })();
                // A locked or unavailable desktop means postpone ready eviction.
                let _ = result;
            })?;
        Ok(Self {
            cancelled,
            worker: Some(worker),
        })
    }
    pub fn finished(&self) -> bool {
        self.worker.as_ref().is_none_or(JoinHandle::is_finished)
    }
}
impl Drop for Maintenance {
    fn drop(&mut self) {
        self.cancelled.store(true, Ordering::Release);
        if let Some(worker) = self.worker.take() {
            let _ = worker.join();
        }
    }
}

pub fn recover_cache(root: &Path) -> io::Result<()> {
    match fs::symlink_metadata(root) {
        Ok(_) => Cache::open(root.to_owned()).map(|_| ()),
        Err(error) if error.kind() == io::ErrorKind::NotFound => Ok(()),
        Err(error) => Err(error),
    }
}

#[cfg(test)]
mod tests;
