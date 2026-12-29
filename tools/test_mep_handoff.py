"""T-113. Đối chiếu bản bàn giao với lượt mới và nguồn nâng cấp."""

import json
import tempfile
import unittest
from pathlib import Path

from mep_demo import export_sample

REPORTS = Path(__file__).resolve().parents[1] / "docs/bang-chung"


class HandoffTest(unittest.TestCase):
    def test_replay(self):
        saved = json.loads((REPORTS / "mep-demo/m1.json").read_bytes())
        with tempfile.TemporaryDirectory() as directory:
            target = Path(directory) / "new.json"
            export_sample(target)
            replay = json.loads(target.read_bytes())
        self.assertNotEqual(saved["run_id"], replay["run_id"])
        for record in (saved, replay):
            # XLSX mang thời gian đóng gói. Các dòng phải cùng trỏ một nguồn.
            hashes = {row.pop("order_sha256") for row in record["rows"]}
            self.assertEqual(len(hashes), 1)
            self.assertRegex(hashes.pop(), r"^[0-9a-f]{64}$")
            self.assertEqual(record["sample"], "M1")
            self.assertEqual(len(record["rows"]), 3)
            self.assertIsNone(record["confirmed_by"])
        self.assertEqual(saved["counts"], replay["counts"])
        self.assertEqual(saved["rows"], replay["rows"])

    def test_upgrade_link(self):
        notes = (REPORTS / "mep-demo/README.md").read_text(encoding="utf-8")
        self.assertIn("](../upgrade-next/trials.json)", notes)
        rows = json.loads((REPORTS / "upgrade-next/trials.json").read_bytes())
        self.assertEqual([r["previous"] for r in rows], [None, "0.5.0", "0.6.0"])
