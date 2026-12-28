"""Lối tắt của bản X-Launch riêng phải mở được ứng dụng desktop."""

import os
import shutil
import subprocess
import sys
import tempfile
import time
import unittest
from pathlib import Path

from launcher.build import build

# Ghi lại đúng dòng lệnh nhận được rồi mới đổi tên tệp, để bài kiểm không đọc lúc đang ghi dở.
FAKE = r"""
class Fake {
    static void Main() {
        string line = System.Environment.CommandLine;
        System.IO.File.WriteAllText("nhan.tmp", line.Substring(line.IndexOf(".exe\"") + 5).Trim());
        System.IO.File.Move("nhan.tmp", "nhan.txt");
    }
}
"""


@unittest.skipUnless(sys.platform == "win32", "Tệp chuyển tiếp chỉ dựng trên Windows")
class ForwardTest(unittest.TestCase):
    def test_old_shortcuts_reach_the_desktop_app(self) -> None:
        with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as folder:
            root = Path(folder) / "Cài đặt có dấu"
            desktop = root / "desktop"
            desktop.mkdir(parents=True)
            (desktop / "Fake.cs").write_text(FAKE, encoding="utf-8")
            compiler = Path(os.environ["SystemRoot"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
            subprocess.run(  # noqa: S603 - system compiler and the source written above
                [str(compiler), "/nologo", "/out:X-Enterprise.exe", "Fake.cs"],
                cwd=desktop,
                check=True,
                timeout=60,
            )
            build(root / "launcher")
            shutil.copy2(root / "launcher/X-Launch.exe", desktop / "X-Explorer.exe")
            got = desktop / "nhan.txt"
            for name, args in (
                ("X-Explorer.exe", []),
                ("X-Explorer.exe", ["--launch", "da-01", "--command", "open"]),
                ("X-Launch.exe", []),
                ("AI-Launch.exe", ["--launch", "da-01", "--command", "claude"]),
                ("X-Launch.exe", ["--launch", 'có "ngoặc" và cách\\', "--command", ""]),
            ):
                with self.subTest(args=args):
                    got.unlink(missing_ok=True)
                    legacy = name == "X-Explorer.exe"
                    program = str((desktop if legacy else root / "launcher") / name)
                    subprocess.run([program, *args], check=True, timeout=30)  # noqa: S603 - the program built above in a temporary folder
                    until = time.monotonic() + 10
                    while not got.exists() and time.monotonic() < until:
                        time.sleep(0.05)
                    expected = subprocess.list2cmdline(args) if args or legacy else "--page launch"
                    self.assertEqual(got.read_text(encoding="utf-8"), expected)


if __name__ == "__main__":
    unittest.main()
