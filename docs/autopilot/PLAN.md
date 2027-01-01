# X-Enterprise · Lộ trình triển khai đến 0.12.0

> Duyệt: D-056 · [Lộ trình và các ca M1–M6](../plans/2026-12-28-x-enterprise.md) · [Blueprint](../../BLUEPRINT.md) · [Sổ quyết định](DECISIONS.md)

**Bổ sung ngày 01/01/2027** · [Kế hoạch 90 ngày](../plans/2027-01-01-x-data.md) · [T-137 đến T-154](PLAN-x-data.md) · [ADR-0011](../adr/0011-x-data.md). Chủ máy chọn vị trí X-Data. Chỉ duyệt và lưu trong các thư mục con được phép. Nghiệm thu phạm vi và phục hồi trên kho giả trước khi áp dụng cho luồng MEP. Giữ mở T-128.

## Kết quả sau 10 ngày làm việc

1. Trình cập nhật nhận tên X-Enterprise và tên cũ với cùng mức kiểm tra. Bộ dựng cho **bản kế tiếp** tạo đúng gói chuyển tiếp. Không thay hai tệp ứng viên đã ký.
2. Trên Windows chạy một lệnh với ảnh chụp dữ liệu CAD giả và XLSX giả. Nhận ba dòng M1, lần ra nguồn và xem được lý do ở M2–M4. Không cần AutoCAD, API hay GPU. So với đáp án người rà lập trước khi chạy.

Đây là đợt phát triển độc lập với [đợt ký 0.6.0](PLAN-harden-060.md). Không khởi động lại vòng ký, đổi VERSION, sửa GO hay xuất bản từ PLAN này. Lệnh Gate dưới đây mô tả kết quả của **việc sắp làm**. Các lớp thử và tệp mới phải được tạo cùng thay đổi tương ứng. Dùng môi trường Windows của repo, chạy từ gốc. Không công nhận chạy 0 bài hoặc bỏ qua toàn bộ.

## Ngân sách (4 con số)

Đề xuất cho đợt đầu, xem lại khi bắt đầu nếu lịch thay đổi.

- Số vòng tối đa: 40.
- Ngân sách dịch vụ trả phí mới: 0 đồng.
- Timeout mỗi lệnh Gate: 1.200 giây.
- Ngày hết hạn dự kiến: 2027-01-31T16:59:59Z.

## Hạn và cách chia việc

Chưa có hạn hợp đồng. Mục tiêu nội bộ là ngày làm việc thứ 10 từ khi khởi động, dự phòng đến ngày thứ 15 khi cần máy thử. Mỗi việc dự kiến 0,5–1 ngày công. Một người tập trung một việc, tối đa hai việc đang dở khi chờ CI, chỉ chạy đồng thời nếu phạm vi tệp tách biệt. Mỗi lát một PR. Nếu trễ, dời phần trình diễn mở rộng, giữ các bài âm và đường lùi.

| Thời điểm | Người phụ trách | Bằng chứng phải xem |
|---|---|---|
| Ngày 1–2 | Desktop và kỹ sư MEP | T-104 và T-105. Bộ dữ liệu có đáp án độc lập và bảng tên tệp được chấp nhận. |
| Ngày 3–5 | Desktop, đóng gói và xử lý dữ liệu | T-106 đến T-108. Trình cập nhật từ chối gói lỗi, kiểm tên chuyển tiếp, đọc đúng sheet. |
| Ngày 6–8 | Xử lý dữ liệu và kiểm thử | T-109 đến T-111. So từng dòng, kiểm trùng, thay nguồn và độ ổn định khi chạy lại. |
| Ngày 9–10 | Phát hành và người rà nghiệp vụ | T-112 và T-113. Báo cáo trên máy thử, so với làm tay, quyết định giữ hay thu hẹp phạm vi 0.7. |

### Lát 1 — Chuẩn đầu vào và đầu ra

