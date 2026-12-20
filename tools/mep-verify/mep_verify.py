"""Read-only X-MCP DXF verification. Run using X-MCP's Python."""

import argparse, csv, hashlib, json, math
from pathlib import Path
from collections import Counter, defaultdict
from html import escape as esc
from xmcp.dxf_bridge import DxfBridge, _pairs


def records(path):
    row = []
    section = ""
    for code, value in _pairs(path):
        if code == 0:
            if row:
                typ = row[0][1]
                if typ == "SECTION":
                    section = dict(row).get(2)
                elif typ == "ENDSEC":
                    section = ""
                elif section == "ENTITIES":
                    yield typ, row
            row = []
        row.append((code, value))


def scan(path):
    data = []
    last = None
    for typ, row in records(path):
        d = dict(row)
        if typ == "ATTRIB" and last is not None:
            last["attrs"][d.get(2, "")] = d.get(1, "")
            continue
        last = None
        if typ in ("SEQEND", "VERTEX", "ATTRIB") or d.get(67, "0").strip() == "1":
            continue
        r = dict(
            id=d.get(5) or "@" + str(len(data) + 1),
            type=typ,
            layer=d.get(8, "0"),
            name=d.get(2, "") if typ == "INSERT" else "",
            attrs={},
            points=[],
            length=None,
            issue="",
        )
        data.append(r)

        def num(k, default=None):
            v = float(d.get(k, default))
            if not math.isfinite(v):
                raise ValueError()
            return v

        try:
            if typ == "INSERT":
                last = r
                r["points"] = [[num(10), num(20)]]
                if num(70, 1) != 1 or num(71, 1) != 1 or not r["name"]:
                    r["issue"] = "Block mảng hoặc thiếu tên"
            elif typ == "LINE":
                a = [num(10), num(20), num(30, 0)]
                b = [num(11), num(21), num(31, 0)]
                r["points"] = [a[:2], b[:2]]
                r["length"] = math.dist(a, b)
            elif typ == "ARC":
                x, y, rad = num(10), num(20), num(40)
                start = math.radians(num(50))
                angle = math.radians((num(51) - num(50)) % 360)
                if rad <= 0:
                    raise ValueError()
                r["length"] = rad * angle
                r["points"] = [
                    [x + rad * math.cos(start + i * angle / 90), y + rad * math.sin(start + i * angle / 90)]
                    for i in range(91)
                ]
            elif typ == "LWPOLYLINE":
                pts = []
                for k, v in row:
                    if k == 10:
                        pts.append([float(v), None, 0])
                    if k in (20, 42):
                        pts[-1][1 if k == 20 else 2] = float(v)
                if len(pts) != num(90) or len(pts) < 2 or not all(math.isfinite(z) for p in pts for z in p):
                    raise ValueError()
                if int(num(70, 0)) & 1:
                    pts.append(pts[0])
                total = 0
                for (x, y, b), (u, v, _) in zip(pts, pts[1:]):
                    c = math.hypot(u - x, v - y)
                    if not c:
                        raise ValueError()
                    r["points"].append([x, y])
                    if not b:
                        total += c
                        continue
                    t = 4 * math.atan(b)
                    f = (1 - b * b) / (4 * b)
                    cx, cy = (x + u) / 2 - (v - y) * f, (y + v) / 2 + (u - x) * f
                    rad = math.hypot(x - cx, y - cy)
                    total += rad * abs(t)
                    a = math.atan2(y - cy, x - cx)
                    r["points"].extend(
                        [
                            [cx + rad * math.cos(a + t * i / 90), cy + rad * math.sin(a + t * i / 90)]
                            for i in range(1, 90)
                        ]
                    )
                r["points"].append(pts[-1][:2])
                r["length"] = total
            else:
                r["issue"] = "Chưa hỗ trợ"
            if r["length"] == 0 or (num(210, 0), num(220, 0), num(230, 1)) != (0, 0, 1):
                r["issue"] = "Kiểm tra hình học"
        except (TypeError, ValueError, IndexError, OverflowError):
            r.update(points=[], length=None, issue="Dữ liệu lỗi")
    return data


