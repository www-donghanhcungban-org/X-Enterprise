# X-MCP 0.5.0 · Rà soát ngày 20/12/2026

## Kiểm tra lại sau PR #88

Tại dc4ccf0 đã sửa bốn phát hiện từ vòng rà 94ec7b7. Bộ cài thử trong thư mục mới trả đúng phiên bản và từ chối cấp quyền ghi CAD hàng loạt cho trợ lý cục bộ trên SQLite trong bộ nhớ. Đã đối chiếu hai SHA-256 sau khi dựng lại. Bản thử chưa xác nhận việc gỡ cài đặt thật.

- `python scripts/check_project.py --framework gate-fast` đạt 398 kiểm thử, độ bao phủ 99%.
- `python scripts/check_project.py --extras-only --desktop` đạt 27 kiểm thử launcher và 4 kiểm thử Office.
- `python scripts/check_project.py --framework verify` đạt cả ba tác vụ trên Windows.

## Kiểm tra ban đầu

Rà soát thay đổi tới 539648d theo ba phần độc lập gồm hub, launcher và đóng gói. Xem [sổ phát hiện](AUDIT-STATUS.md). Phạm vi rút gọn chưa chứng minh tuân thủ toàn bộ BLUEPRINT.

- `python scripts/check_project.py --framework gate-fast` đạt 397 kiểm thử và 99% độ bao phủ.
- `python scripts/check_project.py --extras-only --desktop` đạt 26 kiểm thử launcher và 4 kiểm thử Office. Hai truy vấn giả lập trả đúng, không gọi GPU.
- `dotnet test addin/tests/XmcpPure.Tests --nologo` đạt 151 kiểm thử logic.
- `python scripts/build-installer.py` tạo EXE và ZIP. Kiểm tra SHA-256 bằng Get-FileHash và đọc ZIP bằng zipfile. Cài trong thư mục riêng với /SKIPSYSTEM=1, chạy python/python.exe -m xmcp --version trả 0.5.0.
- Đối chiếu ruleset 30041030 với sáu kiểm tra bắt buộc. D-017 giữ quét cả công cụ và thư viện kiểm thử.

Chưa thử gỡ trên máy có dữ liệu thật, chưa nghiệm thu Revit và chưa xác nhận khả năng truy cập bằng bàn phím. Trước khi nâng cấp, sao lưu kho và tránh chạy trình gỡ cũ. Bộ cài không kèm trọng số. Chỉ dùng bộ chọn thử nghiệm khi yêu cầu rõ.