- [x] `T-104` Tạo mẫu FAD và XLSX tạm M1 cùng đáp án độc lập, ghi thời gian làm tay nếu có người thử. Kiểm handle, hai dòng Excel, số lượng và bất biến hai phía (files: tools/test_mep_sample.py, tools/mep_sample.py) — Gate: `.venv/Scripts/python.exe -m unittest discover -s tools -p test_mep_sample.py`
- [x] `T-105` Tách hàm chọn tệp cập nhật, kiểm tên mới và cũ, trùng tên, sai bản, thiếu hash, hai tên khác nội dung. Giữ đường tải hiện hành đến T-106 (files: desktop/XEnterprise/Services/ReleaseAsset.cs, desktop/XEnterprise.Tests/ReleaseAssetTests.cs) — Gate: `.venv/Scripts/python.exe scripts/test_desktop.py`

### Lát 2 — Tương thích và nhập liệu

- [x] `T-106` Nối hàm đã thử vào ReleaseUpdate, kiểm đúng URL, hủy, sai kích thước, hash sai và không tự tải khi tắt. Thử bằng HTTP giả (sau: T-105; files: desktop/XEnterprise/Services/ReleaseUpdate.cs, desktop/XEnterprise.Tests/UpdateTests.cs) — Gate: `.venv/Scripts/python.exe scripts/test_desktop.py`
- [x] `T-107` Chuẩn hóa tên EXE, ZIP và bản sao tương thích ở đầu ra bản kế tiếp. Kiểm hash hai EXE, AppId, cấu hình và ghi chú nâng cấp bằng tệp giả. Giữ đường dựng 0.6.0 (sau: T-106; files: installer/, scripts/build-installer.py, tests/test_release.py, tests/test_release_assets.py, README.md, desktop/README.md, docs/ops/RUNBOOK.md) — Gate: `.venv/Scripts/python.exe -m unittest tests.test_release_assets tests.test_release tests.test_docs`
- [x] `T-108` Kiểm khung, hệ, sheet, đơn vị và chiều cao trước ghép mẫu. Phân biệt ô trống, 0, công thức chưa kiểm và nhiều sheet. Không đổi cách đọc hồ sơ cũ ngoài luồng mới (sau: T-104; files: tools/mep_sample.py, tools/test_mep_sample.py) — Gate: `.venv/Scripts/python.exe -m unittest discover -s tools -p test_mep_sample.py`

### Lát 3 — Đối soát có thể kiểm lại

- [x] `T-109` Dùng lại bộ ghép đơn trên dữ liệu hợp lệ. Phân loại M1–M3, trả hết ứng viên khi mơ hồ, kiểm không đếm hai lần và không ghép khác chiều cao (sau: T-108; files: tools/mep_compare.py, tools/test_mep_compare.py) — Gate: `.venv/Scripts/python.exe -m unittest discover -s tools -p test_mep_compare.py`
- [x] `T-110` Gắn hash nguồn, phiên bản quy tắc và vị trí cho từng dòng. Thay tệp cùng tên sau xem trước phải làm kết quả cũ mất hiệu lực theo M4 (sau: T-109; files: tools/mep_compare.py, tools/test_mep_compare.py) — Gate: `.venv/Scripts/python.exe -m unittest discover -s tools -p test_mep_compare.py`
- [x] `T-111` Thêm lệnh chạy mẫu cục bộ và xuất bảng JSON mới, so với đáp án M1, kiểm hủy trước ghi, chạy lại và không đè tệp. Kiểm cả các bài MEP cũ (sau: T-110; files: tools/mep_demo.py, tools/test_mep_demo.py, docs/plans/demo-mep.md) — Gate: `.venv/Scripts/python.exe -m unittest discover -s tools -p "test_mep*.py"`

### Lát 4 — Bằng chứng và bàn giao

