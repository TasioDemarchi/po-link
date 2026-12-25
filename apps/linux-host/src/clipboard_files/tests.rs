use super::*;
use std::os::unix::{
    fs::{symlink, PermissionsExt},
    net::UnixStream,
};

fn cache_fixture() -> (tempfile::TempDir, Cache) {
    let directory = tempfile::tempdir().unwrap();
    let cache = Cache::open(directory.path().join("cache")).unwrap();
    (directory, cache)
}

fn wire(stream: UnixStream) -> Wire<UnixStream> {
    stream
        .set_read_timeout(Some(Duration::from_secs(5)))
        .unwrap();
    stream
        .set_write_timeout(Some(Duration::from_secs(5)))
        .unwrap();
    Wire {
        stream,
        reset: |_| {},
    }
}

fn progress() -> Progress {
    Arc::new(Mutex::new(Status::idle()))
}
fn info(name: &str, size: u64) -> FileInfo {
    FileInfo {
        name: name.into(),
        size,
    }
}

#[test]
fn manifests_reject_escape_reserved_names_collisions_and_excess() {
    for name in [
        "../x",
        "a/b",
        "a\\b",
        "C:x",
        ".",
        "..",
        "NUL",
        "COM¹.md",
        "LPT2.txt",
        "a.",
        "a ",
        "A\u{0000}",
        "CONIN$",
        "<x>",
    ] {
        assert!(
            storage::validate_manifest(&[info(name, 1)]).is_err(),
            "accepted {name:?}"
        );
    }
    assert!(storage::validate_manifest(&[info("a.md", 1), info("A.MD", 1)]).is_err());
    assert!(storage::validate_manifest(&[info("a.md", MAX_TOTAL), info("b", 1)]).is_err());
    assert!(storage::validate_manifest(&[info("a", u64::MAX)]).is_err());
    assert!(storage::validate_manifest(
        &(0..=MAX_FILES)
            .map(|i| info(&i.to_string(), 0))
            .collect::<Vec<_>>()
    )
    .is_err());
    assert_eq!(
        storage::validate_manifest(&[info("á.md", 0), info("a.pdf", MAX_TOTAL)]).unwrap(),
        MAX_TOTAL
    );
}

#[test]
fn folio_copy_payload_and_uri_validation() {
    let paths = vec![
        PathBuf::from("/tmp/prueba á.md"),
        PathBuf::from("/tmp/abc#?.pdf"),
    ];
    assert_eq!(
        storage::parse_selection(&storage::clipboard_payload(&paths), true).unwrap(),
        Some(paths)
    );
    assert!(storage::parse_selection(b"cut\nfile:///tmp/a\n", true)
        .unwrap()
        .is_none());
    for uri in [
        "https://localhost/tmp/a",
        "file://other/tmp/a",
        "file:///tmp/../a",
        "file:///tmp/%2e%2e/a",
        "file:///tmp/%2Fa",
        "file:///tmp/%00a",
        "file:///tmp/a?query",
        "file:///tmp/%xx",
    ] {
        assert!(
            storage::parse_selection(uri.as_bytes(), false).is_err(),
            "accepted {uri}"
        );
    }
    assert_eq!(
        storage::parse_selection(b"file://localhost/tmp/a\r\n", false).unwrap(),
        Some(vec![PathBuf::from("/tmp/a")])
    );
}

#[test]
fn refuses_symlinks_nonregular_and_replaced_sources() {
    let directory = tempfile::tempdir().unwrap();
    let path = directory.path().join("file.txt");
    fs::write(&path, b"initial").unwrap();
    let link = directory.path().join("link");
    symlink(&path, &link).unwrap();
    assert!(Source::open(link).is_err());
    let dirlink = directory.path().join("dirlink");
    symlink(directory.path(), &dirlink).unwrap();
    assert!(Source::open(dirlink.join("file.txt")).is_err());
    assert!(Source::open(directory.path().to_owned()).is_err());
    let source = Source::open(path.clone()).unwrap();
    fs::write(&path, b"changed").unwrap();
    assert!(source.verify().is_err());
    let source = Source::open(path.clone()).unwrap();
    fs::rename(&path, directory.path().join("old")).unwrap();
    fs::write(&path, b"changed").unwrap();
    assert!(source.verify().is_err());
}

