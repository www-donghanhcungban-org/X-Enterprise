"""Flag copied regions and detail titles. No automatic assignment or subtraction."""

import math
import re
from collections import defaultdict
from itertools import combinations


def translated(items):
    # Vote with uncommon anchors. A repeated module alone is insufficient evidence.
    buckets = defaultdict(list)
    for row in items:
        s = row["shape"]
        if not s:
            continue
        if "annotation" in s and len(s["annotation"].strip()) >= 5:
            label = ("text", s["annotation"].strip(), round(s["rotation"], 6))
        elif "name" in s:
            label = ("block", s["name"])
        elif row["type"] == "Line" and s["length"] > 0:
            a, b = sorted(s["points"])
            label = ("line", tuple(round(y - x, 4) for x, y in zip(a, b, strict=True)))
        else:
            continue
        key = (row["layer"], label)
        position = s.get("position") or min(s["points"])
        buckets[key].append((position, row["handle"]))
    votes = defaultdict(list)
    for key, entries in buckets.items():
        if 2 <= len(entries) <= 10:
            for (a, h), (b, peer) in combinations(sorted(entries), 2):
                delta = tuple(round(y - x, 4) for x, y in zip(a, b, strict=True))
                if any(delta):
                    votes[delta].append((key, a, h, peer))
    for delta, matches in sorted(votes.items(), key=lambda kv: -len(kv[1])):
        kinds = {k[1][0] for k, *_ in matches}
        if len(kinds) < 2 or len({k for k, *_ in matches}) < 10:
            continue
        yield delta, matches


def plan_marks(items):
    """Project convention: section titles at upper left, one master per floor."""
    titles, marks = [], []
    for row in items:
        shape = row["shape"] or {}
        text = shape.get("annotation", "").strip().upper()
        if row["layer"].upper() == "0 TEST KL" and text:
            marks.append((row["handle"], text, shape["position"]))
        match = re.match(r"^MẶT BẰNG ỐNG GIÓ\s+(?:(.+?)\s+)?TẦNG\s+(\d+)\b", text)
        if match and row["layer"].upper() == "0 GHI CHU KL":
            titles.append((match[2], match[1] or "", shape["position"], row["handle"]))
    index = defaultdict(list)
    for h, text, p in marks:
        index[text, *[round(v, 2) for v in p]].append(h)
    pairs = defaultdict(list)
    for floor, system, origin, title in titles:
        if system:
            continue
        for level, name, target, other in titles:
            if level != floor or not name:
                continue
            offset = [v - u for u, v in zip(origin, target, strict=True)]
            if offset[0] <= 0 or abs(offset[1]) > 0.01 or abs(offset[2]) > 0.01:
                continue
            for h, number, p in marks:
                if not number.isdigit() or p[1] > origin[1] or p[0] < origin[0] or p[0] >= target[0]:
                    continue
                # Same floor and same plan column. Do not join by ordinal alone.
                if any(p[1] <= q[1] < origin[1] for _, _, q, _ in titles):
                    continue
                if any(origin[0] < q[0] <= p[0] for f, _, q, _ in titles if f == floor):
                    continue
                key = (number, *(round(x + d, 2) for x, d in zip(p, offset, strict=True)))
                for peer in index.get(key, ()):
                    pair = [floor, name, number, h, peer, title, other, offset[0], *p]
                    pairs[h].append(pair)
                    pairs[peer].append(pair)
    matched, unresolved = [], []
    for h, text, p in marks:
        choices = pairs[h]
        if len(choices) != 1 or any(len(pairs[k]) != 1 for k in choices[0][3:5]):
            unresolved.append([h, text, *p, len(choices)])
        elif choices[0][3] == h:
            matched.append(choices[0])
    return matched, unresolved


def context(items, centers, output, write):
    matched, unresolved = plan_marks(items)
    write(
        output / "doi-chieu-so.csv",
        ["Floor", "System", "Mark", "Master", "Copy", "MasterTitle", "SystemTitle", "DX", "X", "Y", "Z"],
        matched,
    )
    write(output / "so-can-ra.csv", ["Handle", "Mark", "X", "Y", "Z", "Candidates"], unresolved)
    regions = []
    examples = []
    for i, (delta, matches) in enumerate(translated(items), 1):
        xs, ys = zip(*[(p[0], p[1]) for _, p, *_ in matches], strict=True)
        regions.append([i, *delta, len(matches), min(xs), min(ys), max(xs), max(ys)])
        for (layer, label), _, h, peer in matches:
            examples.append([i, h, peer, layer, label[0]])
    write(
        output / "vung-lap.csv", ["Group", "DX", "DY", "DZ", "Pairs", "Xmin", "Ymin", "Xmax", "Ymax"], regions
    )
    write(output / "cap-lap.csv", ["Group", "Handle", "Peer", "Layer", "Kind"], examples)
    titles = [
        (row["handle"], row["shape"])
        for row in items
        if row["shape"]
        and re.search(r"CHI TIẾT|DETAIL\b|MẶT CẮT|SECTION\b", row["shape"].get("annotation", ""), re.I)
    ]
    nearby = []
    if titles:
        for h, layer, _, _, _, x, y, z, *_ in centers:
            distance, title, text = min(
                (math.dist((x, y, z), s["position"]), key, s["annotation"]) for key, s in titles
            )
            nearby.append([h, layer, title, distance, text])
    write(
        output / "gan-chi-tiet.csv",
        ["Handle", "Layer", "TitleHandle", "Distance", "Title"],
        sorted(nearby, key=lambda r: r[3]),
    )
    return len(regions), len(matched), len(unresolved)
