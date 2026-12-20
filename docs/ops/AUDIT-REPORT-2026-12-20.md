# X-MCP 0.5.0 · Rà soát ngày 20/12/2026

Rà soát thay đổi tới 539648d theo ba phần độc lập gồm hub, launcher và đóng gói. Xem [sổ phát hiện](AUDIT-STATUS.md). Phạm vi rút gọn chưa chứng minh tuân thủ toàn bộ BLUEPRINT.

- `python scripts/check_project.py --framework gate-fast` đạt 397 kiểm thử và 99% độ bao phủ.
- `python scripts/check_project.py --extras-only --desktop` đạt 26 kiểm thử launcher và 4 kiểm thử Office. Hai truy vấn giả lập trả đúng, không gọi GPU.
- `dotnet test addin/tests/XmcpPure.Tests --nologo` đạt 151 kiểm thử logic.
- `python scripts/build-installer.py` tạo EXE và ZIP. Kiểm tra SHA-256 bằng Get-FileHash và đọc ZIP bằng zipfile. Cài trong thư mục riêng với /SKIPSYSTEM=1, chạy python/python.exe -m xmcp --version trả 0.5.0.
- Đối chiếu ruleset 30041030 với sáu kiểm tra bắt buộc. D-017 giữ quét cả công cụ và thư viện kiểm thử.

Chưa thử gỡ trên máy có dữ liệu thật, chưa nghiệm thu Revit và chưa xác nhận khả năng truy cập bằng bàn phím. Trước khi nâng cấp, sao lưu kho và tránh chạy trình gỡ cũ. Bộ cài không kèm trọng số. Chỉ dùng bộ chọn thử nghiệm khi yêu cầu rõ.