#[test]
fn streams_multiblock_binary_and_empty_file_with_hashes() {
    let (directory, cache) = cache_fixture();
    let large = (0..BLOCK + 733)
        .map(|index| (index % 251) as u8)
        .collect::<Vec<_>>();
    let large_path = directory.path().join("prueba á.pdf");
    let empty_path = directory.path().join("empty.md");
    fs::write(&large_path, &large).unwrap();
    fs::write(&empty_path, []).unwrap();
    let mut sources = vec![
        Source::open(large_path).unwrap(),
        Source::open(empty_path).unwrap(),
    ];
    let files = sources
        .iter()
        .map(|source| source.info.clone())
        .collect::<Vec<_>>();
    let total = storage::validate_manifest(&files).unwrap();
    let (a, b) = UnixStream::pair().unwrap();
    let (mut sender, mut receiver) = (wire(a), wire(b));
    let transfer = thread::spawn(move || {
        send_batch(&mut sender, &mut sources, total, &progress(), || Ok(())).unwrap()
    });
    let mut batch = cache.stage(total, files.len()).unwrap();
    receive_batch(&mut receiver, &batch, &files, total, &progress(), || Ok(())).unwrap();
    let paths = batch.finish(&files).unwrap();
    batch.preserve();
    receiver.message(&Message::Complete {}).unwrap();
    transfer.join().unwrap();
    assert_eq!(fs::read(&paths[0]).unwrap(), large);
    assert!(fs::read(&paths[1]).unwrap().is_empty());
    assert_eq!(
        fs::metadata(&paths[0]).unwrap().permissions().mode() & 0o777,
        0o600
    );
}

#[test]
fn bad_hash_and_truncated_transfer_remove_partials() {
    for bad_hash in [true, false] {
        let (directory, cache) = cache_fixture();
        let (a, b) = UnixStream::pair().unwrap();
        let (mut sender, mut receiver) = (wire(a), wire(b));
        let transfer = thread::spawn(move || {
            sender.send(2, b"data").unwrap();
            sender.expect(Message::Continue {}).unwrap();
            if bad_hash {
                sender
                    .message(&Message::FileEnd {
                        sha256: "0".repeat(64),
                    })
                    .unwrap();
            }
        });
        let batch = cache.stage(4, 1).unwrap();
        assert!(receive_batch(
            &mut receiver,
            &batch,
            &[info("x", 4)],
            4,
            &progress(),
            || Ok(())
        )
        .is_err());
        drop(batch);
        transfer.join().unwrap();
        assert_eq!(
            fs::read_dir(directory.path().join("cache"))
                .unwrap()
                .count(),
            0
        );
    }
}

#[test]
fn cache_accepts_filesystem_without_fixed_inode_accounting() {
    // Unlike /tmp, the native repository may reside on Btrfs, which reports
    // f_files and f_favail as zero while normal file creation remains possible.
    let directory = tempfile::tempdir_in(".").unwrap();
    let cache = Cache::open(directory.path().canonicalize().unwrap().join("cache")).unwrap();
    let batch = cache.stage(24, 2).unwrap();
    batch.create("a.md").unwrap();
    batch.create("b.pdf").unwrap();
}

