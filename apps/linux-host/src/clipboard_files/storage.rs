use super::{invalid, FileInfo, MAX_FILES, MAX_TOTAL};
use ring::rand::{SecureRandom, SystemRandom};
use std::{
    collections::HashSet,
    ffi::CString,
    fs::{self, DirBuilder, File, Metadata, OpenOptions},
    io,
    os::unix::{
        ffi::OsStrExt,
        fs::{DirBuilderExt, MetadataExt, OpenOptionsExt},
        io::{AsRawFd, FromRawFd},
    },
    path::{Component, Path, PathBuf},
    time::{Duration, SystemTime},
};

const CACHE_BYTES: u64 = 2 * MAX_TOTAL;
const CACHE_BATCHES: usize = 128;
const CACHE_FILES: usize = 1000;
const RETENTION: Duration = Duration::from_secs(24 * 60 * 60);

pub(super) fn random_id() -> io::Result<String> {
    let mut value = [0u8; 16];
    SystemRandom::new()
        .fill(&mut value)
        .map_err(|_| io::Error::other("random identifier unavailable"))?;
    Ok(value.iter().map(|b| format!("{b:02x}")).collect())
}

pub(super) fn valid_id(id: &str) -> bool {
    id.len() == 32
        && id
            .bytes()
            .all(|b| b.is_ascii_hexdigit() && !b.is_ascii_uppercase())
}

fn portable_name(name: &str) -> bool {
    if name.is_empty()
        || name.len() > 255
        || name.encode_utf16().count() > 255
        || name.ends_with(['.', ' '])
        || name
            .chars()
            .any(|c| c.is_control() || "<>:\"/\\|?*".contains(c))
    {
        return false;
    }
    let stem = name
        .split('.')
        .next()
        .unwrap_or_default()
        .trim_end_matches(' ')
        .to_uppercase();
    if matches!(
        stem.as_str(),
        "CON" | "PRN" | "AUX" | "NUL" | "CONIN$" | "CONOUT$"
    ) {
        return false;
    }
    !["COM", "LPT"].iter().any(|prefix| {
        stem.strip_prefix(prefix).is_some_and(|suffix| {
            matches!(
                suffix,
                "1" | "2" | "3" | "4" | "5" | "6" | "7" | "8" | "9" | "¹" | "²" | "³"
            )
        })
    })
}

pub(super) fn validate_manifest(files: &[FileInfo]) -> io::Result<u64> {
    if files.is_empty() || files.len() > MAX_FILES {
        return Err(invalid("invalid file count"));
    }
    let mut names = HashSet::new();
    let mut total = 0u64;
    for file in files {
        if !portable_name(&file.name) || !names.insert(file.name.to_uppercase()) {
            return Err(invalid("invalid or conflicting file name"));
        }
        total = total
            .checked_add(file.size)
            .filter(|n| *n <= MAX_TOTAL)
            .ok_or_else(|| invalid("file transfer exceeds limit"))?;
    }
    Ok(total)
}

fn percent_decode(uri: &str) -> io::Result<PathBuf> {
    let path = uri
        .strip_prefix("file://")
        .ok_or_else(|| invalid("nonlocal file URI"))?;
    let path = path.strip_prefix("localhost").unwrap_or(path);
    if !path.starts_with('/') || path.starts_with("//") || path.contains(['?', '#']) {
        return Err(invalid("invalid local file URI"));
    }
    let mut decoded = Vec::with_capacity(path.len());
    let mut bytes = path.bytes();
    while let Some(b) = bytes.next() {
        if b == b'%' {
            let high = bytes
                .next()
                .and_then(|x| (x as char).to_digit(16))
                .ok_or_else(|| invalid("invalid file URI escape"))?;
            let low = bytes
                .next()
                .and_then(|x| (x as char).to_digit(16))
                .ok_or_else(|| invalid("invalid file URI escape"))?;
            let value = (high * 16 + low) as u8;
            if value == 0 || value == b'/' {
                return Err(invalid("invalid file URI escape"));
            }
            decoded.push(value);
        } else {
            if b == 0 || b.is_ascii_control() {
                return Err(invalid("invalid file URI"));
            }
            decoded.push(b);
        }
    }
    let decoded = String::from_utf8(decoded).map_err(|_| invalid("file path is not UTF-8"))?;
    if decoded.split('/').any(|part| matches!(part, "." | "..")) {
        return Err(invalid("invalid file URI component"));
    }
    let path = PathBuf::from(decoded);
    if !path.is_absolute() || path.file_name().is_none() {
        return Err(invalid("invalid file path"));
    }
    Ok(path)
}

