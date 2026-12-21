# Bảo mật

## Báo lỗ hổng

Báo riêng tư qua **Security → Report a vulnerability** của repo này trên GitHub (đã bật ngày 2026-12-19). Đừng mở issue công
khai kèm chi tiết khai thác. Khi báo, nêu phiên bản (`xmcp --version`), cách tái hiện và tác động.
Cam kết phản hồi ban đầu trong vòng 14 ngày kể từ khi nhận báo cáo.

## Phạm vi và mô hình tin cậy

- Hub mặc định nghe loopback. [Chế độ LAN](docs/specs/X-Enterprise.md) nhận máy mới từ IP riêng và bí danh Host hợp lệ. Origin vẫn giới hạn ở loopback. Mỗi AI dùng token riêng, kho chỉ giữ băm SHA-256. HTTP không mã hóa, dùng mạng cách ly hoặc VPN và giới hạn nguồn bằng tường lửa.
- Token của hub và của bridge không nằm trong repo, log hay commit; chỉ đọc từ biến môi trường hoặc file riêng của người dùng.
- Ghi vào bản vẽ qua hai bước (xem trước rồi ghi), token xem trước dùng một lần, cần quyền `cad_write` cấp riêng.
- Hub thụ động: không chạy mã tuỳ ý trong AutoCAD/Revit, không chạy script của repo khác.

Lỗi thuộc phạm vi này (ví dụ vượt qua kiểm `Host`/`Origin`, lộ token, ghi CAD không qua xem trước) đều được coi là nghiêm trọng.

## Quyền tối thiểu và xử lý khi lộ bí mật

- Hub và add-in chạy bằng tài khoản người dùng thường, không cần quyền quản trị, không dùng `sudo` và không đóng gói container.
- Workflow GitHub chỉ có `contents: read`; `security-events: write` chỉ cho job CodeQL. Mỗi AI có token riêng, mặc định chỉ đọc;
  quyền ghi CAD (`cad_write`) cấp riêng bằng `xmcp token grant`.
- Nghi ngờ token bị lộ: chạy `xmcp token rotate <tên AI> --yes` để token cũ hết hiệu lực ngay, rồi báo qua kênh ở trên nếu token
  từng nằm trong repo hoặc log. Không sửa lịch sử Git của nhánh chung; gitleaks quét toàn bộ lịch sử trên mỗi PR.

## Quét tự động

CI chạy `secret-scan` (gitleaks, toàn bộ lịch sử), `codeql` (Python và workflow), `dependency-audit` (pip-audit và NuGet, hằng tuần) và
Dependabot cho GitHub Actions và pip. Action ghim theo SHA.
