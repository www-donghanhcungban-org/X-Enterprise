# Kế hoạch phát triển X-MCP

**Ngày lập: 2026-12-18.** Trạng thái: **đề xuất, chưa được duyệt, chưa có mã.** Cơ sở: [nghiên cứu nền](../research/2026-12-18-nghien-cuu-x-mcp.md).

## 1. X-MCP là gì

Một máy chủ MCP chạy trên máy làm việc của bạn, chỉ nghe `127.0.0.1`, cho mọi AI CLI cùng nối vào. Nó làm ba việc:

| Trụ | Việc | Dựa trên |
|---|---|---|
| **CAD** | AI đọc và sửa bản vẽ/mô hình trong AutoCAD và Revit | HTTP bridge sẵn có của Dhcb-Tools |
| **Liên lạc** | AI này nhắn cho AI kia, có người gửi xác thực và xác nhận đã đọc | SQLite của hub |
| **Bàn giao** | AI nhận lại việc ở bất kỳ repo nào với đủ ngữ cảnh | `PROGRESS.md`, PLAN và git của từng repo, cộng bản ghi bàn giao của hub |

### Không làm

- **Không viết add-in Revit/AutoCAD mới.** Dhcb-Tools đã có.
- **Không điều phối hay tự khởi chạy AI.** Hub thụ động: AI gọi nó. Phần chạy nhiều CLI theo DAG là việc của X-Orchestra (commit `2fd4801`) và `xt.py loop run`.
- **Không thay `PROGRESS.md`, PLAN hay `.autopilot/`.** Hub chỉ đọc và lập chỉ mục. Việc mang mã `T-NNN` vẫn do repo quản.
- **Không dựng cổng LLM.** Hermes (cổng 8100) và X-Studio (cổng 1123) đã có.
- **Không A2A, không mạng ngoài máy** ở các giai đoạn dưới đây.
- **Không tool chạy mã tuỳ ý** trong Revit/AutoCAD.

## 2. Kiến trúc đề xuất

```mermaid
flowchart LR
    subgraph AI["AI CLI"]
        C1["Claude Code"]
        C2["Codex CLI"]
        C3["Antigravity"]
        C4["Hermes"]
    end
    subgraph HUB["X-MCP hub, 127.0.0.1"]
        E1["/mcp: liên lạc và bàn giao"]
        E2["/mcp/cad: CAD"]
        DB[("SQLite WAL + FTS5")]
        IDX["Bộ đọc repo, chỉ đọc"]
    end
    subgraph REPO["Repo cục bộ"]
        R1["PROGRESS.md, PLAN, git"]
        R2[".autopilot qua xt.py"]
    end
    subgraph WIN["Windows"]
        B1["Bridge Revit 8765"]
        B2["Bridge AutoCAD 8766"]
    end
    C1 --> E1
    C2 --> E1
    C3 --> E1
    C4 --> E1
    C1 --> E2
    E1 --> DB
    E2 --> DB
    E1 --> IDX
    IDX --> R1
    IDX --> R2
    E2 --> B1
    E2 --> B2
```

### 2.1 Các quyết định thiết kế