/// GNOME's explicit copy/cut marker takes precedence over the alternate URI list.
pub(super) fn parse_selection(bytes: &[u8], gnome: bool) -> io::Result<Option<Vec<PathBuf>>> {
    let value = std::str::from_utf8(bytes).map_err(|_| invalid("invalid file selection"))?;
    let mut lines = value.lines();
    if gnome {
        match lines.next() {
            Some("copy") => {}
            Some("cut") => return Ok(None),
            _ => return Err(invalid("invalid copy marker")),
        }
    }
    let mut paths = Vec::new();
    for line in lines.filter(|line| !line.is_empty() && !line.starts_with('#')) {
        if paths.len() == MAX_FILES {
            return Err(invalid("too many files"));
        }
        paths.push(percent_decode(line)?);
    }
    if paths.is_empty() {
        return Ok(None);
    }
    Ok(Some(paths))
}

pub(super) fn clipboard_payload(paths: &[PathBuf]) -> Vec<u8> {
    let mut result = String::from("copy\n");
    for path in paths {
        result.push_str("file://");
        for b in path.as_os_str().as_bytes() {
            if b.is_ascii_alphanumeric() || b"/-._~".contains(b) {
                result.push(*b as char);
            } else {
                result.push_str(&format!("%{b:02X}"));
            }
        }
        result.push('\n');
    }
    result.into_bytes()
}

/// Linux openat2 rejects symlinks at every path component. O_PATH verifies
/// the object without opening a device or FIFO for reading.
fn open_regular(path: &Path) -> io::Result<File> {
    if !path.is_absolute()
        || path
            .components()
            .any(|part| matches!(part, Component::ParentDir | Component::CurDir))
    {
        return Err(invalid("invalid source path"));
    }
    let path =
        CString::new(path.as_os_str().as_bytes()).map_err(|_| invalid("invalid source path"))?;
    let mut how: libc::open_how = unsafe { std::mem::zeroed() };
    how.flags = (libc::O_PATH | libc::O_CLOEXEC | libc::O_NOFOLLOW) as u64;
    how.resolve = libc::RESOLVE_NO_SYMLINKS | libc::RESOLVE_NO_MAGICLINKS;
    // SAFETY: path and how are valid for the syscall, returned fd is owned.
    let fd = unsafe {
        libc::syscall(
            libc::SYS_openat2,
            libc::AT_FDCWD,
            path.as_ptr(),
            &how,
            std::mem::size_of_val(&how),
        )
    };
    if fd < 0 {
        return Err(io::Error::last_os_error());
    }
    let pinned = unsafe { File::from_raw_fd(fd as i32) };
    let metadata = pinned.metadata()?;
    if !metadata.is_file() {
        return Err(invalid("source is not a regular file"));
    }
    // Open the verified descriptor rather than opening an untrusted path a
    // second time. In particular a device or FIFO is never opened for reading.
    let file = OpenOptions::new()
        .read(true)
        .custom_flags(libc::O_NONBLOCK)
        .open(format!("/proc/self/fd/{}", pinned.as_raw_fd()))?;
    if !unchanged(&metadata, &file.metadata()?) {
        return Err(invalid("source file changed"));
    }
    Ok(file)
}

