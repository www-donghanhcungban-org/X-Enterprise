# GO/NO-GO — X-MCP · phát hành v0.5.0 · 2026-12-24

> Commit ứng viên: `44dc126` · Blueprint: `xt.py blueprint-status BLUEPRINT.md --strict --run` → exit 1 (MUST mở: 1, lệnh kiểm đỏ: 0, MUST tick không có lệnh kiểm: 10) · CI trên `44dc126`: ci, codeql, dependency-audit, readme-smoke, secret-scan đều xanh
> Người kiểm: agent (report-only) · Phạm vi: CLI, hub MCP, add-in AutoCAD, ứng dụng desktop Windows. Bỏ web và mobile (không có).

subject: content 2749b13b45ee38f5dc83a8de715b2d9a45f8990ff6a749b5cdbb290914f3bf46

## Việc đang chờ chủ dự án

Kết luận hiện tại là **NO-GO**. Làm lần lượt:

1. **Thử add-in trong AutoCAD:** mở một bản sao bản vẽ rồi nhắn agent thử các lệnh đọc.
2. **Cho phép tạo tag `v0.5.0`.** `BASE-REPO-006` chỉ đạt khi tag có thật. Nhắn agent tạo tag annotated; agent tick mục đó, chạy lại mọi Gate và lập lại `subject` ở trên. Lúc đó mới ký mục 5.

Đã cài thật trên máy chủ dự án ngày 2026-12-24, bản dựng từ `6abc8e9`: lần đầu bộ cài dùng lại thư mục của một bản cài thử cũ trong `%TEMP%`, cài lại vào `%LOCALAPPDATA%\XMCP` thì đúng chỗ. Agent kiểm sau đó: tác vụ `XMCP-Hub` chạy từ thư mục mới, không token nhận 401, 13 công cụ hub và 7 công cụ CAD, các công cụ đọc đã gọi trả `ok`, ứng dụng desktop (bản cài đầu) mở và đóng được cả hai trang. Lần cài đó lộ lỗi cài đè để lại gói cũ, đã sửa ở #149. Bộ cài của ứng viên: `.build\installer\XMCP-Setup-0.5.0.exe`, SHA-256 `8036edc2d028e2b44c8754385e99d4ce19bc737deac8f6c60e6e575c83d70303`.

## 1. Đếm

| Mức | PASS | FAIL | N/A |
|---|---|---|---|
| BLOCKER | 7 | 1 | 6 |
| SHOULD | 2 | 1 | 1 |
| NICE | 0 | 0 | 1 |

Dòng 20 chưa có kết quả nên không nằm trong bảng đếm.

## 2. Danh mục kiểm

| # | Mức | Mục | Máy đã chạy: kết quả | Nhãn bằng chứng | Máy đã chạy: bằng chứng | Người đã đọc (tên · ngày) |
|---|---|---|---|---|---|---|
| 1 | BLOCKER | Dựng được từ checkout sạch, không lỗi kiểu hay lint | PASS | real-path | job `gate` trên `44dc126`; `scripts/build-installer.py` ra `XMCP-Setup-0.5.0.exe`; với `/SKIPSYSTEM=1`: cài đè xoá gói cũ và giữ dữ liệu, đang có tiến trình dùng Python thì từ chối (exit 7) và không xoá gì | |
| 2 | BLOCKER | Toàn bộ test xanh | PASS | real-path | `loop verify --all`: 5 Gate và 57 lệnh kiểm blueprint xanh; CI `ci` xanh | |
| 3 | BLOCKER | Blueprint: 0 MUST mở | FAIL | real-path | còn `BASE-REPO-006` | |
| 4 | BLOCKER | Không bí mật trong repo và lịch sử git | PASS | real-path | `secret-scan` trên `44dc126` xanh | |
| 5 | BLOCKER | Phụ thuộc: 0 lỗ hổng mức cao chưa xử lý; license trong allowlist | PASS | real-path | `torch` high có ngoại lệ CVE-2026-24747 tới 2027-01-24; cảnh báo vừa và thấp theo D-040; `dependency-audit` và bước `licenses` đạt | |
| 6 | BLOCKER | Kiểm quyền phía server, có test vượt quyền | PASS | faithful-fixture | `tests.test_auth`, `tests.test_cad_write`, `HttpTests` (add-in) | |
| 7 | BLOCKER | Threat model cho mối đe doạ mức cao | N/A | — | quy mô S, blueprint không đòi; chưa lập `docs/THREAT-MODEL.md` | |
| 8 | BLOCKER | Migration có đường lùi; rollback đã diễn tập | N/A | — | quy mô S; `docs/ops/RUNBOOK.md` có cách lùi kho và bộ cài, chưa diễn tập với bản này | |
| 9 | BLOCKER | Sao lưu và khôi phục đã thử | PASS | faithful-fixture | `tests.test_memory` (sao lưu, khôi phục, tệp hỏng) | |
| 10 | BLOCKER | Giám sát và cảnh báo | N/A | — | công cụ chạy cục bộ, không có dịch vụ vận hành | |
| 11 | BLOCKER | Dữ liệu cá nhân | N/A | — | chạy trên máy người dùng, dự án không thu thập dữ liệu | |
| 12 | BLOCKER | Hiệu năng đạt ngưỡng | N/A | — | quy mô S, `release-check` không bắt buộc | |
| 13 | BLOCKER | Tiếp cận | N/A | — | hồ sơ `cli-tool`; desktop chỉ có bài tự động về tên nút và bàn phím, chưa thử trình đọc màn hình | |
| 14 | SHOULD | Ghi chú phát hành và CHANGELOG | PASS | real-path | `CHANGELOG.md` mục 0.5.0 | |
| 15 | SHOULD | Runbook được người không xây chạy thử | FAIL | asserted-not-measured | chưa ai chạy | |
| 16 | SHOULD | Sự kiện đo cho tính năng mới | N/A | — | không có analytics | |
| 17 | SHOULD | Tài liệu khớp mã | PASS | faithful-fixture | bài kiểm tài liệu trong `tests/`, nhóm DOC của sổ rà | |
| 18 | BLOCKER | Đề xuất "Khi chạy thật" đã quyết | PASS | real-path | `release-check` hàng `prod_switch` | |
| 19 | NICE | Rà mã và phụ thuộc thừa | N/A | — | chưa đo | |
| 20 | SHOULD | Người dùng thử luồng chính trên ứng viên | — | real-path | chủ dự án đã cài; luồng AutoCAD ở việc 1 | |