| Mã | Quyết định | Lý do |
|---|---|---|
| K-01 | Python ≥ 3.13, SDK `mcp` 2.3.x ghim phiên bản, giao thức 2026-07-28; kho lưu là `sqlite3` của thư viện chuẩn | Cùng dòng SDK mà X-Templates đã ghim; đã chạy thử trong phiên nghiên cứu |
| K-02 | Một tiến trình hub qua Streamable HTTP; thêm `xmcp stdio` làm cầu cho client chỉ nói stdio | Trạng thái dùng chung cần một tiến trình ghi duy nhất |
| K-03 | Mỗi AI một token riêng; danh tính lấy từ token trong từng request | Giao thức mới không còn phiên kết nối; người gửi tin phải xác thực được |
| K-04 | Chỉ nghe `127.0.0.1`, từ chối khởi động nếu cấu hình địa chỉ khác; kiểm `Host` và `Origin`; token lưu file chỉ chủ đọc được | Bài học ai-gateway mở `0.0.0.0`; yêu cầu của đặc tả MCP |
| K-05 | Hai điểm cuối: `/mcp` (10 tool) và `/mcp/cad` (6 tool). AI không làm CAD thì không nối `/mcp/cad` | `tools/list` không được đổi theo kết nối; giữ chi phí token thấp |
| K-06 | Tool CAD là 6 tool tổng quát bọc 80 lệnh của Dhcb-Tools, không sinh 80 tool | Định nghĩa tool ăn ngữ cảnh; Dhcb-Tools cũng giới hạn 8 tool cho model cục bộ |
| K-07 | Ghi CAD chỉ đi qua luồng xem trước → `previewToken` → ghi của Dhcb-Tools. Mặc định mọi AI chỉ đọc; quyền ghi cấp theo từng AI trong cấu hình | Giữ nguyên rào chắn đã có, thêm phân quyền theo AI |
| K-08 | Bản ghi bàn giao: máy điền sự thật (nhánh, SHA, file bẩn, trạng thái vòng lặp), AI điền phần diễn giải | Nguyên tắc "model quyết định, mã ghi nhận" trong X-Agents |
| K-09 | Hub không ghi vào repo. Ngoại lệ duy nhất, phải bật tường minh: lưu ảnh chụp việc dở vào `refs/xmcp/handoff/<id>` | `PROGRESS.md` là nguồn sự thật; guard không nhìn thấy bên trong máy chủ MCP |
| K-10 | Tin từ AI khác là dữ liệu, không phải chỉ thị và không phải sự đồng ý của người dùng. Không phát tin đồng loạt; giới hạn tần suất theo người gửi | Quy tắc của Claude Code và `PRF-AGENTIC-007` |
| K-11 | Hộp thư kiểu kéo: tool `prime` đầu phiên; mọi kết quả tool kèm số tin chưa đọc | Không có cách đẩy tin dùng chung cho mọi CLI |
| K-12 | Mọi tool có lệnh CLI tương đương (`xmcp inbox`, `xmcp handoff show`…) | `XC-DOCAI-024`: CLI + skill là mặc định; hook và chế độ không giao diện cần CLI |
| K-13 | Bộ sinh cấu hình chỉ in ra hoặc ghi khi người chạy lệnh; AI không tự thêm hub vào `.mcp.json` | `LOOP-STOP-023`: thêm máy chủ MCP là thay đổi năng lực |
| K-14 | Cổng mặc định 8930, đổi được | Tránh 8765/8766/8767 (Dhcb-Tools), 8100 (Hermes), 1123 (X-Studio), 11434 (Ollama) |

Lý do chọn MCP thay vì chỉ CLI + skill, theo yêu cầu ghi lại của `XC-DOCAI-024`: trạng thái phải dùng chung giữa các CLI khác hãng và sống lâu hơn một phiên, và một số client (Hermes, ứng dụng desktop) chỉ nói MCP. CLI vẫn có theo K-12.

### 2.2 Vị trí đặt hub: điểm phải khảo sát trước

AI-Launch mở dự án trong Ubuntu/WSL; Revit, AutoCAD và bridge chạy trên Windows và chỉ nghe `127.0.0.1` phía Windows. Với WSL2 ở chế độ mạng mặc định, Windows gọi được `localhost` của WSL nhưng chiều ngược lại thì không.

| Phương án | Hub ở đâu | Nối CAD thế nào | Khi nào chọn |
|---|---|---|---|
| A (đề xuất nếu CLI chạy trong WSL) | WSL, cạnh repo và CLI | Hub gọi `python.exe` phía Windows chạy bộ nối CAD qua stdio | WSL mạng mặc định |
| B | WSL | Gọi thẳng HTTP tới bridge | WSL bật mạng `mirrored` |
| C | Windows | Gọi thẳng HTTP tới bridge; đọc repo qua `wsl.exe` | CLI chạy trực tiếp trên Windows |

Chưa phương án nào được chạy thử. Việc `T-002` và `T-003` quyết định.

### 2.3 Mô hình dữ liệu

Một file SQLite ở chế độ WAL, có FTS5, đặt ngoài mọi repo, chỉ tiến trình hub ghi.

