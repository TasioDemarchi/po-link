#!/usr/bin/env python3
"""Physical lid test through an isolated authenticated host with --inhibit-lid.

Arm independent recovery before executing. Close the lid only after READY,
then reopen it while the probe is still running.
"""
import csv
import importlib.util
import json
from pathlib import Path
import secrets
import select
import socket
import subprocess
import sys
import time

spec = importlib.util.spec_from_file_location('workspaces', Path(__file__).with_name('t13-workspaces.py'))
workspaces = importlib.util.module_from_spec(spec)
spec.loader.exec_module(workspaces)
video = workspaces.video


def lid_closed():
    # Prefer the physical ACPI switch, as Omarchy does. The low-level
    # inhibitor can leave logind's property behind the switch event.
    states = [p.read_text().strip().lower() for p in Path('/proc/acpi/button/lid').glob('*/state')]
    if states:
        if not all('open' in state or 'closed' in state for state in states):
            raise RuntimeError('Unknown ACPI lid state')
        return any('closed' in state for state in states)
    value = subprocess.check_output(['busctl', '--timeout=2', 'get-property', 'org.freedesktop.login1',
                                     '/org/freedesktop/login1', 'org.freedesktop.login1.Manager', 'LidClosed'], text=True).strip()
    assert value in ('b true', 'b false')
    return value == 'b true'


def unlocked():
    state = json.loads(subprocess.check_output(['/usr/bin/timeout', '2s', 'omarchy-shell', 'lock', 'status']))
    return all(state.get(k) is False for k in ('locked', 'requested', 'pending', 'sessionLocked', 'secure'))


def guarded():
    return any(b['description'] == 'po-link authenticated lid continuity' for b in workspaces.query('binds'))


def verify_virtual(baseline):
    monitors = workspaces.query('monitors', 'all')
    active = [m for m in monitors if not m['disabled']]
    assert len(active) == 1 and active[0]['name'].startswith('gliff-') and active[0]['dpmsStatus']
    current = {c['address']: c for c in workspaces.query('clients') if c['mapped']}
    assert all(current[a]['pid'] == pid and current[a]['monitor'] == active[0]['id'] for a, (pid, _) in baseline.items())
    assert unlocked(), 'Omarchy unexpectedly locked during active lid continuity'


def main():
    host, local_socket, evidence = sys.argv[1:]
    assert not lid_closed() and unlocked() and not guarded()
    baseline = workspaces.original_windows()
    panel = workspaces.query('monitors', 'all')[0]
    status = video.security.local(local_socket, 'pair_status')
    assert not status['linked']
    pin, token = status['fingerprint'], secrets.token_hex(32)
    consent = video.security.local(local_socket, 'pair_prepare')
    assert video.security.secure(host, pin, {'version': 1, 'type': 'pair', 'client_token': token,
                                            'pair_code': consent['pair_code']})['type'] == 'paired'
    closed_at = opened_at = None
    ready = False
    try:
        with workspaces.open_session(host, pin, token, 30) as tls, socket.socket() as listener:
            tls.settimeout(20)
            listener.bind(('127.0.0.1', 0))
            listener.listen(1)
            listener.settimeout(10)
            started = time.monotonic()
            probe = subprocess.Popen(['gliff-probe', 'stream-bench', '--connect',
                                      f'127.0.0.1:{listener.getsockname()[1]}', '--seconds', '40',
                                      '--width', '1440', '--height', '900', '--video', 'gpu', '--timeline', '--csv', evidence])
            try:
                wire, _ = listener.accept()
                with wire:
                    wire.settimeout(20)
                    next_check = 0
                    while probe.poll() is None and time.monotonic() - started < 50:
                        readable, _, _ = select.select([tls, wire], [], [], 0.05)
                        if tls in readable or tls.pending():
                            data = tls.recv(65536)
                            if not data:
                                break
                            try:
                                wire.sendall(data)
                            except (BrokenPipeError, ConnectionResetError):
                                break
                        if wire in readable:
                            try:
                                data = wire.recv(65536)
                            except ConnectionResetError:
                                break
                            if not data:
                                break
                            tls.sendall(data)
                        now = time.monotonic()
                        if now >= next_check:
                            next_check = now + 0.5
                            if not ready and guarded():
                                verify_virtual(baseline)
                                ready = True
                                print('READY: close the lid now, keep it closed for 5–10 seconds, then reopen', flush=True)
                            if ready:
                                verify_virtual(baseline)
                                assert guarded(), 'Lid policy disappeared during streaming'
                                if lid_closed() and closed_at is None:
                                    closed_at = now - started
                                    print('PASS physical lid closed; virtual active, original applications present, session unlocked', flush=True)
                                elif not lid_closed() and closed_at is not None and opened_at is None:
                                    opened_at = now - started
                                    print('PASS physical lid reopened; original applications still on virtual', flush=True)
                assert probe.wait(timeout=5) == 0
            finally:
                if probe.poll() is None:
                    probe.terminate()
                    probe.wait(timeout=5)
        assert ready and closed_at is not None and opened_at is not None, 'Physical close/reopen not observed'
        with open(evidence) as frames:
            during = sum(closed_at * 1000 <= float(row['t_ms']) <= opened_at * 1000 for row in csv.DictReader(frames))
        assert during > 0, 'No decoded frames during physical closure'
        print(f'PASS decoded {during} frames during {opened_at - closed_at:.2f}s of observed lid closure', flush=True)
        def restored():
            monitors = workspaces.query('monitors', 'all')
            return len(monitors) == 1 and all(monitors[0][k] == panel[k] for k in
                   ('name', 'width', 'height', 'refreshRate', 'scale', 'activeWorkspace', 'dpmsStatus', 'disabled')) \
                and workspaces.original_windows() == baseline and not guarded() and unlocked()
        workspaces.wait_for(restored)
        print('PASS original panel, workspace identities, unlocked state and default lid binding restored', flush=True)
    finally:
        video.security.local(local_socket, 'pair_revoke')


if __name__ == '__main__':
    main()
