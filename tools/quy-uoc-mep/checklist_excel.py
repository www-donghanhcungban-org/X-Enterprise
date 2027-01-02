"""Thêm cột checklist vào bảng khối lượng Excel: dòng 100% chính xác tick xanh, còn lại tô vàng chờ người kiểm.

    python checklist_excel.py kiem-tra-dong.json

Cần Windows + Excel (pywin32). Sửa tại chỗ từng ô, không tạo lại file. Chỉ ghi các cột J (Kiểm tra) và K (Căn cứ /
việc cần người kiểm tra) cùng những ô khai trong "sua". Màu do định dạng có điều kiện: người kiểm xong chỉ cần chọn
dấu tick ở cột J thì dòng tự hết vàng.

File khai (JSON, để cùng thư mục dự án, KHÔNG để trong repo vì chứa số liệu thật):

    {
      "xlsx": "D:/DuAn/X/KL.xlsx",
      "sheets": {
        "KL_NuocNgung": {
          "dong_cuoi_bang": 20,                  # dòng cuối của bảng (trước dòng chú thích)
          "dong": [
            {"hang": 12, "dat": true,  "ghi_chu": "Đếm 175 khớp bản gốc; cỡ khớp bề rộng cặp nét.",
             "sua": {"H": ""}},                   # tuỳ chọn: đổi ô; "" là xoá (bỏ giả định không có trên bản vẽ)
            {"hang": 8,  "dat": false, "ghi_chu": "Cần kiểm: chưa đối chiếu độc lập."}
          ]
        }
      }
    }

Quy tắc tick (xem chung/QUY-TRINH-BOC-KL.md, mục "Checklist trong file Excel"): chỉ dat=true khi đã có đối chiếu
độc lập khớp tuyệt đối và ghi căn cứ; không chắc thì dat=false.
"""
import json
import sys

TICK = "\u2714"
VANG = 0x99FFFF   # vàng nhạt (BGR)
XANH_NEN = 0xCEEFC6
XANH_CHU = 0x50B000


def tom_tat(dong):
    """(số dòng đạt, tổng dòng)."""
    return sum(1 for d in dong if d.get("dat")), len(dong)


def chu_thich(dong):
    dat, tong = tom_tat(dong)
    return ("Cột Kiểm tra: %s xanh = số liệu 100%% chính xác, đã đối chiếu độc lập. Dòng tô vàng = chưa chắc 100%%, "
            "cần người kiểm tra và xác nhận (chọn %s ở cột Kiểm tra thì dòng hết vàng). "
            "Hiện %d/%d dòng đã kiểm 100%%, %d dòng cần người kiểm tra. "
            "Vật liệu, kiểu nối, nhà sản xuất chỉ ghi khi có trên bản vẽ." % (TICK, TICK, dat, tong, tong - dat))


def ap_dung(spec):
    import win32com.client
    xl = win32com.client.DispatchEx("Excel.Application")  # tiến trình riêng, không đụng file người dùng đang mở
    xl.Visible = False
    xl.DisplayAlerts = False
    wb = xl.Workbooks.Open(spec["xlsx"])
    try:
        for ten, sh in spec["sheets"].items():
            _sheet(wb.Worksheets(ten), sh)
        wb.Save()
    finally:
        wb.Close(False)
        xl.Quit()


def _sheet(ws, sh):
    cuoi = sh["dong_cuoi_bang"]
    ws.Range("I6:I%d" % cuoi).Copy()
    ws.Range("J6:K%d" % cuoi).PasteSpecial(-4122)
    ws.Parent.Application.CutCopyMode = False
    ws.Columns("J").ColumnWidth = 10
    ws.Columns("K").ColumnWidth = 70
    ws.Range("J6").Value = "Kiểm tra"
    ws.Range("K6").Value = "Căn cứ / việc cần người kiểm tra"
    for r in range(7, cuoi + 1):
        ws.Range("J%d" % r).ClearContents()
        ws.Range("K%d" % r).ClearContents()
    for d in sh["dong"]:
        r = d["hang"]
        for col, val in (d.get("sua") or {}).items():
            ws.Range("%s%d" % (col, r)).Value = val if val != "" else None
        ws.Range("J%d" % r).Value = TICK if d.get("dat") else None
        k = ws.Range("K%d" % r)
        k.Value = d.get("ghi_chu", "")
        k.WrapText = True
        k.HorizontalAlignment = -4131
        k.Font.Size = 9
        ws.Range("J%d" % r).HorizontalAlignment = -4108
        ws.Rows(r).RowHeight = max(24, 13 * (1 + len(d.get("ghi_chu", "")) // 78))
    ws.Range("J7:J%d" % cuoi).Font.Name = "Segoe UI Symbol"
    vung = ws.Range("A8:K%d" % cuoi)
    vung.FormatConditions.Delete()
    vang = vung.FormatConditions.Add(2, None, '=AND(ISNUMBER($A8),$J8<>"%s")' % TICK)
    vang.Interior.Color = VANG
    cot = ws.Range("J8:J%d" % cuoi)
    xanh = cot.FormatConditions.Add(2, None, '=$J8="%s"' % TICK)
    xanh.Font.Color = XANH_CHU
    xanh.Font.Bold = True
    xanh.Interior.Color = XANH_NEN
    dv = cot.Validation
    dv.Delete()
    dv.Add(3, 1, 1, TICK)
    dv.IgnoreBlank = True
    dv.InputTitle = "Kiểm tra"
    dv.InputMessage = "Chọn %s khi đã kiểm và xác nhận đúng 100%%." % TICK
    ws.Range("A4:I4").UnMerge()
    ws.Range("A4:K4").Merge()
    ghi_chu = cuoi + 1
    ws.Range("A%d:I%d" % (ghi_chu, ghi_chu)).UnMerge()
    ws.Range("A%d:K%d" % (ghi_chu, ghi_chu)).Merge()
    ws.Range("A%d" % ghi_chu).Value = chu_thich(sh["dong"])
    ws.Range("A%d" % ghi_chu).WrapText = True
    ws.Rows(ghi_chu).RowHeight = 54
    ws.PageSetup.PrintArea = "$A$1:$K$%d" % (cuoi + 6)
    ws.PageSetup.Orientation = 2
    ws.PageSetup.Zoom = False
    ws.PageSetup.FitToPagesWide = 1
    ws.PageSetup.FitToPagesTall = 1


def main(argv=None):
    argv = sys.argv[1:] if argv is None else argv
    if len(argv) != 1:
        print(__doc__.splitlines()[0])
        return 2
    with open(argv[0], encoding="utf8") as f:
        ap_dung(json.load(f))
    print("Đã ghi cột checklist.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
