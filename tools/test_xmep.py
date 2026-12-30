import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from openpyxl import Workbook
from xmep import EXPORT, HEADERS, LABEL, ZONE, preview


class Reports(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.file = Path(folder.name) / "demo.xlsx"
        self.book = Workbook()
        self.book.remove(self.book.active)
        self.addCleanup(self.book.close)

    def export(self):
        for name in EXPORT:
            sheet = self.book.create_sheet(name)
            sheet.append(HEADERS[name])
        for name, empty in zip(EXPORT[2:], ("vùng kín", "dim", "chữ"), strict=True):
            self.book[name].append(["", f"(không có {empty})"])

    def read(self):
        self.book.save(self.file)
        return preview(self.file, "mm", "mm")

    def test_export(self):
        self.export()
        block = self.book["Block"]
        block.append([1, "TỔNG", "F1", 6])
        block.append(["", "TỔNG", "", 6])
        self.book["ChieuDai"].append(["", "(không có đường)"])
        data = self.read()
        self.assertTrue(data["review_required"])
        self.assertEqual([r["count"] for r in data["rows"]], [6])
        self.assertFalse(data["segment_matching"])
        with self.assertRaises(ValueError):
            preview(self.file, "cm", "mm")
        for value in (0, True, "=3+3", -1, 1.2):
            block["D2"] = value
            with self.assertRaises(ValueError):
                self.read()

    def test_all_sheets_keep_units_and_positions(self):
        self.export()
        self.book["Block"].append(["", "(không có block)"])
        self.book["ChieuDai"].append([1, "0", 1, 1])
        self.book["ChieuDai"].append(["", "TỔNG", 1, 1])
        for name in EXPORT[2:]:
            self.book[name].delete_rows(2)
        area = self.book["DienTich"]
        area.append([1, "F1", "Hatch", 2, 8.1])
        area.append(["", "TỔNG", "", 2, 8.1])
        dim = self.book["Dim"]
        dim.append([1, "D", "Góc", "30°", 1, 30, "độ"])
        dim.append([2, "D", "Thẳng", "900", 1, 0.9, "m"])
        dim.append([3, "D", "Toạ độ", "A", 1, "", ""])
        dim.append(["", "TỔNG", "", "", 3, 0.9, "m (dim thẳng)"])
        self.book["Chu"].append([1, "D21", "L", -2, 0])
        data = self.read()
        self.assertEqual(data["ignored"], [])
        self.assertEqual([r["line"] for r in data["rows"]], [2, 2, 2, 3, 4, 2])
        length, area_row, angle, linear, position, note = data["rows"]
        self.assertEqual(length["metres"], 1)
        self.assertEqual(area_row["square_metres"], 8.1)
        self.assertEqual((angle["unit"], angle["measurement"]), ("độ", 30))
        self.assertEqual(linear["measurement"], 0.9)
        self.assertIsNone(position["measurement"])
        self.assertEqual((note["text"], note["x"], note["y"]), ("D21", -2, 0))
        for name, cell, bad in (
            ("Dim", "G2", "m"),
            ("Dim", "F5", 30.9),
            ("DienTich", "E3", 8.2),
            ("Chu", "D2", "=1+1"),
            ("Chu", "E2", False),
            ("Dim", "F4", 0),
            ("ChieuDai", "C2", 0),
            ("Block", "B2", "(không có đường)"),
        ):
            with self.subTest(name=name, cell=cell):
                old = self.book[name][cell].value
                self.book[name][cell] = bad
                with self.assertRaisesRegex(ValueError, name):
                    self.read()
                self.book[name][cell] = old

    def test_labels(self):
        sheet = self.book.create_sheet(LABEL)
        sheet.append(["Chiều dài"])
        sheet.append(HEADERS[LABEL])
        sheet.append([1, "Ống", "500x300", 2, 1.1])
        sheet.append(["", "Tổng Ống", "", 2, 1.1])
        sheet.append(["", "TỔNG", "", 2, 1.1])
        self.assertEqual(self.read()["rows"][0]["metres"], 1.1)
        sheet.append([2, "A", "D50", 1, 2])
        with self.assertRaises(ValueError):
            self.read()

    def test_label_total_rounding_depends_on_row_count(self):
        sheet = self.book.create_sheet(LABEL)
        sheet.append(["Chiều dài"])
        sheet.append(HEADERS[LABEL])
        sheet.append([1, "Ống", "D20", 2, 1])
        sheet.append(["", "TỔNG", "", 2, 1.001])
        with self.assertRaisesRegex(ValueError, "Tổng số đo không khớp"):
            self.read()
        sheet["E4"] = 1
        self.assertEqual(self.read()["rows"][0]["metres"], 1)
        sheet["E3"] = 0.333
        sheet.insert_rows(4)
        for column, value in enumerate([2, "Ống", "D25", 1, 0.333], start=1):
            sheet.cell(4, column, value)
        sheet["D5"] = 3
        sheet["E5"] = 0.667
        self.assertEqual(len(self.read()["rows"]), 2)
        sheet["E5"] = 0.668
        with self.assertRaisesRegex(ValueError, "Tổng số đo không khớp"):
            self.read()

    def test_angle_only_requires_zero_linear_total(self):
        self.export()
        self.book["Block"].append(["", "(không có block)"])
        self.book["ChieuDai"].append(["", "(không có đường)"])
        sheet = self.book["Dim"]
        sheet.delete_rows(2)
        sheet.append([1, "D", "Góc", "30°", 1, 30, "độ"])
        sheet.append(["", "TỔNG", "", "", 1, 0, "m (dim thẳng)"])
        self.assertEqual(self.read()["rows"][0]["kind"], "Góc")
        sheet["F3"] = 0.0004
        with self.assertRaisesRegex(ValueError, "Tổng số đo không khớp"):
            self.read()

    def test_zones(self):
        sheet = self.book.create_sheet(ZONE)
        sheet.append(["Vùng"])
        sheet.append(["STT", "Hạng mục", "Đơn vị", "F1", "Ngoài vùng", "Tổng"])
        sheet.append([1, "Block: Van", "cái", 3, "", 3])
        self.assertEqual(self.read()["rows"][0]["zones"], {"F1": 3, "Ngoài vùng": 0})
        sheet["F3"] = 5
        with self.assertRaises(ValueError):
            self.read()

    def test_subtotals_and_formulas(self):
        sheet = self.book.create_sheet(LABEL)
        sheet.append(["Chiều dài"])
        sheet.append(HEADERS[LABEL])
        sheet.append([1, "A", "D20", 2, 1.111])
        sheet.append([2, "A", "D40", 1, 2.222])
        sheet.append(["", "Tổng A", "", 3, 3.334])
        sheet.append([3, "B", "D50", 1, 0.5])
        sheet.append(["", "Tổng B", "", 1, 0.5])
        sheet.append(["", "TỔNG", "", 4, 3.834])
        self.assertEqual(len(self.read()["rows"]), 3)
        for cell, value in (
            ("A1", "=1"),
            ("B5", "Tổng B"),
            ("D5", 2),
            ("E5", 3.5),
            ("D7", "=D6"),
            ("B6", "A"),
            ("C8", "extra"),
            ("D8", True),
        ):
            with self.subTest(cell=cell):
                old = sheet[cell].value
                sheet[cell] = value
                with self.assertRaises(ValueError):
                    self.read()
                sheet[cell] = old
        sheet.delete_rows(5)
        with self.assertRaises(ValueError):
            self.read()

    def test_empty_or_duplicate_zone(self):
        sheet = self.book.create_sheet(ZONE)
        sheet.append(["Vùng"])
        sheet.append(["STT", "Hạng mục", "Đơn vị", "F1", " f1 ", "Ngoài vùng", "Tổng"])
        sheet.append([1, "Dài: A", "m", 1, 0.5, "", 1.5])
        with self.assertRaises(ValueError):
            self.read()
        sheet["E2"] = "F2"
        self.assertEqual(self.read()["rows"][0]["total"], 1.5)
        sheet.delete_rows(3)
        with self.assertRaises(ValueError):
            self.read()

    def test_reject_bad_archive_and_hidden_data(self):
        self.file.write_bytes(b"bad")
        with self.assertRaisesRegex(ValueError, "XLSX"):
            preview(self.file, "mm", "mm")
        with ZipFile(self.file, "w") as z:
            z.writestr("[content_types].xml", b"")
            z.writestr("[Content_Types].xml", b"")
        with self.assertRaisesRegex(ValueError, "trùng"):
            preview(self.file, "mm", "mm")
        self.export()
        self.book["Block"].append(["", "(không có block)"])
        self.book["ChieuDai"].append(["", "(không có đường)"])
        self.book["Chu"].sheet_state = "hidden"
        with self.assertRaisesRegex(ValueError, "Chu"):
            self.read()
