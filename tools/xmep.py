"""Đọc báo cáo X-MEP thành bản xem trước có nguồn, không tự duyệt BOQ."""

import argparse
import hashlib
import json
import math
from io import BytesIO
from pathlib import Path
from xml.etree.ElementTree import ParseError
from zipfile import BadZipFile, ZipFile

from openpyxl import load_workbook

EXPORT = ["Block", "ChieuDai", "DienTich", "Dim", "Chu"]
LABEL = "ChieuDaiTheoNhan"
ZONE = "KhoiLuongTheoVung"
HEADERS = {
    "Block": ("STT", "Tên block", "Layer", "Số lượng"),
    "ChieuDai": ("STT", "Layer", "Số đối tượng", "Chiều dài (m)"),
    "DienTich": ("STT", "Layer", "Loại", "Số đối tượng", "Diện tích (m²)"),
    "Dim": ("STT", "Layer", "Loại", "Nội dung", "Số lượng", "Tổng số đo", "Đơn vị"),
    "Chu": ("STT", "Nội dung", "Layer", "X", "Y"),
    LABEL: ("STT", "Layer", "Kích thước", "Số đoạn", "Chiều dài (m)"),
}
EMPTY = {
    "Block": "(không có block)",
    "ChieuDai": "(không có đường)",
    "DienTich": "(không có vùng kín)",
    "Dim": "(không có dim)",
    "Chu": "(không có chữ)",
}
DIM_UNITS = {
    "Thẳng": "m",
    "Chiều dài cung": "m",
    "Bán kính": "m",
    "Đường kính": "m",
    "Góc": "độ",
    "Toạ độ": "",
    "Khác": "",
}


def number(value, *, integer=False, signed=False):
    if type(value) not in (int, float) or abs(value) > 1e100 or not math.isfinite(value):
        raise ValueError("Số không hợp lệ")
    if (not signed and value < 0) or (integer and type(value) is not int):
        raise ValueError("Sai dấu hoặc kiểu số")
    return value


def count(value):
    if number(value, integer=True) == 0:
        raise ValueError("Số lượng phải dương")
    return value


def text(value):
    if not isinstance(value, str) or not value.strip():
        raise ValueError("Thiếu tên hoặc nhãn")
    return value


def check_sum(total, parts):
    # Chỉ phép cộng nhiều dòng mới có sai số do làm tròn từng dòng và tổng.
    total = number(total)
    if len(parts) < 2:
        matches = total == sum(parts)
    else:
        matches = abs(total - math.fsum(parts)) <= (len(parts) + 1) * 0.0005 + 1e-9
    if not matches:
        raise ValueError("Tổng số đo không khớp")


def check_total(sheet, row, items):
    if not items or sheet in ("Chu", ZONE):
        raise ValueError("Dòng tổng không có dữ liệu")
    index = {"Block": 3, "ChieuDai": 2, "DienTich": 3, "Dim": 4, LABEL: 3}[sheet]
    if any(v not in (None, "") for v in row[2:index]) or count(row[index]) != sum(r["count"] for r in items):
        raise ValueError("Sai dòng tổng hoặc tổng số lượng")
    if sheet == "Dim":
        if row[6] != "m (dim thẳng)":
            raise ValueError("Sai đơn vị tổng DIM")
        check_sum(row[5], [r["measurement"] for r in items if r["kind"] == "Thẳng"])
    elif sheet != "Block":
        field = "square_metres" if sheet == "DienTich" else "metres"
        check_sum(row[-1], [r[field] for r in items])


def zone_item(header, row):
    name, unit = text(row[1]), row[2]
    prefix = {"cái": "Block: ", "m": "Dài: "}.get(unit)
    if not prefix or not name.startswith(prefix) or not name[len(prefix) :].strip():
        raise ValueError("Sai đơn vị hoặc tên vùng")
    values = [0 if v in (None, "") else number(v, integer=unit == "cái") for v in row[3:-1]]
    total = number(row[-1], integer=unit == "cái")
    if unit == "m":
        check_sum(total, values)
    elif total != sum(values):
        raise ValueError("Tổng vùng không khớp")
    return dict(name=name, unit=unit, zones=dict(zip(header[3:-1], values, strict=True)), total=total)


def detail(sheet, header, row):
    if sheet == ZONE:
        return zone_item(header, row)
    if sheet == "Chu":
        return dict(
            text=text(row[1]),
            layer=text(row[2]),
            x=number(row[3], signed=True),
            y=number(row[4], signed=True),
        )
    if sheet == "Block":
        return dict(block=text(row[1]), layer=text(row[2]), count=count(row[3]))
    layer = text(row[1])
    if sheet == "Dim":
        kind, unit = text(row[2]), row[6] if row[6] is not None else ""
        if DIM_UNITS.get(kind) != unit or (not unit and row[5] not in (None, "")):
            raise ValueError("Sai đơn vị DIM")
        return dict(
            layer=layer,
            kind=kind,
            text=text(row[3]),
            count=count(row[4]),
            measurement=number(row[5]) if unit else None,
            unit=unit,
        )
    if sheet == "DienTich":
        return dict(layer=layer, kind=text(row[2]), count=count(row[3]), square_metres=number(row[4]))
    item = dict(layer=layer, count=count(row[-2]), metres=number(row[-1]))
    if sheet == LABEL:
        item["label"] = text(row[2])
    return item