#[test]
fn cache_quota_recovery_and_retention() {
    let (directory, cache) = cache_fixture();
    let root = directory.path().join("cache");
    let mut batch = cache.stage(0, 1).unwrap();
    let file = batch.create("x").unwrap();
    // Sparse file to simulate quota without allocating large amounts of disk.
    file.set_len(MAX_TOTAL * 2).unwrap();
    let paths = batch.finish(&[info("x", MAX_TOTAL * 2)]).unwrap();
    batch.preserve();
    assert!(matches!(cache.stage(1, 1), Err(error) if error.kind() == io::ErrorKind::StorageFull));
    let parent = paths[0].parent().unwrap();
    let old = std::time::SystemTime::now() - Duration::from_secs(25 * 60 * 60);
    fs::File::open(parent).unwrap().set_modified(old).unwrap();
    cache.maintain(None).unwrap();
    assert!(paths[0].exists());
    cache.maintain(Some(&paths)).unwrap();
    assert!(paths[0].exists());
    fs::File::open(parent).unwrap().set_modified(old).unwrap();
    cache.maintain(Some(&[])).unwrap();
    assert!(!paths[0].exists());
    let interrupted = cache.stage(0, 1).unwrap();
    interrupted.create("part").unwrap();
    std::mem::forget(interrupted);
    assert_eq!(fs::read_dir(&root).unwrap().count(), 1);
    Cache::open(root.clone()).unwrap();
    assert_eq!(fs::read_dir(root).unwrap().count(), 0);
}

