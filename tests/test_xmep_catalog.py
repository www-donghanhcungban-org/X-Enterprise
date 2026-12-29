"""Tra cứu cục bộ, kể cả khi AutoCAD đang đóng."""

import re
import unittest
from pathlib import Path
from typing import Never
from unittest.mock import patch

from mcp import Client

from xmcp.auth import authenticate, issue_agent, rotate_token
from xmcp.cad_server import build_cad_server
from xmcp.store import Store


class Catalog(unittest.IsolatedAsyncioTestCase):
    async def test_rotation_revokes_catalog_access_on_the_next_call(self) -> None:
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        _, token = issue_agent(store, "ai", "claude-code")
        server = build_cad_server(store)
        args = {"app": "autocad", "search": "xmep:XE_XUATKL"}
        with patch("xmcp.server.bearer_token", return_value=token) as header:
            async with Client(server) as client:
                self.assertFalse((await client.call_tool("cad_catalog", args)).is_error)
                replacement = rotate_token(store, "ai")
                denied = await client.call_tool("cad_catalog", args)
                self.assertTrue(denied.is_error)
                self.assertNotIn("XE_XUATKL", str(denied.content))
                header.return_value = replacement
                self.assertFalse((await client.call_tool("cad_catalog", args)).is_error)

    async def test_mcp_catalog(self) -> None:
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        _, token = issue_agent(store, "ai", "claude-code")

        def unexpected_bridge(app: str) -> Never:
            self.fail(f"Tra cứu X-MEP đã mở bridge {app}")

        server = build_cad_server(
            store, fixed_agent=authenticate(store, token), bridge_factory=unexpected_bridge
        )
        root = Path(__file__).resolve().parents[1]
        expected = set()
        for f in (root / "addin/XMep/AutoCAD/Modules").glob("*.cs"):
            expected.update(re.findall(r'\[CommandMethod\("([^"]+)"', f.read_text("utf8")))
        async with Client(server) as client:

            async def search(term: str, limit: int) -> str:
                result = await client.call_tool(
                    "cad_catalog",
                    {"app": "autocad", "search": "xmep:" + term, "limit": limit, "max_chars": 12000},
                )
                self.assertFalse(result.is_error)
                return "".join(c.text for c in result.content if hasattr(c, "text"))

            text = await search("", 100)
            self.assertEqual(set(re.findall(r"(?m)^(XE_\w+)", text)), expected)
            self.assertIn("XE_XUATKL", await search("xe_xuatkl", 1))
            self.assertEqual((await search("PCCC", 2)).count("XE_"), 2)
            self.assertIn("0 kết quả", await search("XYZ;QUIT", 3))
            for limit in (0, 101):
                bad = await client.call_tool(
                    "cad_catalog", {"app": "autocad", "search": "xmep:", "limit": limit}
                )
                self.assertTrue(bad.is_error)