| Bảng | Trường chính |
|---|---|
| `agent` | `id`, `name`, `program` (claude-code, codex…), `token_hash`, `cad_write` (0/1), `last_seen` |
| `repo` | `id`, `slug` (`owner/repo`), `path`, `distro`, `win_path`, `remotes`, `default_branch`, `has_xt`, `source` (ai-launch, thủ công) |
| `message` | `id`, `thread_id`, `from_agent`, `repo_id?`, `task_ref?` (`T-NNN`), `kind` (note, question, request, decision, handoff_notice), `importance`, `body`, `created_at` |
| `delivery` | `message_id`, `to_agent`, `read_at`, `ack_at` |
| `handoff` | Phần máy điền: `repo_id`, `from_agent`, `branch`, `head_sha`, `main_sha`, `dirty[]`, `worktree`, `loop_verdict`, `progress_sha256`, `snapshot_ref?`, `created_at`. Phần AI điền: `task_ref`, `goal`, `state_summary`, `done[]`, `decisions[{what, why}]`, `next_steps[]`, `open_questions[]`, `gotchas[]`, `verification[{cmd, exit_code, at}]`, `human_questions[]`. Vòng đời: `to_agent?`, `accepted_by`, `accepted_at`, `supersedes`, `status` |
| `claim` | `repo_id`, `agent_id`, `task_ref?`, `branch`, `worktree`, `path_globs[]`, `exclusive`, `expires_at`, `released_at` |
| `cad_op` | `agent_id`, `app`, `command`, `document_id`, `preview_token_hash`, `job_id`, `phase` (preview, commit), `result`, `at` |
| `event` | Sổ chỉ ghi thêm: `seq`, `actor`, `kind`, `ref`, `ts`, `body` |

Hai điểm cố ý:

- **Không có bảng `task`.** Việc có mã `T-NNN` thuộc PLAN của repo. Yêu cầu liên repo là một `message` loại `request`; AI nhận việc tự thêm task vào PLAN của repo mình.
- **`handoff` cùng hình dạng với mục "Bàn giao phiên"** của `PROGRESS.md`, để AI chép qua lại mà không phải dịch.

### 2.4 Bộ tool

Điểm cuối `/mcp`:

| Tool | Việc | Ghi |
|---|---|---|
| `prime` | Nạp ngữ cảnh đầu phiên cho một repo: tin chưa đọc, bàn giao đang mở, ai đang giữ gì, 4 mục `PROGRESS.md`, trạng thái git, verdict vòng lặp. Có trần ký tự | Không |
| `msg_send` | Gửi tin tới một AI hoặc tới hộp thư của một repo | Có |
| `msg_inbox` | Đọc tin chưa đọc, lọc theo repo hoặc luồng | Không |
| `msg_ack` | Xác nhận đã xử lý tin | Có |
| `handoff_write` | Tạo bản ghi bàn giao; hub tự chụp trạng thái git | Có |
| `handoff_read` | Đọc bàn giao mới nhất của repo hoặc task; báo cũ nếu HEAD hay `PROGRESS.md` đã đổi | Không |
| `handoff_accept` | Nhận bàn giao; mỗi bản chỉ nhận được một lần | Có |
| `claim` | Giữ, gia hạn hoặc nhả một việc và vùng file, có hạn | Có |
| `repo_list` | Danh sách repo và trạng thái tóm tắt | Không |
| `search` | Tìm toàn văn trong tin, bàn giao, quyết định | Không |

Điểm cuối `/mcp/cad`:

| Tool | Việc | Ghi mô hình |
|---|---|---|
| `cad_status` | Ứng dụng nào đang mở, phiên bản, tài liệu, bridge có sẵn sàng không | Không |
| `cad_catalog` | Tìm lệnh và truy vấn theo từ khoá hoặc nhóm; trả lược đồ tham số | Không |
| `cad_query` | Chạy truy vấn chỉ đọc; luôn có `limit` | Không |
| `cad_preview` | Chạy thử một lệnh; trả số phần tử ảnh hưởng và `previewToken` | Không |
| `cad_commit` | Ghi thật bằng `previewToken`; cần quyền `cad_write` | Có |
| `cad_job` | Xem tiến độ, huỷ, đối soát job chạy lâu hoặc bị hết giờ | Không |

Tên tool, mô tả và lược đồ được chụp thành snapshot test (`STD-AI-006`); số token của `tools/list` được đo trong CI (`AI-PROTO-015`).

### 2.5 Luồng bàn giao mẫu

1. AI A làm việc `T-012` ở repo X, gọi `claim` cho `src/auth/`.
2. Sắp hết ngân sách, A cập nhật `PROGRESS.md`, commit, rồi gọi `handoff_write` với phần diễn giải. Hub tự ghi nhánh, SHA, file còn bẩn.
3. AI B mở repo X, gọi `prime`. B thấy bàn giao đang mở của A, vùng A còn giữ, và 2 tin chưa đọc.
4. B gọi `handoff_accept`. Hub nhả `claim` của A, chuyển sang B, ghi sự kiện.
5. Nếu HEAD đã đổi so với lúc A bàn giao, `handoff_read` gắn cờ "cũ" kèm danh sách commit chen giữa.