fn unchanged(before: &Metadata, after: &Metadata) -> bool {
    before.dev() == after.dev()
        && before.ino() == after.ino()
        && before.len() == after.len()
        && before.mtime() == after.mtime()
        && before.mtime_nsec() == after.mtime_nsec()
        && before.ctime() == after.ctime()
        && before.ctime_nsec() == after.ctime_nsec()
}

pub(super) struct Source {
    pub file: File,
    pub info: FileInfo,
    path: PathBuf,
    metadata: Metadata,
}

impl Source {
    pub fn open(path: PathBuf) -> io::Result<Self> {
        let name = path
            .file_name()
            .and_then(|name| name.to_str())
            .ok_or_else(|| invalid("invalid source name"))?
            .to_owned();
        if !portable_name(&name) {
            return Err(invalid("invalid source name"));
        }
        let file = open_regular(&path)?;
        let metadata = file.metadata()?;
        let info = FileInfo {
            name,
            size: metadata.len(),
        };
        Ok(Self {
            file,
            info,
            path,
            metadata,
        })
    }

    pub fn verify(&self) -> io::Result<()> {
        if !unchanged(&self.metadata, &self.file.metadata()?)
            || !unchanged(&self.metadata, &open_regular(&self.path)?.metadata()?)
        {
            return Err(invalid("source file changed"));
        }
        Ok(())
    }
}

fn private_directory(path: &Path) -> io::Result<()> {
    let meta = fs::symlink_metadata(path)?;
    if !meta.is_dir() || meta.uid() != unsafe { libc::geteuid() } || meta.mode() & 0o077 != 0 {
        return Err(io::Error::new(
            io::ErrorKind::PermissionDenied,
            "private file cache required",
        ));
    }
    Ok(())
}

fn directory(path: &Path) -> io::Result<()> {
    match DirBuilder::new().mode(0o700).create(path) {
        Ok(()) => {}
        Err(error) if error.kind() == io::ErrorKind::AlreadyExists => {}
        Err(error) => return Err(error),
    }
    private_directory(path)
}

pub(super) struct Cache {
    root: PathBuf,
}

impl Cache {
    pub fn open(root: PathBuf) -> io::Result<Self> {
        directory(&root)?;
        let cache = Self { root };
        cache.recover_partials()?;
        Ok(cache)
    }

    pub fn existing(root: PathBuf) -> io::Result<Self> {
        private_directory(&root)?;
        Ok(Self { root })
    }

    pub fn recover_partials(&self) -> io::Result<()> {
        for entry in fs::read_dir(&self.root)? {
            let entry = entry?;
            if entry
                .file_name()
                .to_str()
                .and_then(|s| s.strip_prefix("partial-"))
                .is_some_and(valid_id)
            {
                private_directory(&entry.path())?;
                fs::remove_dir_all(entry.path())?;
            }
        }
        Ok(())
    }

    pub fn touch(&self, paths: &[PathBuf]) {
        for directory in paths
            .iter()
            .filter_map(|path| path.parent())
            .collect::<HashSet<_>>()
        {
            if directory.parent() == Some(self.root.as_path())
                && directory
                    .file_name()
                    .and_then(|name| name.to_str())
                    .and_then(|name| name.strip_prefix("ready-"))
                    .is_some_and(valid_id)
                && private_directory(directory).is_ok()
            {
                let _ = File::open(directory).and_then(|file| file.set_modified(SystemTime::now()));
            }
        }
    }

    /// Preserve the directory referenced by the current clipboard and refresh its
    /// retention timestamp. Unknown/sensitive selection means no ready eviction.
    pub fn maintain(&self, active: Option<&[PathBuf]>) -> io::Result<()> {
        let Some(active) = active else {
            return Ok(());
        };
        for entry in fs::read_dir(&self.root)? {
            let entry = entry?;
            if !entry
                .file_name()
                .to_str()
                .and_then(|s| s.strip_prefix("ready-"))
                .is_some_and(valid_id)
            {
                continue;
            }
            let path = entry.path();
            private_directory(&path)?;
            if active
                .iter()
                .any(|item| item.parent() == Some(path.as_path()))
            {
                File::open(&path)?.set_modified(SystemTime::now())?;
            } else if entry
                .metadata()?
                .modified()?
                .elapsed()
                .is_ok_and(|age| age >= RETENTION)
            {
                fs::remove_dir_all(path)?;
            }
        }
        Ok(())
    }

