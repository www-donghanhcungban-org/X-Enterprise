"""cad_job (T-051): tiến độ, huỷ, đối soát sau 504 trước khi cho thử lại."""

from __future__ import annotations

import unittest
from typing import Any

from mcp import Client

from tests.fake_bridge import TOKEN, FakeBridge
from xmcp import cad_write
from xmcp.auth import Agent, issue_agent
from xmcp.cad_bridge import BridgeClient
from xmcp.cad_server import build_cad_server
from xmcp.store import Store

_PENDING = (
    "INSERT INTO cad_op(agent_id, app, command, phase, result, job_id, at) VALUES (?, 'autocad', 'c', 'commit',"
    " 'chưa rõ: timeout', 'job-9', '2026-12-19T00:00:00Z')"
)


class CadJobTest(unittest.IsolatedAsyncioTestCase):
    def setUp(self) -> None:
        self.bridge = FakeBridge()
        self.bridge.__enter__()
        self.addCleanup(self.bridge.__exit__)
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        self.writer, _ = issue_agent(self.store, "writer", "claude-code", cad_write=True)
        self.reader, _ = issue_agent(self.store, "reader", "gemini")

    async def call(self, agent: Agent, tool: str, args: dict[str, Any]) -> tuple[bool, str]:
        server = build_cad_server(
            self.store,
            fixed_agent=agent,
            bridge_factory=lambda app: BridgeClient(app, port=self.bridge.port, token=TOKEN),
        )
        async with Client(server) as client:
            result = await client.call_tool(tool, args)
        return result.is_error, "\n".join(getattr(b, "text", "") for b in result.content)

    async def test_read_only_agent_can_watch_progress(self) -> None:
        err, text = await self.call(self.reader, "cad_job", {"app": "autocad", "job_id": "job-1"})
        self.assertFalse(err, text)
        self.assertIn("running", text)
        self.assertIn("KHÔNG gửi lại", text)

    async def test_unknown_job_and_bad_id(self) -> None:
        err, text = await self.call(self.writer, "cad_job", {"app": "autocad", "job_id": "job-404"})
        self.assertTrue(err)
        self.assertIn("not_found", text)
        err, _ = await self.call(self.writer, "cad_job", {"app": "autocad", "job_id": "../x"})
        self.assertTrue(err)

    async def test_cancel_of_running_job_is_explained_not_forced(self) -> None:
        err, text = await self.call(
            self.writer, "cad_job", {"app": "autocad", "job_id": "job-1", "cancel": True}
        )
        self.assertFalse(err, text)
        self.assertIn("KHÔNG gửi lại", text)  # lời giải thích của bridge được chuyển nguyên văn

    async def test_reconciliation_after_504_updates_the_ledger(self) -> None:
        _, text = await self.call(
            self.writer,
            "cad_preview",
            {"app": "autocad", "command": "delete_entities", "config": {"handles": ["A"]}},
        )
        token = next(
            line.split(": ")[1].split(" ")[0] for line in text.splitlines() if line.startswith("previewToken")
        )
        self.bridge.commit_mode = "timeout"
        await self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": token})
        row = self.store.conn.execute("SELECT result, job_id FROM cad_op WHERE phase = 'commit'").fetchone()
        self.assertTrue(row["result"].startswith("chưa rõ"))
        info = {"id": "job-1", "status": "done", "command": "delete_entities",
                "result": {"success": True, "summary": "đã xoá", "affectedCount": 1, "errors": []}}  # fmt: skip
        out = cad_write.record_job(self.store, self.writer, "autocad", "job-1", info, cancelled=False)
        self.assertIn("KẾT QUẢ: đã xoá", out)
        self.assertIn("đã cập nhật sổ", out)
        after = self.store.conn.execute("SELECT result FROM cad_op WHERE phase = 'commit'").fetchone()[
            "result"
        ]
        self.assertIn('"success": true', after)
        self.assertNotIn("chưa rõ", after)
        again = cad_write.record_job(self.store, self.writer, "autocad", "job-1", info, cancelled=False)
        self.assertNotIn("đã cập nhật sổ", again)  # đối soát lần hai không làm gì thêm
        kinds = [r["kind"] for r in self.store.conn.execute("SELECT kind FROM event")]
        self.assertEqual(kinds.count("cad.commit.reconciled"), 1)

    async def test_failed_job_reconciles_as_failure(self) -> None:
        self.store.conn.execute(_PENDING, (self.writer.id,))
        info = {"id": "job-9", "status": "error", "error": "Lỗi thực thi: hỏng"}
        out = cad_write.record_job(self.store, self.writer, "autocad", "job-9", info, cancelled=False)
        self.assertIn("thất bại", out)
        self.assertIn("hỏng", self.store.conn.execute("SELECT result FROM cad_op").fetchone()["result"])

    async def test_only_the_owner_agent_row_is_reconciled(self) -> None:
        self.store.conn.execute(_PENDING, (self.writer.id,))
        info = {"id": "job-9", "status": "done", "result": {"success": True, "summary": "ok"}}
        cad_write.record_job(self.store, self.reader, "autocad", "job-9", info, cancelled=False)
        self.assertTrue(
            self.store.conn.execute("SELECT result FROM cad_op").fetchone()["result"].startswith("chưa rõ")
        )

    async def test_unfinished_job_does_not_touch_the_ledger(self) -> None:
        self.store.conn.execute(_PENDING, (self.writer.id,))
        info = {"id": "job-9", "status": "running", "elapsedMs": 10, "progress": {"done": 3}}
        out = cad_write.record_job(self.store, self.writer, "autocad", "job-9", info, cancelled=False)
        self.assertIn("chưa xong", out)
        self.assertIn("tiến độ", out)
        self.assertTrue(
            self.store.conn.execute("SELECT result FROM cad_op").fetchone()["result"].startswith("chưa rõ")
        )

    async def test_cancel_of_queued_job_reports_not_run(self) -> None:
        info = {"id": "job-2", "status": "abandoned", "cancelled": True}
        out = cad_write.record_job(self.store, self.writer, "autocad", "job-2", info, cancelled=True)
        self.assertIn("KHÔNG chạy", out)


if __name__ == "__main__":
    unittest.main()
