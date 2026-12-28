# Lỗi môi trường khi kiểm thử

## WSL giới hạn socket ngày 28/12/2026

`dotnet.exe` và các lệnh trong `.venv/bin` chuyển sang Windows đều gặp `UtilBindVsockAnyPort:309: socket failed 1`. Python Linux chạy được với môi trường riêng, nhưng `tests.test_cad_bridge.ClientTest.test_ports_and_validation` gặp `PermissionError` ngay khi tạo socket cho máy chủ giả. Không thay `.venv` Windows, nới quyền hoặc hạ ngưỡng kiểm thử. Xem [kết quả và phần cần chạy lại](docs/ops/AUDIT-REPORT-2026-12-28.md).

## Windows · 27/12/2026

Trong phiên bị giới hạn quyền, tạo được named pipe nhưng `NamedPipeClientStream.Connect` báo `Access to the path is denied` ngay cả khi hai đầu cùng tiến trình và dùng `CurrentUserOnly`. Bảy ca `SingleWindow` trong `ContrastTests` thất bại. Git Bash cũng báo `couldn't create signal pipe, Win32 error 5`.

Chạy lại `python scripts/test_desktop.py` trong môi trường Windows có quyền IPC và truy cập NuGet. Lệnh này kiểm tra khóa gói, dựng lại ứng dụng và chạy từng lớp trong tiến trình riêng. Nếu gặp NU1900, kiểm tra kết nối tới nguồn dữ liệu lỗ hổng NuGet. Giữ nguyên kiểm tra gói và quyền `CurrentUserOnly`.

### Kết quả sau khi cấp quyền

`python scripts/test_desktop.py --shots .build/verify-shots` đạt 1.049 bài, gồm 20 ContrastTests và 35 TypingTests. Trong 22 bài bỏ qua, chạy lại lớp `XEnterprise.Tests.RealWindowTests` với `XE_REAL_WINDOW=1` đạt 1/1. Còn 21 bài chưa chạy.

Bản `.build/windows-fix/X-Explorer.exe` có SHA-256 `7FB23EEFE08A3F970EC2F99BFADCB2E95B9D62A8E50F9E52FD0071DC2F209073`. Dựng bằng `dotnet publish desktop/XEnterprise -c Release -r win-x64 -o .build/windows-fix --no-restore`.

1. Dùng thư mục tạm riêng qua `XE_DESKTOP_DATA`. Giữ mutex của thư mục và tạo named pipe cùng tên chỉ nhận dữ liệu. Khi mở ứng dụng, Windows hiện [cảnh báo](docs/bang-chung/windows-ipc-2026-12-27.png). Đóng hộp thoại, tiến trình thoát mã 0.
2. Dùng thư mục mới, lưu 400 tin thử xen kẽ hai vai, mở `--page chat`. Chọn hội thoại qua Windows UI Automation, đọc được tin số 399 (đếm từ 0). Gọi `--page launch` lần hai, tiến trình sau thoát mã 0 và cửa sổ đầu giữ nguyên handle.
3. Đo từ lúc tạo tiến trình đến khi thấy cửa sổ có tiêu đề. Đọc bộ nhớ tiến trình bằng `tasklist` sau khi mở hội thoại. Mỗi cấu hình đo một lần.

| Cấu hình | Cửa sổ hiện | RAM X-Explorer |
|---|---:|---:|
| Chưa nạp model | 1,142 giây | 618.800 KiB |
| Qwen3.5 9B Q5_K_M, CUDA 30 lớp | 1,487 giây | 584.116 KiB |

Khi thử cấu hình thứ hai, `python launcher/delegate.py extract --profile` trả đúng mã giả lập MEP-248. Đã dừng máy chủ cục bộ và gỡ model khỏi bộ nhớ sau khi thử. Chưa đo thời gian sinh câu trả lời trong giao diện hoặc tốc độ gõ trên hội thoại này.

### Phát hành

`python scripts/check_project.py --framework doctor` dùng Git Bash, kết quả 0 lỗi và 3 cảnh báo. `release-check` tại `2c7b5aee1576` báo NO-GO ở blueprint, verify, tree và review_debt. Hai lệnh của BASE-SEC-001 khi chạy riêng đạt 23 bài Python và 257 bài .NET. Cần chạy lại cổng trên ứng viên sạch sau khi xử lý chặn PR #164 và nợ review. Chủ dự án ký mục 5 trước phát hành.
