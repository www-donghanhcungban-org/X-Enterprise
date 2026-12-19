# AUDIT-STATUS — X-MCP

> Cập nhật: 2026-12-19 · Báo cáo gần nhất: (chưa có; sổ này mới ghi các phát hiện từ rà PR)

## Nhóm

| # | Mã | Nhóm | Trạng thái | SHA | Ngày | Ghi chú |
|---|---|---|---|---|---|---|
| 1 | ARCH | Kiến trúc & ranh giới | chưa quét | | | |
| 2 | SEC | Bảo mật | chưa quét | | | |
| 3 | CODE | Chất lượng mã | chưa quét | | | |
| 4 | TEST | Kiểm thử | chưa quét | | | |
| 5 | PERF | Hiệu năng | chưa quét | | | |
| 6 | A11Y | A11y & UX | N/A | | 2026-12-19 | không có giao diện web; tab ribbon AutoCAD chỉ có hai nút |
| 7 | DEP | Phụ thuộc | chưa quét | | | |
| 8 | CI | CI/CD | rút gọn | 58d90d9 | 2026-12-19 | chỉ rà PR #63 (workflow quét bảo mật), nền là main 58d90d9 |
| 9 | DOC | Tài liệu | chưa quét | | | |
| 10 | DATA | Dữ liệu | chưa quét | | | |
| 11 | CFG | Cấu hình & bí mật | chưa quét | | | |
| 12 | XFEAT | Thống nhất chéo tính năng | chưa quét | | | |
| 13 | HAR | Harness & quy trình agent | chưa quét | | | |

## Phát hiện

| ID | Mức | Trạng thái | Tóm tắt | Bằng chứng | Gate | Ghi chú |
|---|---|---|---|---|---|---|
| AUD-SEC-001 | 🔴 | đã sửa | SECURITY.md hứa nút Report a vulnerability trong khi repo chưa bật tính năng này, nên người báo lỗi không có kênh riêng tư | đo được: `gh api repos/www-donghanhcungban-org/X-MCP/private-vulnerability-reporting` → `{"enabled":false}`; SECURITY.md:5 | `gh api repos/www-donghanhcungban-org/X-MCP/private-vulnerability-reporting --jq .enabled` → true | đã sửa ở PR #63 (câu chữ), bật tính năng 2026-12-19; nợ-review: #63 |
| AUD-CI-001 | 🟢 | mở | dependency-audit chạy pip-audit trên cả môi trường có pip-audit và gói phụ thuộc của nó, nên advisory mới cho công cụ có thể làm đỏ oan | suy luận: `.venv-audit` cài `-e . pip-audit` (dependency-audit.yml); chưa tái hiện | | nợ-review: #63 |
| AUD-CI-002 | 🟢 | mở | job gate chạy `dotnet test`, mà csproj bật TreatWarningsAsErrors cộng NuGetAudit; advisory mới cho gói test làm gate đỏ trên mọi PR, kể cả PR không đụng .NET | đo được: thử thêm SharpZipLib 1.3.2 → `error NU1903` làm restore thất bại (báo cáo reviewer PR #63) | | có từ trước PR #63; nợ-review: #63 |
