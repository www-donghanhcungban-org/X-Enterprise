"""Kiểm bộ đọc repo (T-013)."""

from __future__ import annotations

import hashlib
import os
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from xmcp import repo_reader
from xmcp.repo_reader import MAX_DIRTY, MAX_SECTION_CHARS, local_path, read_git, read_progress, snapshot
from xmcp.repos import Repo

_ID = ["-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false"]


def _git(root: Path, *args: str) -> str:
    done = subprocess.run(["git", *_ID, "-C", str(root), *args], capture_output=True, check=True, text=True)  # noqa: S603, S607 - chương trình và tham số cố định, không qua shell; git có trong PATH của môi trường phát triển
    return done.stdout.strip()


def _init(root: Path) -> None:
    _git(root, "init", "-q", "-b", "main")
    (root / "a.txt").write_text("a", encoding="utf-8")
    _git(root, "add", "a.txt")
    _git(root, "commit", "-q", "-m", "đầu")


PROGRESS = """# PROGRESS.md

## Đang làm

- việc một

## Tiếp theo

1. việc hai

## Mục lạ

bỏ qua

## Quyết định

- chọn A

## Bàn giao phiên

- commit cuối
"""


class ProgressTest(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)

    def test_missing_file(self) -> None:
        self.assertEqual(read_progress(self.root), repo_reader.ProgressInfo(exists=False))

    def test_four_sections_and_hash(self) -> None:
        raw = PROGRESS.encode("utf-8")
        (self.root / "PROGRESS.md").write_bytes(raw)
        info = read_progress(self.root)
        self.assertTrue(info.exists)
        self.assertEqual(info.sha256, hashlib.sha256(raw).hexdigest())
        self.assertEqual(
            info.sections,
            {
                "Đang làm": "- việc một",
                "Tiếp theo": "1. việc hai",
                "Quyết định": "- chọn A",
                "Bàn giao phiên": "- commit cuối",
            },
        )

    def test_missing_sections_and_truncation(self) -> None:
        body = "x" * (MAX_SECTION_CHARS + 10)
        (self.root / "PROGRESS.md").write_text(f"## Đang làm\n{body}\n", encoding="utf-8")
        info = read_progress(self.root)
        self.assertEqual(list(info.sections), ["Đang làm"])
        self.assertTrue(info.sections["Đang làm"].endswith("(đã cắt)"))
        self.assertLess(len(info.sections["Đang làm"]), MAX_SECTION_CHARS + 30)

    def test_invalid_utf8_does_not_crash(self) -> None:
        (self.root / "PROGRESS.md").write_bytes(b"## \xc4\x90ang l\xc3\xa0m\n\xff\xfe\n")
        self.assertIn("Đang làm", read_progress(self.root).sections)


