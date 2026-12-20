"""Inventory of dynamic references and leaders. Never interpret an insertion as one hanger."""

from collections import Counter


def extract(items, output, write):
    props, leaders, supports = [], [], []
    for item in items:
        s = item["shape"] or {}
        base = [item["handle"], item["layer"]]
        for param in s.get("parameters", []):
            props.append([*base, s["name"], param["name"], param["value"], param["visible"], *s["position"]])
        if "tips" in s:
            for tip in s["tips"] or [[None] * 3]:
                leaders.append([*base, s["annotation"], *s["position"], *tip])
        parts = s.get("supports")
        if parts:
            counts = Counter(p["type"] for p in parts)
            n = counts["Circle"] // 2
            ok = n and counts == Counter(Circle=2 * n, Polyline=2 * n, Line=6 * n)
            coords = [
                tuple(round((u + v) / 2, 3) for u, v in zip(p["min"], p["max"], strict=True))
                for p in parts
                if p["type"] == "Circle"
            ]
            supports.append(
                [
                    *base,
                    s["name"],
                    len(parts),
                    len(coords),
                    len(set(coords)),
                    n if ok and len(set(coords)) == len(coords) else None,
                    *s["position"],
                ]
            )
    write(
        output / "block-dong.csv",
        ["Handle", "Layer", "Block", "Parameter", "Value", "Visible", "X", "Y", "Z"],
        props,
    )
    write(output / "mui-ten.csv", ["Handle", "Layer", "Text", "X", "Y", "Z", "TipX", "TipY", "TipZ"], leaders)
    write(
        output / "gia-treo.csv",
        ["Handle", "Layer", "Block", "Parts", "Circles", "Distinct", "PossiblePairs", "X", "Y", "Z"],
        supports,
    )
