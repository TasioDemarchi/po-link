use crate::{
    clipboard, clipboard_files, exchange, lan::LanAddress, protocol, video, IO_TIMEOUT, STOP,
};
use ring::{
    digest,
    rand::{SecureRandom, SystemRandom},
};
use rustls::{
    pki_types::{CertificateDer, PrivatePkcs8KeyDer},
    ServerConfig, ServerConnection, StreamOwned,
};
use serde::{Deserialize, Serialize};
use serde_json::{json, Value};
use std::{
    fs::{self, File, OpenOptions},
    io::{self, Read, Write},
    net::{IpAddr, TcpListener, TcpStream},
    os::unix::{
        fs::{MetadataExt, OpenOptionsExt},
        io::AsRawFd,
    },
    path::{Path, PathBuf},
    process::{Child, Command, Stdio},
    sync::{atomic::Ordering, Arc},
    time::{Duration, Instant},
};
use subtle::ConstantTimeEq;

const PORT: u16 = 48127;
const CONSENT_LIFETIME: Duration = Duration::from_secs(120);

fn failure() -> io::Error {
    io::Error::other("secure identity operation failed")
}

fn random<const N: usize>() -> io::Result<[u8; N]> {
    let mut value = [0; N];
    SystemRandom::new()
        .fill(&mut value)
        .map_err(|_| failure())?;
    Ok(value)
}

fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|byte| format!("{byte:02X}")).collect()
}

fn decode<const N: usize>(input: &str) -> Option<[u8; N]> {
    if input.len() != N * 2 || !input.bytes().all(|byte| byte.is_ascii_hexdigit()) {
        return None;
    }
    let mut output = [0; N];
    for (index, byte) in output.iter_mut().enumerate() {
        *byte = u8::from_str_radix(&input[index * 2..index * 2 + 2], 16).ok()?;
    }
    Some(output)
}

fn hash(data: &[u8]) -> [u8; 32] {
    digest::digest(&digest::SHA256, data)
        .as_ref()
        .try_into()
        .expect("SHA-256 length")
}

#[derive(Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
struct Identity {
    certificate: Vec<u8>,
    private_key: Vec<u8>,
    client_digest: Option<[u8; 32]>,
    #[serde(default)]
    enrollment_digest: Option<[u8; 32]>,
}

struct Store {
    directory: PathBuf,
    _lock: File,
}

impl Store {
    fn open(directory: PathBuf) -> io::Result<Self> {
        let meta = fs::symlink_metadata(&directory)?;
        if !meta.is_dir() || meta.uid() != unsafe { libc::geteuid() } || meta.mode() & 0o077 != 0 {
            return Err(io::Error::new(
                io::ErrorKind::PermissionDenied,
                "identity directory must be private and owned by the current user",
            ));
        }
        let lock = OpenOptions::new()
            .read(true)
            .write(true)
            .create(true)
            .truncate(false)
            .mode(0o600)
            .custom_flags(libc::O_NOFOLLOW)
            .open(directory.join("state.lock"))?;
        if unsafe { libc::flock(lock.as_raw_fd(), libc::LOCK_EX | libc::LOCK_NB) } != 0 {
            return Err(io::Error::last_os_error());
        }
        Ok(Self {
            directory,
            _lock: lock,
        })
    }

    fn crypt(operation: &str, data: &[u8]) -> io::Result<Vec<u8>> {
        let mut process = Command::new("systemd-creds")
            .args([operation, "--user", "--name=po-link-identity", "-", "-"])
            .stdin(Stdio::piped())
            .stdout(Stdio::piped())
            .stderr(Stdio::null())
            .spawn()?;
        let write = process.stdin.take().ok_or_else(failure)?.write_all(data);
        let result = process.wait_with_output()?;
        write?;
        if !result.status.success() {
            return Err(failure());
        }
        Ok(result.stdout)
    }

    fn load(&self) -> io::Result<Identity> {
        let path = self.directory.join("identity.cred");
        match fs::symlink_metadata(&path) {
            Ok(meta) => {
                if !meta.is_file()
                    || meta.uid() != unsafe { libc::geteuid() }
                    || meta.mode() & 0o077 != 0
                {
                    return Err(failure());
                }
                let encrypted = fs::read(path)?;
                let plaintext = Self::crypt("decrypt", &encrypted)?;
                serde_json::from_slice(&plaintext).map_err(|_| failure())
            }
            Err(error) if error.kind() == io::ErrorKind::NotFound => {
                let rcgen::CertifiedKey { cert, signing_key } =
                    rcgen::generate_simple_self_signed(vec!["po-link-host".into()])
                        .map_err(|_| failure())?;
                let identity = Identity {
                    certificate: cert.der().to_vec(),
                    private_key: signing_key.serialize_der(),
                    client_digest: None,
                    enrollment_digest: None,
                };
                self.save(&identity)?;
                Ok(identity)
            }
            Err(error) => Err(error),
        }
    }

