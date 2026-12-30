"""Các bài kiểm Git phải tự tìm kho tạm khi chạy từ hook của worktree."""

import importlib
import os
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch


class HookEnvironmentTest(unittest.TestCase):
    def test_session_scans_but_preserves_shared_worktrees(self) -> None:
        root = Path(__file__).resolve().parents[1]
        sys.path.insert(0, str(root / ".xtemplates" / "scripts"))
        try:
            xt = importlib.import_module("xt")
            postmerge = importlib.import_module("xt_postmerge")
            leftovers = importlib.import_module("xt_leftovers")
        finally:
            sys.path.pop(0)
        keys = xt._xt_keys(root)
        self.assertEqual(keys.get(postmerge.CONFIG_KEY), "off")
        self.assertNotEqual(str(keys.get(leftovers.CONFIG_KEY)).strip().lower(), "off")
        # Mô phỏng kho có origin. Không bao giờ cho bài thử gỡ worktree thật.
        with (
            patch.object(xt, "project_dir", return_value=root),
            patch.object(postmerge, "_git", return_value=(0, "origin")),
            patch.object(postmerge, "run") as cleanup,
        ):
            postmerge.auto(xt)
            cleanup.assert_not_called()

    def test_git_in_test_process_uses_its_own_index(self) -> None:
        git = shutil.which("git")
        assert git
        with tempfile.TemporaryDirectory() as tmp:
            repo = Path(tmp) / "inner"
            env = os.environ.copy()
            for key in ("GIT_DIR", "GIT_COMMON_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE"):
                env.pop(key, None)
            subprocess.run([git, "init", "-q", str(repo)], env=env, check=True)  # noqa: S603 - repo tạm
            parent = Path(tmp) / "outer"
            env.update(
                GIT_DIR=str(parent / ".git/worktrees/linked"),
                GIT_COMMON_DIR=str(parent / ".git"),
                GIT_WORK_TREE=str(parent),
                GIT_INDEX_FILE=str(parent / "index"),
            )
            result = subprocess.run(  # noqa: S603 - chỉ đọc đường dẫn index của repo tạm
                [
                    sys.executable,
                    "-c",
                    "import tests, subprocess, sys; sys.exit(subprocess.call(sys.argv[1:]))",
                    git,
                    "-C",
                    str(repo),
                    "rev-parse",
                    "--path-format=absolute",
                    "--git-path",
                    "index",
                ],
                cwd=Path(__file__).resolve().parents[1],
                env=env,
                capture_output=True,
                text=True,
            )
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual(Path(result.stdout.strip()).resolve(), (repo / ".git/index").resolve())
