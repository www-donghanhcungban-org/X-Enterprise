"""Bản vá cục bộ của khung (FB-007): Windows không mở được thư mục để khoá, `compose` không ghi được blueprint.

Lần `xt.py upgrade` sau có thể ghi đè bản vá mà không ai hay; bài này làm cổng đỏ khi đó.
"""

from __future__ import annotations

import importlib
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

SCRIPTS = Path(__file__).resolve().parents[1] / ".xtemplates" / "scripts"


class ComposeLockTest(unittest.TestCase):
    def test_refresh_preserves_unrelated_temporary_files(self) -> None:
        with tempfile.TemporaryDirectory() as folder:
            out = Path(folder) / "NOTES.md"
            samples = [
                out.with_name(f".NOTES.md.{token}.tmp") for token in ("20261227", "a1b2c3d4", "a_b_c_d_")
            ]
            for item in samples:
                item.write_bytes(b"mine")
            done = subprocess.run(
                [sys.executable, str(SCRIPTS / "xt.py"), "compose", "--refresh", "--out", str(out)],
                capture_output=True,
                timeout=120,
            )
            self.assertEqual(done.returncode, 2)
            for item in samples:
                self.assertTrue(item.exists(), item.name)
                self.assertEqual(item.read_bytes(), b"mine")

    def test_lock_is_shared_across_temporary_directories(self) -> None:
        with patch.object(sys, "path", [str(SCRIPTS), *sys.path]):
            pair = importlib.import_module("xt_blueprint_pair")

        with tempfile.TemporaryDirectory() as folder:
            keys = []
            for tmp in ("one", "two"):
                (Path(folder) / tmp).mkdir()
                with patch.object(tempfile, "tempdir", str(Path(folder) / tmp)):
                    fd = pair._lock_fd(Path(folder))
                    try:
                        keys.append(os.fstat(fd))
                    finally:
                        os.close(fd)
            self.assertTrue(os.path.samestat(*keys))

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
