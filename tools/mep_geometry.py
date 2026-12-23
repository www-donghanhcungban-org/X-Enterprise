"""MEP evidence in world coordinates. Coordinates in mm, no inferred scale."""

import math
import re
import unicodedata
from collections import Counter
from itertools import combinations

# Một danh sách duy nhất cho khung, layer và chữ ghi trên ống. Thiếu một hệ ở một nơi thì khung hoặc ống của hệ đó bị loại.
SYSTEMS = "SEAD|TEAD|FAD|PAD|SAD|RAD|EAD|PAF|FAF|EAF"


def norm(text):
    text = unicodedata.normalize("NFKD", str(text).upper().replace("Đ", "D"))
    text = "".join(c for c in text if not unicodedata.combining(c))
    return " ".join(re.findall("[A-Z0-9]+", text))


def xy(p):
    return p[0], p[1]


def mid(a, b):
    return tuple((u + v) / 2 for u, v in zip(a, b, strict=True))


def inside(poly, p):
    x, y = p[:2]
    return (
        sum(
            (a[1] > y) != (b[1] > y) and x < a[0] + (y - a[1]) * (b[0] - a[0]) / (b[1] - a[1])
            for a, b in zip(poly, poly[1:] + poly[:1], strict=True)
        )
        % 2
        == 1
    )


def frames(items):
    titles = []
    boxes = []
    for r in items:
        s = r["shape"] or {}
        if r["hidden"]:
            continue
        text = norm(s.get("annotation", ""))
        if text.startswith(("MAT BANG ", "FLOOR PLAN ", "PLAN VIEW ")):
            titles.append((s["position"], s["annotation"].splitlines()[0], r["handle"]))
        if r["type"] != "Polyline" or not s["closed"] or any(s["bulges"]):
            continue
        if re.search(r"KEY PLAN|SO DO VI TRI|XREF|^\b8\b", norm(r["layer"])) or "$" in r["layer"]:
            continue
        pts = s["points"]
        if len(pts) == 5 and math.dist(pts[0], pts[-1]) < 0.01:
            pts = pts[:-1]
        if len(pts) != 4:
            continue
        sides = [math.dist(xy(a), xy(b)) for a, b in zip(pts, pts[1:] + pts[:1], strict=True)]
        if min(sides) < 2500 or max(sides) > 6 * min(sides):
            continue
        diag = math.dist(xy(pts[0]), xy(pts[2]))
        if (
            abs(diag - math.hypot(*sides[:2])) > 0.015 * diag
            or abs(diag - math.dist(xy(pts[1]), xy(pts[3]))) > 0.015 * diag
        ):
            continue
        x, y = map(min, zip(*(xy(p) for p in pts), strict=True))
        X, Y = map(max, zip(*(xy(p) for p in pts), strict=True))
        boxes.append((r["handle"], pts, x, y, X, Y))
    # A title cannot silently authorize two frames.
    if not titles and boxes:
        largest = max((X - x) * (Y - y) for _, _, x, y, X, Y in boxes)
        boxes = [box for box in boxes if (box[4] - box[2]) * (box[5] - box[3]) >= largest / 10]
    out = {}
    for h, pts, x, y, X, Y in boxes:
        near = [
            (t, ref)
            for p, t, ref in titles
            if x <= p[0] <= X and y - 0.05 * (Y - y) <= p[1] <= Y + 0.05 * (Y - y)
        ]
        if not near and len(boxes) > 1:
            continue
        t, ref = near[0] if len(near) == 1 else ("", "")
        title = norm(t)
        floor = re.search(r"\b(?:TANG|HAM|FLOOR|LEVEL)\s+([A-Z]?\d+[A-Z]?)\b", title)
        sys = re.search(rf"\b({SYSTEMS}|FCU|HVAC)\b", title)
        role = "Hệ" if sys else "Tổng" if floor else "Rà"
        if not titles and len(boxes) == 1:
            role = "Đơn"
        out[h] = dict(
            points=pts,
            title=t,
            ref=ref,
            floor=floor[1] if floor else "",
            system=sys[1] if sys else "",
            role=role,
        )
    refs = Counter(f["ref"] for f in out.values() if f["ref"])
    floors = Counter(f["floor"] for f in out.values() if f["role"] == "Tổng")
    for f in out.values():
        if refs[f["ref"]] > 1 or f["role"] == "Tổng" and floors[f["floor"]] > 1:
            f["role"] = "Rà"
    return out


