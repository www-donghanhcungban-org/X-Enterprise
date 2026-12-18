# PROGRESS.md — X-MCP

> Giai đoạn hiện tại: giai đoạn 1 xong về mã, giai đoạn 2 (CAD chỉ đọc) xong phần mã · Cập nhật: 2026-12-18 · Nhánh: docs/bang-chung-codex

## Đang làm

- Đã merge: `T-010`…`T-019` (lõi hub, máy chủ MCP, CLI, snapshot, cấu hình client), `T-030` (bộ nối bridge Dhcb-Tools), `T-032` (`/mcp/cad` chỉ đọc), `T-040` (claim), `T-041` (cảnh báo trước commit), `T-042` (hook đầu phiên).
- Đã chạy thật một phần `T-004`: Codex CLI 0.178.0 nói chuyện được với hub (bằng chứng ở `docs/bang-chung/giai-doan-0/client-that.md`). Claude Code chưa được nối như client thật.
- `T-050`/`T-051` xong phần mã (bridge giả, chưa AutoCAD thật): `cad_preview` → `cad_commit` → `cad_job` trên `/mcp/cad`. Ghi cần `cad_write` (cấp bằng `xmcp token create --cad-write`); chỉ nhận lệnh bridge khai `writesModel`; `dryRun` do hub đặt; mỗi token ghi một lần, dòng `commit` vào sổ `cad_op` trước khi gửi; timeout/mất kết nối = "chưa rõ", cấm gửi lại, đối soát bằng `cad_job`. Kho lên schema v2.
- Bridge riêng của X-MCP (hướng 1, theo yêu cầu chủ dự án 2026-12-19), lát 1: `src/xmcp/dxf_bridge.py`, app `dxf` trên `/mcp/cad`, đọc DXF văn bản không cần AutoCAD/Dhcb-Tools; chỉ đọc; bật bằng `XMCP_DXF_DIR=<thư mục>`, `document_id` = tên file `.dxf` (không nhận đường dẫn). Truy vấn: `drawing_info, layers, blocks, inserts, entities, text, stats`. Chưa chạy trên DXF xuất từ AutoCAD thật; DWG/DXF nhị phân chưa hỗ trợ. Lát sau (chưa làm): đọc AutoCAD đang mở qua COM (Windows), cần quyết định phụ thuộc `pywin32`.
- Bằng chứng đọc AutoCAD thật qua bridge Dhcb-Tools (2026-12-19): `docs/bang-chung/giai-doan-3/doc-that.md`; `limit`/`offset` của `/query` đã xác minh.
- `T-003` xong: ADR-0001 chọn hub chạy trên Windows (phương án C, `docs/adr/0001-vi-tri-hub.md`); `doctor` đã sửa để thấy CLI `.cmd` (codex, gemini).
- Chờ chủ dự án: nối Claude Code thật, `T-020`, `T-034` (AutoCAD thật) và trả lời 7 câu ở mục 5 của kế hoạch.

## Tiếp theo

1. `T-034` Mở AutoCAD với Dhcb-Tools (bridge 8766), chạy lại `python -m xmcp doctor`, rồi thử `cad_status`/`cad_query` thật
2. `T-020` Chạy thật: một AI bàn giao, AI khác nhận, trên một repo thật (Gate: `test -f docs/bang-chung/giai-doan-1/ban-giao-that.md`)
3. `T-043` đã merge (ảnh chụp việc dở, `snapshot=true`, mặc định tắt). Việc máy còn làm được: `T-044` (tuyến chỉ đọc cho X-Office), `T-050`/`T-051` (CAD ghi có kiểm soát, thử bằng bridge giả) — nên chốt `T-003` và quyền `cad_write` trước vì đây là chỗ hub ghi vào mô hình thật; `T-033`/`T-045` cần quyết định từ `T-003`

## Quyết định

