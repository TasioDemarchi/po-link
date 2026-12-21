"""Workspace transaction for the single-panel Omarchy session (Hyprland 0.57)."""
import base64
import fcntl
import json
import os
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


def groups(baseline):
    current = windows()
    result = {}
    for address, original in baseline['windows'].items():
        if address in current and current[address]['pid'] == original['pid']:
            result.setdefault(original['workspace'], set()).add(current[address]['workspace'])
    require(all(len(ids) == 1 for ids in result.values()), 'Original workspace split')
    found = {wanted: next(iter(ids)) for wanted, ids in result.items()}
    require(len(set(found.values())) == len(found), 'Original workspaces merged')
    return found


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
    temporary.write_text(json.dumps(baseline))
    os.replace(temporary, snapshot)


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
        current_id = groups(baseline).get(wanted, wanted)
        if any(w['id'] == current_id and w['monitor'] == panel for w in query('workspaces')):
            move(current_id, virtual)
    wait_for(transferred, 'Original windows not transferred')
    focus(groups(baseline).get(baseline['active'], baseline['active']))
    require(active(monitors().get(virtual)) and transferred(), 'Virtual output or transfer changed before disable')
    ipc('eval', f'hl.monitor({{ output = "{panel}", disabled = true }})')
    wait_for(lambda: not active(monitors().get(panel)) and active(monitors().get(virtual)),
             'Panel disable not confirmed')
    wait_for(transferred, 'Workspace transfer not retained')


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
    # Restore original IDs by surviving window identity. Resolve cycles with
    # a free temporary ID; never merge an unrelated workspace into a group.
    for _ in range(len(baseline['workspaces']) * 3 + 1):
        pending = {wanted: found for wanted, found in groups(baseline).items() if wanted != found}
        if not pending:
            break
        occupied = {w['id'] for w in query('workspaces')}
        wanted = next((w for w in pending if w not in occupied), None)
        if wanted is None:
            source = next(iter(pending))
            destination = max(occupied | set(pending)) + 1
        else:
            source, destination = pending[wanted], wanted
        ipc('dispatch', f'hl.dsp.workspace.change_id({{ workspace = "{source}", id = {destination} }})')
    require(all(w == found for w, found in groups(baseline).items()), 'Original workspace IDs not restored')
    focus(baseline['active'])
    require(physical(), 'Physical panel unavailable before virtual removal')
    require(not any(w['monitor'] == virtual and w['windows'] for w in query('workspaces')),
            'Virtual still contains windows')
    if virtual in monitors():
        ipc('output', 'remove', virtual)
    wait_for(lambda: virtual not in monitors(), 'Virtual output still present')
    time.sleep(0.5)
    # Preserve unrelated edits. Omarchy may remember our temporary output.
    paths = files()
    for p in paths:
        expected = base64.b64decode(baseline['files'][str(p)])
        present = p.read_bytes()
        if p == paths[2] and present != expected:
            candidate = b''.join(line for line in present.splitlines(keepends=True)
                                 if not line.endswith(b'\t\t' + virtual.encode() + b'\n'))
            require(candidate == expected, 'Unrelated monitor workspace state changed')
            # Replace atomically so an interrupted write cannot truncate Omarchy state.
            with tempfile.NamedTemporaryFile(dir=p.parent, prefix='.po-link-', delete=False) as temporary:
                temporary.write(candidate)
                replacement = Path(temporary.name)
            try:
                replacement.chmod(p.stat().st_mode & 0o777)
                require(p.read_bytes() == present, 'Monitor workspace state changed during recovery')
                os.replace(replacement, p)
            finally:
                replacement.unlink(missing_ok=True)
        else:
            require(present == expected, 'Original configuration or monitor state changed')
    ipc('reload', 'config-only')
    time.sleep(0.5)
    require(physical() and virtual not in monitors(), 'Monitor state changed after reload')
    require(all(w == found for w, found in groups(baseline).items()), 'Workspace IDs changed after reload')
    current = windows()
    require(all(current[a]['monitor'] == monitors()[panel]['id'] for a, w in baseline['windows'].items()
                if a in current and current[a]['pid'] == w['pid']), 'Original windows on wrong panel')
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
    folder = Path(os.environ['XDG_RUNTIME_DIR']) / 'po-link-workspaces'
    folder.mkdir(mode=0o700, exist_ok=True)
    snapshot = folder / (signature + '.json')
    with (folder / (signature + '.lock')).open('a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        if action == 'prepare':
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
