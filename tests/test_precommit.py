"""Kiểm cảnh báo trước commit (T-041)."""

from __future__ import annotations

import contextlib
import io
import os
import shlex
import subprocess
import tempfile
import unittest
from datetime import UTC, datetime, timedelta
from pathlib import Path
from unittest import mock

from xmcp import cli, config
from xmcp.auth import issue_agent
from xmcp.claims import acquire
from xmcp.client_config import ClientConfigError
from xmcp.precommit import check, path_matches, render, render_git_hook
from xmcp.repo_reader import staged_paths
from xmcp.repos import add_repo
from xmcp.store import Store

T0 = datetime(2026, 12, 18, 10, 0, 0, tzinfo=UTC)
_ID = ["-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false"]


def _git(root: Path, *args: str) -> None:
    subprocess.run(["git", *_ID, "-C", str(root), *args], capture_output=True, check=True)  # noqa: S603, S607 - chương trình và tham số cố định, không qua shell; git có trong PATH của môi trường phát triển


class MatchTest(unittest.TestCase):
    def test_path_matches_table(self) -> None:
        cases = [
            ("src/auth/login.py", "src/auth/**", True),
            ("src/auth/login.py", "src/auth", True),  # thư mục chính xác phủ cả cây
            ("src/auth", "src/auth", True),
            ("src/authors/x.py", "src/auth", False),
            ("src/a.py", "src/*.py", True),
            ("src/sub/a.py", "src/*.py", False),  # * không vượt qua '/'
            ("src/sub/a.py", "src/**/*.py", True),
            ("src/a.py", "src/**/*.py", True),  # ** khớp cả không có tầng giữa
            ("a.py", "**", True),
            ("docs/x.md", "src/**", False),
            ("src/ab.py", "src/a?.py", True),
            ("src/abc.py", "src/a?.py", False),
            (".github/ci.yml", ".github/**", True),
            ("src\\win\\x.py", "src/win/**", True),  # dấu '\' của Windows
            ("src/a.c++", "src/*.c++", True),  # ký tự đặc biệt regex được escape
        ]
        for path, glob, expected in cases:
            self.assertEqual(path_matches(path, glob), expected, f"{path} vs {glob}")


class CheckTest(unittest.TestCase):
    def setUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        add_repo(self.store, "own/x", "/x")
        self.a = issue_agent(self.store, "a", "claude-code")[0].id
        self.b = issue_agent(self.store, "b", "codex")[0].id

    def test_conflict_only_with_other_agents_active_claims(self) -> None:
        acquire(self.store, self.a, "own/x", path_globs=["src/auth/**"], task_ref="T-012", now=T0)
        hits = check(self.store, self.b, "own/x", ["src/auth/login.py", "docs/x.md"], now=T0)
        self.assertEqual(
            [(c.path, c.holder, c.task_ref) for c in hits], [("src/auth/login.py", "a", "T-012")]
        )
        self.assertEqual(
            check(self.store, self.a, "own/x", ["src/auth/login.py"], now=T0), []
        )  # claim của chính mình
        self.assertEqual(
            check(self.store, self.b, "own/x", ["src/auth/x"], now=T0 + timedelta(hours=3)), []
        )  # hết hạn

    def test_each_file_reported_once_per_claim(self) -> None:
        acquire(self.store, self.a, "own/x", path_globs=["src/**", "src/auth/**"], now=T0)
        self.assertEqual(len(check(self.store, self.b, "own/x", ["src/auth/x.py"], now=T0)), 1)

    def test_unknown_agent(self) -> None:
        with self.assertRaises(ValueError):
            check(self.store, 9999, "own/x", ["x"])

    def test_render(self) -> None:
        self.assertEqual(render([]), "")
        acquire(self.store, self.a, "own/x", path_globs=["src/**"], task_ref="T-1", now=T0)
        text = render(check(self.store, self.b, "own/x", ["src/x.py"], now=T0))
        for part in ("src/x.py", "a giữ 'src/**'", "T-1", "độc quyền", "chỉ là cảnh báo"):
            self.assertIn(part, text)


