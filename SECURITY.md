# Bảo mật

## Báo lỗ hổng

Dùng **Security → Report a vulnerability** trên GitHub (bật 2026-12-19). Gửi riêng `xmcp --version`, cách tái hiện và tác động. Đừng mở issue công khai kèm chi tiết khai thác. Thời hạn phản hồi ban đầu là 14 ngày từ khi nhận.

## Phạm vi và mô hình tin cậy

- Hub mặc định nghe loopback. [LAN](docs/specs/X-Enterprise.md) chỉ nhận IP riêng và Host hợp lệ, Origin vẫn giới hạn loopback. HTTP không mã hóa. Dùng mạng cách ly hoặc VPN và giới hạn nguồn bằng tường lửa.
- Mỗi AI có token riêng, kho giữ băm SHA-256. Token hub và bridge chỉ đọc từ biến môi trường hoặc tệp riêng. Không đưa vào repo, log hay commit.
- Hub không chạy script repo khác hoặc mã tùy ý trong AutoCAD/Revit. Ghi CAD cần `cad_write` và token xem trước dùng một lần.

Xem mọi vi phạm các giới hạn này là nghiêm trọng.

## Quyền tối thiểu và xử lý khi lộ bí mật

- Chạy hub và add-in bằng tài khoản thường, không dùng `sudo` hay container. CAD mặc định chỉ đọc. Cấp riêng quyền ghi bằng `xmcp token grant`.
- Nghi lộ token, chạy ngay `xmcp token rotate <tên AI> --yes`. Nếu từng xuất hiện trong repo hoặc log, báo riêng như trên. Không sửa lịch sử Git dùng chung.

## Quét tự động

Workflow dùng `contents: read`, riêng CodeQL có `security-events: write`. Ghim Action theo SHA. CI quét toàn lịch sử mỗi PR bằng gitleaks (`secret-scan`), kiểm Python và workflow bằng `codeql`, kiểm pip-audit và NuGet hằng tuần qua `dependency-audit`. Dependabot theo dõi Actions và pip.
