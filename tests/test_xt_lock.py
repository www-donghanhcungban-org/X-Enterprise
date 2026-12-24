"""Bản vá cục bộ của khung (FB-001): Windows không có `fcntl`, thiếu khoá thay thế thì không ghi được state.

Lần `xt.py upgrade` sau có thể ghi đè bản vá mà không ai hay; bài này làm cổng đỏ khi đó.
"""

from __future__ import annotations

import importlib.util
import os
import sys
import tempfile
import unittest
from pathlib import Path

XT = Path(__file__).resolve().parents[1] / ".xtemplates" / "scripts" / "xt.py"


class StateLockTest(unittest.TestCase):
    def test_this_platform_can_lock_and_excludes_a_second_holder(self) -> None:
        spec = importlib.util.spec_from_file_location("xt_under_test", XT)
        assert spec is not None and spec.loader is not None
        xt = importlib.util.module_from_spec(spec)
        sys.modules[spec.name] = xt  # `dataclass` của 3.13 tra module ở đây lúc định nghĩa lớp
        self.addCleanup(sys.modules.pop, spec.name, None)
        spec.loader.exec_module(xt)
        # Trên Linux `_fcntl()` luôn có `fcntl`: đòi chính bản vá thì CI mới đỏ khi nó bị ghi đè.
        self.assertTrue(hasattr(xt, "_WinFlock"), "xt.py mất bản vá FB-001 (_WinFlock); áp lại")
        locks = xt._fcntl()
        self.assertIsNotNone(locks, "xt.py không có khoá tệp trên nền này; áp lại bản vá FB-001")
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "state.lock"
            first = os.open(path, os.O_RDWR | os.O_CREAT)
            second = os.open(path, os.O_RDWR)
            try:
                locks.flock(first, locks.LOCK_EX | locks.LOCK_NB)
                with self.assertRaises(BlockingIOError):
                    locks.flock(second, locks.LOCK_EX | locks.LOCK_NB)
                locks.flock(first, locks.LOCK_UN)
                locks.flock(second, locks.LOCK_EX | locks.LOCK_NB)
                locks.flock(second, locks.LOCK_UN)
            finally:
                os.close(first)
                os.close(second)


if __name__ == "__main__":
    unittest.main()
