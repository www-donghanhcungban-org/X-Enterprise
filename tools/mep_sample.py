"""Tạo hai nguồn giả M1 trong thư mục riêng cho từng lần chạy."""

import hashlib
import json
from contextlib import contextmanager
from pathlib import Path
from tempfile import TemporaryDirectory

from openpyxl import Workbook, load_workbook

SCOPE = ("DEMO", "F1", "FAD", "mm")
HEADERS = ("Width", "Height", "Length", "System", "Qty")


def _required(value, at):
    if value is None or value == "":
        raise ValueError(f"{at}: ô trống")
    if isinstance(value, str) and value.startswith("="):
        raise ValueError(f"{at}: công thức chưa xác minh")
    return value


def _positive(value, at):
    _required(value, at)
    if type(value) is int and value == 0:
        raise ValueError(f"{at}: bằng 0")
    if type(value) is not int or value < 1:
        raise ValueError(f"{at}: cần số nguyên dương")
    return value


def read_sample(cad, order, *, sheet=None):
    """Chỉ nhận mẫu DEMO. Dừng cả lần đối soát nếu có dòng chưa xác minh."""
    data = json.loads(cad.read_bytes())
    if not isinstance(data, dict) or data.get("scope") != list(SCOPE):
        raise ValueError("CAD: ngoài phạm vi DEMO/F1/FAD/mm")
    if _positive(data.get("version"), "version") != 1 or _positive(data.get("tolerance"), "tolerance") != 5:
        raise ValueError("CAD: sai phiên bản hoặc dung sai")
    parts = data.get("parts")
    if not isinstance(parts, list) or not parts:
        raise ValueError("CAD: thiếu danh sách thân ống")
    seen = set()
    for pos, part in enumerate(parts, 1):
        if not isinstance(part, dict) or part.get("group") != SCOPE[2]:
            raise ValueError(f"CAD {pos}: ngoài phạm vi")
        handle = part.get("handle")
        if not isinstance(handle, str) or not handle.strip() or handle != handle.strip():
            raise ValueError(f"CAD {pos}: handle không hợp lệ")
        for key in ("idx", "width", "height", "length"):
            _positive(part.get(key), f"{handle}.{key}")
        identity = (handle.upper(), part["idx"])
        if identity in seen:
            raise ValueError(f"CAD: trùng {identity}")
        seen.add(identity)

    book = load_workbook(order, data_only=False, keep_links=False)
    try:
        if sheet is None:
            if book.sheetnames != ["DonHang"]:
                raise ValueError("Cần chọn đúng sheet đơn hàng")
            sheet = "DonHang"
        if sheet not in [ws.title for ws in book.worksheets]:
            raise ValueError("Không tìm thấy sheet đơn hàng")
        ws = book[sheet]

        def cell(at):
            return _required(ws[at].value, f"{sheet}!{at}")

        for col, expected in zip("ABCD", SCOPE, strict=True):
            if cell(col + "1") != expected:
                raise ValueError(f"{sheet}!{col}1: ngoài phạm vi")
        for col, expected in zip("ABCDE", HEADERS, strict=True):
            if cell(col + "4") != expected:
                raise ValueError(f"{sheet}!{col}4: sai tiêu đề")
        rows = []
        for line in range(5, ws.max_row + 1):
            if cell(f"D{line}") != SCOPE[2]:
                raise ValueError(f"{sheet}!D{line}: ngoài phạm vi")
            row = {}
            for col, key in zip("ABCE", ("width", "height", "length", "qty"), strict=True):
                at = f"{col}{line}"
                row[key] = _positive(cell(at), f"{sheet}!{at}")
            rows.append(dict(row, line=line, group=SCOPE[2], kind="Thân", issue="", sheet=sheet))
        if not rows:
            raise ValueError(f"{sheet}: không có dòng đơn hàng")
        return parts, rows
    finally:
        book.close()


@contextmanager
def sample():
    with TemporaryDirectory(prefix="xe-mep-") as folder:
        cad = Path(folder) / "FAD.json"
        order = Path(folder) / "DonHang.xlsx"
        scope = ["DEMO", "F1", "FAD", "mm"]
        parts = [
            dict(handle=handle, idx=1, group="FAD", width=400, height=200, length=length)
            for handle, length in (("H1", 1000), ("H2", 1200))
        ]
        snapshot = dict(version=1, scope=scope, tolerance=5, parts=parts)
        # M1 đã lưu SHA-256 của bản Windows. Cùng mẫu phải cho cùng byte trên cả WSL.
        cad.write_text(json.dumps(snapshot, indent=2), encoding="utf-8", newline="\r\n")
        book = Workbook()
        try:
            sheet = book.active
            sheet.title = "DonHang"
            sheet.append(scope)
            sheet.append([])
            sheet.append([])
            sheet.append(["Width", "Height", "Length", "System", "Qty"])
            for length in (1000, 1500):
                sheet.append([400, 200, length, "FAD", 1])
            book.save(order)
        finally:
            book.close()
        for path in (cad, order):
            digest = hashlib.sha256(path.read_bytes()).hexdigest()
            path.with_suffix(".sha256").write_text(digest + "\n", encoding="ascii")
        yield cad, order
