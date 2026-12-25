mod clipboard;
mod clipboard_files;
mod lan;
mod power;
mod protocol;
mod recovery;
mod security;
mod video;

use std::fs;
use std::io::{self, Read, Write};
use std::os::unix::fs::{MetadataExt, PermissionsExt};
use std::os::unix::net::{UnixListener, UnixStream};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::thread;
use std::time::{Duration, Instant};

const IO_TIMEOUT: Duration = Duration::from_millis(100);
const REQUEST_TIMEOUT: Duration = Duration::from_secs(2);
const MAX_REQUEST_BYTES: usize = 4096;
static STOP: AtomicBool = AtomicBool::new(false);

extern "C" fn request_stop(_: libc::c_int) {
    STOP.store(true, Ordering::Relaxed);
}

fn install_signal_handlers() -> io::Result<()> {
    // The handler only sets a lock-free atomic flag. Cleanup runs on the main thread.
    unsafe {
        let mut action: libc::sigaction = std::mem::zeroed();
        action.sa_sigaction = request_stop as *const () as usize;
        libc::sigemptyset(&mut action.sa_mask);
        for signal in [libc::SIGTERM, libc::SIGINT] {
            if libc::sigaction(signal, &action, std::ptr::null_mut()) != 0 {
                return Err(io::Error::last_os_error());
            }
        }
    }
    Ok(())
}

struct Socket {
    listener: UnixListener,
    path: PathBuf,
    _lock: fs::File,
}

impl Socket {
    fn bind(path: PathBuf) -> io::Result<Self> {
        let parent = path.parent().ok_or_else(|| {
            io::Error::new(
                io::ErrorKind::InvalidInput,
                "socket needs a parent directory",
            )
        })?;
        let metadata = fs::symlink_metadata(parent)?;
        // A private runtime directory prevents other users from accessing the socket.
        if !metadata.is_dir()
            || metadata.uid() != unsafe { libc::geteuid() }
            || metadata.mode() & 0o077 != 0
        {
            return Err(io::Error::new(
                io::ErrorKind::PermissionDenied,
                "socket directory must be private and owned by the current user",
            ));
        }

        // The lock survives abrupt process termination; only its owner may
        // remove a stale socket, and never a regular file or live listener.
        let lock = fs::OpenOptions::new()
            .read(true)
            .write(true)
            .create(true)
            .truncate(false)
            .open(path.with_extension("lock"))?;
        lock.try_lock()?;
        if let Ok(metadata) = fs::symlink_metadata(&path) {
            use std::os::unix::fs::FileTypeExt;
            if !metadata.file_type().is_socket()
                || metadata.uid() != unsafe { libc::geteuid() }
                || !UnixStream::connect(&path)
                    .is_err_and(|error| error.kind() == io::ErrorKind::ConnectionRefused)
            {
                return Err(io::Error::new(
                    io::ErrorKind::AddrInUse,
                    "control path already in use",
                ));
            }
            fs::remove_file(&path)?;
        }
        let listener = UnixListener::bind(&path)?;
        let socket = Self {
            listener,
            path,
            _lock: lock,
        };
        fs::set_permissions(&socket.path, fs::Permissions::from_mode(0o600))?;
        socket.listener.set_nonblocking(true)?;
        Ok(socket)
    }
}

impl Drop for Socket {
    fn drop(&mut self) {
        if let Err(error) = fs::remove_file(&self.path) {
            eprintln!("socket cleanup failed: {error}");
        }
    }
}

fn handle_connection(
    stream: UnixStream,
    security: Option<&mut security::Security>,
) -> io::Result<()> {
    stream.set_read_timeout(Some(IO_TIMEOUT))?;
    stream.set_write_timeout(Some(IO_TIMEOUT))?;
    exchange(stream, |data| match security {
        Some(state) => state.local(data),
        None => protocol::handle(data),
    })
}

fn handle_hello(stream: impl Read + Write) -> io::Result<()> {
    exchange(stream, protocol::handle)
}

fn exchange(
    mut stream: impl Read + Write,
    handle: impl FnOnce(&[u8]) -> serde_json::Value,
) -> io::Result<()> {
    let deadline = Instant::now() + REQUEST_TIMEOUT;
    let mut request = Vec::new();
    let mut byte = [0];
    let reply = loop {
        if STOP.load(Ordering::Relaxed) {
            return Ok(());
        }
        if Instant::now() >= deadline {
            break protocol::error("request_timeout");
        }
        match stream.read(&mut byte) {
            Ok(0) => break protocol::error("invalid_request"),
            Ok(_) if byte[0] == b'\n' => break handle(&request),
            Ok(_) if request.len() == MAX_REQUEST_BYTES => {
                break protocol::error("request_too_large");
            }
            Ok(_) => request.push(byte[0]),
            Err(error)
                if matches!(
                    error.kind(),
                    io::ErrorKind::WouldBlock
                        | io::ErrorKind::TimedOut
                        | io::ErrorKind::Interrupted
                ) => {}
            Err(error) => return Err(error),
        }
    };
    stream.write_all(reply.to_string().as_bytes())?;
    stream.write_all(b"\n")
}

