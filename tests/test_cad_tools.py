"""Kiểm tool CAD chỉ đọc: logic, qua MCP trong tiến trình và đầu cuối `/mcp/cad` (T-032)."""

from __future__ import annotations

import json
import os
import socket
import unittest
from pathlib import Path
from typing import Any
from unittest import mock

from mcp import Client

from tests.fake_bridge import TOKEN, FakeBridge
from xmcp import cad_tools
from xmcp.auth import issue_agent
from xmcp.cad_bridge import ENV_BRIDGE_TOKEN, BridgeClient
from xmcp.cad_server import build_cad_server
from xmcp.cad_tools import CadToolError
from xmcp.dxf_bridge import DxfBridge
from xmcp.store import Store


def _text(result: Any) -> str:
    return "\n".join(getattr(b, "text", "") for b in result.content)


class LogicTest(unittest.TestCase):
    def setUp(self) -> None:
        self.bridge = FakeBridge()
        self.bridge.__enter__()
        self.addCleanup(self.bridge.__exit__)
        self.client = BridgeClient("autocad", port=self.bridge.port, token=TOKEN)

    def test_status_running_and_down(self) -> None:
        text = cad_tools.status({"autocad": self.client})
        self.assertIn("autocad: đang chạy (add-in X-MCP), phiên bản fake, có token", text)
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            free = int(sock.getsockname()[1])
        down = BridgeClient("revit", port=free, token=TOKEN)
        self.assertIn("revit: không nối được (unreachable)", cad_tools.status({"revit": down}))
        self.assertEqual(cad_tools.status({}), "(không có ứng dụng nào được cấu hình)")

    def test_status_reports_missing_token_without_leaking(self) -> None:
        keyless = BridgeClient("autocad", port=self.bridge.port, token=None)
        with (
            mock.patch.dict(os.environ, {ENV_BRIDGE_TOKEN: ""}),
            mock.patch("xmcp.cad_bridge.token_file") as tf,
        ):
            tf.return_value = type(
                "P", (), {"read_text": lambda *_a, **_k: (_ for _ in ()).throw(OSError())}
            )()
            self.assertIn("THIẾU token bridge", cad_tools.status({"autocad": keyless}))
        with mock.patch.dict(os.environ, {ENV_BRIDGE_TOKEN: "e" * 40}):
            text = cad_tools.status({"autocad": keyless})
        self.assertIn("có token", text)
        self.assertNotIn("e" * 40, text)

    def test_catalog_search_and_write_marker(self) -> None:
        everything = cad_tools.catalog(self.client)
        self.assertIn("2/2 mục khớp", everything)
        self.assertIn("- list_layers: Liệt kê layer ()", everything)
        self.assertIn("- delete_entities [GHI]: Xoá đối tượng (handles:array)", everything)
        found = cad_tools.catalog(self.client, search="LAYER")
        self.assertIn("1/2 mục khớp «LAYER»", found)
        self.assertNotIn("delete_entities", found)
        self.assertEqual(
            cad_tools.catalog(self.client, search="zzz").splitlines()[0], "autocad: 0/2 mục khớp «zzz»"
        )
        self.assertEqual(len(cad_tools.catalog(self.client, limit=1).splitlines()), 2)

    def test_catalog_keeps_the_whole_description(self) -> None:
        """Cảnh báo thường nằm cuối mô tả: cắt giữa chừng là AI gọi lệnh mà không biết."""
        long = "Mô tả " * 50 + "\nCHÚ Ý: không hoàn tác được."
        tools = [{"name": f"lenh_{i}", "description": long, "writesModel": True} for i in range(20)]
        with mock.patch.object(BridgeClient, "tools", return_value={"tools": tools}):
            one = cad_tools.catalog(self.client, search="lenh_7")
            some = cad_tools.catalog(self.client)
            tight = cad_tools.catalog(self.client, max_chars=500)
            short = cad_tools.catalog(self.client, search="lenh_7", max_chars=1)
        self.assertEqual(one.count("\n"), 1)
        self.assertIn("CHÚ Ý: không hoàn tác được. ()", one)
        rows = [row for row in some.splitlines() if row.startswith("- ")]
        self.assertTrue(0 < len(rows) < 20)
        self.assertTrue(all("không hoàn tác được" in row for row in rows))
        self.assertIn(f"còn {20 - len(rows)} mục", some.splitlines()[-1])
        self.assertIn("lenh_19", some.splitlines()[-1])
        self.assertLessEqual(len(some), cad_tools.DEFAULT_MAX_CHARS)
        self.assertLessEqual(len(tight), 500)
        self.assertIn("CHÚ Ý: không hoàn tác được. ()", tight)
        self.assertTrue(tight.endswith("còn 19 mục chưa hiện, tìm theo tên để đọc đủ"), tight)
        self.assertLessEqual(len(short), 500)

    def test_catalog_marks_a_description_longer_than_the_limit(self) -> None:
        tools = [{"name": "dai", "description": "x" * 900}]
        with mock.patch.object(BridgeClient, "tools", return_value={"tools": tools}):
            text = cad_tools.catalog(self.client, max_chars=500)
        self.assertIn("- dai: xxx", text)
        self.assertIn("đã cắt theo trần ký tự", text)

    def test_catalog_rejects_malformed_reply(self) -> None:
        with mock.patch.object(BridgeClient, "tools", return_value={"tools": "không phải list"}):
            with self.assertRaises(CadToolError):
                cad_tools.catalog(self.client)
        with mock.patch.object(BridgeClient, "tools", return_value={"tools": ["x", {"name": "ok"}]}):
            self.assertIn("1/2", cad_tools.catalog(self.client))  # mục hỏng bị bỏ qua

    def test_query_requires_valid_limit(self) -> None:
        for bad in (0, -1, 501, True, 1.5, None, "5"):
            with self.assertRaises(CadToolError, msg=repr(bad)):
                cad_tools.run_query(self.client, "layers", limit=bad)  # type: ignore[arg-type]  # cố ý truyền sai kiểu để kiểm lỗi

    def test_query_name_validation(self) -> None:
        for bad in ("../tools", "Layers", "a b", "", "x" * 65, "a;b", "1abc"):
            with self.assertRaises(CadToolError, msg=repr(bad)):
                cad_tools.run_query(self.client, bad, limit=5)

    def test_limit_is_sent_and_overrides_params(self) -> None:
        cad_tools.run_query(
            self.client, "layers", limit=7, params={"limit": 9999, "layer": "A"}, document_id="d1"
        )
        sent = json.loads(self.bridge.requests[-1]["body"])
        self.assertEqual(sent["params"], {"limit": 7, "layer": "A"})  # người gọi không lách được limit
        self.assertEqual(sent["documentId"], "d1")

    def test_hub_clips_lists_even_if_bridge_ignores_limit(self) -> None:
        self.bridge.query_handler = lambda body: (200, {"layers": [f"L{i}" for i in range(50)], "total": 50})
        text = cad_tools.run_query(self.client, "layers", limit=3)
        self.assertIn('"L2"', text)
        self.assertNotIn('"L3"', text)
        self.assertIn("layers: 50 mục, chỉ giữ 3", text)

    def test_clip_applies_at_every_depth(self) -> None:
        deep = {"a": {"b": {"c": list(range(100))}}, "top": [list(range(100))] * 100}
        self.bridge.query_handler = lambda body: (200, deep)
        text = cad_tools.run_query(self.client, "x", limit=2)
        self.assertIn("a.b.c: 100 mục, chỉ giữ 2", text)
        self.assertIn("top: 100 mục, chỉ giữ 2", text)
        self.assertIn("top[]: 100 mục, chỉ giữ 2", text)  # danh sách trong danh sách cũng bị cắt
        self.assertNotIn("99", text)

    def test_clip_keeps_whole_coordinates(self) -> None:
        """`limit=1` để đọc một phần tử không được làm cụt toạ độ `[x,y,z]` và đỉnh `[x,y,bulge]`."""
        row = {"start": [1000, 2000, 0], "vertices": [[1.5, 2.5, -0.5], [3, 4, 0]]}
        self.bridge.query_handler = lambda body: (200, {"entities": [row, row], "counts": list(range(9))})
        text = cad_tools.run_query(self.client, "entity_geometry", limit=1)
        self.assertIn('"start":[1000,2000,0]', text)
        self.assertIn('"vertices":[[1.5,2.5,-0.5]]', text)  # số đỉnh vẫn bị giới hạn
        self.assertIn('"counts":[0]', text)  # danh sách số dài vẫn bị cắt

    def test_clip_stops_at_max_depth(self) -> None:
        nested: Any = list(range(100))
        for _ in range(cad_tools.MAX_CLIP_DEPTH + 2):
            nested = {"k": nested}
        self.bridge.query_handler = lambda body: (200, nested)
        text = cad_tools.run_query(self.client, "x", limit=2, max_chars=cad_tools.HARD_MAX_CHARS)
        self.assertLessEqual(
            len(text), cad_tools.HARD_MAX_CHARS
        )  # quá sâu: không cắt danh sách, trần ký tự lo

    def test_queries_that_change_the_ui_are_refused(self) -> None:
        before = len(self.bridge.requests)
        for query, params in (("show_entities", {}), ("selection", {"handles": ["A1"]})):
            with self.assertRaises(CadToolError, msg=query):
                cad_tools.run_query(self.client, query, limit=1, params=params)
        self.assertEqual(len(self.bridge.requests), before)  # không tới bridge
        cad_tools.run_query(self.client, "selection", limit=1)  # đọc vùng chọn hiện tại thì vẫn được

    def test_params_validation(self) -> None:
        with self.assertRaises(CadToolError) as big:
            cad_tools.run_query(
                self.client, "x", limit=1, params={"k": "x" * (cad_tools.MAX_PARAMS_BYTES + 1)}
            )
        self.assertIn("quá lớn", str(big.exception))  # không bị nhầm thành "JSON hợp lệ"
        with self.assertRaises(CadToolError) as bad:
            cad_tools.run_query(self.client, "x", limit=1, params={"k": object()})
        self.assertIn("JSON hợp lệ", str(bad.exception))

    def test_output_cap(self) -> None:
        self.bridge.query_handler = lambda body: (200, {"blob": "y" * 50000})
        text = cad_tools.run_query(self.client, "x", limit=5, max_chars=cad_tools.MIN_MAX_CHARS)
        self.assertLessEqual(len(text), cad_tools.MIN_MAX_CHARS)
        self.assertIn("đã cắt", text)
        big = cad_tools.run_query(self.client, "x", limit=5, max_chars=10**9)
        self.assertLessEqual(len(big), cad_tools.HARD_MAX_CHARS)


