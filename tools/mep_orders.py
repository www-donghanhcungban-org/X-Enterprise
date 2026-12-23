"""Read local order tables without evaluating formulas. Match within a single scope."""

import csv
import math
import re
from collections import defaultdict

from mep_geometry import kind, norm, system

FIELDS = {
    "qty": "SL|SO LUONG|SL DAT|SL DAT HANG|KHOI LUONG DAT HANG|KL DAT HANG|QTY|QUANTITY|ORDER QTY",
    "code": "MA BOQ|MA|MA VAT TU|CODE|ITEM CODE|SKU",
    "text": "MO TA|TEN VAT TU|QUY CACH|DESCRIPTION|ITEM DESCRIPTION|TEN HANG",
    "width": "RONG|CHIEU RONG|W|WIDTH|R",
    "height": "CAO|CHIEU CAO|H|HEIGHT|C",
    "length": "DAI|CHIEU DAI|L|LENGTH",
    "system": "HE|HE THONG|SYSTEM",
    "scope": "GHI CHU|ZONE|PHAM VI|REMARKS",
    "unit": "DON VI|DVT|UNIT",
}


def header(row, custom):
    if custom.keys() - FIELDS.keys():
        raise ValueError("Tên trường ánh xạ không hợp lệ")
    names = [norm(x or "") for x in row]
    cols = {}
    for field, labels in FIELDS.items():
        allowed = [norm(custom[field])] if field in custom else labels.split("|")
        hits = [
            i
            for i, x in enumerate(names)
            if x in allowed
            or (field in ("width", "height", "length") and x.endswith(" MM") and x[:-3] in allowed)
        ]
        if len(hits) == 1:
            cols[field] = hits[0]
        elif hits:
            cols[field] = None
    if "qty" not in cols or ("text" not in cols and not {"width", "height", "length"} <= cols.keys()):
        return None
    if None in cols.values() or len(set(cols.values())) != len(cols) or custom.keys() - cols.keys():
        raise ValueError("Cột trùng hoặc không rõ. Chỉ định tên cột duy nhất.")
    return cols


def number(v):
    if isinstance(v, bool):
        return None
    if not re.fullmatch(r"\d+(?:\.\d+)?", str(v).strip()):
        return None
    n = float(v)
    return n if math.isfinite(n) and 0 < n <= 1000000 else None


def ambiguous(v, top=math.inf):
    """Chữ "1.110" là 1110 theo cách viết Việt Nam, hoặc 1,11 theo cách viết Anh. Cỡ quá `top` khi đọc kiểu Việt thì rõ là số lẻ."""
    return (
        isinstance(v, str)
        and bool(re.fullmatch(r"\d{1,3}(?:\.\d{3})+", v.strip()))
        and int(v.replace(".", "")) <= top
    )


# "1.200x300" hay "L1.110" trong mô tả: tách số nguyên ra là đọc sai thành 200 hoặc 1.
SPLIT_NUMBER = re.compile(
    r"\d[.,]\d{3}\s*[xX×*]|[xX×*]\s*\d{1,3}[.,]\d{3}(?!\d)|\b[Ll]\s*=?\s*\d{1,3}[.,]\d{3}(?!\d)"
)


