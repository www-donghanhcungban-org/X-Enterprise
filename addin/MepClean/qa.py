"""Read-only takeoff checks on the direct Model space export."""

import csv
import json
import math
import re
from collections import Counter, defaultdict
from itertools import product

from context import context
from dynamic import extract


def scope(layer):
    if re.search(r"^(8$|XREF[._-])|\$\d+\$", layer, re.I):
        return "BACKGROUND"
    if re.search(
        r"(^|[._ -])(HVAC|MVAC|DUCT|PIPE|SEAD|TEAD|FAD|PAD|SAD|RAD|EAD|PAF|FAF|EAF|SPRN|SUPPORT|PCCC|ELV|ELEC|AC)([._ &-]|$)|^[MEP]-",
        layer,
        re.I,
    ):
        return "MEP"
    return "OTHER"


def dimension(s):
    """Model-space decimal linear dimensions. Keep raw geometry independent of displayed text."""
    if not s["points"] or s["normal"] != [0, 0, 1] or s["format"] != 2:
        return None, None, None, ["DIM_UNSUPPORTED"]
    a, b = s["points"]
    x, y, z = (v - u for u, v in zip(a, b, strict=True))
    angle = s["rotation"]
    raw = math.hypot(x, y) if angle is None else abs(x * math.cos(angle) + y * math.sin(angle))
    factor = s["factor"]
    flags = []
    if factor != 1:
        flags.append("DIM_SCALE")
    if abs(z) > 1e-6:
        flags.append("DIM_Z")
    expected = raw * (factor if factor > 0 else 1)
    if s["measurement"] is None:
        flags.append("DIM_NO_CACHE")
    elif not math.isclose(s["measurement"], expected, abs_tol=1e-6):
        flags.append("DIM_MEASUREMENT")
    override = s["text"] or ""
    delta = None
    manual = override and "<>" not in override
    if manual:
        flags.append("DIM_OVERRIDE")
    text = (override if manual else " ".join(s.get("labels", []))).strip()
    if text or manual:
        if re.fullmatch(r"[+-]?\d+(?:\.\d+)?", text):
            delta = float(text) - expected
            if abs(delta) > (s["round"] + 10 ** -s["digits"]) / 2 + 1e-6:
                flags.append("DIM_MISMATCH" if manual else "DIM_LABEL_MISMATCH")
        else:
            flags.append("DIM_TEXT_REVIEW")
    elif s["measurement"] is None:
        flags.append("DIM_UNVERIFIED")
    return raw, expected, delta, flags


def equal(a, b):
    if isinstance(a, (list, dict)) and not isinstance(b, type(a)):
        return False
    if isinstance(a, dict):
        return a.keys() == b.keys() and all(equal(v, b[k]) for k, v in a.items())
    if isinstance(a, list):
        return len(a) == len(b) and all(equal(x, y) for x, y in zip(a, b, strict=True))
    if isinstance(a, (int, float)) and isinstance(b, (int, float)):
        return abs(a - b) <= 1e-7
    return a == b


def compare(before, after, removed, parents=(), extents=None):
    if before["units"] != after["units"]:
        raise ValueError("Đổi đơn vị")
    left = {r["handle"]: r for r in before["items"] if r["handle"] not in removed}
    right = {r["handle"]: r for r in after["items"]}
    if len(left) + len(removed) != len(before["items"]) or len(right) != len(after["items"]):
        raise ValueError("Trùng hoặc thiếu handle")
    if left.keys() != right.keys():
        raise ValueError("Lệch tập handle Model")
    changed = []
    for h, row in left.items():
        other = right[h]
        if equal(row, other):
            continue
        if (
            extents is not None
            and h in parents
            and row["type"] == "BlockReference"
            and scope(row["layer"]) == "BACKGROUND"
            and "bounds" in row["shape"]
            and "bounds" in other["shape"]
        ):
            bounds = other["shape"]["bounds"]
            if equal(dict(row, shape=dict(row["shape"], bounds=bounds)), other):
                extents.append([h, row["layer"], row["shape"]["bounds"], bounds])
                continue
        changed.append(h)
    return changed


