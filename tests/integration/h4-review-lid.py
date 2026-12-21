#!/usr/bin/env python3
"""Regression for P2. Run with open lid and independent config reload timer."""
import importlib.util
import os
from pathlib import Path
import secrets
import sys


def load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


root = Path(__file__).resolve().parents[2]
lid = load('lid_policy', root / 'apps/linux-host/src/lid_policy.py')
video = load('security_video', Path(__file__).with_name('t9-video-security.py'))


def main():
    host, control = sys.argv[1:]
    lid.signature = os.environ['HYPRLAND_INSTANCE_SIGNATURE']
    lid.virtual = 'gliff-1'
    lid.directory = Path(control).parent
    assert not lid.lid_closed() and lid.unlocked()
    key = lid.default_binding()
    original = lid.binds(key)[0]
    monitors = lid.query('monitors', 'all')
    snapshots = Path(os.environ.get('XDG_STATE_HOME', Path.home() / '.local/state')) / 'po-link-workspaces'
    status = video.security.local(control, 'pair_status')
    assert not status['linked']
    pin, token = status['fingerprint'], secrets.token_hex(32)
    consent = video.security.local(control, 'pair_prepare')
    assert video.security.secure(host, pin, {'version': 1, 'type': 'pair', 'client_token': token,
           'pair_code': consent['pair_code']})['type'] == 'paired'
    try:
        # Both custom cases matched the old guard's shape. The first changes
        # the command; the second has an exec rule even though its command is default.
        for name, dispatcher, options in [('command', 'hl.dsp.exec_cmd("/usr/bin/true")', 'locked = true'),
                                          ('exec-rule', 'hl.dsp.exec_cmd("omarchy-system-lid-close", {float = true})', 'locked = true'),
                                          ('repeat', 'hl.dsp.exec_cmd("omarchy-system-lid-close")', 'locked = true, repeating = true')]:
            lid.evaluated(f'hl.unbind("{key}"); hl.bind("{key}", {dispatcher}, {{{options}}})')
            before = lid.binds(key)
            assert len(before) == 1 and before[0]['locked'] and not before[0]['description']
            assert before[0]['dispatcher'] == 'HL.Dispatcher(exec_cmd)'
            try:
                lid.default_binding()
            except RuntimeError:
                pass
            else:
                raise AssertionError('Custom binding admitted')
            with video.video_channel(host, pin, kind='interactive_open', max_fps=30, client_token=token) as (_, response):
                assert response.get('code') == 'video_unavailable', response
            lid.release_policy(key)
            assert lid.binds(key) == before, 'Custom binding changed'
            assert lid.query('monitors', 'all') == monitors, 'Desktop changed on rejection'
            assert not list(snapshots.glob('*.json')), 'Unexpected pending recovery'
            print(f'PASS custom {name}: exact binding retained, TLS opening rejected before desktop mutation', flush=True)
    finally:
        lid.rebind(key, lid.DEFAULT_COMMAND)
        restored = lid.binds(key)
        assert len(restored) == 1 and lid.matches_binding(restored[0], key, lid.DEFAULT_COMMAND)
        assert {k:v for k,v in restored[0].items() if k != 'arg'} == {k:v for k,v in original.items() if k != 'arg'}
        video.security.local(control, 'pair_revoke')
    print('PASS standard binding restored exactly', flush=True)


if __name__ == '__main__':
    main()
