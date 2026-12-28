"""Bộ chuẩn lập độc lập theo M1–M4."""

import json
import unittest

from mep_compare import compare
from mep_sample import sample
from openpyxl import load_workbook


class CompareTest(unittest.TestCase):
    def test_m1(self):
        with sample() as paths:
            rows = compare(*paths)
        self.assertEqual(
            [(r["status"], r["handle"], r["line"]) for r in rows],
            [("matched", "H1", 5), ("order_only", None, 6), ("cad_only", "H2", None)],
        )

    def test_m2_order_independent_candidates(self):
        with sample() as (cad, order):
            data = json.loads(cad.read_bytes())
            data["parts"].insert(0, dict(data["parts"][0], handle="H3"))
            cad.write_text(json.dumps(data))
            rows = compare(cad, order)
            self.assertEqual(rows[0]["status"], "review")
            self.assertEqual(rows[0]["candidates"], [("H1", 1), ("H3", 1)])
            self.assertIsNone(rows[0]["handle"])
            self.assertCountEqual([r["handle"] for r in rows if r["handle"]], ["H1", "H2", "H3"])
            self.assertEqual(sum(r["status"] == "cad_only" for r in rows), 1)

    def test_two_order_units_never_claim_one_handle(self):
        with sample() as (cad, order):
            book = load_workbook(order)
            book.active["E5"] = 2
            book.save(order)
            book.close()
            rows = compare(cad, order)
            self.assertEqual([(r["unit"], r["status"]) for r in rows[:2]], [(1, "review"), (2, "review")])
            self.assertFalse(any(r["status"] == "matched" for r in rows))

    def test_m3_section_tolerance_and_scope(self):
        for cell, value, result in (
            ("B5", 201, "order_only"),
            ("C5", 1005, "matched"),
            ("C5", 1006, "order_only"),
            ("D5", "RAD", None),
            ("B5", None, None),
        ):
            with self.subTest(value=value), sample() as (cad, order):
                book = load_workbook(order)
                book.active[cell] = value
                book.save(order)
                book.close()
                if result:
                    self.assertEqual(compare(cad, order)[0]["status"], result)
                else:
                    with self.assertRaisesRegex(ValueError, cell):
                        compare(cad, order)
