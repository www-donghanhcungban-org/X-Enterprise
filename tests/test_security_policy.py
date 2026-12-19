"""Hàng rào cho SECURITY.md và workflow: không hứa kênh chưa bật, action ghim SHA (hồi quy AUD-SEC-001, PR #63)."""

from __future__ import annotations

import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SHA_PIN = re.compile(r"^[0-9a-f]{40}$")


class SecurityPolicyTest(unittest.TestCase):
    def test_private_reporting_is_never_promised_unconditionally(self) -> None:
        text = (ROOT / "SECURITY.md").read_text(encoding="utf-8")
        if "Report a vulnerability" in text:
            # Repo chưa chắc đã bật tính năng này: câu chữ phải có điều kiện và có đường dự phòng.
            self.assertIn("Nếu tab **Security**", text)
            self.assertIn("Chưa thấy nút này", text)

    def test_every_action_is_pinned_to_a_full_sha(self) -> None:
        workflows = sorted((ROOT / ".github" / "workflows").glob("*.yml"))
        self.assertTrue(workflows)
        for path in workflows:
            for line in path.read_text(encoding="utf-8").splitlines():
                match = re.match(r"^\s*-?\s*uses:\s*(\S+?)@(\S+)", line)
                if match and not match.group(1).startswith("./"):
                    self.assertRegex(match.group(2), SHA_PIN, msg=f"{path.name}: {line.strip()}")


if __name__ == "__main__":
    unittest.main()
