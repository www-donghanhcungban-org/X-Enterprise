"""Synthetic geometry, order adapters and one-to-one matching, no AutoCAD or network."""

import json
import tempfile
import unittest
from pathlib import Path

import mep_audit as audit
import mep_geometry as geo
import mep_orders as orders


def entity(handle, typ, layer="0", **shape):
    return dict(handle=handle, type=typ, layer=layer, hidden=False, shape=shape)


def path(handle, pts, layer="0"):
    return entity(
        handle, "Polyline", layer, closed=True, points=[[x, y, 0] for x, y in pts], bulges=[0] * len(pts)
    )


def frame(handle="F", offset=0):
    return path(handle, [(offset, 0), (offset + 10000, 0), (offset + 10000, 6000), (offset, 6000)])


def duct():
    edges = [[(x, 500, 0), (x, 700, 0)] for x in (2800, 1000)]
    edges.extend([[(1000, y, 0), (2800, y, 0)] for y in (500, 700)])
    edges.extend([[(x, 470, 0), (x, 730, 0)] for x in (1000, 1700, 2800)])
    pars = [dict(name=k, value=v, visible=True) for k, v in [("Distance1", 200), ("Distance2", 1800)]]
    return entity(
        "D",
        "BlockReference",
        "M-FAD",
        position=[1000, 500, 0],
        name="duct-TDC-keo",
        array=False,
        edges=edges,
        parameters=pars,
    )


class Geometry(unittest.TestCase):
    def test_custom_region_and_properties(self):
        spec = dict(
            polygon=[[0, 0], [3500, 0], [3200, 1500], [0, 1500]],
            layers={"SUPPLY": "SAD"},
            ducts={"Vendor A": ["Distance1", "Distance2"]},
        )
        audit.configuration(spec)
        r = duct()
        r["layer"] = "SUPPLY"
        r["shape"]["name"] = "Vendor A"
        measured = audit.collect([r], spec)["parts"]
        self.assertEqual((measured[0]["frame"], measured[0]["group"]), ("XY", "SAD"))
        with self.assertRaises(ValueError):
            audit.configuration({"polygon": [[0, 0], [1, 1], [1, 0], [0, 1]]})
        with self.assertRaises(ValueError):
            audit.configuration({"ducts": {"Vendor": ["L", "L"]}})

    def test_frames_title_and_copy(self):
        items = [frame(), frame("G", 12000), frame("K", 24000)]
        items[-1]["layer"] = "0 KEY PLAN"
        for i, system in enumerate(("", "FAD")):
            items.append(
                entity(
                    str(i),
                    "MText",
                    position=[200 + i * 12000, 6100, 0],
                    annotation=f"MẶT BẰNG ỐNG GIÓ {system} TẦNG 2",
                )
            )
        zones = geo.frames(items)
        self.assertEqual([v["role"] for v in zones.values()], ["Tổng", "Hệ"])
        self.assertEqual(geo.region(zones, [14000, 2000]), "G")
        self.assertEqual(geo.region(zones, [27000, 2000]), "")
        self.assertEqual(geo.region({"F": zones["F"], "H": zones["F"]}, [500, 500]), "")

    def test_every_system_is_known_everywhere(self):
        for name in geo.SYSTEMS.split("|"):
            with self.subTest(name):
                title = entity(
                    "T", "MText", position=[200, 6100, 0], annotation=f"MẶT BẰNG ỐNG GIÓ {name} TẦNG 2"
                )
                (zone,) = geo.frames([frame(), title]).values()
                self.assertEqual((zone["role"], zone["system"]), ("Hệ", name))
                self.assertEqual(geo.system(f"M-{name}"), name)

    def test_fan_labels_are_not_duct_sizes(self):
        def tags(label):
            items = [frame(), dict(duct(), layer="M-EAF")]
            items.append(
                entity("T", "MLeader", annotation=label, position=[1100, 900, 0], tips=[[1500, 600, 0]])
            )
            return len(audit.collect(items, {})["tags"])

        for label in ("EAF-1 x 5.5kW", "EAF-01 x 2 SETS", "EAF-2x50%", "EAF-1 x 12000CMH", "EAF-01"):
            self.assertEqual(tags(label), 0, label)
        for name in geo.SYSTEMS.split("|"):
            self.assertEqual(tags(f"{name}-1200x600"), 1, name)

    def test_edges_and_conflict(self):
        r = duct()
        data = audit.collect([frame(), r], {})
        self.assertEqual([x["length"] for x in data["parts"]], [700, 1100])
        self.assertEqual(data["parts"][0]["q"], (1700, 600, 0))
        r["shape"]["parameters"][1]["value"] = 2300
        self.assertFalse(audit.collect([frame(), r], {})["parts"])
        self.assertIsNone(geo.measure(r["shape"]["edges"][:2], 200, 1800, True))
        self.assertIsNone(geo.measure([], 0, 0, False))

    def test_overlap_and_arrow(self):
        r = duct()
        items = [frame(), r, dict(r, handle="E")]
        self.assertEqual(audit.collect(items, {})["collisions"], [["D", "E", 1800]])
        items.pop()
        for i, (a, b) in enumerate(
            [
                ((1100, 600), (1600, 600)),
                ((1100, 600), (1200, 580)),
                ((1100, 600), (1200, 620)),
                ((1200, 580), (1200, 620)),
            ]
        ):
            items.append(entity(str(i), "Line", "MTEXT", points=[[*a, 0], [*b, 0]]))
        items.append(entity("T", "MText", annotation="FAD-350x200", position=[1600, 602, 0]))
        result = audit.collect(items, {})
        self.assertIn("Khác rộng", result["parts"][0]["flags"])
        self.assertEqual(result["tags"][0][7], "D")

    def test_elbow_and_transition(self):
        e = path("X", [(0, 0), (0, 100), (500, 100), (500, 0), (350, -150), (0, 200)])
        self.assertIsNone(geo.bend(e["shape"]))
        shape = path(
            "Y", [(0, 0), (0, 600), (50, 600), (85, 565), (85, 515), (685, 515), (685, 865), (435, 1115)]
        )["shape"]
        shape["bulges"][0] = 1
        self.assertIsNone(geo.bend(shape))
        # Vertical inlet, two mitres, horizontal outlet.
        pts = [(0, 0), (600, 0), (600, 50), (650, 100), (700, 100), (700, 700), (350, 700), (0, 350)]
        self.assertEqual(geo.bend(path("Z", pts)["shape"]), (600, 90))
        s = dict(
            edges=[[(x, -w / 2, 0), (x, w / 2, 0)] for x, w in [(0, 300), (0, 380), (400, 500), (400, 580)]]
        )
        self.assertEqual(geo.transition(s), [300, 500, 400, 0])
        s["edges"].pop()
        self.assertIsNone(geo.transition(s))

    def test_support_and_limits(self):
        parts = [
            dict(type=t, min=[x - 1, -1, 0], max=[x + 1, 1, 0])
            for t in ("Circle", "Polyline")
            for x in (0, 250)
        ]
        s = dict(
            supports=parts + [dict(type="Line")] * 6,
            parameters=[dict(name="Distance1", value=200, visible=True)],
        )
        self.assertEqual(len(geo.hanger(s)), 1)
        s["supports"].pop()
        self.assertEqual(geo.hanger(s), [])
        rate = dict(item="A", basis="pairs", unit="bộ", factor=2, source="Chi tiết A")
        self.assertEqual(audit.materials({"pairs": 3}, [rate])[0][5], 6)
        for change in [dict(source=""), dict(factor=-1), dict(factor=True), dict(basis="unknown")]:
            with self.assertRaises(ValueError):
                audit.materials({"pairs": 3}, [rate | change])


