"""Auditable per-frame DWG evidence, order matches and project-specific auxiliary quantities."""

import json
import math
import re
from collections import Counter

import mep_geometry as geo
from mep_orders import load_order, match, match_fittings


def positive(value):
    return type(value) in (int, float) and math.isfinite(value) and value > 0


def configuration(profile):
    if not isinstance(profile, dict) or not isinstance(profile.get("rates", []), list):
        raise ValueError("Cần cấu hình JSON và danh sách định mức")
    extras = profile.keys() - {
        "frame",
        "sheet",
        "scope",
        "systems",
        "columns",
        "tolerance_mm",
        "rates",
        "blocks",
        "layers",
        "ducts",
        "polygon",
    }
    if extras:
        raise ValueError(f"Trường cấu hình lạ {extras}")
    if not positive(profile.get("tolerance_mm", 5)):
        raise ValueError("Cần ngưỡng dương mm")
    for k in ("frame", "sheet", "scope"):
        if k in profile and (not isinstance(profile[k], str) or not profile[k].strip()):
            raise ValueError(k)
    for k in ("systems", "columns", "blocks", "layers"):
        if not isinstance(profile.get(k, {}), dict) or not all(
            geo.norm(a) and isinstance(v, str) and v.strip() for a, v in profile.get(k, {}).items()
        ):
            raise ValueError(k)
    custom = profile.get("ducts", {})
    if not isinstance(custom, dict) or any(
        not isinstance(v, list)
        or len(v) != 2
        or not all(isinstance(x, str) and x.strip() for x in v)
        or v[0] == v[1]
        for v in custom.values()
    ):
        raise ValueError("Tên tham số rộng và dài phải khác nhau")
    if "polygon" in profile:
        pts = profile["polygon"]
        if (
            "frame" in profile
            or not isinstance(pts, list)
            or not 3 <= len(pts) <= 128
            or not all(
                isinstance(p, list)
                and len(p) == 2
                and all(type(x) in (int, float) and math.isfinite(x) for x in p)
                for p in pts
            )
        ):
            raise ValueError("Chọn khung hoặc đa giác tọa độ XY")
        # Require every other vertex to lie strictly on the same side of each edge.
        sides = set()
        for i, (a, b) in enumerate(zip(pts, pts[1:] + pts[:1], strict=True)):
            for j, c in enumerate(pts):
                if j not in (i, (i + 1) % len(pts)):
                    cross = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])
                    sides.add(1 if cross > 0 else -1 if cross < 0 else 0)
        if len(sides) != 1 or 0 in sides:
            raise ValueError("Cần đa giác lồi, không lặp đỉnh")


def materials(bases, rates):
    rows = []
    for rate in rates:
        if (
            not isinstance(rate, dict)
            or set(rate) != {"item", "unit", "basis", "factor", "source"}
            or not all(isinstance(rate[k], str) and rate[k].strip() for k in ("item", "unit", "source"))
        ):
            raise ValueError("Định mức cần tên, đơn vị, cơ sở, hệ số và tài liệu")
        key = rate["basis"]
        if not isinstance(key, str) or key not in bases or not positive(rate["factor"]):
            raise ValueError("Kiểm lại cơ sở và hệ số")
        qty = bases[key]
        rows.append(
            [
                rate["item"],
                rate["unit"],
                key,
                qty,
                rate["factor"],
                qty * rate["factor"] if qty else None,
                rate["source"],
            ]
        )
    return rows