fn run(
    path: PathBuf,
    lan_addresses: Option<Vec<lan::LanAddress>>,
    state_dir: Option<PathBuf>,
    inhibit_lid: bool,
) -> io::Result<()> {
    install_signal_handlers()?;
    let lan_address = lan_addresses
        .as_deref()
        .map(|configured| lan::LanAddress::select(configured, &lan::LanAddress::assigned()?))
        .transpose()?;
    // Declare before session state so it survives ordered engine/workspace teardown.
    let lid_inhibitor = inhibit_lid
        .then(power::inhibit_lid)
        .transpose()
        .map_err(|error| {
            io::Error::new(error.kind(), format!("lid inhibitor unavailable: {error}"))
        })?;
    let socket = Socket::bind(path)?;
    let _video_lock = recovery::host_lock(inhibit_lid || state_dir.is_some())?;
    if _video_lock.is_some() {
        recovery::wait_for_watchdog()?;
        recovery::recover_pending()?;
    }
    let discovery_hidden = state_dir
        .as_ref()
        .map(|directory| directory.join("discovery-hidden"));
    let network = lan_address
        .map(|scope| lan::Lan::bind(scope, discovery_hidden))
        .transpose()?;
    let mut security = match (lan_address, state_dir) {
        (Some(scope), Some(directory)) => {
            Some(security::Security::bind(scope, directory, inhibit_lid)?)
        }
        _ => None,
    };
    println!("po-link-host ready (protocol v{})", protocol::VERSION);
    let mut last_network_check = Instant::now();
    while !STOP.load(Ordering::Relaxed) {
        if last_network_check.elapsed() >= Duration::from_secs(1) {
            last_network_check = Instant::now();
            if let Some(scope) = lan_address {
                if !lan::LanAddress::assigned()?.contains(&scope) {
                    // Dropping security tears down the active session before systemd retries.
                    return Err(io::Error::new(
                        io::ErrorKind::AddrNotAvailable,
                        "Active LAN address lost",
                    ));
                }
            }
        }
        if let Some(network) = &network {
            network.poll()?;
        }
        if let Some(security) = &mut security {
            security.poll()?;
        }
        match socket.listener.accept() {
            Ok((stream, _)) => {
                if let Err(error) = handle_connection(stream, security.as_mut()) {
                    eprintln!("local connection failed: {}", error.kind());
                }
            }
            Err(error) if error.kind() == io::ErrorKind::WouldBlock => {
                thread::sleep(IO_TIMEOUT);
            }
            Err(error) if error.kind() == io::ErrorKind::Interrupted => {}
            Err(error) => return Err(error),
        }
    }
    drop(security);
    drop(socket);
    drop(lid_inhibitor);
    println!("po-link-host stopped");
    Ok(())
}

fn run_from_arguments() -> io::Result<()> {
    let mut args = std::env::args_os().skip(1);
    let invalid = || {
        io::Error::new(
        io::ErrorKind::InvalidInput,
            "usage: po-link-host [--inhibit-lid] --socket /absolute/private/directory/control.sock [--lan IPv4/prefix[,IPv4/prefix] [--state-dir /absolute/private/directory]] | --local pair_prepare|pair_status|pair_revoke|pair_enroll|clipboard_status|clipboard_enable|clipboard_disable|clipboard_files_status|clipboard_files_enable|clipboard_files_disable|clipboard_files_cancel",
    )
    };
    let mut flag = args.next().ok_or_else(invalid)?;
    let inhibit_lid = flag == "--inhibit-lid";
    if inhibit_lid {
        flag = args.next().ok_or_else(invalid)?;
    }
    let path = args.next().ok_or_else(invalid)?;
    if flag != "--socket" || !Path::new(&path).is_absolute() {
        return Err(invalid());
    }
    let (network, state_dir) = match args.next() {
        None => (None, None),
        Some(flag) if flag == "--local" => {
            let command = args.next().ok_or_else(invalid)?;
            if inhibit_lid || args.next().is_some() {
                return Err(invalid());
            }
            return security::local_command(
                Path::new(&path),
                command.to_str().ok_or_else(invalid)?,
            );
        }
        Some(flag) if flag == "--lan" => {
            let address = args.next().ok_or_else(invalid)?;
            let scope = lan::LanAddress::parse_list(address.to_str().ok_or_else(invalid)?)?;
            let state = match args.next() {
                None => None,
                Some(flag) if flag == "--state-dir" => {
                    let directory = PathBuf::from(args.next().ok_or_else(invalid)?);
                    if !directory.is_absolute() || args.next().is_some() {
                        return Err(invalid());
                    }
                    Some(directory)
                }
                _ => return Err(invalid()),
            };
            (Some(scope), state)
        }
        _ => return Err(invalid()),
    };
    run(PathBuf::from(path), network, state_dir, inhibit_lid)
}
fn main() -> std::process::ExitCode {
    match run_from_arguments() {
        Ok(()) => std::process::ExitCode::SUCCESS,
        Err(error) => {
            eprintln!("po-link-host: {error}");
            std::process::ExitCode::FAILURE
        }
    }
}
