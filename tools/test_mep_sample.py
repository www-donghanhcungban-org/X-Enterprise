"""Đáp án M1 lập trực tiếp từ hợp đồng thử, độc lập với thuật toán ghép."""

import hashlib
import json
import unittest

from mep_sample import read_sample, sample
from openpyxl import load_workbook

EXPECTED = (("H1", 5), (None, 6), ("H2", None))


class SampleTest(unittest.TestCase):
    def test_m1_sources_and_balance(self):
        with sample() as (cad, order):
            data = json.loads(cad.read_bytes())
            self.assertEqual(data["version"], 1)
            self.assertEqual(data["scope"], ["DEMO", "F1", "FAD", "mm"])
            self.assertEqual(data["tolerance"], 5)
            parts = data["parts"]
            self.assertEqual(
                [(p["handle"], p["width"], p["height"], p["length"]) for p in parts],
                [("H1", 400, 200, 1000), ("H2", 400, 200, 1200)],
            )
            book = load_workbook(order, read_only=True, data_only=False)
            try:
                self.assertEqual(book.sheetnames, ["DonHang"])
                rows = list(book["DonHang"].values)
                self.assertEqual(rows[0][:4], ("DEMO", "F1", "FAD", "mm"))
                self.assertEqual(rows[4:], [(400, 200, 1000, "FAD", 1), (400, 200, 1500, "FAD", 1)])
            finally:
                book.close()
            self.assertCountEqual([h for h, _ in EXPECTED if h], [p["handle"] for p in parts])
            self.assertCountEqual(
                [line for _, line in EXPECTED if line],
                [i for i, row in enumerate(rows[4:], 5) for _ in range(row[4])],
            )
            self.assertEqual(len(EXPECTED), 3)
            for path in (cad, order):
                self.assertEqual(
                    path.with_suffix(".sha256").read_text().strip(),
                    hashlib.sha256(path.read_bytes()).hexdigest(),
                )
        self.assertFalse(cad.exists() or order.exists())

    def test_parallel_samples_are_isolated(self):
        with sample() as first, sample() as second:
            self.assertNotEqual(first[0].parent, second[0].parent)
            first[0].unlink()
            self.assertTrue(second[0].is_file())


class ReadSampleTest(unittest.TestCase):
    def test_valid_sources_keep_positions(self):
        with sample() as (cad, order):
            parts, rows = read_sample(cad, order)
            self.assertEqual([p["handle"] for p in parts], ["H1", "H2"])
            self.assertEqual([r["line"] for r in rows], [5, 6])
            self.assertTrue(all(r["height"] == 200 for r in rows))

    def test_invalid_cells_have_specific_reasons_and_coordinates(self):
        for addr, value, reason in (
            ("B5", None, "trống"),
            ("B5", 0, "bằng 0"),
            ("B5", "=100+100", "công thức"),
            ("E6", True, "số nguyên"),
            ("D5", "RAD", "phạm vi"),
            ("D1", None, "trống"),
            ("B1", "F2", "phạm vi"),
            ("D1", "cm", "phạm vi"),
            ("A4", "Length", "tiêu đề"),
        ):
            with self.subTest(addr=addr, value=value), sample() as (cad, order):
                book = load_workbook(order)
                book.active[addr] = value
                book.save(order)
                book.close()
                with self.assertRaisesRegex(ValueError, f"{addr}.*{reason}"):
                    read_sample(cad, order)

    def test_ambiguous_sheet_requires_explicit_choice(self):
        with sample() as (cad, order):
            book = load_workbook(order)
            book.copy_worksheet(book.active)
            book.save(order)
            book.close()
            with self.assertRaisesRegex(ValueError, "sheet"):
                read_sample(cad, order)
            with self.assertRaisesRegex(ValueError, "sheet"):
                read_sample(cad, order, sheet="Unknown")
            self.assertEqual(len(read_sample(cad, order, sheet="DonHang")[1]), 2)

    def test_reject_bad_geometry_scope_and_duplicate_ids(self):
        with sample() as (cad, order):
            initial = cad.read_bytes()
            for key, value in (
                ("height", None),
                ("length", 0),
                ("width", True),
                ("group", "RAD"),
                ("handle", "H2"),
            ):
                data = json.loads(initial)
                data["parts"][0][key] = value
                cad.write_text(json.dumps(data), encoding="utf-8")
                with self.subTest(key=key), self.assertRaises(ValueError):
                    read_sample(cad, order)
            data = json.loads(initial)
            data["scope"][1] = "F2"
            cad.write_text(json.dumps(data), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "phạm vi"):
                read_sample(cad, order)
