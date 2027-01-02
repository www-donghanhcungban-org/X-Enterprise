"""Ghi CAD có kiểm soát (T-050): xem trước → previewToken → ghi, quyền cad_write, sổ cad_op, không ghi hai lần."""

from __future__ import annotations

import asyncio
import json
import os
import socket
import tempfile
import unittest
from datetime import UTC, datetime, timedelta
from pathlib import Path
from typing import Any
from unittest import mock

from mcp import Client

from tests.fake_bridge import TOKEN, FakeBridge
from xmcp import cad_write, xdata
from xmcp.auth import Agent, issue_agent
from xmcp.cad_bridge import BridgeClient, BridgeError
from xmcp.cad_server import build_cad_server
from xmcp.store import Store

HANDLES = ["A1", "B2"]


class WriteFlowTest(unittest.IsolatedAsyncioTestCase):
    async def test_rehearsal_stays_on_private_bridge(self) -> None:
        doc = "f" * 32
        args = {
            "app": "revit",
            "command": "XMEP_CheckDuct",
            "document_id": doc,
            "config": {"ductId": 1447768},
        }
        with mock.patch("xmcp.xmep_revit.client") as factory:
            bridge = factory.return_value
            bridge.tools.return_value = {"tools": [{"name": args["command"], "writesModel": True}]}
            bridge.execute.return_value = {"success": True, "previewToken": "b" * 32, "documentId": doc}
            error, text = await self.call(self.writer, "cad_preview", args)
            self.assertFalse(error, text)
            bridge.execute.return_value = {"success": True, "affectedCount": 0, "summary": "rollback"}
            error, text = await self.call(
                self.writer, "cad_commit", {"app": "revit", "preview_token": "b" * 32}
            )
            self.assertFalse(error, text)
            self.assertIn("rollback", text)
            self.assertEqual(bridge.execute.call_args.args[0], "XMEP_CheckDuct")
            self.assertFalse(self.bridge.requests)

    async def test_xmep_preview_commit_isolated(self) -> None:
        doc = "d" * 32
        token = "c" * 32
        args = {"app": "revit", "command": "XMEP_ExtendDuct", "document_id": doc, "config": {"ductId": 23}}
        with mock.patch("xmcp.xmep_revit.client") as factory:
            bridge = factory.return_value
            bridge.tools.return_value = {"tools": [{"name": args["command"], "writesModel": True}]}
            bridge.execute.return_value = {"success": True, "previewToken": token, "documentId": doc}
            self.assertTrue((await self.call(self.writer, "cad_preview", {**args, "document_id": None}))[0])
            factory.assert_not_called()
            error, text = await self.call(self.writer, "cad_preview", args)
            self.assertFalse(error, text)
            self.assertIn(token, text)
            bridge.execute.assert_called_once_with(
                "XMEP_ExtendDuct", {"ductId": 23, "dryRun": True}, document_id=doc
            )
            bridge.execute.return_value = {"success": True, "affectedCount": 1}
            commit = {"app": "revit", "preview_token": token}
            self.assertFalse((await self.call(self.writer, "cad_commit", commit))[0])
            bridge.execute.assert_called_with(
                "XMEP_ExtendDuct", {"ductId": 23, "dryRun": False}, document_id=doc, preview_token=token
            )
            self.assertTrue((await self.call(self.writer, "cad_commit", commit))[0])
            self.assertEqual(bridge.execute.call_count, 2)

    def setUp(self) -> None:
        self.bridge = FakeBridge()
        self.bridge.__enter__()
        self.addCleanup(self.bridge.__exit__)
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        self.writer, _ = issue_agent(self.store, "writer", "claude-code", cad_write=True)
        self.other, _ = issue_agent(self.store, "other", "codex", cad_write=True)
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

    async def preview(self, agent: Agent | None = None, handles: list[str] | None = None) -> str:
        err, text = await self.call(
            agent or self.writer,
            "cad_preview",
            {"app": "autocad", "command": "delete_entities", "config": {"handles": handles or HANDLES}},
        )
        self.assertFalse(err, text)
        return next(
            line.split(": ")[1].split(" ")[0] for line in text.splitlines() if line.startswith("previewToken")
        )

    def ops(self, phase: str) -> list[Any]:
        return list(self.store.conn.execute("SELECT * FROM cad_op WHERE phase = ? ORDER BY id", (phase,)))

    # ------------------------------------------------------------------ luồng chính

    async def test_preview_does_not_write_then_commit_writes_once(self) -> None:
        token = await self.preview()
        self.assertEqual(self.bridge.writes_done, [])  # xem trước chưa ghi
        err, text = await self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": token})
        self.assertFalse(err, text)
        self.assertIn("ĐÃ GHI", text)
        self.assertEqual(self.bridge.writes_done, [token])
        previews, commits = self.ops("preview"), self.ops("commit")
        self.assertEqual((len(previews), len(commits)), (1, 1))
        self.assertIn('"success": true', commits[0]["result"])
        self.assertEqual(commits[0]["document_id"], "doc-1")
        self.assertNotIn(token, json.dumps([dict(r) for r in previews + commits]))  # chỉ lưu băm

    async def test_second_commit_with_same_token_is_refused_by_hub_and_never_reaches_bridge(self) -> None:
        token = await self.preview()
        await self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": token})
        before = len(self.bridge.requests)
        err, text = await self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": token})
        self.assertTrue(err)
        self.assertIn("đã được dùng", text)
        self.assertEqual(len(self.bridge.requests), before)  # không có request nào tới bridge
        self.assertEqual(len(self.ops("commit")), 1)

    async def test_every_commit_row_has_a_matching_preview(self) -> None:
        for handles in (["A"], ["B", "C"]):
            token = await self.preview(handles=handles)
            await self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": token})
        rows = self.store.conn.execute(
            "SELECT COUNT(*) FROM cad_op c WHERE c.phase = 'commit' AND NOT EXISTS ("
            " SELECT 1 FROM cad_op p WHERE p.phase = 'preview' AND p.preview_token_hash = c.preview_token_hash"
            " AND p.agent_id = c.agent_id AND p.command = c.command)"
        ).fetchone()[0]
        self.assertEqual(rows, 0)  # tiêu chí "Đạt khi" của giai đoạn 4
        self.assertEqual(len(self.bridge.writes_done), 2)

    # ------------------------------------------------------------------ quyền và kiểm tra đầu vào

    async def test_read_only_agent_cannot_preview_commit_or_cancel(self) -> None:
        for tool, args in (
            ("cad_preview", {"app": "autocad", "command": "delete_entities"}),
            ("cad_commit", {"app": "autocad", "preview_token": "0" * 32}),
            ("cad_job", {"app": "autocad", "job_id": "job-1", "cancel": True}),
        ):
            err, text = await self.call(self.reader, tool, args)
            self.assertTrue(err, tool)
            self.assertIn("cad_write", text)
        self.assertEqual(self.ops("preview") + self.ops("commit"), [])
        self.assertEqual([r for r in self.bridge.requests if r["path"] == "/execute"], [])

    async def test_token_is_bound_to_the_agent_that_previewed(self) -> None:
        token = await self.preview(self.writer)
        err, text = await self.call(self.other, "cad_commit", {"app": "autocad", "preview_token": token})
        self.assertTrue(err)
        self.assertIn("không có lần xem trước", text)
        self.assertEqual(self.bridge.writes_done, [])

    async def test_token_is_bound_to_the_app(self) -> None:
        token = await self.preview()
        err, text = await self.call(self.writer, "cad_commit", {"app": "revit", "preview_token": token})
        self.assertTrue(err)
        self.assertIn("autocad", text)

    async def test_malformed_and_unknown_tokens(self) -> None:
        for bad in ("", "abc", "../etc", "g" * 32, "0" * 31):
            err, text = await self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": bad})
            self.assertTrue(err, bad)
            self.assertIn("định dạng", text)
        err, text = await self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": "0" * 32})
        self.assertTrue(err)
        self.assertIn("không có lần xem trước", text)

    async def test_expired_preview_is_refused(self) -> None:
        token = await self.preview()
        later = datetime.now(UTC) + timedelta(minutes=11)
        with self.assertRaises(cad_write.CadWriteError) as ctx:
            cad_write.prepare_commit(self.store, self.writer, "autocad", token, now=later)
        self.assertIn("hết hạn", str(ctx.exception))
        self.assertEqual(self.ops("commit"), [])

    async def test_read_only_or_unknown_commands_cannot_use_the_write_path(self) -> None:
        for command, expect in (("list_layers", "chỉ đọc"), ("nope", "không có lệnh")):
            err, text = await self.call(self.writer, "cad_preview", {"app": "autocad", "command": command})
            self.assertTrue(err)
            self.assertIn(expect, text)
        err, text = await self.call(self.writer, "cad_preview", {"app": "autocad", "command": "x; rm -rf /"})
        self.assertTrue(err)
        self.assertEqual([r for r in self.bridge.requests if r["path"] == "/execute"], [])

    async def test_caller_cannot_smuggle_dry_run_false_through_preview(self) -> None:
        for key in ("dryRun", "DRYRUN"):
            err, _ = await self.call(
                self.writer,
                "cad_preview",
                {"app": "autocad", "command": "delete_entities", "config": {"handles": ["X"], key: False}},
            )
            self.assertFalse(err)
        sent = [json.loads(r["body"]) for r in self.bridge.requests if r["path"] == "/execute"]
        self.assertTrue(all(s["config"]["dryRun"] is True for s in sent), sent)
        self.assertEqual(self.bridge.writes_done, [])

    def test_oversized_config_is_refused(self) -> None:
        with self.assertRaises(cad_write.CadWriteError):
            cad_write.prepare_preview(self.writer, "delete_entities", {"x": "y" * 70000})

    def test_config_size_counts_bytes_not_characters(self) -> None:
        # 40 000 ký tự có dấu = 120 000 byte UTF-8: trước đây qua được trần 64 KB vì đếm ký tự.
        with self.assertRaises(cad_write.CadWriteError):
            cad_write.prepare_preview(self.writer, "delete_entities", {"x": "ế" * 40000})

    # ------------------------------------------------------------------ kết quả bất thường

    async def test_client_cancel_during_commit_is_recorded_as_unknown(self) -> None:
        token = await self.preview()
        with mock.patch.object(cad_write, "run_commit", side_effect=asyncio.CancelledError):
            try:
                await asyncio.wait_for(
                    self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": token}), 10
                )
            except (asyncio.CancelledError, Exception):  # noqa: S110 — kết quả phía client không quan trọng ở đây
                pass
        commit = self.ops("commit")[0]
        self.assertIsNotNone(commit["result"])  # không còn treo NULL
        self.assertTrue(commit["result"].startswith("chưa rõ"))
        err, text = await self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": token})
        self.assertTrue(err)  # token vẫn bị khoá: không gửi lại
        self.assertIn("kết quả chưa rõ", text)

    async def test_timeout_is_recorded_as_unknown_and_blocks_resend(self) -> None:
        token = await self.preview()
        self.bridge.commit_mode = "timeout"
        err, text = await self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": token})
        self.assertFalse(err)  # là thông tin, không phải lỗi tool
        self.assertIn("CHƯA RÕ", text)
        self.assertIn("job-1", text)
        self.assertIn("KHÔNG gọi lại", text)
        commit = self.ops("commit")[0]
        self.assertTrue(commit["result"].startswith("chưa rõ"))
        self.assertEqual(commit["job_id"], "job-1")
        before = len(self.bridge.requests)
        err, text = await self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": token})
        self.assertTrue(err)
        self.assertIn("kết quả chưa rõ", text)
        self.assertIn("cad_job", text)
        self.assertEqual(len(self.bridge.requests), before)  # tuyệt đối không gửi lại
        self.assertEqual(len(self.bridge.writes_done), 1)

    async def test_connection_loss_during_commit_is_also_unknown(self) -> None:
        token = await self.preview()
        real_port = self.bridge.port
        with socket.socket() as probe:  # cổng vừa đóng: không ai nghe → mất kết nối
            probe.bind(("127.0.0.1", 0))
            self.bridge.port = probe.getsockname()[1]
        err, text = await self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": token})
        self.bridge.port = real_port
        self.assertFalse(err)
        self.assertIn("CHƯA RÕ", text)
        self.assertTrue(self.ops("commit")[0]["result"].startswith("chưa rõ"))
        self.assertEqual(self.bridge.writes_done, [])

    async def test_business_failure_is_reported_and_token_is_consumed(self) -> None:
        token = await self.preview()
        self.bridge.commit_mode = "fail"
        err, text = await self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": token})
        self.assertFalse(err)
        self.assertIn("KHÔNG ghi được", text)
        self.assertIn("E-ENTITY-LOCKED", text)
        err, text = await self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": token})
        self.assertTrue(err)  # đã tiêu token: phải xem trước lại

    async def test_preview_without_token_cannot_be_committed(self) -> None:
        err, text = await self.call(
            self.writer,
            "cad_preview",
            {"app": "autocad", "command": "delete_entities", "config": {"handles": ["A"]}},
        )
        self.assertFalse(err)
        self.bridge.document_id = "doc-1"
        # bridge từ chối xem trước (lệnh lạ): kết quả không token → không dòng preview có băm
        server_result = {"success": False, "errors": ["E-PREVIEW-INVALID"], "summary": ""}
        out = cad_write.record_preview(
            self.store, self.writer, "autocad", "delete_entities", {}, server_result
        )
        self.assertIn("KHÔNG có previewToken", out)
        self.assertIsNone(self.ops("preview")[-1]["preview_token_hash"])

    def test_preview_says_how_many_lines_are_hidden(self) -> None:
        base = {
            "success": True,
            "previewToken": "a" * 32,
            "documentId": "d",
            "summary": "Sẽ xoá 500",
            "affectedCount": 500,
        }

        def shown(**extra: object) -> list[str]:
            out = cad_write.record_preview(
                self.store, self.writer, "autocad", "entity_delete", {}, base | extra
            )
            return [line for line in out.splitlines() if line.startswith(("ghi chú", "lỗi"))]

        notes = [f"dòng {i}" for i in range(20)]
        self.assertEqual(shown(messages=notes, messageCount=500)[5:], ["ghi chú: … còn 495 dòng chưa hiện"])
        self.assertEqual(shown(messages=notes)[5:], ["ghi chú: … còn 15 dòng chưa hiện"])  # add-in bản cũ
        self.assertEqual(len(shown(messages=notes[:5], messageCount=5)), 5)

    def test_preview_and_commit_name_the_drawing(self) -> None:
        """Người duyệt phải thấy lệnh sẽ ghi vào bản vẽ nào: bỏ `document_id` là bản vẽ đang mở."""
        token = "a" * 32
        result = {"success": True, "previewToken": token, "documentId": "T2.dwg", "summary": "Sẽ vẽ 1 DIM"}
        out = cad_write.record_preview(self.store, self.writer, "autocad", "dimension_create", {}, result)
        self.assertIn("bản vẽ: T2.dwg", out)
        pending = cad_write.prepare_commit(self.store, self.writer, "autocad", token)
        lost = BridgeError("unreachable", "không nối được")
        for answer, error in (({"success": True}, None), ({"success": False}, None), (None, lost)):
            done = cad_write.record_commit(self.store, self.writer, "autocad", pending, answer, error)
            self.assertIn("bản vẽ: T2.dwg", done)

    def test_commit_shows_the_add_in_notes(self) -> None:
        """ "ĐÃ MẤT … thuộc tính ẩn" chỉ có ích khi tới được AI."""
        pending = cad_write.PendingCommit(1, 1, "block_explode", {}, "")
        answer = {"success": True, "affectedCount": 1, "messages": [f"ghi chú {i}" for i in range(8)]}
        out = cad_write.record_commit(self.store, self.writer, "autocad", pending, answer, None)
        self.assertIn("ghi chú: ghi chú 0", out)
        self.assertIn("còn 3 dòng chưa hiện", out)

    def test_long_drawing_path_keeps_the_file_name(self) -> None:
        """Cắt từ đầu chuỗi thì hai bản vẽ trong cùng thư mục sâu hiện giống hệt nhau."""
        shown = cad_write._drawing("D:/" + "thu muc/" * 40 + "M-201 Mat bang.dwg")
        self.assertTrue(shown.endswith("M-201 Mat bang.dwg"), shown)
        self.assertIn("…", shown)
        self.assertLess(len(shown), 220)

    def test_commit_count_is_not_the_length_of_a_cut_id_list(self) -> None:
        """Add-in chỉ trả 200 `changedIds`; in độ dài đó làm AI tưởng mới dời 200 rồi dời lại phần còn lại."""
        pending = cad_write.PendingCommit(1, 1, "entity_move", {}, "")
        answer = {"success": True, "affectedCount": 3000, "changedIds": ["A"] * 200}
        out = cad_write.record_commit(self.store, self.writer, "autocad", pending, answer, None)
        self.assertIn("ảnh hưởng 3000", out)
        self.assertNotIn("200", out)

    def test_commit_returns_handles_of_new_entities_in_order(self) -> None:
        two = {"createdIds": ["1F", "A"], "createdCount": 2}
        self.assertEqual(cad_write._created(two), "\nhandle mới: 1F,A")
        many = cad_write._created({"createdIds": [f"{i:X}" for i in range(1, 2001)], "createdCount": 5000})
        self.assertEqual(many.count(","), cad_write.MAX_CREATED_SHOWN - 1)
        self.assertIn("còn 4000 handle chưa hiện", many)
        self.assertEqual(cad_write._created({}), "")
        wrong: list[Any] = [[], None, "1F"]
        for value in wrong:
            self.assertEqual(cad_write._created({"createdIds": value}), "")

    async def test_events_are_logged(self) -> None:
        token = await self.preview()
        await self.call(self.writer, "cad_commit", {"app": "autocad", "preview_token": token})
        kinds = [r["kind"] for r in self.store.conn.execute("SELECT kind FROM event ORDER BY seq")]
        self.assertEqual(kinds, ["cad.preview", "cad.commit.start", "cad.commit.end"])

    def test_bridge_error_record_without_job(self) -> None:
        token = "a" * 32
        agent = self.writer
        self.store.conn.execute(
            "INSERT INTO cad_op(agent_id, app, command, document_id, preview_token_hash, phase, result, at, config)"
            " VALUES (?, 'autocad', 'delete_entities', 'doc-1', ?, 'preview', 'x', ?, ?)",
            (
                agent.id,
                cad_write._hash(token),
                cad_write._stamp(datetime.now(UTC)),
                json.dumps({"handles": []}),
            ),
        )
        pending = cad_write.prepare_commit(self.store, agent, "autocad", token)
        out = cad_write.record_commit(
            self.store, agent, "autocad", pending, None, BridgeError("unreachable", "không nối được")
        )
        self.assertIn("CHƯA RÕ", out)
        self.assertNotIn("job ", out.split("CHƯA RÕ")[1].split(".")[0])


