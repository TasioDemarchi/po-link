//! Own logind's low-level lid switch inhibitor for the lifetime of the host.
use std::ffi::{c_char, c_int, c_void};
use std::fs::{self, File, OpenOptions};
use std::io;
use std::os::fd::{FromRawFd, OwnedFd};
use std::os::unix::fs::DirBuilderExt;
use std::path::{Path, PathBuf};
use std::process::Command;
use std::ptr;
use std::sync::atomic::{AtomicU64, Ordering};

#[link(name = "systemd")]
unsafe extern "C" {
    fn sd_bus_open_system(bus: *mut *mut c_void) -> c_int;
    fn sd_bus_unref(bus: *mut c_void) -> *mut c_void;
    fn sd_bus_set_method_call_timeout(bus: *mut c_void, timeout_usec: u64) -> c_int;
    fn sd_bus_call_method(
        bus: *mut c_void,
        destination: *const c_char,
        path: *const c_char,
        interface: *const c_char,
        member: *const c_char,
        error: *mut c_void,
        reply: *mut *mut c_void,
        types: *const c_char,
        ...
    ) -> c_int;
    fn sd_bus_message_read(message: *mut c_void, types: *const c_char, ...) -> c_int;
    fn sd_bus_message_unref(message: *mut c_void) -> *mut c_void;
}

fn check(result: c_int) -> io::Result<()> {
    if result < 0 {
        Err(io::Error::from_raw_os_error(-result))
    } else {
        Ok(())
    }
}

/// The sole duplicated descriptor is close-on-exec; children cannot extend
/// the inhibition beyond the host's lifetime. No logind config is modified.
pub fn inhibit_lid() -> io::Result<OwnedFd> {
    let mut bus = ptr::null_mut();
    // SAFETY: libsystemd initializes the bus/message pointers on success.
    // The D-Bus signature matches the four C strings and returned UNIX fd.
    unsafe {
        check(sd_bus_open_system(&mut bus))?;
        let result = (|| {
            check(sd_bus_set_method_call_timeout(bus, 5_000_000))?;
            let mut reply = ptr::null_mut();
            check(sd_bus_call_method(
                bus,
                c"org.freedesktop.login1".as_ptr(),
                c"/org/freedesktop/login1".as_ptr(),
                c"org.freedesktop.login1.Manager".as_ptr(),
                c"Inhibit".as_ptr(),
                ptr::null_mut(),
                &mut reply,
                c"ssss".as_ptr(),
                c"handle-lid-switch".as_ptr(),
                c"po-link".as_ptr(),
                c"Keep the host available when the lid closes".as_ptr(),
                c"block".as_ptr(),
            ))?;
            let result = (|| {
                let mut fd: c_int = -1;
                check(sd_bus_message_read(reply, c"h".as_ptr(), &mut fd))?;
                // sd-bus owns the borrowed descriptor; duplicate before freeing the reply.
                let owned = libc::fcntl(fd, libc::F_DUPFD_CLOEXEC, 0);
                if owned < 0 {
                    return Err(io::Error::last_os_error());
                }
                Ok(OwnedFd::from_raw_fd(owned))
            })();
            sd_bus_message_unref(reply);
            result
        })();
        sd_bus_unref(bus);
        result
    }
}

/// A failed or ambiguous lock query never authorizes an interactive desktop.
pub fn desktop_unlocked() -> bool {
    let Ok(output) = Command::new("/usr/bin/timeout")
        .args(["2s", "/usr/bin/omarchy-shell", "lock", "status"])
        .output()
    else {
        return false;
    };
    output.status.success()
        && serde_json::from_slice::<serde_json::Value>(&output.stdout).is_ok_and(|state| {
            ["locked", "requested", "pending", "sessionLocked", "secure"]
                .iter()
                .all(|key| state[key].as_bool() == Some(false))
        })
}

/// A private per-session lease. The relay relinquishes it before waiting for
/// Gliff to finish; a process death closes it automatically as well.
pub struct LidLease {
    directory: PathBuf,
    lock: Option<File>,
}

impl LidLease {
    pub fn acquire() -> io::Result<Self> {
        static NEXT: AtomicU64 = AtomicU64::new(0);
        let runtime = std::env::var_os("XDG_RUNTIME_DIR")
            .ok_or_else(|| io::Error::other("missing XDG_RUNTIME_DIR"))?;
        let directory = PathBuf::from(runtime).join(format!(
            "po-link-lid-{}-{}",
            std::process::id(),
            NEXT.fetch_add(1, Ordering::Relaxed)
        ));
        fs::DirBuilder::new().mode(0o700).create(&directory)?;
        let mut lease = Self {
            directory,
            lock: None,
        };
        let lock = OpenOptions::new()
            .read(true)
            .write(true)
            .create_new(true)
            .open(lease.directory.join("transport.lock"))?;
        lock.try_lock()?;
        lease.lock = Some(lock);
        Ok(lease)
    }

    pub fn directory(&self) -> &Path {
        &self.directory
    }

    pub fn release(&mut self) {
        self.lock.take();
    }
}

impl Drop for LidLease {
    fn drop(&mut self) {
        self.release();
        let _ = fs::remove_dir_all(&self.directory);
    }
}
