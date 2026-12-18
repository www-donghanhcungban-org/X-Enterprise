"""Snapshot `tools/list` và ngân sách token (T-018; STD-AI-006, AI-PROTO-015).

Đổi tên, mô tả hay lược đồ tool là thay đổi giao ước với mọi AI client: test này đỏ cho tới khi snapshot được cập nhật
có chủ ý (`XMCP_UPDATE_SNAPSHOT=1 python -m unittest tests.test_tools_snapshot`) và diff snapshot được review.
"""

from __future__ import annotations

import json
import os
import unittest
from pathlib import Path
from typing import Any

from mcp import Client

from xmcp.auth import Agent
from xmcp.server import build_server
from xmcp.store import Store

SNAPSHOT = Path(__file__).parent / "snapshots" / "tools_list.json"
# Ngân sách ngữ cảnh cho toàn bộ `tools/list` (ước lượng ~4 ký tự/token). Vượt = tool phình, phải cắt mô tả/tham số.
MAX_TOKENS = 1500  # hiện ~1100; chừa chỗ cho `claim` (T-040)
MAX_DESCRIPTION_CHARS = 300


async def current_tools() -> list[dict[str, Any]]:
    store = Store.open(":memory:")
    try:
        server = build_server(store, fixed_agent=Agent(1, "snapshot", "snapshot", False))
        async with Client(server) as client:
            listed = (await client.list_tools()).tools
    finally:
        store.close()
    return sorted(
        ({"name": t.name, "description": t.description, "inputSchema": t.input_schema} for t in listed),
        key=lambda t: str(t["name"]),
    )


def render(tools: list[dict[str, Any]]) -> str:
    return json.dumps(tools, ensure_ascii=False, indent=2, sort_keys=True) + "\n"


class ToolsSnapshotTest(unittest.IsolatedAsyncioTestCase):
    async def test_matches_snapshot(self) -> None:
        text = render(await current_tools())
        if (
            os.environ.get("XMCP_UPDATE_SNAPSHOT") == "1"
        ):  # pragma: no cover - chỉ khi người cập nhật có chủ ý
            SNAPSHOT.write_text(text, encoding="utf-8", newline="\n")
        self.assertEqual(
            text,
            SNAPSHOT.read_text(encoding="utf-8").replace("\r\n", "\n"),
            "tools/list đổi so với snapshot; cập nhật có chủ ý bằng XMCP_UPDATE_SNAPSHOT=1 và review diff",
        )

    async def test_token_budget(self) -> None:
        tools = await current_tools()
        estimated = len(json.dumps(tools, ensure_ascii=False, separators=(",", ":"))) / 4
        self.assertLessEqual(
            estimated, MAX_TOKENS, f"tools/list ~{estimated:.0f} token, ngân sách {MAX_TOKENS}"
        )

    async def test_every_tool_is_documented_and_bounded(self) -> None:
        for tool in await current_tools():
            description = str(tool["description"])
            self.assertTrue(description.strip(), f"{tool['name']} thiếu mô tả")
            self.assertLessEqual(len(description), MAX_DESCRIPTION_CHARS, f"{tool['name']} mô tả quá dài")
            self.assertEqual(tool["inputSchema"]["type"], "object")

    async def test_ctx_parameter_never_leaks_into_schema(self) -> None:
        for tool in await current_tools():
            self.assertNotIn("ctx", tool["inputSchema"].get("properties", {}), tool["name"])

    async def test_read_and_write_tools_are_separated_by_name(self) -> None:
        names = {str(t["name"]) for t in await current_tools()}
        self.assertEqual(len(names), 10)
        # Không có tool CAD ở điểm cuối này (K-05): CAD đi qua /mcp/cad riêng.
        self.assertFalse({n for n in names if n.startswith("cad_")})


if __name__ == "__main__":
    unittest.main()
