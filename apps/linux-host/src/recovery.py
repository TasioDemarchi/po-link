"""Independent user-systemd recovery worker for an authenticated video session."""
import fcntl
import json
import shutil
import os
from pathlib import Path
import subprocess
import sys
import time


def current_instance(signature):
    instances = json.loads(subprocess.check_output(['hyprctl', 'instances', '-j'], timeout=5))
    if any(i['instance'] == signature for i in instances):
        return signature
    if len(instances) == 1:
        return instances[0]['instance']
    raise RuntimeError('No unambiguous live compositor')


def recover(signature):
    subprocess.run(['/usr/bin/python3', '-c', os.environ['PO_LINK_WORKSPACE_SCRIPT'],
                    'recover-pending', signature, 'gliff-1'], check=True)


def release_lid(signature, lease):
    marker = lease / 'lid'
    if marker.exists():
        directory = Path(marker.read_text())
        subprocess.run(['/usr/bin/python3', '-c', os.environ['PO_LINK_LID_SCRIPT'],
                        'release', signature, 'gliff-1', str(directory)], check=True)
        shutil.rmtree(directory, ignore_errors=True)


def startup(signature):
    # A prior watchdog may have been stopped or the user manager restarted.
    # Take all abandoned leases before modifying the desktop.
    runtime = Path(os.environ['XDG_RUNTIME_DIR'])
    for lease in runtime.glob('po-link-recovery-*-*'):
        lock = lease / 'transport.lock'
        if not lock.exists():
            continue
        with lock.open('rb') as transport:
            fcntl.flock(transport, fcntl.LOCK_EX | fcntl.LOCK_NB)
            recover(signature)
            release_lid(signature, lease)
            shutil.rmtree(lease)
    recover(signature)


def main():
    signature, lease_path = sys.argv[1:]
    if lease_path == 'startup':
        startup(signature)
        return
    lease = Path(lease_path)
    # The host holds the lease until the engine has exited. The engine also
    # inherits it, so a killed host cannot trigger recovery ahead of input teardown.
    with (lease / 'transport.lock').open('rb') as transport:
        if not (lease / 'ready').exists():
            recover(signature)
            (lease / 'ready').touch(mode=0o600)
        fcntl.flock(transport, fcntl.LOCK_EX)
        while True:
            try:
                current = current_instance(signature)
                recover(current)
                release_lid(current, lease)
                break
            except (subprocess.SubprocessError, RuntimeError, OSError, ValueError):
                print('Recovery pending; retrying after compositor becomes available', flush=True)
                time.sleep(3)
    # Release the lease only after recovery, including the conditional lid bind.
    for path in lease.iterdir():
        path.unlink()
    lease.rmdir()
    print('Independent recovery completed', flush=True)


if __name__ == '__main__':
    main()
