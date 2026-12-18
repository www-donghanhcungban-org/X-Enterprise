# PROGRESS.md — X-MCP

> Giai đoạn hiện tại: G0 nghiên cứu và lập kế hoạch · Cập nhật: 2026-12-18 14:54 UTC · Nhánh: claude/x-mcp-hub-plan

## Đang làm

- Chờ chủ dự án duyệt [kế hoạch](docs/plans/2026-12-18-ke-hoach-phat-trien.md) và trả lời 7 câu hỏi ở mục 5 của kế hoạch — trạng thái: chờ người — chỗ dừng: docs/plans/2026-12-18-ke-hoach-phat-trien.md mục 5

## Tiếp theo

1. `T-001` Cài X-Templates vào repo, điền `xt.yaml` (Gate: `python3 .xtemplates/scripts/xt.py doctor`). Sau bước này chép danh sách việc trong kế hoạch sang `docs/autopilot/PLAN.md`.
2. `T-002` Viết `xmcp doctor` (Gate: `python3 -m unittest tests.test_doctor`).
3. `T-003` và `T-004` cần chủ dự án chạy trên máy Windows/WSL thật.
4. Giai đoạn 1 (`T-010`…`T-020`): lõi liên lạc và bàn giao, kiểm được trên Linux.

## Quyết định

- 2026-12-18 Gỡ toàn bộ mã X-Orchestra 0.1 theo yêu cầu của chủ dự án, giữ `LICENSE` — lý do: `stored/23-own-repos-lessons` §8b.3 ghi việc tái dùng repo từng làm mất giấy phép. Mã cũ còn ở commit `2fd4801`.
- 2026-12-18 Phiên này chỉ nghiên cứu và lập kế hoạch, không viết mã hub — lý do: vị trí đặt hub (WSL hay Windows) và phạm vi cần chủ dự án chốt trước.
- 2026-12-18 Đề xuất dùng lại HTTP bridge của Dhcb-Tools thay vì viết add-in CAD mới — lý do: bridge đã có token, luồng xem trước rồi ghi, 56 + 24 lệnh.
- 2026-12-18 Commit theo quy ước X-Templates (`LOOP-HARNESS-027`): không ghi tên model hay URL phiên AI.
- Các quyết định thiết kế K-01…K-14 trong kế hoạch là đề xuất, chưa phải quyết định.

## Bàn giao phiên

- Commit cuối trên nhánh chính: `2fd4801f8b21be288bd48c4e4988b3bc6ae28389` (vẫn là X-Orchestra 0.1; nhánh làm việc chưa merge) · CI: workflow cũ đã bị gỡ cùng mã, nhánh làm việc chưa có CI.
- Lệnh kiểm nhanh: chưa có mã nên chưa có lệnh kiểm.
- Đã chạy trong phiên: máy chủ thử bằng SDK `mcp` 2.3.0 trên Linux, hai client cùng nối qua HTTP, giao thức 2026-07-28, `Host` lạ bị từ chối 421. Mã thử nằm ngoài repo và không được giữ lại.
- Chưa kiểm: mọi thứ trên Windows, AutoCAD, Revit; nhiều CLI khác hãng trên cùng một hub. Danh sách đầy đủ ở mục 6 của tài liệu nghiên cứu.
- Đang chặn: không có điểm chặn kỹ thuật; chờ duyệt.
- Việc dở chưa commit: không.
- Câu hỏi cần người: 7 câu ở mục 5 của kế hoạch; có merge nhánh `claude/x-mcp-hub-plan` vào `main` không; `LICENSE` còn ghi "X-Orchestra contributors", có đổi tên chủ bản quyền không.
