import json
import sys
import unittest
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Scripts'))
import project_assistants as assistants


class Reports(unittest.TestCase):
    def test_issue_text_never_enters_summary(self):
        row = dict(number=90, title="OpenVINO <bad>", body="secret /dev/dri")
        result = assistants.triage(row, True)
        self.assertIn("Intel", result)
        self.assertNotIn("secret", result)
        self.assertNotIn("<bad>", result)

    def test_invalid_numbers_are_not_requests(self):
        with patch.object(assistants, "api") as api:
            for number in ("-1", "3/../5", "1\n2", "2?state=all"):
                with self.assertRaises(ValueError):
                    assistants.report("Bug Hunter", number)
            api.assert_not_called()

    def test_no_pr_and_no_post(self):
        with patch.object(assistants, "api", return_value=[{"pull_request": {}}]):
            self.assertEqual(assistants.report("Support Agent"), "No matching issues.")

    def test_newest_numeric_alpha(self):
        items = [dict(prerelease=True, draft=False, tag_name=f"v1.8.3.{i}-alpha.4") for i in [9, 41, 12]]
        with patch.object(assistants, "api", return_value=items), patch.object(assistants, "verify_alpha", return_value="") as verify, \
                patch.object(assistants, "verify_stable", return_value=""):
            assistants.report("Release Manager")
            verify.assert_called_once_with(items[1])

    def test_a_feed_that_points_elsewhere_fails_the_stable_check(self):
        row = dict(tag_name="v1.8.3.43", draft=False, prerelease=False)
        good = dict(version="1.8.3.43", checksum="0" * 32, targetAbi="12.0.0.0",
                    sourceUrl=f"{assistants.ROOT}/releases/download/v1.8.3.43/plugin.zip")
        for name, entries in {
            "differ": [good, dict(good, checksum="1" * 32), good],
            "latest stable": [dict(good, version="1.8.3.37")] * 3,
            "do not point": [dict(good, sourceUrl="https://example.org/plugin.zip")] * 3,
        }.items():
            feeds = [json.dumps([dict(versions=[entry])]) for entry in entries]
            with self.subTest(name), patch.object(assistants, "source", side_effect=feeds), \
                    patch.object(assistants.subprocess, "run") as download:
                with self.assertRaisesRegex(ValueError, name):
                    assistants.verify_stable(row)
                download.assert_not_called()
