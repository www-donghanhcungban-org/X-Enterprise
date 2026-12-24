# AUDIT-STATUS — X-MCP

> Cập nhật ngày 2026-12-20 · [Báo cáo](AUDIT-REPORT-2026-12-20.md)

## Nhóm

| # | Mã | Nhóm | Trạng thái | SHA | Ngày | Ghi chú |
|---|---|---|---|---|---|---|
| 1 | ARCH | Kiến trúc & ranh giới | rút gọn | 1e718df | 2026-12-20 | ranh giới hub, launcher và cầu CAD |
| 2 | SEC | Bảo mật | rút gọn | 1e718df | 2026-12-20 | quyền ghi, DPAPI và gỡ cài đặt |
| 3 | CODE | Chất lượng mã | rút gọn | 1e718df | 2026-12-20 | so khớp mã và Unicode |
| 4 | TEST | Kiểm thử | rút gọn | 1e718df | 2026-12-20 | hồi quy hub, launcher, Office, C# |
| 5 | PERF | Hiệu năng | rút gọn | 1e718df | 2026-12-20 | giới hạn trích và hai truy vấn giả lập |
| 6 | A11Y | A11y & UX | rút gọn | 1e718df | 2026-12-20 | bàn phím và tương phản trên Edge, chưa thử trình đọc màn hình |
| 7 | DEP | Phụ thuộc | rút gọn | 1e718df | 2026-12-20 | hash Python nhúng, thiếu khoá toàn cây |
| 8 | CI | CI/CD | rút gọn | 1e718df | 2026-12-20 | sáu kiểm tra bắt buộc và cấu hình CI |
| 9 | DOC | Tài liệu | rút gọn | 1e718df | 2026-12-20 | hướng dẫn nâng cấp, giới hạn CAD |
| 10 | DATA | Dữ liệu | rút gọn | 1e718df | 2026-12-20 | phát lại, sao lưu và chuẩn hoá |
| 11 | CFG | Cấu hình & bí mật | rút gọn | 1e718df | 2026-12-20 | chế độ cài thử và bí mật lúc chạy |
| 12 | XFEAT | Thống nhất chéo tính năng | rút gọn | 1e718df | 2026-12-20 | đối chiếu phiên bản hub và add-in |
| 13 | HAR | Harness & quy trình agent | rút gọn | 1e718df | 2026-12-20 | chạy gate qua Git Bash trên Windows |

## Phát hiện

