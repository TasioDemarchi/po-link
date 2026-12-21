"""Scoped Omarchy lid event policy. Every failed condition falls back to locking."""
import fcntl
import json
import os
from pathlib import Path
import select
import shlex
import subprocess
import sys

DEFAULT_CLOSE = '/usr/bin/omarchy-system-lid-close'
DEFAULT_COMMAND = 'omarchy-system-lid-close'
HYPRLAND_COMMIT = '11cbc6c577b84ffb1edf4df3fc5b6128c3ae6947'
DESCRIPTION = 'po-link authenticated lid continuity'
SWITCHES = {'Lid Switch', 'Apple SMC power/lid events', 'cros_ec_buttons', 'gpio-keys'}


def command(*args):
    return subprocess.run(args, check=True, capture_output=True, text=True, timeout=3).stdout.strip()


def hypr(*args):
    return command('hyprctl', '--instance', signature, *args)


def query(*args):
    return json.loads(hypr('-j', *args))


def evaluated(code):
    if hypr('eval', code) != 'ok':
        raise RuntimeError('Hyprland lid binding rejected')


def unlocked():
    state = json.loads(command('/usr/bin/omarchy-shell', 'lock', 'status'))
    return all(state.get(key) is False for key in ('locked', 'requested', 'pending', 'sessionLocked', 'secure'))


def lid_closed():
    # Prefer the physical ACPI switch, as Omarchy does. The low-level
    # inhibitor can leave logind's property behind the switch event.
    states = [p.read_text().strip().lower() for p in Path('/proc/acpi/button/lid').glob('*/state')]
    if states:
        if not all('open' in state or 'closed' in state for state in states):
            raise RuntimeError('Unknown ACPI lid state')
        return any('closed' in state for state in states)
    value = command('busctl', '--timeout=2', 'get-property', 'org.freedesktop.login1',
                    '/org/freedesktop/login1', 'org.freedesktop.login1.Manager', 'LidClosed')
    if value not in ('b true', 'b false'):
        raise RuntimeError('Unknown lid state')
    return value == 'b true'


def held(path):
    try:
        with path.open('rb') as lock:
            try:
                fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
                return False
            except BlockingIOError:
                return True
    except FileNotFoundError:
        return False


def virtual_only():
    outputs = query('monitors', 'all')
    active = [m for m in outputs if not m['disabled']]
    return (len(active) == 1 and active[0]['name'] == virtual
            and active[0]['hardwareDetails']['backend'] == 'headless' and active[0]['dpmsStatus'])


def binds(key):
    return [b for b in query('binds') if b['key'] == key and not b['modmask']]


def matches_binding(binding, key, command_line, description=''):
    # Hyprland 0.57.2 exposes a Lua registry reference, not the command, in
    # binds[].arg. The pinned exec_cmd C closure captures command and rule.
    # Fail closed on an unknown ABI or any extra bind option.
    expected = {'locked': True, 'mouse': False, 'release': False, 'repeat': False,
                'longPress': False, 'non_consuming': False, 'auto_consuming': False,
                'has_description': bool(description), 'modmask': 0, 'submap': '',
                'submap_universal': 'false', 'key': key, 'keycode': 0, 'catch_all': False,
                'description': description, 'allow_input_capture': False,
                'dispatcher': 'HL.Dispatcher(exec_cmd)'}
    if (not signature.startswith(HYPRLAND_COMMIT + '_') or set(binding) != set(expected) | {'arg'}
            or not all(binding.get(k) == v for k, v in expected.items())):
        return False
    ref = binding.get('arg', '')
    if not isinstance(ref, str) or not ref.isascii() or not ref.isdecimal():
        return False
    code = f"""local f = debug.getregistry()[{int(ref)}]
if type(f) ~= 'function' then return false end
local info = debug.getinfo(f, 'Su')
local _, cmd = debug.getupvalue(f, 1)
local _, rule = debug.getupvalue(f, 2)
return info.what == 'C' and info.nups == 2 and cmd == {json.dumps(command_line)} and rule == nil"""
    return hypr('repl', code) == 'true'


