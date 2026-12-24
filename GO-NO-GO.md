# GO/NO-GO — X-MCP · phát hành v0.5.0 · 2026-12-24

> Commit ứng viên: `848bcb2` · Blueprint: `xt.py blueprint-status BLUEPRINT.md --strict --run` → exit 1 (MUST mở: 2, lệnh kiểm đỏ: 0, MUST tick không có lệnh kiểm: 10) · CI trên `848bcb2`: ci, codeql, dependency-audit, readme-smoke, secret-scan đều xanh
> Người kiểm: agent (report-only) · Phạm vi: CLI, hub MCP, add-in AutoCAD, ứng dụng desktop Windows. Bỏ web và mobile (không có).

subject: content 505c0dedc5513b02d1e177235058d6c05fe8c662230f96931ff60e86ce439ff5

## Việc đang chờ chủ dự án

Kết luận hiện tại là **NO-GO**. Làm lần lượt:

1. **Cảnh báo `torch` mức high** (GHSA-63cw-57p8-fm3p, chạy mã qua tệp checkpoint; chỉ ở phần giọng nói, kho chỉ tải model không pickle). Chọn: duyệt ngoại lệ có hạn trong `security-exceptions.json`, hoặc yêu cầu nâng `torch` và thử lại giọng nói.
2. **Ruleset của `main`:** thêm `audit`, `new-dependencies`, `readme-smoke`, `test-desktop-windows` vào kiểm tra bắt buộc (GitHub → Settings → Rules → Rulesets). Guard không cho agent sửa ruleset.
3. **Thử bộ cài** trên máy: `C:\X-Enterprise\X-Enterprise-phat-hanh-050\.build\installer\XMCP-Setup-0.5.0.exe` (SHA-256 `710295694041d92c7b6c1bd4edd849e96dd98a0e19a5548cebb048a01c2065d4`). Sao lưu dữ liệu X-MCP trước.
4. **Cho phép tạo tag `v0.5.0`.** `BASE-REPO-006` chỉ đạt khi tag có thật. Sau việc 1–3, nhắn agent tạo tag annotated; agent tick hai mục còn mở, chạy lại mọi Gate và lập lại `subject` ở trên. Lúc đó mới ký mục 5.

## 1. Đếm

| Mức | PASS | FAIL | N/A |
|---|---|---|---|
| BLOCKER | 6 | 2 | 6 |
| SHOULD | 2 | 1 | 1 |
| NICE | 0 | 0 | 1 |

Dòng 20 chưa có kết quả nên không nằm trong bảng đếm.

## 2. Danh mục kiểm

| # | Mức | Mục | Máy đã chạy: kết quả | Nhãn bằng chứng | Máy đã chạy: bằng chứng | Người đã đọc (tên · ngày) |
|---|---|---|---|---|---|---|
| 1 | BLOCKER | Dựng được từ checkout sạch, không lỗi kiểu hay lint | PASS | real-path | job `gate` trên `848bcb2`; `scripts/build-installer.py` ra `XMCP-Setup-0.5.0.exe` | |
| 2 | BLOCKER | Toàn bộ test xanh | PASS | real-path | `loop verify --all`: 5 Gate và 56 lệnh kiểm blueprint xanh; CI `ci` xanh | |
| 3 | BLOCKER | Blueprint: 0 MUST mở | FAIL | real-path | còn `BASE-DEP-004`, `BASE-REPO-006` | |
| 4 | BLOCKER | Không bí mật trong repo và lịch sử git | PASS | real-path | `secret-scan` trên `848bcb2` xanh | |
| 5 | BLOCKER | Phụ thuộc: 0 lỗ hổng mức cao chưa xử lý; license trong allowlist | FAIL | real-path | Dependabot còn mở `torch` high, chưa có mục trong `security-exceptions.json`; bước `licenses` của `gate` đạt | |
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
| 20 | SHOULD | Người dùng thử luồng chính trên ứng viên | — | real-path | bộ cài ở việc 3 | |

## 2b. Bằng chứng chưa chứng minh

| Phạm vi | Vì sao chưa chứng minh | Kiểm thật khi nào / ai |
|---|---|---|
| Bộ cài: cài mới, nâng từ 0.4.0, gỡ | chỉ dựng, chưa chạy | trước khi ký · chủ dự án |
| Add-in trong AutoCAD có giao diện, `drawing_save` | chỉ thử bằng accoreconsole và bài thuần; HTTP thử với phần AutoCAD giả | khi thử bộ cài |
| Revit; AutoCAD ngoài 2026 | không có host để thử | chưa hẹn |
| Desktop với LM Studio, WSL, ổ mạng, USB thật | các bài đó tự bỏ qua ở CI | khi thử bộ cài |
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
| 3 | BLOCKER | 2 MUST mở | `blueprint-status --strict` | việc 1, 2, 4 ở trên | |
| 5 | BLOCKER | `torch` high chưa có ngoại lệ được duyệt | cảnh báo Dependabot | việc 1 | |
| 15 | SHOULD | Runbook chưa ai chạy thử | — | nhờ một người làm theo `docs/ops/RUNBOOK.md` | chủ: chủ dự án · hạn: 2027-01-24 |

## 4. Kết luận

**NO-GO** — còn hai BLOCKER FAIL (dòng 3 và 5). Rủi ro đã ghi nhận theo D-040 (hạn 2027-01-24) nằm ở các dòng `chấp nhận` của sổ rà.

## 5. Ký

| Vai trò | Tên | Quyết định | Ngày |
|---|---|---|---|
| Chủ sản phẩm | | GO / NO-GO | |
| Kỹ thuật / vận hành | | | |
| Bảo mật / pháp lý (quy mô L hoặc ngành quản lý) | | | |