| ID | Mức | Trạng thái | Tóm tắt | Bằng chứng | Gate | Ghi chú |
|---|---|---|---|---|---|---|
| AUD-SEC-001 | 🔴 | đã sửa | SECURITY.md hứa nút Report a vulnerability trong khi repo chưa bật tính năng này, nên người báo lỗi không có kênh riêng tư | đo được: `gh api repos/www-donghanhcungban-org/X-MCP/private-vulnerability-reporting` → `{"enabled":false}`; SECURITY.md:5 | `gh api repos/www-donghanhcungban-org/X-MCP/private-vulnerability-reporting --jq .enabled` → true | đã sửa ở PR #63 (câu chữ), bật tính năng 2026-12-19; nợ-review: #63 |
| AUD-CI-001 | 🟢 | chấp nhận | dependency-audit chạy pip-audit trên cả môi trường có pip-audit và gói phụ thuộc của nó, nên advisory mới cho công cụ có thể làm đỏ oan | suy luận: `.venv-audit` cài `-e . pip-audit` (dependency-audit.yml); chưa tái hiện | | nợ-review: #63, D-017, chủ: X-MCP, hạn: 2027-01-15 |
| AUD-CI-002 | 🟢 | chấp nhận | job gate chạy `dotnet test`, mà csproj bật TreatWarningsAsErrors cộng NuGetAudit; advisory mới cho gói test làm gate đỏ trên mọi PR, kể cả PR không đụng .NET | đo được: thử thêm SharpZipLib 1.3.2 → `error NU1903` làm restore thất bại (báo cáo reviewer PR #63) | | có từ trước PR #63; nợ-review: #63, D-017, chủ: X-MCP, hạn: 2027-01-15 |
| AUD-DATA-001 | 🔴 | đã sửa | Gỡ cài đặt có thể xoá kho người dùng | suy luận: UninstallDelete bao trùm thư mục ứng dụng ở 68e6bc5 | `python -m unittest tests.test_release` | 539648d |
| AUD-DATA-002 | 🟠 | đã sửa | Phát lại làm mất hiệu lực sao lưu, chủ đề Unicode có thể trùng | suy luận: ghi lặp và hai dạng Unicode trong tests/test_memory.py | `.venv/Scripts/python.exe -m unittest tests.test_memory` | 539648d |
| AUD-DEP-001 | 🟠 | đã sửa | Thiếu kiểm tra Python nhúng | suy luận: bản cũ chỉ in hash, bản mới so sánh trước giải nén | `python scripts/build-installer.py` | 539648d |
| AUD-CODE-001 | 🟠 | đã sửa | Nhầm mã kỹ thuật có dấu nối và phần thập phân | suy luận: ca DN20-1 và Ø21.5 trong launcher/test_knowledge.py | `python scripts/check_project.py --extras-only` | 539648d |
| AUD-PERF-001 | 🟠 | đã sửa | Đọc tiếp sau giới hạn trích nguồn | suy luận: vòng đọc slide ở office/extract.py trước bản sửa | `python scripts/check_project.py --extras-only` | 539648d |
| AUD-SEC-002 | 🔴 | đã sửa | Cấp ghi CAD hàng loạt chạm tài khoản tra nguồn | đo được: trên 94ec7b7, set_cad_write với names=None bật cờ trong SQLite cho tài khoản này | `.venv/Scripts/python.exe -m unittest tests.test_auth` | PR #88, chặn cả khi sổ cũ đã bật cờ |
| AUD-XFEAT-001 | 🟠 | đã sửa | Phân trang layer có thể trộn tài liệu | đo được: đổi bản vẽ ở trang hai rồi quay lại khi đọc tên cho kết quả trộn trong mô phỏng | `python scripts/check_project.py --extras-only` | PR #88, ràng buộc tài liệu từng trang |
| AUD-CODE-002 | 🟠 | đã sửa | Mã Ø21,5 bị tìm nhầm thành D21 | đo được: identifiers trả d21 trên 94ec7b7 | `python scripts/check_project.py --extras-only` | PR #88 |
| AUD-CODE-003 | 🟠 | đã sửa | Tra bộ nhớ nhiều mã chỉ gửi một mã | đo được: XN-19 và XN-18 chỉ gửi xn-18 ở 94ec7b7 | `python scripts/check_project.py --extras-only` | PR #88, tra từng mã và đối chiếu lại từng nguồn |
| AUD-DEP-002 | 🔴 | đã sửa | Pillow cũ có cảnh báo trong bộ kiểm thử ảnh | đo được: job 156269999337 báo 42 mục cho 12.3.0 | `gh pr checks 89` | b854276 cập nhật 13.0.0, nợ-review: #89 |
| AUD-CI-003 | 🟠 | đã sửa | Kiểm tra đồng bộ phụ thuộc ảnh giữa CI, máy phát triển và quét định kỳ | đo được: f7c9c2e lặp pin ở ba tệp, b854276 đã gom về dev, đã kiểm runner dùng .venv ở ee6beed | `.venv/Scripts/python.exe -m unittest tests.test_security_policy` | PR #89 và ee6beed, nợ-review: #89 |
| AUD-CODE-004 | 🟠 | đã sửa | MCP nhầm D21 với Ø21,5 và DN20 với DN20-1 | đo được: ghi chú giả và kho FTS trả nhầm mã trước khi lọc | `.venv/Scripts/python.exe -m unittest tests.test_memory tests.test_project_search` | ee6beed |
| AUD-DATA-003 | 🟠 | đã sửa | Không phục hồi được tệp SQLite hỏng | đo được: tệp đích sai header, thử lại khi giải mã thất bại và khi thành công | `.venv/Scripts/python.exe -m unittest tests.test_memory` | ee6beed |
| AUD-DATA-004 | 🟠 | đã sửa | Lỗi giải mã bị trả thành kho rỗng | đo được: mô phỏng lỗi bảo vệ kho sau khi cấp quyền đọc | `.venv/Scripts/python.exe -m unittest tests.test_memory` | ee6beed |
| AUD-DATA-005 | 🟠 | đã sửa | Khóa chủ đề khác hoa thường và ID vượt INTEGER | đo được: Quạt và QUẠT có thể cùng hoạt động, base 2**63 gây tràn | `.venv/Scripts/python.exe -m unittest tests.test_memory` | ee6beed |
| AUD-XFEAT-002 | 🟠 | đã sửa | B2 khớp nhầm tệp B2A | đo được: ca tra DWG sai trước khi siết biên mã | `python scripts/check_project.py --extras-only` | ee6beed |
| AUD-XFEAT-003 | 🟠 | đã sửa | Thứ tự slide khác thứ tự tệp | đo được: mẫu PPTX có slide 2 đứng đầu | `python scripts/check_project.py --extras-only` | ee6beed |
| AUD-XFEAT-004 | 🟠 | đã sửa | Số layer thay đổi giữa hai trang | đo được: đổi tổng 32 thành 31 hoặc trang sau rỗng | `python scripts/check_project.py --extras-only` | ee6beed |
| AUD-CFG-001 | 🟠 | đã sửa | Chuỗi mô tả cấu hình có thể chứa token | đo được: kiểm tra repr của BridgeClient và biến doctor với dấu hiệu giả | `.venv/Scripts/python.exe -m unittest tests.test_release` | ee6beed |
| AUD-CODE-005 | 🟠 | đã sửa | Mất kết quả D21.dwg | đo được: D21 bị loại khi có đuôi tệp | `.venv/Scripts/python.exe -m unittest tests.test_memory tests.test_project_search` | PR #94 |
| AUD-XFEAT-005 | 🟠 | đã sửa | Đường dẫn tương đối của slide | đo được: ./slides/slide2.xml không khớp tên trong ZIP | `python scripts/check_project.py --extras-only` | PR #94 |
| AUD-DEP-003 | 🟠 | mở | Xóa phụ thuộc trực tiếp chưa làm đỏ cổng | đo được: bỏ Pillow trong bộ nhớ trên 8d184c1 vẫn qua kiểm tra | `.venv/Scripts/python.exe -m unittest tests.test_locks` | nợ-review: #95, chờ CI xác nhận đối chiếu hai chiều |
| AUD-CI-004 | 🟠 | đã sửa | Công cụ quét có thể thay đổi môi trường đích | đo được: job 156284361629 tải pip-audit từ khoảng phiên bản | `gh pr checks 139` | PR #139: công cụ ở môi trường riêng, ghim kèm mã băm |
| AUD-CI-005 | 🟠 | đã sửa | Quét NuGet khôi phục gói lần hai | đo được: job 156284361629 chạy restore hai lần | `gh pr checks 139` | PR #139: khôi phục một lần theo tệp khoá rồi quét |
