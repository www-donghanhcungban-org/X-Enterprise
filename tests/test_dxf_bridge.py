"""Bridge DXF riêng của X-MCP: đọc DXF văn bản, chỉ đọc, chỉ trong thư mục cấu hình."""

from __future__ import annotations

import json
import tempfile
import time
import unittest
from pathlib import Path
from unittest import mock

from xmcp.cad_bridge import BridgeError
from xmcp.dxf_bridge import DxfBridge, parse

SAMPLE = """0
SECTION
2
HEADER
9
$ACADVER
1
AC1027
9
$INSUNITS
70
4
9
$EXTMIN
10
0.0
20
-5.5
30
0.0
9
$EXTMAX
10
100.0
20
50.0
30
0.0
0
ENDSEC
0
SECTION
2
TABLES
0
TABLE
2
LAYER
0
LAYER
2
0
70
0
62
7
6
Continuous
0
LAYER
2
DUCT
70
5
62
-3
6
DASHED
0
ENDTAB
0
ENDSEC
0
SECTION
2
BLOCKS
0
BLOCK
2
FAN
8
0
0
LINE
8
INSIDE
0
ENDBLK
0
ENDSEC
0
SECTION
2
ENTITIES
0
LINE
8
DUCT
0
LINE
8
DUCT
0
INSERT
8
0
2
FAN
0
INSERT
8
0
2
FAN
0
TEXT
8
DUCT
1
Ống gió 400x300
0
MTEXT
8
0
3
Hai dòng
1
 ba
0
ENDSEC
0
EOF
"""


