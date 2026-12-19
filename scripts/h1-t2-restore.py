#!/usr/bin/env python3
"""Native, bounded H1 T2 probe for the single-panel Omarchy notebook."""
import json
import os
import pathlib
import subprocess
import sys
import tempfile
import time

PANEL = 'eDP-1'
VIRTUAL = 'PO-LINK-T2'
UNIT = 'po-link-h1-t2-recovery'
STATE = pathlib.Path(os.environ.get('XDG_STATE_HOME', pathlib.Path.home() / '.local/state')) / 'omarchy/monitors'


def command(*args):
    return subprocess.run(args, check=True, text=True, capture_output=True, timeout=8).stdout.strip()


def hypr(*args):
    return command('hyprctl', '--instance', os.environ['HYPRLAND_INSTANCE_SIGNATURE'], *args)


def query(*args):
    return json.loads(hypr('-j', *args))


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def ipc(*args):
    reply = hypr(*args)
    require(reply == 'ok', f'IPC error: {reply}')


def monitors():
    return {m['name']: m for m in query('monitors', 'all')}


def active(monitor):
    return monitor is not None and not monitor['disabled'] and monitor['dpmsStatus']


def mode(monitor):
    return {key: monitor[key] for key in ('width', 'height', 'refreshRate', 'x', 'y', 'scale', 'transform')}


def windows():
    return {c['address']: {'pid': c['pid'], 'workspace': c['workspace']['id'], 'monitor': c['monitor']}
            for c in query('clients') if c['mapped']}


def groups(baseline):
    result = {}
    for address, info in baseline['windows'].items():
        result.setdefault(info['workspace'], []).append(address)
    return result


def locate(baseline, addresses):
    current = windows()
    for address in addresses:
        require(address in current and current[address]['pid'] == baseline['windows'][address]['pid'],
                'Original application window disappeared or changed process')
    ids = {current[address]['workspace'] for address in addresses}
    require(len(ids) == 1, 'Original workspace split')
    return ids.pop()


def verify_windows(baseline, target, original_ids=False):
    current = windows()
    target_id = monitors()[target]['id']
    require(current.keys() == baseline['windows'].keys(), 'Window set changed')
    for workspace, addresses in groups(baseline).items():
        found = locate(baseline, addresses)
        require(all(current[a]['monitor'] == target_id for a in addresses), 'Window on wrong monitor')
        require(not original_ids or found == workspace, 'Original workspace ID not restored')
    print(f'{len(current)} original windows verified on {target}', flush=True)


def move_workspace(workspace, target):
    ipc('dispatch', f'hl.dsp.workspace.move({{ workspace = "{workspace}", monitor = "{target}" }})')


def lid_closed():
    value = command('busctl', 'get-property', 'org.freedesktop.login1', '/org/freedesktop/login1',
                    'org.freedesktop.login1.Manager', 'LidClosed')
    require(value in ('b true', 'b false'), 'Unknown lid state')
    return value == 'b true'


def observe_lid(baseline, deadline):
    print('Waiting for physical lid close and reopen', flush=True)
    saw_closed = False
    while time.monotonic() < deadline:
        closed = lid_closed()
        if closed and not saw_closed:
            current = monitors()
            require(VIRTUAL in current and not current[VIRTUAL]['disabled'], 'Virtual output missing with lid closed')
            verify_windows(baseline, VIRTUAL)
            print(f'Lid closed, IPC responding, virtual DPMS={current[VIRTUAL]["dpmsStatus"]}', flush=True)
            saw_closed = True
        if saw_closed and not closed:
            verify_windows(baseline, VIRTUAL)
            print('Lid reopened; original windows preserved', flush=True)
            return True
        time.sleep(0.5)
    return False


