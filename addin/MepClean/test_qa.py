import math
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory

import qa
from context import plan_marks, translated
from dynamic import extract


class Checks(unittest.TestCase):
    def test_nested_bounds_must_have_evidence(self):
        for layer, parents, shift, expected in [
            ("8", {"A"}, 0, []),
            ("8", set(), 0, ["A"]),
            ("M-HVAC", {"A"}, 0, ["A"]),
            ("8", {"A"}, 1, ["A"]),
        ]:

            def snapshot(position, bounds, layer=layer):
                row = dict(
                    handle="A",
                    layer=layer,
                    type="BlockReference",
                    shape=dict(position=position, bounds=bounds),
                )
                return dict(units="mm", items=[row])

            log = []
            self.assertEqual(
                qa.compare(snapshot(0, [1]), snapshot(shift, None), set(), parents, log), expected
            )
            self.assertEqual(len(log), int(not expected))

    def test_missing_geometry(self):
        for value in ([0, 1], {"bounds": []}):
            self.assertFalse(qa.equal(value, None))
            self.assertFalse(qa.equal(None, value))

    def test_support_requires_consistent_geometry(self):
        parts = [
            dict(type=t, min=[i, 0, 0], max=[i, 2, 0])
            for i, t in enumerate(["Circle"] * 2 + ["Polyline"] * 2 + ["Line"] * 6)
        ]
        rows = [
            dict(handle=str(i), layer="0", shape=dict(name="SP", position=[0, 0, 0], supports=p))
            for i, p in enumerate([parts, parts[:-1], [parts[0], *parts]])
        ]
        result = {}
        extract(rows, Path("."), lambda path, header, values: result.update({path.name: values}))
        self.assertEqual([r[6] for r in result["gia-treo.csv"]], [1, None, None])

    def test_plan_marks_require_unique_translated_position(self):
        def note(h, x, y, text, layer="0 TEST KL"):
            return dict(handle=h, layer=layer, shape=dict(position=[x, y, 0], annotation=text))

        rows = [
            note("t1", 0, 10, "MẶT BẰNG ỐNG GIÓ TẦNG 1", "0 GHI CHU KL"),
            note("t2", 100, 10, "MẶT BẰNG ỐNG GIÓ FAD TẦNG 1", "0 GHI CHU KL"),
            note("a", 5, 1, "1"),
            note("b", 105, 1, "1"),
            note("c", 5, 6, "1"),
        ]
        pairs, pending = plan_marks(rows)
        self.assertEqual([p[3:5] for p in pairs], [["a", "b"]])
        self.assertEqual(pending[0][0], "c")
        rows.append(note("d", 105, 1, "1"))
        self.assertEqual(plan_marks(rows)[0], [])
        self.assertEqual(len(plan_marks(rows)[1]), 4)

    def test_repeated_region_requires_distinct_evidence(self):
        rows = []
        for i in range(10):
            for x in [0, 360000]:
                shape = dict(position=[x, i, 0], name=f"B{i}")
                rows.append(dict(handle=f"{i}-{x}", layer="0", type="BlockReference", shape=shape))
        self.assertEqual(list(translated(rows)), [])
        for row in rows[-2:]:
            row["shape"].update(annotation="BOD=FFL+4270", rotation=0)
        self.assertEqual(next(translated(rows))[0], (360000, 0, 0))

    def test_overlap_not_gap(self):
        rows = [
            dict(
                handle=h,
                type="Line",
                layer="P-PIPE-CNTR-1",
                hidden=False,
                shape=dict(points=[[x, 0, 0], [x + 100, 0, 0]], length=100, closed=False),
            )
            for h, x in (("1", 0), ("2", 99.95), ("3", 199.955))
        ]
        with TemporaryDirectory() as folder:
            result = qa.report(dict(units="Millimeters", items=rows), Path(folder), gap=5)
            self.assertEqual(result["priority"], {"OVERLAP": 1})

    def test_scope_and_block(self):
        self.assertEqual(qa.scope("XREF_2F$0$M-HVAC"), "BACKGROUND")
        self.assertEqual(qa.scope("P-PIPE-CNTR-1"), "MEP")
        for name in ("SEAD", "TEAD", "FAD", "PAD", "SAD", "RAD", "EAD", "PAF", "FAF", "EAF"):
            self.assertEqual(qa.scope(f"2F_{name}_DUCTWORK"), "MEP")
        block = dict(name="FCU", position=[1, 2, 3], array=False, attributes=[], transform=[1, 0])
        items = [
            dict(handle=h, type="BlockReference", hidden=False, layer="M-EQPM", shape=block)
            for h in ("1", "2")
        ]
        with TemporaryDirectory() as folder:
            result = qa.report(dict(units="Millimeters", items=items), Path(folder))
            self.assertEqual(result["priority"], {"BLOCK_SAME": 1})
            self.assertEqual(result["inventory"], 2)

    def test_dimension(self):
        s = dict(
            points=[[0, 0, 0], [3, 4, 0]],
            normal=[0, 0, 1],
            rotation=None,
            factor=2,
            measurement=10,
            digits=0,
            round=0,
            text="10",
            format=2,
        )
        self.assertEqual(qa.dimension(s), (5, 10, 0, ["DIM_SCALE", "DIM_OVERRIDE"]))
        s.update(rotation=math.pi / 2, measurement=8)
        self.assertIn("DIM_MISMATCH", qa.dimension(s)[3])
        s.update(text="DN50 <>")
        self.assertEqual(qa.dimension(s)[3], ["DIM_SCALE"])
        s.update(text="8.4")
        self.assertNotIn("DIM_MISMATCH", qa.dimension(s)[3])
        s.update(text="DN50")
        self.assertIn("DIM_TEXT_REVIEW", qa.dimension(s)[3])
        s.update(text="", labels=["12"])
        self.assertIn("DIM_LABEL_MISMATCH", qa.dimension(s)[3])
        s.update(points=None)
        self.assertEqual(qa.dimension(s)[3], ["DIM_UNSUPPORTED"])

    def test_compare(self):
        a = dict(units="Millimeters", items=[dict(handle="1", points=[1, 2]), dict(handle="2")])
        b = dict(units="Millimeters", items=[dict(handle="1", points=[1, 3])])
        self.assertEqual(qa.compare(a, b, {"2"}), ["1"])
        with self.assertRaises(ValueError):
            qa.compare(a, b, set())

    def test_overlap_and_gap(self):
        def row(i, x, end, z=0, layer="M", arc=0):
            return dict(
                handle=str(i),
                type="Polyline",
                hidden=False,
                layer=layer,
                shape=dict(
                    points=[[x, 0, z], [end, 0, z]], length=abs(end - x), bulges=[arc, 0], closed=False
                ),
            )

        items = [
            row(1, 0, 100),
            row(2, 100, 0),
            row(3, 90, 120),
            row(4, 122, 150),
            row(5, 0, 100, z=20),
            row(6, 0, 100, layer="E"),
            row(7, 20, 60, arc=1),
        ]
        with TemporaryDirectory() as folder:
            result = qa.report(dict(units="Millimeters", items=items), Path(folder), gap=3)
            self.assertEqual(result["issues"], {"DUP_SEGMENT": 1, "OVERLAP": 1, "GAP": 1})


if __name__ == "__main__":
    unittest.main()