    fn save(&self, identity: &Identity) -> io::Result<()> {
        let plaintext = serde_json::to_vec(identity).map_err(|_| failure())?;
        let ciphertext = Self::crypt("encrypt", &plaintext)?;
        let temporary = self
            .directory
            .join(format!("identity-{}.tmp", hex(&random::<16>()?)));
        let result = (|| {
            let mut file = OpenOptions::new()
                .write(true)
                .create_new(true)
                .mode(0o600)
                .open(&temporary)?;
            file.write_all(&ciphertext)?;
            file.sync_all()?;
            fs::rename(&temporary, self.directory.join("identity.cred"))?;
            // The rename commits the new authorization state for this process and future readers.
            if File::open(&self.directory)
                .and_then(|dir| dir.sync_all())
                .is_err()
            {
                eprintln!("identity directory sync failed");
            }
            Ok(())
        })();
        if result.is_err() {
            let _ = fs::remove_file(temporary);
        }
        result
    }
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct LocalRequest {
    version: u32,
    #[serde(rename = "type")]
    kind: String,
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct SecureRequest {
    version: u32,
    #[serde(rename = "type")]
    kind: String,
    client_token: Option<String>,
    pair_code: Option<String>,
    enrollment_token: Option<String>,
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct VideoRequest {
    version: u32,
    #[serde(rename = "type")]
    kind: String,
    client_token: Option<String>,
    max_fps: u32,
}

struct Consent {
    digest: [u8; 32],
    expires: Instant,
}

impl Consent {
    fn authorizes(&self, code: &[u8; 16]) -> bool {
        Instant::now() < self.expires && bool::from(self.digest.ct_eq(&hash(code)))
    }
}

// One request from the enrolled Windows installation at a time. The token
// is bound to the TLS request; a desktop notification never receives a secret.
struct Approval {
    digest: [u8; 32],
    expires: Instant,
    notification: Option<Child>,
    approved: bool,
}

impl Approval {
    fn start(digest: [u8; 32], peer: IpAddr) -> io::Result<Self> {
        let notification = Command::new("/usr/bin/notify-send")
            .args([
                "--app-name=po-link", "--urgency=critical", "--transient", "--expire-time=120000",
                "--action=approve=Autorizar", "--action=deny=Rechazar", "--",
                "po-link · Solicitud de vínculo",
                &format!("La PC Windows inscrita ({peer}) solicita vincularse. ¿Autorizar acceso remoto?"),
            ])
            .stdin(Stdio::null())
            .stdout(Stdio::piped())
            .stderr(Stdio::null())
            .spawn()?;
        Ok(Self {
            digest,
            expires: Instant::now() + CONSENT_LIFETIME,
            notification: Some(notification),
            approved: false,
        })
    }

    fn matches(&self, digest: &[u8; 32]) -> bool {
        bool::from(self.digest.ct_eq(digest))
    }

    fn poll(&mut self) {
        if Instant::now() >= self.expires {
            self.approved = false;
            self.close();
            return;
        }
        let Some(child) = self.notification.as_mut() else {
            return;
        };
        match child.try_wait() {
            Ok(None) => {}
            Ok(Some(status)) => {
                let mut response = String::new();
                self.approved = status.success()
                    && child
                        .stdout
                        .take()
                        .is_some_and(|mut output| output.read_to_string(&mut response).is_ok())
                    && response.trim() == "approve"
                    && crate::power::desktop_unlocked();
                self.notification.take();
            }
            Err(_) => self.close(),
        }
    }

    fn close(&mut self) {
        if let Some(mut child) = self.notification.take() {
            let _ = child.kill();
            let _ = child.wait();
        }
    }
}

impl Drop for Approval {
    fn drop(&mut self) {
        self.close();
    }
}

pub struct Security {
    store: Store,
    identity: Identity,
    consent: Option<Consent>,
    approval: Option<Approval>,
    config: Arc<ServerConfig>,
    listener: TcpListener,
    scope: LanAddress,
    engine: Option<PathBuf>,
    video: Option<video::Session>,
    clipboard: Option<clipboard::Session>,
    clipboard_files: Option<clipboard_files::Session>,
    files_status: clipboard_files::Status,
    files_maintenance: Option<clipboard_files::Maintenance>,
    next_files_maintenance: Instant,
    lid_policy: bool,
}

impl Security {
    pub fn bind(scope: LanAddress, directory: PathBuf, lid_policy: bool) -> io::Result<Self> {
        let store = Store::open(directory)?;
        let identity = store.load()?;
        if clipboard_files::recover_cache(&store.directory.join("clipboard-files")).is_err() {
            eprintln!("file clipboard cache recovery failed");
        }
        let provider = Arc::new(rustls::crypto::aws_lc_rs::default_provider());
        let mut config = ServerConfig::builder_with_provider(provider)
            .with_protocol_versions(&[&rustls::version::TLS13])
            .map_err(|_| failure())?
            .with_no_client_auth()
            .with_single_cert(
                vec![CertificateDer::from(identity.certificate.clone())],
                PrivatePkcs8KeyDer::from(identity.private_key.clone()).into(),
            )
            .map_err(|_| failure())?;
        config.send_tls13_tickets = 0;
        let listener = TcpListener::bind((scope.address(), PORT))?;
        listener.set_nonblocking(true)?;
        let engine = std::env::var_os("PO_LINK_VIDEO_ENGINE").map(PathBuf::from);
        if engine
            .as_ref()
            .is_some_and(|path| !path.is_absolute() || !path.is_file())
        {
            return Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                "video engine must be an absolute executable path",
            ));
        }
        Ok(Self {
            store,
            identity,
            consent: None,
            approval: None,
            config: Arc::new(config),
            listener,
            scope,
            engine,
            video: None,
            clipboard: None,
            clipboard_files: None,
            files_status: clipboard_files::Status::idle(),
            files_maintenance: None,
            next_files_maintenance: Instant::now(),
            lid_policy,
        })
    }

    pub fn local(&mut self, data: &[u8]) -> Value {
        let Ok(request) = serde_json::from_slice::<LocalRequest>(data) else {
            return protocol::error("invalid_request");
        };
        if request.version != 1 {
            return protocol::error("unsupported_version");
        }
        match request.kind.as_str() {
            "pair_prepare" if self.identity.client_digest.is_some() => {
                protocol::error("already_linked")
            }
            "pair_prepare" => match random::<16>() {
                Ok(code) => {
                    self.approval = None;
                    self.consent = Some(Consent {
                        digest: hash(&code),
                        expires: Instant::now() + CONSENT_LIFETIME,
                    });
                    json!({"version":1,"type":"pair_prepared","fingerprint":hex(&hash(&self.identity.certificate)),"pair_code":hex(&code),"expires_in":CONSENT_LIFETIME.as_secs()})
                }
                Err(_) => protocol::error("storage_error"),
            },
            "pair_enroll" => self.enroll(),
            "pair_status" => {
                json!({"version":1,"type":"pair_status","fingerprint":hex(&hash(&self.identity.certificate)),"linked":self.identity.client_digest.is_some()})
            }
            "pair_revoke" => self.revoke(),
            "clipboard_status" => {
                json!({"version":1,"type":"clipboard_status","enabled":self.clipboard_enabled()})
            }
            "clipboard_enable" => {
                let Some(digest) = self.identity.client_digest else {
                    return protocol::error("unauthorized");
                };
                match clipboard::enable(&self.store.directory, digest) {
                    Ok(()) => json!({"version":1,"type":"clipboard_enabled"}),
                    Err(_) => protocol::error("storage_error"),
                }
            }
            "clipboard_disable" => {
                self.stop_files();
                self.clipboard.take();
                match clipboard::disable(&self.store.directory) {
                    Ok(()) => json!({"version":1,"type":"clipboard_disabled"}),
                    Err(_) => protocol::error("storage_error"),
                }
            }
            "clipboard_files_status" => {
                let status = self
                    .clipboard_files
                    .as_ref()
                    .map_or(self.files_status, |session| session.status());
                json!({"version":1,"type":"clipboard_files_status","enabled": self.files_enabled(), "state":status.state,"transferred":status.transferred,"total":status.total})
            }
            "clipboard_files_enable" => {
                let Some(digest) = self.identity.client_digest else {
                    return protocol::error("unauthorized");
                };
                if !self.clipboard_enabled() {
                    return protocol::error("clipboard_disabled");
                }
                match clipboard::permission_enable(&self.files_permission(), digest) {
                    Ok(()) => {
                        self.files_status = clipboard_files::Status::idle();
                        json!({"version":1,"type":"clipboard_files_enabled"})
                    }
                    Err(_) => protocol::error("storage_error"),
                }
            }
            "clipboard_files_disable" => {
                self.stop_files();
                match clipboard::permission_disable(&self.files_permission()) {
                    Ok(()) => json!({"version":1,"type":"clipboard_files_disabled"}),
                    Err(_) => protocol::error("storage_error"),
                }
            }
            "clipboard_files_cancel" => {
                self.stop_files();
                json!({"version":1,"type":"clipboard_files_cancelled"})
            }
            _ => protocol::handle(data),
        }
    }

    fn enroll(&mut self) -> Value {
        if self.identity.client_digest.is_some() {
            return protocol::error("already_linked");
        }
        let Ok(token) = random::<32>() else {
            return protocol::error("storage_error");
        };
        let previous = self.identity.enrollment_digest;
        self.identity.enrollment_digest = Some(hash(&token));
        if self.store.save(&self.identity).is_err() {
            self.identity.enrollment_digest = previous;
            return protocol::error("storage_error");
        }
        self.consent = None;
        self.approval = None;
        json!({"version":1,"type":"pair_enrolled","fingerprint":hex(&hash(&self.identity.certificate)),"enrollment_token":hex(&token)})
    }

    fn request_approval(
        &mut self,
        request: &SecureRequest,
        digest: [u8; 32],
        peer: IpAddr,
    ) -> Value {
        let Some(enrollment) = request.enrollment_token.as_deref().and_then(decode::<32>) else {
            return protocol::error("pairing_denied");
        };
        let enrollment_digest = hash(&enrollment);
        if !self
            .identity
            .enrollment_digest
            .is_some_and(|expected| bool::from(expected.ct_eq(&enrollment_digest)))
            || bool::from(enrollment_digest.ct_eq(&digest))
        {
            return protocol::error("pairing_denied");
        }
        if self.identity.client_digest.is_some() {
            return protocol::error("already_linked");
        }
        if self
            .consent
            .as_ref()
            .is_some_and(|consent| Instant::now() < consent.expires)
        {
            return protocol::error("pair_busy");
        }
        if let Some(approval) = &self.approval {
            return if approval.matches(&digest) {
                json!({"version":1,"type":"pair_pending"})
            } else {
                protocol::error("pair_busy")
            };
        }
        if !crate::power::desktop_unlocked() {
            return protocol::error("pairing_denied");
        }
        match Approval::start(digest, peer) {
            Ok(approval) => {
                self.approval = Some(approval);
                json!({"version":1,"type":"pair_pending"})
            }
            Err(_) => protocol::error("pairing_denied"),
        }
    }

    fn poll_approval(
        &mut self,
        digest: [u8; 32],
        desktop_unlocked: impl FnOnce() -> bool,
    ) -> Value {
        if let Some(expected) = self.identity.client_digest {
            return if bool::from(expected.ct_eq(&digest)) {
                json!({"version":1,"type":"paired"})
            } else {
                protocol::error("already_linked")
            };
        }
        let Some(approval) = self
            .approval
            .as_ref()
            .filter(|approval| approval.matches(&digest))
        else {
            return protocol::error("pairing_denied");
        };
        if approval.notification.is_some() {
            return protocol::error("pair_pending");
        }
        if !approval.approved
            || Instant::now() >= approval.expires
            || !desktop_unlocked()
            || Instant::now() >= approval.expires
        {
            self.approval = None;
            return protocol::error("pairing_denied");
        }
        match self.change_digest(Some(digest)) {
            Ok(()) => json!({"version":1,"type":"paired"}),
            Err(_) => protocol::error("storage_error"),
        }
    }

    fn cancel_approval(&mut self, digest: [u8; 32]) -> Value {
        if self
            .identity
            .client_digest
            .is_some_and(|expected| bool::from(expected.ct_eq(&digest)))
        {
            // Cancellation may race the final poll; report the committed state.
            return protocol::error("already_linked");
        }
        if self
            .approval
            .as_ref()
            .is_some_and(|approval| approval.matches(&digest))
        {
            self.approval = None;
        }
        json!({"version":1,"type":"pair_cancelled"})
    }

    fn change_digest(&mut self, digest: Option<[u8; 32]>) -> io::Result<()> {
        // A file permission cannot survive re-pairing, even with a reused token.
        if digest.is_some() {
            clipboard::permission_disable(&self.files_permission())?;
        }
        let previous = self.identity.client_digest;
        self.identity.client_digest = digest;
        if let Err(error) = self.store.save(&self.identity) {
            self.identity.client_digest = previous;
            return Err(error);
        }
        self.consent = None;
        self.approval = None;
        Ok(())
    }

    fn clipboard_enabled(&self) -> bool {
        clipboard::enabled(&self.store.directory, self.identity.client_digest)
    }

    fn files_permission(&self) -> PathBuf {
        self.store.directory.join("clipboard-files-enabled")
    }

    fn files_enabled(&self) -> bool {
        self.clipboard_enabled()
            && clipboard::permission_enabled(&self.files_permission(), self.identity.client_digest)
    }

    fn stop_files(&mut self) {
        self.files_maintenance.take();
        if let Some(session) = self.clipboard_files.take() {
            let status = session.status();
            drop(session);
            self.files_status = clipboard_files::Status {
                state: "cancelled",
                ..status
            };
        }
    }

    fn revoke(&mut self) -> Value {
        match self.change_digest(None) {
            Ok(()) => {
                self.stop_files();
                self.clipboard.take();
                self.video.take();
                let _ = clipboard::permission_disable(&self.files_permission());
                json!({"version":1,"type":"revoked"})
            }
            Err(_) => protocol::error("storage_error"),
        }
    }

    fn remote(&mut self, data: &[u8], engine: &mut Option<video::Engine>, peer: IpAddr) -> Value {
        let (request, max_fps) = match serde_json::from_slice::<VideoRequest>(data) {
            Ok(video) if matches!(video.kind.as_str(), "video_open" | "interactive_open") => (
                SecureRequest {
                    version: video.version,
                    kind: video.kind,
                    client_token: video.client_token,
                    pair_code: None,
                    enrollment_token: None,
                },
                Some(video.max_fps),
            ),
            _ => match serde_json::from_slice::<SecureRequest>(data) {
                Ok(request) => (request, None),
                Err(_) => return protocol::error("invalid_request"),
            },
        };
        if request.version != 1 {
            return protocol::error("unsupported_version");
        }
        if !matches!(
            request.kind.as_str(),
            "pair"
                | "pair_request"
                | "pair_poll"
                | "pair_cancel"
                | "authenticate"
                | "revoke"
                | "video_open"
                | "interactive_open"
                | "clipboard_open"
                | "clipboard_files_open"
        ) {
            return protocol::error("unsupported_type");
        }
        let Some(token) = request.client_token.as_deref().and_then(decode::<32>) else {
            return protocol::error(if request.kind == "pair" {
                "invalid_request"
            } else {
                "unauthorized"
            });
        };
        let digest = hash(&token);
        if request.kind == "pair_request" {
            if request.pair_code.is_some() {
                return protocol::error("invalid_request");
            }
            return self.request_approval(&request, digest, peer);
        }
        if request.enrollment_token.is_some() {
            return protocol::error("invalid_request");
        }
        if request.kind == "pair" {
            if self.identity.client_digest.is_some() {
                return protocol::error("already_linked");
            }
            let Some(code) = request.pair_code.as_deref().and_then(decode::<16>) else {
                return protocol::error("pairing_denied");
            };
            let authorized = self
                .consent
                .as_ref()
                .is_some_and(|consent| consent.authorizes(&code));
            if !authorized {
                return protocol::error("pairing_denied");
            }
            return match self.change_digest(Some(digest)) {
                Ok(()) => json!({"version":1,"type":"paired"}),
                Err(_) => protocol::error("storage_error"),
            };
        }
        if request.pair_code.is_some() {
            return protocol::error("invalid_request");
        }
        if request.kind == "pair_poll" {
            return self.poll_approval(digest, crate::power::desktop_unlocked);
        }
        if request.kind == "pair_cancel" {
            return self.cancel_approval(digest);
        }
        if !self
            .identity
            .client_digest
            .is_some_and(|expected| bool::from(expected.ct_eq(&digest)))
        {
            return protocol::error("unauthorized");
        }
        if request.kind == "revoke" {
            self.revoke()
        } else if request.kind == "clipboard_open" {
            if !self.clipboard_enabled() {
                return protocol::error("clipboard_disabled");
            }
            if self
                .clipboard
                .as_ref()
                .is_some_and(|session| !session.finished())
            {
                return protocol::error("clipboard_busy");
            }
            json!({"version":1,"type":"clipboard_opened"})
        } else if request.kind == "clipboard_files_open" {
            if !self.files_enabled() {
                return protocol::error("clipboard_files_disabled");
            }
            if self
                .clipboard_files
                .as_ref()
                .is_some_and(|session| !session.finished())
            {
                return protocol::error("clipboard_files_busy");
            }
            json!({"version":1,"type":"clipboard_files_opened"})
        } else if matches!(request.kind.as_str(), "video_open" | "interactive_open") {
            let interactive = request.kind == "interactive_open";
            let Some(fps @ (30 | 60)) = max_fps else {
                return protocol::error("invalid_request");
            };
            let Some(binary) = &self.engine else {
                return protocol::error("video_unavailable");
            };
            if self
                .video
                .as_ref()
                .is_some_and(|session| !session.finished())
            {
                return protocol::error("video_busy");
            }
            self.video.take();
            match crate::recovery::watchdog_pending() {
                Ok(true) => return protocol::error("video_busy"),
                Err(_) => return protocol::error("video_unavailable"),
                Ok(false) => {}
            }
            if !crate::power::desktop_unlocked() {
                return protocol::error("video_unavailable");
            }
            match video::Engine::start(binary, fps, interactive, self.lid_policy) {
                Ok(started) => {
                    *engine = Some(started);
                    json!({"version":1,"type":if interactive { "interactive_opened" } else { "video_opened" }})
                }
                Err(_) => protocol::error("video_unavailable"),
            }
        } else {
            json!({"version":1,"type":"authenticated"})
        }
    }

    pub fn poll(&mut self) -> io::Result<()> {
        if let Some(approval) = self.approval.as_mut() {
            approval.poll();
            if Instant::now() >= approval.expires {
                self.approval = None;
            }
        }
        if self.next_files_maintenance <= Instant::now()
            && self.files_enabled()
            && self
                .clipboard_files
                .as_ref()
                .is_none_or(clipboard_files::Session::finished)
            && self
                .files_maintenance
                .as_ref()
                .is_none_or(clipboard_files::Maintenance::finished)
        {
            self.next_files_maintenance = Instant::now() + Duration::from_secs(60);
            self.files_maintenance.take();
            let root = self.store.directory.join("clipboard-files");
            if root.is_dir() {
                self.files_maintenance = clipboard_files::Maintenance::start(root).ok();
            }
        }
        match self.listener.accept() {
            Ok((stream, peer)) if self.scope.contains(peer) => {
                if let Err(error) = self.accept(stream, peer.ip()) {
                    eprintln!("secure connection failed: {:?}", error.kind());
                }
            }
            Ok(_) => {}
            Err(error)
                if matches!(
                    error.kind(),
                    io::ErrorKind::WouldBlock | io::ErrorKind::Interrupted
                ) => {}
            Err(error) => return Err(error),
        }
        Ok(())
    }

    fn accept(&mut self, stream: TcpStream, peer: IpAddr) -> io::Result<()> {
        stream.set_read_timeout(Some(IO_TIMEOUT))?;
        stream.set_write_timeout(Some(IO_TIMEOUT))?;
        let connection = ServerConnection::new(self.config.clone()).map_err(|_| failure())?;
        let wire = DeadlineStream {
            stream,
            deadline: Instant::now() + Duration::from_secs(4),
        };
        let mut tls = StreamOwned::new(connection, wire);
        let mut engine = None;
        let mut clipboard_opened = false;
        let mut files_opened = false;
        exchange(&mut tls, |data| {
            let response = self.remote(data, &mut engine, peer);
            clipboard_opened = response["type"] == "clipboard_opened";
            files_opened = response["type"] == "clipboard_files_opened";
            response
        })?;
        if clipboard_opened {
            self.clipboard = Some(clipboard::Session::start(tls.conn, tls.sock.stream)?);
            return Ok(());
        }
        if files_opened {
            // Join the prior worker before recovering its private partials.
            self.files_maintenance.take();
            self.clipboard_files.take();
            self.clipboard_files = Some(clipboard_files::Session::start(
                tls.conn,
                tls.sock.stream,
                self.store.directory.join("clipboard-files"),
            )?);
            return Ok(());
        }
        if let Some(engine) = engine {
            self.video = Some(engine.serve(tls.conn, tls.sock.stream));
            return Ok(());
        }
        tls.conn.send_close_notify();
        tls.flush()
    }
}

impl Drop for Security {
    fn drop(&mut self) {
        self.stop_files();
        self.clipboard.take();
        self.video.take();
    }
}

// Bound rustls' internal reads/writes as well as the application framing loop.
struct DeadlineStream {
    stream: TcpStream,
    deadline: Instant,
}
impl DeadlineStream {
    fn check(&self) -> io::Result<()> {
        if Instant::now() >= self.deadline || STOP.load(Ordering::Relaxed) {
            return Err(io::Error::new(
                io::ErrorKind::ConnectionAborted,
                "control deadline",
            ));
        }
        Ok(())
    }
}
impl Read for DeadlineStream {
    fn read(&mut self, data: &mut [u8]) -> io::Result<usize> {
        self.check()?;
        self.stream.read(data)
    }
}
impl Write for DeadlineStream {
    fn write(&mut self, data: &[u8]) -> io::Result<usize> {
        self.check()?;
        self.stream.write(data)
    }
    fn flush(&mut self) -> io::Result<()> {
        self.check()?;
        self.stream.flush()
    }
}

pub fn local_command(path: &Path, command: &str) -> io::Result<()> {
    if !matches!(
        command,
        "pair_prepare"
            | "pair_status"
            | "pair_revoke"
            | "pair_enroll"
            | "clipboard_status"
            | "clipboard_enable"
            | "clipboard_disable"
            | "clipboard_files_status"
            | "clipboard_files_enable"
            | "clipboard_files_disable"
            | "clipboard_files_cancel"
    ) {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "unknown local command",
        ));
    }
    let mut stream = std::os::unix::net::UnixStream::connect(path)?;
    stream.set_read_timeout(Some(Duration::from_secs(5)))?;
    stream.write_all(format!("{}\n", json!({"version":1,"type":command})).as_bytes())?;
    let mut response = String::new();
    std::io::BufRead::read_line(&mut std::io::BufReader::new(stream), &mut response)?;
    let value: Value = serde_json::from_str(&response).map_err(|_| failure())?;
    println!("{value}");
    if value["type"] == "error" {
        return Err(io::Error::other("local request rejected"));
    }
    Ok(())
}

