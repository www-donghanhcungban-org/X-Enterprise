"""Kiểm end-to-end qua HTTP thật: uvicorn + client MCP + token trong header (T-017)."""

from __future__ import annotations

import asyncio
import socket
import tempfile
import threading
import time
import unittest
from pathlib import Path
from typing import Any

import httpx2
import uvicorn
from mcp import Client
from mcp.client.streamable_http import streamable_http_client

from xmcp.auth import issue_agent
from xmcp.server import build_app
from xmcp.store import Store


def _free_port() -> int:
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return int(sock.getsockname()[1])


class E2ETest(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        db = Path(self.tmp.name) / "hub.db"
        seed = Store.open(db)
        self.tok_a = issue_agent(seed, "a", "claude-code")[1]
        self.tok_b = issue_agent(seed, "b", "codex")[1]
        seed.close()
        self.port = _free_port()
        self.server: uvicorn.Server | None = None

        def run() -> None:
            store = Store.open(db)  # kết nối SQLite phải tạo trong luồng dùng nó
            config = uvicorn.Config(
                build_app(store, "127.0.0.1", self.port), host="127.0.0.1", port=self.port, log_level="error"
            )
            self.server = uvicorn.Server(config)
            asyncio.run(self.server.serve())
            store.close()

        self.thread = threading.Thread(target=run, daemon=True)
        self.thread.start()
        for _ in range(100):
            if self.server is not None and self.server.started:
                break
            time.sleep(0.05)
        else:  # pragma: no cover
            self.fail("máy chủ không khởi động")
        self.addCleanup(self._stop)

    def _stop(self) -> None:
        assert self.server is not None
        self.server.should_exit = True
        self.thread.join(timeout=10)

    def _client(self, token: str | None) -> Client:
        headers = {"Authorization": f"Bearer {token}"} if token else {}
        http = httpx2.AsyncClient(headers=headers)
        return Client(streamable_http_client(f"http://127.0.0.1:{self.port}/mcp", http_client=http))

    async def test_two_agents_exchange_message_over_http(self) -> None:
        async with self._client(self.tok_a) as a:
            sent = await a.call_tool("msg_send", {"body": "xin chào qua HTTP", "to": ["b"]})
            self.assertIn("đã gửi tin #1", _text(sent))
        async with self._client(self.tok_b) as b:
            inbox = _text(await b.call_tool("msg_inbox", {}))
            self.assertIn("xin chào qua HTTP", inbox)
            self.assertIn("từ a", inbox)  # danh tính người gửi lấy từ token, không do client khai
            tools = {t.name for t in (await b.list_tools()).tools}
            self.assertEqual(len(tools), 10)

    async def test_bad_or_missing_token_is_rejected(self) -> None:
        for token in (None, "xmcp_sai"):
            with self.assertRaises(Exception):  # noqa: B017 - lỗi 401 từ transport, kiểu cụ thể do SDK quyết định
                async with self._client(token) as client:
                    await client.list_tools()

    async def test_foreign_host_header_is_rejected(self) -> None:
        async with httpx2.AsyncClient() as http:
            reply = await http.post(
                f"http://127.0.0.1:{self.port}/mcp",
                headers={
                    "Host": "evil.example",
                    "Authorization": f"Bearer {self.tok_a}",
                    "Content-Type": "application/json",
                },
                content=b"{}",
            )
        self.assertEqual(reply.status_code, 421)


def _text(result: Any) -> str:
    return "\n".join(getattr(block, "text", "") for block in result.content)


if __name__ == "__main__":
    unittest.main()
