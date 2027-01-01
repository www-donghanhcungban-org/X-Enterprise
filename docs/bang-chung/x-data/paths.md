# T-137 · Các đường truy cập X-Data cần kiểm

[Bộ mẫu dùng chung](../../../tests/fixtures/xdata/scope.json) dùng đường dẫn tương đối dấu / dưới gốc. Chuỗi rỗng chỉ liệt kê gốc ảo. Tài khoản thử đọc Projects/A và ghi Exports/A. Mọi thao tác khác mặc định bị từ chối. Chỉ dựng files trong thư mục thử cô lập, không dùng deny làm đầu vào tạo tệp.

| Nơi kiểm | Thao tác cần thử | Kết quả mong đợi |
|---|---|---|
| SettingsView, Storage | Chọn thư mục cha hoặc chính X-Data, hủy, mở lại | Đúng một gốc, hủy giữ cấu hình trước |
| FilesViewModel, Files, FileSearch | Lên, địa chỉ, ghim, lịch sử, tìm, xem trước, đổi tên, chuyển, xóa | Chỉ thấy mục được cấp, không thoát qua liên kết, không chạm tệp mồi |
| RecordsView, MainWindow, StudioView, LessonEditor, Launch | Chọn, mở, thả, đính kèm, lưu | Dùng cây giới hạn ngay từ khi hiển thị |
| memory, project_search, launcher/knowledge, Office | Đăng ký, tra cứu, xuất, thu hồi quyền | Chỉ trả kết quả A trước thu hồi, không trả tên B |
| Bridge AutoCAD, Revit, Publish | Tài liệu đang mở, tham chiếu, xuất | Kiểm nguồn lẫn đích trước tác động, chặn khi không xác minh được |
| Bộ cài, phục hồi, dọn Temp | Thử dữ liệu mồi và hai lượt chạy | Không đóng gói, ghi đè hay dọn nhầm hồ sơ |

Chạy `.venv/Scripts/python.exe -m unittest tests.test_xdata_contract`. Bài này kiểm dữ liệu mẫu và truy vấn thật trên kho giả trước và sau thu hồi. Các hàng khác là danh mục nghiệm thu cho [các bước sau](../../autopilot/PLAN-x-data.md), chưa xác nhận đã khóa.
