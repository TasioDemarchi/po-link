#!/usr/bin/env python3
"""Run against an isolated, unlinked T7 development instance on Omarchy."""

import argparse
import hashlib
import hmac
import json
import secrets
import socket
import ssl


def exchange(stream, request):
    stream.sendall(json.dumps(request, separators=(",", ":")).encode() + b"\n")
    with stream.makefile("rb") as reader:
        line = reader.readline(4098)
    if not line.endswith(b"\n") or len(line) > 4097:
        raise AssertionError("invalid response framing")
    return json.loads(line)


def local(path, kind):
    with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as stream:
        stream.settimeout(5)
        stream.connect(path)
        return exchange(stream, {"version": 1, "type": kind})


def secure(host, fingerprint, request, tls_version=ssl.TLSVersion.TLSv1_3):
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    # Test host uses a self-signed certificate obtained through the private local socket.
    context.check_hostname = False
    context.verify_mode = ssl.CERT_NONE
    context.minimum_version = context.maximum_version = tls_version
    with socket.create_connection((host, 48127), timeout=5) as wire:
        with context.wrap_socket(wire, server_hostname="po-link-host") as stream:
            actual = hashlib.sha256(stream.getpeercert(binary_form=True)).hexdigest()
            if not hmac.compare_digest(actual, fingerprint.lower()):
                raise ssl.SSLError("pinned certificate mismatch")
            return exchange(stream, request)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("host")
    parser.add_argument("socket")
    args = parser.parse_args()
    status = local(args.socket, "pair_status")
    assert status["type"] == "pair_status" and not status["linked"], "requires an unlinked test instance"
    pin = status["fingerprint"]
    token, other = secrets.token_hex(32), secrets.token_hex(32)

    def request(kind, **fields):
        return secure(args.host, pin, {"version": 1, "type": kind, **fields})

    def expect(response, result):
        assert response.get("version") == 1
        assert response.get("code", response["type"]) == result, f"expected {result}"
        print(f"PASS {result}")

    try:
        expect(request("authenticate", client_token=token), "unauthorized")
        expect(request("authenticate"), "unauthorized")
        expect(request("pair", client_token=token, pair_code=secrets.token_hex(16)), "pairing_denied")
        expect(request("pair_prepare"), "unsupported_type")
        expect(secure(args.host, pin, {"version": 2, "type": "authenticate", "client_token": token}), "unsupported_version")
        try:
            secure(args.host, "0" * 64, {"version": 1, "type": "authenticate", "client_token": token})
            raise AssertionError("wrong pin accepted")
        except ssl.SSLError:
            print("PASS wrong certificate pin")
        try:
            secure(args.host, pin, {"version": 1, "type": "authenticate", "client_token": token}, ssl.TLSVersion.TLSv1_2)
            raise AssertionError("TLS 1.2 accepted")
        except (ssl.SSLError, ConnectionError):
            print("PASS TLS 1.2 rejected")
        with socket.create_connection((args.host, 48127), 5) as plain:
            plain.sendall(b'{"version":1,"type":"pair_prepare"}\n')
            try:
                assert not plain.recv(4096).startswith(b'{'), "plaintext control accepted"
            except ConnectionResetError:
                pass
            print("PASS plaintext control rejected")

        first = local(args.socket, "pair_prepare")
        second = local(args.socket, "pair_prepare")
        assert first["fingerprint"] == second["fingerprint"] == pin
        expect(request("pair", client_token=token, pair_code=first["pair_code"]), "pairing_denied")
        expect(request("pair", client_token=token, pair_code=second["pair_code"]), "paired")
        expect(request("pair", client_token=other, pair_code=second["pair_code"]), "already_linked")
        expect(local(args.socket, "pair_prepare"), "already_linked")
        expect(request("authenticate", client_token=token), "authenticated")
        expect(request("authenticate", client_token=other), "unauthorized")
        expect(request("revoke", client_token=other), "unauthorized")
        expect(request("revoke", client_token=token), "revoked")
        expect(request("authenticate", client_token=token), "unauthorized")
        expect(request("pair", client_token=other, pair_code=second["pair_code"]), "pairing_denied")
        third = local(args.socket, "pair_prepare")
        expect(request("pair", client_token=other, pair_code=third["pair_code"]), "paired")
        expect(local(args.socket, "pair_revoke"), "revoked")
        expect(request("authenticate", client_token=other), "unauthorized")
        assert not local(args.socket, "pair_status")["linked"]
    finally:
        # The precondition and isolated instance make this cleanup safe for the test only.
        local(args.socket, "pair_revoke")


if __name__ == "__main__":
    main()