def verify(path, boq=None):
    path = path.resolve()
    digest = lambda: hashlib.sha256(path.read_bytes()).hexdigest()
    sha = digest()
    from strict import audit

    policy = audit(path)
    if policy["blocked"]:
        return dict(blocked=True, policy=policy, info={"filename": path.name}, sha256=sha)
    bridge = DxfBridge(path.parent)

    def query(q, offset=0):
        return bridge.query(q, document_id=path.name, params={"limit": 500, "offset": offset})

    info = query("drawing_info")
    stats = query("stats")
    groups = {}
    offset = 0
    while True:
        page = query("inserts", offset)
        groups.update({i["block"]: i["count"] for i in page["inserts"]})
        if not page["hasMore"]:
            break
        offset = page["nextOffset"]
    data = scan(path)
    if sha != digest():
        raise RuntimeError("DXF thay đổi trong lúc đọc")
    found = Counter(r["name"] for r in data if r["type"] == "INSERT")
    errors = []
    if found != groups:
        errors.append("Lệch tổng theo tên block")
    if stats["entities"] != len(data):
        errors.append("Lệch số đối tượng")
    external = set(policy["xrefs"])
    policy["excluded"] = [
        r["id"] for r in data if r["type"] == "INSERT" and r["name"].strip().upper() in external
    ]
    data = [r for r in data if not (r["type"] == "INSERT" and r["name"].strip().upper() in external)]
    ids = Counter(r["id"] for r in data)
    shapes = Counter()
    for r in data:
        pts = tuple(map(tuple, r["points"]))
        r["key"] = (r["layer"], r["type"], r["name"], min(pts, pts[::-1]))
        if pts:
            shapes[r["key"]] += 1
    ref = defaultdict(list)
    if boq:
        with boq.open(encoding="utf-8-sig", newline="") as f:
            for item in csv.DictReader(f):
                point = [float(item[k]) for k in ("x", "y")]
                if not all(math.isfinite(v) for v in point):
                    raise ValueError("Tọa độ BOQ không hợp lệ")
                item["pt"] = point
                ref[item["id"]].append(item)
        errors.extend("BOQ thừa " + k for k in ref.keys() - ids.keys())
    for r in data:
        key = r.pop("key")
        issues = [r["issue"]] if r["issue"] else []
        if ids[r["id"]] > 1 or shapes[key] > 1:
            issues.append("Nghi trùng")
        if boq:
            rows = ref[r["id"]]
            if not rows:
                issues.append("Thiếu trong BOQ")
            elif len(rows) > 1:
                issues.append("Lặp trong BOQ")
            else:
                item = rows[0]
                if any(item[k] != r[k] for k in ("type", "name", "layer")):
                    issues.append("Sai phân loại")
                if r["points"] and math.dist(r["points"][0], [float(item["x"]), float(item["y"])]) > 1e-6:
                    issues.append("Sai vị trí")
                qty = r["length"] if r["length"] is not None else 1
                if not math.isclose(float(item["qty"]), qty, abs_tol=1e-6, rel_tol=0):
                    issues.append("Sai lượng")
        r["issue"] = " · ".join(issues)
    if not data:
        errors.append("Không có đối tượng")
    if not info.get("unitsValue") and any(r["length"] is not None for r in data):
        errors.append("Thiếu đơn vị cho chiều dài")
    return dict(
        blocked=False,
        policy=policy,
        reference=dict(ref),
        info=info,
        stats=stats,
        sha256=sha,
        bridge=groups,
        errors=errors,
        boq=boq.name if boq else None,
        data=data,
    )