def region(zones, p):
    matches = [key for key, val in zones.items() if inside(val["points"], p)]
    return matches[0] if len(matches) == 1 else ""


def system(layer):
    m = re.search(rf"\b({SYSTEMS}|FCU|HVAC|DUCT)\b", norm(layer))
    return m[1] if m else ""


def background(layer):
    return bool(re.search(r"^(?:8$|XREF[._-])|\$\d+\$", layer, re.I))


KINDS = [
    ("Vuông tròn", r"VUONG TRON|RECT TO ROUND"),
    ("Chuyển tiết diện", r"GIAM|CON THU|REDUCER|TRANSITION|CON CHUYEN"),
    ("Co", r"CO|ELBOW|BEND|CUT GIO"),
    ("Nhánh", r"TE|TEE|WYE|CHAN RE|TAP|GOT|JUNCTION"),
    ("Bịt đầu", r"BIT DAU|END CAP"),
    ("Hộp", r"BOX|PLENUM"),
    ("Nối mềm", r"CANVAS|FLEXIBLE|NOI MEM"),
    ("Van", r"VAN GIO|[A-Z]*DAMPER|MFD|FD|VCD|PRD|NRD"),
    ("Miệng gió", r"MIENG GIO|MIENGGIO|LOUVER|DIFFUSER|GRILLE|SAG|RAG"),
    ("Quạt", r"FAN"),
    ("Liên kết", r"UNION|CONNECTOR|COUPLING"),
    ("Giá treo", r"SP|SPP|HANGER|SUPPORT|ROD"),
    ("Nẹp", r"NEP|CLEAT"),
]
DUCTS = {
    "DUCT TDC KEO": ("Distance1", "Distance2"),
    "DUCT1110": ("Distance2", "Distance1"),
    "ONG GIO NEP C": ("Width1", "Length"),
    "ONG GIO NEP TDC": ("Width1", "Length"),
    "ONG GIO TRON": ("Diameter", "Length"),
}


def kind(name):
    for key, pattern in KINDS:
        if re.search(r"\b(?:" + pattern + r")\b", name):
            return key
    return "Chưa rõ"


def params(s):
    return {
        v["name"]: v["value"]
        for v in s.get("parameters", [])
        if v["visible"] and type(v["value"]) in (float, int) and math.isfinite(v["value"])
    }


def shape_hint(s):
    """Trapezoids and bent open paths are candidates, never counted as confirmed parts."""
    pts = s["points"]
    if any(s["bulges"]):
        return ""
    if s["closed"] and len(pts) == 4:
        vec = [(b[0] - a[0], b[1] - a[1]) for a, b in zip(pts, pts[1:] + pts[:1], strict=True)]

        def cross(a, b):
            return a[0] * b[1] - a[1] * b[0]

        turns = [cross(a, b) for a, b in zip(vec, vec[1:] + vec[:1], strict=True)]
        if min(turns) <= 0 <= max(turns):
            return ""
        for a, b in zip(vec[:2], vec[2:], strict=True):
            u, v = math.hypot(*a), math.hypot(*b)
            if abs(cross(a, b)) <= 0.001 * u * v and abs(u - v) > 1:
                return "Ứng viên côn"
    if len(pts) == 3 and not s["closed"]:
        u, v, w = math.dist(pts[0], pts[1]), math.dist(pts[1], pts[2]), math.dist(pts[0], pts[2])
        if u * v and abs((u * u + v * v - w * w) / (2 * u * v)) < 0.98:
            return "Ứng viên đổi hướng"
    return ""