def write(path, header, rows):
    with path.open("x", encoding="utf-8-sig", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow(header)
        for row in rows:
            writer.writerow(
                "'" + v if isinstance(v, str) and v.lstrip().startswith(("=", "-", "+", "@")) else v
                for v in row
            )


def segments(s):
    points = s["points"]
    if "center" in s or "samples" in s:
        return
    for i in range(len(points) if s["closed"] else len(points) - 1):
        if "bulges" not in s or s["bulges"][i] == 0:
            yield points[i], points[(i + 1) % len(points)]


def span(a, b):
    size = math.dist(a, b)
    if size <= 1e-7:
        return None
    direction = [(v - u) / size for u, v in zip(a, b, strict=True)]
    if direction[max(range(3), key=lambda i: abs(direction[i]))] < 0:
        direction = [-v for v in direction]
    start, end = (sum(x * d for x, d in zip(p, direction, strict=True)) for p in (a, b))
    key = tuple(round(d, 10) for d in direction) + tuple(
        round(x - start * d, 5) for x, d in zip(a, direction, strict=True)
    )
    return key, min(start, end), max(start, end)


def overlaps(groups, flag):
    for entries in groups.values():
        last = None
        for lo, hi, h in sorted(entries):
            if last and lo < last[1] - 1e-6:
                code = "DUP_SEGMENT" if abs(last[0] - lo) < 1e-6 and abs(last[1] - hi) < 1e-6 else "OVERLAP"
                flag(h, "SELF_OVERLAP" if last[2] == h else code, last[2], min(hi, last[1]) - lo)
            if not last or hi > last[1]:
                last = lo, hi, h


def gaps(ends, gap, floor, flag):
    cells = defaultdict(list)
    joined = set()
    near = {}
    for i, (layer, point, h) in enumerate(ends):
        key = tuple(math.floor(x / gap) for x in point)
        for shift in product((-1, 0, 1), repeat=3):
            cell = tuple(k + d for k, d in zip(key, shift, strict=True))
            for j in cells.get((layer, cell), ()):
                _, other, peer = ends[j]
                distance = math.dist(point, other)
                if distance <= floor:
                    joined.update((i, j))
                elif h != peer and distance <= gap:
                    for u, v in ((i, j), (j, i)):
                        near[u] = min(near.get(u, (math.inf, -1)), (distance, v))
        cells[layer, key].append(i)
    for i, (distance, j) in near.items():
        if i < j and i not in joined and j not in joined and near[j][1] == i:
            flag(ends[i][2], "GAP", ends[j][2], distance)


def report(data, output, gap=None):
    if gap is not None and (not math.isfinite(gap) or gap <= 0):
        raise ValueError("Ngưỡng khe hở phải dương, theo đơn vị DWG")
    issues, dims, inventory, ends, notes = [], [], [], [], []
    groups, blocks, curves = defaultdict(list), {}, {}
    by_id = {r["handle"]: r for r in data["items"]}
    counts = Counter()
    overlapping_lines = set()
    unsupported = Counter()
    pending = set()

    def flag(h, code, peer="", value=""):
        if code == "GAP" and frozenset((h, peer)) in overlapping_lines:
            return
        if code in ("OVERLAP", "DUP_SEGMENT") and by_id[h]["type"] == by_id[peer]["type"] == "Line":
            overlapping_lines.add(frozenset((h, peer)))
        pending.add(h)
        if peer:
            pending.add(peer)
        row = by_id[h]
        issues.append([code, h, peer, row["layer"], row["type"], value, scope(row["layer"])])
        counts[code] += 1

    for h, row in by_id.items():
        layer, kind, s = row["layer"], row["type"], row["shape"]
        if s is None:
            unsupported[kind] += 1
            continue
        if "annotation" in s:
            text = s["annotation"]
            sizes = re.findall(r"(?i)(?:\bDN\s*\d+|[ØΦ∅]\s*\d+|\d{2,5}\s*[x×]\s*\d{2,5})", text)
            notes.append([h, layer, scope(layer), "|".join(sizes), text, *s["position"]])
            continue
        if "measurement" in s:
            raw, expected, delta, flags = dimension(s)
            dz = s["points"][1][2] - s["points"][0][2] if s["points"] else None
            for code in flags:
                flag(h, code, value=dz if code == "DIM_Z" else delta if code.endswith("MISMATCH") else "")
            dims.append(
                [
                    h,
                    layer,
                    kind,
                    s["style"],
                    raw,
                    s["factor"],
                    expected,
                    s["measurement"],
                    s["text"],
                    " | ".join(s["labels"]),
                    delta,
                    s["round"],
                    s["digits"],
                    "|".join(flags),
                    *s["position"],
                    dz,
                ]
            )
            continue
        if row["hidden"]:
            flag(h, "HIDDEN")
        if "name" in s:
            key = layer, s["name"], tuple(round(x, 6) for x in s["position"])
            if key in blocks:
                peer = blocks[key]
                flag(h, "BLOCK_SAME" if equal(s, by_id[peer]["shape"]) else "BLOCK_STACK", peer)
            else:
                blocks[key] = h
            if s["array"]:
                flag(h, "ARRAY")
        elif "center" in s:
            key = (
                layer,
                kind,
                tuple(s["center"]),
                s["radius"],
                tuple(s["normal"]),
                tuple(map(tuple, s.get("points", []))),
            )
            if key in curves:
                flag(h, "DUP_CURVE", curves[key])
            else:
                curves[key] = h
        if "length" in s:
            if s["closed"]:
                flag(h, "CLOSED")
            elif gap and s["points"]:
                ends.extend((layer, p, h) for p in (s["points"][0], s["points"][-1]))
            if s["length"] <= 1e-7:
                flag(h, "ZERO_LENGTH")
            for a, b in segments(s):
                item = span(a, b)
                if item:
                    key, lo, hi = item
                    groups[layer, key].append((lo, hi, h))
                else:
                    flag(h, "ZERO_SEGMENT")
        inventory.append((h, layer, kind, s.get("name", ""), s.get("length"), s))
    overlaps(groups, flag)
    floor = 0.01 if data["units"] == "Millimeters" else 1e-6
    if gap:
        if gap <= floor:
            raise ValueError("Ngưỡng khe hở phải lớn hơn ngưỡng nhiễu")
        gaps(ends, gap, floor, flag)

    write(
        output / "dim.csv",
        [
            "Handle",
            "Layer",
            "Type",
            "Style",
            "Geometry",
            "DIMLFAC",
            "Expected",
            "Measurement",
            "Override",
            "Labels",
            "Delta",
            "DIMRND",
            "DIMDEC",
            "Flags",
            "X",
            "Y",
            "Z",
            "DeltaZ",
        ],
        dims,
    )
    write(output / "ghi-chu.csv", ["Handle", "Layer", "Scope", "SizeHint", "Text", "X", "Y", "Z"], notes)
    header = ["Code", "Handle", "Peer", "Layer", "Type", "Value", "Scope"]
    write(output / "canh-bao.csv", header, issues)
    priority = []
    for issue in issues:
        code, h, peer, layer, *_ = issue
        if code.startswith("DIM_") or (
            scope(layer) == "MEP"
            and code != "CLOSED"
            and not (
                code in ("DUP_SEGMENT", "OVERLAP", "SELF_OVERLAP")
                and any(by_id[k]["shape"].get("closed") for k in (h, peer))
            )
        ):
            priority.append(issue)
    write(output / "uu-tien.csv", header, sorted(priority, key=lambda i: (i[0], i[3], i[1])))
    centers = []
    totals = defaultdict(Counter)
    rows = []
    for h, layer, kind, name, length, s in inventory:
        group = totals[layer, kind, name]
        group["count"] += 1
        group["pending"] += h in pending
        group["length"] += length or 0
        if (
            length is not None
            and scope(layer) == "MEP"
            and re.search(r"\b(?:CNTR|CENTERLINE)\b", layer, re.I)
        ):
            centers.append([h, layer, kind, length, h in pending, *s["points"][0], *s["points"][-1]])
        position = s.get("position") or s.get("center") or s["points"][0]
        rows.append(
            [
                h,
                layer,
                kind,
                name,
                length,
                h in pending,
                *position,
                json.dumps(s.get("attributes", []), ensure_ascii=False),
            ]
        )
    write(
        output / "chi-tiet.csv",
        ["Handle", "Layer", "Type", "Block", "Length", "Review", "X", "Y", "Z", "Attributes"],
        rows,
    )
    write(
        output / "thong-ke.csv",
        ["Layer", "Type", "Block", "Objects", "Review", "DrawnLength"],
        [(*k, v["count"], v["pending"], v["length"]) for k, v in sorted(totals.items())],
    )
    write(
        output / "tim-tuyen.csv",
        ["Handle", "Layer", "Type", "DrawnLength", "Review", "X1", "Y1", "Z1", "X2", "Y2", "Z2"],
        centers,
    )
    regions, paired, unresolved = context(data["items"], centers, output, write)
    extract(data["items"], output, write)
    summary = dict(
        translations=regions,
        mark_pairs=paired,
        unresolved=unresolved,
        status="REVIEW",
        units=data["units"],
        gap=gap,
        gap_floor=floor,
        model=len(by_id),
        dimensions=len(dims),
        notes=len(notes),
        size_hints=sum(bool(row[3]) for row in notes),
        centers=len(centers),
        priority=dict(Counter(i[0] for i in priority)),
        inventory=len(inventory),
        unsupported=dict(unsupported),
        issues=dict(counts),
    )
    (output / "tong-quan.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf8")
    center_totals = defaultdict(list)
    for row in centers:
        center_totals[row[1]].append(row)
    lines = [
        "# Kiểm tra trước khi bóc MEP",
        "",
        f"**Chờ rà** · {len(by_id)} phần tử Model · đơn vị INSUNITS {data['units']} · {len(dims)} DIM.",
        "Chiều dài dưới đây là nét vẽ trên layer tim tuyến. Cần xác nhận tỷ lệ, tuyến đứng, chi tiết lặp và phụ kiện trước khi tính vật tư.",
        "",
        "| Layer tim | Số nét | Chiều dài vẽ | Nét cần rà |",
        "|---|---:|---:|---:|",
    ]
    for name, group in sorted(center_totals.items()):
        safe = re.sub(r"[^\w .-]", "_", name)
        lines.append(
            f"| {safe} | {len(group)} | {math.fsum(r[3] for r in group):.3f} | {sum(r[4] for r in group)} |"
        )
    lines += [
        "",
        "## Các dấu hiệu cần kiểm tra",
        f"Layer 0 TEST KL có {paired} [cặp số](doi-chieu-so.csv) và {unresolved} [nhãn chưa ghép](so-can-ra.csv). Không cộng cả mặt bằng tổng và mặt bằng hệ.",
        f"Có {summary['translations']} nhóm dịch chuyển lặp. Rà [vùng](vung-lap.csv), [cặp](cap-lap.csv) và [tiêu đề gần nhất](gan-chi-tiet.csv) để xác nhận phạm vi.",
        "",
        "Một phần tử có thể xuất hiện nhiều lần. Không trừ tự động các đoạn chồng.",
        "",
        "| Mã | Số dòng ưu tiên |",
        "|---|---:|",
    ]
    lines.extend(f"| {k} | {v} |" for k, v in sorted(summary["priority"].items()))
    lines += [
        "",
        "Tra handle và cặp đối chiếu trong [bảng ưu tiên](uu-tien.csv), [DIM](dim.csv) và [tim tuyến](tim-tuyen.csv).",
        "Xem phạm vi chưa đo trong [tổng quan](tong-quan.json). Chưa tính phần tử con bên trong block.",
    ]
    (output / "bao-cao.md").write_text("\n".join(lines) + "\n", encoding="utf8")
    return summary
