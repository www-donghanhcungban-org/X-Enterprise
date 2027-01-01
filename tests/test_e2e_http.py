"""Kiểm end-to-end qua HTTP thật: uvicorn + client MCP + token trong header (T-017)."""

from __future__ import annotations

import asyncio
import json
import os
import socket
import sys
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

from tests.fake_bridge import TOKEN, FakeBridge
from xmcp.auth import issue_agent
from xmcp.cad_bridge import BridgeClient
from xmcp.server import build_app
from xmcp.store import Store


def _held_port() -> socket.socket:
    """Giữ cổng từ lúc xin tới lúc máy chủ nhận. Thả ra giữa chừng thì cầu giả xin sau có thể lấy mất cổng đó."""
    sock = socket.socket()
    sock.bind(("127.0.0.1", 0))
    return sock


class E2ETest(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        db = Path(self.tmp.name) / "hub.db"
        seed = Store.open(db)
        self.tok_a = issue_agent(seed, "a", "claude-code")[1]
        self.tok_b = issue_agent(seed, "b", "codex")[1]
        seed.conn.execute("INSERT INTO repo(slug,path,source) VALUES('owner/repo','/unused','thu-cong')")
        seed.close()
        held = _held_port()
        self.addCleanup(held.close)
        self.port = int(held.getsockname()[1])
        self.server: uvicorn.Server | None = None
        self.bridge = FakeBridge()
        self.bridge.__enter__()
        self.addCleanup(self.bridge.__exit__)

        def run() -> None:
            store = Store.open(db)  # kết nối SQLite phải tạo trong luồng dùng nó
            app = build_app(
                store,
                "127.0.0.1",
                self.port,
                cad_bridge_factory=lambda name: BridgeClient(name, port=self.bridge.port, token=TOKEN),
            )
            config = uvicorn.Config(app, host="127.0.0.1", port=self.port, log_level="error")
            self.server = uvicorn.Server(config)
            asyncio.run(self.server.serve(sockets=[held]))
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

    def _client(self, token: str | None, path: str = "/mcp") -> Client:
        headers = {"Authorization": f"Bearer {token}"} if token else {}
        http = httpx2.AsyncClient(headers=headers)
        self.addAsyncCleanup(http.aclose)
        return Client(streamable_http_client(f"http://127.0.0.1:{self.port}{path}", http_client=http))

    async def test_cad_write_needs_the_permission_over_real_http(self) -> None:
        async with self._client(self.tok_a, "/mcp/cad") as cad:  # AI mặc định: chỉ đọc
            reply = await cad.call_tool("cad_preview", {"app": "autocad", "command": "delete_entities"})
            self.assertTrue(reply.is_error)
            self.assertIn("cad_write", _text(reply))
        self.assertEqual([r for r in self.bridge.requests if r["path"] == "/execute"], [])

    async def test_cad_endpoint_is_separate_from_main(self) -> None:
        async with self._client(self.tok_a, "/mcp/cad") as cad:
            names = sorted(t.name for t in (await cad.list_tools()).tools)
            self.assertEqual(
                names,
                [
                    "cad_block_catalog",
                    "cad_catalog",
                    "cad_commit",
                    "cad_job",
                    "cad_preview",
                    "cad_query",
                    "cad_status",
                ],
            )
            status = _text(await cad.call_tool("cad_status", {"app": "autocad"}))
            self.assertIn("autocad: đang chạy", status)
            reply = await cad.call_tool("cad_query", {"app": "autocad", "query": "layers", "limit": 3})
            self.assertFalse(reply.is_error)
        async with self._client(self.tok_a) as main:  # điểm cuối chính không lẫn tool CAD
            self.assertFalse({t.name for t in (await main.list_tools()).tools} & {"cad_status", "cad_query"})
        # token bridge không lộ ra phía client MCP
        self.assertNotIn(TOKEN, status)

    async def test_cad_endpoint_requires_hub_token(self) -> None:
        for token in (None, "xmcp_sai"):
            with self.assertRaises(Exception):  # noqa: B017 - kiểm lỗi chung từ thư viện
                async with self._client(token, "/mcp/cad") as cad:
                    await cad.list_tools()
        self.assertTrue(
            all("authorization" in r["headers"] or r["path"] == "/health" for r in self.bridge.requests)
        )

    async def test_two_agents_exchange_message_over_http(self) -> None:
        async with self._client(self.tok_a) as a:
            sent = await a.call_tool("msg_send", {"body": "xin chào qua HTTP", "to": ["b"]})
            self.assertIn("đã gửi tin #1", _text(sent))
        async with self._client(self.tok_b) as b:
            inbox = _text(await b.call_tool("msg_inbox", {}))
            self.assertIn("xin chào qua HTTP", inbox)
            self.assertIn("từ a", inbox)  # danh tính người gửi lấy từ token, không do client khai
            tools = {t.name for t in (await b.list_tools()).tools}
            self.assertEqual(len(tools), 13)
            self.assertTrue({"memory_recall", "memory_propose"} <= tools)

    async def test_branch_handoff_uses_token_identity(self) -> None:
        target = {"repo": "owner/repo", "branch": "feat/shared"}
        async with self._client(self.tok_a, "/mcp/branch") as a, self._client(self.tok_b, "/mcp/branch") as b:
            self.assertEqual([t.name for t in (await a.list_tools()).tools], ["branch_work"])
            acquired = await a.call_tool("branch_work", {"action": "acquire", **target})
            self.assertFalse(acquired.is_error, _text(acquired))
            lease_id = json.loads(_text(acquired))["lease_id"]
            denied = await b.call_tool("branch_work", {"action": "release", "lease_id": lease_id, **target})
            self.assertTrue(denied.is_error)
            released = await a.call_tool("branch_work", {"action": "release", "lease_id": lease_id, **target})
            self.assertFalse(released.is_error)
            takeover = await b.call_tool("branch_work", {"action": "acquire", **target})
            self.assertEqual(json.loads(_text(takeover))["holder"], "b")

    async def test_two_real_launchers_share_one_lease(self) -> None:
        ready = Path(self.tmp.name) / "ready"
        leave = Path(self.tmp.name) / "leave"
        branch = "xmcp/cli-pilot"

        async def launch(token: str, code: str) -> asyncio.subprocess.Process:
            return await asyncio.create_subprocess_exec(
                sys.executable,
                "-m",
                "xmcp",
                "branch-run",
                "--repo",
                "owner/repo",
                "--branch",
                branch,
                "--port",
                str(self.port),
                "--",
                sys.executable,
                "-c",
                code,
                env={**os.environ, "XMCP_TOKEN": token},
                stderr=asyncio.subprocess.PIPE,
            )

        stop_code = (
            "from pathlib import Path; import time; "
            f"Path({str(ready)!r}).touch(); "
            f"stop=Path({str(leave)!r}); "
            "exec('while not stop.exists(): time.sleep(0.02)')"
        )
        first = await launch(self.tok_a, stop_code)
        try:
            for _ in range(1500):  # tối đa 30 giây, đĩa chậm khởi động lâu
                if ready.exists() or first.returncode is not None:
                    break
                await asyncio.sleep(0.02)
            self.assertTrue(ready.exists())
            second = await launch(self.tok_b, "raise SystemExit(77)")
            _, error = await asyncio.wait_for(second.communicate(), 30)
            self.assertEqual(second.returncode, 2)
            self.assertIn("acquire", error.decode())
            leave.touch()
            _, error = await asyncio.wait_for(first.communicate(), 30)
            self.assertEqual(first.returncode, 0, error.decode())
            next_owner = await launch(self.tok_b, "pass")
            _, error = await asyncio.wait_for(next_owner.communicate(), 30)
            self.assertEqual(next_owner.returncode, 0, error.decode())
        finally:
            leave.touch()
            if first.returncode is None:
                first.kill()
                await first.wait()

    async def test_bad_or_missing_token_is_rejected(self) -> None:
        for token in (None, "xmcp_sai"):
            with self.assertRaises(Exception):  # noqa: B017 - lỗi 401 từ transport, kiểu cụ thể do SDK quyết định
                async with self._client(token) as client:
                    await client.list_tools()

    async def test_foreign_host_header_is_rejected(self) -> None:
        async with httpx2.AsyncClient() as http:
            for path in (
                "/mcp",
                "/mcp/cad",
                "/mcp/branch",
            ):  # host lạ bị chặn cả khi token hợp lệ, cả ở đường CAD
                reply = await http.post(
                    f"http://127.0.0.1:{self.port}{path}",
                    headers={
                        "Host": "evil.example",
                        "Authorization": f"Bearer {self.tok_a}",
                        "Content-Type": "application/json",
                    },
                    content=b"{}",
                )
                self.assertEqual(reply.status_code, 421, path)


def _text(result: Any) -> str:
    return "\n".join(getattr(block, "text", "") for block in result.content)


if __name__ == "__main__":
    unittest.main()
