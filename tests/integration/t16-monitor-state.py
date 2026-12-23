#!/usr/bin/env python3
"""Regression for transient Omarchy monitor records during H4 recovery."""
import base64
import importlib.util
from pathlib import Path
import tempfile
import unittest

source = Path(__file__).resolve().parents[2] / 'apps/linux-host/src/workspaces.py'
spec = importlib.util.spec_from_file_location('workspaces', source)
workspaces = importlib.util.module_from_spec(spec)
spec.loader.exec_module(workspaces)


def scaling_line(monitor):
    return (b'at=2026-12-21T20:26:15-03:00\trequested=1\tcurrent=1.25\tnew=1'
            b'\tmonitor=' + monitor + b'\tpid=123\tppid=456\tparent=quickshell'
            b'\tgppid=789\tgrandparent=/bin/bash\n')


class MonitorStateTests(unittest.TestCase):
    def test_virtual_records(self):
        physical = b'0\teDP-1\tphysical\n'
        scaling = scaling_line(b'eDP-1')
        for name, before, after in [
            ('workspaces', physical, physical + b'2\t\tgliff-1\n'),
            ('workspaces-merged', b'', b'3\t21\tgliff-1\n4\t23\tgliff-1\n'),
            ('scaling', scaling, scaling + scaling_line(b'gliff-1') * 2),
        ]:
            with self.subTest(name=name):
                self.assertEqual(workspaces.restored_state(name, before, after, 'gliff-1'), before)
                self.assertEqual(workspaces.restored_state(name, before, before, 'gliff-1'), before)

    def test_unrelated_changes_and_malformed_records_are_rejected(self):
        scaling = scaling_line(b'eDP-1')
        for name, before, after in [
            ('monitors.lua', b'original', b'other'),
            ('workspaces', b'', b'2\t\tgliff-10\n'),
            ('workspaces-merged', b'', b'3\t21\tDP-1\n'),
            ('workspaces-merged', b'', b'3\tbad\tgliff-1\n'),
            ('workspaces-merged', b'', b'3\t21\tgliff-1'),
            ('scaling', scaling, scaling + scaling_line(b'eDP-1')),
            ('scaling', scaling, scaling + scaling_line(b'gliff-10')),
            ('scaling', scaling, scaling_line(b'gliff-1')),
            ('scaling', scaling, scaling + b'at=x\tmonitor=gliff-1\n'),
        ]:
            with self.subTest(name=name, after=after):
                with self.assertRaises(RuntimeError):
                    workspaces.restored_state(name, before, after, 'gliff-1')

    def test_validate_all_before_writing_and_retry_idempotent(self):
        with tempfile.TemporaryDirectory() as directory:
            merged = Path(directory) / 'workspaces-merged'
            scaling = Path(directory) / 'scaling'
            extra = b'3\t21\tgliff-1\n'
            before = scaling_line(b'eDP-1')
            merged.write_bytes(extra)
            scaling.write_bytes(before + scaling_line(b'DP-1'))
            baseline = {'virtual': 'gliff-1', 'files': {
                str(merged): base64.b64encode(b'').decode(),
                str(scaling): base64.b64encode(before).decode(),
            }}
            with self.assertRaises(RuntimeError):
                workspaces.restore_state_files([merged, scaling], baseline)
            self.assertEqual(merged.read_bytes(), extra)
            scaling.write_bytes(before + scaling_line(b'gliff-1'))
            workspaces.restore_state_files([merged, scaling], baseline)
            workspaces.restore_state_files([merged, scaling], baseline)
            self.assertEqual(merged.read_bytes(), b'')
            self.assertEqual(scaling.read_bytes(), before)


if __name__ == '__main__':
    unittest.main()
