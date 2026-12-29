"""T-112. Không công nhận bản ghi thiếu lượt hoặc dữ liệu bị thay đổi."""

import hashlib
import json
import unittest
from pathlib import Path

REPORT = Path(__file__).resolve().parents[1] / "docs/bang-chung/upgrade-next/trials.json"


class UpgradeEvidenceTest(unittest.TestCase):
    def test_three_windows_trials(self) -> None:
        rows = json.loads(REPORT.read_bytes())
        self.assertEqual([row["previous"] for row in rows], [None, "0.5.0", "0.6.0"])
        expected = {
            "demo.txt": "DEMO F1 FAD",
            "settings.json": '{"Instructions":"DEMO","AutoUpdate":false}',
            "bai-dang-soan.json": '{"Title":"DEMO","Scenes":[]}',
        }
        hashes = {key: hashlib.sha256(data.encode()).hexdigest() for key, data in expected.items()}
        for row in rows:
            self.assertEqual(row["run"], "52482717988")
            self.assertEqual(
                row["pins"],
                {
                    "0.5.0": "8036edc2d028e2b44c8754385e99d4ce19bc737deac8f6c60e6e575c83d70303",
                    "0.6.0": "07599c0ee56d6252069a954661517d8afa7919e74beabed46f6314667c098913",
                    "0.7.0": "3ff16c2f4e4bce47527143665195dab72860dcb3fe734f6d1db8babbfec563ce",
                },
            )
            self.assertEqual(row["run"], rows[0]["run"])
            self.assertEqual(row["target"], "0.7.0")
            self.assertEqual(row["rollback"], row["previous"])
            self.assertEqual(row["modules"], ["files", "chat", "studio", "launch"])
            self.assertEqual(row["pins"], rows[0]["pins"])
            self.assertEqual(set(row["pins"]), {"0.5.0", "0.6.0", "0.7.0"})
            self.assertEqual(len(set(row["pins"].values())), 3)
            for pin in row["pins"].values():
                self.assertRegex(pin, r"^[0-9a-f]{64}$")
            for stage in ("before", "after", "restored"):
                self.assertEqual(row[stage], hashes)