def read_sheet(ws):
    sheet = ws.title
    if ws.sheet_state != "visible":
        raise ValueError(f"{sheet}: sheet ẩn")
    # Bản xuất CAD không ghi dimension, Excel có thể ghi cả những ô trống cuối dòng.
    ws.reset_dimensions()
    header_line = 2 if sheet in (LABEL, ZONE) else 1
    result = []
    group_start = 0
    closed = set()
    ended = False
    header = ()
    for line, cells in enumerate(ws.iter_rows(), 1):
        try:
            if ended or not cells or any(c.data_type in ("f", "e") for c in cells):
                raise ValueError("Dòng trống, dữ liệu sau tổng, lỗi hoặc công thức")
            row = tuple(c.value for c in cells)
            if line < header_line:
                text(row[0])
                if any(v not in (None, "") for v in row[1:]):
                    raise ValueError("Sai tiêu đề báo cáo")
                continue
            if line == header_line:
                header = row
                if sheet == ZONE:
                    if (
                        len(header) < 6
                        or header[:3] != ("STT", "Hạng mục", "Đơn vị")
                        or header[-2:] != ("Ngoài vùng", "Tổng")
                        or len({text(h).strip().casefold() for h in header}) != len(header)
                    ):
                        raise ValueError("Sai cột vùng")
                elif header != HEADERS[sheet]:
                    raise ValueError("Sai tiêu đề")
                continue
            if (
                row[0] in (None, "")
                and sheet in EMPTY
                and not result
                and len(row) >= 2
                and row[1] == EMPTY[sheet]
            ):
                if len(row) > len(header) or any(v not in (None, "") for v in row[2:]):
                    raise ValueError("Có dữ liệu cạnh dòng báo trống")
                ended = True
                continue
            if len(row) != len(header):
                raise ValueError("Thiếu hoặc thừa ô")
            if row[0] in (None, ""):
                if sheet == LABEL and str(row[1]).startswith("Tổng "):
                    group = result[group_start:]
                    if not group or row[1] != "Tổng " + group[0]["layer"]:
                        raise ValueError("Sai tổng theo layer")
                    check_total(sheet, row, group)
                    closed.add(group[0]["layer"])
                    group_start = len(result)
                    continue
                if row[1] != "TỔNG" or (closed and group_start != len(result)):
                    raise ValueError("Thiếu hoặc sai dòng tổng")
                check_total(sheet, row, result)
                ended = True
                continue
            if count(row[0]) != len(result) + 1:
                raise ValueError("Sai số thứ tự")
            item = detail(sheet, header, row)
            if sheet == LABEL and (
                item["layer"] in closed
                or (len(result) > group_start and result[group_start]["layer"] != item["layer"])
            ):
                raise ValueError("Layer lặp hoặc thiếu tổng theo layer")
            result.append(dict(sheet=sheet, line=line, **item))
        except ValueError as exc:
            raise ValueError(f"{sheet}!{line}: {exc}") from exc
    if not ended and (sheet not in ("Chu", ZONE) or not result):
        raise ValueError(f"{sheet}: thiếu dữ liệu hoặc dòng tổng")
    return result


def preview(path, drawing_unit, configured_unit):
    if drawing_unit not in ("mm", "cm", "m") or drawing_unit != configured_unit:
        raise ValueError("Đối chiếu đơn vị bản vẽ với XE_CAIDAT")
    with path.open("rb") as f:
        data = f.read(16 * 1024 * 1024 + 1)
    if len(data) > 16 * 1024 * 1024:
        raise ValueError("Tệp lớn hơn 16 MiB")
    try:
        with ZipFile(BytesIO(data)) as z:
            if sum(x.file_size for x in z.infolist()) > 64 * 1024 * 1024:
                raise ValueError("Tệp giải nén lớn hơn 64 MiB")
            names = [info.filename.casefold() for info in z.infolist()]
            if len(names) != len(set(names)) or "[content_types].xml" not in names:
                raise ValueError("Cấu trúc XLSX thiếu hoặc trùng tệp")
        book = load_workbook(BytesIO(data), read_only=True, data_only=False, keep_links=False)
    except (BadZipFile, KeyError, OSError, ParseError) as exc:
        raise ValueError("Không đọc được tệp XLSX") from exc
    try:
        if book.sheetnames not in (EXPORT, [LABEL], [ZONE]) or len(book.sheetnames) != len(book.worksheets):
            raise ValueError("Không nhận diện được báo cáo X-MEP")
        return {
            "source": path.name,
            "sha256": hashlib.sha256(data).hexdigest(),
            "drawing_unit": drawing_unit,
            "review_required": True,
            "segment_matching": False,
            "ignored": [],
            "rows": [r for name in book.sheetnames for r in read_sheet(book[name])],
        }
    except (BadZipFile, KeyError, OSError, ParseError) as exc:
        raise ValueError("Không đọc được các sheet XLSX") from exc
    finally:
        book.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("file", type=Path)
    parser.add_argument("--drawing-unit", required=True)
    parser.add_argument("--configured-unit", required=True)
    args = parser.parse_args()
    try:
        report = preview(args.file, args.drawing_unit, args.configured_unit)
    except (ValueError, OSError, BadZipFile) as exc:
        parser.error(str(exc))
    print(json.dumps(report, ensure_ascii=False, indent=2))