class GitHookTest(unittest.TestCase):
    def test_render_git_hook_modes(self) -> None:
        warn = render_git_hook("own/x")
        self.assertTrue(warn.startswith("#!/bin/sh\n"))
        self.assertIn("xmcp precommit --repo own/x || true", warn)
        strict = render_git_hook("own/x", strict=True)
        self.assertIn("--strict", strict)
        self.assertNotIn("|| true", strict)
        self.assertNotIn("exec", warn)  # exec thay luôn shell, `|| true` thành vô nghĩa
        self.assertEqual(shlex.split(warn.splitlines()[-1])[:2], ["xmcp", "precommit"])

    def test_rejects_injection(self) -> None:
        for bad in ("x; rm -rf ~", "$(id)", "a b", ""):
            with self.assertRaises(ClientConfigError):
                render_git_hook(bad)


class CliTest(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.db = Path(self.tmp.name) / "hub.db"
        self.root = Path(self.tmp.name) / "repo"
        self.root.mkdir()
        _git(self.root, "init", "-q", "-b", "main")
        store = Store.open(self.db)
        add_repo(store, "own/x", "/x")
        self.a = issue_agent(store, "a", "claude-code")[0].id
        _, self.tok_b = issue_agent(store, "b", "codex")
        acquire(store, self.a, "own/x", path_globs=["src/**"], task_ref="T-9")
        store.close()

    def stage(self, name: str) -> None:
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text("x", encoding="utf-8")
        _git(self.root, "add", name)

    def run_cli(self, *argv: str, token: str | None = None) -> tuple[int, str, str]:
        out, err = io.StringIO(), io.StringIO()
        env = {k: v for k, v in os.environ.items() if k != config.ENV_TOKEN}
        if token:
            env[config.ENV_TOKEN] = token
        with (
            mock.patch.dict(os.environ, env, clear=True),
            contextlib.redirect_stdout(out),
            contextlib.redirect_stderr(err),
        ):
            code = cli.main(["--db", str(self.db), *argv])
        return code, out.getvalue(), err.getvalue()

    def test_staged_paths(self) -> None:
        self.assertEqual(staged_paths(self.root), [])
        self.stage("src/mới.py")
        self.stage("a b.txt")
        self.assertEqual(sorted(staged_paths(self.root) or []), ["a b.txt", "src/mới.py"])
        with tempfile.TemporaryDirectory() as plain:
            self.assertIsNone(staged_paths(Path(plain)))

    def test_warns_but_does_not_block_by_default(self) -> None:
        self.stage("src/x.py")
        code, _, err = self.run_cli(
            "precommit", "--repo", "own/x", "--root", str(self.root), token=self.tok_b
        )
        self.assertEqual(code, 0)
        self.assertIn("a giữ 'src/**'", err)

    def test_strict_blocks_only_on_conflict(self) -> None:
        self.stage("docs/ok.md")
        args = ("precommit", "--repo", "own/x", "--root", str(self.root), "--strict")
        self.assertEqual(self.run_cli(*args, token=self.tok_b)[0], 0)
        self.stage("src/x.py")
        self.assertEqual(self.run_cli(*args, token=self.tok_b)[0], 1)

    def test_never_breaks_commit_on_environment_problems(self) -> None:
        base = ("precommit", "--root", str(self.root), "--strict")
        self.stage("src/x.py")
        self.assertEqual(self.run_cli(*base, "--repo", "own/x")[0], 0)  # thiếu token
        self.assertEqual(self.run_cli(*base, "--repo", "own/x", token="xmcp_sai")[0], 0)  # noqa: S106 - token sai có chủ ý
        self.assertEqual(self.run_cli(*base, "--repo", "không/có", token=self.tok_b)[0], 0)
        with tempfile.TemporaryDirectory() as plain:
            code, _, err = self.run_cli(
                "precommit", "--repo", "own/x", "--root", plain, "--strict", token=self.tok_b
            )
        self.assertEqual(code, 0)
        self.assertIn("không đọc được", err)

    def test_precommit_hook_command_prints_only(self) -> None:
        code, out, _ = self.run_cli("precommit-hook", "--repo", "own/x")
        self.assertEqual((code, "\nxmcp precommit" in out), (0, True))
        self.assertEqual(self.run_cli("precommit-hook", "--repo", "bậy bạ")[0], 2)


if __name__ == "__main__":
    unittest.main()
