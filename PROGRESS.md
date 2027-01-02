# PROGRESS.md — X-Enterprise

## Đang làm

- 02/01/2027 · Worktree mới trên Windows chạy `python scripts/setup_windows.py` một lần (AUD-HAR-009).

- 02/01/2027 · #242, #243, #245 đã merge. T-143 đã tick (Gate 79 bài, CI Linux của #242 xanh). T-148 chưa tick: còn dựng lại bộ cài đầy đủ và thử cài, nâng cấp, gỡ trên Windows cô lập ([bằng chứng](docs/bang-chung/x-data/package.md)). Việc còn lại của X-Data chờ T-142 (thử cửa sổ thật) và T-144 (máy Autodesk cô lập).

- 02/01/2027 · Đã merge #233, #235–#240 (T-142, T-143, AUD-SEC-013/014); đóng #234, giữ ProtectedData 10.x. Chủ dự án: PR báo `MERGE` và CI xanh thì merge, không hỏi. T-142 chưa tick: còn thử cửa sổ thật. T-143 chưa tick: đối chiếu đủ đề bài và chạy Linux qua CI. T-144 cần máy Autodesk cô lập. Studio khóa mở/xóa video (D-076), nêu trước phát hành. Treo: lỗi gõ trên Facebook (chưa tái hiện), hồ sơ GO 0.7.0. Worktree cần `.venv` riêng kèm shim `.venv/bin`.

- 01/01/2027 · D-072 · [X-Data](docs/autopilot/PLAN-x-data.md). #223–224 kiểm kho và thao tác tệp. T-141 giới hạn Tệp ở gốc ảo, lọc tab và ghim cũ. Chưa hỗ trợ mở ngoài, bảng tạm tệp, xóa, tạo thư mục hoặc xem trước ngoài văn bản nhỏ. T-142–144 còn các điểm vào desktop, Office và CAD. Chưa chuyển dữ liệu hoặc phát hành.

- 31/12/2026 · T-128 · [D-071](docs/adr/0010-x-mep-revit-bridge.md) · Revit 2024.3 qua bridge riêng đã thử ống tròn và chữ nhật. Khi nâng rồi hạ tuyến, 5 giá tự đổi chiều dài ty 1.200 → 1.000 → 1.100 mm, giữ ID và Undo cả sàn thử. [Bằng chứng](docs/bang-chung/x-mep/README.md). Còn kiểm kết cấu liên kết, phát hành nhiều sheet và chuyển phiên bản.