## 3. Lộ trình

Mã việc theo cú pháp PLAN của X-Templates để khi duyệt có thể chép sang `docs/autopilot/PLAN.md`. Lệnh Gate là đề xuất; file test chưa tồn tại. Cỡ: S dưới một phiên làm việc của AI, M một đến hai phiên, L nhiều hơn.

### Giai đoạn 0: khảo sát và chốt

Mục tiêu: trả lời các câu hỏi mở ở mục 5 bằng phép thử trên máy thật.

- [ ] `T-001` Cài X-Templates vào repo (`install.py`, hồ sơ đề xuất `cli-tool`), điền `xt.yaml` (S) — Gate: `python3 .xtemplates/scripts/xt.py doctor`
- [ ] `T-002` Viết `xmcp doctor`: nơi các CLI chạy, chế độ mạng WSL, phiên bản Python, ứng dụng Autodesk đã cài, `/health` của hai bridge (S) — Gate: `python3 -m unittest tests.test_doctor`
- [ ] `T-003` Chạy `xmcp doctor` trên máy thật, chọn phương án A, B hoặc C, ghi ADR-0001 (S; cần bạn chạy) — Gate: `test -f docs/adr/0001-vi-tri-hub.md`
- [ ] `T-004` Nối Claude Code và Codex CLI thật vào máy chủ thử, ghi lại cấu hình và phiên bản giao thức từng bên dùng (S; cần bạn chạy) — Gate: `test -f docs/bang-chung/giai-doan-0/client-that.md`

Đạt khi: có ADR vị trí hub, có bằng chứng hai CLI khác hãng cùng nối được.

### Giai đoạn 1: lõi liên lạc và bàn giao

Mục tiêu: hai AI khác hãng bàn giao một việc thật trên một repo thật. Trừ `T-020`, mọi việc kiểm được trên Linux.

- [ ] `T-010` Kho lưu SQLite: lược đồ mục 2.3, migration có phiên bản, WAL, FTS5 (M) — Gate: `python3 -m unittest tests.test_store`
- [ ] `T-011` Token theo AI, kiểm `Host`/`Origin`, từ chối địa chỉ khác loopback (S; sau: T-010) — Gate: `python3 -m unittest tests.test_auth`
- [ ] `T-012` Sổ repo: thêm thủ công, nhập từ `config.json` của AI-Launch, ánh xạ đường dẫn WSL ↔ Windows (M; sau: T-010) — Gate: `python3 -m unittest tests.test_repos`
- [ ] `T-013` Bộ đọc repo: 4 mục `PROGRESS.md`, trạng thái git, `xt.py loop status --json` nếu có; không ghi gì (M; sau: T-012) — Gate: `python3 -m unittest tests.test_repo_reader`
- [ ] `T-014` Tool `msg_send`, `msg_inbox`, `msg_ack`, giới hạn tần suất (M; sau: T-011) — Gate: `python3 -m unittest tests.test_messages`
- [ ] `T-015` Tool `handoff_write`, `handoff_read`, `handoff_accept`, cờ "cũ" (M; sau: T-013) — Gate: `python3 -m unittest tests.test_handoff`
- [ ] `T-016` Tool `prime`, `repo_list`, `search`, trần ký tự đầu ra (M; sau: T-014, T-015) — Gate: `python3 -m unittest tests.test_prime`
- [ ] `T-017` CLI `xmcp serve|stdio|inbox|handoff|repo|token` (M; sau: T-016) — Gate: `python3 -m unittest tests.test_cli`
- [ ] `T-018` Snapshot `tools/list`, đo token, chạy bộ conformance của MCP trong CI (S; sau: T-016) — Gate: `python3 -m unittest tests.test_tools_snapshot`
- [ ] `T-019` Bộ sinh cấu hình cho Claude Code, Codex CLI, Antigravity; chỉ in ra (S; sau: T-017) — Gate: `python3 -m unittest tests.test_client_config`
- [ ] `T-020` Chạy thật: Claude Code bàn giao, Codex CLI nhận, trên một repo của bạn (S; cần bạn chạy; sau: T-019) — Gate: `test -f docs/bang-chung/giai-doan-1/ban-giao-that.md`

Đạt khi: `T-020` có bằng chứng, và AI nhận việc không cần bạn kể lại bối cảnh.

### Giai đoạn 2: CAD chỉ đọc

