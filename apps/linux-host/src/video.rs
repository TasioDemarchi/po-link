use crate::{power::LidLease, STOP};
use rustls::ServerConnection;
use std::io::{self, Read, Write};
use std::net::TcpStream;
use std::os::fd::OwnedFd;
use std::os::unix::net::UnixStream;
use std::path::Path;
use std::process::{Child, Command, Stdio};
use std::sync::{
    atomic::{AtomicBool, Ordering},
    Arc,
};
use std::thread::{self, JoinHandle};
use std::time::{Duration, Instant};

pub struct Engine {
    child: Child,
    pipe: UnixStream,
    interactive: bool,
    lid_lease: Option<LidLease>,
    _watchdog: Option<crate::recovery::Watchdog>,
}

impl Engine {
    pub fn start(binary: &Path, fps: u32, interactive: bool, lid_policy: bool) -> io::Result<Self> {
        if interactive && lid_policy {
            let signature = std::env::var("HYPRLAND_INSTANCE_SIGNATURE")
                .map_err(|_| io::Error::other("missing Hyprland instance"))?;
            let status = Command::new("/usr/bin/python3")
                .args([
                    "-c",
                    include_str!("lid_policy.py"),
                    "check",
                    &signature,
                    "gliff-1",
                    "-",
                ])
                .status()?;
            if !status.success() {
                return Err(io::Error::other("unsupported lid binding"));
            }
        }
        let (pipe, child_pipe) = UnixStream::pair()?;
        pipe.set_nonblocking(true)?;
        let input = OwnedFd::from(child_pipe.try_clone()?);
        let output = OwnedFd::from(child_pipe);
        let lid_lease = (interactive && lid_policy)
            .then(LidLease::acquire)
            .transpose()?;
        let watchdog = if interactive {
            Some(crate::recovery::Watchdog::start(
                lid_lease.as_ref().map(LidLease::directory),
            )?)
        } else {
            None
        };
        let mut command = Command::new(binary);
        if let Some(watchdog) = &watchdog {
            watchdog.protect_engine(&mut command);
        }
        command
            .env_remove("PO_LINK_LID_LEASE_DIR")
            .env_remove("PO_LINK_LID_SCRIPT");
        if let Some(lease) = &lid_lease {
            command
                .arg("--lid-continuity")
                .env("PO_LINK_LID_LEASE_DIR", lease.directory())
                .env("PO_LINK_LID_SCRIPT", include_str!("lid_policy.py"));
        }
        if interactive {
            command
                .arg("--continuity")
                .env("PO_LINK_WORKSPACE_SCRIPT", include_str!("workspaces.py"));
        }
        let child = command
            .args([
                "--stdio",
                "--headless",
                if interactive {
                    "--interactive"
                } else {
                    "--video-only"
                },
                "--video",
                "gpu",
                "--capture",
                "dmabuf",
                "--max-fps",
                &fps.to_string(),
            ])
            .stdin(Stdio::from(input))
            .stdout(Stdio::from(output))
            .stderr(Stdio::inherit())
            .spawn()?;
        Ok(Self {
            child,
            pipe,
            interactive,
            lid_lease,
            _watchdog: watchdog,
        })
    }

    pub fn serve(mut self, mut tls: ServerConnection, mut socket: TcpStream) -> Session {
        let cancel = Arc::new(AtomicBool::new(false));
        let stop = cancel.clone();
        let worker = thread::spawn(move || {
            let result = socket
                .set_nonblocking(true)
                .and_then(|()| relay(&mut tls, &mut socket, &mut self.pipe, &stop));
            if let Some(lease) = &mut self.lid_lease {
                lease.release();
            }
            if let Err(error) = result {
                eprintln!("video connection ended: {:?}", error.kind());
            }
        });
        Session {
            cancel,
            worker: Some(worker),
        }
    }
}

impl Drop for Engine {
    fn drop(&mut self) {
        if let Some(lease) = &mut self.lid_lease {
            lease.release();
        }
        let _ = self.pipe.shutdown(std::net::Shutdown::Both);
        // Closing the protocol channel gives Gliff a chance to remove its output.
        let deadline = Instant::now() + Duration::from_secs(if self.interactive { 45 } else { 2 });
        loop {
            if self.child.try_wait().ok().flatten().is_some() {
                return;
            }
            if Instant::now() >= deadline {
                break;
            }
            thread::sleep(Duration::from_millis(20));
        }
        unsafe {
            libc::kill(self.child.id() as libc::pid_t, libc::SIGTERM);
        }
        let deadline = Instant::now() + Duration::from_secs(2);
        while Instant::now() < deadline {
            if self.child.try_wait().ok().flatten().is_some() {
                return;
            }
            thread::sleep(Duration::from_millis(20));
        }
        let _ = self.child.kill();
        let _ = self.child.wait();
    }
}

