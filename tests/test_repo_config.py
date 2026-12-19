"""Cấu hình kết nối client nằm trong repo: clone là dùng được, và không chứa token."""

from __future__ import annotations

import json
import re
import tomllib
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
TOKEN_SHAPE = re.compile(r"xmcp_[A-Za-z0-9_-]{20,}")


class RepoConfigTest(unittest.TestCase):
    def test_claude_code_mcp_json(self) -> None:
        text = (ROOT / ".mcp.json").read_text(encoding="utf-8")
        servers = json.loads(text)["mcpServers"]
        self.assertEqual(sorted(servers), ["xmcp", "xmcp-cad"])
        self.assertEqual(servers["xmcp"]["url"], "http://127.0.0.1:8930/mcp")
        self.assertEqual(servers["xmcp-cad"]["url"], "http://127.0.0.1:8930/mcp/cad")
        for server in servers.values():
            self.assertEqual(server["headers"]["Authorization"], "Bearer ${XMCP_TOKEN_CLAUDE_CODE}")
        self.assertIsNone(TOKEN_SHAPE.search(text))

    def test_codex_config_toml(self) -> None:
        text = (ROOT / ".codex" / "config.toml").read_text(encoding="utf-8")
        servers = tomllib.loads(text)["mcp_servers"]
        self.assertEqual(sorted(servers), ["xmcp", "xmcp-cad"])
        self.assertEqual(servers["xmcp"]["url"], "http://127.0.0.1:8930/mcp")
        self.assertEqual(servers["xmcp-cad"]["url"], "http://127.0.0.1:8930/mcp/cad")
        for server in servers.values():
            self.assertEqual(server["bearer_token_env_var"], "XMCP_TOKEN_CODEX")
        self.assertIsNone(TOKEN_SHAPE.search(text))


if __name__ == "__main__":
    unittest.main()
