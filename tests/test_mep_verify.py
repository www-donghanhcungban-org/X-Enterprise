"""Chạy các mẫu DXF, BOQ và bridge giả lập cùng bộ test của hub."""

import subprocess
import sys
import unittest
from pathlib import Path


class MepVerifyTests(unittest.TestCase):
    def test_mep_evidence(self) -> None:
        result = subprocess.run(
            [sys.executable, "-B", "-X", "utf8", "test_mep_evidence.py"],
            cwd=Path(__file__).resolve().parents[1] / "tools",
            capture_output=True,
            encoding="utf8",
            timeout=30,
            check=False,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_projects(self) -> None:
        result = subprocess.run(
            [sys.executable, "-B", "-X", "utf8", "test_projects.py"],
            cwd=Path(__file__).resolve().parents[1] / "tools",
            capture_output=True,
            encoding="utf8",
            timeout=30,
            check=False,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_dwg_takeoff(self) -> None:
        folder = Path(__file__).resolve().parents[1] / "addin" / "MepClean"
        result = subprocess.run(
            [sys.executable, "-B", "-X", "utf8", "test_qa.py"],
            cwd=folder,
            capture_output=True,
            encoding="utf-8",
            timeout=30,
            check=False,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_offline_scenarios(self) -> None:
        folder = Path(__file__).resolve().parents[1] / "tools" / "mep-verify"
        for script in ("tests_scope.py", "test_verify.py", "tests_live.py"):
            with self.subTest(script=script):
                result = subprocess.run(
                    [sys.executable, "-B", "-X", "utf8", script],
                    cwd=folder,
                    capture_output=True,
                    encoding="utf-8",
                    timeout=30,
                    check=False,
                )
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
