# PROGRESS.md — X-MCP

## Đang làm

- D-024…D-027 · [Desktop Avalonia](desktop/README.md) đã tích hợp [X-Launch](desktop/README.md#trang-x-launch). Bản riêng đã gỡ. Repo ngoài chỉ quản lý đường dẫn và cách chạy theo Double Folder. Trước khi chuyển thêm chức năng, thử gõ, chat dài, RAM và thời gian mở trên Windows với LM Studio và X-Typing. Lõi gõ ghim PR #16 (1.6.0, `65e4010`), cập nhật khi merge.
- D-015 · X-Launch tra đường dẫn, xung đột và bảng trước khi gọi GPU. LoRA chỉ qua `/lora`. Xem [bài đo](launcher/README.md#kiểm-tra-quy-trình) và [lịch sử hub/CAD](docs/research/2026-12-20-lich-su-hub.md).
- D-008 · [Hub đa năng](docs/plans/2026-12-20-hub-da-nang.md) theo [ADR-0003](docs/adr/0003-hub-da-nang.md). Office có CLI. VPS, website và webapp chưa nối máy chủ.
- D-006, D-007 · [Dự án MEP mới](workspaces/projects/README.md) vào `workspaces/projects/`, giữ nguồn cũ ở `cad/`. [Đối soát DWG mm](docs/research/2026-12-20-doi-soat-hinh-hoc.md) đã ghép đơn theo khung và xuất vật tư. Rà manifest, khung bao, hai bảng Excel, cờ, dư hai chiều, chiều cao và định mức thiếu.
- D-002, D-003 · Trước khi bóc, chạy [MepClean](addin/MepClean/README.md) `--audit-only`, rà CSV rồi gỡ MEP nền Xref đã bind trên bản sao. Giữ thiết kế chính. Mẫu mở lại còn 328.120 phần tử sau khi gỡ 3.785 Model và 328 lồng. Kiểm DIM, tim tuyến, chồng nét, khe hở và phạm vi thiếu. Tên, layer và chiều dài nét chưa đủ để duyệt BOQ.

## Tiếp theo

1. D-001 · `drawing_purge` đã có kiểm tra bảo toàn trước commit. Chạy `dotnet test addin/tests/XmcpPure.Tests` và `dotnet build addin/autocad`. Thử DWG nhiều layout trên AutoCAD 2026, lưu và mở lại trước khi bật dọn hàng loạt.
2. Thử và gộp UNDO sau ghi, `text_replace` với MText xen mã định dạng, đo ghi DWG nặng, job dài và `/cancel`. Rà lệnh còn phụ thuộc Dhcb-Tools (CSV, thuộc tính, vẽ). `layer_set` đã qua hub, `entity_delete` mới thử trực tiếp add-in.
3. T-034 · [Codex đã đọc/ghi, Claude Code đã nối](docs/bang-chung/giai-doan-4/client-that-cad.md). Thử CAD tương tác với Claude Code, Antigravity, `cad_job` dài và DXF xuất thật.
4. Hoãn T-044 (X-Office chỉ đọc), T-033/T-045 (WSL, ADR-0001) và COM (chậm, cần `pywin32`, thiếu CI).

## Quyết định

- ADR-0001/0002 · Hub Windows, add-in AutoCAD độc lập. Mặc định loopback. Không chạy script repo khác (`loop_verdict=None`, tắt `core.fsmonitor`), ghi GitHub hay ghi repo khác ngoài snapshot bật rõ ràng.
- K-01/02 · `xmcp stdio` dùng SQLite WAL, `BEGIN IMMEDIATE`. `search` chỉ thấy tin của bên gọi, bàn giao chung toàn hub. Ghim `mcp==2.4.0` từ 2026-12-19 (trước là 2.3.0), snapshot bỏ `title` tự sinh. K-03…14 còn là đề xuất.
- `xmcp doctor` chỉ đọc, không xem nội dung token. `merge_hard_exceptions: auto` kể cả PR auth khi CI xanh và main được bảo vệ (LOOP-STOP-005). Chuyển `human` khi giữ dữ liệu thật. `ai_attribution: forbid` cấm tên model và URL phiên trong commit.

## Bàn giao phiên

- Trước X-Templates v3.47.0 là `50940b9` (#96). Sau khi di chuyển, kiểm `.venv/Scripts/python.exe -c "import xmcp; print(xmcp.__file__)"`.
- #88 `37d086b` đạt test và quét mã. #89 `516f23b` thêm quét phụ thuộc mỗi PR và test launcher/Office. Bản 0.5.0 chờ kiểm phát hành.
- `python scripts/check_project.py`, thêm `--desktop` hoặc chạy riêng `python scripts/test_desktop.py`. Coverage 99% chỉ áp dụng phần hub đã cấu hình. CI kiểm C# thuần, ghi kết quả AutoCAD thật ở `docs/bang-chung/`.
- Chưa thử Revit, AutoCAD ngoài 2026, Antigravity, nhiều CLI khác hãng đồng thời và bộ conformance MCP chính thức. Còn 7 câu ở mục 5 của [kế hoạch](docs/plans/2026-12-18-ke-hoach-phat-trien.md).
