"""Kiểm `xmcp setup`: cấp token rồi lưu vào chỗ client đọc mà không để lộ token."""

from __future__ import annotations

import contextlib
import io
import json
import tempfile
import tomllib
import unittest
from pathlib import Path
from unittest import mock

from xmcp import cli
from xmcp.auth import AuthError, authenticate, issue_agent
from xmcp.client_config import ClientConfigError, token_env
from xmcp.config import ConfigError
from xmcp.setup_client import BACKUP_SUFFIX, SetupResult, _drop_our_tables, setup
from xmcp.store import Store


class SetupTest(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.home = Path(self.tmp.name) / "home"
        self.store = Store.open(Path(self.tmp.name) / "hub.db")
        self.addCleanup(self.store.close)
        self.env: dict[str, str] = {}

    def run_setup(self, client: str, **kw: object) -> SetupResult:
        return setup(self.store, client, home=self.home, set_env=self.env.__setitem__, **kw)  # type: ignore[arg-type]  # cố ý truyền sai kiểu để kiểm lỗi

    def agent_row(self, name: str) -> dict[str, object] | None:
        row = self.store.conn.execute("SELECT name, cad_write FROM agent WHERE name = ?", (name,)).fetchone()
        return dict(row) if row else None

    def test_token_env_is_per_client(self) -> None:
        self.assertEqual(token_env("claude-code"), "XMCP_TOKEN_CLAUDE_CODE")
        self.assertEqual(token_env("codex"), "XMCP_TOKEN_CODEX")
        self.assertEqual(token_env("antigravity"), "XMCP_TOKEN_ANTIGRAVITY")
        with self.assertRaises(ClientConfigError):
            token_env("grok")

    def test_codex_new_agent_token_goes_to_env_not_file(self) -> None:
        result = self.run_setup("codex", cad_write=True)
        self.assertTrue(result.created)
        self.assertTrue(result.cad_write)
        token = self.env["XMCP_TOKEN_CODEX"]
        agent = authenticate(self.store, token)
        self.assertEqual((agent.name, agent.cad_write), ("codex", True))
        text = (self.home / ".codex" / "config.toml").read_text(encoding="utf-8")
        self.assertNotIn(token, text)
        servers = tomllib.loads(text)["mcp_servers"]
        self.assertEqual(sorted(servers), ["xmcp", "xmcp-cad"])
        self.assertEqual(servers["xmcp-cad"]["url"], "http://127.0.0.1:8930/mcp/cad")
        self.assertEqual(servers["xmcp"]["bearer_token_env_var"], "XMCP_TOKEN_CODEX")
        self.assertNotIn(token, result.describe())

    def test_read_only_by_default(self) -> None:
        self.run_setup("codex")
        self.assertEqual(self.agent_row("codex"), {"name": "codex", "cad_write": 0})

    def test_codex_keeps_other_tables_and_replaces_ours(self) -> None:
        path = self.home / ".codex" / "config.toml"
        path.parent.mkdir(parents=True)
        original = (
            'model = "x"\n\n[mcp_servers.other]\nurl = "http://example.invalid/mcp"\n\n'
            '[mcp_servers.xmcp]\nurl = "http://old"\nbearer_token_env_var = "OLD"\n\n'
            '[mcp_servers.xmcp.env]\nA = "1"\n\n[tui]\ntheme = "dark"\n'
        )
        path.write_text(original, encoding="utf-8")
        self.run_setup("codex")
        data = tomllib.loads(path.read_text(encoding="utf-8"))
        self.assertEqual(data["model"], "x")
        self.assertEqual(data["tui"], {"theme": "dark"})
        self.assertEqual(data["mcp_servers"]["other"]["url"], "http://example.invalid/mcp")
        self.assertEqual(data["mcp_servers"]["xmcp"]["url"], "http://127.0.0.1:8930/mcp")
        self.assertNotIn("env", data["mcp_servers"]["xmcp"])
        backup = path.with_name(path.name + BACKUP_SUFFIX)
        self.assertEqual(backup.read_text(encoding="utf-8"), original)
        self.run_setup("codex")  # lần hai: bản sao lưu gốc không bị ghi đè
        self.assertEqual(backup.read_text(encoding="utf-8"), original)

    def test_resetup_rotates_token_and_keeps_existing_write_grant(self) -> None:
        self.run_setup("codex", cad_write=True)
        first = self.env["XMCP_TOKEN_CODEX"]
        result = self.run_setup("codex")  # không --cad-write: không thu hồi quyền đã cấp
        self.assertFalse(result.created)
        self.assertTrue(result.cad_write)
        self.assertIn("token cũ", result.describe())
        with self.assertRaises(AuthError):
            authenticate(self.store, first)
        self.assertTrue(authenticate(self.store, self.env["XMCP_TOKEN_CODEX"]).cad_write)

    def test_resetup_grants_write_when_asked(self) -> None:
        issue_agent(self.store, "codex", "codex")
        self.run_setup("codex", cad_write=True)
        self.assertEqual(self.agent_row("codex"), {"name": "codex", "cad_write": 1})

    def test_antigravity_writes_token_into_json_and_merges(self) -> None:
        path = self.home / ".gemini" / "config" / "mcp_config.json"
        path.parent.mkdir(parents=True)
        path.write_text(
            json.dumps({"mcpServers": {"khac": {"serverUrl": "http://x"}}, "k": 1}), encoding="utf-8"
        )
        result = self.run_setup("antigravity", cad_write=True)
        self.assertIsNone(result.env_var)
        self.assertEqual(self.env, {})
        data = json.loads(path.read_text(encoding="utf-8"))
        self.assertEqual(data["k"], 1)
        self.assertEqual(data["mcpServers"]["khac"], {"serverUrl": "http://x"})
        auth = data["mcpServers"]["xmcp-cad"]["headers"]["Authorization"]
        self.assertEqual(data["mcpServers"]["xmcp"]["serverUrl"], "http://127.0.0.1:8930/mcp")
        agent = authenticate(self.store, auth.removeprefix("Bearer "))
        self.assertEqual((agent.name, agent.cad_write), ("antigravity", True))
        self.assertNotIn(auth.removeprefix("Bearer "), result.describe())

    def test_antigravity_new_file(self) -> None:
        self.run_setup("antigravity")
        data = json.loads((self.home / ".gemini" / "config" / "mcp_config.json").read_text(encoding="utf-8"))
        self.assertEqual(sorted(data["mcpServers"]), ["xmcp", "xmcp-cad"])

    def test_antigravity_refuses_broken_or_odd_json_without_changes(self) -> None:
        path = self.home / ".gemini" / "config" / "mcp_config.json"
        path.parent.mkdir(parents=True)
        for bad in ("{not json", "[1, 2]", json.dumps({"mcpServers": []})):
            path.write_text(bad, encoding="utf-8")
            with self.assertRaises(ConfigError):
                self.run_setup("antigravity")
            self.assertEqual(path.read_text(encoding="utf-8"), bad)
            self.assertIsNone(self.agent_row("antigravity"))

    def test_dry_run_changes_nothing(self) -> None:
        result = self.run_setup("codex", cad_write=True, dry_run=True)
        self.assertTrue(result.dry_run)
        self.assertIn("chưa đổi gì", result.describe())
        self.assertEqual(self.env, {})
        self.assertFalse((self.home / ".codex").exists())
        self.assertIsNone(self.agent_row("codex"))

    def test_env_failure_leaves_store_and_files_untouched(self) -> None:
        issue_agent(self.store, "codex", "codex")
        old_hash = self.store.conn.execute("SELECT token_hash FROM agent WHERE name='codex'").fetchone()[0]

        def boom(name: str, value: str) -> None:
            raise ConfigError("không đặt được biến")

        with self.assertRaises(ConfigError):
            setup(self.store, "codex", home=self.home, set_env=boom)
        new_hash = self.store.conn.execute("SELECT token_hash FROM agent WHERE name='codex'").fetchone()[0]
        self.assertEqual(old_hash, new_hash)
        self.assertFalse((self.home / ".codex" / "config.toml").exists())

    def test_rejects_unsupported_client_and_non_loopback(self) -> None:
        with self.assertRaises(ClientConfigError):
            self.run_setup("grok")
        with self.assertRaises(ConfigError):
            self.run_setup("codex", host="0.0.0.0")  # noqa: S104 - kiểm từ chối địa chỉ không phải loopback

    def test_custom_port_in_urls(self) -> None:
        self.run_setup("codex", port=9100)
        servers = tomllib.loads((self.home / ".codex" / "config.toml").read_text(encoding="utf-8"))[
            "mcp_servers"
        ]
        self.assertEqual(servers["xmcp"]["url"], "http://127.0.0.1:9100/mcp")

    def test_drop_our_tables_handles_quotes_and_comments(self) -> None:
        text = '[mcp_servers."xmcp"]  # cũ\nurl = "a"\n[mcp_servers.xmcp-cad]\nurl = "b"\n[keep]\nx = 1\n'
        self.assertEqual(_drop_our_tables(text), "[keep]\nx = 1")


class SetupCliTest(unittest.TestCase):
    def test_cli_prints_description_without_token(self) -> None:
        fake = SetupResult("codex", created=True, cad_write=True, dry_run=False, env_var="XMCP_TOKEN_CODEX")
        out = io.StringIO()
        with tempfile.TemporaryDirectory() as tmp:
            db = str(Path(tmp) / "hub.db")
            with mock.patch("xmcp.cli.setup", return_value=fake) as patched, contextlib.redirect_stdout(out):
                code = cli.main(["--db", db, "setup", "codex", "--cad-write", "--dry-run"])
        self.assertEqual(code, 0)
        kwargs = patched.call_args.kwargs
        self.assertTrue(kwargs["cad_write"])
        self.assertTrue(kwargs["dry_run"])
        self.assertIn("XMCP_TOKEN_CODEX", out.getvalue())

    def test_cli_rejects_unknown_client(self) -> None:
        with self.assertRaises(SystemExit), contextlib.redirect_stderr(io.StringIO()):
            cli.build_parser().parse_args(["setup", "grok"])


if __name__ == "__main__":
    unittest.main()