def recover(snapshot):
    baseline = json.loads(snapshot.read_text())
    original = baseline['panel']
    # Recover physical access first, regardless of downstream workspace issues.
    ipc('eval', f'hl.monitor({{ output = "{PANEL}", disabled = false, '
        f'mode = "{original["width"]}x{original["height"]}@{original["refreshRate"]}", '
        f'position = "{original["x"]}x{original["y"]}", scale = {original["scale"]}, '
        f'transform = {original["transform"]} }})')
    time.sleep(0.7)
    ipc('dispatch', f'hl.dsp.dpms({{ action = "enable", monitor = "{PANEL}" }})')
    time.sleep(0.4)
    panel = monitors().get(PANEL)
    require(active(panel) and mode(panel) == original, 'Original physical mode was not restored; keep virtual output')
    print('Physical panel restored and verified before virtual removal', flush=True)

    # Follow the original windows, since Omarchy may renumber workspaces.
    for workspace, addresses in groups(baseline).items():
        current_id = locate(baseline, addresses)
        current = windows()
        if any(current[a]['monitor'] != panel['id'] for a in addresses):
            move_workspace(current_id, PANEL)
    # Restore free destinations first. If a cycle remains, temporarily move
    # one whole workspace to an unused ID, never merge the original groups.
    for _ in range(len(groups(baseline)) * 2):
        pending = {workspace: locate(baseline, addresses) for workspace, addresses in groups(baseline).items()}
        pending = {wanted: current for wanted, current in pending.items() if wanted != current}
        if not pending:
            break
        occupied = {w['id']: w for w in query('workspaces')}
        free = next((wanted for wanted in pending if wanted not in occupied), None)
        if free is not None:
            current_id, destination = pending[free], free
        else:
            require(set(pending).issubset(pending.values()), 'Original workspace occupied by unrelated workspace')
            current_id = next(iter(pending.values()))
            destination = max(*occupied, *pending) + 1
        ipc('dispatch', f'hl.dsp.workspace.change_id({{ workspace = "{current_id}", id = {destination} }})')
    verify_windows(baseline, PANEL, original_ids=True)
    ipc('dispatch', f'hl.dsp.focus({{ workspace = "{baseline["active_workspace"]}" }})')
    require(active(monitors().get(PANEL)), 'Physical panel became unavailable; keep virtual output')
    if VIRTUAL in monitors():
        ipc('output', 'remove', VIRTUAL)
    time.sleep(0.5)
    require(VIRTUAL not in monitors(), 'Virtual output still present')

    # Omarchy remembers monitor identities. Only remove our test row if the
    # result equals the exact pre-test bytes. Preserve any unrelated change.
    original_state = (snapshot.parent / 'workspaces').read_bytes()
    state = STATE / 'workspaces'
    current_state = state.read_bytes()
    if current_state != original_state:
        candidate = b''.join(line for line in current_state.splitlines(keepends=True)
                             if not line.endswith(b'\t\tPO-LINK-T2\n'))
        require(candidate == original_state, 'Unexpected monitor workspace state change')
        state.write_bytes(candidate)
    require((STATE / 'workspaces-merged').read_bytes() == (snapshot.parent / 'workspaces-merged').read_bytes(),
            'Unexpected merged workspace state change')
    ipc('reload', 'config-only')
    time.sleep(0.5)
    require(state.read_bytes() == original_state, 'Workspace state not restored after reload')
    require(mode(monitors()[PANEL]) == original and active(monitors()[PANEL]), 'Physical panel changed after reload')
    verify_windows(baseline, PANEL, original_ids=True)
    require(not hypr('configerrors'), 'Hyprland config errors')
    (snapshot.parent / 'recovered').write_text('ok\n')
    print('Recovery completed', flush=True)