def collect(items, profile):
    zones = geo.frames(items)
    if "polygon" in profile:
        zones = {
            "XY": dict(
                points=profile["polygon"], title="Vùng chọn thủ công", ref="", floor="", system="", role="Đơn"
            )
        }
    if profile.get("frame") and profile["frame"] not in zones:
        raise ValueError("Không tìm được khung đã chọn")
    primary = [h for h, z in zones.items() if z["role"] in ("Đơn", "Tổng")]
    selected = [profile["frame"]] if profile.get("frame") else primary
    counts = Counter()
    ducts = []
    fittings = []
    supports = []
    review = []
    candidates = []
    observed = []
    for r in items:
        s = r["shape"] or {}
        layer = r["layer"]
        h = r["handle"]
        sys = profile.get("layers", {}).get(layer, geo.system(layer))
        if r["type"] not in ("BlockReference", "Polyline"):
            continue
        if r["hidden"] or geo.background(layer):
            continue
        if r["type"] == "Polyline":
            if sys and s["points"]:
                frame = geo.region(zones, s["points"][0])
                if frame not in selected:
                    continue
                elbow = geo.bend(s)
                if elbow:
                    w, angle = elbow
                    closed = s["closed"] and all(geo.region(zones, p) == frame for p in s["points"])
                    candidates.append(
                        [frame, h, layer, "Co kín" if closed else "Co hở • rà", *s["points"][0][:2], w, angle]
                    )
                    if closed:
                        observed.append((sys, "Co", w, w, angle, h))
                elif hint := geo.shape_hint(s):
                    candidates.append([frame, h, layer, hint, *s["points"][0][:2], None, None])
            continue
        name = re.sub(r"^\d+F ", "", geo.norm(s["name"]))
        category = profile.get("blocks", {}).get(s["name"], geo.kind(name))
        dimensions = profile.get("ducts", {}).get(s["name"], geo.DUCTS.get(name))
        if not sys and category == "Chưa rõ" and not dimensions:
            continue
        frame = geo.region(zones, s["position"])
        counts[frame] += 1
        if frame not in selected or s["array"]:
            review.append(
                [
                    h,
                    frame,
                    layer,
                    s["name"],
                    "Mảng" if s["array"] else "Vùng phụ" if frame else "Ngoài hoặc chồng khung",
                ]
            )
            continue
        floor = zones[frame]["floor"]
        par = geo.params(s)
        if dimensions:
            w, nominal = (par.get(k) for k in dimensions)
            if not positive(w) or not positive(nominal):
                review.append([h, frame, layer, s["name"], "Thiếu tham số"])
                continue
            res = geo.measure(s.get("edges"), w, nominal, name == "DUCT TDC KEO")
            if not res:
                review.append([h, frame, layer, s["name"], "Thiếu hoặc nhiều trục"])
                continue
            p, q, length, cuts = res
            flags = set()
            if abs(length - nominal) > 0.05:
                flags.add("L khác tham số")
            if not sys:
                flags.add("Rà hệ")
            if not all(geo.region(zones, t) == frame for t in (p, q)):
                flags.add("Qua biên")
            ducts.append(
                dict(
                    frame=frame,
                    floor=floor,
                    group=sys,
                    width=w,
                    handle=h,
                    p=p,
                    q=q,
                    length=length,
                    cuts=cuts,
                    param=nominal,
                    flags=flags,
                    labels=[],
                    name=name,
                )
            )
        elif s.get("supports"):
            pairs = geo.hanger(s)
            if not pairs:
                review.append([h, frame, layer, s["name"], "Cặp treo chưa rõ"])
            for i, (a, b) in enumerate(pairs, 1):
                supports.append([frame, floor, h, i, *a, *b, math.dist(a, b)])
        elif category == "Chưa rõ":
            review.append([h, frame, layer, s["name"], "Chưa phân loại"])
        else:
            measured = geo.transition(s) if category == "Chuyển tiết diện" else None
            if measured and sys:
                observed.append((sys, category, *measured[:3], h))
            fittings.append(
                [frame, floor, h, sys, category, s["name"], *(measured or [None] * 4), *s["position"][:2]]
            )
    collisions = list(geo.clashes(ducts))
    tags = []
    for text, line, sys, w, c, tip in geo.arrows(items):
        hits = []
        for d in ducts:
            if d["group"] != sys:
                continue
            t, residual = geo.projection(tip, d["p"], d["q"])
            if 0 <= t <= d["length"] and residual <= d["width"] / 2 + 1:
                hits.append(d)
        status = "Rà vị trí"
        if len(hits) == 1:
            d = hits[0]
            d["labels"].append((w, c))
            status = "Cùng rộng"
            if abs(d["width"] - w) > 0.5:
                status = "Khác rộng"
                d["flags"].add(status)
            if len(set(d["labels"])) > 1:
                d["flags"].add("Nhiều nhãn")
        tags.append(
            [
                text,
                line,
                sys,
                w,
                c,
                *tip[:2],
                ", ".join(d["handle"] for d in hits),
                hits[0]["width"] if len(hits) == 1 else None,
                status,
            ]
        )
    parts = []
    for d in ducts:
        if abs(d["param"] - d["length"]) > 0.05 or "Qua biên" in d["flags"] or not d["group"]:
            continue
        for idx, (a, b) in enumerate(zip(d["cuts"][:-1], d["cuts"][1:], strict=True), 1):

            def point(t, duct=d):
                return tuple(
                    x + (y - x) * t / duct["length"] for x, y in zip(duct["p"], duct["q"], strict=True)
                )

            parts.append(
                dict(
                    group=d["group"],
                    width=d["width"],
                    length=b - a,
                    handle=d["handle"],
                    idx=idx,
                    p=point(a),
                    q=point(b),
                    flags=d["flags"],
                    frame=d["frame"],
                    floor=d["floor"],
                )
            )
    points = Counter(tuple(round(x, 3) for x in s[i : i + 3]) for s in supports for i in (4, 7))
    for s in supports:
        duplicate = any(points[tuple(round(x, 3) for x in s[i : i + 3])] > 1 for i in (4, 7))
        outside = any(geo.region(zones, s[i : i + 3]) != s[0] for i in (4, 7))
        s.append("Trùng hoặc qua biên" if duplicate or outside else "Cặp hình học")
    return dict(
        zones=zones,
        selected=selected,
        counts=counts,
        ducts=ducts,
        parts=parts,
        fittings=fittings,
        supports=supports,
        candidates=candidates,
        review=review,
        collisions=collisions,
        tags=tags,
        observed=observed,
    )


