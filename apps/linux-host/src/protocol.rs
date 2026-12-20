use serde::Deserialize;
use serde_json::{json, Value};

pub const VERSION: u32 = 1;

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Request {
    version: u32,
    #[serde(rename = "type")]
    kind: String,
}

pub fn error(code: &str) -> Value {
    json!({
        "version": VERSION,
        "type": "error",
        "code": code,
    })
}

pub fn handle(payload: &[u8]) -> Value {
    let Ok(request) = serde_json::from_slice::<Request>(payload) else {
        return error("invalid_request");
    };
    if request.version != VERSION {
        return error("unsupported_version");
    }
    match request.kind.as_str() {
        "hello" => json!({
            "version": VERSION,
            "type": "hello",
            "host_version": env!("CARGO_PKG_VERSION"),
            "state": "idle",
            "streaming_available": false,
        }),
        _ => error("unsupported_type"),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn hello_v1_reports_idle_host() {
        assert_eq!(
            handle(br#"{"version":1,"type":"hello"}"#),
            json!({
                "version": 1, "type": "hello", "host_version": "0.1.0",
                "state": "idle", "streaming_available": false
            })
        );
    }

    #[test]
    fn rejects_incompatible_and_invalid_requests() {
        for (payload, code) in [
            (r#"{"version":2,"type":"hello"}"#, "unsupported_version"),
            (r#"{"version":1,"type":"connect"}"#, "unsupported_type"),
            (r#"{"type":"hello"}"#, "invalid_request"),
            (
                r#"{"version":1,"type":"hello","token":"x"}"#,
                "invalid_request",
            ),
            (
                r#"{"version":1,"version":2,"type":"hello"}"#,
                "invalid_request",
            ),
            ("{", "invalid_request"),
        ] {
            assert_eq!(handle(payload.as_bytes()), error(code));
        }
    }
}
