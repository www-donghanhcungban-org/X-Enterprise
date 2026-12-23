"""Kiểm hợp đồng thư mục, không cần AutoCAD."""

import json
import tempfile
import unittest
from pathlib import Path
from zipfile import ZipFile

import project
from project_excel import quantities


class Projects(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name).resolve()
        self.src = self.root / "sample.dwg"
        self.src.write_bytes(b"DWG")
        self.p = project.directory(self.root, "P01")
        project.init(self.p, [self.src])

    def test_paths(self):
        for name in ("..", "A/B", "NUL", "aux", "COM1", "C:", ""):
            with self.assertRaises(ValueError):
                project.directory(self.root, name)
        with self.assertRaises(ValueError):
            project.init(self.p, [])
        with self.assertRaises(ValueError):
            project.init(self.root / "dup", [self.src, self.src])
        with self.assertRaises(ValueError):
            project.start(self.p, "A", "../sample.dwg")

    def test_revision(self):
        f, sources = project.start(self.p, "R01", self.src.name)
        with self.assertRaises(FileExistsError):
            project.start(self.p, "R01", self.src.name)
        with self.assertRaises(ValueError):
            project.check(self.p, "R01")
        report = f / "kiem-tra"
        report.mkdir()
        (report / "kiem-tra.txt").write_text("SHA256 nguồn " + sources[self.src.name], encoding="utf8")
        (report / "tong-quan.json").write_text(json.dumps(dict(model=1, dimensions=0)))
        for name in ["Bảng Khối Lượng - A", "Bảng Khối Lượng Vật Tư Phụ"]:
            with self.assertRaises(ValueError):
                project.validate_books(f)
            with ZipFile(f / "excel" / (name + ".xlsx"), "x") as z:
                z.writestr("xl/workbook.xml", "<workbook/>")
        project.finalize(self.p, f, self.src.name, sources)
        self.src.write_bytes(b"updated")
        project.check(self.p, "R01")
        (f / "ban-ve" / "extra").touch()
        with self.assertRaisesRegex(ValueError, "ban-ve"):
            project.check(self.p, "R01")
        (self.p / "nguon" / self.src.name).write_bytes(b"updated")
        with self.assertRaisesRegex(ValueError, "Nguồn"):
            project.check(self.p, "R01")

    def test_bad_order_stops_before_autocad(self):
        (self.p / "nguon" / "don.csv").write_text("Cost;Name\n1;A\n", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "tiêu đề"):
            project.run(self.p, "R09", self.src.name, 1, False, "Tang 2", None, "don.csv")
        self.assertFalse((self.p / "lan-chay" / "R09").exists())

    def test_notes(self):
        notes = [
            dict(Text="Khối lượng ống tầng 4: 15 đốt, 13,2 m, 26 m² tôn; 4 co", Handle="FF"),
            dict(Text="thiếu dữ liệu"),
        ]
        self.assertEqual(list(quantities(notes)), [("4", 15, 4, 13.2, 26, "FF")])


if __name__ == "__main__":
    unittest.main()