def run(lid_test=False):
    before = monitors()
    require(set(before) == {PANEL} and active(before[PANEL]), 'Expected exactly one active internal panel')
    require(not lid_closed(), 'Open the lid before testing')
    if lid_test:
        require('po-link-T2' in command('systemd-inhibit', '--list', '--no-pager'), 'Lid inhibitor missing')
    baseline = {'panel': mode(before[PANEL]), 'active_workspace': before[PANEL]['activeWorkspace']['id'],
                'windows': windows()}
    require(bool(baseline['windows']), 'Expected real application windows')
    require(all(info['workspace'] > 0 and info['monitor'] == before[PANEL]['id'] for info in baseline['windows'].values()),
            'Expected normal occupied workspaces on the internal panel')
    require(not (STATE / 'workspaces-merged').read_bytes(), 'Existing merged workspaces: stop before testing')
    folder = pathlib.Path(tempfile.mkdtemp(prefix='po-link-t2-'))
    snapshot = folder / 'baseline.json'
    snapshot.write_text(json.dumps(baseline))
    for name in ('workspaces', 'workspaces-merged'):
        (folder / name).write_bytes((STATE / name).read_bytes())
    print(f'Local recovery snapshot: {snapshot}', flush=True)
    # Arm recovery before any monitor/workspace mutation. The timer runs in
    # the user manager, independent of this process and the physical screen.
    delay = 55 if lid_test else 25
    command('systemd-run', '--user', f'--unit={UNIT}', f'--on-active={delay}s', '--timer-property=AccuracySec=1s',
            f'--setenv=HYPRLAND_INSTANCE_SIGNATURE={os.environ["HYPRLAND_INSTANCE_SIGNATURE"]}',
            f'--setenv=XDG_STATE_HOME={STATE.parent.parent}', '--collect', '/usr/bin/python3',
            str(pathlib.Path(__file__).resolve()), 'recover', str(snapshot))
    require(command('systemctl', '--user', 'is-active', f'{UNIT}.timer') == 'active', 'Recovery timer not armed')
    deadline = time.monotonic() + delay
    try:
        ipc('output', 'create', 'headless', VIRTUAL)
        ipc('eval', f'hl.monitor({{ output = "{VIRTUAL}", mode = "3440x1440@60", position = "auto", scale = 1 }})')
        current = monitors()
        virtual = current.get(VIRTUAL)
        require(active(virtual) and virtual['hardwareDetails']['backend'] == 'headless'
                and (virtual['width'], virtual['height'], virtual['refreshRate']) == (3440, 1440, 60),
                'Virtual output not verified')
        require(active(current.get(PANEL)), 'Physical panel unexpectedly unavailable')
        for workspace, addresses in groups(baseline).items():
            move_workspace(locate(baseline, addresses), VIRTUAL)
        verify_windows(baseline, VIRTUAL)
        require(time.monotonic() < deadline - 10, 'Insufficient time before recovery timer')
        require(active(monitors().get(VIRTUAL)), 'Virtual output no longer active')
        ipc('eval', f'hl.monitor({{ output = "{PANEL}", disabled = true }})')
        time.sleep(0.7)
        current = monitors()
        require(not active(current.get(PANEL)) and active(current.get(VIRTUAL)), 'Expected only virtual output active')
        verify_windows(baseline, VIRTUAL)
        print('Physical panel disabled; original applications accessible on active virtual output', flush=True)
        lid_verified = observe_lid(baseline, deadline - 10) if lid_test else True
        # The independent timer performs actual recovery; no simultaneous mutation.
        while time.monotonic() < deadline + 25 and not (folder / 'recovered').exists():
            time.sleep(1)
        require((folder / 'recovered').exists(), 'Independent recovery did not complete')
        require(active(monitors().get(PANEL)) and VIRTUAL not in monitors(), 'Final monitor state incorrect')
        verify_windows(baseline, PANEL, original_ids=True)
        require(lid_verified, 'Physical lid close/reopen was not observed')
        print('T2 workspace and panel probe passed', flush=True)
    except BaseException:
        print(f'Recovery timer armed. If necessary use: python3 {__file__} recover {snapshot}', file=sys.stderr, flush=True)
        raise


if __name__ == '__main__':
    if len(sys.argv) == 3 and sys.argv[1] == 'recover':
        recover(pathlib.Path(sys.argv[2]))
    elif sys.argv[1:] == ['--lid']:
        run(lid_test=True)
    else:
        run()