- 31/12/2026 · T-128 · [#211](https://github.com/www-donghanhcungban-org/X-Enterprise/pull/211) đã xuất và mở lại M000 DWG, thử Kéo tuyến, 5 đai và Undo trên L2 qua giao diện. [D-070](docs/adr/0010-x-mep-revit-bridge.md) thêm đường đọc riêng X-MEP Revit. Còn kiểm bridge trên RVT, lệnh ghi có duyệt, đặt lặp và chuyển phiên bản.

- 31/12/2026 · T-128 · #209 (`65dabd1`) kiểm đủ 25 family. [Revit 2024.3 xuất M000 và M001](docs/bang-chung/x-mep/README.md) đạt hai PDF A3 trên bản sao. Mẫu DWG mặc định bị chặn do Xref và Layer. Đã phục hồi hai manifest, RVT không đổi. Còn các ca ứng dụng và chuyển phiên bản.

- T-128 · Sau #208, đã [kiểm gói thử, xuất Excel hai lần và cài cô lập](docs/bang-chung/x-mep/README.md). Còn thử đăng ký thật trên máy thử, RVT và Publish, M5–M6 toàn luồng, nâng cấp và quay lui theo cặp phiên bản.

- 30/12/2026 · #206 (`36e43dc`) nối [kế hoạch X-MEP](docs/plans/x-mep.md), #207 (`e75c041`) nâng khung 3.52.0 và giữ worktree theo D-069. [Kiểm tổng Excel và dựng thử Revit 2024](docs/bang-chung/x-mep/README.md). T-128 còn thử trên RVT, bàn giao, nâng cấp và quay lui.

- 30/12/2026 · D-065 · [T-129 và T-130](docs/autopilot/PLAN-harden-mep.md) bảo toàn tệp Excel và kiểm lại quyền trước khi trả dữ liệu MCP. [Kết quả Windows](docs/bang-chung/x-mep/README.md#kiểm-tra-d-065). Giữ mở T-128 và vòng ký 0.7.0.

- 30/12/2026 · D-063, D-064 · [X-MEP trong lộ trình chung](docs/autopilot/PLAN.md#x-mep). [Đã kiểm trên Windows](docs/bang-chung/x-mep/README.md) với AutoCAD 2026, Excel và danh mục MCP 72 lệnh. Tiến từng mốc 0.8.0 (CAD), 0.9.0 (Revit và Excel), 0.10.0 (Publish), 0.11.0 (tra lệnh và quyền), 0.12.0 (T-128, bàn giao). Còn thử trên Revit 2024, kiểm M5–M6, nâng cấp và quay lui giữa hai bản liền kề. Bản dựng thử X-MEP 0.7.0 chỉ dùng đối chiếu nội bộ, tách khỏi ứng viên phát hành.

- 29/12/2026 · [Rà sau #196 và #197](docs/ops/AUDIT-DELTA-197.md) tại `6224110`. Đã xử lý 7/9 ngoại lệ, còn AUD-CI-002 và AUD-TEST-002 theo D-061. D-062 bổ sung kiểm giấy phép và đầu vào Studio. Bản 0.7.0 cần kiểm lại G7 và lập hồ sơ GO mới cho nội dung đã thay đổi.

- 29/12/2026 đã phát hành [v0.6.0](https://github.com/www-donghanhcungban-org/X-Enterprise/releases/tag/v0.6.0). T-104 đến T-113 đạt ([ba lượt thử](docs/bang-chung/upgrade-next/trials.json), [M1–M4](docs/bang-chung/mep-demo/README.md)). Còn G7 và ký GO cho 0.7.0.
- D-056, D-057 · [Lộ trình đến 2.0](docs/plans/2026-12-28-x-enterprise.md), [đối chiếu T-114 đến T-118](docs/ops/AUDIT-REPORT-2026-12-28.md).

### Các mốc trước

- D-051, D-052 · [Rà soát 28/12](docs/ops/AUDIT-REPORT-2026-12-28.md). Còn kiểm thủ công các cửa sổ và lịch đồng bộ.
- 27/12/2026 · [IPC Windows](docs/bang-chung/windows-ipc-2026-12-27.png), số đo ở [TRAPS](TRAPS.md).
- D-024…D-027 · [Desktop Avalonia](desktop/README.md) tích hợp [X-Launch](desktop/README.md#trang-x-launch). Repo ngoài chỉ quản lý đường dẫn và cách chạy.
- D-015 · X-Launch tra đường dẫn trước khi gọi GPU. Xem [bài đo](launcher/README.md#kiểm-tra-quy-trình), [lịch sử hub/CAD](docs/research/2026-12-20-lich-su-hub.md).
- D-006…D-008 · [Hub đa năng](docs/plans/2026-12-20-hub-da-nang.md), [dự án MEP](workspaces/projects/README.md), [đối soát DWG](docs/research/2026-12-20-doi-soat-hinh-hoc.md).
- D-002, D-003 · Trước khi bóc, chạy [MepClean](addin/MepClean/README.md) `--audit-only` và gỡ nền Xref trên bản sao.

## Tiếp theo

Tiếp tục các nhánh mẫu MEP và cập nhật bộ cài theo D-056. T-112 cần máy thử Windows riêng.

1. D-001 · `drawing_purge` đã có kiểm tra bảo toàn trước commit. Chạy `dotnet test addin/tests/XmcpPure.Tests` và `dotnet build addin/autocad`. Thử DWG nhiều layout trên AutoCAD 2026, lưu và mở lại trước khi bật dọn hàng loạt.
2. Thử và gộp UNDO sau ghi, `text_replace` với MText xen mã định dạng, đo ghi DWG nặng, job dài và `/cancel`. Rà lệnh còn phụ thuộc Dhcb-Tools (CSV, thuộc tính, vẽ). `layer_set` đã qua hub, `entity_delete` mới thử trực tiếp add-in.
3. T-034 · [Codex đã đọc/ghi, Claude Code đã nối](docs/bang-chung/giai-doan-4/client-that-cad.md). Thử CAD tương tác với Claude Code, Antigravity, `cad_job` dài và DXF xuất thật.
4. Hoãn T-044 (X-Office chỉ đọc), T-033/T-045 (WSL, ADR-0001) và COM (chậm, cần `pywin32`, thiếu CI).

## Quyết định

- ADR-0001/0002 · Hub Windows, add-in AutoCAD độc lập. Mặc định loopback. Không chạy script repo khác (`loop_verdict=None`, tắt `core.fsmonitor`), ghi GitHub hay ghi repo khác ngoài snapshot bật rõ ràng.
- K-01/02 · `xmcp stdio` dùng SQLite WAL, `BEGIN IMMEDIATE`. `search` chỉ thấy tin của bên gọi, bàn giao chung toàn hub. Ghim `mcp==2.4.0` từ 2026-12-19 (trước là 2.3.0), snapshot bỏ `title` tự sinh. K-03…14 còn là đề xuất.
- `xmcp doctor` chỉ đọc, không xem nội dung token. `merge_hard_exceptions: auto` kể cả PR auth khi CI xanh và main được bảo vệ (LOOP-STOP-005). Chuyển `human` khi giữ dữ liệu thật. `ai_attribution: forbid` cấm tên model và URL phiên trong commit.

## Bàn giao phiên

- T-114 đến T-118 đã đối chiếu trên main. T-119 có [kết quả Windows và AutoCAD](docs/ops/AUDIT-REPORT-2026-12-28.md). Giữ riêng quyết định G7.

- Lệnh chia việc đợt đầu là `python3 .xtemplates/scripts/xt.py plan waves --plan docs/autopilot/PLAN-harden-integrity.md --max 2`. Vòng ký cũ vẫn bị chặn. Không dùng kết quả GO cũ cho bản sửa. Hạn rà nợ gần nhất là 15/01/2027.
- Trước X-Templates v3.47.0 là `50940b9` (#96). Sau khi di chuyển, kiểm `.venv/Scripts/python.exe -c "import xmcp; print(xmcp.__file__)"`.
- #88 `37d086b` đạt test và quét mã. #89 `516f23b` thêm quét phụ thuộc mỗi PR và test launcher/Office. Xem [hồ sơ 0.5.0](GO-NO-GO.md).
- `python scripts/check_project.py`, thêm `--desktop` hoặc chạy riêng `python scripts/test_desktop.py`. Coverage 99% chỉ áp dụng phần hub đã cấu hình. CI kiểm C# thuần, ghi kết quả AutoCAD thật ở `docs/bang-chung/`.
- Chưa thử Revit, AutoCAD ngoài 2026, Antigravity, nhiều CLI khác hãng đồng thời và bộ conformance MCP chính thức. Còn 7 câu ở mục 5 của [kế hoạch](docs/plans/2026-12-18-ke-hoach-phat-trien.md).
