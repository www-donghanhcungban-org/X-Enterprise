# PROGRESS.md — X-Enterprise

## Đang làm

- 02/01/2027 · Chuẩn bị 0.7.0 trên nhánh `fix/phat-hanh-070`. Bản phát hành mới nhất vẫn là [v0.6.0](https://github.com/www-donghanhcungban-org/X-Enterprise/releases/tag/v0.6.0), chưa có tag `v0.7.0`. Còn dựng lại bộ cài, kiểm G7, lập hồ sơ GO mới và ký.
- 02/01/2027 · Đã merge #247–#254:
  - #247 bỏ Dhcb-Tools ([ADR-0012](docs/adr/0012-bo-dhcb-tools.md)), đưa quy ước MEP vào repo.
  - #248, #249, #250 sửa phát hiện audit ở add-in, desktop và Python. #251 sửa X-MEP (xoá nhầm ống, đặt chồng giá).
  - #252 thêm thuộc tính co, lượn, giảm trong kho block.
  - #253 đổi kho hồ sơ thành `x-workspaces`, thêm tab mở nhanh ([ADR-0013](docs/adr/0013-x-workspaces.md)).
  - #254 thêm skill xuất Excel ra PDF và ảnh A3, A4.
- Kho hồ sơ · [PLAN-x-data](docs/autopilot/PLAN-x-data.md). Xong T-137–T-141, T-143. Còn mở:
  - T-142: thử trên cửa sổ thật.
  - T-144: cần máy Autodesk cô lập.
  - T-145, T-146: chuyển dữ liệu và phạm vi nhớ. Chưa có lệnh chuyển, nên kho đang tên `X-Data` giữ nguyên tên.
  - T-148: dựng bộ cài đầy đủ rồi thử cài, nâng cấp, gỡ trên Windows cô lập ([bằng chứng](docs/bang-chung/x-data/package.md)).
- D-076 · Studio khóa mở và xóa video, nêu trong ghi chú phát hành. Treo: lỗi gõ trên Facebook, chưa tái hiện.
- T-128 · [X-MEP](docs/plans/x-mep.md) · Đã thử trên Revit 2024.3 và AutoCAD 2026: xuất PDF và DWG, dời tuyến kèm giá, Undo ([bằng chứng](docs/bang-chung/x-mep/README.md), [ADR-0010](docs/adr/0010-x-mep-revit-bridge.md)). Còn kết cấu liên kết, phát hành nhiều sheet, M5–M6, nâng cấp và quay lui.
- Nợ audit còn ngoại lệ: AUD-CI-002 (hạn 15/01/2027) và AUD-TEST-002 (D-061). Sổ ở [AUDIT-STATUS](docs/ops/AUDIT-STATUS.md).

### Các mốc trước

- 30–31/12/2026 · [Lộ trình X-MEP](docs/autopilot/PLAN.md#x-mep) D-063…D-071, [T-129 và T-130](docs/autopilot/PLAN-harden-mep.md), khung 3.52.0 (#207, D-069).
- 29/12/2026 · Phát hành 0.6.0, T-104 đến T-113 đạt ([ba lượt thử](docs/bang-chung/upgrade-next/trials.json), [M1–M4](docs/bang-chung/mep-demo/README.md)). [Rà sau #196 và #197](docs/ops/AUDIT-DELTA-197.md).
- D-056, D-057 · [Lộ trình đến 2.0](docs/plans/2026-12-28-x-enterprise.md).
- D-051, D-052 · [Rà soát 28/12](docs/ops/AUDIT-REPORT-2026-12-28.md). Còn kiểm thủ công các cửa sổ và lịch đồng bộ.
- 27/12/2026 · [IPC Windows](docs/bang-chung/windows-ipc-2026-12-27.png), số đo ở [TRAPS](TRAPS.md).
- D-024…D-027 · [Desktop Avalonia](desktop/README.md) tích hợp [X-Launch](desktop/README.md#trang-x-launch). Repo ngoài chỉ quản lý đường dẫn và cách chạy.
- D-015 · X-Launch tra đường dẫn trước khi gọi GPU. Xem [bài đo](launcher/README.md#kiểm-tra-quy-trình), [lịch sử hub/CAD](docs/research/2026-12-20-lich-su-hub.md).
- D-006…D-008 · [Hub đa năng](docs/plans/2026-12-20-hub-da-nang.md), [dự án MEP](x-workspaces/projects/README.md), [đối soát DWG](docs/research/2026-12-20-doi-soat-hinh-hoc.md).
- D-002, D-003 · Trước khi bóc, chạy [MepClean](addin/MepClean/README.md) `--audit-only` và gỡ nền Xref trên bản sao.

## Tiếp theo

Tiếp tục các nhánh mẫu MEP và cập nhật bộ cài theo D-056. T-112 cần máy thử Windows riêng.

1. D-001 · `drawing_purge` đã có kiểm tra bảo toàn trước commit. Chạy `dotnet test addin/tests/XmcpPure.Tests` và `dotnet build addin/autocad`. Thử DWG nhiều layout trên AutoCAD 2026, lưu và mở lại trước khi bật dọn hàng loạt.
2. Thử và gộp UNDO sau ghi, `text_replace` với MText xen mã định dạng, đo ghi DWG nặng. `layer_set` đã qua hub, `entity_delete` mới thử trực tiếp add-in.
3. T-034 · [Codex đã đọc/ghi, Claude Code đã nối](docs/bang-chung/giai-doan-4/client-that-cad.md). Thử CAD tương tác với Claude Code, Antigravity và DXF xuất thật.
4. Hoãn T-044 (X-Office chỉ đọc), T-033/T-045 (WSL, ADR-0001) và COM (chậm, cần `pywin32`, thiếu CI).

## Quyết định

- ADR-0001/0002 · Hub Windows, add-in AutoCAD độc lập. Mặc định loopback. Không chạy script repo khác (`loop_verdict=None`, tắt `core.fsmonitor`), ghi GitHub hay ghi repo khác ngoài snapshot bật rõ ràng.
- K-01/02 · `xmcp stdio` dùng SQLite WAL, `BEGIN IMMEDIATE`. `search` chỉ thấy tin của bên gọi, bàn giao chung toàn hub. Ghim `mcp==2.4.1`, snapshot bỏ `title` tự sinh. K-03…14 còn là đề xuất.
- `xmcp doctor` chỉ đọc, không xem nội dung token. `merge_hard_exceptions: auto` kể cả PR auth khi CI xanh và main được bảo vệ (LOOP-STOP-005). Chuyển `human` khi giữ dữ liệu thật. `ai_attribution: forbid` cấm tên model và URL phiên trong commit.

## Bàn giao phiên

- Mốc main gần nhất là `6d66d87` (#254). Worktree mới trên Windows chạy `python scripts/setup_windows.py` một lần (AUD-HAR-009). PR báo `MERGE` và CI xanh thì merge, không hỏi.
- T-114 đến T-118 đã đối chiếu trên main. T-119 có [kết quả Windows và AutoCAD](docs/ops/AUDIT-REPORT-2026-12-28.md). Giữ riêng quyết định G7.
- [GO-NO-GO](GO-NO-GO.md) hiện là hồ sơ của 0.5.0. Không dùng kết quả cũ cho bản 0.7.0.
- `python scripts/check_project.py`, thêm `--desktop` hoặc chạy riêng `python scripts/test_desktop.py`. Ngưỡng coverage 97% chỉ áp dụng cho `src/xmcp`. CI kiểm C# thuần, ghi kết quả AutoCAD thật ở `docs/bang-chung/`.
- Chưa thử Revit ngoài 2024.3, AutoCAD ngoài 2026, Antigravity, nhiều CLI khác hãng đồng thời và bộ conformance MCP chính thức. Còn 7 câu ở mục 5 của [kế hoạch](docs/plans/2026-12-18-ke-hoach-phat-trien.md).
