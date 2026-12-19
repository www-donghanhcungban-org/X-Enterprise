# Bảo mật

## Báo lỗ hổng

Đừng mở issue công khai kèm chi tiết khai thác. Nếu tab **Security** của repo có nút **Report a vulnerability**, dùng nó
(báo riêng tư). Chưa thấy nút này thì mở issue công khai chỉ ghi "cần báo lỗi bảo mật" (không kèm chi tiết) để chủ repo
liên hệ lại. Khi báo, nêu phiên bản (`xmcp --version`), cách tái hiện và tác động.

## Phạm vi và mô hình tin cậy

- Hub chỉ nghe `127.0.0.1`, từ chối `Host`/`Origin` lạ (chống DNS rebinding); mỗi AI một token, kho chỉ giữ băm SHA-256.
- Token của hub và của bridge không nằm trong repo, log hay commit; chỉ đọc từ biến môi trường hoặc file riêng của người dùng.
- Ghi vào bản vẽ qua hai bước (xem trước rồi ghi), token xem trước dùng một lần, cần quyền `cad_write` cấp riêng.
- Hub thụ động: không chạy mã tuỳ ý trong AutoCAD/Revit, không chạy script của repo khác.

Lỗi thuộc phạm vi này (ví dụ vượt qua kiểm `Host`/`Origin`, lộ token, ghi CAD không qua xem trước) đều được coi là nghiêm trọng.

## Quét tự động

CI chạy `secret-scan` (gitleaks, toàn bộ lịch sử), `codeql` (Python và workflow), `dependency-audit` (pip-audit và NuGet, hằng tuần) và
Dependabot cho GitHub Actions và pip. Action ghim theo SHA.
