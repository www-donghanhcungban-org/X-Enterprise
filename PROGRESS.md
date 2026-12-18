# PROGRESS.md — X-MCP

> Giai đoạn hiện tại: G0 nghiên cứu và lập kế hoạch · Cập nhật: 2026-12-18 16:00 UTC · Nhánh: feat/t-010-store

## Đang làm

- `T-001`, `T-002` đã merge (#2). `T-010` (`src/xmcp/store.py`) xong, Gate xanh cục bộ (coverage 99%) — chỗ dừng: nhánh feat/t-010-store, chưa mở PR. Máy Windows: cổng commit cần `.venv/bin` — đã tạo junction tới `.venv/Scripts` (cục bộ, bị ignore).
- Chờ chủ dự án chạy `xmcp doctor` trên máy Windows/WSL (`T-003`) và trả lời 7 câu ở mục 5 của kế hoạch

## Tiếp theo

1. `T-003` Chủ dự án chạy `python3 -m xmcp doctor --json` (cần `pip install -e .`), chọn phương án A/B/C, ghi ADR-0001 (Gate: `test -f docs/adr/0001-vi-tri-hub.md`)
2. `T-004` Nối Claude Code và Codex CLI thật vào một máy chủ thử (Gate: `test -f docs/bang-chung/giai-doan-0/client-that.md`)
3. `T-011` Token theo AI, kiểm `Host`/`Origin` (Gate: `python3 -m unittest tests.test_auth`), rồi `T-012` sổ repo

## Quyết định

- 2026-12-18 `merge_hard_exceptions: auto` theo chọn trực tiếp của chủ dự án (LOOP-STOP-005): máy được merge PR chạm đường dẫn nhạy cảm (auth…) khi CI xanh. Rủi ro đã nêu: hub giữ token và sẽ ghi vào AutoCAD/Revit; lớp đỡ là CI + ruleset nhánh. Đổi lại thành `human` nếu hub bắt đầu giữ dữ liệu thật.

- 2026-12-18 Gỡ toàn bộ mã X-Orchestra 0.1 theo yêu cầu của chủ dự án, giữ `LICENSE` — lý do: `stored/23-own-repos-lessons` §8b.3 ghi việc tái dùng repo từng làm mất giấy phép. Mã cũ còn ở commit `2fd4801`.
- 2026-12-18 Phiên này chỉ nghiên cứu và lập kế hoạch, không viết mã hub — lý do: vị trí đặt hub (WSL hay Windows) và phạm vi cần chủ dự án chốt trước.
- 2026-12-18 Đề xuất dùng lại HTTP bridge của Dhcb-Tools thay vì viết add-in CAD mới — lý do: bridge đã có token, luồng xem trước rồi ghi, 56 + 24 lệnh.
- 2026-12-18 Commit theo quy ước X-Templates (`LOOP-HARNESS-027`): không ghi tên model hay URL phiên AI.
- 2026-12-18 Cài X-Templates 3.45.0 (preset safe, harness codex, không `--with-github`); `merge_actor: human` vì chưa có workflow pr-steward; `ai_attribution: forbid` — lý do: khớp quy ước các repo khác của chủ dự án.
- 2026-12-18 `xmcp doctor` chỉ đọc: không đọc nội dung token, chỉ kiểm file tồn tại; gợi ý A/B/C chỉ là gợi ý — lý do: quyết định vị trí hub thuộc T-003.
- Các quyết định thiết kế K-01…K-14 trong kế hoạch là đề xuất, chưa phải quyết định.

## Bàn giao phiên

- Commit cuối trên nhánh chính: `2fd4801f8b21be288bd48c4e4988b3bc6ae28389` (vẫn là X-Orchestra 0.1; nhánh làm việc chưa merge) · CI: workflow cũ đã bị gỡ cùng mã, nhánh làm việc chưa có CI.
- Lệnh kiểm nhanh: `.venv/bin/ruff check src tests && .venv/bin/mypy && .venv/bin/coverage run -m unittest discover -s tests -t . && .venv/bin/coverage report` → xem lần chạy gate cuối của phiên.
- Đã chạy trong phiên: máy chủ thử bằng SDK `mcp` 2.3.0 trên Linux, hai client cùng nối qua HTTP, giao thức 2026-07-28, `Host` lạ bị từ chối 421. Mã thử nằm ngoài repo và không được giữ lại.
- Chưa kiểm: mọi thứ trên Windows, AutoCAD, Revit; nhiều CLI khác hãng trên cùng một hub. Danh sách đầy đủ ở mục 6 của tài liệu nghiên cứu.
- Đang chặn: không có điểm chặn kỹ thuật; chờ duyệt.
- Việc dở chưa commit: không.
- Câu hỏi cần người: 7 câu ở mục 5 của kế hoạch; có merge nhánh `claude/x-mcp-hub-plan` vào `main` không; `LICENSE` còn ghi "X-Orchestra contributors", có đổi tên chủ bản quyền không.