def flags(row):
    return ", ".join(sorted(row["flags"])) or "Đo hình chiếu"


def process(report, profile, order):
    configuration(profile)
    work = report / "sau-loc" / "work"
    if not work.exists():
        work = report / "work"
    path = work / ("after.json" if (report / "da-go.csv").is_file() else "before.json")
    model = json.loads(path.read_text(encoding="utf8"))
    if any(r["type"] == "BlockReference" and "edges" not in (r["shape"] or {}) for r in model["items"]):
        raise ValueError("Cần biên dịch lại MepClean để đọc cạnh block")
    main = []
    aux = []

    def add(title, headers, rows, note, target=main):
        target.append((title, headers.split("|"), rows, note))

    if model["units"] != "Millimeters":
        if order or profile:
            raise ValueError("Cần DWG mm cho phần đối chiếu")
        add(
            "Phạm vi",
            "Đơn vị|Cảnh báo",
            [[model["units"], "Không đo tự động"]],
            "Chỉ hỗ trợ mm ở bước đo nâng cao.",
        )
        return main, aux
    data = collect(model["items"], profile)
    selected = data["selected"]
    parts = data["parts"]
    ducts = data["ducts"]
    safe = [p for p in parts if not p["flags"]]
    supports = data["supports"]
    pairs = sum(s[-1] == "Cặp hình học" for s in supports)
    summary = dict(
        frames=len(data["zones"]),
        selected=selected,
        ducts=len(ducts),
        segments=len(parts),
        clear_segments=len(safe),
        support_pairs=pairs,
        fittings=len(data["fittings"]),
        overlaps=len(data["collisions"]),
        conflicts=sum("Khác rộng" in d["flags"] for d in ducts),
    )
    add(
        "Phân vùng",
        "Khung|Tầng|Hệ|Loại|Dùng|Tiêu đề|Handle chữ|Block rà|Đỉnh XY",
        [
            [
                h,
                z["floor"],
                z["system"],
                z["role"],
                "Có" if h in selected else "Không",
                z["title"],
                z["ref"],
                data["counts"][h],
                " / ".join(f"{p[0]:.1f}, {p[1]:.1f}" for p in z["points"]),
            ]
            for h, z in data["zones"].items()
        ],
        "Chỉ dùng khung chọn. Tầng và hệ lấy theo tiêu đề. Kiểm khung không có tiêu đề."
        if selected
        else "DỪNG • Không xác định được khung chính. Xem mục Chờ phân loại.",
    )
    add(
        "Trục ống",
        "Khung|Tầng|Hệ|Handle|Tên|R mm|L tham số|L đo mm|Sai lệch mm|Ghi chú R×C|Trạng thái",
        [
            [
                d["frame"],
                d["floor"],
                d["group"],
                d["handle"],
                d["name"],
                d["width"],
                d["param"],
                d["length"],
                d["length"] - d["param"],
                ", ".join(f"{w}×{c}" for w, c in d["labels"]),
                flags(d),
            ]
            for d in ducts
        ],
        "Hai cạnh dọc nối hai đầu ống. L đo khác tham số trên 0,05 mm đưa ra khỏi bảng đốt.",
    )
    add(
        "Từng đốt",
        "Khung|Tầng|Hệ|Handle|Đốt|R mm|L đo mm|X1|Y1|Z1|X2|Y2|Z2|Trạng thái",
        [
            [
                p["frame"],
                p["floor"],
                p["group"],
                p["handle"],
                p["idx"],
                p["width"],
                p["length"],
                *p["p"],
                *p["q"],
                flags(p),
            ]
            for p in parts
        ],
        "Chiều dài giữa các biên vẽ. TDC kéo tách theo nét bích. Kiểm cao độ, đốt ghép và đoạn đứng riêng.",
    )
    add(
        "So nhãn",
        "Chữ|Mũi tên|Hệ|R nhãn|C nhãn|X|Y|Block|R đo|Đánh giá",
        data["tags"],
        "Không thay số đo bằng nhãn. Kiểm hướng nhìn và mũi tên chỉ nhầm tuyến.",
    )
    add(
        "Chồng trục",
        "Handle A|Handle B|Chồng mm",
        data["collisions"],
        "Hai block cùng trục và bề rộng. Giữ riêng cả hai khi rà.",
    )
    add(
        "Phụ kiện CAD",
        "Khung|Tầng|Handle|Hệ|Loại|Block|R đầu A|R đầu B|L đo|Lệch tâm|X|Y",
        data["fittings"],
        "Ứng viên theo tên. Chỉ tính kích thước côn khi có hai cặp nét bích. A, B không chỉ hướng gió.",
    )
    add(
        "Nét rời",
        "Khung|Handle|Layer|Dấu hiệu|X|Y|R mm|Góc °",
        data["candidates"],
        "Ứng viên từ đa tuyến. Không đưa co hở vào phép ghép.",
    )
    add(
        "Chờ phân loại",
        "Handle|Khung|Layer|Block|Lý do",
        data["review"],
        "Loại khỏi phép ghép. Kiểm cả vùng phụ, đối tượng chưa rõ và các mảng.",
    )
    add(
        "Cặp treo",
        "Khung|Tầng|Handle|Cặp|X1|Y1|Z1|X2|Y2|Z2|Khoảng tâm mm|Trạng thái",
        supports,
        "Kiểm cấu tạo SP, hai bản đỡ và tâm lỗ. Khoảng tâm không phải chiều dài thanh đỡ.",
        aux,
    )
    bases = {
        "pairs": pairs or None,
        "rod_points": 2 * pairs or None,
        "internal_joints": sum(p["idx"] > 1 for p in safe) or None,
        "axis_m": sum(p["length"] for p in safe) / 1000 or None,
        "joint_perimeter_m": None,
        "rod_span_m": sum(s[10] for s in supports if s[-1] == "Cặp hình học") / 1000 or None,
    }
    if order:
        if len(selected) != 1:
            raise ValueError("Chọn đúng một khung đối chiếu đơn")
        tab, cols, rows = load_order(order, profile)
        tol = profile.get("tolerance_mm", 5)
        links, excess = match(rows, parts, tol)
        clean, _ = match(rows, safe, tol)
        cleared_parts = {(x[6], x[7]) for x in clean if x[6]}
        joints = []
        for p in safe:
            if p["idx"] <= 1:
                continue
            h = p["handle"]
            idx = p["idx"]
            heights = {
                r["height"]
                for r in rows
                if r["kind"] == "Thân"
                and not r["issue"]
                and r["group"] == p["group"]
                and round(r["width"]) == round(p["width"])
                and abs(r["length"] - p["length"]) <= tol + 1e-6
            }
            # Same block, identical adjacent module lengths, and a unique order height.
            adjacent = (h, idx - 1) in cleared_parts and (h, idx) in cleared_parts
            same = any(
                q["handle"] == h and q["idx"] == idx - 1 and abs(q["length"] - p["length"]) < 0.001
                for q in safe
            )
            height = next(iter(heights)) if len(heights) == 1 and adjacent and same else None
            width = round(p["width"])
            joints.append(
                [h, idx - 1, idx, p["group"], width, height, 2 * (width + height) / 1000 if height else None]
            )
        bases["joint_perimeter_m"] = sum(r[-1] or 0 for r in joints) or None
        summary["joint_perimeters"] = sum(bool(r[-1]) for r in joints)
        add(
            "Mối nội bộ",
            "Handle|Đốt trước|Đốt sau|Hệ|R mm|C theo đơn|Chu vi m",
            joints,
            "Chỉ ước tính khi cả hai đốt cùng dài ghép được và đơn có duy nhất một chiều cao phù hợp. Chưa cộng hao hụt.",
            aux,
        )
    add(
        "Cơ sở",
        "Mã|Đại lượng|Giá trị|Đơn vị",
        [
            [k, n, bases[k], u]
            for k, n, u in [
                ("pairs", "Cặp treo đủ hình học", "cặp"),
                ("rod_points", "Tâm lỗ", "điểm"),
                ("internal_joints", "Mối trong thân", "mối"),
                ("axis_m", "Dài hình chiếu", "m"),
                ("joint_perimeter_m", "Chu vi mối có chiều cao theo đơn", "m"),
                ("rod_span_m", "Tổng khoảng cách tâm ty", "m"),
            ]
        ],
        "Chỉ xét khung chọn. Không bao gồm mối giữa block, đầu thiết bị, nhánh hoặc trục đứng chưa đo.",
        aux,
    )
    rates = materials(bases, profile.get("rates", []))
    add(
        "Định mức",
        "Vật tư|ĐVT|Cơ sở|Số đo|Hệ số|Tạm tính|Nguồn",
        rates or [["Chờ hồ sơ định mức"]],
        "Số đo × hệ số theo tài liệu dự án. Rà phạm vi và quy cách trước khi mua.",
        aux,
    )
    if order:
        fit = match_fittings(rows, data["observed"], tol)
        summary["fitting_check"] = {
            label: [
                sum(x[1] == label and x[-1] == "Cùng hình chiếu" for x in fit),
                sum(r["qty"] for r in rows if r["kind"] == label and not r["issue"]),
            ]
            for label in ("Co", "Chuyển tiết diện")
        }
        add(
            "So co và côn",
            "Hệ|Loại|R nhỏ|R lớn|L hoặc góc đơn|Dòng|STT|L hoặc góc đo|Handle|Kết quả",
            fit,
            "So rộng hai đầu với L côn (mm) hoặc góc co (°). Không xác nhận chiều cao, bán kính hay hướng lắp.",
        )
        results = []
        for group in [*sorted({x[0] for x in links}), "Tổng"]:
            group_rows = [x for x in links if group == "Tổng" or x[0] == group]
            good = [x for x in group_rows if x[6]]
            cleared = [x for x in clean if x[6] and (group == "Tổng" or x[0] == group)]
            total = sum(x[2] for x in group_rows)
            results.append(
                [
                    group,
                    len(group_rows),
                    len(good),
                    len(cleared),
                    len(good) * 100 / len(group_rows) if total else None,
                    total / 1000,
                    sum(x[2] for x in good) / 1000,
                    sum(x[2] for x in good) * 100 / total if total else None,
                    len(cleared) * 100 / len(group_rows) if total else None,
                ]
            )
        summary.update(
            order=order.name,
            sheet=tab,
            columns=cols,
            order_rows=len(rows),
            by_system=results,
            unmatched_dwg=len(excess),
            tolerance_mm=tol,
        )
        add(
            "Tỷ lệ ghép",
            "Hệ|SL đủ dữ liệu|Ghép|Sau loại cờ|% ghép|Dài đơn m|Dài ghép m|% mét|% sau lọc",
            results,
            f"{tab} • ±{tol} mm. Hệ, rộng làm tròn mm và dài. Ghép lại sau loại cờ. Chưa xác nhận cao, vị trí, EI.",
        )
        add(
            "Phạm vi đơn",
            "Chỉ tiêu|Giá trị|Diễn giải",
            [
                ["Đơn", order.name, tab],
                ["Cột nguồn", str(cols), "Đánh số từ 1"],
                ["Dòng đọc", len(rows), "Gồm cả dòng ngoài phạm vi"],
                [
                    "Thân bị loại",
                    sum(r["kind"] == "Thân" and bool(r["issue"]) for r in rows),
                    "Xem cột Cờ trong Đơn nguồn",
                ],
                [
                    "Nhiều ứng viên",
                    sum(bool(x[6]) and x[8] > 1 for x in links),
                    "Chỉ ghép theo quy cách. Vị trí có thể hoán đổi.",
                ],
                ["Dư phía DWG", len(excess), "Cần rà riêng đầu tuyến và trục đứng"],
                *[
                    [k, f"{v[0]} / {v[1]}", "Phụ kiện cùng hình chiếu / số đủ dữ liệu trong đơn"]
                    for k, v in summary["fitting_check"].items()
                ],
            ],
            "Rà mã đơn, tầng, ánh xạ hệ và các dòng bị loại trước khi sử dụng tỷ lệ.",
        )
        by_line = Counter(x[3] for x in links if x[6])
        add(
            "Ghép sau lọc",
            "Hệ|R mm|L đơn|Dòng|STT|L đo|Handle|Đốt|Ứng viên",
            clean,
            "Đã loại trục chồng và nhãn mâu thuẫn rồi ghép lại. Không suy vị trí từ thứ tự dòng.",
        )
        add(
            "Đơn nguồn",
            "Dòng|Mã|Hệ|Loại|R|C|L|SL|Đã ghép|Tôn thân m²|Cờ|Mô tả",
            [
                [
                    r["line"],
                    r["code"],
                    r["group"],
                    r["kind"],
                    r["width"],
                    r["height"],
                    r["length"],
                    r["qty"],
                    by_line[r["line"]] if r["kind"] == "Thân" and not r["issue"] else None,
                    2 * (r["width"] + r["height"]) * r["length"] * r["qty"] / 1e6
                    if r["kind"] == "Thân" and not r["issue"]
                    else None,
                    r["issue"],
                    r["text"],
                ]
                for r in rows
            ],
            "Tôn danh nghĩa theo đơn. Dòng thiếu dữ liệu hoặc ngoài phạm vi không vào mẫu số.",
        )
        audit = {d["handle"]: flags(d) for d in ducts}
        add(
            "Ghép hai chiều",
            "Hệ|R mm|L đơn|Dòng|STT|L đo|Handle|Đốt|Ứng viên|Δ mm|Trạng thái",
            [[*x, x[5] - x[2] if x[6] else None, audit.get(x[6], "Chưa ghép")] for x in links]
            + [
                [g, w, None, None, None, length, h, i, None, None, "Dư phía DWG"]
                for g, w, length, h, i in excess
            ],
            "Một đốt chỉ dùng một lần. Nhiều ứng viên có thể đổi thứ tự. Không kết luận thiếu hàng từ dòng chưa ghép.",
        )
        add(
            "Vật tư trong đơn",
            "Dòng|Mã|Loại|SL|Mô tả",
            [
                [r["line"], r["code"], r["kind"], r["qty"], r["text"]]
                for r in rows
                if not r["issue"] and r["kind"] in ("Nẹp", "Giá treo", "Liên kết")
            ],
            "Đã ghi trong đơn. Đối chiếu quy cách trước khi tính bổ sung.",
            aux,
        )
    (report / "doi-soat.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf8")
    return main, aux
