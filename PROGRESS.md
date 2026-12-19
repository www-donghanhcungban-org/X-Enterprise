# PROGRESS.md — X-MCP

> Giai đoạn hiện tại: giai đoạn 1 xong về mã, giai đoạn 2 (CAD chỉ đọc) xong phần mã · Cập nhật: 2026-12-19 · Nhánh: docs/progress-cuoi-phien

## Đang làm

- Đã merge: `T-010`…`T-019` (lõi hub, máy chủ MCP, CLI, snapshot, cấu hình client), `T-030` (bộ nối bridge Dhcb-Tools), `T-032` (`/mcp/cad` chỉ đọc), `T-040` (claim), `T-041` (cảnh báo trước commit), `T-042` (hook đầu phiên).
- Đã chạy thật một phần `T-004`: Codex CLI 0.178.0 nói chuyện được với hub (bằng chứng ở `docs/bang-chung/giai-doan-0/client-that.md`). Claude Code chưa được nối như client thật.
- `T-050`/`T-051` xong phần mã (bridge giả, chưa AutoCAD thật): `cad_preview` → `cad_commit` → `cad_job` trên `/mcp/cad`. Ghi cần `cad_write` (cấp bằng `xmcp token create --cad-write`); chỉ nhận lệnh bridge khai `writesModel`; `dryRun` do hub đặt; mỗi token ghi một lần, dòng `commit` vào sổ `cad_op` trước khi gửi; timeout/mất kết nối = "chưa rõ", cấm gửi lại, đối soát bằng `cad_job`. Kho lên schema v2.
- Độc lập Dhcb-Tools (yêu cầu chủ dự án 2026-12-19, ADR-0002): (a) app `dxf` (`dxf_bridge.py`, `XMCP_DXF_DIR`, `document_id` = tên file `.dxf`) đọc DXF văn bản, chưa thử DXF từ AutoCAD thật; (b) add-in C# riêng `addin/autocad` (AutoCAD 2026, cổng 8776, token `%APPDATA%\XMCP\autocad-bridge-token.txt`, chỉ đọc 5 truy vấn), đã chạy thật: `stats` khớp bridge Dhcb. Hub tự chọn (`XMCP_CAD_BRIDGE=auto|xmcp|dhcb`). Ghi vẫn qua Dhcb-Tools tới khi add-in có lệnh ghi. Build/cài: `addin/README.md`.
- Rà độc lập (reviewer-alt, 2026-12-19) đã sửa #42–#45: DXF, cổng `XMCP_ALLOW_SNAPSHOTS=1` (nay cưỡng chế), huỷ giữa `cad_commit`, đường dẫn repo. Còn mở (thấp): `cad_query` `selection` đổi chọn trên giao diện AutoCAD; stdio giữ danh tính cũ sau `rotate`; git đồng bộ trong vòng lặp.
- Đọc AutoCAD thật qua bridge Dhcb-Tools: `docs/bang-chung/giai-doan-3/doc-that.md` (`limit`/`offset` đã xác minh).
- `T-003` xong: ADR-0001 chọn hub chạy trên Windows (phương án C, `docs/adr/0001-vi-tri-hub.md`); `doctor` thấy CLI `.cmd`.
- Quản lý AI (2026-12-19): `xmcp token create-all [--cad-write]` (claude-code, codex, antigravity; bỏ qua cái đã có) và `xmcp token grant (--all | tên…) [--revoke]` (cấp/thu hồi `cad_write`). Host lạ vẫn bị chặn 421 ở `/mcp` và `/mcp/cad`.
- Cấu hình clone-là-dùng (#34): `.mcp.json` (Claude Code) và `.codex/config.toml` (Codex) nối tới hub `127.0.0.1:8930`, chỉ dùng biến `XMCP_TOKEN`, không có token; README có mục bắt đầu nhanh. Hub chạy riêng trên từng máy.
- Đã nối trên máy này (2026-12-19), ngoài repo: ba token đã đổi và lưu ở `%LOCALAPPDATA%\xmcp\client-tokens\`; `XMCP_TOKEN` (người dùng) = token claude-code; Claude Code đăng ký `xmcp`, `xmcp-cad` mức người dùng; Antigravity ghi vào `~/.gemini/config/mcp_config.json` (có token, đừng commit); Codex qua launcher `%LOCALAPPDATA%\xmcp\bin\codex-xmcp.cmd`; hub tự chạy khi đăng nhập (`xmcp-hub.cmd` trong Startup). Kiểm bằng thư viện MCP client: ba AI thấy 10 tool `/mcp`, 6 tool `/mcp/cad`. CHƯA thử bằng chính Claude Code/Codex/Antigravity (Antigravity chưa xác minh đọc `serverUrl`/`headers`).
- Quyết định: không làm bridge COM (chậm, thêm `pywin32`, không test được trên CI); bỏ Dhcb-Tools bằng add-in trong tiến trình.
- `T-053` xong (2026-12-19): ba lệnh ghi thật (`EntityEdit`, `TextReplace`, `LayerImport`) qua hub trên bản sao bản vẽ, đọc lại khớp, sổ `cad_op` đủ preview→commit; bằng chứng `docs/bang-chung/giai-doan-4/ghi-that.md`. Bản vẽ gốc không bị chạm.
- `T-020` xong (2026-12-19): `claude-code` ghi bàn giao #1, Codex CLI 0.178.0 thật đọc và nhận (`accepted`), hub tự điền nhánh/HEAD; bằng chứng `docs/bang-chung/giai-doan-1/ban-giao-that.md`. Phía Claude là script MCP client, chưa phải phiên Claude Code tương tác.
- Add-in Dhcb-Tools AutoCAD 2022–2027 và Revit 2022–2027 đã cài vào máy (bản `stage` 5/11; 2026 giữ build 18/11, nên lệch phiên bản). Chỉ AutoCAD 2026 chạy thử được; máy không có Revit và AutoCAD khác. Bản sao lưu bundle: `%LOCALAPPDATA%\xmcp\backup\`.
- Chờ chủ dự án: mở lại Claude Code để nhận `XMCP_TOKEN` rồi thử client thật, và trả lời 7 câu ở mục 5 của kế hoạch.

## Tiếp theo

1. `T-034` còn lại: đọc qua `/mcp/cad` bằng một client thật (bằng chứng đọc thẳng bridge: `docs/bang-chung/giai-doan-3/doc-that.md`)
2. Thử hoàn tác và `cad_job` với job chạy lâu thật trên bản sao; Revit khi có host
3. Việc máy còn làm được nhưng chưa làm: `T-044` (tuyến chỉ đọc cho X-Office, kế hoạch chưa rõ giao diện), `T-033`/`T-045` (CAD qua WSL, hoãn tới khi có nhu cầu theo ADR-0001), thử DXF xuất từ AutoCAD thật cho bridge `dxf`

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