- 2026-12-18 Hub không chạy script của repo khác: `loop_verdict` luôn `None` ở tầng đọc repo; git chạy với `core.fsmonitor` tắt (AGENTS.md §9).
- 2026-12-18 `xmcp stdio` mở thẳng kho SQLite (WAL, `BEGIN IMMEDIATE`) thay vì làm cầu tới tiến trình HTTP — đơn giản hơn, ghi đồng thời vẫn an toàn; đổi sang cầu nếu cần một tiến trình ghi duy nhất (K-02).
- 2026-12-18 `search` chỉ trả tin AI gọi gửi/nhận; bàn giao thì cả hub thấy.
- 2026-12-18 Phụ thuộc `mcp==2.3.0` ghim đúng phiên bản (K-01).

- 2026-12-18 `merge_hard_exceptions: auto` theo chọn trực tiếp của chủ dự án (LOOP-STOP-005): máy được merge PR chạm đường dẫn nhạy cảm (auth…) khi CI xanh. Rủi ro đã nêu: hub giữ token và sẽ ghi vào AutoCAD/Revit; lớp đỡ là CI + ruleset nhánh. Đổi lại thành `human` nếu hub bắt đầu giữ dữ liệu thật.
- 2026-12-18 Gỡ toàn bộ mã của công cụ điều phối cũ theo yêu cầu của chủ dự án, giữ `LICENSE` — lý do: `stored/23-own-repos-lessons` §8b.3 ghi việc tái dùng repo từng làm mất giấy phép. Mã cũ còn ở commit `2fd4801`.
- 2026-12-18 Phiên này chỉ nghiên cứu và lập kế hoạch, không viết mã hub — lý do: vị trí đặt hub (WSL hay Windows) và phạm vi cần chủ dự án chốt trước.
- 2026-12-18 Đề xuất dùng lại HTTP bridge của Dhcb-Tools thay vì viết add-in CAD mới — lý do: bridge đã có token, luồng xem trước rồi ghi, 56 + 24 lệnh.
- 2026-12-18 Commit theo quy ước X-Templates (`LOOP-HARNESS-027`): không ghi tên model hay URL phiên AI.
- 2026-12-18 Cài X-Templates 3.45.0 (preset safe, harness codex, không `--with-github`); `merge_actor: human` vì chưa có workflow pr-steward; `ai_attribution: forbid` — lý do: khớp quy ước các repo khác của chủ dự án.
- 2026-12-18 `xmcp doctor` chỉ đọc: không đọc nội dung token, chỉ kiểm file tồn tại; gợi ý A/B/C chỉ là gợi ý — lý do: quyết định vị trí hub thuộc T-003.
- Các quyết định thiết kế K-01…K-14 trong kế hoạch là đề xuất, chưa phải quyết định.

## Bàn giao phiên

- Commit cuối trên nhánh chính: `57d6b7ebd71335a64a73fc64a5784be1d7a9530c` (sau T-018; commit của PR này nằm sau mốc đó) · CI: `.github/workflows/ci.yml` chạy gate trên mỗi PR.
- Lệnh kiểm nhanh: `.venv/bin/ruff check src tests && .venv/bin/mypy && .venv/bin/coverage run -m unittest discover -s tests -t . && .venv/bin/coverage report` → xem lần chạy gate cuối của phiên.
- Đã chạy: test end-to-end qua uvicorn thật (`tests/test_e2e_http.py`): hai AI nhắn nhau bằng token riêng, token sai 401, `Host` lạ 421. CI Linux (Python 3.13) xanh; máy Windows cũng xanh.
- Chưa kiểm: AutoCAD, Revit; client thật (Claude Code, Codex CLI) nối vào hub; nhiều CLI khác hãng cùng lúc; bộ conformance chính thức của MCP (npm) chưa chạy trong CI.
- Đang chặn: `T-003`, `T-004`, `T-020` cần chủ dự án chạy trên máy thật. Máy Windows: `xt.py` đã vá khoá `msvcrt` (FB-001), cổng commit cần junction `.venv/bin` → `.venv/Scripts`.
- Việc dở chưa commit: không.
- Câu hỏi cần người: 7 câu ở mục 5 của kế hoạch; `LICENSE` đã đổi chủ bản quyền thành "X-MCP contributors" theo yêu cầu của chủ dự án.
