"""Kho block MEP: dữ liệu kho đủ, danh mục tra được, tool `cad_block_catalog` chỉ đọc."""

from __future__ import annotations

import json
import unittest
from pathlib import Path
from unittest.mock import patch

from mcp import Client

from xmcp import kho_block
from xmcp.auth import authenticate, issue_agent
from xmcp.cad_server import build_cad_server
from xmcp.store import Store


class KhoBlockDataTest(unittest.TestCase):
    def test_invalid_json_structure_is_rejected_before_caching(self) -> None:
        with patch.object(Path, "read_text", return_value="[]"):
            with self.assertRaisesRegex(kho_block.KhoBlockError, "danh-muc.json"):
                kho_block.load_catalog.__wrapped__()
            with self.assertRaisesRegex(kho_block.KhoBlockError, "quy-tac.json"):
                kho_block.load_rules.__wrapped__()

    def test_package_data_is_complete_and_licensed(self) -> None:
        folder = kho_block.data_dir()
        for name in (
            "KHO-BLOCK-MEP.dwg",
            "danh-muc.json",
            "quy-tac.json",
            "README.md",
            "NGUON.md",
            "LICENSE-Apache-2.0",
        ):
            self.assertTrue((folder / name).is_file(), name)
        self.assertGreater(kho_block.dwg_path().stat().st_size, 100_000)
        self.assertEqual(kho_block.dwg_path().read_bytes()[:2], b"AC")  # DWG bắt đầu bằng "AC10xx"

    def test_catalog_entries_are_well_formed_and_unique(self) -> None:
        items = kho_block.load_catalog()["danh_muc"]
        codes = [i["ma"] for i in items]
        pipes = sum("-ONG-" in code for code in codes)
        self.assertGreater(pipes, 0)
        readme = (kho_block.data_dir() / "README.md").read_text(encoding="utf-8")
        self.assertIn(f"{len(codes) - pipes} block phụ kiện và {pipes} block ống", readme)
        self.assertEqual(len(codes), len(set(codes)))
        for i in items:
            self.assertTrue(i["ma"].startswith(i["he_code"] + "-"), i["ma"])
            self.assertIn(i["he_code"], {"OG", "NN", "OD"})

    def test_rules_are_json_object(self) -> None:
        rules = kho_block.load_rules()
        self.assertEqual(rules["mau_layer"]["OG"], 131)

    def test_elbow_and_offset_writing_rules_are_published(self) -> None:
        rules = kho_block.load_rules()["quy_tac_ghi_phu_kien_og"]
        self.assertIn("mép ống gần nhất", rules["co"])
        self.assertIn("E = chênh BOD", rules["luon"])
        self.assertIn("đứng ở đầu lớn", rules["giam"])
        self.assertIn("đầu bịt", rules["co_mieng_gio"])
        self.assertEqual(len(kho_block.search(text="thuộc tính VITRI")), 6)
        elbows = [i for i in kho_block.search(he="OG", nhom="co") if i["ma"].startswith("OG-PK-CO")]
        self.assertEqual(len(elbows), 4)
        self.assertTrue(all("thuộc tính R" in i["nhan_dien"] for i in elbows))
        self.assertEqual([i["ma"] for i in kho_block.search(text="OG-PK-LUON")], ["OG-PK-LUON-W400"])

    def test_search_filters(self) -> None:
        og = kho_block.search(he="og")
        self.assertTrue(og)
        self.assertTrue(all(i["he_code"] == "OG" for i in og))
        ong = kho_block.search(nhom="ống")
        self.assertTrue(ong)
        self.assertEqual([i["ma"] for i in kho_block.search(text="OG-ONG-W150")], ["OG-ONG-W150"])
        self.assertEqual(kho_block.search(text="không-có-gì-khớp"), [])

    def test_an_empty_filter_means_no_filter(self) -> None:
        self.assertEqual(kho_block.render(he="", nhom="", text=""), kho_block.render())
        with self.assertRaisesRegex(kho_block.KhoBlockError, "he phải là một trong"):
            kho_block.render(he="ZZ")

    def test_render_paging_and_validation(self) -> None:
        text = kho_block.render(limit=5)
        self.assertIn("mục khớp, hiện 5 từ vị trí 0", text)
        self.assertIn("tăng offset=5", text)
        last = kho_block.render(limit=100, offset=0)
        self.assertNotIn("tăng offset", last)
        self.assertIn("quy-tac.json", kho_block.render(limit=1, include_rules=True))
        self.assertNotIn("quy-tac.json", kho_block.render(limit=1))
        for bad in (0, 101, True, "5"):
            with self.assertRaises(kho_block.KhoBlockError):
                kho_block.render(limit=bad)  # type: ignore[arg-type]  # cố ý truyền sai kiểu để kiểm lỗi
        total = len(kho_block.search())
        self.assertIn("hiện 0 từ", kho_block.render(offset=total))  # đọc từng trang tới khi rỗng
        for bad_offset in (-1, True, total + 1):
            with self.assertRaises(kho_block.KhoBlockError):
                kho_block.render(offset=bad_offset)

    def test_catalog_file_is_valid_utf8_json(self) -> None:
        path = Path(kho_block.data_dir()) / "danh-muc.json"
        json.loads(path.read_text(encoding="utf-8"))


class BlockCatalogToolTest(unittest.IsolatedAsyncioTestCase):
    async def test_tool_reads_catalog_without_cad_open(self) -> None:
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        _, token = issue_agent(store, "ai", "claude-code")
        server = build_cad_server(store, fixed_agent=authenticate(store, token))
        async with Client(server) as client:
            ok = await client.call_tool("cad_block_catalog", {"he": "OG", "limit": 3})
            self.assertFalse(ok.is_error)
            self.assertIn("OG-", "".join(c.text for c in ok.content if hasattr(c, "text")))
            bad = await client.call_tool("cad_block_catalog", {"limit": 0})
            self.assertTrue(bad.is_error)


if __name__ == "__main__":
    unittest.main()