def measure(edges, width, length, flanged):
    """Opposite port edges must be parallel, centered, orthogonal to axis and same width."""
    if min(width, length) <= 0:
        return None
    edges = edges or []
    ports = [(a, b, mid(a, b)) for a, b in edges if abs(math.dist(a, b) - width) < 0.05]
    flanges = [(a, b, mid(a, b)) for a, b in edges if abs(math.dist(a, b) - width - 60) < 0.05]
    if len(ports) > 100:
        return None
    candidates = {}
    for (a, b, p), (c, d, q) in combinations(ports, 2):
        dist = math.dist(p, q)
        if dist < 1:
            continue
        if abs(math.dist(a, c) - dist) > 0.05 or abs(math.dist(b, d) - dist) > 0.05:
            if abs(math.dist(a, d) - dist) > 0.05 or abs(math.dist(b, c) - dist) > 0.05:
                continue
        axis = [(y - x) / dist for x, y in zip(p, q, strict=True)]
        if abs(sum((y - x) * z for x, y, z in zip(a, b, axis, strict=True))) > 0.05:
            continue
        if abs(sum((y - x) * z for x, y, z in zip(c, d, axis, strict=True))) > 0.05:
            continue
        points = []
        for start, end, m in flanges:
            if abs(sum((y - x) * z for x, y, z in zip(start, end, axis, strict=True))) > 0.05:
                continue
            proj = sum((y - x) * z for x, y, z in zip(p, m, axis, strict=True))
            if (
                -0.05 <= proj <= dist + 0.05
                and math.dist(m, [x + z * proj for x, z in zip(p, axis, strict=True)]) < 0.05
            ):
                points.append(proj)
        marks = sorted({round(v, 3) for v in points if 0.05 < v < dist - 0.05})
        both = any(abs(v) < 0.05 for v in points) and any(abs(v - dist) < 0.05 for v in points)

        # Two actual side rails prevent choosing the outer edge of a flange as an end.
        def rail(u, v):
            return any(
                (math.dist(u, x) < 0.05 and math.dist(v, y) < 0.05)
                or (math.dist(u, y) < 0.05 and math.dist(v, x) < 0.05)
                for x, y in edges
            )

        if not ((rail(a, c) and rail(b, d)) or (rail(a, d) and rail(b, c))):
            continue
        score = (int(both), -round(abs(dist - length), 3))
        if p > q:
            marks = [dist - x for x in reversed(marks)]
        candidates[tuple(sorted((p, q)))] = (
            score,
            dist,
            [0, *marks, dist] if flanged and both else [0, dist],
        )
    if not candidates:
        return None
    score = max(row[0] for row in candidates.values())
    hits = [(p, q, d, cuts) for (p, q), (rank, d, cuts) in candidates.items() if rank == score]
    return hits[0] if len(hits) == 1 else None


def hanger(s):
    parts = s["supports"]
    circles = [mid(p["min"], p["max"]) for p in parts if p["type"] == "Circle"]
    n = len(circles) // 2
    if not n or Counter(p["type"] for p in parts) != Counter(Circle=n * 2, Line=n * 6, Polyline=n * 2):
        return []
    if len(set(circles)) != 2 * n:
        return []
    # Pair only when both rod symbols lie within two distinct matching support plates.
    plates = [p for p in parts if p["type"] == "Polyline"]
    groups = []
    for p in plates:
        hits = [c for c in circles if all(a <= v <= b for a, v, b in zip(p["min"], c, p["max"], strict=True))]
        if len(hits) != 1:
            return []
        groups.append(hits[0])
    if len(set(groups)) != len(circles):
        return []
    # Pair by project SP symbol width, independently of entity order.
    width = params(s).get("Distance1")
    if not width:
        return []
    pairs = [(a, b) for a, b in combinations(groups, 2) if abs(math.dist(a, b) - width - 50) < 1]
    if Counter(v for pair in pairs for v in pair) != Counter(groups):
        return []
    return pairs


def projection(p, a, b):
    distance = math.dist(a, b)
    if not distance:
        return 0, math.dist(p, a)
    unit = [(y - x) / distance for x, y in zip(a, b, strict=True)]
    t = sum((y - x) * u for x, y, u in zip(a, p, unit, strict=True))
    return t, math.dist(p, [x + t * u for x, u in zip(a, unit, strict=True)])