def parse(row, cols, idx, profile):
    data = {k: row[i] if i < len(row) else None for k, i in cols.items()}
    text = str(data.get("text") or "").strip()
    code = str(data.get("code") or "")
    q = number(data["qty"])
    sizes = [data.get(k) for k in ("width", "height", "length")]
    unsure = [ambiguous(v, 10000) for v in sizes]
    dims = [None if u else number(v) for u, v in zip(unsure, sizes, strict=True)]
    cells = [s for v in sizes if (s := str(v or "").strip())]
    # Dòng đơn vị "(mm)", dòng mẫu toàn 0, tiêu đề phụ và dòng tổng không phải hàng đặt.
    heading = not q and len(cells) == 1 and not re.match(r"[\d#]", cells[0])
    total = any(norm(s).startswith(("TONG", "CONG", "TOTAL")) for s in cells)
    sized = not heading and not total and any(q or re.search(r"[1-9#]", s) for s in cells)
    d = norm(text)
    label = kind(d)
    straight = d.startswith(("ONG THANG ", "ONG TIEU AM ", "STRAIGHT DUCT ", "DUCT STRAIGHT ")) or d in (
        "ONG THANG",
        "STRAIGHT DUCT",
        "DUCT",
        "ONG GIO",
    )
    if not text and not code and not sized:
        return None
    if data["qty"] in (None, "") and not straight and not sized:
        return None
    m = re.search(r"(?<![\d.,])(\d+)\s*[xX×*]\s*(\d+)\s*[/ -]?\s*[Ll]\s*=?\s*(\d+)(?![\d.,])", text)
    issue = ""
    if m and straight:
        parsed = list(map(int, m.groups()))
        if any(x is not None and x != y for x, y in zip(dims, parsed, strict=True)):
            issue = "Cột và mô tả khác nhau"
        dims = parsed
    # Dòng chỉ có kích thước là thân ống, kể cả khi có ô đọc không ra: phải hiện cờ thay vì lặng lẽ bỏ qua.
    if straight or (not text and (all(dims) or (sized and not code))):
        label = "Thân"
    elif d.startswith("CHAC BA"):
        label = "Nhánh"
    elif d.startswith("ZET "):
        label = "Lượn"
    route = norm(data.get("system") or code)
    aliases = [
        v
        for k, v in profile.get("systems", {}).items()
        if re.search(r"\b" + re.escape(norm(k)) + r"(?=\b|B?\d)", route)
    ]
    sys = aliases[0] if len(aliases) == 1 else system(route) if not aliases else ""
    if "scope" in profile and norm(data.get("scope") or "") != norm(profile["scope"]):
        issue = "Ngoài phạm vi"
    elif (
        ambiguous(data["qty"]) or SPLIT_NUMBER.search(text) or (any(unsure) and (label == "Thân" or not text))
    ):
        issue = "Kiểm dấu chấm trong số"
    elif not q or not q.is_integer():
        issue = "Kiểm SL hoặc công thức"
    elif label == "Thân":
        unit = norm(data.get("unit") or "")
        if unit and unit not in ("ONG", "CAI", "DOT", "PC", "PCS", "EA", "PIECE", "NOS", "NO"):
            issue = "Kiểm đơn vị"
        elif not all(number(x) for x in dims):
            issue = "Thiếu kích thước"
        elif min(dims) < 50:  # Excel kiểu Anh tự đổi "1.110" thành 1,11; đơn ghi theo mét cũng rơi vào đây
            issue = "Kiểm đơn vị kích thước"
        elif not sys:
            issue = "Thiếu hệ"
    elif sized and not text:
        issue = "Thiếu mô tả"
    return dict(
        line=idx,
        code=code,
        text=text,
        qty=int(q) if q and q.is_integer() else None,
        group=sys,
        width=dims[0],
        height=dims[1],
        length=dims[2],
        kind=label,
        issue=issue,
    )


def table(rows, profile):
    cols = None
    out = []
    for idx, row in enumerate(rows, 1):
        if idx > 100000:
            raise ValueError("Cần tách bảng quá lớn")
        if not cols:
            if idx > 100:
                break
            cols = header(row, profile.get("columns", {}))
            if cols and profile.get("scope") and "scope" not in cols:
                raise ValueError("Không tìm thấy cột phạm vi")
            continue
        if (
            "text" in cols
            and cols["text"] < len(row)
            and norm(row[cols["text"]] or "").startswith(("THONG KE DIEN TICH ", "GRAND TOTAL"))
        ):
            break
        if header(row, {}) and any(x is not None for x in row):
            raise ValueError("Có nhiều bảng trên một trang")
        order = parse(row, cols, idx, profile)
        if order:
            out.append(order)
    if not cols:
        return None
    return cols, out


def load_order(path, profile):
    found = []
    if path.suffix.lower() == ".csv":
        with path.open(encoding="utf-8-sig", newline="") as stream:
            dialect = csv.Sniffer().sniff(stream.read(8192), delimiters=",;\t")
            stream.seek(0)
            found = [("CSV", table(csv.reader(stream, dialect), profile))]
    elif path.suffix.lower() == ".xlsx":
        from openpyxl import load_workbook

        wb = load_workbook(path, read_only=True, data_only=True, keep_links=False)
        try:
            for sheet in wb:
                if profile.get("sheet") and sheet.title != profile["sheet"]:
                    continue
                if sheet.sheet_state != "visible":
                    continue
                data = table(sheet.values, profile)
                if data:
                    found.append((sheet.title, data))
        finally:
            wb.close()
    if len(found) != 1 or not found[0][1]:
        raise ValueError("Chọn đúng một trang đơn XLSX hoặc CSV có tiêu đề")
    name, (cols, rows) = found[0]
    if not rows:
        raise ValueError("Không có dòng dữ liệu")
    return name, {k: i + 1 for k, i in cols.items()}, rows