#[test]
fn framing_rejects_invalid_type_and_length_before_allocating() {
    for header in [
        [1, 0xff, 0xff, 0xff, 0xff],
        [2, 0, 0, 0, 1],
        [1, 0, 0, 0, 0],
    ] {
        let (mut a, b) = UnixStream::pair().unwrap();
        a.write_all(&header).unwrap();
        assert!(wire(b).next().is_err());
    }
    assert!(serde_json::from_str::<Message>(r#"{"type":"poll","unexpected":1}"#).is_err());
}

#[test]
fn cancellation_midstream_cannot_commit() {
    let (directory, cache) = cache_fixture();
    let (a, b) = UnixStream::pair().unwrap();
    let (mut sender, mut receiver) = (wire(a), wire(b));
    sender.send(2, b"data").unwrap();
    let batch = cache.stage(4, 1).unwrap();
    let mut calls = 0;
    let result = receive_batch(
        &mut receiver,
        &batch,
        &[info("x", 4)],
        4,
        &progress(),
        || {
            calls += 1;
            if calls == 1 {
                Ok(())
            } else {
                Err(cancelled())
            }
        },
    );
    assert_eq!(result.unwrap_err().kind(), io::ErrorKind::Interrupted);
    drop(batch);
    assert_eq!(
        fs::read_dir(directory.path().join("cache"))
            .unwrap()
            .count(),
        0
    );
}

#[test]
fn worker_exit_closes_peer_even_while_session_is_retained() {
    let listener = std::net::TcpListener::bind("127.0.0.1:0").unwrap();
    let mut peer = TcpStream::connect(listener.local_addr().unwrap()).unwrap();
    let (socket, _) = listener.accept().unwrap();
    peer.set_read_timeout(Some(Duration::from_millis(500)))
        .unwrap();
    let session = Session::spawn(socket, |_, _, _| Err(cancelled())).unwrap();
    assert_eq!(peer.read(&mut [0u8; 1]).unwrap(), 0);
    drop(session);
}

#[test]
fn cancellation_interrupts_blocked_socket_without_retry_loop() {
    let listener = std::net::TcpListener::bind("127.0.0.1:0").unwrap();
    let _peer = TcpStream::connect(listener.local_addr().unwrap()).unwrap();
    let (stream, _) = listener.accept().unwrap();
    stream
        .set_read_timeout(Some(Duration::from_millis(50)))
        .unwrap();
    let cancel = Arc::new(AtomicBool::new(false));
    let worker_cancel = cancel.clone();
    let worker = thread::spawn(move || {
        let mut socket = TimedSocket {
            stream,
            deadline: Instant::now() + Duration::from_secs(10),
            cancelled: worker_cancel,
            selection: None,
        };
        socket.read_exact(&mut [0u8; 5]).unwrap_err().kind()
    });
    thread::sleep(Duration::from_millis(50));
    cancel.store(true, Ordering::Release);
    assert_eq!(worker.join().unwrap(), io::ErrorKind::ConnectionAborted);
}

type ServerWire = Wire<StreamOwned<ServerConnection, TimedSocket>>;
type ClientWire = Wire<StreamOwned<rustls::ClientConnection, TcpStream>>;

fn tls_pair(desktop: &Desktop) -> (ServerWire, ClientWire) {
    use rustls::pki_types::{PrivatePkcs8KeyDer, ServerName};
    let rcgen::CertifiedKey { cert, signing_key } =
        rcgen::generate_simple_self_signed(vec!["po-link-test".into()]).unwrap();
    let provider = Arc::new(rustls::crypto::aws_lc_rs::default_provider());
    let server = rustls::ServerConfig::builder_with_provider(provider.clone())
        .with_protocol_versions(&[&rustls::version::TLS13])
        .unwrap()
        .with_no_client_auth()
        .with_single_cert(
            vec![cert.der().clone()],
            PrivatePkcs8KeyDer::from(signing_key.serialize_der()).into(),
        )
        .unwrap();
    let mut roots = rustls::RootCertStore::empty();
    roots.add(cert.der().clone()).unwrap();
    let client = rustls::ClientConfig::builder_with_provider(provider)
        .with_protocol_versions(&[&rustls::version::TLS13])
        .unwrap()
        .with_root_certificates(roots)
        .with_no_client_auth();
    let listener = std::net::TcpListener::bind("127.0.0.1:0").unwrap();
    let a = TcpStream::connect(listener.local_addr().unwrap()).unwrap();
    let (b, _) = listener.accept().unwrap();
    for socket in [&a, &b] {
        socket
            .set_read_timeout(Some(Duration::from_secs(5)))
            .unwrap();
        socket
            .set_write_timeout(Some(Duration::from_secs(5)))
            .unwrap();
    }
    b.set_read_timeout(Some(Duration::from_millis(100)))
        .unwrap();
    b.set_write_timeout(Some(Duration::from_millis(100)))
        .unwrap();
    (
        Wire {
            stream: StreamOwned::new(
                ServerConnection::new(Arc::new(server)).unwrap(),
                TimedSocket {
                    stream: b,
                    deadline: Instant::now() + Duration::from_secs(10),
                    cancelled: desktop.cancelled.clone(),
                    selection: Some(desktop.selection.clone()),
                },
            ),
            reset: |stream| stream.sock.deadline = Instant::now() + Duration::from_secs(10),
        },
        Wire {
            stream: StreamOwned::new(
                rustls::ClientConnection::new(
                    Arc::new(client),
                    ServerName::try_from("po-link-test").unwrap(),
                )
                .unwrap(),
                a,
            ),
            reset: |_| {},
        },
    )
}

/// Opt-in test against an isolated, synthetic Wayland desktop, not the user's
/// clipboard. It drives both transfer directions through the production loop.
#[test]
#[ignore = "requires a dedicated Wayland socket with ext-data-control"]
fn isolated_native_wayland_round_trip() {
    let socket = PathBuf::from(
        std::env::var_os("PO_LINK_H7_TEST_WAYLAND_SOCKET")
            .expect("isolated Wayland socket required"),
    );
    assert!(socket.is_absolute());
    let (directory, cache) = cache_fixture();
    let source_path = directory.path().join("source.md");
    let payload = b"# synthetic clipboard file\n";
    fs::write(&source_path, payload).unwrap();
    let publish_raw = |bytes: &[u8], sensitive: bool| {
        let mut builder = std::process::Command::new("/usr/bin/wl-copy");
        if sensitive {
            builder.arg("--sensitive");
        }
        let mut command = builder
            .env("WAYLAND_DISPLAY", &socket)
            .env("XDG_RUNTIME_DIR", socket.parent().unwrap())
            .args(["--type", GNOME])
            .stdin(std::process::Stdio::piped())
            .spawn()
            .unwrap();
        command.stdin.take().unwrap().write_all(bytes).unwrap();
        assert!(command.wait().unwrap().success());
    };
    let publish = |paths: &[PathBuf]| publish_raw(&storage::clipboard_payload(paths), false);
    // Establish a preexisting file selection; it must not be replayed.
    publish(std::slice::from_ref(&source_path));
    let cancel = Arc::new(AtomicBool::new(false));
    let mut desktop = Desktop::open_at(Some(&socket), cancel.clone(), || true).unwrap();
    let (mut server, mut client) = tls_pair(&desktop);
    let worker = thread::spawn(move || {
        let result = synchronize(&mut server, &cache, &progress(), &mut desktop);
        drop(server);
        let paths = desktop.owned_paths;
        Arc::try_unwrap(desktop.selection)
            .ok()
            .unwrap()
            .into_inner()
            .unwrap()
            .retain_source(move || cache.touch(&paths));
        result
    });
    client.message(&Message::Hello {}).unwrap();
    client.expect(Message::Ready {}).unwrap();
    client.message(&Message::Poll {}).unwrap();
    client.expect(Message::Idle {}).unwrap();
    let mut cut = storage::clipboard_payload(std::slice::from_ref(&source_path));
    cut.splice(..4, b"cut".iter().copied());
    publish_raw(&cut, false);
    client.message(&Message::Poll {}).unwrap();
    client.expect(Message::Idle {}).unwrap();
    publish_raw(
        &storage::clipboard_payload(std::slice::from_ref(&source_path)),
        true,
    );
    client.message(&Message::Poll {}).unwrap();
    client.expect(Message::Idle {}).unwrap();
    // New copy of the same file is a new selection generation.
    publish(std::slice::from_ref(&source_path));
    client.message(&Message::Poll {}).unwrap();
    let Message::Offer { files, .. } = client.next().unwrap() else {
        panic!("missing native file offer");
    };
    assert_eq!(files, vec![info("source.md", payload.len() as u64)]);
    client.message(&Message::Accept {}).unwrap();
    assert_eq!(
        client.receive(2, BLOCK, Some(payload.len())).unwrap(),
        payload
    );
    client.message(&Message::Continue {}).unwrap();
    client
        .expect(Message::FileEnd {
            sha256: hash_text(ring::digest::digest(&SHA256, payload)),
        })
        .unwrap();
    client.message(&Message::Continue {}).unwrap();
    client.expect(Message::Finish {}).unwrap();
    client.message(&Message::Complete {}).unwrap();
    // A fresh Linux copy and Windows offer are concurrent. Windows wins this
    // round; verify exact bytes, absent echo and source retention.
    publish(std::slice::from_ref(&source_path));
    let received = b"synthetic PDF bytes";
    client
        .message(&Message::Offer {
            id: "1".repeat(32),
            files: vec![
                info("received.pdf", received.len() as u64),
                info("empty.md", 0),
            ],
        })
        .unwrap();
    client.expect(Message::Accept {}).unwrap();
    client.send(2, received).unwrap();
    client.expect(Message::Continue {}).unwrap();
    client
        .message(&Message::FileEnd {
            sha256: hash_text(ring::digest::digest(&SHA256, received)),
        })
        .unwrap();
    client.expect(Message::Continue {}).unwrap();
    client
        .message(&Message::FileEnd {
            sha256: hash_text(ring::digest::digest(&SHA256, b"")),
        })
        .unwrap();
    client.expect(Message::Continue {}).unwrap();
    client.message(&Message::Finish {}).unwrap();
    client.expect(Message::Complete {}).unwrap();
    // The producer serves a native paste even while the peer is idle.
    let mut active = Selection::open(Some(&socket)).unwrap();
    let FileSelection::Applied(active_paths) = capture(&mut active).unwrap() else {
        panic!("missing active native file source");
    };
    assert_eq!(active_paths.len(), 2);
    assert_eq!(fs::read(&active_paths[0]).unwrap(), received);
    client.message(&Message::Poll {}).unwrap();
    client.expect(Message::Idle {}).unwrap();
    drop(client);
    assert!(worker.join().unwrap().is_err());
    let mut selection = Selection::open(Some(&socket)).unwrap();
    let FileSelection::Applied(paths) = capture(&mut selection).unwrap() else {
        panic!("missing native publication");
    };
    assert_eq!(paths.len(), 2);
    assert_eq!(fs::read(&paths[0]).unwrap(), received);
    assert!(fs::read(&paths[1]).unwrap().is_empty());
    if let Some(destination) = std::env::var_os("PO_LINK_H7_TEST_PASTE_DIR") {
        let dest = PathBuf::from(destination).join("received.pdf");
        assert!(!dest.exists());
        let mut command = std::process::Command::new("/usr/bin/wtype");
        command
            .env("WAYLAND_DISPLAY", &socket)
            .env("XDG_RUNTIME_DIR", socket.parent().unwrap())
            .args([
                "-s", "200", "-M", "ctrl", "-k", "v", "-s", "200", "-m", "ctrl",
            ]);
        assert!(command.status().unwrap().success());
        let deadline = Instant::now() + Duration::from_secs(5);
        while !dest.exists() && Instant::now() < deadline {
            thread::sleep(Duration::from_millis(50));
        }
        assert_eq!(fs::read(&dest).unwrap(), received);
        assert!(fs::read(dest.with_file_name("empty.md"))
            .unwrap()
            .is_empty());
    }
    // End this synthetic clipboard ownership before removing fixture files.
    publish(std::slice::from_ref(&source_path));
    cancel.store(true, Ordering::Release);

    // A new local selection immediately before Finish invalidates the batch.
    let cache = Cache::existing(directory.path().join("cache")).unwrap();
    let mut desktop =
        Desktop::open_at(Some(&socket), Arc::new(AtomicBool::new(false)), || true).unwrap();
    let (mut server, mut client) = tls_pair(&desktop);
    let worker = thread::spawn(move || synchronize(&mut server, &cache, &progress(), &mut desktop));
    client.message(&Message::Hello {}).unwrap();
    client.expect(Message::Ready {}).unwrap();
    client
        .message(&Message::Offer {
            id: "2".repeat(32),
            files: vec![info("late.pdf", received.len() as u64)],
        })
        .unwrap();
    client.expect(Message::Accept {}).unwrap();
    client.send(2, received).unwrap();
    client.expect(Message::Continue {}).unwrap();
    client
        .message(&Message::FileEnd {
            sha256: hash_text(ring::digest::digest(&SHA256, received)),
        })
        .unwrap();
    client.expect(Message::Continue {}).unwrap();
    let newer = directory.path().join("newer.md");
    fs::write(&newer, b"new local selection").unwrap();
    publish(std::slice::from_ref(&newer));
    let mut selection = Selection::open(Some(&socket)).unwrap();
    assert!(
        matches!(capture(&mut selection).unwrap(), FileSelection::Paths(paths) if paths == [newer.clone()])
    );
    client.message(&Message::Finish {}).unwrap();
    assert!(client.next().is_err());
    assert_eq!(
        worker.join().unwrap().unwrap_err().kind(),
        io::ErrorKind::Interrupted
    );
    assert_eq!(
        fs::read_dir(directory.path().join("cache"))
            .unwrap()
            .count(),
        1
    );
    let mut selection = Selection::open(Some(&socket)).unwrap();
    assert!(
        matches!(capture(&mut selection).unwrap(), FileSelection::Paths(paths) if paths == [newer])
    );
    assert!(std::process::Command::new("/usr/bin/wl-copy")
        .env("WAYLAND_DISPLAY", &socket)
        .env("XDG_RUNTIME_DIR", socket.parent().unwrap())
        .arg("--clear")
        .status()
        .unwrap()
        .success());
}