## 2b. Bằng chứng chưa chứng minh

| Phạm vi | Vì sao chưa chứng minh | Kiểm thật khi nào / ai |
|---|---|---|
| Bộ cài: cài đè thật khi hub đang chạy (bản `44dc126`), nâng từ 0.4.0, gỡ | cài đè mới thử ở chế độ chỉ chép tệp; bước tắt hub, chờ và lọc tiến trình chưa chạy thật | lần cài kế · chủ dự án |
| Add-in trong AutoCAD có giao diện, `drawing_save` | chỉ thử bằng accoreconsole và bài thuần; HTTP thử với phần AutoCAD giả | khi mở AutoCAD / ứng dụng · chủ dự án |
| Revit; AutoCAD ngoài 2026 | không có host để thử | chưa hẹn |
| Desktop với LM Studio, WSL, ổ mạng, USB thật | các bài đó tự bỏ qua ở CI | khi mở AutoCAD / ứng dụng · chủ dự án |
| `launcher/test_forward.py` chập chờn | ngày 2026-12-24 đỏ một lần vì đọc `nhan.txt` khi tiến trình con còn ghi, chạy lại thì đạt | sửa sau 0.5.0 |
| Công cụ khung `.xtemplates/scripts` | chưa so với bản phát hành gốc | lần nâng khung kế |

## 2d. Số đo đợt rà

| Đợt rà | Phạm vi (commit) | Phát hiện thô | Xác nhận 🔴 / 🟠 / 🟢 | Bác | Bản sửa đã rà lại? | Phát hiện thêm khi rà lại bản sửa | Chi phí | Lỗi lọt đã biết |
|---|---|---|---|---|---|---|---|---|
| delta trước 0.5.0 | `3f4dc80…41e0f07` | chưa đo lại | xem `docs/ops/AUDIT-STATUS.md` | chưa đo | có (#139, #140) | chưa đo | chưa đo (không ghi số) | — |
| #138 và phần khung | `41e0f07…3c16354` | 16 | 0 / 4 / 3, thêm 8 mức thấp chưa xác minh | 1 | có (#141) | 11, rồi 3 gợi ý | chưa đo (không ghi số) | 8 phát hiện thuộc #138 |
| tầng HTTP add-in | `0c842cc…2a48193` | 5 | 0 / 2 / 3 | 0 | có (#142) | 0 | chưa đo (không ghi số) | — |

## 3. Bảng FAIL

| # | Mức | Mục | Bằng chứng | Cách sửa đề xuất | Ticket / chủ / hạn |
|---|---|---|---|---|---|
| 3 | BLOCKER | 1 MUST mở | `blueprint-status --strict` | việc 2 ở trên | |
| 15 | SHOULD | Runbook chưa ai chạy thử | — | nhờ một người làm theo `docs/ops/RUNBOOK.md` | chủ: chủ dự án · hạn: 2027-01-24 |

## 4. Kết luận

**NO-GO** — còn một BLOCKER FAIL (dòng 3). Rủi ro đã ghi nhận theo D-040 (hạn 2027-01-24) nằm ở các dòng `chấp nhận` của sổ rà.

## 5. Ký

| Vai trò | Tên | Quyết định | Ngày |
|---|---|---|---|
| Chủ sản phẩm | | GO / NO-GO | |
| Kỹ thuật / vận hành | | | |
| Bảo mật / pháp lý (quy mô L hoặc ngành quản lý) | | | |