    fn reserve(&self, bytes: u64, count: usize) -> io::Result<()> {
        let mut used = 0u64;
        let mut batches = 0usize;
        let mut files = 0usize;
        for entry in fs::read_dir(&self.root)? {
            let entry = entry?;
            if !entry.file_name().to_str().is_some_and(|s| {
                s.strip_prefix("ready-")
                    .or_else(|| s.strip_prefix("partial-"))
                    .is_some_and(valid_id)
            }) {
                continue;
            }
            private_directory(&entry.path())?;
            batches += 1;
            for file in fs::read_dir(entry.path())? {
                files += 1;
                let metadata = fs::symlink_metadata(file?.path())?;
                if !metadata.is_file() {
                    return Err(invalid("unexpected cache entry"));
                }
                used = used.saturating_add(metadata.len());
            }
        }
        let root = File::open(&self.root)?;
        let mut stat: libc::statvfs = unsafe { std::mem::zeroed() };
        if unsafe { libc::fstatvfs(root.as_raw_fd(), &mut stat) } != 0 {
            return Err(io::Error::last_os_error());
        }
        let available = (stat.f_bavail as u128) * (stat.f_frsize as u128);
        if used.saturating_add(bytes) > CACHE_BYTES
            || available < u128::from(bytes)
            || batches >= CACHE_BATCHES
            || files.saturating_add(count) > CACHE_FILES
            || (stat.f_files != 0 && (stat.f_favail as u128) < (count as u128 + 1))
        {
            return Err(io::Error::new(
                io::ErrorKind::StorageFull,
                "file cache capacity exceeded",
            ));
        }
        Ok(())
    }

    pub fn stage(&self, bytes: u64, count: usize) -> io::Result<Batch> {
        self.reserve(bytes, count)?;
        let id = random_id()?;
        let path = self.root.join(format!("partial-{id}"));
        DirBuilder::new().mode(0o700).create(&path)?;
        Ok(Batch {
            path,
            ready: self.root.join(format!("ready-{id}")),
            keep: false,
        })
    }
}

pub(super) struct Batch {
    path: PathBuf,
    ready: PathBuf,
    keep: bool,
}

impl Batch {
    pub fn create(&self, name: &str) -> io::Result<File> {
        if !portable_name(name) {
            return Err(invalid("invalid file name"));
        }
        OpenOptions::new()
            .write(true)
            .create_new(true)
            .mode(0o600)
            .custom_flags(libc::O_NOFOLLOW)
            .open(self.path.join(name))
    }

    pub fn finish(&mut self, files: &[FileInfo]) -> io::Result<Vec<PathBuf>> {
        File::open(&self.path)?.sync_all()?;
        // Both names contain a random local ID and the cache is private. No
        // remote ID or path is ever used as a filesystem destination.
        if self.ready.exists() {
            return Err(invalid("cache identifier collision"));
        }
        fs::rename(&self.path, &self.ready)?;
        self.path = self.ready.clone();
        File::open(&self.path)?.set_modified(SystemTime::now())?;
        File::open(self.path.parent().unwrap())?.sync_all()?;
        Ok(files
            .iter()
            .map(|file| self.path.join(&file.name))
            .collect())
    }

    pub fn preserve(&mut self) {
        self.keep = true;
    }
}

impl Drop for Batch {
    fn drop(&mut self) {
        if !self.keep {
            let _ = fs::remove_dir_all(&self.path);
        }
    }
}
