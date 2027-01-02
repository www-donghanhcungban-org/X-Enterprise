"""Tệp chuyển tiếp phải đủ cho các lệnh trong xt.yaml."""

import importlib.util
import os
import re
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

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

    def test_vault_is_excluded_once_and_other_lines_stay(self) -> None:
        with tempfile.TemporaryDirectory() as folder:
            exclude = Path(folder) / "info" / "exclude"
            exclude.parent.mkdir()
            (Path(folder) / "HEAD").write_text("ref: refs/heads/main\n", encoding="ascii")
            exclude.write_text("*.log", encoding="utf-8")
            setup_windows.keep_vault_out_of_git(Path(folder))
            setup_windows.keep_vault_out_of_git(Path(folder))
            self.assertEqual(exclude.read_text("utf-8"), "*.log\n/x-workspaces/\n")

    def test_a_missing_git_folder_is_reported_and_not_created(self) -> None:
        with tempfile.TemporaryDirectory() as folder:
            for git_dir in (Path(folder) / "sai" / ".git", Path(folder)):
                with self.assertRaises(SystemExit):
                    setup_windows.keep_vault_out_of_git(git_dir)
            self.assertEqual(list(Path(folder).iterdir()), [])

    def test_git_folder_with_vietnamese_name_is_found(self) -> None:
        # Biến GIT_* của cổng commit trỏ sang repo thật nên phải bỏ.
        env = {key: value for key, value in os.environ.items() if not key.startswith("GIT_")}
        with tempfile.TemporaryDirectory() as folder, patch.dict(os.environ, env, clear=True):
            root, git_dir = Path(folder) / "Bản vẽ", Path(folder) / "Kho gốc"
            subprocess.run(
                ["git", "init", "-q", "--separate-git-dir", str(git_dir), str(root)],  # noqa: S607 - git lấy theo PATH của máy thử
                check=True,
            )
            self.assertEqual(setup_windows.git_common_dir(root), git_dir.resolve())
            self.assertIsNone(setup_windows.git_common_dir(Path(folder)))

    def test_a_repository_git_refuses_is_reported(self) -> None:
        env = {key: value for key, value in os.environ.items() if not key.startswith("GIT_")}
        with tempfile.TemporaryDirectory() as folder, patch.dict(os.environ, env, clear=True):
            root, orphan = Path(folder) / "kho", Path(folder) / "worktree"
            subprocess.run(["git", "init", "-q", str(root)], check=True)  # noqa: S607 - git lấy theo PATH của máy thử
            (root / "con").mkdir()
            orphan.mkdir()
            (orphan / ".git").write_text("gitdir: ../khong-co\n", encoding="ascii")
            with self.assertRaisesRegex(SystemExit, "chưa che được kho hồ sơ"):
                setup_windows.git_common_dir(orphan)
            # Git coi repo là của người khác (dubious ownership), không đọc safe.directory của máy.
            (Path(folder) / "trong").write_text("", encoding="ascii")
            os.environ.update(
                GIT_TEST_ASSUME_DIFFERENT_OWNER="1",
                GIT_CONFIG_GLOBAL=str(Path(folder) / "trong"),
                GIT_CONFIG_NOSYSTEM="1",
            )
            for refused in (root, root / "con"):
                with self.assertRaisesRegex(SystemExit, "safe.directory"):
                    setup_windows.git_common_dir(refused)


if __name__ == "__main__":
    unittest.main()
