"""Workspace transaction for the single-panel Omarchy session (Hyprland 0.57)."""
import base64
import fcntl
import json
import os
import re
from pathlib import Path
import subprocess
import tempfile
import sys
import time


def command(*args):
    return subprocess.run(args, check=True, text=True, capture_output=True, timeout=5).stdout.strip()


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def hypr(*args):
    return command('hyprctl', '--instance', signature, *args)


def query(*args):
    return json.loads(hypr('-j', *args))


def ipc(*args):
    require(hypr(*args) == 'ok', 'Hyprland rejected ' + args[0])


def monitors():
    return {m['name']: m for m in query('monitors', 'all')}


def active(m):
    return m and not m['disabled'] and m['dpmsStatus']


def mode(m):
    return {k: m[k] for k in ('width', 'height', 'refreshRate', 'x', 'y', 'scale', 'transform')}


def windows():
    return {c['address']: {'pid': c['pid'], 'workspace': c['workspace']['id'], 'monitor': c['monitor']}
            for c in query('clients') if c['mapped']}


def survivors(baseline):
    current = windows()
    return {address: current[address] for address, original in baseline['windows'].items()
            if address in current and current[address]['pid'] == original['pid']}


def groups(baseline):
    result = {}
    for address, window in survivors(baseline).items():
        result.setdefault(baseline['windows'][address]['workspace'], set()).add(window['workspace'])
    if any(len(ids) != 1 for ids in result.values()):
        return None
    found = {wanted: next(iter(ids)) for wanted, ids in result.items()}
    return found if len(set(found.values())) == len(found) else None


def original_positions(baseline, panel):
    return all(w['workspace'] == baseline['windows'][address]['workspace'] and w['monitor'] == panel
               for address, w in survivors(baseline).items())


def restore_positions(baseline, panel):
    # Preserve whole workspaces when their original identities still agree.
    # A user may have split or merged them, or opened a window in an ID now
    # occupied by an unrelated workspace. Restore individual surviving windows
    # in those cases, leaving other windows and their workspaces intact.
    for _ in range(len(baseline['workspaces']) * 3 + 1):
        found = groups(baseline)
        if found is None:
            break
        pending = {wanted: current for wanted, current in found.items() if wanted != current}
        if not pending:
            break
        occupied = {w['id'] for w in query('workspaces')}
        wanted = next((w for w in pending if w not in occupied), None)
        if wanted is None:
            if not set(pending).issubset(pending.values()):
                break
            source = next(iter(pending.values()))
            destination = max(occupied | set(pending)) + 1
        else:
            source, destination = pending[wanted], wanted
        ipc('dispatch', f'hl.dsp.workspace.change_id({{ workspace = "{source}", id = {destination} }})')
    for address in survivors(baseline):
        wanted = baseline['windows'][address]['workspace']
        # Re-read immediately before moving: a closed/reused address is not ours.
        current = survivors(baseline).get(address)
        if current and current['workspace'] != wanted:
            require(address.startswith('0x') and all(c in '0123456789abcdefABCDEF' for c in address[2:]),
                    'Invalid window identity')
            ipc('dispatch', f'hl.dsp.window.move({{ workspace = "{wanted}", follow = false, window = "address:{address}" }})')
    wait_for(lambda: original_positions(baseline, panel), 'Original window positions not restored')


def move(workspace, target):
    ipc('dispatch', f'hl.dsp.workspace.move({{ workspace = "{workspace}", monitor = "{target}" }})')


def focus(workspace):
    ipc('dispatch', f'hl.dsp.focus({{ workspace = "{workspace}" }})')


def wait_for(predicate, message):
    for _ in range(30):
        if predicate():
            return
        time.sleep(0.1)
    raise RuntimeError(message)


def files():
    config = Path(os.environ.get('XDG_CONFIG_HOME', Path.home() / '.config')) / 'hypr'
    state = Path(os.environ.get('XDG_STATE_HOME', Path.home() / '.local/state')) / 'omarchy/monitors'
    return [config / 'monitors.lua', config / 'hyprland.lua', state / 'workspaces',
            state / 'workspaces-merged', state / 'scaling']


def prepare():
    require(not snapshot.exists(), 'Outstanding workspace recovery; recover it first')
    before = monitors()
    require(len(before) == 1, 'Expected a single physical panel')
    panel, m = next(iter(before.items()))
    require(panel.startswith(('eDP', 'LVDS', 'DSI')) and active(m), 'Internal panel unavailable')
    require(virtual not in before and not m['specialWorkspace'].get('id'), 'Unsupported monitor or special workspace')
    workspaces = query('workspaces')
    require(all(w['id'] > 0 and w['name'] == str(w['id']) and w['monitor'] == panel
                for w in workspaces), 'Expected ordinary numbered workspaces')
    original = windows()
    require(all(w['workspace'] > 0 and w['monitor'] == m['id'] for w in original.values()),
            'Unsupported window placement')
    paths = files()
    require(not paths[3].read_bytes(), 'Existing merged workspaces')
    baseline = {'panel': panel, 'mode': mode(m), 'virtual': virtual,
                'active': m['activeWorkspace']['id'], 'windows': original,
                'panel_identity': m['description'],
                'workspaces': [w['id'] for w in workspaces],
                'focus': query('activewindow').get('address'),
                'files': {str(p): base64.b64encode(p.read_bytes()).decode() for p in paths}}
    temporary = snapshot.with_suffix('.tmp')
    with temporary.open('w') as stream:
        json.dump(baseline, stream)
        stream.flush()
        os.fsync(stream.fileno())
    os.replace(temporary, snapshot)
    fd = os.open(snapshot.parent, os.O_RDONLY | os.O_DIRECTORY)
    try:
        os.fsync(fd)
    finally:
        os.close(fd)