Mục tiêu: AI hỏi được bản vẽ và mô hình đang mở. Chưa ghi gì.

- [ ] `T-030` Bộ nối tới bridge Dhcb-Tools: `/health`, `/tools`, `/query`, đọc token, thời hạn, mã lỗi (M) — Gate: `python3 -m unittest tests.test_cad_bridge`
- [ ] `T-031` Bridge giả dựng từ lược đồ `/tools` thật của Dhcb-Tools, dùng cho test hợp đồng trên Linux (M; sau: T-030) — Gate: `python3 -m unittest tests.test_cad_contract`
- [ ] `T-032` Tool `cad_status`, `cad_catalog`, `cad_query` trên `/mcp/cad`; `limit` bắt buộc (M; sau: T-031) — Gate: `python3 -m unittest tests.test_cad_tools`
- [ ] `T-033` Đường nối theo phương án đã chốt ở `T-003` (M; sau: T-030) — Gate: `python3 -m unittest tests.test_cad_transport`
- [ ] `T-034` Chạy thật trên AutoCAD đang mở: `cad_status`, 5 truy vấn, 1 truy vấn DWG qua `accoreconsole` (S; cần bạn chạy; sau: T-032, T-033) — Gate: `test -f docs/bang-chung/giai-doan-2/autocad-that.md`
- [ ] `T-035` Chạy thật trên Revit 2027 (S; cần máy có Revit 2027; sau: T-032, T-033) — Gate: `test -f docs/bang-chung/giai-doan-2/revit-that.md`

Đạt khi: `T-034` có bằng chứng. `T-035` phụ thuộc việc có Revit 2027; nếu chưa có thì ghi rõ là chưa kiểm, không coi là đạt.

Test trên Linux với bridge giả không chứng minh add-in chạy đúng trong host; đây là nguyên tắc đã ghi ở `stored/FACTORY.md`.

### Giai đoạn 3: phối hợp nhiều AI

- [ ] `T-040` Tool `claim`: giữ việc và vùng file, hạn, gia hạn, tự nhả khi bàn giao được nhận (M) — Gate: `python3 -m unittest tests.test_claim`
- [ ] `T-041` Pre-commit guard tuỳ chọn: cảnh báo khi commit vào vùng AI khác đang giữ (S; sau: T-040) — Gate: `python3 -m unittest tests.test_precommit`
- [ ] `T-042` Hook đầu phiên cho Claude Code và Codex gọi `xmcp prime`; đoạn chỉ dẫn ngắn cho `AGENTS.md` (S) — Gate: `python3 -m unittest tests.test_hooks`
- [ ] `T-043` Ảnh chụp việc dở vào `refs/xmcp/handoff/<id>`, bật tường minh; thử cả file chưa theo dõi (M) — Gate: `python3 -m unittest tests.test_snapshot`
- [ ] `T-044` Tuyến chỉ đọc cấp trạng thái nhiều repo cho X-Office (S) — Gate: `python3 -m unittest tests.test_office_feed`
- [ ] `T-045` Tự khởi động: dịch vụ `systemd --user` hoặc tác vụ đăng nhập Windows, theo `T-003` (S) — Gate: `python3 -m unittest tests.test_service`

Đạt khi: hai AI làm song song trên một repo trong hai worktree, không sửa đè nhau, và bạn thấy ai giữ gì bằng một lệnh.

### Giai đoạn 4: CAD ghi có kiểm soát

- [ ] `T-050` Tool `cad_preview` và `cad_commit` theo luồng `previewToken`; quyền `cad_write` theo AI; sổ `cad_op` (M) — Gate: `python3 -m unittest tests.test_cad_write`
- [ ] `T-051` Tool `cad_job`: tiến độ, huỷ, đối soát sau 504 trước khi cho thử lại (M; sau: T-050) — Gate: `python3 -m unittest tests.test_cad_job`
- [ ] `T-052` Đề xuất thay đổi cho Dhcb-Tools, mở ở repo đó: file khám phá theo PID, `/health` có PID/tài liệu/phiên bản host, header tên AI ghi vào nhật ký, tuyến liệt kê job (M; PR riêng ở Dhcb-Tools) — Gate: `test -f docs/de-xuat/dhcb-tools-bridge.md`
- [ ] `T-053` Chạy thật: 3 lệnh ghi trên bản sao bản vẽ AutoCAD, đọc lại để đối chiếu (S; cần bạn chạy; sau: T-051) — Gate: `test -f docs/bang-chung/giai-doan-4/ghi-that.md`