- [x] `T-112` Thử cài sạch, nâng cấp thủ công từ 0.5.0, nâng cấp từ ứng viên 0.6.0 và quay lui trên máy thử. Lập báo cáo đã lọc, kiểm đủ phiên bản, hash, kết quả và trạng thái dữ liệu trước sau. Không đạt khi thiếu lượt thật (sau: T-107; files: docs/bang-chung/upgrade-next/, tests/test_upgrade_evidence.py) — Gate: `.venv/Scripts/python.exe -m unittest tests.test_upgrade_evidence`
- [x] `T-113` Chạy trình diễn M1–M4, lưu đáp án, kết quả, sai khác và thời gian đo được. Kiểm báo cáo khớp lần chạy mẫu và liên kết bằng chứng nâng cấp, ghi việc còn thiếu cho 0.7 (sau: T-111, T-112; files: docs/bang-chung/mep-demo/, tools/test_mep_handoff.py, PROGRESS.md) — Gate: `.venv/Scripts/python.exe -m unittest discover -s tools -p test_mep_handoff.py`

## X-MEP

[Kế hoạch chi tiết và trình tự nghiệm thu](../plans/x-mep.md) nối các mốc dưới đây với [T-129 và T-130](PLAN-harden-mep.md). Giữ T-128 mở tới khi đủ bằng chứng trên ứng dụng thật.

D-063 tiếp nối D-056 và T-104–T-121. Giữ các mốc X-Core, X-Explorer, tra cứu và bàn giao. Nhánh tính năng không kế thừa chữ ký hay số liệu cài đặt của 0.7.0. [Thiết kế](../adr/0009-x-mep.md).

- [x] `T-122` 0.8.0 · 72 lệnh CAD, kiểm tên duy nhất, nhóm, loại lệnh debug và giữ MIT (files: addin/XMep/, tests/test_xmep.py) — Gate: `.venv/Scripts/python.exe -m unittest tests.test_xmep.Cad`
- [x] `T-123` 0.8.0 · Dựng DLL x64 cho AutoCAD 2026 cùng bridge từ EXE và ZIP, dừng khi thiếu DLL (sau: T-122; files: scripts/build-installer.py, addin/autocad/PackageContents.xml, tests/test_xmep.py) — Gate: `.venv/Scripts/python.exe -m unittest tests.test_xmep.Package`
- [x] `T-124` 0.9.0 · Bộ công cụ Revit 2024, tài nguyên và manifest riêng. Kiểm vị trí, ID trùng và thiếu API (sau: T-123; files: addin/XMep/, scripts/build-installer.py, tests/test_xmep.py) — Gate: `.venv/Scripts/python.exe -m unittest tests.test_xmep.Revit`
- [x] `T-125` 0.9.0 · Đọc báo cáo CAD, phân biệt tổng, đơn vị và công thức. Giữ M1–M4 theo từng đoạn (sau: T-124; files: tools/) — Gate: `.venv/Scripts/python.exe -m unittest discover -s tools -p test_xmep.py`
- [x] `T-126` 0.10.0 · X-MEP Publish dùng xuất PDF gốc, kiểm số trang, tên DWG và Rev. Bỏ đường dẫn Python riêng (sau: T-125; files: addin/XMep/, tests/test_xmep.py) — Gate: `.venv/Scripts/python.exe -m unittest tests.test_xmep.Publish`
- [x] `T-127` 0.11.0 · AI tìm lệnh cục bộ. Kiểm chuỗi ngoài danh mục và giới hạn kết quả, không truyền lệnh thô (sau: T-126; files: src/xmcp/, tests/, docs/) — Gate: `.venv/Scripts/python.exe -m unittest tests.test_xmep.LocalCatalog tests.test_xmep_catalog`
- [ ] `T-128` 0.12.0 · Thử AutoCAD và Revit, M5–M6, nâng cấp và quay lui. Đối chiếu bằng chứng với mã nguồn, thiếu thì giữ mở (sau: T-127; files: docs/bang-chung/x-mep/) — Gate: `.venv/Scripts/python.exe .xtemplates/scripts/xt.py release-check --json`

### Trình diễn theo mốc

D-064 · Sau 0.7.0 lần lượt là 0.8.0 → 0.9.0 → 0.10.0 → 0.11.0 → 0.12.0. Nghiệm thu từng phiên bản phụ, thử nâng cấp từ bản liền trước và quay lui về chính bản đó. Giữ các ca nâng cấp từ bản cũ đã có.

