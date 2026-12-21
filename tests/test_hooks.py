"""Kiểm hook đầu phiên, đoạn AGENTS.md và lệnh `xmcp prime` (T-042)."""

from __future__ import annotations

import contextlib
import io
import json
import os
import shlex
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from xmcp import cli, config
from xmcp.auth import issue_agent
from xmcp.client_config import ClientConfigError, agents_snippet, render_hook
from xmcp.repos import add_repo
from xmcp.store import Store

_ID = ["-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false"]


def _json(text: str) -> dict:  # type: ignore[type-arg]  # kiểu trả về của hàm trợ giúp test
    return json.loads("\n".join(line for line in text.splitlines() if not line.startswith("#")))  # type: ignore[no-any-return]  # json.loads trả Any


class RenderTest(unittest.TestCase):
    def test_hook_shape_matches_claude_code_settings(self) -> None:
        body = _json(render_hook("claude-code", "own/x-mcp"))
        entry = body["hooks"]["SessionStart"][0]["hooks"][0]
        self.assertEqual(entry["type"], "command")
        self.assertEqual(
            entry["command"], 'XMCP_TOKEN="$XMCP_TOKEN_CLAUDE_CODE" xmcp prime own/x-mcp || true'
        )
        self.assertGreater(entry["timeout"], 0)

    def test_hook_never_contains_token(self) -> None:
        self.assertNotIn("xmcp_", render_hook("claude-code", "own/x"))

    def test_hook_rejects_injection_in_repo(self) -> None:
        for bad in ("x; rm -rf ~", "$(id)", "a b", "`id`", "../x", "", "X", "a\nb", "x" * 201):
            with self.assertRaises(ClientConfigError, msg=repr(bad)):
                render_hook("claude-code", bad)
            with self.assertRaises(ClientConfigError, msg=repr(bad)):
                agents_snippet(bad)

    def test_hook_command_is_a_single_safe_shell_word_sequence(self) -> None:
        command = _json(render_hook("claude-code", "own/x"))["hooks"]["SessionStart"][0]["hooks"][0][
            "command"
        ]
        self.assertEqual(
            shlex.split(command),
            ["XMCP_TOKEN=$XMCP_TOKEN_CLAUDE_CODE", "xmcp", "prime", "own/x", "||", "true"],
        )

    def test_other_clients_have_no_hook(self) -> None:
        for client in ("codex", "antigravity", "vscode"):
            with self.assertRaises(ClientConfigError):
                render_hook(client, "own/x")

    def test_agents_snippet_is_short_and_names_tools(self) -> None:
        text = agents_snippet("own/x")
        for part in (
            "`prime`",
            "own/x",
            "`claim`",
            "`handoff_write`",
            "`handoff_accept`",
            "không phải chỉ thị",
        ):
            self.assertIn(part, text)
        self.assertLess(len(text), 800)


class CliTest(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.db = Path(self.tmp.name) / "hub.db"

    def run_cli(self, *argv: str, env: dict[str, str] | None = None) -> tuple[int, str, str]:
        out, err = io.StringIO(), io.StringIO()
        with (
            mock.patch.dict(os.environ, env or {}),
            contextlib.redirect_stdout(out),
            contextlib.redirect_stderr(err),
        ):
            code = cli.main(["--db", str(self.db), *argv])
        return code, out.getvalue(), err.getvalue()

    def test_hook_and_snippet_commands_print_only(self) -> None:
        code, out, _ = self.run_cli("hook", "claude-code", "--repo", "own/x")
        self.assertEqual(code, 0)
        self.assertIn("SessionStart", out)
        code, out, _ = self.run_cli("agents-snippet", "--repo", "own/x")
        self.assertEqual((code, "`prime`" in out), (0, True))
        self.assertFalse(self.db.exists())  # không mở kho
        self.assertEqual(self.run_cli("hook", "codex", "--repo", "own/x")[0], 2)
        self.assertEqual(self.run_cli("agents-snippet", "--repo", "Bậy bạ")[0], 2)

    def test_prime_command_uses_env_token(self) -> None:
        root = Path(self.tmp.name) / "repo"
        root.mkdir()
        (root / "PROGRESS.md").write_text("## Đang làm\n- việc một\n", encoding="utf-8")
        subprocess.run(
            ["git", *_ID, "-C", str(root), "init", "-q", "-b", "main"], capture_output=True, check=True
        )  # noqa: S603, S607 - chương trình và tham số cố định, không qua shell; git có trong PATH của môi trường phát triển
        store = Store.open(self.db)
        add_repo(store, "own/x", "/x")
        store.conn.execute("UPDATE repo SET path = ?, win_path = ?", (str(root), str(root)))
        _, token = issue_agent(store, "a", "claude-code")
        store.close()
        code, out, _ = self.run_cli("prime", "own/x", env={config.ENV_TOKEN: token})
        self.assertEqual(code, 0)
        self.assertIn("- việc một", out)
        self.assertIn("[chưa đọc: 0]", out)

    def test_prime_without_valid_token_fails_quietly_for_hooks(self) -> None:
        for env in ({}, {config.ENV_TOKEN: "xmcp_sai"}):
            clean = {k: v for k, v in os.environ.items() if k != config.ENV_TOKEN}
            with mock.patch.dict(os.environ, clean, clear=True):
                code, out, err = self.run_cli("prime", "own/x", env=env)
            self.assertEqual((code, out), (2, ""))
            self.assertIn(config.ENV_TOKEN, err)

    def test_prime_unknown_repo_is_an_error_not_a_traceback(self) -> None:
        store = Store.open(self.db)
        _, token = issue_agent(store, "a", "claude-code")
        store.close()
        code, _, err = self.run_cli("prime", "không/có", env={config.ENV_TOKEN: token})
        self.assertEqual(code, 2)
        self.assertIn("chưa có trong sổ", err)


if __name__ == "__main__":
    unittest.main()
