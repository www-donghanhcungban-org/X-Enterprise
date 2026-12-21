"""Kiểm bộ sinh cấu hình client (T-019)."""

from __future__ import annotations

import contextlib
import io
import json
import tomllib
import unittest

from xmcp import cli
from xmcp.client_config import CLIENTS, TOKEN_PLACEHOLDER, ClientConfigError, render
from xmcp.config import ENV_TOKEN, ConfigError


def _strip_comments(text: str) -> str:
    return "\n".join(line for line in text.splitlines() if not line.startswith("#"))


class RenderTest(unittest.TestCase):
    def test_claude_code_json_uses_env_expansion(self) -> None:
        body = json.loads(_strip_comments(render("claude-code")))
        server = body["mcpServers"]["xmcp"]
        self.assertEqual(server["type"], "http")
        self.assertEqual(server["url"], "http://127.0.0.1:8930/mcp")
        self.assertEqual(server["headers"]["Authorization"], "Bearer ${XMCP_TOKEN_CLAUDE_CODE}")

    def test_codex_toml_uses_bearer_env_var(self) -> None:
        body = tomllib.loads(_strip_comments(render("codex", port=9000, name="hub")))
        self.assertEqual(
            body["mcp_servers"]["hub"],
            {"url": "http://127.0.0.1:9000/mcp", "bearer_token_env_var": f"{ENV_TOKEN}_CODEX"},
        )

    def test_codex_auto_approve_is_opt_in_comment_only(self) -> None:
        text = render("codex")
        self.assertIn('# default_tools_approval_mode = "approve"', text)
        parsed = tomllib.loads(text)  # cả file (kể cả comment) vẫn là TOML hợp lệ
        self.assertNotIn("default_tools_approval_mode", parsed["mcp_servers"]["xmcp"])

    def test_antigravity_leaves_token_blank_and_warns(self) -> None:
        text = render("antigravity")
        server = json.loads(_strip_comments(text))["mcpServers"]["xmcp"]
        self.assertEqual(server["serverUrl"], "http://127.0.0.1:8930/mcp")
        self.assertEqual(server["headers"]["Authorization"], f"Bearer {TOKEN_PLACEHOLDER}")
        self.assertIn("CHƯA XÁC MINH", text)

    def test_never_emits_a_real_token_shape(self) -> None:
        for client in CLIENTS:
            self.assertNotIn("xmcp_", render(client))

    def test_ipv6_loopback_url_is_bracketed(self) -> None:
        self.assertIn("http://[::1]:8930/mcp", render("codex", host="::1"))

    def test_rejects_bad_inputs(self) -> None:
        with self.assertRaises(ClientConfigError):
            render("vscode")
        with self.assertRaises(ClientConfigError):
            render("codex", name='x"\n[evil]')  # chặn chèn TOML/JSON qua tên
        with self.assertRaises(ConfigError):
            render("codex", host="0.0.0.0")  # noqa: S104 - kiểm hub từ chối địa chỉ nghe rộng
        with self.assertRaises(ConfigError):
            render("codex", port=0)


class CliConfigTest(unittest.TestCase):
    def run_cli(self, *argv: str) -> tuple[int, str, str]:
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = cli.main(list(argv))
        return code, out.getvalue(), err.getvalue()

    def test_prints_only_and_touches_no_store(self) -> None:
        code, out, _ = self.run_cli("--db", "/không/tồn/tại/hub.db", "config", "codex")
        self.assertEqual(code, 0)
        self.assertIn("[mcp_servers.xmcp]", out)

    def test_errors_exit_2(self) -> None:
        self.assertEqual(self.run_cli("config", "codex", "--host", "0.0.0.0")[0], 2)  # noqa: S104 - kiểm hub từ chối địa chỉ nghe rộng
        self.assertEqual(self.run_cli("config", "codex", "--name", "a b")[0], 2)


if __name__ == "__main__":
    unittest.main()
