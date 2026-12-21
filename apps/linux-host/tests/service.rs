use serde_json::Value;
use std::io::{BufRead, BufReader, Write};
use std::os::unix::fs::PermissionsExt;
use std::os::unix::net::UnixStream;
use std::path::Path;
use std::process::{Child, Command};
use std::thread;
use std::time::{Duration, Instant};

struct Host(Child);

impl Drop for Host {
    fn drop(&mut self) {
        let _ = self.0.kill();
        let _ = self.0.wait();
    }
}

fn start(path: &Path) -> Host {
    let child = Command::new(env!("CARGO_BIN_EXE_po-link-host"))
        .arg("--socket")
        .arg(path)
        .spawn()
        .unwrap();
    Host(child)
}

fn wait_ready(host: &mut Host, path: &Path) {
    let deadline = Instant::now() + Duration::from_secs(5);
    while !path.exists() {
        assert!(host.0.try_wait().unwrap().is_none(), "host exited early");
        assert!(Instant::now() < deadline, "host startup timed out");
        thread::sleep(Duration::from_millis(10));
    }
}

fn request(path: &Path, payload: &[u8]) -> Value {
    let mut stream = UnixStream::connect(path).unwrap();
    stream
        .set_read_timeout(Some(Duration::from_secs(5)))
        .unwrap();
    stream.write_all(payload).unwrap();
    let mut line = String::new();
    BufReader::new(stream).read_line(&mut line).unwrap();
    serde_json::from_str(&line).unwrap()
}

fn stop(host: &mut Host, signal: libc::c_int) {
    assert_eq!(unsafe { libc::kill(host.0.id() as i32, signal) }, 0);
    let deadline = Instant::now() + Duration::from_secs(5);
    loop {
        if let Some(status) = host.0.try_wait().unwrap() {
            assert!(status.success());
            break;
        }
        assert!(Instant::now() < deadline, "host shutdown timed out");
        thread::sleep(Duration::from_millis(10));
    }
}

#[test]
fn local_protocol_and_clean_restart() {
    let dir = tempfile::tempdir().unwrap();
    std::fs::set_permissions(dir.path(), std::fs::Permissions::from_mode(0o700)).unwrap();
    let path = dir.path().join("control.sock");
    let mut host = start(&path);
    wait_ready(&mut host, &path);

    assert_eq!(
        request(&path, b"{\"version\":1,\"type\":\"hello\"}\n")["type"],
        "hello"
    );
    assert_eq!(
        request(&path, b"{\"version\":2,\"type\":\"hello\"}\n")["code"],
        "unsupported_version"
    );
    assert_eq!(request(&path, b"{}\n")["code"], "invalid_request");
    assert_eq!(request(&path, b"{")["code"], "request_timeout");
    let mut oversized = vec![b' '; 4097];
    oversized.push(b'\n');
    assert_eq!(request(&path, &oversized)["code"], "request_too_large");
    assert_eq!(
        std::fs::metadata(&path).unwrap().permissions().mode() & 0o777,
        0o600
    );

    let mut duplicate = start(&path);
    assert!(!duplicate.0.wait().unwrap().success());
    assert_eq!(
        request(&path, b"{\"version\":1,\"type\":\"hello\"}\n")["type"],
        "hello"
    );

    let mut incomplete = UnixStream::connect(&path).unwrap();
    incomplete.write_all(b"{").unwrap();
    thread::sleep(Duration::from_millis(200));
    stop(&mut host, libc::SIGTERM);
    assert!(!path.exists());

    let mut restarted = start(&path);
    wait_ready(&mut restarted, &path);
    assert_eq!(
        request(&path, b"{\"version\":1,\"type\":\"hello\"}\n")["type"],
        "hello"
    );
    stop(&mut restarted, libc::SIGINT);
    assert!(!path.exists());
}

#[test]
fn rejects_public_runtime_directory() {
    let dir = tempfile::tempdir().unwrap();
    std::fs::set_permissions(dir.path(), std::fs::Permissions::from_mode(0o755)).unwrap();
    let path = dir.path().join("control.sock");
    let mut host = start(&path);
    assert!(!host.0.wait().unwrap().success());
    assert!(!path.exists());
}

#[test]
fn recovers_stale_socket_after_sigkill() {
    let dir = tempfile::tempdir().unwrap();
    std::fs::set_permissions(dir.path(), std::fs::Permissions::from_mode(0o700)).unwrap();
    let path = dir.path().join("control.sock");
    let mut host = start(&path);
    wait_ready(&mut host, &path);
    host.0.kill().unwrap();
    host.0.wait().unwrap();
    assert!(path.exists());
    let mut restarted = start(&path);
    let deadline = Instant::now() + Duration::from_secs(5);
    while UnixStream::connect(&path).is_err() {
        assert!(restarted.0.try_wait().unwrap().is_none());
        assert!(Instant::now() < deadline);
        thread::sleep(Duration::from_millis(10));
    }
    assert_eq!(
        request(&path, b"{\"version\":1,\"type\":\"hello\"}\n")["type"],
        "hello"
    );
    stop(&mut restarted, libc::SIGTERM);
}