class OverMcpTest(unittest.IsolatedAsyncioTestCase):
    async def test_catalog_asks_the_one_bridge_by_default(self) -> None:
        self.server = build_cad_server(self.store, fixed_agent=self.agent)
        bridge = BridgeClient("autocad", port=self.bridge.port, token=TOKEN)
        with mock.patch("xmcp.cad_server.pick_bridge", return_value=bridge) as pick:
            result = await self._call("cad_catalog", {"app": "autocad"})
            self.assertIn("list_layers", _text(result))
            pick.assert_called_once_with("autocad")
            pick.reset_mock()
            result = await self._call("cad_catalog", {"app": "dxf"})
            self.assertIn("drawing_info", _text(result))
            pick.assert_not_called()

    async def asyncSetUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        self.agent, _ = issue_agent(self.store, "a", "claude-code")
        self.bridge = FakeBridge()
        self.bridge.__enter__()
        self.addCleanup(self.bridge.__exit__)
        self.server = build_cad_server(
            self.store,
            fixed_agent=self.agent,
            bridge_factory=lambda app: BridgeClient(app, port=self.bridge.port, token=TOKEN),
        )

    async def _call(self, name: str, args: dict[str, Any]) -> Any:
        async with Client(self.server) as client:
            return await client.call_tool(name, args)

    async def test_lists_read_tools_and_the_guarded_write_tools(self) -> None:
        async with Client(self.server) as client:
            names = sorted(t.name for t in (await client.list_tools()).tools)
        self.assertEqual(
            names,
            [
                "cad_block_catalog",
                "cad_catalog",
                "cad_commit",
                "cad_preview",
                "cad_query",
                "cad_status",
            ],
        )

    async def test_xmep_revit_isolated_reader(self) -> None:
        catalog = await self._call("cad_catalog", {"app": "revit", "search": "xmep:"})
        self.assertIn("xmep:status", _text(catalog))
        self.assertIn("xmep:supports", _text(catalog))
        base = {"app": "revit", "query": "xmep:status", "limit": 1}
        doc = "a" * 32
        with mock.patch("xmcp.xmep_revit.client") as factory:
            for invalid in (
                {"query": "xmep:routes"},
                {"query": "xmep:execute"},
                {"params": {"handles": ["1"]}},
                {"document_id": doc},
                {"query": "xmep:selection", "document_id": "wrong"},
            ):
                self.assertTrue((await self._call("cad_query", {**base, **invalid})).is_error)
            factory.assert_not_called()
            factory.return_value.query.return_value = {"documentId": doc}
            self.assertIn(doc, _text(await self._call("cad_query", base)))
            for name in ("selection", "routes", "supports"):
                args = {**base, "query": "xmep:" + name, "document_id": doc}
                self.assertFalse((await self._call("cad_query", args)).is_error)
                factory.return_value.query.assert_called_with(name, params={"limit": 1}, document_id=doc)

    async def test_status_catalog_query(self) -> None:
        self.assertIn("autocad: đang chạy", _text(await self._call("cad_status", {"app": "autocad"})))
        self.assertIn(
            "list_layers", _text(await self._call("cad_catalog", {"app": "autocad", "search": "layer"}))
        )
        result = await self._call("cad_query", {"app": "autocad", "query": "layers", "limit": 5})
        self.assertFalse(result.is_error)
        self.assertIn('"rows"', _text(result))

    async def test_revit_without_xmep_is_refused_clearly_and_never_sent(self) -> None:
        writer, _ = issue_agent(self.store, "w", "codex", cad_write=True)
        factory = mock.Mock()
        server = build_cad_server(self.store, fixed_agent=writer, bridge_factory=factory)
        async with Client(server) as client:
            for tool, args in (
                ("cad_status", {}),
                ("cad_catalog", {}),
                ("cad_catalog", {"search": "layer"}),
                ("cad_query", {"query": "levels", "limit": 1}),
                ("cad_preview", {"command": "delete_entities"}),
            ):
                result = await client.call_tool(tool, {"app": "revit", **args})
                self.assertTrue(result.is_error, tool)
                self.assertIn("không có bridge Revit chung", _text(result), tool)
                self.assertIn("xmep:status", _text(result), tool)  # chỉ đường còn dùng được
        factory.assert_not_called()

    async def test_status_without_app_covers_autocad_and_dxf_only(self) -> None:
        made: list[str] = []

        def factory(app: str) -> BridgeClient | DxfBridge:
            made.append(app)
            return (
                DxfBridge(Path("khong-co-thu-muc-nay"))
                if app == "dxf"
                else BridgeClient(app, port=self.bridge.port, token=TOKEN)
            )

        server = build_cad_server(self.store, fixed_agent=self.agent, bridge_factory=factory)
        async with Client(server) as client:
            text = _text(await client.call_tool("cad_status", {}))
        self.assertEqual(made, ["autocad", "dxf"])
        self.assertEqual([line.split(":")[0] for line in text.splitlines()], ["autocad", "dxf"])

    async def test_limit_is_mandatory_at_schema_level(self) -> None:
        result = await self._call("cad_query", {"app": "autocad", "query": "layers"})
        self.assertTrue(result.is_error)

    async def test_errors_are_readable_tool_errors(self) -> None:
        cases = [
            ("cad_query", {"app": "autocad", "query": "layers", "limit": 0}, "limit bắt buộc"),
            ("cad_query", {"app": "autocad", "query": "BAD NAME", "limit": 5}, "tên truy vấn"),
            ("cad_query", {"app": "excel", "query": "layers", "limit": 5}, ""),
        ]
        for name, args, expect in cases:
            result = await self._call(name, args)
            self.assertTrue(result.is_error, str(args))
            self.assertIn(expect, _text(result))

    async def test_bridge_failures_map_to_hints(self) -> None:
        self.bridge.query_handler = lambda body: (504, {"error": "quá hạn"})
        result = await self._call("cad_query", {"app": "autocad", "query": "layers", "limit": 5})
        text = _text(result)
        self.assertTrue(result.is_error)
        self.assertIn("quá hạn", text)
        self.assertIn("chưa ghi gì", text)
        self.bridge.query_handler = lambda body: (401, {"error": "unauthorized"})
        self.assertIn(
            "token bridge",
            _text(await self._call("cad_query", {"app": "autocad", "query": "layers", "limit": 5})),
        )

    async def test_unreachable_bridge_says_app_not_open(self) -> None:
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            free = int(sock.getsockname()[1])
        server = build_cad_server(
            self.store,
            fixed_agent=self.agent,
            bridge_factory=lambda app: (
                DxfBridge(Path("khong-co-thu-muc-nay"))
                if app == "dxf"
                else BridgeClient(app, port=free, token=TOKEN)
            ),
        )
        async with Client(server) as client:
            status = _text(await client.call_tool("cad_status", {}))  # status không lỗi: báo từng ứng dụng
            query = await client.call_tool("cad_query", {"app": "autocad", "query": "layers", "limit": 1})
        self.assertIn("không nối được", status)
        self.assertTrue(query.is_error)
        self.assertIn("ứng dụng chưa mở", _text(query))


if __name__ == "__main__":
    unittest.main()
