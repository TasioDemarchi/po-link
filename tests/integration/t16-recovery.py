#!/usr/bin/env python3
"""Native recovery fault matrix. Requires an isolated host and an armed fallback timer."""
import importlib.util
import json
import os
from pathlib import Path
import secrets
import select
import signal
import socket
import subprocess
import sys
import time

spec = importlib.util.spec_from_file_location('t13', Path(__file__).with_name('t13-workspaces.py'))
t13 = importlib.util.module_from_spec(spec)
spec.loader.exec_module(t13)
video = t13.video


def command(*args):
    return subprocess.check_output(args, text=True).strip()


def wait_for(predicate, timeout=30):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if predicate():
            return
        time.sleep(0.1)
    raise AssertionError('Recovery deadline expired')


def main():
    host, control, binary, engine, unit, *faults = sys.argv[1:]
    faults = faults or ['engine-kill', 'host-kill', 'pending-restart']
    directory = Path(control).parent
    panel = t13.query('monitors', 'all')[0]
    baseline = t13.original_windows()
    def devices():
        current = t13.query('devices')
        return {kind: sorted(device['name'] for device in current[kind]) for kind in ('keyboards', 'mice')}
    original_devices = devices()
    def redistribute(kind):
        # The original baseline has at least two windows in one workspace and
        # another original workspace. Move only known surviving identities.
        groups = {}
        for address, (_, workspace) in baseline.items():
            groups.setdefault(workspace, []).append(address)
        source = next((addresses for addresses in groups.values() if len(addresses) >= 2), None)
        assert source and len(groups) >= 2, 'Redistribution needs a split-capable baseline'
        current = t13.original_windows()
        address = source[0]
        if kind == 'split':
            occupied = {w['id'] for w in t13.query('workspaces')}
            target = max(occupied) + 1
        else:
            other = next(addresses[0] for addresses in groups.values() if addresses != source)
            target = current[other][1]
        assert current[address][1] != target
        assert command('hyprctl', 'dispatch', f'hl.dsp.window.move({{ workspace = "{target}", follow = false, window = "address:{address}" }})') == 'ok'
        wait_for(lambda: t13.original_windows()[address][1] == target)
        changed = t13.original_windows()
        assert all(changed[a][0] == pid for a, (pid, _) in baseline.items())
        assert changed[address][1] != changed[source[1]][1]
        print(f'PASS {kind}: original identities redistributed on virtual', flush=True)
    assert len(baseline) >= 2 and panel['name'] == 'eDP-1'
    state = Path.home() / '.local/state/omarchy/monitors'
    config = Path.home() / '.config/hypr'
    files = {p: p.read_bytes() for p in (config / 'monitors.lua', config / 'hyprland.lua',
             state / 'workspaces', state / 'workspaces-merged', state / 'scaling')}
    runtime = Path(os.environ['XDG_RUNTIME_DIR'])
    snapshots = Path.home() / '.local/state/po-link-workspaces'
    token = secrets.token_hex(32)

    def start_host():
        subprocess.run(['systemd-run', '--user', '--collect', '--unit', unit,
                        '--property=KillMode=mixed', '--property=TimeoutStopSec=60s',
                        '--setenv=PO_LINK_VIDEO_ENGINE=' + engine,
                        '--setenv=HYPRLAND_INSTANCE_SIGNATURE=' + os.environ['HYPRLAND_INSTANCE_SIGNATURE'],
                        '--setenv=XDG_RUNTIME_DIR=' + str(runtime), binary, '--inhibit-lid',
                        '--socket', control, '--lan', host + '/22', '--state-dir', str(directory / 'state')], check=True)
        def ready():
            try:
                return video.security.local(control, 'pair_status').get('type') == 'pair_status'
            except (OSError, ValueError):
                return False
        wait_for(ready)

    def restored():
        monitors = t13.query('monitors', 'all')
        return (len(monitors) == 1 and monitors[0]['name'] == panel['name'] and
                all(monitors[0][k] == panel[k] for k in ('width', 'height', 'refreshRate', 'scale', 'x', 'y', 'transform', 'dpmsStatus')) and
                monitors[0]['activeWorkspace']['id'] == panel['activeWorkspace']['id'] and
                t13.original_windows() == baseline and devices() == original_devices and all(p.read_bytes() == data for p, data in files.items()) and
                not list(snapshots.glob('*.json')) and not list(runtime.glob('po-link-lid-*')) and
                subprocess.run(['systemctl', '--user', 'is-active', '--quiet', 'po-link-recovery']).returncode != 0)

    def active():
        outputs = t13.query('monitors', 'all')
        return any(m['name'] == panel['name'] and m['disabled'] for m in outputs)

    start_host()
    pin = video.security.local(control, 'pair_status')['fingerprint']
    consent = video.security.local(control, 'pair_prepare')
    assert video.security.secure(host, pin, {'version': 1, 'type': 'pair', 'client_token': token,
           'pair_code': consent['pair_code']})['type'] == 'paired'
    try:
        for fault in faults:
            redistribution = fault.split('-')[0] if fault.startswith(('split-', 'merge-')) else None
            normal_close = fault.endswith('-close')
            kill_engine = fault in ('engine-kill', 'lid-kill') or bool(redistribution and fault.endswith('-kill'))
            with t13.open_session(host, pin, token, 30) as tls, socket.socket() as listener:
                listener.bind(('127.0.0.1', 0))
                listener.listen(1)
                listener.settimeout(10)
                probe = subprocess.Popen(['gliff-probe', 'stream-bench', '--connect',
                                          '127.0.0.1:' + str(listener.getsockname()[1]), '--seconds', '5' if normal_close else '100',
                                          '--width', '1440', '--height', '900', '--video', 'gpu'])
                try:
                    wire, _ = listener.accept()
                    with wire:
                        deadline = time.monotonic() + 15
                        while not (active() and all(len(devices()[kind]) > len(original_devices[kind]) for kind in original_devices)):
                            assert time.monotonic() < deadline, 'Virtual output/input devices not active'
                            readable, _, _ = select.select([tls, wire], [], [], 0.05)
                            if tls in readable or tls.pending():
                                data = tls.recv(65536)
                                assert data
                                wire.sendall(data)
                            if wire in readable:
                                data = wire.recv(65536)
                                assert data
                                tls.sendall(data)
                        assert list(snapshots.glob('*.json'))
                        assert command('systemctl', '--user', 'is-active', 'po-link-recovery') == 'active'
                        host_pid = int(command('systemctl', '--user', 'show', '-p', 'MainPID', '--value', unit))
                        if redistribution:
                            redistribute(redistribution)
                        if fault == 'lid-kill':
                            deadline = time.monotonic() + 75
                            notified = False
                            while time.monotonic() < deadline:
                                if not notified and any(b['description'] == 'po-link authenticated lid continuity'
                                                        for b in t13.query('binds')):
                                    print('READY close physical lid', flush=True)
                                    notified = True
                                states = [p.read_text() for p in Path('/proc/acpi/button/lid').glob('*/state')]
                                if notified and any('closed' in state for state in states):
                                    print('PASS physical lid closure observed before engine kill', flush=True)
                                    break
                                readable, _, _ = select.select([tls, wire], [], [], 0.05)
                                if tls in readable or tls.pending():
                                    data = tls.recv(65536)
                                    assert data
                                    wire.sendall(data)
                                if wire in readable:
                                    data = wire.recv(65536)
                                    assert data
                                    tls.sendall(data)
                            else:
                                raise AssertionError('Physical lid closure not observed')
                        if normal_close:
                            # Let the native probe send Bye and exit normally.
                            t13.relay(probe, tls, wire, baseline, 30)
                        elif kill_engine:
                            children = Path(f'/proc/{host_pid}/task/{host_pid}/children').read_text().split()
                            pids = [int(pid) for pid in children if Path(f'/proc/{pid}/comm').read_text().strip() == 'gliff-server']
                            assert len(pids) == 1
                            os.kill(pids[0], signal.SIGKILL)
                        else:
                            if fault == 'pending-restart':
                                subprocess.run(['systemctl', '--user', 'stop', 'po-link-recovery'], check=True)
                            os.kill(host_pid, signal.SIGKILL)
                finally:
                    if probe.poll() is None:
                        probe.kill()
                    probe.wait()
            if fault == 'lid-kill':
                def secured():
                    lock = json.loads(command('omarchy-shell', 'lock', 'status'))
                    outputs = t13.query('monitors', 'all')
                    return (lock['locked'] and lock['secure'] and len(outputs) == 1
                            and outputs[0]['name'] == panel['name'] and not outputs[0]['disabled']
                            and not list(snapshots.glob('*.json')))
                wait_for(secured)
                assert any('closed' in p.read_text() for p in Path('/proc/acpi/button/lid').glob('*/state'))
                print('PASS secure lock and physical panel restored with lid still closed', flush=True)
                print('READY reopen physical lid; unlock only after lock is verified', flush=True)
                wait_for(lambda: not any('closed' in p.read_text() for p in Path('/proc/acpi/button/lid').glob('*/state')), 90)
            if not normal_close and not kill_engine:
                wait_for(lambda: subprocess.run(['systemctl', '--user', 'is-active', '--quiet', unit]).returncode != 0)
                if fault == 'pending-restart':
                    assert list(snapshots.glob('*.json')), 'Pending recovery was not preserved'
                start_host()
            wait_for(restored)
            assert video.security.secure(host, pin, {'version': 1, 'type': 'authenticate',
                   'client_token': token})['type'] == 'authenticated'
            if fault == 'lid-kill':
                wait_for(lambda: not json.loads(command('omarchy-shell', 'lock', 'status'))['locked'], 90)
            # Every scenario must permit a fresh authenticated video session.
            with t13.open_session(host, pin, token, 30):
                pass
            wait_for(restored)
            print('PASS ' + fault + ': physical panel, original application identities, files, input devices, lease and authenticated restart', flush=True)
    finally:
        try:
            video.security.local(control, 'pair_revoke')
        except OSError:
            pass
        subprocess.run(['systemctl', '--user', 'stop', unit], check=False)


if __name__ == '__main__':
    main()