def default_binding():
    devices = [s['name'] for s in query('devices')['switches'] if s['name'] in SWITCHES]
    if len(devices) != 1:
        raise RuntimeError('Unsupported lid switch configuration')
    key = 'switch:on:' + devices[0]
    original = binds(key)
    if len(original) != 1 or not matches_binding(original[0], key, DEFAULT_COMMAND):
        raise RuntimeError('Expected exact Omarchy default lid binding')
    return key


def guarded_command():
    return shlex.join(['/usr/bin/python3', str(directory / 'handler.py'), 'on-close', signature, virtual, str(directory)]) + ' || ' + DEFAULT_CLOSE


def rebind(key, command_line, description=None):
    desc = f', description = {json.dumps(description)}' if description else ''
    evaluated(f'hl.unbind({json.dumps(key)}); '
              f'hl.bind({json.dumps(key)}, hl.dsp.exec_cmd({json.dumps(command_line)}), '
              f'{{ locked = true{desc} }})')


def on_close():
    # This is executed by the actual lid event binding. If either independent
    # lease is released, the original Omarchy closure runs, even on a stale bind.
    if (held(directory / 'transport.lock') and held(directory / 'guard.lock')
            and unlocked() and virtual_only()):
        # Record only the policy decision; the hook contains no credentials.
        subprocess.run(['/usr/bin/logger', '-t', 'po-link-lid', 'Physical lid close accepted during authenticated session'],
                       timeout=2, check=False)
        return
    raise RuntimeError('Remote lid exception is no longer authorized')


def release_policy(key=None):
    try:
        candidates = [b for b in query('binds') if b['description'] == DESCRIPTION
                      and (key is None or b['key'] == key)]
        for binding in candidates:
            binding_key = binding['key']
            if (binds(binding_key) != [binding]
                    or not matches_binding(binding, binding_key, guarded_command(), DESCRIPTION)):
                raise RuntimeError('Unrecognized lid binding; preserve it')
            rebind(binding_key, DEFAULT_COMMAND)
            restored = binds(binding_key)
            if len(restored) != 1 or not matches_binding(restored[0], binding_key, DEFAULT_COMMAND):
                raise RuntimeError('Default lid binding not restored')
    finally:
        try:
            closed = lid_closed()
        except Exception:
            closed = True
        if closed:
            command('/usr/bin/omarchy-system-lock')


def guard():
    if not held(directory / 'transport.lock') or not unlocked() or not virtual_only() or lid_closed():
        raise RuntimeError('Lid continuity requires an unlocked, active remote desktop and an open lid')
    key = default_binding()
    path = directory / 'handler.py'
    path.write_text(os.environ['PO_LINK_LID_SCRIPT'])
    handler = guarded_command()
    with (directory / 'guard.lock').open('a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        try:
            if default_binding() != key:
                raise RuntimeError('Lid binding changed before activation')
            rebind(key, handler, DESCRIPTION)
            current = binds(key)
            if len(current) != 1 or not matches_binding(current[0], key, handler, DESCRIPTION):
                raise RuntimeError('Lid binding not verified')
            print('Lid continuity active', file=sys.stderr, flush=True)
            while held(directory / 'transport.lock'):
                if not unlocked():
                    raise RuntimeError('Desktop locked; ending remote session')
                ready, _, _ = select.select([sys.stdin], [], [], 0.5)
                if ready and not sys.stdin.read(1):
                    break
        finally:
            # Revoke the conditional exception first. Even if restoring the
            # bind fails, any subsequent lid event falls back to Omarchy.
            fcntl.flock(lock, fcntl.LOCK_UN)
            release_policy(key)
            print('Lid continuity released', file=sys.stderr, flush=True)


def main():
    global signature, virtual, directory
    action, signature, virtual, path = sys.argv[1:]
    directory = Path(path)
    if action == 'check':
        default_binding()
    elif action == 'guard':
        guard()
    elif action == 'on-close':
        on_close()
    elif action == 'release':
        release_policy()
    else:
        raise RuntimeError('Unknown lid action')


if __name__ == '__main__':
    try:
        main()
    except Exception as error:
        print(f'Lid policy: {error}', file=sys.stderr)
        sys.exit(1)
