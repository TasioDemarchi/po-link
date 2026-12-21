use std::fs::{self, File, OpenOptions};
use std::io;
use std::os::fd::AsRawFd;
use std::os::unix::fs::DirBuilderExt;
use std::os::unix::process::CommandExt;
use std::path::PathBuf;
use std::process::Command;
use std::time::{Duration, Instant};

const UNIT: &str = "po-link-recovery";
const WORKSPACES: &str = include_str!("workspaces.py");
const LID: &str = include_str!("lid_policy.py");

fn signature() -> io::Result<String> {
    std::env::var("HYPRLAND_INSTANCE_SIGNATURE")
        .map_err(|_| io::Error::other("missing Hyprland instance"))
}

pub fn watchdog_pending() -> io::Result<bool> {
    if signature().is_err() {
        return Ok(false);
    }
    let output = Command::new("/usr/bin/systemctl")
        .args(["--user", "show", "--property=ActiveState", "--value", UNIT])
        .output()?;
    if !output.status.success() {
        return Err(io::Error::other("cannot inspect recovery watchdog"));
    }
    Ok(!matches!(
        String::from_utf8_lossy(&output.stdout).trim(),
        "inactive" | "failed"
    ))
}

pub fn wait_for_watchdog() -> io::Result<()> {
    let deadline = Instant::now() + Duration::from_secs(60);
    while watchdog_pending()? {
        if Instant::now() >= deadline {
            return Err(io::Error::other("independent recovery still pending"));
        }
        std::thread::sleep(Duration::from_millis(100));
    }
    Ok(())
}

pub fn host_lock(enabled: bool) -> io::Result<Option<File>> {
    if signature().is_err() || !enabled {
        return Ok(None);
    }
    let runtime = std::env::var_os("XDG_RUNTIME_DIR")
        .ok_or_else(|| io::Error::other("missing XDG_RUNTIME_DIR"))?;
    let lock = OpenOptions::new()
        .read(true)
        .write(true)
        .create(true)
        .truncate(false)
        .open(PathBuf::from(runtime).join("po-link-video-host.lock"))?;
    lock.try_lock()?;
    Ok(Some(lock))
}

pub fn recover_pending() -> io::Result<()> {
    let Ok(signature) = signature() else {
        return Ok(());
    };
    let status = Command::new("/usr/bin/python3")
        .env("PO_LINK_WORKSPACE_SCRIPT", WORKSPACES)
        .env("PO_LINK_LID_SCRIPT", LID)
        .args(["-c", include_str!("recovery.py"), &signature, "startup"])
        .status()?;
    if status.success() {
        Ok(())
    } else {
        Err(io::Error::other("workspace recovery pending"))
    }
}

pub struct Watchdog {
    lease: File,
}

impl Watchdog {
    pub fn start(lid: Option<&std::path::Path>) -> io::Result<Self> {
        let signature = signature()?;
        let runtime = std::env::var_os("XDG_RUNTIME_DIR")
            .ok_or_else(|| io::Error::other("missing XDG_RUNTIME_DIR"))?;
        let folder = PathBuf::from(runtime).join(format!(
            "po-link-recovery-{}-{}",
            std::process::id(),
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .map_err(io::Error::other)?
                .as_nanos()
        ));
        fs::DirBuilder::new().mode(0o700).create(&folder)?;
        let result = (|| {
            let lease = OpenOptions::new()
                .read(true)
                .write(true)
                .create_new(true)
                .open(folder.join("transport.lock"))?;
            lease.try_lock()?;
            if let Some(lid) = lid {
                fs::write(folder.join("lid"), lid.as_os_str().as_encoded_bytes())?;
            }
            let mut command = Command::new("/usr/bin/systemd-run");
            command
                .args([
                    "--user",
                    "--quiet",
                    "--collect",
                    "--unit",
                    UNIT,
                    "--property=Restart=on-failure",
                    "--property=RestartSec=3s",
                    "--property=StartLimitIntervalSec=0",
                    "--property=UMask=0077",
                ])
                .arg(format!("--setenv=PO_LINK_WORKSPACE_SCRIPT={WORKSPACES}"))
                .arg(format!("--setenv=PO_LINK_LID_SCRIPT={LID}"))
                .arg(format!(
                    "--setenv=XDG_RUNTIME_DIR={}",
                    folder.parent().unwrap().display()
                ));
            for name in ["XDG_CONFIG_HOME", "XDG_STATE_HOME"] {
                if let Ok(value) = std::env::var(name) {
                    command.arg(format!("--setenv={name}={value}"));
                }
            }
            let status = command
                .args([
                    "/usr/bin/python3",
                    "-c",
                    include_str!("recovery.py"),
                    &signature,
                ])
                .arg(&folder)
                .status()?;
            if !status.success() {
                return Err(io::Error::other("independent watchdog unavailable"));
            }
            Ok(lease)
        })();
        let lease = match result {
            Ok(lease) => lease,
            Err(error) => {
                let _ = fs::remove_dir_all(&folder);
                return Err(error);
            }
        };
        let deadline = Instant::now() + Duration::from_secs(2);
        while !folder.join("ready").exists() {
            if Instant::now() >= deadline {
                return Err(io::Error::other("independent watchdog not ready"));
            }
            std::thread::sleep(Duration::from_millis(50));
        }
        Ok(Self { lease })
    }

    pub fn protect_engine(&self, command: &mut Command) {
        let fd = self.lease.as_raw_fd();
        let parent = std::process::id() as libc::pid_t;
        // SAFETY: only async-signal-safe syscalls run between fork and exec.
        unsafe {
            command.pre_exec(move || {
                if libc::prctl(libc::PR_SET_PDEATHSIG, libc::SIGKILL) != 0
                    || libc::getppid() != parent
                    || libc::fcntl(fd, libc::F_SETFD, 0) < 0
                {
                    return Err(io::Error::last_os_error());
                }
                Ok(())
            });
        }
    }
}