class DxfBridgeTest(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self._tmp.cleanup)
        self.dir = Path(self._tmp.name)
        (self.dir / "a.dxf").write_text(SAMPLE, encoding="utf-8")
        self.bridge = DxfBridge(self.dir)

    def test_minsert_array_counts_every_copy(self) -> None:
        data = SAMPLE.replace(
            "0\nINSERT\n8\n0\n2\nFAN\n", "0\nINSERT\n8\n0\n2\nFAN\n70\n     3\n71\n     2\n", 1
        )
        (self.dir / "mang.dxf").write_text(data, encoding="utf-8")
        summary = parse(self.dir / "mang.dxf")
        self.assertEqual(summary.inserts["FAN"], 3 * 2 + 1)
        self.assertEqual(summary.by_type["INSERT"], 2)

    def test_empty_array_code_is_one_and_paper_space_is_not_counted(self) -> None:
        for extra, count in (("70\n     0\n71\n     0\n", 2), ("67\n     1\n", 1), ("67\n     0\n", 2)):
            data = SAMPLE.replace("0\nINSERT\n8\n0\n2\nFAN\n", "0\nINSERT\n8\n0\n2\nFAN\n" + extra, 1)
            (self.dir / "mang.dxf").write_text(data, encoding="utf-8")
            with self.subTest(extra):
                self.assertEqual(parse(self.dir / "mang.dxf").inserts["FAN"], count)

    def test_extra_metadata_and_repeated_block_definition(self) -> None:
        data = SAMPLE.replace("$EXTMIN\n", "$EXTMIN\n999\ncomment\n")
        data = data.replace("DASHED\n", "DASHED\n370\n25\n")
        data = data.replace("0\nBLOCK\n2\nFAN\n", "0\nBLOCK\n2\nFAN\n0\nENDBLK\n0\nBLOCK\n2\nFAN\n")
        path = self.dir / "metadata.dxf"
        path.write_text(data, encoding="utf-8")
        result = parse(path)
        self.assertEqual(result.extents_min, [0.0, -5.5, 0.0])
        self.assertEqual(result.layers[1]["linetype"], "DASHED")
        self.assertEqual(result.blocks, ["FAN"])
        self.assertEqual(result.inserts["FAN"], 2)

    def test_parse_summary(self) -> None:
        s = parse(self.dir / "a.dxf")
        self.assertEqual(s.version, "AC1027")
        self.assertEqual(s.units, 4)
        self.assertEqual(s.extents_min, [0.0, -5.5, 0.0])
        self.assertEqual([r["name"] for r in s.layers], ["0", "DUCT"])
        duct = s.layers[1]
        self.assertTrue(duct["isFrozen"] and duct["isLocked"] and duct["isOff"])
        self.assertEqual((duct["colorIndex"], duct["linetype"]), (3, "DASHED"))
        self.assertEqual(s.blocks, ["FAN"])
        self.assertEqual(s.total, 6)  # LINE trong BLOCKS không tính
        self.assertEqual(s.inserts["FAN"], 2)
        self.assertEqual([t["text"] for t in s.texts], ["Ống gió 400x300", "Hai dòng ba"])

    def test_health_tools_and_queries(self) -> None:
        self.assertEqual(self.bridge.health()["files"], 1)
        tools = self.bridge.tools()["tools"]
        self.assertTrue(tools and not any(t["writesModel"] for t in tools))
        info = self.bridge.query("drawing_info")  # một file → tự chọn
        self.assertEqual(info["dwgVersion"], "AC1027")
        self.assertEqual(self.bridge.query("stats")["entities"], 6)
        self.assertEqual(self.bridge.query("inserts")["inserts"], [{"block": "FAN", "count": 2}])
        self.assertEqual(len(self.bridge.query("entities")["entities"]), 6)  # 4 loại + 2 layer
        self.assertEqual(self.bridge.query("blocks")["blocks"], [{"name": "FAN"}])

    def test_paging_limit_offset(self) -> None:
        first = self.bridge.query("layers", params={"limit": 1})
        self.assertEqual((first["count"], first["hasMore"], first["nextOffset"]), (1, True, 1))
        second = self.bridge.query("layers", params={"limit": 1, "offset": 1})
        self.assertEqual(
            (second["layers"][0]["name"], second["hasMore"], second["nextOffset"]), ("DUCT", False, None)
        )
        self.assertEqual(self.bridge.query("layers", params={"limit": "x"})["limit"], 2000)

    def test_status_line_needs_no_token(self) -> None:
        from xmcp import cad_tools

        line = cad_tools.status({"dxf": self.bridge})
        self.assertIn("dxf: đang chạy", line)
        self.assertIn("không cần khoá", line)

    def test_unknown_query(self) -> None:
        self.assertIn("không xác định", self.bridge.query("nope")["error"])

    def test_read_only(self) -> None:
        with self.assertRaises(BridgeError):
            self.bridge.execute("X", {})
        with self.assertRaises(BridgeError):
            self.bridge.cancel("j")
        with self.assertRaises(BridgeError):
            self.bridge.progress("j")
        self.assertEqual(repr(self.bridge), "DxfBridge()")

    def test_document_id_rejects_paths_and_unknown(self) -> None:
        (self.dir / "b.dxf").write_text(SAMPLE, encoding="utf-8")
        with self.assertRaises(BridgeError) as ctx:  # hai file, không nêu tên
            self.bridge.query("stats")
        self.assertIn("a.dxf", ctx.exception.message)
        for bad in ("../a.dxf", "sub/a.dxf", "a.dxf\\..\\x", "a.txt", "", "C:\\a.dxf", "a.dxf\n"):
            with self.assertRaises(BridgeError, msg=bad) as bad_ctx:
                self.bridge.query("stats", document_id=bad)
            self.assertEqual(bad_ctx.exception.kind, "bad_request", bad)
        with self.assertRaises(BridgeError) as missing:
            self.bridge.query("stats", document_id="zzz.dxf")
        self.assertEqual(missing.exception.kind, "not_found")
        self.assertEqual(self.bridge.query("stats", document_id="A.DXF")["entities"], 6)

    def test_directory_problems(self) -> None:
        import os
        from unittest import mock

        with mock.patch.dict(os.environ, {"XMCP_DXF_DIR": ""}), self.assertRaises(BridgeError) as unset:
            DxfBridge().health()
        self.assertEqual(unset.exception.kind, "unreachable")
        with self.assertRaises(BridgeError):
            DxfBridge(self.dir / "khong-co").health()
        with self.assertRaises(BridgeError):
            DxfBridge(self.dir / "a.dxf").health()  # là file, không phải thư mục

    def test_empty_directory_needs_document(self) -> None:
        with tempfile.TemporaryDirectory() as empty, self.assertRaises(BridgeError) as ctx:
            DxfBridge(Path(empty)).query("stats")
        self.assertIn("trống", ctx.exception.message)

    def test_binary_and_garbage_and_cp1252(self) -> None:
        (self.dir / "bin.dxf").write_bytes(b"AutoCAD Binary DXF\r\n\x1a\x00rest")
        with self.assertRaises(BridgeError) as binary:
            self.bridge.query("stats", document_id="bin.dxf")
        self.assertIn("nhị phân", binary.exception.message)
        (self.dir / "bad.dxf").write_text("abc\nxyz\n", encoding="utf-8")
        with self.assertRaises(BridgeError) as bad:
            self.bridge.query("stats", document_id="bad.dxf")
        self.assertEqual(bad.exception.kind, "protocol")
        legacy = SAMPLE.replace("Ống gió", "Ong gió")
        (self.dir / "old.dxf").write_bytes(legacy.encode("cp1252"))
        texts = self.bridge.query("text", document_id="old.dxf")["text"]
        self.assertEqual(texts[0]["text"], "Ong gió 400x300")

    def test_symlink_outside_is_refused(self) -> None:
        with tempfile.TemporaryDirectory() as other:
            target = Path(other) / "t.dxf"
            target.write_text(SAMPLE, encoding="utf-8")
            link = self.dir / "link.dxf"
            try:
                link.symlink_to(target)
            except OSError:
                self.skipTest("không tạo được symlink trên máy này")
            with self.assertRaises(BridgeError) as ctx:
                self.bridge.query("stats", document_id="link.dxf")
            self.assertEqual(ctx.exception.kind, "forbidden")

    def test_single_file_without_document_id_still_gets_every_check(self) -> None:
        with tempfile.TemporaryDirectory() as only, tempfile.TemporaryDirectory() as other:
            target = Path(other) / "t.dxf"
            target.write_text(SAMPLE, encoding="utf-8")
            try:
                (Path(only) / "a.dxf").symlink_to(target)
            except OSError:
                self.skipTest("không tạo được symlink trên máy này")
            with self.assertRaises(BridgeError) as link:
                DxfBridge(Path(only)).query("text")  # không document_id: trước đây lọt qua kiểm symlink
            self.assertEqual(link.exception.kind, "forbidden")
        with tempfile.TemporaryDirectory() as only:
            (Path(only) / "a.dxf").write_text(SAMPLE, encoding="utf-8")
            with mock.patch("xmcp.dxf_bridge.MAX_FILE_BYTES", 100), self.assertRaises(BridgeError) as big:
                DxfBridge(Path(only)).query("stats")
            self.assertEqual(big.exception.kind, "too_large")

    def test_encoding_is_chosen_before_reading(self) -> None:
        lines = "0\nLINE\n8\nL\n" * 2000  # > 8 KB ASCII trước khi gặp byte cp1252
        text = f"0\nSECTION\n2\nENTITIES\n{lines}0\nTEXT\n8\nL\n1\ncafé\n0\nENDSEC\n0\nEOF\n"
        (self.dir / "mixed.dxf").write_bytes(text.encode("cp1252"))
        stats = self.bridge.query("entities", document_id="mixed.dxf", params={"limit": 50})["entities"]
        self.assertEqual({"type": "LINE", "count": 2000}, stats[0])  # trước đây đếm trùng ~1,9 lần
        self.assertEqual(self.bridge.query("text", document_id="mixed.dxf")["text"][0]["text"], "café")

    def test_undecodable_file_is_an_error_not_an_empty_result(self) -> None:
        (self.dir / "cjk.dxf").write_bytes(
            b"0\nSECTION\n2\nENTITIES\n0\nTEXT\n1\n\x81\x8d\n0\nENDSEC\n0\nEOF\n"
        )
        with self.assertRaises(BridgeError) as ctx:
            self.bridge.query("stats", document_id="cjk.dxf")
        self.assertEqual(ctx.exception.kind, "protocol")
        self.assertIn("bảng mã", ctx.exception.message)

    def test_utf8_bom_is_accepted(self) -> None:
        (self.dir / "bom.dxf").write_bytes(b"\xef\xbb\xbf" + SAMPLE.encode("utf-8"))
        self.assertEqual(self.bridge.query("stats", document_id="bom.dxf")["entities"], 6)

    def test_dependent_records_are_not_entities(self) -> None:
        body = "0\nINSERT\n8\n0\n2\nB\n66\n1\n0\nATTRIB\n8\n0\n1\nx\n0\nSEQEND\n0\nPOLYLINE\n8\n0\n"
        body += "0\nVERTEX\n8\n0\n0\nVERTEX\n8\n0\n0\nVERTEX\n8\n0\n0\nSEQEND\n8\n0\n"
        (self.dir / "dep.dxf").write_text(
            f"0\nSECTION\n2\nENTITIES\n{body}0\nENDSEC\n0\nEOF\n", encoding="utf-8"
        )
        by_type = self.bridge.query("entities", document_id="dep.dxf", params={"limit": 50})["entities"]
        self.assertEqual(self.bridge.query("stats", document_id="dep.dxf")["entities"], 2)  # AutoCAD thấy 2
        self.assertEqual({"type": "INSERT", "count": 1}, by_type[0])
        self.assertEqual({"type": "POLYLINE", "count": 1}, by_type[1])

    def test_non_ascii_digits_do_not_crash(self) -> None:
        text = "0\nSECTION\n2\nHEADER\n9\n$INSUNITS\n70\n²\n0\nENDSEC\n0\nEOF\n"
        (self.dir / "sup.dxf").write_text(text, encoding="utf-8")
        self.assertIsNone(self.bridge.query("drawing_info", document_id="sup.dxf")["unitsValue"])

    def test_non_finite_extents_never_reach_the_json(self) -> None:
        text = "0\nSECTION\n2\nHEADER\n9\n$EXTMIN\n10\nnan\n20\n5\n30\ninf\n0\nENDSEC\n0\nEOF\n"
        (self.dir / "nan.dxf").write_text(text, encoding="utf-8")
        info = self.bridge.query("drawing_info", document_id="nan.dxf")
        self.assertEqual(info["extentsMin"], [0.0, 5.0, 0.0])
        json.dumps(info, allow_nan=False)

    def test_many_blocks_stay_linear(self) -> None:
        blocks = "".join(f"0\nBLOCK\n2\nB{i}\n0\nENDBLK\n" for i in range(60000))
        (self.dir / "many.dxf").write_text(
            f"0\nSECTION\n2\nBLOCKS\n{blocks}0\nENDSEC\n0\nEOF\n", encoding="utf-8"
        )
        started = time.monotonic()
        self.assertEqual(self.bridge.query("stats", document_id="many.dxf")["blocks"], 60000)
        self.assertLess(time.monotonic() - started, 5.0)  # tra list trước đây mất > 12 giây

    def test_environment_directory(self) -> None:
        import os
        from unittest import mock

        with mock.patch.dict(os.environ, {"XMCP_DXF_DIR": str(self.dir)}):
            self.assertEqual(DxfBridge().health()["status"], "ok")


if __name__ == "__main__":
    unittest.main()