class Orders(unittest.TestCase):
    def test_headers(self):
        cols, rows = orders.table(
            [
                ["Mã BOQ", "Mô tả", "Khối lượng hạn mức", "Khối lượng đặt hàng"],
                ["ABC", "Ống thẳng 400×300 L1400(L800+L600)", 12, 3],
            ],
            {"systems": {"ABC": "FAD"}},
        )
        self.assertEqual(cols["qty"], 3)
        self.assertEqual((rows[0]["qty"], rows[0]["length"]), (3, 1400))
        with self.assertRaises(ValueError):
            orders.header(["Description", "SL", "QTY"], {})
        with self.assertRaises(ValueError):
            orders.table([["Description", "Qty"]], {"scope": "A"})
        self.assertIsNone(orders.table([["Description", "Cost"]], {}))

    def test_csv_and_scope(self):
        with tempfile.TemporaryDirectory() as tmp:
            file = Path(tmp) / "order.csv"
            file.write_text(
                "Width;Height;L;System;Amount;Zone\n800;300;600;FAD;2;A\n800;300;600;FAD;3;B\n800;300;600;FAD;0;A\n",
                encoding="utf8",
            )
            _, _, rows = orders.load_order(file, {"columns": {"qty": "Amount"}, "scope": "A"})
            self.assertEqual([r["issue"] for r in rows], ["", "Ngoài phạm vi", "Kiểm SL hoặc công thức"])
            self.assertEqual(len(orders.match(rows, [], 5)[0]), 2)

    def test_thousands_dot_is_never_guessed(self):
        head = ["Width", "Height", "L", "System", "Qty"]
        for row in (["800", "300", "1.110", "FAD", "2"], ["800", "300", "600", "FAD", "1.000"]):
            _, rows = orders.table([head, row], {})
            self.assertEqual([r["issue"] for r in rows], ["Kiểm dấu chấm trong số"])
            self.assertEqual(orders.match(rows, [], 5)[0], [])
        # Ô số thật của Excel và số lẻ viết rõ thì không nghi ngờ.
        _, rows = orders.table([head, [800, 300, 1110.0, "FAD", 2], ["800", "300", "610.5", "FAD", "2"]], {})
        self.assertEqual([(r["length"], r["issue"]) for r in rows], [(1110, ""), (610.5, "")])

    def test_unreadable_size_is_flagged_not_dropped(self):
        _, rows = orders.table([["W", "H", "L", "System", "Qty"], ["800", "300", "1,110", "FAD", "2"]], {})
        self.assertEqual([(r["kind"], r["issue"]) for r in rows], [("Thân", "Thiếu kích thước")])

    def test_rows_that_are_not_goods_are_skipped(self):
        head = ["W", "H", "L", "System", "Qty"]
        for row in (
            ["(mm)", "(mm)", "(mm)", None, None],
            [0, 0, 0, None, 0],
            ["-", " ", "", None, None],
            ["TẦNG 2 - FAD", None, None, None, None],
            ["TỔNG", None, None, None, 120],
        ):
            self.assertEqual(orders.table([head, row], {})[1], [], row)
        # Có số lượng, hoặc có số mà đọc không ra, thì phải hiện để người kiểm.
        for row in (
            ["800", "300", "1,110", "FAD", None],
            ["#REF!", None, None, "FAD", None],
            ["A", "B", "C", "FAD", 2],
        ):
            (r,) = orders.table([head, row], {})[1]
            self.assertTrue(r["issue"], row)

    def test_wrong_reading_of_numbers_is_flagged(self):
        head = ["Code", "Description", "W", "H", "L", "System", "Qty"]

        def issue(*row):
            return orders.table([head, list(row)], {})[1][0]["issue"]

        for text in ("Co 90 1.200x300", "Co 90 300x1,200", "Côn 800x300/600x300 L1.110"):
            self.assertEqual(issue("", text, None, None, None, "FAD", 2), "Kiểm dấu chấm trong số", text)
        self.assertEqual(issue("", "", 0.8, 0.3, 1.11, "FAD", 2), "Kiểm đơn vị kích thước")
        self.assertEqual(issue("CO90-01", "", 400, 300, None, "FAD", 2), "Thiếu mô tả")
        # Cách đọc hàng nghìn ra 800 m thì chắc chắn là số lẻ; co không dùng cột dài.
        self.assertEqual(issue("", "", "800.000", "300.000", "600.000", "FAD", 2), "")
        self.assertEqual(issue("", "Co 90 800x300", None, None, "1.110", "FAD", 2), "")

    def test_minimum_residual(self):
        rows = [dict(kind="Thân", issue="", qty=2, group="FAD", width=200, length=800, line=10)]
        parts = [
            dict(group="FAD", width=200, length=800 + eps, handle="A", idx=i)
            for i, eps in [(1, 1e-10), (2, 0)]
        ]
        links, _ = orders.match(rows, parts, 5)
        self.assertEqual([x[7] for x in links], [1, 2])
        left = [(100, 1), (104, 2)]
        right = [(97, "A"), (101, "B")]
        self.assertEqual(orders.align(left, right, 3), dict(zip(left, right, strict=True)))
        self.assertEqual(orders.align(left, right[1:], 5), {left[0]: right[1]})
        self.assertEqual(orders.align(left, [], 5), {})
        self.assertEqual(orders.align(left, [(110, 1)], 5), {})

    def test_fitting_not_shared(self):
        _, rows = orders.table([["Description", "System", "Qty"], ["Co 90 300x200 R100", "FAD", 2]], {})
        fit = orders.match_fittings(rows, [("FAD", "Co", 300, 300, 90, "A")], 5)
        self.assertEqual(sum(x[-1] == "Cùng hình chiếu" for x in fit), 1)

    def test_end_to_end(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "work").mkdir()
            (root / "work/before.json").write_text(
                json.dumps({"units": "Millimeters", "items": [frame(), duct()]})
            )
            file = root / "x.csv"
            file.write_text("W,H,L,System,Qty\n200,100,700,FAD,2\n", encoding="utf8")
            main, aux = audit.process(root, {}, file)
            for _, headers, rows, _ in main + aux:
                for row in rows:
                    self.assertLessEqual(len(row), len(headers))
            data = json.loads((root / "doi-soat.json").read_text(encoding="utf8"))
            self.assertEqual(data["by_system"][-1][1:4], [2, 1, 1])
            self.assertEqual(data["unmatched_dwg"], 1)
            with self.assertRaises(ValueError):
                audit.process(root, {"frame": "Z"}, file)
            with self.assertRaises(ValueError):
                audit.configuration({"tolerance_mm": float("nan")})


if __name__ == "__main__":
    unittest.main()