Đạt khi: `T-053` có bằng chứng và không lần ghi nào xảy ra mà thiếu bản xem trước tương ứng trong `cad_op`.

### Giai đoạn 5: mở rộng, chỉ làm khi có nhu cầu thật

- Gắn MCP chính thức của Autodesk cho Revit 2027.2+ làm nguồn thứ hai sau `/mcp/cad`.
- Nhiều phiên Revit/AutoCAD cùng lúc, sau khi Dhcb-Tools có file khám phá.
- Tóm tắt nhật ký phiên của từng CLI để đính vào bàn giao.
- Đóng gói `.mcpb` cho ứng dụng desktop.
- Lớp A2A phía ngoài, chỉ khi cần nối với máy khác.

## 4. Rủi ro

| Rủi ro | Dấu hiệu | Cách giảm |
|---|---|---|
| Ranh giới WSL ↔ Windows không đi được như dự kiến | `xmcp doctor` báo không tới được bridge | Ba phương án ở mục 2.2; chốt bằng `T-003` trước khi viết bộ nối |
| AI không gọi `prime` nên hộp thư bị bỏ quên | Tin chưa đọc tồn đọng | Hook đầu phiên (`T-042`); số tin chưa đọc trong mọi kết quả tool |
| Bàn giao trong hub lệch với `PROGRESS.md` | SHA trong bàn giao không khớp HEAD | Cờ "cũ"; `PROGRESS.md` luôn thắng khi mâu thuẫn |
| Hub thành tiến trình thường trực tốn công nuôi, như `devq` | Phải khởi động lại tay, lỗi khoá SQLite | Một tiến trình ghi duy nhất; `xmcp stdio` vẫn chạy được khi không có daemon; hỏi lý do gỡ `devq` trước giai đoạn 3 |
| Tin của AI này bị AI kia coi là lệnh | AI làm việc ngoài phạm vi sau khi đọc hộp thư | K-10; mô tả tool và khung kết quả ghi rõ tin là dữ liệu |
| Ghi CAD sai trên mô hình thật | — | K-07; thử trên bản sao; quyền ghi mặc định tắt |
| Revit 2027 chưa từng chạy với Dhcb-Tools | `T-035` chưa làm được | Tách khỏi điều kiện đạt của giai đoạn 2; ghi rõ là chưa kiểm |
| SDK và đặc tả MCP đổi nhanh | Bản mới làm vỡ `tools/list` hoặc client cũ không nối được | Ghim phiên bản; snapshot test; bộ conformance trong CI |
| Mọi tiến trình cùng tài khoản đọc được file token | — | Giới hạn đã biết, giống Dhcb-Tools; ghi trong `SECURITY.md`; không coi hub là ranh giới bảo mật giữa các AI cùng máy |

## 5. Câu hỏi cần bạn trả lời

1. **Các AI CLI của bạn chạy ở đâu:** trong WSL, trực tiếp trên Windows, hay cả hai? `T-003` sẽ đo, nhưng câu trả lời của bạn giúp chọn phương án thử trước.
2. **Máy có Revit 2027 và AutoCAD phiên bản nào?** Dhcb-Tools ghi máy hiện tại không có `Revit.exe`. Nếu chưa có Revit 2027, phần Revit dừng ở mức test với bridge giả.
3. **Vì sao bạn gỡ daemon và hàng đợi `devq` khỏi X-DevQueu?** Hub cũng là tiến trình thường trực; tôi muốn tránh lặp lại đúng vấn đề đó.
4. **X-Orchestra:** để yên trong lịch sử repo này, hay tách sang repo riêng? README cũ của nó trỏ tới `X-Orchestra`, một repo không có trong danh sách repo của bạn.
5. **Sửa Dhcb-Tools:** bạn có đồng ý cho mở PR ở Dhcb-Tools cho các thay đổi ở `T-052` không?
6. **Thứ tự client:** tôi đề xuất Claude Code và Codex CLI trước, Antigravity và Hermes sau. Có client nào cần ưu tiên hơn không?
7. **Quyền ghi CAD:** mặc định mọi AI chỉ đọc, bạn bật quyền ghi cho từng AI. Có AI nào bạn muốn cho ghi ngay từ đầu không?

## 6. Bước kế tiếp

Khi bạn duyệt kế hoạch và trả lời câu 1 và 2, phiên sau bắt đầu từ `T-001` và `T-002`. Hai việc này không cần Windows.