def enter(baseline):
    panel = baseline['panel']
    before = monitors()
    output = before.get(virtual)
    require(active(output) and output['hardwareDetails']['backend'] == 'headless', 'Virtual output unavailable')
    require(set(before) == {panel, virtual}, 'Unexpected monitor change')
    require(before[panel]['description'] == baseline['panel_identity'], 'Physical panel identity changed')
    original = baseline['windows']
    current = windows()
    require(all(a in current and current[a]['pid'] == w['pid'] for a, w in original.items()),
            'Original window changed during setup')
    def transferred():
        current = windows()
        return (all(a in current and current[a]['pid'] == w['pid'] for a, w in original.items())
                and all(w['monitor'] == output['id'] for w in current.values()))
    if before[panel]['disabled']:
        require(transferred(), 'Incomplete previous transfer')
        return
    require(active(before.get(panel)), 'Physical panel unavailable')
    for wanted in baseline['workspaces']:
        found = groups(baseline)
        require(found is not None, 'Original workspace changed during setup')
        current_id = found.get(wanted, wanted)
        if any(w['id'] == current_id and w['monitor'] == panel for w in query('workspaces')):
            move(current_id, virtual)
    wait_for(transferred, 'Original windows not transferred')
    found = groups(baseline)
    require(found is not None, 'Original workspace changed during setup')
    focus(found.get(baseline['active'], baseline['active']))
    require(active(monitors().get(virtual)) and transferred(), 'Virtual output or transfer changed before disable')
    ipc('eval', f'hl.monitor({{ output = "{panel}", disabled = true }})')
    wait_for(lambda: not active(monitors().get(panel)) and active(monitors().get(virtual)),
             'Panel disable not confirmed')
    wait_for(transferred, 'Workspace transfer not retained')


def restored_state(name, expected, present, virtual):
    if present == expected:
        return expected

    identity = re.escape(virtual.encode())
    if name == 'workspaces':
        record = rb'[0-9]+\t\t' + identity + rb'\n'
        candidate = b''.join(line for line in present.splitlines(keepends=True)
                             if not re.fullmatch(record, line))
    elif name == 'workspaces-merged':
        record = rb'[1-9][0-9]*\t[1-9][0-9]*\t' + identity + rb'\n'
        candidate = b''.join(line for line in present.splitlines(keepends=True)
                             if not re.fullmatch(record, line))
    elif name == 'scaling':
        # Omarchy appends an audit line for each scaling action. Only discard
        # complete entries added for this temporary output after the snapshot.
        record = (rb'at=[^\t\n]+\trequested=[^\t\n]+\tcurrent=[^\t\n]+'
                  rb'\tnew=[^\t\n]+\tmonitor=' + identity +
                  rb'\tpid=[0-9]+\tppid=[0-9]+\tparent=[^\t\n]*'
                  rb'\tgppid=[0-9]*\tgrandparent=[^\t\n]*\n')
        require(present.startswith(expected) and (not expected or expected.endswith(b'\n')),
                'Original scaling history changed')
        appended = present[len(expected):].splitlines(keepends=True)
        require(all(re.fullmatch(record, line) for line in appended),
                'Unrelated scaling history changed')
        candidate = expected
    else:
        raise RuntimeError('Original configuration or monitor state changed')

    require(candidate == expected, 'Unrelated monitor workspace state changed')
    return candidate


def restore_state_files(paths, baseline):
    # Verify every file before replacing anything. Keep unrelated changes and
    # leave the recovery snapshot pending if the contents cannot be attributed.
    changes = []
    for path in paths:
        expected = base64.b64decode(baseline['files'][str(path)])
        present = path.read_bytes()
        candidate = restored_state(path.name, expected, present, baseline['virtual'])
        if candidate != present:
            changes.append((path, present, candidate))

    for path, present, candidate in changes:
        with tempfile.NamedTemporaryFile(dir=path.parent, prefix='.po-link-', delete=False) as temporary:
            temporary.write(candidate)
            temporary.flush()
            os.fsync(temporary.fileno())
            replacement = Path(temporary.name)
        try:
            replacement.chmod(path.stat().st_mode & 0o777)
            require(path.read_bytes() == present, 'Monitor state changed during recovery')
            os.replace(replacement, path)
        finally:
            replacement.unlink(missing_ok=True)


