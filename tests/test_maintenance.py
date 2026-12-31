"""Exercise the GitHub controller offline, including the write boundary."""
import copy
import io
import json
import os
import sys
import tempfile
import unittest
from datetime import date, timedelta
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import maintenance as m


class MonitorTests(unittest.TestCase):
    def setUp(self):
        self.base = json.loads(m.BASELINE.read_text())
        self.data = copy.deepcopy(self.base)
        self.today = date(2026, 12, 31)
        self.key, verify = m.plan(self.data, {}, self.today, "sha", False)
        self.assertTrue(verify)
        self.scan = dict(values=self.data, key=self.key, verify=True,
                         date=self.today.isoformat(), errors={}, areas={})
        self.body, alerts = m.render(self.scan, self.base, {}, "success")
        self.assertFalse(alerts)
        self.issue = dict(body=self.body, state="open", number=5, html_url="local",
                          user=dict(login="github-actions[bot]", type="Bot"))
        self.previous = m.read_state(self.issue)

    def test_trigger(self):
        def needed(days=0, manual=False, sha="sha"):
            return m.plan(self.data, self.previous, self.today + timedelta(days), sha, manual)[1]
        self.assertFalse(needed())
        self.assertTrue(needed(7))
        self.assertTrue(needed(manual=True))
        self.assertTrue(needed(sha="new"))
        self.data["Plugins"]["count"] += 1
        self.assertFalse(needed())
        self.data["Assets"]["entries_sha256"] = "b" * 64
        self.assertTrue(needed())
        del self.data["Runtime"]
        self.assertFalse(needed(manual=True))

    def test_failed_verification_invalidates_previous_success(self):
        body, alerts = m.render(self.scan, self.base, self.previous, "failure")
        self.assertIn("安装验证", alerts)
        self.assertTrue(m.plan(self.data, m.read_state(dict(body=body)), self.today, "sha", False)[1])

    def test_only_bot_dashboard(self):
        with patch.object(m, "api", return_value=[[dict(self.issue, user=dict(login="someone")),
                                                dict(self.issue, pull_request={})], [self.issue]]):
            self.assertIs(m.dashboard(), self.issue)

    def test_no_duplicate_publication(self):
        self.scan["verify"] = False
        with tempfile.TemporaryDirectory() as tmp, patch.dict(os.environ, GITHUB_RUN_ID="1",
                GITHUB_STEP_SUMMARY=str(Path(tmp) / "summary")), patch.object(m, "dashboard",
                return_value=self.issue), patch.object(m, "api") as api, patch("sys.stdout", io.StringIO()):
            m.publish(self.scan, "skipped")
            api.assert_not_called()
            self.data["Plugins"]["api"] += 1
            m.publish(self.scan, "skipped")
            self.assertEqual([a.args[1] for a in api.call_args_list], ["POST", "PATCH"])
            self.issue["body"] = api.call_args.kwargs["body"]
            api.reset_mock()
            m.publish(self.scan, "skipped")
            api.assert_not_called()

    def test_missing_probe_and_content_change(self):
        del self.data["Wine"]
        self.scan["errors"]["Wine"] = 1
        self.assertFalse(m.render(self.scan, self.base, {}, "success")[1])
        self.scan["errors"]["Wine"] = 2
        self.data["Assets"]["entries_sha256"] = "f" * 64
        self.assertEqual(set(m.render(self.scan, self.base, {}, "success")[1]), {"Wine", "Assets"})

    def test_install_must_match_probed_data(self):
        self.data["Assets"].update(count=1, entries_sha256=m.hashlib.sha256(
            json.dumps([["UIRes/File", "A" * 64]]).encode()).hexdigest())
        expected = self.data["Dalamud"]
        actual = dict(tag=expected["tag"], archive=expected["latest.7z"][7:],
                      manifest=expected["hashes.json"][7:], runtime=copy.deepcopy(self.data["Runtime"]),
                      assets="soil-r2-" + str(self.data["Assets"]["version"]), files={"UIRes/File": "A" * 64})
        m.compare_install(self.data, actual)
        for field in ("tag", "archive", "manifest", "runtime", "assets", "files"):
            with self.subTest(field=field), self.assertRaises(ValueError):
                m.compare_install(self.data, {**actual, field: {} if field == "files" else "changed"})
