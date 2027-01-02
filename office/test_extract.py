"""Kiểm vị trí nguồn và từ chối XML có DTD trong tài liệu Office."""

import io
import json
import os
import subprocess
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path
from unittest.mock import patch

from openpyxl import Workbook
from openpyxl.styles import Font

if __package__:
    from . import extract as module
else:
    import extract as module

extract = module.extract

WORD = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"


def archive(entries):
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w") as output:
        for name, data in entries.items():
            output.writestr(name, data)
    buffer.seek(0)
    return buffer


class ExtractionTests(unittest.TestCase):
    def test_presentation_order_overrides_file_names(self):
        data = archive(
            {
                "ppt/presentation.xml": '<p xmlns:r="urn:rel"><sldIdLst><sldId r:id="b"/><sldId r:id="a"/></sldIdLst></p>',
                "ppt/_rels/presentation.xml.rels": '<rels><r Id="a" Type="x/slide" Target="slides/slide1.xml"/><r Id="b" Type="x/slide" Target="./slides/slide2.xml"/></rels>',
                "ppt/slides/slide1.xml": "<invalid>",
                "ppt/slides/slide2.xml": "<p/>",
            }
        )
        original = zipfile.ZipFile
        with patch.object(module.zipfile, "ZipFile", side_effect=lambda _: original(data)):
            rows, more = extract(Path("source.pptx"), 1)
        self.assertEqual(rows[0]["slide_part"], "ppt/slides/slide2.xml")
        self.assertTrue(more)

    def test_word_positions_and_limit(self):
        content = b'<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>A</w:t></w:r></w:p><w:p><w:r><w:t>B</w:t></w:r></w:p></w:body></w:document>'
        data = archive({"word/document.xml": content})
        original = zipfile.ZipFile
        with patch.object(module.zipfile, "ZipFile", side_effect=lambda _: original(data)):
            rows, more = extract(Path("source.docx"), 1)
        self.assertEqual(rows, [{"paragraph": 1, "text": "A"}])
        self.assertTrue(more)

    def word(self, body):
        data = archive(
            {"word/document.xml": f'<w:document xmlns:w="{WORD}"><w:body>{body}</w:body></w:document>'}
        )
        original = zipfile.ZipFile
        with patch.object(module.zipfile, "ZipFile", side_effect=lambda _: original(data)):
            return [row["text"] for row in extract(Path("source.docx"), 10)[0]]

    def test_word_tabs_and_breaks_keep_numbers_apart(self):
        for between, expected in (
            ("<w:tab/>", "DN20 50 m"),
            ("<w:br/>", "DN20 50 m"),
            ("<w:cr/>", "DN20 50 m"),
            ("<w:noBreakHyphen/>", "DN20-50 m"),
        ):
            with self.subTest(between=between):
                run = f"<w:p><w:r><w:t>DN20</w:t>{between}<w:t>50 m</w:t></w:r></w:p>"
                self.assertEqual(self.word(run), [expected])

    def test_word_tab_stops_are_layout_not_text(self):
        stops = '<w:pPr><w:tabs><w:tab w:val="left" w:pos="720"/></w:tabs></w:pPr>'
        split = "<w:r><w:t>DN</w:t></w:r><w:r><w:t>200</w:t></w:r>"
        self.assertEqual(
            self.word(f"<w:p>{stops}{split}</w:p><w:p>{stops}<w:r><w:tab/></w:r></w:p>"), ["DN200"]
        )

    def test_word_symbols_with_a_fallback_are_kept_once(self):
        def either(choice, fallback):
            return (
                '<mc:AlternateContent xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006">'
                f'<mc:Choice Requires="w16se">{choice}</mc:Choice>{fallback}</mc:AlternateContent>'
            )

        tick = "<w:t>\u2611</w:t>"
        for name, symbol in (
            ("fallback", either("", f"<mc:Fallback>{tick}</mc:Fallback>")),
            ("both", either(tick, f"<mc:Fallback>{tick}</mc:Fallback>")),
            ("choice only", either(tick, "")),
            ("empty fallback", either(tick, "<mc:Fallback/>")),
        ):
            with self.subTest(name=name):
                body = f"<w:r><w:t>Đạt </w:t></w:r><w:r>{symbol}</w:r><w:r><w:t> 5 bộ</w:t></w:r>"
                self.assertEqual(self.word(f"<w:p>{body}</w:p>"), ["Đạt \u2611 5 bộ"])

    def test_word_deleted_marks_do_not_split_a_code(self):
        gone = "<w:del><w:r><w:tab/><w:delText>x</w:delText></w:r></w:del>"
        added = "<w:ins><w:r><w:t>00</w:t></w:r></w:ins>"
        self.assertEqual(self.word(f"<w:p><w:r><w:t>DN2</w:t></w:r>{gone}{added}</w:p>"), ["DN200"])

    def test_word_aligned_tabs_and_font_symbols_keep_numbers_apart(self):
        for between, expected in (
            ('<w:ptab w:relativeTo="margin" w:alignment="right" w:leader="none"/>', "5 2"),
            ('<w:sym w:font="Symbol" w:char="F0B1"/>', "5\ufffd2"),
        ):
            with self.subTest(between=between):
                run = f"<w:p><w:r><w:t>5</w:t>{between}<w:t>2</w:t></w:r></w:p>"
                self.assertEqual(self.word(run), [expected])

    def test_word_text_box_is_its_own_paragraph(self):
        box = "<w:pict><w:txbxContent><w:p><w:r><w:t>50</w:t></w:r></w:p></w:txbxContent></w:pict>"
        self.assertEqual(self.word(f"<w:p><w:r><w:t>DN20</w:t>{box}</w:r></w:p>"), ["DN20", "50"])

    def test_word_moved_text_is_read_only_where_it_now_is(self):
        moved = "<w:moveFrom><w:r><w:t>50</w:t></w:r></w:moveFrom>"
        body = f"<w:p><w:r><w:t>DN2</w:t></w:r>{moved}<w:r><w:t>00</w:t></w:r></w:p>"
        self.assertEqual(self.word(body), ["DN200"])

    def test_word_text_box_saved_two_ways_is_read_once(self):
        box = "<w:txbxContent><w:p><w:r><w:t>DN50 20 m</w:t></w:r></w:p></w:txbxContent>"
        either = (
            '<mc:AlternateContent xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006">'
            f'<mc:Choice Requires="wps"><w:drawing>{box}</w:drawing></mc:Choice>'
            f"<mc:Fallback><w:pict>{box}</w:pict></mc:Fallback></mc:AlternateContent>"
        )
        self.assertEqual(self.word(f"<w:p><w:r><w:t>Ong</w:t>{either}</w:r></w:p>"), ["Ong", "DN50 20 m"])

    def test_word_text_box_with_a_picture_only_fallback_keeps_its_text(self):
        box = "<w:txbxContent><w:p><w:r><w:t>DN150 L=30 m</w:t></w:r></w:p></w:txbxContent>"
        either = (
            '<mc:AlternateContent xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006">'
            f'<mc:Choice Requires="wps"><w:drawing>{box}</w:drawing></mc:Choice>'
            "<mc:Fallback><w:pict><w:binData/><w:t> </w:t></w:pict></mc:Fallback></mc:AlternateContent>"
        )
        self.assertEqual(self.word(f"<w:p><w:r><w:t>Ong</w:t>{either}</w:r></w:p>"), ["Ong", "DN150 L=30 m"])

    def test_powerpoint_orders_slide_parts_numerically(self):
        def slide(value):
            return f'<a:p xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><a:t>{value}</a:t></a:p>'

        data = archive({"ppt/slides/slide10.xml": slide("ten"), "ppt/slides/slide2.xml": slide("two")})
        original = zipfile.ZipFile
        with patch.object(module.zipfile, "ZipFile", side_effect=lambda _: original(data)):
            rows, more = extract(Path("source.pptx"), 1)
        self.assertEqual(rows[0]["text"], "two")
        self.assertTrue(more)

    def test_slide_after_limit_is_never_parsed(self):
        data = archive({"ppt/slides/slide1.xml": "<p/>", "ppt/slides/slide2.xml": "<invalid>"})
        original = zipfile.ZipFile
        with patch.object(module.zipfile, "ZipFile", side_effect=lambda _: original(data)):
            rows, more = extract(Path("source.pptx"), 1)
        self.assertTrue(more)
        self.assertEqual(len(rows), 1)

    def test_word_rejects_dtd(self):
        data = archive({"word/document.xml": b'<!DOCTYPE x [<!ENTITY x "value">]><x>&x;</x>'})
        original = zipfile.ZipFile
        with patch.object(module.zipfile, "ZipFile", side_effect=lambda _: original(data)):
            with self.assertRaises(ValueError):
                extract(Path("source.docx"), 1)


class WorkbookTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.path = Path(folder.name).resolve() / "x-workspaces" / "Office" / "bang.xlsx"
        self.path.parent.mkdir(parents=True)

    def save(self, *styled):
        book = Workbook()
        book.active["A1"], book.active["B2"] = "Mã", 5
        for cell in styled:
            book.active[cell].font = Font(bold=True)
        book.save(self.path)
        book.close()

    def run_tool(self, *args, source=None):
        return subprocess.run(  # noqa: S603 - script của repo, tệp giả trong thư mục tạm
            [
                sys.executable,
                "-X",
                "utf8",
                "-c",
                "import runpy,sys,json,uuid; from pathlib import Path; from xmcp import xdata; "
                "sys.argv.pop(0); root=Path(sys.argv.pop(1)); cfg=root.parent/'location.json'; "
                "cfg.write_text(json.dumps(dict(Path=str(root),Identity=xdata.identity(root),"
                "Generation=1,Id=str(uuid.UUID(int=1))))); xdata.location_file=lambda:cfg; "
                "from xmcp.memory import Memory; (root/'Projects').mkdir(exist_ok=True); "
                "mem=Memory(root.parent/'home'/'memory',restrict_xdata=True); "
                "mem.register('office',root/'Office'); mem.grant('office','qwen-local','read'); "
                "runpy.run_path(sys.argv[0],run_name='__main__')",
                module.__file__,
                self.path.parents[1],
                source or self.path,
                *args,
            ],
            capture_output=True,
            encoding="utf-8",
            timeout=60,
            env={**os.environ, "XMCP_HOME": str(self.path.parents[2] / "home")},
        )

    def test_cli_refuses_external_and_hardlinked_files(self):
        self.save()
        outside = self.path.parents[2] / "outside.xlsx"
        self.path.rename(outside)
        self.path.hardlink_to(outside)
        for path in (self.path, outside):
            done = self.run_tool(source=path)
            self.assertEqual((done.returncode, done.stdout), (1, ""))
            self.assertNotIn("Traceback", done.stderr)

    def test_a_stray_format_in_the_last_corner_does_not_stall(self):
        self.save("XFD1048576")
        done = self.run_tool()
        self.assertEqual(done.returncode, 0, done.stderr)
        found = json.loads(done.stdout)
        self.assertEqual([item["cell"] for item in found["items"]], ["A1", "B2"])
        self.assertFalse(found["truncated"])

    def test_too_many_blank_cells_stop_and_say_so(self):
        self.save("ZZ1", "ZZ2")
        with patch.object(module, "MOST_CELLS", 1000):
            rows, more = extract(self.path, 10)
        self.assertEqual([row["cell"] for row in rows], ["A1"])
        self.assertTrue(more)

    def test_a_far_row_number_counts_the_blank_rows(self):
        self.save()
        sheet = "xl/worksheets/sheet1.xml"
        with zipfile.ZipFile(self.path) as made:
            parts = {part: made.read(part) for part in made.namelist()}
        parts[sheet] = parts[sheet].replace(b'r="2"', b'r="5000"').replace(b'"B2"', b'"B5000"')
        self.path.write_bytes(archive(parts).getvalue())
        self.assertEqual([row["cell"] for row in extract(self.path, 10)[0]], ["A1", "B5000"])
        with patch.object(module, "MOST_ROWS", 1000):
            rows, more = extract(self.path, 10)
        self.assertEqual([row["cell"] for row in rows], ["A1"])
        self.assertTrue(more)

    def test_a_formatted_last_row_does_not_cost_the_later_sheets(self):
        book = Workbook()
        book.active["A1"] = "T1"
        book.active.row_dimensions[1048576].height = 20
        for number in range(2, 7):
            sheet = book.create_sheet(f"T{number}")
            sheet["A1"] = f"T{number}"
            sheet.row_dimensions[1048576].height = 20
        book.save(self.path)
        book.close()
        rows, more = extract(self.path, 100)
        self.assertEqual([row["value"] for row in rows], [f"T{n}" for n in range(1, 7)])
        self.assertFalse(more)

    def test_a_part_that_unpacks_too_large_is_refused(self):
        self.save()
        with patch.object(module, "MOST_PART", 100), self.assertRaisesRegex(ValueError, "quá lớn"):
            extract(self.path, 10)

    def test_damaged_or_locked_files_are_a_message_not_a_crash(self):
        with zipfile.ZipFile(self.path, "w") as made:
            made.writestr("a.txt", "x")
        done = self.run_tool()
        self.assertEqual((done.returncode, done.stdout), (1, ""))
        self.assertIn("thiếu phần bắt buộc", done.stderr)
        self.assertNotIn("Traceback", done.stderr)
        self.save()
        data = bytearray(self.path.read_bytes())
        # Bật cờ mã hoá trong cả hai loại tiêu đề của ZIP.
        for mark, at in ((b"PK\x03\x04", 6), (b"PK\x01\x02", 8)):
            start = data.find(mark)
            while start >= 0:
                data[start + at] |= 1
                start = data.find(mark, start + 4)
        self.path.write_bytes(data)
        done = self.run_tool()
        self.assertEqual((done.returncode, done.stdout), (1, ""))
        self.assertIn("mật khẩu", done.stderr)
        self.assertNotIn("Traceback", done.stderr)
        for name in ("xl/worksheets/sheet1.xml", "xl/workbook.xml", "xl/styles.xml"):
            with self.subTest(damaged=name):
                self.save()
                with zipfile.ZipFile(self.path) as made:
                    at = made.getinfo(name).header_offset
                data = bytearray(self.path.read_bytes())
                # Tiêu đề cục bộ dài 30 byte, sau đó là tên và phần phụ rồi mới tới dữ liệu nén.
                at += 30 + sum(int.from_bytes(data[at + n : at + n + 2], "little") for n in (26, 28))
                data[at : at + 12] = b"\xff" * 12
                self.path.write_bytes(data)
                done = self.run_tool()
                self.assertEqual((done.returncode, done.stdout), (1, ""))
                self.assertIn("dữ liệu nén bị hỏng", done.stderr)
                self.assertNotIn("Traceback", done.stderr)

    def test_limit_has_a_range(self):
        self.save()
        for limit in ("0", "-1", str(10**12)):
            with self.subTest(limit=limit):
                done = self.run_tool("--limit", limit)
                self.assertEqual(done.returncode, 2)
                self.assertIn("--limit phải từ 1 đến", done.stderr)


if __name__ == "__main__":
    unittest.main()
