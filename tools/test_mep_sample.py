"""Đáp án M1 lập trực tiếp từ hợp đồng thử, độc lập với thuật toán ghép."""

import hashlib
import json
import unittest

from openpyxl import load_workbook

from mep_sample import sample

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
