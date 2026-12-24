# GO/NO-GO — X-MCP · phát hành v0.5.0 · 2026-12-24

> Commit ứng viên: `44dc126` (tag annotated `v0.5.0`) · Blueprint: `xt.py blueprint-status BLUEPRINT.md --strict --run` → exit 0 (MUST mở: 0, lệnh kiểm đỏ: 0, MUST tick không có lệnh kiểm: 10) · CI trên `44dc126`: ci, codeql, dependency-audit, readme-smoke, secret-scan đều xanh
> Người kiểm: agent (report-only) · Phạm vi: CLI, hub MCP, add-in AutoCAD, ứng dụng desktop Windows. Bỏ web và mobile (không có).

subject: content d6f3ddcaca9d9fcd87527e2a4760b6b7490af4abc49d216fdbd419a481f8946f

## Việc đang chờ chủ dự án

Chỉ còn **ký mục 5**. Máy không còn BLOCKER nào FAIL.

Đã thử trên máy chủ dự án ngày 2026-12-24 (agent chạy, chủ dự án yêu cầu):

- Cài đè bộ cài của ứng viên (SHA-256 `8036edc2d028e2b44c8754385e99d4ce19bc737deac8f6c60e6e575c83d70303`) khi hub đang chạy: exit 0, gói cũ cài cắm bị xoá, dữ liệu còn, hub chạy lại, không token nhận 401, công cụ đọc trả `ok`.
- Add-in trong AutoCAD 2026: truy vấn đọc; tạo, nhập, đổi, chuyển, dịch layer; DIM; chép, dời, xoá; đặt, phá, chèn block; thay chữ; dọn layer trống; `drawing_save` trên bản sao. Đếm block bị từ chối đúng luật `E-FLAT-BLOCK` trên bản vẽ còn block MEP lồng. Tệp bản vẽ gốc trên đĩa không đổi.
- Ứng dụng desktop (bản cài `6abc8e9`): mở và đóng được trang chính và trang X-Launch.

## 1. Đếm

| Mức | PASS | FAIL | N/A |
|---|---|---|---|
| BLOCKER | 8 | 0 | 6 |
| SHOULD | 2 | 1 | 1 |
| NICE | 0 | 0 | 1 |

Dòng 20 chưa có kết quả nên không nằm trong bảng đếm.

## 2. Danh mục kiểm

| # | Mức | Mục | Máy đã chạy: kết quả | Nhãn bằng chứng | Máy đã chạy: bằng chứng | Người đã đọc (tên · ngày) |
|---|---|---|---|---|---|---|
| 1 | BLOCKER | Dựng được từ checkout sạch, không lỗi kiểu hay lint | PASS | real-path | job `gate` trên `44dc126`; `scripts/build-installer.py` ra `XMCP-Setup-0.5.0.exe`; với `/SKIPSYSTEM=1`: cài đè xoá gói cũ và giữ dữ liệu, đang có tiến trình dùng Python thì từ chối (exit 7) và không xoá gì | |
| 2 | BLOCKER | Toàn bộ test xanh | PASS | real-path | `loop verify --all`: 5 Gate và 57 lệnh kiểm blueprint xanh; CI `ci` xanh | |
| 3 | BLOCKER | Blueprint: 0 MUST mở | PASS | real-path | `blueprint-status --strict --run` exit 0; tag `v0.5.0` do chủ dự án tạo | |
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
| 20 | SHOULD | Người dùng thử luồng chính trên ứng viên | — | real-path | chủ dự án đã cài; agent thử theo yêu cầu (xem đầu báo cáo); người chưa tự xác nhận | |

## 2b. Bằng chứng chưa chứng minh

| Phạm vi | Vì sao chưa chứng minh | Kiểm thật khi nào / ai |
|---|---|---|
| Bộ cài: nâng từ 0.4.0, gỡ | chưa chạy; cài đè 0.5.0 lên 0.5.0 khi hub đang chạy đã đạt ngày 2026-12-24 | chưa hẹn · chủ dự án |
| Add-in: sửa thuộc tính trong AutoCAD có giao diện | chỉ thử bằng accoreconsole (bản vẽ thử không có block mang thuộc tính) | lần dùng kế · chủ dự án |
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
| 15 | SHOULD | Runbook chưa ai chạy thử | — | nhờ một người làm theo `docs/ops/RUNBOOK.md` | chủ: chủ dự án · hạn: 2027-01-24 |

## 4. Kết luận

**Đủ điều kiện để ký GO**: không còn BLOCKER FAIL; kết luận cuối do người ký ở mục 5. Còn một SHOULD FAIL (dòng 15). Rủi ro đã ghi nhận theo D-040 (hạn 2027-01-24) nằm ở các dòng `chấp nhận` của sổ rà.

## 5. Ký

| Vai trò | Tên | Quyết định | Ngày |
|---|---|---|---|
| Chủ sản phẩm | Chủ dự án | GO | 2026-12-24 |
| Kỹ thuật / vận hành | | | |
| Bảo mật / pháp lý (quy mô L hoặc ngành quản lý) | | | |

Hàng Chủ sản phẩm do agent ghi ngày 2026-12-24 theo lựa chọn "Ghi chữ ký GO cho tôi" của chủ dự án trong phiên làm việc; không phải chữ ký tay.