pub struct Session {
    cancel: Arc<AtomicBool>,
    worker: Option<JoinHandle<()>>,
}
impl Session {
    pub fn finished(&self) -> bool {
        self.worker
            .as_ref()
            .is_none_or(|worker| worker.is_finished())
    }
}
impl Drop for Session {
    fn drop(&mut self) {
        self.cancel.store(true, Ordering::Relaxed);
        if let Some(worker) = self.worker.take() {
            let _ = worker.join();
        }
    }
}

fn would_block(error: &io::Error) -> bool {
    matches!(
        error.kind(),
        io::ErrorKind::WouldBlock | io::ErrorKind::Interrupted
    )
}

// Only the worker owns TLS. Bounded buffers propagate backpressure in both
// directions, and cancellation never depends on a peer reading or writing.
fn relay(
    tls: &mut ServerConnection,
    net: &mut TcpStream,
    engine: &mut UnixStream,
    cancel: &AtomicBool,
) -> io::Result<()> {
    tls.set_buffer_limit(Some(256 * 1024));
    net.set_nodelay(true)?;
    // TCP keepalive covers idle peers (including a paused viewport); USER_TIMEOUT
    // bounds retransmissions when the network silently discards outstanding data.
    use std::os::fd::AsRawFd;
    for (level, option, value) in [
        (libc::SOL_SOCKET, libc::SO_KEEPALIVE, 1),
        (libc::IPPROTO_TCP, libc::TCP_KEEPIDLE, 5),
        (libc::IPPROTO_TCP, libc::TCP_KEEPINTVL, 2),
        (libc::IPPROTO_TCP, libc::TCP_KEEPCNT, 3),
        (libc::IPPROTO_TCP, libc::TCP_USER_TIMEOUT, 12_000),
    ] {
        let result = unsafe {
            libc::setsockopt(
                net.as_raw_fd(),
                level,
                option,
                (&value as *const libc::c_int).cast(),
                std::mem::size_of_val(&value) as libc::socklen_t,
            )
        };
        if result != 0 {
            return Err(io::Error::last_os_error());
        }
    }
    let mut inbound = [0; 64 * 1024];
    let mut input = 0..0;
    let mut outgoing = [0; 64 * 1024];
    let mut output = 0..0;
    while !cancel.load(Ordering::Relaxed) && !STOP.load(Ordering::Relaxed) {
        let mut progress = false;
        if input.is_empty() {
            match tls.reader().read(&mut inbound) {
                Ok(0) => return Ok(()),
                Ok(n) => {
                    input = 0..n;
                    progress = true;
                }
                Err(error) if would_block(&error) => {}
                Err(error) => return Err(error),
            }
        }
        if !input.is_empty() {
            match engine.write(&inbound[input.clone()]) {
                Ok(0) => return Ok(()),
                Ok(n) => {
                    input.start += n;
                    progress = true;
                }
                Err(error) if would_block(&error) => {}
                Err(error) => return Err(error),
            }
        }
        if input.is_empty() && tls.wants_read() {
            match tls.read_tls(net) {
                Ok(0) => return Ok(()),
                Ok(_) => {
                    tls.process_new_packets().map_err(io::Error::other)?;
                    progress = true;
                }
                Err(error) if would_block(&error) => {}
                Err(error) => return Err(error),
            }
        }
        if output.is_empty() && !tls.wants_write() {
            match engine.read(&mut outgoing) {
                Ok(0) => return Ok(()),
                Ok(n) => {
                    output = 0..n;
                    progress = true;
                }
                Err(error) if would_block(&error) => {}
                Err(error) => return Err(error),
            }
        }
        if !output.is_empty() {
            match tls.writer().write(&outgoing[output.clone()]) {
                Ok(n) => {
                    output.start += n;
                    progress |= n != 0;
                }
                Err(error) if would_block(&error) => {}
                Err(error) => return Err(error),
            }
        }
        if tls.wants_write() {
            match tls.write_tls(net) {
                Ok(n) => progress |= n != 0,
                Err(error) if would_block(&error) => {}
                Err(error) => return Err(error),
            }
        }
        if !progress {
            thread::sleep(Duration::from_millis(1));
        }
    }
    Ok(())
}