class OddBridgeAnswerTest(unittest.IsolatedAsyncioTestCase):
    """Bridge là tiến trình khác: JSON đúng cú pháp nhưng sai kiểu bên trong không được thành "Lỗi nội bộ"."""

    async def test_wrong_nested_types_are_tolerated(self) -> None:
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        agent, _ = issue_agent(store, "writer", "claude-code", cad_write=True)
        bridge = mock.Mock(app="autocad", token="t" * 40, flavor="dhcb")  # noqa: S106 - token giả
        bridge.tools.return_value = {
            "tools": [
                5,
                {"aliases": ["purge", "vo_danh"], "writesModel": True},
                {"name": 5, "aliases": ["purge"], "writesModel": True},
                {"name": "lines", "aliases": 5, "inputSchema": {"properties": 5}},
                {"name": "purge", "aliases": 5, "writesModel": True},
            ]
        }
        bridge.query.return_value = {}
        bridge.execute.return_value = {"success": True, "messages": 5, "errors": 5, "previewToken": 5}
        server = build_cad_server(store, fixed_agent=agent, bridge_factory=lambda app: bridge)
        async with Client(server) as client:
            for tool, args in (
                ("cad_catalog", {}),
                ("cad_preview", {"command": "purge"}),
                ("cad_preview", {"command": "lines"}),
            ):
                result = await client.call_tool(tool, {"app": "autocad", **args})
                self.assertNotIn("Lỗi nội bộ", str(result.content))
            nameless = await client.call_tool("cad_preview", {"app": "autocad", "command": "vo_danh"})
            self.assertIn("bridge không có lệnh", str(nameless.content))
        self.assertEqual([call.args[0] for call in bridge.execute.call_args_list], ["purge"])
        pending = cad_write.PendingCommit(1, 1, "purge", {}, "")
        odd = {"success": False, "errors": 5, "changedIds": 5}
        self.assertIn("KHÔNG ghi được", cad_write.record_commit(store, agent, "autocad", pending, odd, None))

    async def test_deeply_nested_input_is_refused_with_a_reason(self) -> None:
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        agent, _ = issue_agent(store, "writer", "claude-code", cad_write=True)
        bridge = mock.Mock(app="autocad", token="t" * 40, flavor="dhcb")  # noqa: S106 - token giả
        bridge.query.return_value = {}
        server = build_cad_server(store, fixed_agent=agent, bridge_factory=lambda app: bridge)
        deep, fair = ('{"a":' + "[" * depth + "]" * depth + "}" for depth in (200, 50))
        query = {"app": "autocad", "query": "layers", "limit": 5}
        async with Client(server) as client:
            for tool, args in (
                ("cad_query", query | {"params": deep}),
                ("cad_preview", {"app": "autocad", "command": "purge", "config": deep}),
            ):
                self.assertIn("lồng quá sâu", str((await client.call_tool(tool, args)).content), tool)
            self.assertFalse((await client.call_tool("cad_query", query | {"params": fair})).is_error)
        bridge.query.assert_called_once()

    def test_reply_too_deep_to_write_back_is_a_protocol_error(self) -> None:
        for depth in (200, 10_000, 20_000):
            raw = b'{"success":false,"a":' + b"[" * depth + b"]" * depth + b"}"
            with self.assertRaises(BridgeError) as caught:
                BridgeClient._parse(200, raw, "")
            self.assertEqual(caught.exception.kind, "protocol")
            self.assertEqual(BridgeClient._http_error(500, raw, "").detail, {})
        self.assertIn("a", BridgeClient._parse(200, b'{"a":' + b"[" * 50 + b"]" * 50 + b"}", ""))

    def test_deeply_nested_json_is_a_protocol_error(self) -> None:
        with self.assertRaises(BridgeError) as caught:
            BridgeClient._parse(200, b'{"a":' + b"[" * 200_000, "")
        self.assertEqual(caught.exception.kind, "protocol")
        self.assertEqual(BridgeClient._http_error(500, b"[" * 200_000, "").kind, "server")


