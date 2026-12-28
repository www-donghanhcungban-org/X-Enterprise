"""Bộ chuẩn lập độc lập theo M1–M4."""

import hashlib
import json
import unittest

from mep_compare import compare, preview
from mep_sample import sample
from openpyxl import load_workbook


class CompareTest(unittest.TestCase):
    def test_evidence_matches_the_exact_files_and_locations(self):
        with sample() as (cad, order):
            result = preview(cad, order)
            rows = result.confirm()
            self.assertEqual([r["line"] for r in rows], [5, 6, None])
            self.assertEqual([r["idx"] for r in rows], [1, None, 1])
            self.assertEqual(rows[0]["sheet"], "DonHang")
            self.assertEqual(rows[0]["unit"], 1)
            for row in rows:
                self.assertEqual(row["rule"], "DEMO-FAD-1")
                self.assertEqual(row["scope"], ("DEMO", "F1", "FAD", "mm"))
                self.assertEqual(row["cad_sha256"], hashlib.sha256(cad.read_bytes()).hexdigest())
                self.assertEqual(row["order_sha256"], hashlib.sha256(order.read_bytes()).hexdigest())
                self.assertTrue(row["reason"])

    def test_m4_same_name_same_size_replacement_blocks_confirmation(self):
        for index in (0, 1):
            with self.subTest(index=index), sample() as paths:
                result = preview(*paths)
                path = paths[index]
                original = path.read_bytes()
                path.write_bytes(bytes([original[0] ^ 1]) + original[1:])
                with self.assertRaisesRegex(ValueError, "thay đổi"):
                    result.confirm()
                self.assertEqual(result.rows[0]["handle"], "H1")

    def test_user_edits_cannot_change_preview(self):
        with sample() as paths:
            result = preview(*paths)
            result.rows[0]["handle"] = "changed"
            self.assertEqual(result.confirm()[0]["handle"], "H1")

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
