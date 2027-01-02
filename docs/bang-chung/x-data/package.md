# T-148 · Gói cài chỉ gồm thành phần được liệt kê (XD07)

02/01/2027 · [PLAN X-Data](../../autopilot/PLAN-x-data.md) · T-148 **chưa hoàn tất**.

## Đã kiểm bằng cây giả trong thư mục tạm

Chạy `.venv/Scripts/python.exe -m unittest tests.test_xdata_package tests.test_release_assets` trên Windows có Inno Setup 6.

- `scripts/build-installer.py` lập danh mục từ tên cố định, tệp khóa phụ thuộc và tệp Git quản lý. Tệp mồi (hồ sơ, mô hình, sao lưu, token, cấu hình) nằm trong thư mục chuẩn bị làm việc dựng dừng.
- Danh mục được so với thư mục chuẩn bị, mục `[Files]` của `installer/xmcp.iss`, nhật ký nén của `iscc` và ZIP bridge.
- Một bài biên dịch bằng `iscc` thật từ cây giả. Tệp `.exe` tạo ra không được chạy.
- `installer/kiem-sau-cai.py` so thư mục cài giả lập với `X-Enterprise-Files-<phiên bản>.json`. Công cụ chỉ đọc.

## Chưa thử

- Dựng bộ cài đầy đủ từ mã thật (dotnet publish, Python nhúng) với các bước kiểm mới.
- Cài, nâng cấp, gỡ, cài lại và kết nối lại trên máy Windows cô lập, rồi chạy `kiem-sau-cai.py` với ba chế độ `sach`, `day-du`, `da-go`. Không chạy trên máy đang dùng ứng dụng.

Chưa có hai mục trên thì không đánh dấu T-148.