class GitTest(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)

    def test_not_a_repo(self) -> None:
        self.assertEqual(read_git(self.root), repo_reader.GitState(is_repo=False))

    def test_empty_repo_without_commits(self) -> None:
        _git(self.root, "init", "-q", "-b", "main")
        self.assertEqual(read_git(self.root), repo_reader.GitState(is_repo=True))

    def test_no_default_branch_keeps_current_head(self) -> None:
        _init(self.root)
        _git(self.root, "branch", "-m", "topic")
        state = read_git(self.root)
        self.assertEqual(state.branch, "topic")
        self.assertEqual(state.head_sha, _git(self.root, "rev-parse", "HEAD"))
        self.assertIsNone(state.main_sha)

    def test_clean_and_dirty(self) -> None:
        _init(self.root)
        clean = read_git(self.root)
        self.assertTrue(clean.is_repo)
        self.assertEqual(clean.branch, "main")
        self.assertEqual(clean.head_sha, _git(self.root, "rev-parse", "HEAD"))
        self.assertEqual(clean.main_sha, clean.head_sha)
        self.assertEqual(clean.dirty, ())
        (self.root / "a.txt").write_text("đổi", encoding="utf-8")
        (self.root / "mới.txt").write_text("m", encoding="utf-8")
        self.assertEqual(sorted(read_git(self.root).dirty), ["a.txt", "mới.txt"])

    def test_branch_ahead_of_main_and_rename(self) -> None:
        _init(self.root)
        base = _git(self.root, "rev-parse", "HEAD")
        _git(self.root, "checkout", "-q", "-b", "feat/x")
        (self.root / "c.txt").write_text("c", encoding="utf-8")
        _git(self.root, "add", "c.txt")
        _git(self.root, "commit", "-q", "-m", "hai")
        _git(self.root, "mv", "c.txt", "b.txt")  # rename còn ở vùng staged, chưa commit
        state = read_git(self.root)
        self.assertEqual(state.branch, "feat/x")
        self.assertEqual(state.main_sha, base)
        self.assertNotEqual(state.head_sha, base)
        self.assertEqual(state.dirty, ("b.txt",))  # rename: chỉ đường dẫn mới, không lẫn đường dẫn gốc

    def test_dirty_is_capped(self) -> None:
        _init(self.root)
        for i in range(MAX_DIRTY + 5):
            (self.root / f"f{i}.txt").write_text("x", encoding="utf-8")
        state = read_git(self.root)
        self.assertEqual(len(state.dirty), MAX_DIRTY)
        self.assertTrue(state.dirty_truncated)

    def test_repo_config_cannot_run_commands(self) -> None:
        _init(self.root)
        marker = self.root.parent / (self.root.name + "-marker")
        self.addCleanup(lambda: marker.unlink(missing_ok=True))
        _git(self.root, "config", "core.fsmonitor", f"touch '{marker.as_posix()}'")
        read_git(self.root)
        self.assertFalse(marker.exists())

    def test_git_failure_modes(self) -> None:
        with mock.patch("subprocess.run", side_effect=FileNotFoundError):
            self.assertEqual(read_git(self.root), repo_reader.GitState(is_repo=False))
        with mock.patch("subprocess.run", side_effect=subprocess.TimeoutExpired("git", 5)):
            self.assertEqual(read_git(self.root), repo_reader.GitState(is_repo=False))

    def test_read_does_not_modify_repo(self) -> None:
        _init(self.root)
        (self.root / "PROGRESS.md").write_text(PROGRESS, encoding="utf-8")
        before = sorted(str(p.relative_to(self.root)) for p in self.root.rglob("*") if ".git" not in p.parts)
        index = (self.root / ".git" / "index").read_bytes()
        snapshot(self.root)
        after = sorted(str(p.relative_to(self.root)) for p in self.root.rglob("*") if ".git" not in p.parts)
        self.assertEqual(before, after)
        self.assertEqual(index, (self.root / ".git" / "index").read_bytes())

    def test_snapshot(self) -> None:
        _init(self.root)
        (self.root / "PROGRESS.md").write_text(PROGRESS, encoding="utf-8")
        snap = snapshot(self.root)
        self.assertEqual(snap.path, str(self.root))
        self.assertTrue(snap.progress.exists)
        self.assertEqual(snap.git.dirty, ("PROGRESS.md",))
        self.assertIsNone(snap.loop_verdict)


class PrefetchTest(unittest.TestCase):
    def test_prefetched_snapshot_is_used_once_then_fresh(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            repo_reader.prefetch(root)
            with mock.patch.object(repo_reader, "read_git") as git:
                first = snapshot(root)  # dùng bản chụp trước, không chạy git lại
                git.assert_not_called()
                snapshot(root)  # bản chụp trước chỉ dùng một lần
                git.assert_called_once()
            self.assertEqual(first.path, str(root))

    def test_stale_prefetch_is_ignored(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            repo_reader.prefetch(root)
            with (
                mock.patch("time.monotonic", return_value=1e12),
                mock.patch.object(repo_reader, "read_git") as git,
            ):
                snapshot(root)
                git.assert_called_once()


class LocalPathTest(unittest.TestCase):
    def test_local_path(self) -> None:
        repo = Repo(
            1, "a", "/home/u/a", "Ubuntu", "\\\\wsl.localhost\\Ubuntu\\home\\u\\a", None, False, "thu-cong"
        )
        expected = Path(repo.win_path or "") if os.name == "nt" else Path(repo.path)
        self.assertEqual(local_path(repo), expected)
        self.assertEqual(local_path(repo, windows=False), Path("/home/u/a"))
        self.assertEqual(local_path(repo, windows=True), Path(repo.win_path or ""))
        no_win = Repo(2, "b", "/x", None, None, None, False, "thu-cong")
        self.assertEqual(local_path(no_win, windows=True), Path("/x"))


if __name__ == "__main__":
    unittest.main()