def align(left, right, tolerance):
    # Sorted absolute distance has an order-preserving optimum. Minimize residual after maximizing matches.
    a, b = sorted(left), sorted(right)
    if len(a) * len(b) > 4000000:
        raise ValueError("Tách theo tầng hoặc hệ để giới hạn số cặp")
    prev = [(0, 0.0)] * (len(b) + 1)
    path = []
    for x in a:
        row = [(0, 0.0)]
        move = bytearray(len(b))
        for j, y in enumerate(b, 1):
            value = prev[j]
            if row[-1] > value:
                value = row[-1]
                move[j - 1] = 1
            delta = abs(x[0] - y[0])
            if delta <= tolerance + 1e-6:
                n, c = prev[j - 1]
                if (n + 1, c - delta) >= value:
                    value = n + 1, c - delta
                    move[j - 1] = 2
            row.append(value)
        path.append(move)
        prev = row
    i, j = len(a), len(b)
    result = {}
    while i and j:
        d = path[i - 1][j - 1]
        if d == 2:
            result[a[i - 1]] = b[j - 1]
        if d != 1:
            i -= 1
        if d != 0:
            j -= 1
    return result


def match(rows, parts, tolerance):
    orders = defaultdict(list)
    drawn = defaultdict(list)
    count = 0
    for r in rows:
        if r["kind"] != "Thân" or r["issue"]:
            continue
        count += r["qty"]
        if count > 100000:
            raise ValueError("Kiểm lại số lượng đơn")
        orders[r["group"], round(r["width"])].extend((r["length"], r["line"], i + 1) for i in range(r["qty"]))
    for p in parts:
        # Sorting identical modules by floating-point residue changes their trace IDs.
        drawn[p["group"], round(p["width"])].append((round(p["length"], 6), p["handle"], p["idx"]))
    links = []
    excess = []
    for key in sorted(orders.keys() | drawn.keys()):
        pairs = align(orders[key], drawn[key], tolerance)
        used = set(pairs.values())
        for x in orders[key]:
            matches = sum(abs(y[0] - x[0]) <= tolerance + 1e-6 for y in drawn[key])
            links.append((*key, *x, *pairs.get(x, (None, None, None)), matches))
        excess.extend([*key, *y] for y in drawn[key] if y not in used)
    return links, excess


def match_fittings(rows, observed, tol):
    groups = defaultdict(list)
    drawn = defaultdict(list)
    output = []
    if sum(r["qty"] for r in rows if r["kind"] in ("Co", "Chuyển tiết diện") and not r["issue"]) > 100000:
        raise ValueError("Kiểm lại số lượng phụ kiện")
    for r in rows:
        label = r["kind"]
        if r["issue"] or label not in ("Co", "Chuyển tiết diện"):
            continue
        text = r["text"].upper().replace("×", "X")
        dims = re.findall(r"\b(\d+)\s*X\s*(\d+)\b", text)
        value = re.search(r"\b(45|90)\b", text) if label == "Co" else re.search(r"\bL\s*(\d+)", text)
        if not r["group"] or not value or len(dims) < (1 if label == "Co" else 2):
            output.append([r["group"], label, None, None, None, r["line"], None, None, None, "Rà mô tả"])
            continue
        w = int(dims[0][0])
        v = int(dims[1][0]) if len(dims) > 1 else w
        key = r["group"], label, min(w, v), max(w, v)
        groups[key].extend((int(value[1]), r["line"], j + 1) for j in range(r["qty"]))
    for group, label, w, v, value, h in observed:
        drawn[group, label, *sorted((round(w), round(v)))].append((value, h))
    for key in sorted(groups.keys() | drawn.keys()):
        pairs = align(groups[key], drawn[key], tol if key[1] != "Co" else 0)
        used = set(pairs.values())
        for x in groups[key]:
            value, h = pairs.get(x, (None, None))
            output.append([*key, *x, value, h, "Cùng hình chiếu" if h else "Chưa ghép"])
        for value, h in drawn[key]:
            if (value, h) not in used:
                output.append([*key, None, None, None, value, h, "Dư phía DWG"])
    return output
