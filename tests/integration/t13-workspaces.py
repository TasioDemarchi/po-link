#!/usr/bin/env python3
"""Native T13 regression via the existing authenticated host and Gliff probe.

Run only with an isolated host and an independently armed local recovery timer.
"""
import importlib.util
import json
from pathlib import Path
from contextlib import contextmanager
import secrets
import select
import socket
import subprocess
import sys
import time

spec = importlib.util.spec_from_file_location('video', Path(__file__).with_name('t9-video-security.py'))
video = importlib.util.module_from_spec(spec)
spec.loader.exec_module(video)


def query(*args):
    return json.loads(subprocess.check_output(['hyprctl', '-j', *args]))


def original_windows():
    return {c['address']: (c['pid'], c['workspace']['id']) for c in query('clients') if c['mapped']}


def wait_for(predicate):
    for _ in range(100):
        if predicate():
            return
        time.sleep(0.1)
    raise AssertionError('Desktop transition was not confirmed')


def relay(probe, tls, wire, baseline, fps):
    transferred = False
    deadline = time.monotonic() + 35
    while probe.poll() is None and time.monotonic() < deadline:
        ready, _, _ = select.select([tls, wire], [], [], 0.05)
        if tls in ready or tls.pending():
            data = tls.recv(65536)
            if not data:
                break
            try:
                wire.sendall(data)
            except (BrokenPipeError, ConnectionResetError):
                break
        if wire in ready:
            try:
                data = wire.recv(65536)
            except ConnectionResetError:
                break
            if not data:
                break
            tls.sendall(data)
        if not transferred:
            monitors = {m['name']: m for m in query('monitors', 'all')}
            if monitors.get('eDP-1', {}).get('disabled'):
                virtual = next(m for m in monitors.values() if m['name'].startswith('gliff-'))
                current = {c['address']: c for c in query('clients') if c['mapped']}
                assert all(current[a]['pid'] == pid and current[a]['monitor'] == virtual['id']
                           for a, (pid, _) in baseline.items())
                transferred = True
                print(f'PASS {fps} FPS: {len(baseline)} original windows on virtual', flush=True)
    assert transferred, 'Panel disable was not observed'
    assert probe.wait(timeout=5) == 0, 'Gliff probe failed'


@contextmanager
def open_session(host, pin, token, fps):
    for _ in range(30):
        with video.video_channel(host, pin, kind="interactive_open", max_fps=fps, client_token=token) as (tls, response):
            if response["type"] == "interactive_opened":
                yield tls
                return
            assert response.get("code") == "video_busy", response
        time.sleep(0.5)
    raise AssertionError("Previous video session did not finish")


def main():
    host, local_socket = sys.argv[1:]
    baseline = original_windows()
    assert len(baseline) >= 2
    panel = query('monitors', 'all')[0]
    status = video.security.local(local_socket, 'pair_status')
    assert not status['linked']
    pin = status['fingerprint']
    token = secrets.token_hex(32)
    consent = video.security.local(local_socket, 'pair_prepare')
    assert video.security.secure(host, pin, {'version': 1, 'type': 'pair', 'client_token': token,
                                            'pair_code': consent['pair_code']})['type'] == 'paired'
    try:
        for fps, width, height in [(30, 1440, 900), (60, 900, 1200)]:
            with open_session(host, pin, token, fps) as tls:
                tls.settimeout(20)
                with socket.socket() as listener:
                    listener.bind(('127.0.0.1', 0))
                    listener.listen(1)
                    listener.settimeout(10)
                    probe = subprocess.Popen(['gliff-probe', 'stream-bench', '--connect',
                                              f'127.0.0.1:{listener.getsockname()[1]}', '--seconds', '5',
                                              '--width', str(width), '--height', str(height), '--video', 'gpu'])
                    try:
                        wire, _ = listener.accept()
                        with wire:
                            wire.settimeout(20)
                            relay(probe, tls, wire, baseline, fps)
                    finally:
                        if probe.poll() is None:
                            probe.terminate()
                            probe.wait(timeout=5)
            def restored():
                monitors = query('monitors', 'all')
                return len(monitors) == 1 and monitors[0]['name'] == panel['name'] and monitors[0]['dpmsStatus'] \
                    and not monitors[0]['disabled'] and all(monitors[0][key] == panel[key]
                    for key in ('width', 'height', 'refreshRate', 'x', 'y', 'scale', 'transform', 'activeWorkspace')) \
                    and original_windows() == baseline
            wait_for(restored)
            print(f'PASS {fps} FPS: panel, active workspace and original window identities restored', flush=True)
            # Wait for the host to release the completed session slot.
            time.sleep(1)
    finally:
        video.security.local(local_socket, 'pair_revoke')


if __name__ == '__main__':
    main()
