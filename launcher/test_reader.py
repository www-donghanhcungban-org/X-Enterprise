"""Integration boundary tests with synthetic files and stubbed bridge replies."""

import asyncio
import json
import tempfile
import unittest
from contextlib import asynccontextmanager
from pathlib import Path
from unittest.mock import AsyncMock, patch

from launcher import knowledge as k
from launcher import media, reader
from src.xmcp.memory import Memory


class ReaderTests(unittest.TestCase):
    def setUp(self):
        d = tempfile.TemporaryDirectory()
        self.addCleanup(d.cleanup)
        self.root = Path(d.name)
        self.folder = self.root / "Demo"
        self.folder.mkdir()
        self.notes = self.folder / "DU-AN.md"
        self.notes.write_text("D21 âm 10 mm, ngoài 13 mm", encoding="utf8")
        self.mem = Memory(self.root / "memory")
        self.mem.register("projects/Demo", self.folder)
        p = patch.object(k, "data_dir", return_value=self.root)
        p.start()
        self.addCleanup(p.stop)
        self.result = {"notes": [], "files": ["mặt bằng.dwg"], "more": False}

    def test_grant_required_before_direct_read(self):
        for query in ("/anh x.png", "/doc x.pdf", "D21", "/lora D21"):
            with self.assertRaises(ValueError):
                k.assist(self.root, "Demo", query)
        self.mem.grant("projects/Demo", "qwen-local", "read")
        with patch.object(media, "read", return_value="đã đọc") as read:
            self.assertEqual(k.assist(self.root, "Demo", 'Đọc "Hồ sơ/a.pdf" D21'), "đã đọc")
            read.assert_called_once_with(self.root, "Demo", "Hồ sơ/a.pdf", "D21", False)
        with self.assertRaises(ValueError):
            k.assist(self.root, "Demo", 'Xem "a.png"', True)
        for name in ("../doc.pdf", "C:/a.png", "a.pdf:stream", r"\\host\share\x.png", "DU-AN.md"):
            with self.assertRaises(ValueError):
                media.read(self.root, "Demo", name, "abc", True)

    @patch("launcher.reader.lookup")
    @patch("launcher.knowledge.run")
    def test_lora_requires_multiple_sources_and_explicit_request(self, model, lookup):
        self.mem.grant("projects/Demo", "qwen-local", "read")
        lookup.return_value = self.result
        self.assertIn("ít nhất hai", k.assist(self.root, "Demo", "/lora D21"))
        model.assert_not_called()
        self.notes.write_text("D21 âm 10 mm\nD21 nổi 13 mm", encoding="utf8")
        model.return_value = "A"
        self.assertIn("LoRA thử nghiệm", k.assist(self.root, "Demo", "/lora D21 âm"))
        self.assertTrue(model.call_args.kwargs["use_lora"])
        k.assist(self.root, "Demo", "D21 âm")
        self.assertFalse(model.call_args.kwargs.get("use_lora", False))

    @patch("launcher.reader.lookup")
    @patch("launcher.knowledge.run")
    def test_only_return_source_and_recheck(self, model, lookup):
        self.mem.grant("projects/Demo", "qwen-local", "read")
        lookup.return_value = self.result
        model.return_value = "D21 âm 13 mm, ngoài 10 mm"
        self.assertNotIn("âm 13", k.assist(self.root, "Demo", "D21"))
        model.return_value = "A"
        self.assertIn("âm 10", k.assist(self.root, "Demo", "D21"))

        def change(*args):
            self.notes.write_text("D21 withdrawn")
            return "A"

        model.side_effect = change
        self.assertIn("thay đổi", k.assist(self.root, "Demo", "D21"))

    @patch("launcher.reader.lookup")
    @patch("launcher.knowledge.run")
    def test_model_routes_to_read_tools(self, model, lookup):
        self.mem.grant("projects/Demo", "qwen-local", "read")
        lookup.return_value = self.result
        model.return_value = "FILES"
        self.result["files"].extend(["B2/mặt bằng.dwg", "B2/test.pdf", "B20/test.dwg", "B2A/wrong.dwg"])
        self.assertIn("mặt bằng.dwg", k.assist(self.root, "Demo", "Vị trí file DWG?"))
        self.assertEqual(k.assist(self.root, "Demo", "File DWG B2 ở đâu?"), "Tệp · Demo\nB2/mặt bằng.dwg")
        self.assertTrue(lookup.call_args.args[4])
        model.assert_not_called()
        model.return_value = "cad_commit"
        k.assist(self.root, "Demo", "file D21")
        self.assertFalse(lookup.call_args.args[4])

    @patch("launcher.reader.drawing")
    @patch("launcher.reader.lookup")
    def test_memory_command_never_uses_active_drawing(self, lookup, drawing):
        self.mem.grant("projects/Demo", "qwen-local", "read")
        lookup.return_value = self.result
        for q in ("/nhoai AutoCAD đang mở", "Tra bộ nhớ Revit hiện tại"):
            k.assist(self.root, "Demo", q)
            self.assertTrue(lookup.call_args.args[5])
        drawing.assert_not_called()

    @patch("launcher.reader.session")
    def test_compare_recalls_each_code_and_deduplicates_sources(self, session):
        self.mem.grant("projects/Demo", "qwen-local", "read")
        call = session.return_value.__aenter__.return_value
        call.side_effect = [
            "notes\n[projects/Demo #1] XN-18",
            "notes\n[projects/Demo #1] XN-18\n[projects/Demo #2] XN-19",
            "",
            "",
        ] * 2
        with patch("launcher.knowledge.ask", return_value="ok") as ask:
            k.assist(self.root, "Demo", "/nhoai So sánh XN-19 với XN-18")
        self.assertEqual([c.kwargs["query"] for c in call.await_args_list], ["xn-18", "xn-19"] * 4)
        self.assertEqual(len(ask.call_args.kwargs["extra"]), 2)

    @patch("office.extract.extract")
    def test_long_page_reports_truncation(self, extract):
        (self.folder / "m.pdf").write_bytes(b"test")
        extract.return_value = ([{"page": 1, "text": "A " * 26000 + "MTR-198"}], False)
        self.assertIn("Chưa đọc hết tệp", media.read(self.root, "Demo", "m.pdf", "MTR-198"))

    @patch("launcher.reader.lookup")
    def test_many_codes_keep_project_search(self, lookup):
        self.mem.grant("projects/Demo", "qwen-local", "read")
        codes = "XN-11 XN-12 XN-13 XN-14 XN-15"
        self.notes.write_text(codes, encoding="utf8")
        lookup.return_value = self.result
        self.assertIn(codes, k.assist(self.root, "Demo", codes, True))
        self.assertEqual(lookup.call_args.args[2], [])
        self.assertIn("bốn mã", k.assist(self.root, "Demo", "/nhoai " + codes))
        lookup.assert_called_once()

    def test_unsaved_drawing_uses_document_name_instead_of_template(self):
        doc = '{"filename":"acad.dwt","documentId":"Drawing1.dwg"}'
        page = '{"offset":0,"count":1,"hasMore":false,"layers":[{"name":"0"}]}'
        call = AsyncMock(side_effect=[doc, page, doc])
        self.assertIn("layer: 1", asyncio.run(reader.layers(call)))
        self.assertEqual(call.await_args_list[1].kwargs["document_id"], "Drawing1.dwg")

    def test_layers_not_just_first_page(self):

        doc = '{"filename":"demo.dwg"}'
        first = json.dumps(
            dict(
                offset=0, count=30, hasMore=True, nextOffset=30, layers=[{"name": str(i)} for i in range(30)]
            )
        )
        second = json.dumps(dict(offset=30, count=1, hasMore=False, layers=[{"name": "last"}]))
        empty = json.dumps(dict(offset=30, count=0, hasMore=False, layers=[]))
        changed = AsyncMock(side_effect=[doc, first, empty, doc])
        self.assertIn("Chưa kết luận", asyncio.run(reader.layers(changed)))
        before = json.dumps({**json.loads(first), "total": 32})
        after = json.dumps({**json.loads(second), "total": 31})
        changed = AsyncMock(side_effect=[doc, before, after, doc])
        self.assertIn("Chưa kết luận", asyncio.run(reader.layers(changed)))
        for end, expected in [(doc, "layer: 31"), ('{"filename":"other.dwg"}', "Chưa kết luận")]:
            call = AsyncMock(side_effect=[doc, first, second, end])
            self.assertIn(expected, asyncio.run(reader.layers(call)))
            for page in call.await_args_list[1:3]:
                self.assertEqual(page.kwargs["document_id"], "demo.dwg")
        self.assertIn("Chưa kết luận", asyncio.run(reader.layers(AsyncMock(side_effect=[doc, first, first]))))

    def test_revit_catalog_allowlist(self):
        self.assertEqual(
            reader.select_query("revit", "liet ke phong tang 2", "- levels: all\n- rooms: all"), "rooms"
        )
        call = AsyncMock(side_effect=["revit: đang chạy", "- levels: Levels\n- delete [GHI]: change", "L1"])

        @asynccontextmanager
        async def client(cad):
            yield call

        with patch.object(reader, "session", client):
            self.assertIn("L1", asyncio.run(reader.drawing("revit", "tang")))
        call.assert_awaited_with("cad_query", app="revit", query="levels", limit=30, max_chars=20000)

    def test_long_results_stay_readable(self):
        rows = {"items": [{"id": i, "name": "x" * 100} for i in range(100)]}
        note = "\n[hub đã cắt: items còn 30/40]"
        self.assertEqual(reader.pretty('{"a":1}' + note), '{\n "a": 1\n}' + note)
        shown = reader.pretty(json.dumps(rows) + note)
        self.assertGreater(shown.count("\n"), 100)
        self.assertLess(len(shown), 6100)
        self.assertTrue(shown.endswith(note))
        self.assertEqual(reader.pretty("chữ thường"), "chữ thường")
        self.assertIsNone(reader.select_query("revit", "tang", "- levels [GHI]: dangerous"))
        self.assertIsNone(reader.select_query("autocad", "delete", "- delete: dangerous"))
        self.assertFalse(
            {"cad_commit", "cad_preview", "memory_propose", "msg_send"} & (reader.READ | reader.CAD)
        )
