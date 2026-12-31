"""Exercise the packaged launcher before renderer, network and keyring startup."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


class ReleaseEntry(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory(prefix='soil entry ')
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name).resolve()
        self.home = self.root / '主目录'
        self.home.mkdir()
        self.bundle = Path(os.environ['SOIL_BUNDLE']).resolve()
        self.env = {k: v for k, v in os.environ.items()
                    if k not in ('SOIL_LINUX_HOME', 'XDG_DATA_HOME')}
        self.env['HOME'] = str(self.home)

    def probe(self, bundle=None, **overrides):
        result = subprocess.run([str((bundle or self.bundle) / 'start-soil.sh'), '--check-data-dir'],
                                env={**self.env, **overrides}, cwd=self.root, timeout=10,
                                check=True, capture_output=True, text=True)
        return Path(result.stdout.strip())

    def test_first_run_and_replacement(self):
        data = self.probe()
        self.assertEqual(data, self.home / '.local/share/soil-linux')
        self.assertEqual(list(data.iterdir()), [])
        self.assertEqual(data.stat().st_mode & 0o077, 0)
        marker = data / 'launcher.ini'
        marker.write_text('synthetic')
        other = self.root / '新版 package'
        shutil.copytree(self.bundle, other)
        self.assertEqual(self.probe(other), data)
        self.assertEqual(marker.read_text(), 'synthetic')
        self.assertEqual(list(data.iterdir()), [marker])

    def test_xdg_and_override(self):
        xdg = self.root / 'xdg'
        self.assertEqual(self.probe(XDG_DATA_HOME=xdg), xdg / 'soil-linux')
        self.assertEqual(self.probe(XDG_DATA_HOME='relative'), self.home / '.local/share/soil-linux')
        self.assertEqual(self.probe(XDG_DATA_HOME=xdg, SOIL_LINUX_HOME='测试 目录'), self.root / '测试 目录')
        self.assertEqual(self.probe(SOIL_LINUX_HOME=xdg), xdg)

    def test_invalid_directory_no_fallback(self):
        blocker = self.root / 'file'
        blocker.write_text('do not replace')
        with self.assertRaises(subprocess.CalledProcessError):
            self.probe(SOIL_LINUX_HOME=blocker)
        self.assertEqual(blocker.read_text(), 'do not replace')
        self.assertEqual(list(self.home.iterdir()), [])

    def test_wrapper_filters_environment_and_preserves_args(self):
        shutil.copy2(self.bundle / 'start-soil.sh', self.root)
        exe = self.root / 'XIVLauncher.Core'
        exe.write_text("#!/usr/bin/env python3\nimport os,sys,json\nprint(json.dumps([sys.argv[1:],list(os.environ)]))")
        exe.chmod(0o700)
        keys = ['SOIL_BASELINE_NO_PATCH', 'DALAMUD_NOT_HAVE_PLUGINS', 'XL_CLEAR_ALL',
                'XL_CLEAR_SETTINGS', 'XL_CLEAR_PREFIX', 'XL_CLEAR_PLUGINS', 'XL_CLEAR_TOOLS', 'XL_CLEAR_LOGS']
        result = subprocess.check_output([str(self.root / 'start-soil.sh'), '保留 空格', '--foo'],
                                         env={**self.env, **dict.fromkeys(keys, '1')}, text=True)
        args, names = json.loads(result)
        self.assertEqual(args, ['保留 空格', '--foo'])
        self.assertFalse(set(keys).intersection(names))
