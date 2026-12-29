# Rà thay đổi sau PR #196

Ngày 29/12/2026, rà từ `eca7029` đến `969c243` và bản sửa tiếp theo tại `6224110`. Phạm vi gồm 19 tệp ngoài tài liệu mà G7 báo sau #196 cùng các thay đổi khi xác minh lại. Rà rút gọn theo nhóm, giữ D-061 và D-062.

## Kết quả

- CAD và desktop. AutoCAD 2026 trên bản vẽ thử từng cho mảnh ByBlock ở XT-DIM nhận sai màu. Sau sửa, AcadConsole giữ màu đỏ từ XT-ONG. Bộ logic add-in đạt 262/262. Desktop Windows đạt 1.109 bài, 23 bài bỏ qua. Tải lại sau hủy giảm từ hai xuống một khi nội dung khớp. Tệp bị đổi cùng kích thước vẫn phải tải lại. Chưa đo tải qua mạng thật, DPI hay trình đọc màn hình.
- Studio và dữ liệu. Kiểm FFmpeg và FFprobe bị cắt cụt bằng dữ liệu giả, từ chối JSON lỗi trước khi nạp model, không ghi đè ảnh PNG khác nội dung. Đã bổ sung hướng dẫn cập nhật dấu cài và nhãn mở dự án Bloodshot. Không chạy model thật. Đường dẫn ổ đĩa và UNC có xuống dòng bị từ chối.
- Kiểm thử và khung. Bốn bài đọc PR vào unittest discover. Worktree mới giảm 153 xuống 15 cảnh báo file/modified, không cập nhật phiên bản khung. [CI trên main](https://github.com/www-donghanhcungban-org/X-Enterprise/actions/runs/52524269474), [quét bí mật](https://github.com/www-donghanhcungban-org/X-Enterprise/actions/runs/52524269550) và [quét phụ thuộc](https://github.com/www-donghanhcungban-org/X-Enterprise/actions/runs/52524269253) của #196 đạt. Độ phủ Python tại 969c243 là 99%.
- Quan sát còn mở. Một lần chạy riêng LaunchTests đạt 186 bài, bỏ qua 15. Sáu lần khởi động tiến trình mới chạy Shortcut_opens_the_page_and_reads_the_file_again đều đạt. Chưa tái hiện lỗi cũ. Cảnh báo NuGet mới vẫn có thể chặn CI theo chính sách hiện hành.

## Kiểm giấy phép

Tại 969c243, thay giấy phép bằng UNKNOWN và giữ nguyên contentHash vẫn qua cổng. Sau sửa, kiểm danh sách cho phép và ràng buộc Markdig 1.8.0 với BSD-2-Clause theo nuspec. Danh mục 64 cặp gói và phiên bản lấy từ cache NuGet sau restore với tệp khóa. ANGLE dùng LICENSE ba điều khoản kèm gói. Đối chiếu [giấy phép xunit.abstractions](https://raw.githubusercontent.com/xunit/abstractions.xunit/main/license.txt) ngày 29/12/2026. Khi đổi khóa cần rà lại nguồn và cập nhật tên, phiên bản, contentHash cùng giấy phép. Cổng kiểm thông tin đã ghi và mã băm, không tự phân tích văn bản giấy phép.

Chạy lại bằng `.venv/Scripts/python.exe scripts/supply_chain.py licenses` và `.venv/Scripts/python.exe -m unittest tests.test_supply_chain launcher.test_inputs launcher.test_voice`.
