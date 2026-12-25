"""Bản vá cục bộ của khung (FB-007): Windows không mở được thư mục để khoá, `compose` không ghi được blueprint.

Lần `xt.py upgrade` sau có thể ghi đè bản vá mà không ai hay; bài này làm cổng đỏ khi đó.
"""

from __future__ import annotations

import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

SCRIPTS = Path(__file__).resolve().parents[1] / ".xtemplates" / "scripts"


class ComposeLockTest(unittest.TestCase):
    def test_compose_writes_the_blueprint_pair_on_this_platform(self) -> None:
        # Trên Linux khoá thư mục luôn chạy được: đòi chính bản vá thì CI mới đỏ khi nó bị ghi đè.
        self.assertIn(
            "FB-007",
            (SCRIPTS / "xt_blueprint_pair.py").read_text(encoding="utf-8"),
            "xt_blueprint_pair.py mất bản vá FB-007; áp lại",
        )
        with tempfile.TemporaryDirectory() as folder:
            out = Path(folder) / "BLUEPRINT.md"
            compose = [sys.executable, str(SCRIPTS / "xt.py"), "compose", "--out", str(out)]
            for extra in (["--profile", "cli-tool", "--scale", "S"], ["--refresh"]):
                done = subprocess.run(
                    [*compose, *extra], capture_output=True, encoding="utf-8", errors="replace", timeout=120
                )
                self.assertEqual(done.returncode, 0, done.stdout + done.stderr)
            self.assertTrue(out.is_file())


if __name__ == "__main__":
    unittest.main()