def report(result, out):
    if result["blocked"]:
        policy = result["policy"]
        rows = "".join(
            "<tr>" + "".join("<td>" + esc(v) + "</td>" for v in edge) + "</tr>" for edge in policy["nested"]
        )
        html = (
            "<meta charset=utf-8><style>body{font:16px system-ui;margin:5%}h1{color:#ab321a}td,th{padding:8px;border:1px solid #ddd}</style><h1>Đã chặn xuất BOQ</h1>"
            + esc(result["info"]["filename"])
            + "<p>"
            + esc(" · ".join(policy["errors"]))
            + "</p><table><tr><th>Block cha<th>Block con<th>Handle con</tr>"
            + rows
            + "</table><p>Handle bị ảnh hưởng · "
            + esc(", ".join(policy["affected"]))
            + "</p>"
        )
        (out / "index.html").write_text(html, encoding="utf8")
        (out / "audit.json").write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf8")
        return
    data = result["data"]
    pts = [p for r in data for p in r["points"]]
    pts.extend(item["pt"] for rows in result["reference"].values() for item in rows)
    xs, ys = zip(*(pts or [(0, 0)]))
    scale = min(750 / max(1, max(xs) - min(xs)), 190 / max(1, max(ys) - min(ys)))
    mx, my = (min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2

    def xy(p):
        return 450 + (p[0] - mx) * scale, 140 - (p[1] - my) * scale

    issues = sum(bool(r["issue"]) for r in data)
    status = (
        "Cần kiểm tra"
        if issues or result["errors"]
        else ("Khớp các trường đã kiểm" if result["boq"] else "Đã kiểm đếm nội bộ")
    )
    html = """<!doctype html><html lang=vi><meta charset=utf-8><meta name=viewport content="width=device-width,initial-scale=1">
    <title>Đối soát X-MCP</title><style>body{margin:4% auto;padding:0 3%;max-width:1100px;font:16px/1.6 system-ui;color:#162e40;background:#f2f6f8}b,h2{color:#006856}article,table{background:white;width:100%;border-radius:14px;margin:15px 0}h2{padding:15px 20px 0;font-size:18px}svg{width:100%}td,th{padding:10px;text-align:left;border-bottom:1px solid #dbe5eb}code{overflow-wrap:anywhere}summary{cursor:pointer} .bad{color:#b03225}tr:hover{background:#eef8fc}</style>
    <b>X-MCP &nbsp; / &nbsp; DXF BRIDGE</b><h1>Đối soát đối tượng CAD</h1>"""
    html += f"<p>{esc(result['info']['filename'])} · {esc(result['boq'] or 'Chưa có BOQ độc lập')} · {status}</p><b>{len(data)} đối tượng &nbsp; / &nbsp; {issues} cần xem lại &nbsp; / &nbsp; {len(result['errors'])} lỗi tổng hợp</b>"
    html += (
        "<p>Chỉ cấm block lồng MEP · Đã tách "
        + str(len(result["policy"]["excluded"]))
        + " lượt Xref · "
        + str(result["policy"]["other_edges"])
        + " quan hệ lồng ngoài diện nhận diện MEP.</p>"
    )
    html += "<p class=bad>" + esc(" · ".join(result["errors"])) + "</p>"
    html += "<p>Sơ đồ XY dựng từ DXF. Chấm tròn là điểm chèn block. Số đo giữ nguyên đơn vị bản vẽ. Mã @ là thứ tự đọc khi thiếu handle.</p>"
    for i, title in enumerate(
        [
            "01  /  Vị trí gốc",
            "02  /  Kết quả nhận diện",
            "03  /  Chồng tọa độ BOQ lên vị trí gốc",
            "04  /  Vị trí cần kiểm tra",
        ]
    ):
        svg = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 900 280"><rect width="900" height="280" fill="#10283c"/>'
        for r in data:
            if not r["points"] or (i == 3 and not r["issue"]):
                continue
            x, y = xy(r["points"][0])
            color = (
                "#c6d8e2"
                if i == 0
                else "#ff916f"
                if r["issue"]
                else "#58dfc2"
                if result["boq"]
                else "#79c9ff"
            )
            label = esc(r["attrs"].get("NO", r["id"]))
            line = " ".join("%.3f,%.3f" % xy(p) for p in r["points"])
            svg += f"<g><title>{esc(str(r['issue'] or r['layer']))}</title>"
            for col, size in [("#fff", 8), (color, 4)] if i == 2 else [(color, 4)]:
                if len(r["points"]) == 1:
                    svg += f'<circle cx="{x}" cy="{y}" r="{size + 4}" fill="{col}"/>'
                else:
                    svg += f'<polyline points="{line}" fill="none" stroke="{col}" stroke-width="{size}"/>'
            if len(data) < 60:
                svg += f'<text x="{x}" y="{y - 18}" text-anchor="middle" font-family="Arial" font-size="15" fill="{color}">{label}</text>'
            svg += "</g>"
        if i in (2, 3):
            flagged = {r["id"] for r in data if r["issue"]}
            known = {r["id"] for r in data}
            for ident, rows in result["reference"].items():
                if i == 3 and ident in known and ident not in flagged:
                    continue
                for j, item in enumerate(rows[:6]):
                    x, y = xy(item["pt"])
                    svg += f'<circle cx="{x}" cy="{y}" r="{15 + j * 5}" stroke="#ffd568" stroke-width="2" fill="none"/>'
        if i == 3 and not issues and not result["errors"]:
            svg += '<text x="450" y="145" text-anchor="middle" fill="white">Không có đối tượng nguồn bị gắn cờ</text>'
        svg += "</svg>"
        (out / f"{i + 1}.svg").write_text(svg, encoding="utf8")
        html += f"<article><h2>{title}</h2>{svg}</article>"
    html += "<p>Xanh lam · đã đọc &nbsp; Xanh lục · khớp BOQ &nbsp; Cam · cần kiểm tra. Vòng vàng thể hiện tọa độ BOQ (tối đa 6 vòng mỗi ID). So sánh điểm đầu, không kiểm toàn bộ biên dạng.</p><table><tr><th>ID<th>Layer<th>Đối tượng<th>Lượng gốc<th>Kết quả"
    passed = bool(result["boq"] and not issues and not result["errors"])
    result["status"] = "FIELDS_MATCH" if passed else "HOLD"
    with (out / ("checked.csv" if passed else "review-only.csv")).open(
        "w", encoding="utf-8-sig", newline=""
    ) as f:
        writer = csv.writer(f)
        writer.writerow("id type name layer x y qty".split())
        for r in data:
            qty = r["length"] if r["length"] is not None else 1 if r["type"] == "INSERT" else ""
            vals = [r["id"], r["type"], r["name"], r["layer"], *(r["points"] or [["", ""]])[0], qty]
            writer.writerow(
                [
                    "'" + s
                    if isinstance(s, str)
                    and s.lstrip().startswith(("=", "+", "-", "@"))
                    and not s.removeprefix("@").isdigit()
                    else s
                    for s in vals
                ]
            )
            html += "<tr>" + "".join(
                "<td>" + esc(str(v))
                for v in [
                    r["id"],
                    r["layer"],
                    r["name"] or r["type"],
                    qty,
                    r["issue"] or ("Khớp" if result["boq"] else "Đã đọc"),
                ]
            )
    html += "</table><p>SHA-256 · <code>" + result["sha256"] + "</code></p></html>"
    (out / "index.html").write_text(html, encoding="utf8")
    (out / "audit.json").write_text(
        json.dumps(result, ensure_ascii=False, indent=2, allow_nan=False), encoding="utf8"
    )


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("dxf", type=Path)
    p.add_argument("out", type=Path)
    p.add_argument("--boq", type=Path)
    a = p.parse_args()
    res = verify(a.dxf, a.boq)
    a.out.mkdir(parents=True, exist_ok=False)
    report(res, a.out)
    if res["blocked"]:
        print("BLOCKED")
        raise SystemExit(2)
    print(res["status"])
    if res["status"] != "FIELDS_MATCH":
        raise SystemExit(3)
