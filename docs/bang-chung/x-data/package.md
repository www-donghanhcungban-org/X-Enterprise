# T-148 · Gói cài chỉ gồm thành phần được liệt kê (XD07)

02/01/2027 · [PLAN X-Data](../../autopilot/PLAN-x-data.md) · T-148 **chưa hoàn tất**.

## Đã kiểm bằng cây giả trong thư mục tạm

Chạy `.venv/Scripts/python.exe -m unittest tests.test_xdata_package tests.test_release_assets` trên Windows có Inno Setup 6.

- `scripts/build-installer.py` lập danh mục từ tên cố định, tệp khóa phụ thuộc và tệp Git quản lý. Tệp mồi (hồ sơ, mô hình, sao lưu, token, cấu hình) nằm trong thư mục chuẩn bị làm việc dựng dừng.
- Danh mục được so với thư mục chuẩn bị, mục `[Files]` của `installer/xmcp.iss`, nhật ký nén của `iscc` và ZIP bridge.
- Một bài biên dịch bằng `iscc` thật từ cây giả. Tệp `.exe` tạo ra không được chạy.
- `installer/kiem-sau-cai.py` so thư mục cài giả lập với `X-Enterprise-Files-<phiên bản>.json`. Công cụ không sửa bản cài, chỉ ghi biên bản đường dẫn khi có `--ghi-bien-ban`. Lượt `da-go` lấy đường dẫn từ biên bản đó.

## Dựng thử trên mã thật

02/01/2027, bản `1733d00` với `--preview --revit`: rà độc lập chạy lại các hàm kiểm trên thư mục chuẩn bị, 1.840 tệp và kế hoạch cài khớp, ZIP khớp. Bản đó còn đường dẫn máy dựng trong `X-Enterprise.exe`. Đã thêm `DebugType=none`, bước quét và bước dừng khi nguồn khác HEAD. 
Dựng lại trên `1200042` với cùng tham số: các bước so danh mục, quét đường dẫn, nhật ký `iscc` và ZIP đạt, danh sách có 1.843 tệp, `X-Enterprise.exe` không còn đường dẫn máy dựng. Bước ghi mã băm cuối dừng vì thư mục đầu ra còn `XMCP-Setup-0.7.0.exe` của lượt trước. Cần dựng vào thư mục sạch trước khi dùng làm ứng viên phát hành.

## Còn hạn chế

- Family `.rfa` và `KHO-BLOCK-MEP.dwg` trong mã nguồn còn chứa đường dẫn hồ sơ Windows của người tạo, và đi vào gói.
- Chế độ `day-du` không phân biệt cài mới với nâng cấp, nên thiếu `desktop/X-Explorer.exe` sau nâng cấp không bị báo.

## Chưa thử

- Cài, nâng cấp, gỡ, cài lại và kết nối lại trên máy Windows cô lập, rồi chạy `kiem-sau-cai.py` với ba chế độ `sach`, `day-du`, `da-go`. Không chạy trên máy đang dùng ứng dụng.

Chưa có hai mục trên thì không đánh dấu T-148.
