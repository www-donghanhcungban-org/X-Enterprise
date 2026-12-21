# X-MCP 0.5.0 · Rà soát ngày 20/12/2026

## Rà lại sau PR #89

Ba lượt rà độc lập bao phủ thay đổi từ 067280a đến 37d086b của hub, giao diện và quy trình đưa bản cài tới người dùng. Rà bổ sung 37d086b đến 516f23b cho quy trình quét phụ thuộc. [Bộ quét trên main](https://github.com/www-donghanhcungban-org/X-MCP/actions/runs/50644912345) đã đạt sau khi đưa Pillow 13.0.0 vào nhóm dev. GitHub vẫn giữ sáu kiểm tra bắt buộc. Bước audit chạy mỗi PR nhưng chưa nằm trong ruleset bắt buộc.

Tại ee6beed, kiểm thử của launcher và Office luôn dùng Python trong môi trường dự án. Lệnh `python scripts/check_project.py --framework gate-fast` đạt 410 kiểm thử hub, 29 launcher và 5 Office. Độ bao phủ 99% chỉ áp dụng cho phần hub trong cấu hình coverage. Lệnh `dotnet test addin/tests/XmcpPure.Tests --nologo` đạt 151 kiểm thử sau khi cập nhật nhóm gói NuGet ở PR #90.

Đã kiểm tra việc phục hồi kho giả bị hỏng, lỗi giải mã, phân biệt mã ở lớp MCP, đối chiếu tổng số layer và thứ tự slide. Kiểm tra trình duyệt bằng `python launcher/smoke.py --browser` dùng phản hồi giả. Hai nút trợ lý vừa màn hình 320 × 580 ở cả hai giao diện. Rà soát ban đầu phát hiện mất tiêu điểm khi tắt nút. Bản sửa giữ tiêu điểm bằng aria-disabled và chặn nhấn lặp trong bộ xử lý. Chưa thử trình đọc màn hình hoặc phiên CAD thật. Không suy ra tổng số layer khi số lượng thay đổi giữa các trang. Bridge cũ thiếu trường total không thể phát hiện hết các thay đổi trong cùng một bản vẽ.

Gói thử tạo bằng `.venv/Scripts/python.exe scripts/build-installer.py --preview` đã qua kiểm tra SHA-256, đọc ZIP và cài riêng với /SKIPSYSTEM=1. Chưa ký hoặc phát hành công khai. Xem [quy trình vận hành](RUNBOOK.md).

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

## Kiểm tra bổ sung đến 1e718df

Đã rà thay đổi từ #90 đến #94, gồm NuGet, phục hồi bộ nhớ, tra mã kỹ thuật, thứ tự slide, phân trang CAD và CLI. Hai ca hồi quy D21.dwg và ./slides/slide2.xml đã qua kiểm thử sau #94. Cờ đầy đủ --no-color hoạt động đúng. Dạng viết tắt --no-col vẫn có thể in màu khi FORCE_COLOR=1. Đã thử khôi phục NuGet với --locked-mode và chạy lại 151 kiểm thử không khôi phục lần hai.