def arrows(items):
    """Find MLeader tips or a line ending at a drawn triangular arrow beside duct text."""
    lines = []
    texts = []
    for r in items:
        if r["hidden"]:
            continue
        s = r["shape"] or {}
        if r["type"] == "Line" and "TEXT" in norm(r["layer"]):
            lines.append((r["handle"], *s["points"]))
        if "annotation" not in s:
            continue
        m = re.search(rf"\b({SYSTEMS})\s*[-:]?\s*(\d+)\s*[x×]\s*(\d+)", s["annotation"], re.I)
        # PAF, FAF, EAF cũng là mã quạt: "PAF-1 x 5.5kW", "EAF-01 x 2 SETS" không phải cỡ ống.
        if m and min(int(m[2]), int(m[3])) >= 50:
            texts.append((r["handle"], m[1].upper(), int(m[2]), int(m[3]), s))
    # An arrow point is shared by its two sides and the shaft.
    graph = {}
    for _, a, b in lines:
        for p, q in ((a, b), (b, a)):
            graph.setdefault(tuple(p), set()).add(tuple(q))
    shafts = []
    for h, a, b in lines:
        for p, q in ((tuple(a), tuple(b)), (tuple(b), tuple(a))):
            for u, v in combinations(graph[p] - {q}, 2):
                if v not in graph[u]:
                    continue
                t, d = projection(mid(u, v), p, q)
                if 0 < t < math.dist(p, q) and d < 1 and 0 < math.dist(u, v) < t:
                    shafts.append((h, p, q))
                    break
    for h, sys, w, c, s in texts:
        for tip in s.get("tips", []):
            yield h, h, sys, w, c, tip
        if "tips" in s:
            continue
        hits = [(line, p) for line, p, q in shafts if math.dist(s["position"], q) < 250]
        if len(hits) == 1:
            yield h, hits[0][0], sys, w, c, hits[0][1]


def clashes(ducts):
    """Check projected overlap on the same axis. Reject both until the detail is reviewed."""
    groups = {}
    for d in ducts:
        groups.setdefault((d["frame"], d["group"], round(d["width"])), []).append(d)
    for group in groups.values():
        for a, b in combinations(group, 2):
            t, u = projection(b["p"], a["p"], a["q"])
            v, w = projection(b["q"], a["p"], a["q"])
            if max(u, w) > 0.1:
                continue
            overlap = min(max(t, v), a["length"]) - max(min(t, v), 0)
            if overlap > 0.1:
                a["flags"].add("Chồng trục")
                b["flags"].add("Chồng trục")
                yield [a["handle"], b["handle"], overlap]


def transition(s):
    """Estimate widths at two flanged faces of a rectangular transition from straight edge pairs."""
    edges = s.get("edges") or []
    faces = []
    for (a, b), (c, d) in combinations(edges, 2):
        w, v = math.dist(a, b), math.dist(c, d)
        if min(w, v) < 50 or abs(abs(w - v) - 80) > 0.1 or math.dist(mid(a, b), mid(c, d)) > 0.1:
            continue
        if abs(min(math.dist(a, c), math.dist(a, d)) - 40) > 0.1:
            continue
        faces.append((min(w, v), mid(a, b), a, b))
    if len(faces) != 2:
        return None
    (w, p, a, b), (v, q, c, d) = faces
    if abs(projection(c, a, b)[1] - projection(d, a, b)[1]) > 0.1:
        return None
    offset, length = projection(q, a, b)
    if length < 1:
        return None
    return [w, v, length, abs(offset - math.dist(a, b) / 2)]


def bend(s):
    """Mitred elbow with two equal openings and a concave inner corner."""
    pts = s["points"]
    n = len(pts)
    if n not in (6, 8) or any(s["bulges"]) or max(p[2] for p in pts) - min(p[2] for p in pts) > 0.1:
        return None
    v = [(q[0] - p[0], q[1] - p[1]) for p, q in zip(pts, pts[1:] + pts[:1], strict=True)]
    lengths = [math.hypot(*a) for a in v]
    if min(lengths) < 1:
        return None
    turns = [
        math.degrees(math.atan2(a[0] * b[1] - a[1] * b[0], a[0] * b[0] + a[1] * b[1]))
        for a, b in zip(v, v[1:] + v[:1], strict=True)
    ]
    if abs(abs(sum(turns)) - 360) > 0.1:
        return None
    sense = 1 if sum(turns) > 0 else -1
    if sum(t * sense < 0 for t in turns) != n // 2 - 2:
        return None
    hits = []
    for i in range(n // 2):
        j = i + n // 2
        if abs(lengths[i] - lengths[j]) > 0.1:
            continue
        if any(abs(turns[k] * sense - 90) > 0.1 for k in (i - 1, i, j - 1, j)):
            continue
        angle = abs(sum(turns[i + 1 : j - 1]))
        if abs(angle - (45 if n == 6 else 90)) < 0.1:
            hits.append((round(lengths[i], 3), round(angle)))
    return hits[0] if len(hits) == 1 else None
