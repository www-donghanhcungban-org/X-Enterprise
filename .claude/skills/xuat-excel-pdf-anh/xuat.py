"""Xuất file Excel ra PDF rồi ra ảnh PNG, khổ A3/A4, chia trang đều. Không sửa file gốc.

python xuat.py "<file.xlsx>" [--kho A4 A3] [--ngang] [--sheet TÊN ...] [--tieu-de "TÊN=6:7"]
               [--ra <thư mục>] [--dpi 200]
"""

import argparse
import math
import re
import shutil
import sys
import tempfile
from pathlib import Path

import fitz
import win32com.client

PAPER = {"A4": (595.3, 841.9, 9), "A3": (841.9, 1190.6, 8)}
LEFT = RIGHT = 20
TOP, BOTTOM, FOOT = 24, 34, 14
MAX_COL = 46  # bề rộng tối đa khi nới cột cuối (cột ghi chú)


def blank(v):
    return v is None or v == ""


def grid(ws, rows, cols):
    v = ws.Range(ws.Cells(1, 1), ws.Cells(rows, cols)).Value
    if not isinstance(v, tuple):
        v = ((v,),)
    return v


def area(ws):
    """Vùng in có sẵn, không có thì vùng dùng; cắt dòng và cột trống ở cuối."""
    if ws.PageSetup.PrintArea:
        r = ws.Range(ws.PageSetup.PrintArea).Areas(1)
    else:
        r = ws.UsedRange
    last_row = r.Row + r.Rows.Count - 1
    last_col = r.Column + r.Columns.Count - 1
    data = grid(ws, last_row, last_col)
    while last_row > 1 and all(blank(v) for v in data[last_row - 1]):
        last_row -= 1
    while last_col > 1 and all(blank(data[i][last_col - 1]) for i in range(last_row)):
        last_col -= 1
    return last_row, last_col, grid(ws, last_row, last_col)


def find_titles(ws, data):
    """Dòng tiêu đề bảng: dòng đầu có từ 4 ô chữ, kéo theo các ô gộp dọc."""
    for i, row in enumerate(data[:20], 1):
        texts = [k for k, v in enumerate(row, 1) if isinstance(v, str) and v.strip()]
        if len(texts) >= 4 and all(blank(v) or isinstance(v, str) for v in row):
            end = i
            for k in texts:
                m = ws.Cells(i, k).MergeArea
                end = max(end, m.Row + m.Rows.Count - 1)
            return i, end
    return None


def fit_text(ws, data, titles):
    """Nới cột và chiều cao dòng để chữ không bị cắt. Chỉ tăng, không giảm."""
    rows, cols = len(data), len(data[0])
    hidden_col = [ws.Columns(k).Hidden for k in range(1, cols + 1)]
    visible = [k for k in range(cols) if not hidden_col[k]]
    last = visible[-1]
    width = {k: ws.Columns(k + 1).ColumnWidth for k in visible}

    longest = max(
        (len(part) for row in data if isinstance(row[last], str) for part in row[last].split("\n")), default=0
    )
    if longest > width[last] * 1.1:
        # bảng đã rộng thì nới ít, để chữ trên giấy không bị thu quá nhỏ
        cap = MAX_COL if sum(width.values()) < 150 else 30
        width[last] = max(width[last], min(cap, longest))
        ws.Columns(last + 1).ColumnWidth = width[last]
    if titles:
        for i in range(titles[0], titles[1] + 1):
            for k in visible:
                v = data[i - 1][k]
                if isinstance(v, str) and "\n" not in v and not ws.Cells(i, k + 1).MergeCells:
                    need = len(v) * 1.15
                    if width[k] < need <= width[k] + 6:
                        width[k] = need
                        ws.Columns(k + 1).ColumnWidth = need

    first = titles[1] if titles else 0
    for i in range(first + 1, rows + 1):
        row = data[i - 1]
        long_cells = []
        for k in visible:
            v = row[k]
            if not isinstance(v, str) or not v:
                continue
            nxt = next((n for n in visible if n > k), None)
            blocked = nxt is None or not blank(row[nxt])
            if "\n" in v or (blocked and len(v) > width[k] * 1.1):
                long_cells.append((k, v))
        if not long_cells or ws.Rows(i).Hidden:
            continue
        height = ws.Rows(i).RowHeight
        need = height
        for k, v in long_cells:
            cell = ws.Cells(i, k + 1)
            if cell.MergeCells:
                continue
            size = cell.Font.Size or 11
            per_line = max(1.0, width[k] * 11 / size)
            lines = sum(max(1, math.ceil(len(p) / per_line)) for p in v.split("\n"))
            cell.WrapText = True
            need = max(need, lines * size * 1.4 + 6)
        if need > height:
            ws.Rows(i).RowHeight = min(409, need)


def split(heights, bad, cap_first, cap_next):
    """Quy hoạch động: ít trang nhất, các trang cao gần bằng nhau, không ngắt sau dòng đề mục."""
    n = len(heights)
    pages = max(1, 1 + math.ceil(max(0, sum(heights) - cap_first) / cap_next))
    while pages <= n:
        target = sum(heights) / pages
        best = [[math.inf] * (n + 1) for _ in range(pages + 1)]
        back = [[0] * (n + 1) for _ in range(pages + 1)]
        best[0][0] = 0
        for p in range(1, pages + 1):
            cap = cap_first if p == 1 else cap_next
            for end in range(1, n + 1):
                h = 0
                for start in range(end - 1, -1, -1):
                    h += heights[start]
                    if h > cap and start < end - 1:
                        break
                    cost = best[p - 1][start] + (h - target) ** 2
                    if end < n and bad[end - 1]:
                        cost += 1e9
                    if cost < best[p][end]:
                        best[p][end], back[p][end] = cost, start
        if best[pages][n] < 1e9:
            starts, end = [], n
            for p in range(pages, 0, -1):
                end = back[p][end]
                starts.append(end)
            return starts[::-1]
        pages += 1
    raise SystemExit("Không chia được trang")