#[cfg(test)]
mod windows_race_fixture;

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn consent_rejects_wrong_and_expired_codes() {
        let code = [42; 16];
        let valid = Consent {
            digest: hash(&code),
            expires: Instant::now() + Duration::from_secs(1),
        };
        assert!(valid.authorizes(&code));
        assert!(!valid.authorizes(&[43; 16]));
        let expired = Consent {
            digest: hash(&code),
            expires: Instant::now(),
        };
        assert!(!expired.authorizes(&code));
    }

    fn approval_server(directory: PathBuf) -> Security {
        let store = Store::open(directory).unwrap();
        let identity = store.load().unwrap();
        let config = ServerConfig::builder_with_provider(Arc::new(
            rustls::crypto::aws_lc_rs::default_provider(),
        ))
        .with_protocol_versions(&[&rustls::version::TLS13])
        .unwrap()
        .with_no_client_auth()
        .with_single_cert(
            vec![CertificateDer::from(identity.certificate.clone())],
            PrivatePkcs8KeyDer::from(identity.private_key.clone()).into(),
        )
        .unwrap();
        Security {
            store,
            identity,
            consent: None,
            approval: None,
            config: Arc::new(config),
            listener: TcpListener::bind("127.0.0.1:0").unwrap(),
            scope: LanAddress::parse("192.168.1.1/24").unwrap(),
            engine: None,
            video: None,
            clipboard: None,
            clipboard_files: None,
            files_status: clipboard_files::Status::idle(),
            files_maintenance: None,
            next_files_maintenance: Instant::now(),
            lid_policy: false,
        }
    }

    #[test]
    fn clipboard_requires_link_and_local_consent() {
        use std::os::unix::fs::PermissionsExt;
        let directory = tempfile::tempdir().unwrap();
        fs::set_permissions(directory.path(), fs::Permissions::from_mode(0o700)).unwrap();
        let mut security = approval_server(directory.path().to_path_buf());
        let token = [42; 32];
        let request =
            json!({"version":1,"type":"clipboard_open","client_token":hex(&token)}).to_string();
        let peer = "192.168.1.2".parse().unwrap();
        let mut engine = None;
        assert_eq!(
            security.remote(request.as_bytes(), &mut engine, peer),
            protocol::error("unauthorized")
        );
        assert_eq!(
            security.local(br#"{"version":1,"type":"clipboard_enable"}"#),
            protocol::error("unauthorized")
        );
        security.change_digest(Some(hash(&token))).unwrap();
        assert_eq!(
            security.remote(request.as_bytes(), &mut engine, peer),
            protocol::error("clipboard_disabled")
        );
        assert_eq!(
            security.local(br#"{"version":1,"type":"clipboard_enable"}"#)["type"],
            "clipboard_enabled"
        );
        assert_eq!(
            security.remote(request.as_bytes(), &mut engine, peer)["type"],
            "clipboard_opened"
        );
        assert!(engine.is_none());
        assert_eq!(
            security.local(br#"{"version":1,"type":"clipboard_disable"}"#)["type"],
            "clipboard_disabled"
        );
        assert_eq!(
            security.remote(request.as_bytes(), &mut engine, peer),
            protocol::error("clipboard_disabled")
        );
        security.local(br#"{"version":1,"type":"clipboard_enable"}"#);
        security.revoke();
        assert_eq!(
            security.remote(request.as_bytes(), &mut engine, peer),
            protocol::error("unauthorized")
        );
    }

    #[test]
    fn file_clipboard_requires_separate_consent_and_revoke_clears_it() {
        use std::os::unix::fs::PermissionsExt;
        let directory = tempfile::tempdir().unwrap();
        fs::set_permissions(directory.path(), fs::Permissions::from_mode(0o700)).unwrap();
        let mut security = approval_server(directory.path().to_path_buf());
        let token = [53; 32];
        let request = json!({"version":1,"type":"clipboard_files_open","client_token":hex(&token)})
            .to_string();
        let ordinary =
            json!({"version":1,"type":"clipboard_open","client_token":hex(&token)}).to_string();
        let peer = "192.168.1.2".parse().unwrap();
        let mut engine = None;
        assert_eq!(
            security.remote(request.as_bytes(), &mut engine, peer),
            protocol::error("unauthorized")
        );
        assert_eq!(
            security.local(br#"{"version":1,"type":"clipboard_files_enable"}"#),
            protocol::error("unauthorized")
        );
        security.change_digest(Some(hash(&token))).unwrap();
        assert_eq!(
            security.local(br#"{"version":1,"type":"clipboard_files_enable"}"#),
            protocol::error("clipboard_disabled")
        );
        security.local(br#"{"version":1,"type":"clipboard_enable"}"#);
        assert_eq!(
            security.remote(request.as_bytes(), &mut engine, peer),
            protocol::error("clipboard_files_disabled")
        );
        assert_eq!(
            security.remote(ordinary.as_bytes(), &mut engine, peer)["type"],
            "clipboard_opened"
        );
        assert_eq!(
            security.local(br#"{"version":1,"type":"clipboard_files_enable"}"#)["type"],
            "clipboard_files_enabled"
        );
        assert_eq!(
            security.remote(request.as_bytes(), &mut engine, peer)["type"],
            "clipboard_files_opened"
        );
        assert_eq!(
            security.local(br#"{"version":1,"type":"clipboard_files_status"}"#)["enabled"],
            true
        );
        security.local(br#"{"version":1,"type":"clipboard_disable"}"#);
        assert_eq!(
            security.remote(request.as_bytes(), &mut engine, peer),
            protocol::error("clipboard_files_disabled")
        );
        security.local(br#"{"version":1,"type":"clipboard_enable"}"#);
        assert_eq!(
            security.remote(request.as_bytes(), &mut engine, peer)["type"],
            "clipboard_files_opened"
        );
        security.local(br#"{"version":1,"type":"clipboard_files_disable"}"#);
        assert_eq!(
            security.remote(ordinary.as_bytes(), &mut engine, peer)["type"],
            "clipboard_opened"
        );
        assert_eq!(
            security.remote(request.as_bytes(), &mut engine, peer),
            protocol::error("clipboard_files_disabled")
        );
        security.local(br#"{"version":1,"type":"clipboard_files_enable"}"#);
        let listener = TcpListener::bind("127.0.0.1:0").unwrap();
        let mut peer_socket = TcpStream::connect(listener.local_addr().unwrap()).unwrap();
        let (active_socket, _) = listener.accept().unwrap();
        peer_socket
            .set_read_timeout(Some(Duration::from_secs(1)))
            .unwrap();
        security.clipboard_files =
            Some(clipboard_files::Session::blocked_fixture(active_socket).unwrap());
        assert_eq!(
            security.remote(request.as_bytes(), &mut engine, peer),
            protocol::error("clipboard_files_busy")
        );
        security.revoke();
        assert_eq!(peer_socket.read(&mut [0u8; 1]).unwrap(), 0);
        assert_eq!(
            security.remote(request.as_bytes(), &mut engine, peer),
            protocol::error("unauthorized")
        );
        security.change_digest(Some(hash(&token))).unwrap();
        security.local(br#"{"version":1,"type":"clipboard_enable"}"#);
        assert_eq!(
            security.remote(request.as_bytes(), &mut engine, peer),
            protocol::error("clipboard_files_disabled")
        );
    }

    #[test]
    fn approval_expiring_during_lock_check_cannot_commit() {
        use std::os::unix::fs::PermissionsExt;
        let directory = tempfile::tempdir().unwrap();
        fs::set_permissions(directory.path(), fs::Permissions::from_mode(0o700)).unwrap();
        let mut security = approval_server(directory.path().to_path_buf());
        let token = [42; 32];
        let digest = hash(&token);
        let expires = Instant::now() + Duration::from_millis(100);
        security.approval = Some(Approval {
            digest,
            expires,
            notification: None,
            approved: true,
        });
        let response = security.poll_approval(digest, || {
            assert!(Instant::now() < expires);
            std::thread::sleep(Duration::from_millis(150));
            true
        });
        assert_eq!(response, protocol::error("pairing_denied"));
        assert!(security.approval.is_none());
        assert!(security.store.load().unwrap().client_digest.is_none());
        let auth = json!({"version":1,"type":"authenticate","client_token":hex(&token)});
        assert_eq!(
            security.remote(
                auth.to_string().as_bytes(),
                &mut None,
                "192.168.1.2".parse().unwrap()
            ),
            protocol::error("unauthorized")
        );

        let expires = Instant::now() + CONSENT_LIFETIME;
        security.approval = Some(Approval {
            digest,
            expires,
            notification: None,
            approved: true,
        });
        assert_eq!(
            security.poll_approval(digest, || false),
            protocol::error("pairing_denied")
        );
        assert!(security.store.load().unwrap().client_digest.is_none());
        security.approval = Some(Approval {
            digest,
            expires,
            notification: None,
            approved: true,
        });
        assert_eq!(
            security.poll_approval(digest, || true),
            json!({"version":1,"type":"paired"})
        );
        assert_eq!(security.store.load().unwrap().client_digest, Some(digest));
        assert_eq!(
            security.remote(
                auth.to_string().as_bytes(),
                &mut None,
                "192.168.1.2".parse().unwrap()
            ),
            json!({"version":1,"type":"authenticated"})
        );
    }

    #[test]
    fn expired_approval_cannot_remain_authorized() {
        let mut approval = Approval {
            digest: hash(&[42; 32]),
            expires: Instant::now(),
            notification: None,
            approved: true,
        };
        assert!(approval.matches(&hash(&[42; 32])));
        assert!(!approval.matches(&hash(&[43; 32])));
        approval.poll();
        assert!(!approval.approved);
    }

    #[test]
    fn credential_encoding_is_exact() {
        assert_eq!(decode::<2>("ABcd"), Some([0xab, 0xcd]));
        for invalid in ["abc", "abcd00", "zzzz", "éaa", "a a ", "+a01"] {
            assert_eq!(decode::<2>(invalid), None);
        }
    }
}
