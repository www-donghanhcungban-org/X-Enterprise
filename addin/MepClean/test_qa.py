import math
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory

import qa


class Checks(unittest.TestCase):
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
