#!/usr/bin/env python3
"""Verify a manual Omarchy lock terminates an active T14 session.

Requires an independently armed recovery, an open lid, and a user available
for local authentication afterward. No unlock is performed by this script.
"""
import importlib.util
from pathlib import Path
import secrets
import select
import socket
import subprocess
import sys
import time

spec = importlib.util.spec_from_file_location('lid', Path(__file__).with_name('t14-lid.py'))
lid = importlib.util.module_from_spec(spec)
spec.loader.exec_module(lid)
workspaces, video = lid.workspaces, lid.video


def main():
    host, local_socket = sys.argv[1:]
    assert not lid.lid_closed() and lid.unlocked() and not lid.guarded()
    baseline = workspaces.original_windows()
    panel = workspaces.query('monitors', 'all')[0]
    status = video.security.local(local_socket, 'pair_status')
    assert not status['linked']
    pin, token = status['fingerprint'], secrets.token_hex(32)
    consent = video.security.local(local_socket, 'pair_prepare')
    assert video.security.secure(host, pin, {'version': 1, 'type': 'pair', 'client_token': token,
                                            'pair_code': consent['pair_code']})['type'] == 'paired'
    try:
        with workspaces.open_session(host, pin, token, 30) as tls, socket.socket() as listener:
            tls.settimeout(15)
            listener.bind(('127.0.0.1', 0))
            listener.listen(1)
            listener.settimeout(10)
            probe = subprocess.Popen(['gliff-probe', 'stream-bench', '--connect',
                                      f'127.0.0.1:{listener.getsockname()[1]}', '--seconds', '25',
                                      '--width', '1440', '--height', '900', '--video', 'gpu'])
            locked = ended = False
            deadline = time.monotonic() + 20
            try:
                wire, _ = listener.accept()
                with wire:
                    wire.settimeout(15)
                    while time.monotonic() < deadline:
                        ready, _, _ = select.select([tls, wire], [], [], 0.05)
                        if tls in ready or tls.pending():
                            data = tls.recv(65536)
                            if not data:
                                ended = True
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
                        if not locked and lid.guarded():
                            lid.verify_virtual(baseline)
                            subprocess.run(['/usr/bin/omarchy-system-lock'], check=True, timeout=5)
                            workspaces.wait_for(lambda: not lid.unlocked())
                            locked = True
                            print('PASS manual Omarchy lock requested while interactive session active', flush=True)
                # The host may close after the local probe observes the ending.
                if not ended:
                    try:
                        ended = tls.recv(65536) == b''
                    except (ConnectionResetError, BrokenPipeError):
                        ended = True
                assert locked and ended, 'The lock did not terminate the channel'
            finally:
                if probe.poll() is None:
                    probe.terminate()
                probe.wait(timeout=5)
        print('PASS locked desktop terminated authenticated interactive transport', flush=True)
        def restored():
            monitors = workspaces.query('monitors', 'all')
            return len(monitors) == 1 and not monitors[0]['disabled'] and all(monitors[0][k] == panel[k] for k in
                   ('name', 'width', 'height', 'refreshRate', 'scale', 'activeWorkspace')) \
                and workspaces.original_windows() == baseline and not lid.guarded()
        workspaces.wait_for(restored)
        assert not lid.unlocked(), 'Desktop unexpectedly unlocked'
        for kind in ('interactive_open', 'video_open'):
            for _ in range(20):
                with video.video_channel(host, pin, kind=kind, max_fps=30, client_token=token) as (_, response):
                    if response.get('code') != 'video_busy':
                        assert response.get('code') == 'video_unavailable', response
                        print(f'PASS {kind} rejected while locked', flush=True)
                        break
                time.sleep(0.5)
            else:
                raise AssertionError('previous session did not finish')
        assert video.security.secure(host, pin, {'version': 1, 'type': 'authenticate', 'client_token': token})['type'] == 'authenticated'
        print('PASS original panel/workspaces restored; lock remains active and control authentication valid', flush=True)
    finally:
        video.security.local(local_socket, 'pair_revoke')


if __name__ == '__main__':
    main()
