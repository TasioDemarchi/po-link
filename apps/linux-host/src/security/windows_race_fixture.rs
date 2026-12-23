//! Explicit native fault-injection fixture for the Windows pairing regression.
//! Never compiled into po-link-host. Uses a fresh private identity, a real TLS
//! listener and the production request handler; simulates local consent and
//! transport failures without launching any desktop/video process.
use super::*;
use crate::lan::Lan;
use std::io::{BufRead, BufReader};
use std::os::unix::fs::PermissionsExt;
use std::thread;

#[test]
#[ignore = "requires isolated LAN endpoint and native Windows client"]
fn windows_cancellation_race_fixture() {
    let directory =
        PathBuf::from(std::env::var_os("PO_LINK_RACE_DIRECTORY").expect("test directory"));
    let scope = LanAddress::parse(&std::env::var("PO_LINK_RACE_LAN").expect("test LAN")).unwrap();
    let mode = std::env::var("PO_LINK_RACE_MODE").expect("DropCancel, DropRevoke or LostReply");
    assert!(matches!(
        mode.as_str(),
        "DropCancel" | "DropRevoke" | "LostReply"
    ));
    assert!(directory.is_absolute() && directory.is_dir());
    assert_eq!(
        fs::metadata(&directory).unwrap().permissions().mode() & 0o077,
        0
    );
    let state = directory.join("state");
    fs::create_dir(&state).unwrap();
    fs::set_permissions(&state, fs::Permissions::from_mode(0o700)).unwrap();
    let mut security = Security::bind(scope, state, false).unwrap();
    assert!(security.engine.is_none());
    let lan = Lan::bind(scope, None).unwrap();
    let enrollment = security.enroll();
    assert_eq!(enrollment["type"], "pair_enrolled");
    let mut output = OpenOptions::new()
        .write(true)
        .create_new(true)
        .mode(0o600)
        .open(directory.join("enrollment.json"))
        .unwrap();
    writeln!(output, "{enrollment}").unwrap();
    drop(output);
    fs::write(directory.join("ready"), "ready\n").unwrap();
    let mut held = Vec::new();
    let expires = Instant::now() + Duration::from_secs(180);
    while !directory.join("stop").exists() && Instant::now() < expires {
        lan.poll().unwrap();
        let (stream, peer) = match security.listener.accept() {
            Ok(connection) => connection,
            Err(error) if error.kind() == io::ErrorKind::WouldBlock => {
                thread::sleep(Duration::from_millis(20));
                continue;
            }
            Err(error) => panic!("listener failure: {error}"),
        };
        if !scope.contains(peer) {
            continue;
        }
        stream
            .set_read_timeout(Some(Duration::from_secs(2)))
            .unwrap();
        stream
            .set_write_timeout(Some(Duration::from_secs(2)))
            .unwrap();
        let mut tls = StreamOwned::new(
            ServerConnection::new(security.config.clone()).unwrap(),
            stream,
        );
        let mut request = String::new();
        if BufReader::new(&mut tls).read_line(&mut request).is_err() {
            continue;
        }
        let Ok(value) = serde_json::from_str::<Value>(&request) else {
            continue;
        };
        let kind = value["type"].as_str().unwrap_or("");
        let recovering = directory.join("recover").exists();
        // Drop network responses at the exact boundaries requested by the test.
        // The real host still owns the committed digest until revoke succeeds.
        if !recovering
            && (mode == "DropCancel" && kind == "pair_cancel"
                || mode == "DropRevoke" && kind == "revoke")
        {
            println!("RACE dropped {kind}");
            continue;
        }
        let reply = if kind == "pair_request" {
            let token = value["client_token"]
                .as_str()
                .and_then(decode::<32>)
                .unwrap();
            let enrollment = value["enrollment_token"]
                .as_str()
                .and_then(decode::<32>)
                .unwrap();
            assert_eq!(security.identity.enrollment_digest, Some(hash(&enrollment)));
            assert!(security.identity.client_digest.is_none());
            security.approval = Some(Approval {
                digest: hash(&token),
                expires: Instant::now() + CONSENT_LIFETIME,
                notification: None,
                approved: true,
            });
            json!({"version":1,"type":"pair_pending"})
        } else {
            security.remote(request.as_bytes(), &mut None, peer.ip())
        };
        println!(
            "RACE {kind} -> {}{}",
            reply["type"].as_str().unwrap_or(""),
            reply["code"].as_str().unwrap_or("")
        );
        if kind == "pair_poll" && reply["type"] == "paired" && !recovering {
            // Keep the socket open so the Windows UI can cancel after knowing
            // that Linux committed, but before receiving the response.
            fs::write(directory.join("committed"), "committed\n").unwrap();
            held.push(tls);
            continue;
        }
        let _ = tls.write_all(format!("{reply}\n").as_bytes());
        let _ = tls.flush();
    }
    assert!(directory.join("stop").exists(), "fixture timed out");
    drop(held);
}