class VaultPathTest(unittest.IsolatedAsyncioTestCase):
    """Lệnh nhận đường dẫn không được mở, chép hay in vào kho X-Data (ADR-0011), ở cả xem trước lẫn lúc ghi."""

    def setUp(self) -> None:
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        base = Path(folder.name).resolve()
        self.vault, self.outside = base / "X-Data", base / "ngoài kho"
        for where in (self.vault, self.outside):
            where.mkdir()
            (where / "a.dwg").write_bytes(b"AC1032")
        self.config = base / "xdata-location.json"
        self.config.write_text(json.dumps({"Path": str(self.vault)}), encoding="utf-8")
        patcher = mock.patch.object(xdata, "location_file", return_value=self.config)
        patcher.start()
        self.addCleanup(patcher.stop)
        self.bridge = mock.Mock(app="autocad", token="t" * 40, flavor="xmcp")  # noqa: S106 - token giả
        self.bridge.tools.return_value = {
            "tools": [{"name": n, "writesModel": True} for n in (*self.cases(self.outside), "layer_create")]
        }
        self.bridge.execute.return_value = {"success": True, "previewToken": "a" * 32, "documentId": "d.dwg"}

    @staticmethod
    def cases(folder: Path) -> dict[str, Path]:
        return {
            "drawing_open": folder / "a.dwg",
            "block_import": folder / "a.dwg",
            "drawing_save_copy": folder / "moi.dwg",
            "plot_pdf": folder / "moi.pdf",
        }

    def preview(self, command: str, path: object) -> None:
        cad_write.run_preview(self.bridge, command, {"path": path, "dryRun": True}, None)

    def refused(self, command: str, path: object) -> str:
        self.bridge.execute.reset_mock()
        with self.assertRaises(cad_write.CadWriteError) as caught:
            self.preview(command, path)
        self.bridge.execute.assert_not_called()
        return str(caught.exception)

    def test_paths_outside_the_vault_still_work(self) -> None:
        for command, path in self.cases(self.outside).items():
            with self.subTest(command):
                self.preview(command, str(path))
                self.preview(command, f" {path.as_posix()} ")  # add-in cũng cắt khoảng trắng
        self.assertEqual(self.bridge.execute.call_count, 8)

    def test_vault_paths_are_refused_without_naming_what_is_there(self) -> None:
        for command, path in self.cases(self.vault).items():
            with self.subTest(command):
                message = self.refused(command, str(path))
                self.assertEqual(
                    message, self.refused(command, str(path.with_name("khong-co" + path.suffix)))
                )
                self.assertNotIn(str(self.vault), message)
                self.refused(command, str(self.outside / ".." / "X-Data" / path.name))

    def test_no_vault_configured_works_and_unreadable_config_is_refused(self) -> None:
        for command, path in self.cases(self.outside).items():
            for text in ("{", "{}", '{"Path": "X-Data"}'):
                self.config.write_text(text, encoding="utf-8")
                with self.subTest(command, text=text):
                    self.refused(command, str(path))
        self.config.unlink()
        for command, path in self.cases(self.outside).items():
            self.preview(command, str(path))
        self.assertEqual(self.bridge.execute.call_count, 4)

    def test_unverifiable_paths_are_refused(self) -> None:
        bad = (None, 5, "", "a.dwg", "//may/chia-se/a.dwg", r"\\may\chia-se\a.dwg", r"\\?\C:\a.dwg")
        for command, path in self.cases(self.outside).items():
            for value in (*bad, f"{path}:luong{path.suffix}", f"{path.parent}/\0{path.name}"):
                with self.subTest(command, value=value):
                    self.refused(command, value)
            self.refused(command, str(path.parent / "chua-co" / path.name))
            with mock.patch.object(Path, "lstat", side_effect=PermissionError):
                self.refused(command, str(path))

    def test_hard_link_is_refused(self) -> None:
        os.link(self.vault / "a.dwg", self.outside / "b.dwg")
        for command in ("drawing_open", "block_import"):
            self.refused(command, str(self.outside / "b.dwg"))

    def test_symlinks_are_refused(self) -> None:
        try:
            (self.outside / "loi-tat").symlink_to(self.vault, target_is_directory=True)
            (self.outside / "treo.pdf").symlink_to(self.vault / "moi.pdf")
        except OSError:
            self.skipTest("tài khoản này không tạo được symlink")
        self.refused("drawing_open", str(self.outside / "loi-tat" / "a.dwg"))
        self.refused("drawing_save_copy", str(self.outside / "loi-tat" / "moi.dwg"))
        self.refused("plot_pdf", str(self.outside / "treo.pdf"))

    def test_new_file_commands_never_target_an_existing_file(self) -> None:
        self.assertIn("đã có", self.refused("drawing_save_copy", str(self.outside / "a.dwg")))

    def test_other_commands_are_untouched(self) -> None:
        cad_write.run_preview(self.bridge, "layer_create", {"name": "A", "dryRun": True}, None)
        self.bridge.execute.assert_called_once()

    async def test_commit_checks_again_and_sends_nothing(self) -> None:
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        agent, _ = issue_agent(store, "writer", "claude-code", cad_write=True)
        server = build_cad_server(store, fixed_agent=agent, bridge_factory=lambda app: self.bridge)
        path = str(self.outside / "moi.dwg")
        async with Client(server) as client:
            shown = await client.call_tool(
                "cad_preview", {"app": "autocad", "command": "drawing_save_copy", "config": {"path": path}}
            )
            self.assertFalse(shown.is_error, shown.content)
            self.bridge.execute.reset_mock()
            # Chủ máy chuyển kho về đúng thư mục này sau khi xem trước.
            self.config.write_text(json.dumps({"Path": str(self.outside)}), encoding="utf-8")
            done = await client.call_tool("cad_commit", {"app": "autocad", "preview_token": "a" * 32})
        self.bridge.execute.assert_not_called()
        self.assertIn("KHÔNG ghi được", str(done.content))
        self.assertIn("X-Data", str(done.content))
        row = store.conn.execute("SELECT result FROM cad_op WHERE phase = 'commit'").fetchone()
        self.assertIn('"success": false', row["result"])


if __name__ == "__main__":
    unittest.main()
