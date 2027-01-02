"""Tệp chuyển tiếp phải đủ cho các lệnh trong xt.yaml."""

import importlib.util
import re
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location("setup_windows", ROOT / "scripts/setup_windows.py")
assert spec and spec.loader
setup_windows = importlib.util.module_from_spec(spec)
spec.loader.exec_module(setup_windows)


class SetupWindowsTest(unittest.TestCase):
    def test_shims_cover_every_tool_the_gates_call(self) -> None:
        commands = re.findall(
            r"^(?!setup:)\w+: \"(.*)\"", (ROOT / "xt.yaml").read_text("utf-8"), re.MULTILINE
        )
        used = {tool for command in commands for tool in re.findall(r"\.venv/bin/([\w-]+)", command)}
        self.assertTrue(used)
        self.assertLessEqual(used, set(setup_windows.TOOLS))

    def test_shim_forwards_arguments_with_unix_line_ends(self) -> None:
        with tempfile.TemporaryDirectory() as folder:
            setup_windows.write_shims(Path(folder))
            setup_windows.write_shims(Path(folder))  # Chạy lại không lỗi.
            text = (Path(folder) / "bin/ruff").read_bytes()
            self.assertEqual(text, b'#!/usr/bin/env bash\nexec .venv/Scripts/ruff.exe "$@"\n')


if __name__ == "__main__":
    unittest.main()