def safe(name):
    return re.sub(r'[<>:"/\\|?*]', "_", name)


def export(xl, copy, paper, args, titles_arg, out_root):
    out = out_root / f"Ảnh {paper}"
    out.mkdir(parents=True, exist_ok=True)
    page_w, page_h, code = PAPER[paper]
    if args.ngang:
        page_w, page_h = page_h, page_w
    wb = xl.Workbooks.Open(str(copy), UpdateLinks=0, ReadOnly=True)
    try:
        sheets = [
            ws for ws in wb.Worksheets if ws.Visible == -1 and (not args.sheet or ws.Name in args.sheet)
        ]
        for ws in sheets:
            if xl.WorksheetFunction.CountA(ws.Cells) == 0:
                continue
            last_row, last_col, data = area(ws)
            titles = titles_arg.get(ws.Name) or find_titles(ws, data)
            fit_text(ws, data, titles)
            width = ws.Range(ws.Cells(1, 1), ws.Cells(1, last_col)).Width
            zoom = max(10, min(100, int((page_w - LEFT - RIGHT) / width * 100) - 1))
            cap = (page_h - TOP - BOTTOM - FOOT) / (zoom / 100) * 0.98
            rows = [i for i in range(1, last_row + 1) if not ws.Rows(i).Hidden and ws.Rows(i).Height > 0]
            heights = [ws.Rows(i).Height for i in rows]
            title_h = sum(ws.Rows(i).Height for i in range(titles[0], titles[1] + 1)) if titles else 0
            bad = []
            for i in rows:
                filled = [v for v in data[i - 1][:6] if not blank(v)]
                head = bool(titles) and i <= titles[1]
                head = head or (len(filled) == 1 and isinstance(filled[0], str))
                head = head or ws.Cells(i, min(3, last_col)).Font.Bold is True and bool(filled)
                bad.append(head)
            starts = split(heights, bad, cap, cap - title_h)

            ws.ResetAllPageBreaks()
            ps = ws.PageSetup
            ps.PrintArea = ws.Range(ws.Cells(1, 1), ws.Cells(last_row, last_col)).Address
            ps.PrintTitleRows = f"${titles[0]}:${titles[1]}" if titles else ""
            ps.PaperSize = code
            ps.Orientation = 2 if args.ngang else 1
            ps.Zoom = zoom
            ps.LeftMargin, ps.RightMargin = LEFT, RIGHT
            ps.TopMargin, ps.BottomMargin = TOP, BOTTOM
            ps.HeaderMargin, ps.FooterMargin = 0, 14
            ps.CenterHorizontally = True
            ps.LeftHeader = ps.CenterHeader = ps.RightHeader = ""
            ps.LeftFooter = ps.CenterFooter = ""
            ps.RightFooter = "&8Trang &P/&N"
            for start in starts[1:]:
                ws.HPageBreaks.Add(Before=ws.Rows(rows[start]))

            name = safe(ws.Name)
            pdf = out / f"{name}.pdf"
            ws.ExportAsFixedFormat(0, str(pdf), IgnorePrintAreas=False)
            for old in out.glob("*.png"):
                if re.fullmatch(re.escape(name) + r" - trang \d+\.png", old.name):
                    old.unlink()
            with fitz.open(pdf) as doc:
                for i, page in enumerate(doc, 1):
                    page.get_pixmap(dpi=args.dpi).save(out / f"{name} - trang {i:02d}.png")
                note = "" if doc.page_count == len(starts) else f" (dự kiến {len(starts)}: CẦN KIỂM)"
                print(f"{paper} | {ws.Name} | tỷ lệ {zoom}% | {doc.page_count} trang{note} | {out}")
    finally:
        wb.Close(False)


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("file", type=Path)
    ap.add_argument("--kho", nargs="+", choices=PAPER, default=["A4"])
    ap.add_argument("--ngang", action="store_true", help="giấy ngang (mặc định dọc)")
    ap.add_argument("--sheet", nargs="+")
    ap.add_argument("--tieu-de", action="append", default=[], help='"Tên sheet=6:7"')
    ap.add_argument("--ra", type=Path)
    ap.add_argument("--dpi", type=int, default=200)
    args = ap.parse_args()
    src = args.file.resolve(strict=True)
    titles = {}
    for item in args.tieu_de:
        sheet, rows = item.rsplit("=", 1)
        a, _, b = rows.partition(":")
        titles[sheet] = (int(a), int(b or a))
    with tempfile.TemporaryDirectory() as tmp:
        copy = Path(tmp) / ("ban-sao" + src.suffix)
        shutil.copyfile(src, copy)
        xl = win32com.client.DispatchEx("Excel.Application")
        xl.Visible = False
        xl.DisplayAlerts = False
        xl.AutomationSecurity = 3  # không chạy macro
        try:
            for paper in args.kho:
                export(xl, copy, paper, args, titles, (args.ra or src.parent).resolve())
        finally:
            xl.Quit()


if __name__ == "__main__":
    main()
