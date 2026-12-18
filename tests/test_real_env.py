from __future__ import annotations

import sys
import tempfile
import unittest
from pathlib import Path

from xmcp.doctor import _listdir, _read_text, _run, _which, real_env


class RealEnvTest(unittest.TestCase):
    def test_run_success_and_missing_and_timeout(self) -> None:
        res = _run([sys.executable, "-c", "print('hi')"], 10)
        self.assertEqual((res.code, res.stdout) if res else None, (0, "hi"))
        self.assertIsNone(_run(["/không/có/lệnh-này"], 1))
        self.assertIsNone(_run([sys.executable, "-c", "import time; time.sleep(5)"], 0.2))

    def test_files(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            Path(tmp, "b.txt").write_text("xin chào", encoding="utf-8")
            Path(tmp, "a.txt").write_text("", encoding="utf-8")
            self.assertEqual(_listdir(tmp), ["a.txt", "b.txt"])
            self.assertEqual(_read_text(str(Path(tmp, "b.txt"))), "xin chào")
            self.assertIsNone(_read_text(str(Path(tmp, "none"))))
            self.assertEqual(_listdir(str(Path(tmp, "none"))), [])

    def test_which_and_real_env(self) -> None:
        self.assertTrue(_which("python3") or _which("python"))
        self.assertIsNone(_which("lệnh-không-tồn-tại"))
        env = real_env()
        self.assertGreaterEqual(env.python[:2], (3, 13))
        self.assertTrue(env.exists(sys.executable))
