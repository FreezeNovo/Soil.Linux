"""Network-free tests for the maintainer report."""
import importlib.util
import io
import json
import unittest
from contextlib import redirect_stdout
from pathlib import Path
from unittest.mock import patch

spec = importlib.util.spec_from_file_location(
    "watch", Path(__file__).resolve().parents[1] / "scripts/check-upstreams.py")
watch = importlib.util.module_from_spec(spec)
spec.loader.exec_module(watch)


class UpstreamTests(unittest.TestCase):
    def test_baseline_covers_sources(self):
        self.assertEqual(set(watch.sources()), set(json.loads(watch.BASELINE.read_text())))

    def test_runtime_requires_matching_pair(self):
        row = {key: {"version": "10.0.16", "files": [
            {"name": prefix + "-runtime-win-x64.zip", "hash": "A" * 128, "rid": "win-x64",
             "url": "https://builds.dotnet.microsoft.com/test.zip"}]}
            for key, prefix in (("runtime", "dotnet"), ("windowsdesktop", "windowsdesktop"))}
        with patch.object(watch, "get_json", return_value={"latest-runtime": "10.0.16", "releases": [row]}):
            self.assertEqual(watch.runtime()["runtime"], "a" * 128)
            row["windowsdesktop"]["version"] = "10.0.15"
            with self.assertRaises(ValueError):
                watch.runtime()

    def test_index_and_asset_validation(self):
        with patch.object(watch, "get_json", return_value=[]), self.assertRaises(ValueError):
            watch.plugins()
        entry = {"FileName": "UIRes/../file", "Hash": "A" * 64}
        with patch.object(watch, "get_json", return_value={"Version": 1, "Assets": [entry]}):
            with self.assertRaises(ValueError):
                watch.assets()

    def test_report(self):
        def unavailable():
            raise TimeoutError()
        with redirect_stdout(io.StringIO()) as out:
            self.assertEqual(watch.report({"a": lambda: 1}, {"a": 1}), 0)
            self.assertEqual(watch.report({"a": lambda: 2}, {"a": 1}), 1)
            self.assertEqual(watch.report({"a": unavailable, "b": lambda: 2}, {"a": 1, "b": 1}), 2)
        self.assertIn("[变化] b", out.getvalue())

    def test_select_required_game_version(self):
        data = {"areas": [{"id": "0", "must": "1", "max": "2"}],
                "packages": [{"to": "1", "versionView": "7.59"}, {"to": "2", "versionView": "7.60"}]}
        with patch.object(watch, "get_json", return_value=data):
            self.assertEqual(watch.game(), {"data": "1", "view": "7.59"})

    def test_asset_drift_with_same_version(self):
        data = {"Version": 7, "Assets": [{"FileName": "UIRes/x", "Hash": "A" * 64}]}
        with patch.object(watch, "get_json", return_value=data):
            first = watch.assets()
            data["Assets"][0]["Hash"] = "B" * 64
            self.assertNotEqual(first, watch.assets())

    def test_framework_metadata(self):
        expected = json.loads(watch.BASELINE.read_text())["Dalamud"]
        tag = expected["tag"]
        url = f"https://github.com/Dalamud-DailyRoutines/Dalamud/releases/download/{tag}/"
        data = {"draft": False, "prerelease": False, "tag_name": tag,
                "assets": [{"name": name, "digest": expected[name], "browser_download_url": url + name}
                           for name in ("latest.7z", "hashes.json")]}
        with patch.object(watch, "get_json", return_value=data):
            self.assertEqual(watch.framework(), expected)
            data["prerelease"] = True
            with self.assertRaises(ValueError):
                watch.framework()
            data["prerelease"] = False
            data["assets"].pop()
            with self.assertRaises(ValueError):
                watch.framework()
