#!/usr/bin/env python3
"""Exercise the video authorization boundary on an isolated, unlinked T9 host."""

import argparse
import hashlib
import hmac
import json
import secrets
import socket
import ssl
from contextlib import contextmanager

# The existing H2 validation script uses the same private local socket.
import importlib.util
from pathlib import Path

spec = importlib.util.spec_from_file_location("t7_security", Path(__file__).with_name("t7-security.py"))
security = importlib.util.module_from_spec(spec)
spec.loader.exec_module(security)


@contextmanager
def video_channel(host, pin, kind="video_open", **fields):
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    context.minimum_version = context.maximum_version = ssl.TLSVersion.TLSv1_3
    context.check_hostname = False
    context.verify_mode = ssl.CERT_NONE
    with socket.create_connection((host, 48127), timeout=5) as wire:
        with context.wrap_socket(wire, server_hostname="po-link-host") as tls:
            if not hmac.compare_digest(hashlib.sha256(tls.getpeercert(binary_form=True)).hexdigest(), pin.lower()):
                raise ssl.SSLError("pinned certificate mismatch")
            response = security.exchange(tls, {"version": 1, "type": kind, **fields})
            yield tls, response


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("host")
    parser.add_argument("socket")
    parser.add_argument("--interactive", action="store_true", help="Exercise the T10 input-enabled session")
    args = parser.parse_args()
    kind = "interactive_open" if args.interactive else "video_open"
    other_kind = "video_open" if args.interactive else "interactive_open"
    status = security.local(args.socket, "pair_status")
    assert not status["linked"], "requires an isolated, unlinked host"
    pin = status["fingerprint"]
    token = secrets.token_hex(32)

    def expect(code, **fields):
        with video_channel(args.host, pin, kind=kind, **fields) as (_, response):
            assert response.get("code") == code, response
        print(f"PASS video {code}")

    try:
        expect("unauthorized", max_fps=30)
        expect("unauthorized", max_fps=60, client_token=token)
        consent = security.local(args.socket, "pair_prepare")
        assert security.secure(args.host, pin, {"version": 1, "type": "pair", "client_token": token, "pair_code": consent["pair_code"]})["type"] == "paired"
        expect("invalid_request", max_fps=120, client_token=token)
        expect("unauthorized", max_fps=60, client_token=secrets.token_hex(32))
        try:
            with video_channel(args.host, "0" * 64, kind=kind, max_fps=60, client_token=token):
                raise AssertionError("wrong pin accepted")
        except ssl.SSLError:
            print("PASS video wrong pin rejected before token")
        with video_channel(args.host, pin, kind=kind, max_fps=30, client_token=token) as (tls, response):
            assert response == {"version": 1, "type": "interactive_opened" if args.interactive else "video_opened"}, response
            print("PASS video authorized on TLS")
            expect("video_busy", max_fps=60, client_token=token)
            with video_channel(args.host, pin, kind=other_kind, max_fps=60, client_token=token) as (_, other):
                assert other.get("code") == "video_busy", other
            print("PASS video and interactive share one session slot")
            assert security.local(args.socket, "pair_revoke")["type"] == "revoked"
            assert tls.recv(1) == b"", "revoked channel still open"
            print("PASS video active channel revoked")
        expect("unauthorized", max_fps=30, client_token=token)
    finally:
        security.local(args.socket, "pair_revoke")


if __name__ == "__main__":
    main()