def restore(baseline):
    panel = baseline['panel']
    original = baseline['mode']
    before = monitors()
    require(panel in before and before[panel]['description'] == baseline['panel_identity'],
            'Physical panel identity changed')
    require(virtual not in before or before[virtual]['hardwareDetails']['backend'] == 'headless',
            'Virtual output identity changed')
    ipc('eval', f'hl.monitor({{ output = "{panel}", disabled = false, '
        f'mode = "{original["width"]}x{original["height"]}@{original["refreshRate"]}", '
        f'position = "{original["x"]}x{original["y"]}", scale = {original["scale"]}, '
        f'transform = {original["transform"]} }})')
    wait_for(lambda: panel in monitors() and not monitors()[panel]['disabled'], 'Physical panel did not enable')
    ipc('dispatch', f'hl.dsp.dpms({{ action = "enable", monitor = "{panel}" }})')
    def physical():
        m = monitors().get(panel)
        return active(m) and mode(m) == original
    wait_for(physical, 'Physical mode not restored')
    time.sleep(0.5)
    # Move all workspaces, including those created during the session.
    for w in query('workspaces'):
        if w['monitor'] == virtual:
            require(w['id'] > 0 and w['name'] == str(w['id']), 'Unsupported remote workspace; panel restored')
            move(w['id'], panel)
    restore_positions(baseline, monitors()[panel]['id'])
    focus(baseline['active'])
    require(physical(), 'Physical panel unavailable before virtual removal')
    require(not any(w['monitor'] == virtual and w['windows'] for w in query('workspaces')),
            'Virtual still contains windows')
    print('Physical panel verified before virtual removal', file=sys.stderr, flush=True)
    if virtual in monitors():
        ipc('output', 'remove', virtual)
    wait_for(lambda: virtual not in monitors(), 'Virtual output still present')
    time.sleep(0.5)
    # The physical panel and its workspaces are restored. Remove only
    # records attributable to the temporary output, then verify the snapshot.
    paths = files()
    restore_state_files(paths, baseline)
    ipc('reload', 'config-only')
    time.sleep(0.5)
    require(physical() and virtual not in monitors(), 'Monitor state changed after reload')
    require(original_positions(baseline, monitors()[panel]['id']), 'Original window positions changed after reload')
    current = survivors(baseline)
    if baseline['focus'] in current and current[baseline['focus']]['workspace'] == baseline['active']:
        ipc('dispatch', f'hl.dsp.focus({{ window = "address:{baseline["focus"]}" }})')
    require(all(p.read_bytes() == base64.b64decode(baseline['files'][str(p)]) for p in paths),
            'Configuration changed after reload')
    require(monitors()[panel]['activeWorkspace']['id'] == baseline['active'], 'Active workspace not restored')
    require(not hypr('configerrors'), 'Hyprland configuration error')
    snapshot.unlink()


def main():
    global signature, virtual, snapshot
    action, signature, virtual = sys.argv[1:]
    require(Path(signature).name == signature and signature not in ('', '.', '..'), 'Invalid Hyprland instance')
    require(virtual.startswith('gliff-') and virtual[6:].isdigit(), 'Invalid virtual output')
    folder = Path(os.environ.get('XDG_STATE_HOME', Path.home() / '.local/state')) / 'po-link-workspaces'
    folder.mkdir(mode=0o700, parents=True, exist_ok=True)
    require(folder.stat().st_uid == os.getuid() and folder.stat().st_mode & 0o077 == 0,
            'Workspace recovery directory must be private')
    snapshot = folder / (signature + '.json')
    with (folder / 'transaction.lock').open('a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        if action == 'recover-pending':
            # A restarted compositor cannot preserve the previous window addresses.
            # Recover only the persistent Omarchy state after verifying the new panel.
            for pending in sorted(folder.glob('*.json')):
                baseline = json.loads(pending.read_text())
                virtual = baseline['virtual']
                snapshot = pending
                if pending.stem != signature:
                    require(not any(i['instance'] == pending.stem for i in json.loads(command('hyprctl', 'instances', '-j'))),
                            'Another compositor still owns recovery')
                    require(set(monitors()) == {baseline['panel']}, 'New compositor panel unavailable')
                    require(active(monitors()[baseline['panel']]), 'New compositor panel inactive')
                    # Window identities from a previous compositor are invalid.
                    baseline['windows'] = {}
                    baseline['focus'] = None
                    baseline['active'] = monitors()[baseline['panel']]['activeWorkspace']['id']
                restore(baseline)
            return
        if action == 'prepare':
            require(not any(folder.glob('*.json')), 'Outstanding workspace recovery')
            prepare()
        elif action == 'recover' and not snapshot.exists():
            return
        else:
            baseline = json.loads(snapshot.read_text())
            require(baseline['virtual'] == virtual, 'Workspace transaction belongs to another output')
            if action == 'enter':
                enter(baseline)
            elif action == 'recover':
                restore(baseline)
            else:
                raise RuntimeError('Unknown workspace action')


if __name__ == '__main__':
    try:
        main()
    except Exception as error:
        print(f'Workspace transaction failed: {error}', file=sys.stderr)
        sys.exit(1)