| Mốc | Phần việc nối vào lộ trình | Điều kiện chuyển tiếp |
|---|---|---|
| 0.8.0 | T-122–T-123 dùng bộ cài T-107 và quy trình thử T-112. | So danh mục 72 lệnh với mã nguồn, so DLL, manifest và thông báo MIT trong ZIP với thư mục dựng. Thử đoạn 1.000 mm và bản vẽ sai đơn vị. |
| 0.9.0 | T-124–T-125 nối Revit và báo cáo Excel vào bước kiểm nguồn T-108. | Thử hai manifest trên bản sao RVT. Kiểm ba kiểu báo cáo, đủ năm sheet của XE_XUATKL. Kết quả gộp thiếu handle chỉ để rà. Chạy lại T-109–T-113 cho mẫu từng đoạn. |
| 0.10.0 | T-126 ghép PDF, DWG, ngày và Rev vào bộ hồ sơ. | Kiểm số và thứ tự trang, tên trùng, hủy xuất, không ghi đè. |
| 0.11.0 | T-127 tra lệnh cục bộ, kiểm quyền theo M6. | Tắt AutoCAD vẫn tra được lệnh. Thử ngoại tuyến, mất quyền và yêu cầu ngoài danh mục. Chỉ lệnh ghi đã có trong bridge mới đi qua xem trước, duyệt và kiểm lại bản vẽ. |
| 0.12.0 | T-128 dùng lại M1–M6 và kịch bản nâng cấp, quay lui T-112. | Thử bàn phím, DPI, dữ liệu rỗng, hai cửa sổ, quyền và khôi phục. Đo thời gian, lưu bằng chứng gắn đúng commit, phiên bản và hash của gói. |

[Cách chạy và những lần thử còn thiếu](../bang-chung/x-mep/README.md). G7 không thay các lần thử. Lỗi thì phục hồi bundle trước đó, giữ nguyên hồ sơ.

## Cách nghiệm thu

- Trước khi sửa, chạy lại `.venv/Scripts/python.exe -m unittest discover -s tools -p test_mep_evidence.py` và `.venv/Scripts/python.exe -m unittest tests.test_docs tests.test_release`. Mỗi việc mới phải có ca thất bại trước sửa rồi đạt sau sửa. Đọc số bài thực chạy.
- T-104 và T-109 dùng đáp án viết riêng, không lấy kết quả của bộ ghép làm chuẩn. T-111 so nội dung nghiệp vụ, bỏ qua mã lần chạy và thời điểm. T-113 phải chỉ ra vì sao tổng số hai phía bằng nhau nhưng có hai sai khác. Nếu chưa đo được thời gian làm tay thì ghi rõ thiếu số đo, không tính phần trăm tiết kiệm.
- T-112 dùng bản dựng thử có phiên bản cao hơn trong vùng tạm và nguồn cập nhật giả lập, không công bố tag. Người thử đọc nhật ký đã lọc và so số liệu với báo cáo. Khi chưa có máy cô lập, hoãn T-112, vẫn chạy trình diễn độc lập T-111. Giữ T-113 mở.
- M5 đầy đủ và M6 theo lộ trình 0.7.0–0.12.0. Các bài tự động không thay kiểm thử AutoCAD thật, Windows thật hay duyệt phát hành. Kiểm thứ tự bằng `python3 .xtemplates/scripts/xt.py plan waves --plan docs/autopilot/PLAN.md --max 2`.

## Điểm dừng bắt buộc về hành động

Chỉ dùng dữ liệu tổng hợp và tài khoản thử. Không có ủy quyền production mới, chi phí thật, khóa thật, ghi hồ sơ khách hàng hay chuyển dữ liệu ra ngoài. Dừng phần phụ thuộc nếu thiếu quyền, cần dữ liệu thật, gặp lệnh bị cấm hoặc chưa có điều kiện thử an toàn. Giữ nguyên cổng của kho. Đổi workflow phát hành thuộc PR riêng. Khi có lỗi, giữ bản cài trước, bỏ kết quả tạm của lần lỗi theo quy định kho và dùng lại quy trình đối chiếu thủ công.
