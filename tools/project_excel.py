"""Bảng rà soát từ các CSV của MepClean."""

import csv
import json
import re
from collections import Counter


def quantities(notes):
    pattern = re.compile(
        r"Khối lượng ống tầng (\d+)[^:]*:\s*(\d+) đốt[^,\n]*,\s*(\d+(?:,\d+)?) m,\s*(\d+(?:,\d+)?) m²[^\n]*?;\s*(\d+) co\b",
        re.I,
    )
    for note in notes:
        for floor, ducts, length, area, parts in pattern.findall(note["Text"]):
            yield (
                floor,
                int(ducts),
                int(parts),
                float(length.replace(",", ".")),
                float(area.replace(",", ".")),
                note["Handle"],
            )


def export(folder, project, label, drawing, evidence=((), ())):
    from openpyxl import Workbook
    from openpyxl.styles import Alignment, Font, PatternFill
    from openpyxl.utils import get_column_letter

    report = folder / "kiem-tra"
    summary = json.loads((report / "tong-quan.json").read_text(encoding="utf8"))

    def read(name):
        with (report / (name + ".csv")).open(encoding="utf-8-sig", newline="") as stream:
            table = csv.DictReader(stream)
            return table.fieldnames, list(table)

    def sheet(book, title, headers, rows, info):
        ws = book.create_sheet(title)
        ws.sheet_view.showGridLines = False
        for i, line in enumerate([f"{project}   /   {label}     •     {title}", info], 1):
            ws.merge_cells(start_row=i, start_column=1, end_row=i, end_column=len(headers))
            ws.cell(i, 1, line)
            ws.row_dimensions[i].height = 32
        ws.append(headers)
        for row in rows:
            ws.append(row)
        widths = [max(14, len(s) + 3) for s in headers]
        fonts = [
            Font(name="Calibri", bold=k > 0, size=13 if k == 2 else 11, color="FFFFFF" if k else "15334A")
            for k in range(3)
        ]
        fills = {}
        wrap = Alignment(vertical="center", wrap_text=True)
        for i, row in enumerate(ws.iter_rows(), 1):
            bg = (
                "15334A"
                if i == 1
                else "975409"
                if i == 2
                else "006A70"
                if i == 3
                else "EBF4F5"
                if i % 2 == 0
                else "FFFFFF"
            )
            if bg not in fills:
                fills[bg] = PatternFill("solid", fgColor=bg)
            for j, c in enumerate(row):
                if c.data_type == "f":
                    c.data_type = "s"
                c.font = fonts[2 if i == 1 else 1 if i <= 3 else 0]
                c.fill = fills[bg]
                c.alignment = wrap
                if isinstance(c.value, float):
                    c.number_format = '0.00"%"' if headers[j].startswith("%") else "#,##0.000"
                if i > 3:
                    widths[j] = max(widths[j], min(60, len(str(c.value)) + 2))
            if i > 3:
                ws.row_dimensions[i].height = min(
                    400, 18 * max(1 + len(str(c.value)) // widths[j] for j, c in enumerate(row))
                )
        for j, width in enumerate(widths, 1):
            ws.column_dimensions[get_column_letter(j)].width = max(width, 110 // len(headers))
        ws.freeze_panes = "B4"
        ws.auto_filter.ref = f"A3:{get_column_letter(len(headers))}{ws.max_row}"
        ws.print_title_rows = "1:3"
        ws.page_setup.orientation = "landscape"
        ws.sheet_properties.pageSetUpPr.fitToPage = True
        ws.page_setup.fitToHeight = 0
        ws.page_setup.fitToWidth = 1

    def raw(book, name, title, info, pattern=None):
        fields, rows = read(name)

        def value(key, val):
            if key in {
                "X",
                "Y",
                "Z",
                "Delta",
                "DrawnLength",
                "Geometry",
                "Measurement",
                "Expected",
                "Objects",
                "PossiblePairs",
            } and re.fullmatch(r"-?\d+(\.\d+)?", val):
                return float(val)
            return val

        sheet(
            book,
            title,
            fields,
            (
                [value(k, r[k]) for k in fields]
                for r in rows
                if not pattern or pattern.search(" ".join(r.values()))
            ),
            info,
        )

    notes = read("ghi-chu")[1]
    marks = read("doi-chieu-so")[1]
    counts = Counter(r["Floor"] for r in marks)
    main = Workbook()
    main.remove(main.active)
    for title, headers, rows, info in evidence[0]:
        sheet(main, title, headers, rows, info)
    if "Tỷ lệ ghép" in main.sheetnames:
        main.active = main["Tỷ lệ ghép"]
    data = []
    for floor, ducts, parts, length, area, handle in quantities(notes):
        count = counts.get(floor)
        data.append(
            [
                floor,
                ducts,
                parts,
                length,
                area,
                count,
                count - ducts - parts if count is not None else None,
                handle,
            ]
        )
    for floor in sorted(set(counts) - {r[0] for r in data}):
        data.append([floor, None, None, None, None, counts[floor], None, None])
    sheet(
        main,
        "Theo tầng",
        [
            "Tầng",
            "Đốt ghi chú",
            "Phụ kiện",
            "Dài (m)",
            "Tôn ống (m²)",
            "Cặp nhãn",
            "Cặp − đốt − PK",
            "Handle",
        ],
        sorted(data, key=lambda r: r[0]) or [[label, "Chưa ghép được"]],
        "CHỜ RÀ   •   Số theo ghi chú. Cặp nhãn chỉ dùng đối chiếu. Ô trống chưa có dữ liệu.",
    )
    sheet(
        main,
        "Theo hệ",
        ["Tầng", "Hệ", "Cặp nhãn"],
        ([f, s, n] for (f, s), n in sorted(Counter((r["Floor"], r["System"]) for r in marks).items())),
        "Mỗi cặp gồm bản tổng và bản hệ. Không cộng hai lần.",
    )
    sheet(
        main,
        "Nguồn",
        ["Hạng mục", "Giá trị", "Cách kiểm"],
        [
            ["DWG", drawing, "Xem manifest.json"],
            ["Đơn vị", summary["units"], "Xác minh tỷ lệ theo vùng"],
            ["Model", summary["model"], "Số đối tượng trực tiếp"],
            ["DIM", summary["dimensions"], "So Geometry và Measurement"],
            *[[k, v, "Xem Ưu tiên"] for k, v in summary["priority"].items()],
        ],
        "Kiểm bản in Model, phạm vi tầng và các mặt cắt trước khi chốt.",
    )
    for name, title, info in [
        ("doi-chieu-so", "Cặp nhãn", "Tra Master và Copy theo Handle."),
        ("so-can-ra", "Chưa ghép", "Kiểm số chưa ghép và vùng trùng."),
        ("uu-tien", "Ưu tiên", "Kiểm từng cờ tại Handle tương ứng."),
        ("dim", "DIM", "Chú ý ghi đè chữ, hệ số đo, cao độ và làm tròn."),
        ("tim-tuyen", "Tim tuyến", "Chiều dài nét vẽ theo đơn vị DWG. Kiểm trùng và phần đứng."),
        ("block-dong", "Block động", "Tham số theo từng Handle. Một block có thể có nhiều dòng."),
        ("thong-ke", "Thống kê", "Số đối tượng theo layer. Loại hình minh họa và bản lặp."),
        ("ghi-chu", "Ghi chú", "Đọc điều kiện tính, ngoại lệ và phạm vi."),
    ]:
        raw(main, name, title, info)
    main.save(folder / "excel" / f"Bảng Khối Lượng - {label}.xlsx")
    aux = Workbook()
    aux.remove(aux.active)
    for title, headers, rows, info in evidence[1]:
        sheet(aux, title, headers, rows, info)
    if "Cơ sở" in aux.sheetnames:
        aux.active = aux["Cơ sở"]
    pattern = re.compile(
        r"treo|nẹp|bu\s*lông|bích|ty ren|gioăng|đai ốc|hanger|support|flange|gasket|bolt", re.I
    )
    supports = read("gia-treo")[1]
    sheet(
        aux,
        "Vật tư phụ",
        ["Hạng mục", "Dấu hiệu", "Đơn vị", "Căn cứ cần xác nhận"],
        [
            ["Giá treo", len(supports) or None, "block", "Kiểm block SP và vùng lặp"],
            [
                "Vị trí treo",
                sum(int(r["PossiblePairs"]) for r in supports)
                if supports and all(r["PossiblePairs"] for r in supports)
                else None,
                "cặp hình học",
                "Xác nhận từng cặp trên mặt bằng và mặt cắt",
            ],
            ["Ty ren", None, "m", "Chiều cao từng ty và số ty mỗi giá"],
            ["Thanh đỡ", None, "m", "Bề rộng và phần dư mỗi bên"],
            ["Bu lông, đai ốc", None, "bộ", "Kiểu bích, số góc và chi tiết liên kết"],
            ["Nẹp, gioăng", None, "m", "Chu vi và số mối nối thực tế"],
        ],
        "Toàn Model gồm vùng phụ. Xem Cơ sở theo khung. Không cộng bảng này vào số đã lọc.",
    )
    raw(aux, "gia-treo", "Giá treo", "Kiểm PossiblePairs theo Handle. Không tự quy đổi thành số bộ.")
    raw(aux, "mui-ten", "Chỉ dẫn", "Đối chiếu điểm mũi tên với cấu tạo.")
    raw(aux, "ghi-chu", "Ghi chú liên quan", "Lọc theo từ khóa. Rà lại ghi chú gốc.", pattern)
    raw(
        aux, "thong-ke", "Ứng viên", "Các layer và block có từ khóa vật tư phụ. Kiểm trước khi tính.", pattern
    )
    aux.save(folder / "excel" / "Bảng Khối Lượng Vật Tư Phụ.xlsx")
