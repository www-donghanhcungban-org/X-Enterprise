"""cad_job (T-051): tiến độ, huỷ, đối soát sau 504 trước khi cho thử lại."""

from __future__ import annotations

import unittest
from typing import Any

from tests.fake_bridge import TOKEN, FakeBridge
from xmcp import cad_write
from xmcp.auth import Agent, issue_agent
from xmcp.cad_bridge import BridgeClient
from xmcp.store import Store

_PENDING = (
    "INSERT INTO cad_op(agent_id, app, command, phase, result, job_id, at) VALUES (?, 'autocad', 'c', 'commit',"
    " 'chưa rõ: timeout', 'job-9', '2026-12-19T00:00:00Z')"
)


class JobLedgerTest(unittest.TestCase):
    def setUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        self.writer, _ = issue_agent(self.store, "writer", "claude-code", cad_write=True)
        self.reader, _ = issue_agent(self.store, "reader", "gemini")
        self.store.conn.execute(_PENDING, (self.writer.id,))

    def events(self) -> list[str]:
        return [
            row["ref"]
            for row in self.store.conn.execute("SELECT ref FROM event WHERE kind = 'cad.commit.reconciled'")
        ]

    def test_same_job_across_apps(self) -> None:
        other, _ = issue_agent(self.store, "other", "gemini", cad_write=True)
        pending = "chưa rõ: timeout"
        self.store.conn.executemany(
            "INSERT INTO cad_op(agent_id, app, command, phase, result, job_id, at) "
            "VALUES (?, 'revit', 'c', ?, ?, ?, '2026-12-19T00:00:00Z')",
            [
                (self.writer.id, "commit", pending, "job-9"),
                (other.id, "commit", pending, "job-9"),
                (self.writer.id, "preview", pending, "job-9"),
                (self.writer.id, "commit", "đã chốt", "job-9"),
                (self.writer.id, "commit", pending, "job-8"),
            ],
        )
        info = {"id": "job-9", "status": "done", "result": {"success": True, "summary": "ok"}}
        for _ in range(2):
            cad_write.record_job(self.store, self.writer, "revit", "job-9", info, cancelled=False)
        results = [row["result"] for row in self.store.conn.execute("SELECT result FROM cad_op ORDER BY id")]
        self.assertIn('"success": true', results.pop(1))
        self.assertEqual(results, [pending, pending, pending, "đã chốt", pending])
        self.assertEqual(self.events(), ["revit:job-9"])

    def test_wrong_or_missing_response_id(self) -> None:
        for info in (
            {"id": "job-8", "status": "done"},
            {"id": "job-8", "status": "running"},
            {"status": "abandoned"},
        ):
            with self.subTest(info=info), self.assertRaises(cad_write.CadWriteError):
                cad_write.record_job(self.store, self.writer, "autocad", "job-9", info, cancelled=False)
        self.assertEqual(self.events(), [])
        self.assertEqual(
            self.store.conn.execute("SELECT result FROM cad_op").fetchone()[0], "chưa rõ: timeout"
        )

    def test_failed_job_reconciles_as_failure(self) -> None:
        info = {"id": "job-9", "status": "error", "error": "Lỗi thực thi: hỏng"}
        out = cad_write.record_job(self.store, self.writer, "autocad", "job-9", info, cancelled=False)
        self.assertIn("thất bại", out)
        self.assertIn("hỏng", self.store.conn.execute("SELECT result FROM cad_op").fetchone()["result"])

    def test_only_the_owner_agent_row_is_reconciled(self) -> None:
        info = {"id": "job-9", "status": "done", "result": {"success": True, "summary": "ok"}}
        cad_write.record_job(self.store, self.reader, "autocad", "job-9", info, cancelled=False)
        self.assertTrue(
            self.store.conn.execute("SELECT result FROM cad_op").fetchone()["result"].startswith("chưa rõ")
        )

    def test_unfinished_job_does_not_touch_the_ledger(self) -> None:
        info = {"id": "job-9", "status": "running", "elapsedMs": 10, "progress": {"done": 3}}
        out = cad_write.record_job(self.store, self.writer, "autocad", "job-9", info, cancelled=False)
        self.assertIn("chưa xong", out)
        self.assertIn("tiến độ", out)
        self.assertTrue(
            self.store.conn.execute("SELECT result FROM cad_op").fetchone()["result"].startswith("chưa rõ")
        )

    def test_cancel_of_queued_job_reports_not_run(self) -> None:
        info = {"id": "job-2", "status": "abandoned", "cancelled": True}
        out = cad_write.record_job(self.store, self.writer, "autocad", "job-2", info, cancelled=True)
        self.assertIn("KHÔNG chạy", out)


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
        from mcp import Client

        from xmcp.cad_server import build_cad_server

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


if __name__ == "__main__":
    unittest.main()
