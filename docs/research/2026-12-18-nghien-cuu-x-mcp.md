# Nghiên cứu nền cho X-MCP

**Ngày đối chiếu: 2026-12-18.** Tài liệu này là cơ sở cho [kế hoạch phát triển](../plans/2026-12-18-ke-hoach-phat-trien.md). Trạng thái: ADVISORY, chưa có mã X-MCP nào được viết.

X-MCP nhắm ba việc trên một máy làm việc:

1. Cho AI đọc và sửa bản vẽ/mô hình trong AutoCAD và Revit.
2. Là nơi các AI CLI khác hãng nhắn cho nhau.
3. Nối các repo cục bộ để AI này làm dở, AI kia nhận lại mà không mất ngữ cảnh.

## Mức bằng chứng

Dùng thang của kho `stored` (`METHOD.md` §2):

| Nhãn | Nghĩa trong tài liệu này |
|---|---|
| `đã chạy` | Tôi chạy lệnh trong phiên này và thấy kết quả |
| `đọc mã` | Đọc trong bản clone nông của repo ngày 2026-12-18 (do agent phụ đọc, các số liệu then chốt tôi đã grep lại) |
| `đọc tài liệu` | Agent phụ mở trang nguồn chính thức; tôi chưa mở lại từng trang |
| `gián tiếp` | Chỉ có đoạn trích tìm kiếm hoặc nguồn thứ cấp |
| `suy luận` | Kết luận của tôi, chưa có phép kiểm |

Chưa có gì trong tài liệu này được chạy trên Windows, AutoCAD hay Revit thật. Phiên nghiên cứu chạy trên Linux.

## 1. Kết luận chính

1. **Không viết add-in CAD mới.** Dhcb-Tools đã có add-in C# cho Revit và AutoCAD, HTTP bridge có token, luồng xem trước rồi mới ghi, và danh mục 56 + 24 lệnh. X-MCP chỉ cần một lớp nối tới bridge đó. (`đọc mã`)
2. **Một tiến trình hub, nhiều AI cùng nối là khả thi.** SDK `mcp` 2.3.0 phục vụ hai client đồng thời qua HTTP trên `127.0.0.1`, dùng chung SQLite, và từ chối header `Host` lạ bằng mã 421. (`đã chạy`) Claude Code, Codex CLI, Antigravity, Cursor, VS Code Copilot và Devin/Windsurf đều ghi trong tài liệu là nối được MCP qua HTTP. (`đọc tài liệu`) Chưa ai thử nhiều client khác hãng trên cùng một hub, kể cả tôi.
3. **Hub phải là lớp tra cứu và nhắn tin thụ động.** X-Templates đã quy định `PROGRESS.md` trong repo là nguồn sự thật của bàn giao, cấm ghi tay `.autopilot/`, và đã bác ý tưởng dựng runtime điều phối cạnh tranh. X-MCP không thay các thứ đó; nó lập chỉ mục, chuyển tin và ghi nhận ai đang giữ việc gì. (`đọc mã`)
4. **Không có cách chuẩn để đẩy tin vào phiên AI đang chạy.** Hộp thư phải theo kiểu kéo: AI gọi một tool nạp ngữ cảnh khi bắt đầu phiên, và mỗi kết quả tool kèm số tin chưa đọc. (`đọc tài liệu` + `suy luận`)
5. **Điểm chưa chắc lớn nhất là ranh giới Windows và WSL.** AI-Launch mở dự án trong Ubuntu/WSL, còn Revit/AutoCAD và bridge chạy trên Windows, chỉ nghe `127.0.0.1` phía Windows. Cần khảo sát máy thật trước khi chốt vị trí đặt hub. (`suy luận`)

## 2. Tài sản sẵn có trong các repo của bạn

### 2.1 Dhcb-Tools: cầu nối Revit và AutoCAD (`đọc mã`, HEAD `26ad43a`)

| Hạng mục | Hiện trạng | Nơi đọc |
|---|---|---|
| Phiên bản hỗ trợ | Chỉ .NET 10: Revit 2027 (API 2027.2.0); AutoCAD 2025, 2026 (mặc định), 2027 | `Directory.Build.props:5-14` |
| HTTP bridge | `HttpListener` trên `http://127.0.0.1:<cổng>/`; Revit 8765, AutoCAD 8766, là hằng số | `src/DhcbTools.Shared.Hosting/HttpBridgeServer.cs`, `src/DhcbTools.AutoCAD/Bridge/DhcbHttpBridge.cs:26` |
| Tuyến | `GET /health`, `GET /tools`, `POST /execute`, `POST /query`, `POST /chat`, `GET /progress/<id>`, `POST /cancel/<id>` | `HttpBridgeServer.cs:180-268` |
| Xác thực | Bearer token 256 bit ở `%APPDATA%\DHCB\bridge-token.txt`; khoá 5 phút sau 5 lần sai; chặn mọi request có `Origin` | `BridgeTokenStore.cs`, `Shared.Logic/BridgeAuth.cs` |
| An toàn khi ghi | `dryRun` mặc định bật; ghi thật cần `previewToken` + `documentId` của lần xem trước, dùng một lần, sống 10 phút | `BridgeCommitGuard.cs` |
| Luồng chính của host | Revit: hàng đợi + `ExternalEvent`. AutoCAD: `ExecuteInCommandContextAsync` | `src/DhcbTools.Revit/Bridge/`, `src/DhcbTools.AutoCAD/Bridge/` |
| Việc chạy lâu | `async:true` trả 202 kèm `progressUrl`; tối đa 20 job; kết quả giữ 30 phút trong bộ nhớ | `BridgeJob.cs` |
| MCP hiện có | `scripts/dhcb_mcp_server.py`: stdio, thư viện chuẩn, giao thức `2024-11-05`, sinh tool từ `GET /tools` | `scripts/dhcb_mcp_server.py:58-62` |
| Đọc DWG không cần mở AutoCAD | `query` với `dwgPath` chạy `accoreconsole` trên bản sao | `scripts/dhcb_mcp_server.py` |
| Chạy mã tuỳ ý | Không có tool eval, LISP hay C# script | `CommandCatalog.cs` |

Giới hạn cần biết khi dựng hub lên trên:

- **Một phiên mỗi ứng dụng.** Cổng là hằng số, nên Revit hoặc AutoCAD thứ hai không mở được bridge.
- **`/health` nghèo thông tin.** Chỉ trả `{status, app, version}`; không có PID, tên tài liệu, phiên bản host.
- **Token dùng chung.** Bridge không biết AI nào gọi; nhật ký ghi thật không có tên agent.
- **Trạng thái job chỉ ở bộ nhớ.** Không có tuyến liệt kê job, không có kênh đẩy sự kiện.
- **Chỉ một tài liệu đang mở.** Không chọn được tài liệu theo tên; phải tự đối chiếu `documentId`.
- **Revit 2027 chưa chạy trên máy thật.** `docs/progress.md:298-300` ghi đã build nhưng chưa chạy host; `README.md:350` ghi máy hiện tại không có `Revit.exe`. Bằng chứng host thật là Revit 2024/2026 (trước khi bỏ hỗ trợ) và AutoCAD 2026.
- **Client Python gắn với Windows.** `dhcb_agent.py` đọc `APPDATA` ngay lúc import.

### 2.2 X-Templates: quy ước bàn giao mà hub phải theo (`đọc mã`)

| Quy ước | Nội dung | Nơi đọc |
|---|---|---|
| Bàn giao nằm trong repo | `PROGRESS.md` có đúng 4 mục: Đang làm, Tiếp theo, Quyết định, Bàn giao phiên. Tối đa 8.800 ký tự | `framework/templates/PROGRESS.md` |
| Không bàn giao bằng chat | `WF-TEAM-005`; mọi thứ phiên sau cần phải nằm trong repo (`LOOP-CTX-006`) | `framework/10-workflow/team-and-wip.md:47` |
| Mã việc | `T-` + ít nhất 3 chữ số, mỗi việc một chủ (`WF-TEAM-006`); quyết định `D-NNN` | `framework/templates/PLAN.md` |
| Trạng thái máy đọc | `.autopilot/state.json`, `runs.jsonl`, `evidence/T-NNN.json`; chỉ ghi qua `xt.py loop …`, guard chặn ghi tay | `framework/11-autonomous-loop/harness-files.md` |
| Gói giao việc cho agent phụ | `goal`, `acceptance_criteria`, `files_in_scope`, `budget`, `trust_level: untrusted`, `report_format` | `orchestration-and-subagents.md:100-118` |
| MCP | Ghim phiên bản giao thức, chụp `tools/list` làm snapshot test, coi mô tả tool là dữ liệu chưa tin, đo token của `tools/list` | `framework/13-ai-engineering/protocols-mcp-a2a.md:59-78` |
| A2A | Chỉ dùng qua ranh giới tổ chức thật, không thay hàng đợi nội bộ (`AI-PROTO-017`) | cùng file |
| CLI trước MCP | Có cả CLI + skill và MCP thì mặc định dùng CLI + skill; chọn MCP phải ghi lý do (`XC-DOCAI-024`) | `framework/18-cross-cutting/docs-for-ai-agents.md:66` |
| Bộ nhớ ngoài | Tối đa một công cụ, chỉ để tra cứu, không tự chèn vào mỗi lượt (`LOOP-HARNESS-019/021/030`) | `harness-files.md:490-508` |
| Thêm máy chủ MCP | Sửa `.mcp.json`, `.codex/config.toml` là thay đổi năng lực, không đi làn nhanh (`LOOP-STOP-023`) | `stop-points-and-escalation.md:288` |
| Gọi CLI AI khác | Cấm cờ tự duyệt như `--yolo` (`LOOP-STOP-028`) | cùng file, dòng 294 |
| Không ghi tên model, URL phiên AI | Trong commit, PR và artefact đẩy lên repo (`LOOP-HARNESS-027`) | `AGENTS.md:22` |

Hai ý tưởng đã bị bác trong X-Templates và X-MCP không lặp lại: phát skill qua máy chủ MCP, và biến bảng điều khiển thành nơi ra lệnh (`research/2026-11-28-external-roadmap-assessment.md:195-205`).

Chưa có kế hoạch nào về hub liên repo trong `BLUEPRINT*`, `research/` hay `PROGRESS.md` của X-Templates.

### 2.3 Các repo khác

| Repo | Thứ dùng được cho X-MCP | Mức |
|---|---|---|
| **AI-Launch** | Danh sách dự án ở `%APPDATA%\AI-Launch\config.json`: `id`, `name`, `path` (đường dẫn WSL), `distro`, `commands[]`. Tối đa 200 dự án, đã có xuất/nhập JSON. Nguồn nhập cho sổ repo | `đọc mã` |
| **X-Studio `xagents-core`** | Gói Python 0.1.0, Apache-2.0: `SQLiteBus` (bảng `events`, `poll()`, `Lease` liên tiến trình), ACL theo chủ đề, `Blackboard` có phiên bản. Tham chiếu lược đồ cho sổ sự kiện | `đọc mã` |
| **X-Office** | Đọc `.autopilot/state.json` + PLAN + `runs.jsonl` của một repo để vẽ agent đang làm gì; chỉ đọc, `127.0.0.1` + token. Hub có thể cấp dữ liệu nhiều repo cho nó | `đọc mã` |
| **Hermes-Agents** | Bridge OpenAI-compatible ở `127.0.0.1:8100`; mẫu bảo vệ loopback (kiểm `Host`, `hmac.compare_digest`, giới hạn thân 2 MB). Hermes là một client MCP tiềm năng của hub | `đọc mã` |
| **Base-AI-Coding** | `docs/dieu-phoi.md`: phiên chính phân việc, vùng ghi không chồng nhau, phiên chính tự kiểm tích hợp | `đọc mã` |
| **stored** | Mục 04 (giao thức), 10 (bộ nhớ), 27 (CAD/BIM), 23 (bài học repo của mình). §4 mục 27 có sẵn đặc tả tool sửa mô hình: đọc năng lực → chạy thử → xác nhận gắn với bản xem trước → thực thi → đọc lại → khi hết giờ thì đối soát trước khi thử lại | `đọc mã` |
| **Công cụ điều phối cũ** (nội dung cũ của repo này, commit `2fd4801`) | Bộ chuyển cho `claude`, `codex`, `agy`, `gemini`; DAG; worktree mỗi lượt chạy. Không thuộc phạm vi hub, giữ trong lịch sử | `đọc mã` |
| **xboss** | Cụm CAD/BIM và plugin AutoCAD đã gỡ ngày 2026-09-04 (`docs/nang-cap/README.md:8-15`). Không còn API CAD để nối | `đọc mã` |

Bài học đã ghi trong `stored/23-own-repos-lessons` áp dụng thẳng vào đây:

- **Tái dùng repo dễ mất giấy phép và gây nhầm lẫn** (§8b.3). Vì vậy `LICENSE` được giữ lại khi xoá nội dung repo này.
- **Mặc định mở là lỗi đã gặp.** ai-gateway từng nghe `0.0.0.0` và cho qua khi thiếu cấu hình (§8.1).
- **Truy vấn không giới hạn từng treo giao diện** trên mô hình 300 nghìn phần tử; Dhcb-Tools đặt `limit` mặc định 2000.
- **Agent phụ không lồng nhau được**, đã vấp ở ba repo.
- **Tín hiệu dừng phải đến từ file trạng thái**, không từ lời của model.

Việc chưa rõ: X-DevQueu đã gỡ daemon, hàng đợi `devq`, shim và hook, nhưng bản clone không ghi lý do. Đây là tiền lệ gần nhất cho một tiến trình hub chạy thường trực, nên lý do gỡ là câu hỏi mở số 3 trong kế hoạch.

## 3. Nguồn ngoài: AutoCAD và Revit

### 3.1 Dự án đã có

| Dự án | Cách nối vào ứng dụng | Nhận định cho X-MCP | Mức |
|---|---|---|---|
| [Autodesk Revit MCP Server](https://help.autodesk.com/cloudhelp/ENU/ADSKMCP-RevitMcp/files/ADSKMCP_RevitMcp_revit_mcp_server_html.html) (chính thức) | exe stdio cục bộ + add-on; Revit 2027.2 trở lên; 39 tool chia ba bộ cài Read, Write, Experimental | Technical Preview, mã đóng. Có thể gắn làm nguồn thứ hai sau này; không nhúng được | `đọc tài liệu` |
| [Autodesk AutoCAD và Civil 3D MCP](https://help.autodesk.com/cloudhelp/ENU/ADSKMCP-AutoCADCivil3DMcp/files/ADSKMCP_AutoCADCivil3DMcp_autodesk_autocad_civil_3d_mcp_html.html) (chính thức) | Chạy trong ứng dụng; tài liệu chỉ nêu Autodesk Assistant làm client; AutoCAD chỉ đọc | Chưa dùng được từ CLI bên thứ ba theo tài liệu | `đọc tài liệu` |
| [bimwright/rvt-mcp](https://github.com/bimwright/rvt-mcp) | Máy chủ .NET stdio → named pipe → add-in dùng `ExternalEvent`; token theo phiên; Apache-2.0 | Tham chiếu kiến trúc tốt nhất: nhiều phiên bản, có xác thực, tool chia nhóm bật tắt được | `đọc tài liệu` |
| [mcp-servers-for-revit](https://github.com/mcp-servers-for-revit/mcp-servers-for-revit) | TS stdio → WebSocket → plugin C#; Revit 2020–2026; MIT | Ít hoạt động, có tool chạy mã tuỳ ý không rào. Chỉ tham khảo đoạn Revit API | `đọc tài liệu` |
| [U-C4N/Autocad-MCP](https://github.com/U-C4N/Autocad-MCP) | COM qua pywin32 hoặc ezdxf không cần AutoCAD; MIT | 258 tool nhưng mặc định chỉ lộ 6 và cho tìm theo nhu cầu. Mượn cách lộ tool này | `đọc tài liệu` |
| [puran-water/autocad-mcp](https://github.com/puran-water/autocad-mcp) | Gõ phím + AutoLISP; chạy được với AutoCAD LT 2024+; MIT | Đường duy nhất cho LT, dễ gãy. Ngoài phạm vi | `đọc tài liệu` |

Không tìm thấy máy chủ MCP mã mở nào cho AutoCAD dựa hoàn toàn trên plugin .NET trong tiến trình. Dhcb-Tools đang ở đúng khoảng trống đó.

### 3.2 Ràng buộc kỹ thuật

1. **Revit API chạy một luồng.** `ExternalEvent.Raise()` chỉ xếp hàng; Revit gọi handler khi rảnh ([hướng dẫn Autodesk](https://help.autodesk.com/cloudhelp/2018/ENU/Revit-API/Revit_API_Developers_Guide/Advanced_Topics/External_Events.html)). Khi Revit đang mở hộp thoại, request sẽ đứng chờ. Hub cần thời hạn và trạng thái "đang bận". (`đọc tài liệu` + `suy luận`)
2. **Runtime đổi giữa vòng đời.** Revit 2027 và AutoCAD 2027 dùng .NET 10. Revit 2026.5 và AutoCAD 2026.1.2 cũng chuyển sang .NET 10 từ 08/2026 vì .NET 8 hết hỗ trợ ngày 2026-11-10 ([Autodesk](https://blog.autodesk.io/autodesk-desktop-products-2025-2026-net-10-updates/)). Khớp với quyết định chỉ hỗ trợ .NET 10 của Dhcb-Tools. (`đọc tài liệu`)
3. **AutoCAD .NET chỉ chạy trong tiến trình.** Tiến trình ngoài phải đi qua COM hoặc qua một plugin có cổng nghe, như bridge của Dhcb-Tools. (`đọc tài liệu`)
4. **`accoreconsole` không có hộp thoại và không có ActiveX**; AutoLISP chỉ nạp từ đường dẫn tin cậy ([Autodesk](https://help.autodesk.com/cloudhelp/2026/ENU/AutoCAD-Core-Console/files/AUTOCAD_CORE_CONSOLE.html)). (`đọc tài liệu`)
5. **AutoCAD LT không có đường plugin.** (`đọc tài liệu`)
6. **Hết giờ không có nghĩa là chưa chạy.** Dhcb-Tools trả 504 kèm mã job khi host đã nhận việc; tài liệu của nó dặn không gửi lại. Hub phải đối soát job trước khi cho thử lại. (`đọc mã`)

## 4. Nguồn ngoài: giao tiếp và bàn giao giữa các AI

### 4.1 Giao thức

- **MCP bản 2026-07-28** bỏ `initialize`, bỏ phiên kết nối và `Mcp-Session-Id`; thêm `server/discover`; Tasks thành phần mở rộng; Roots, Sampling, Logging bị đánh dấu lỗi thời ([changelog](https://modelcontextprotocol.io/specification/2026-07-28/changelog)). Hệ quả: hub không dựa được vào "kết nối này là của AI nào"; danh tính phải đi theo token trong mỗi request. (`đọc tài liệu`; SDK thương lượng đúng phiên bản này trong lần chạy thử, `đã chạy`)
- **`tools/list` không được khác nhau theo kết nối** ([đặc tả tools](https://modelcontextprotocol.io/specification/2026-07-28/server/tools)). Muốn tách nhóm tool thì tách điểm cuối. (`đọc tài liệu`)
- **Bảo vệ localhost:** máy chủ phải kiểm `Origin`, nên chỉ nghe `127.0.0.1` và nên xác thực ([hướng dẫn bảo mật](https://modelcontextprotocol.io/docs/2026-07-28/tutorials/security/security_best_practices)). (`đọc tài liệu`)
- **A2A v1.0.1** (2026-05-28): Agent Card, Task, Message, Artifact, `contextId` ([đặc tả](https://a2a-protocol.org/latest/specification/)). Không tài liệu CLI nào mô tả CLI đó làm máy chủ A2A, nên hub vẫn phải nói MCP với chúng. Kết luận trùng với `AI-PROTO-017`: không dùng A2A cho một máy. (`đọc tài liệu` + `suy luận`)
- **ACP của Zed** là giao thức trình soạn thảo ↔ agent, không có phần agent ↔ agent. (`đọc tài liệu`)

### 4.2 Công cụ đi trước

| Công cụ | Điều đáng mượn | Điều nên tránh | Mức |
|---|---|---|---|
| [mcp_agent_mail](https://github.com/Dicklesworthstone/mcp_agent_mail) và [bản Rust](https://github.com/Dicklesworthstone/mcp_agent_mail_rust) | Dự án theo đường dẫn tuyệt đối, agent có tên, tin theo luồng có mức quan trọng và xác nhận, giữ chỗ file có hạn kèm pre-commit guard | 47 tool; ghi đồng thời SQLite và git gây tranh khoá. README bản Rust tự nêu các lỗi này của bản Python | `đọc tài liệu` |
| [Claude Code agent teams](https://code.claude.com/docs/en/agent-teams) | Nhận việc nguyên tử, việc phụ thuộc tự mở khoá | Chỉ cho Claude; tài liệu ghi sửa cùng file thì đè nhau | `đọc tài liệu` |
| [Claude Code nhắn liên phiên](https://code.claude.com/docs/en/cross-session-messaging) | Tin đến là dữ liệu của bên ngang hàng, không bao giờ là sự đồng ý của người dùng; giới hạn tần suất, chặn vòng lặp | Chỉ trong Claude Code | `đọc tài liệu` |
| [beads](https://github.com/steveyegge/beads) | Lệnh "việc sẵn sàng", nhận việc nguyên tử, lệnh nạp ngữ cảnh đầu phiên | Đổi kho lưu nhiều lần làm hỏng repo người dùng; `bd init` tự sửa `AGENTS.md` | `đọc tài liệu` / `gián tiếp` |
| `akitaonrails/ai-memory` (hồ sơ `stored` mục 10 §6h) | Bàn giao có kiểu: mỗi bản có chủ và chỉ được nhận đúng một lần; Markdown trong git là nguồn, SQLite FTS5 là chỉ mục | — | `đọc mã` (theo `stored`) |
| [Máy chủ memory chính thức](https://github.com/modelcontextprotocol/servers/tree/main/src/memory) | — | Không có độ tươi hay thay thế bản cũ; `read_graph` trả toàn bộ | `đọc tài liệu` |
| [claude-squad](https://github.com/smtg-ai/claude-squad) | Mỗi agent một worktree | AGPL-3.0; không có nhắn tin giữa agent | `đọc tài liệu` |

Mẫu bàn giao phổ biến gồm: đường dẫn dự án, nhánh, thời điểm, trạng thái hiện tại, việc đã xong, file đã sửa, quyết định kèm lý do, bước tiếp, điểm chặn, giả định, bẫy. Mẫu đó thiếu SHA commit và bằng chứng kiểm chứng; `PROGRESS.md` của X-Templates đã có cả hai. (`đọc tài liệu`)

Rủi ro có nguồn:

- **File chỉ dẫn dài làm AI kém tuân thủ.** Claude Code khuyến nghị dưới 200 dòng. (`đọc tài liệu`)
- **Định nghĩa tool ăn ngữ cảnh.** Anthropic ghi nhận trường hợp khoảng 150 nghìn token trước khi bắt đầu việc ([bài viết](https://www.anthropic.com/engineering/code-execution-with-mcp)). (`đọc tài liệu`)
- **AI không tự dùng bộ nhớ nếu không được nhắc.** (`gián tiếp`)

### 4.3 Cách từng CLI nối MCP cục bộ (`đọc tài liệu`)

| Client | File cấu hình | Trường URL | Ghi chú |
|---|---|---|---|
| Claude Code | `.mcp.json`, `~/.claude.json` | `"type":"http"` + `url` | `claude mcp add --transport http` |
| Codex CLI | `~/.codex/config.toml`, `.codex/config.toml` | `url`, `bearer_token_env_var` | Tài liệu chỉ nêu tools và `instructions` |
| Antigravity CLI/IDE | `~/.gemini/config/mcp_config.json`, `.agents/mcp_config.json` | `serverUrl` | Thay Gemini CLI từ 2026-06-18 |
| Cursor | `.cursor/mcp.json` | `url` + `headers` | — |
| VS Code Copilot | `.mcp.json`, `~/.copilot/mcp-config.json` | `url` | `.vscode/mcp.json` sẽ bỏ tháng 02/2027 |
| Devin Local / Windsurf | `.devin/mcp_config.json` | chưa xác minh tên trường | — |

Ba hệ quả: tên trường mỗi nơi một khác nên cần bộ sinh cấu hình; chỉ "tools" là phần mọi client đều ghi nhận; nên có thêm đường stdio dự phòng cho client hoặc máy không nối HTTP được.

## 5. Kết quả chạy thử trong phiên này (`đã chạy`)

Môi trường: Linux, Python 3.13.18, `mcp` 2.3.0 từ PyPI.

| Phép thử | Kết quả |
|---|---|
| Một máy chủ `MCPServer` chạy `streamable-http` trên `127.0.0.1:8931` | Khởi động được |
| Hai client nối đồng thời; A gọi tool gửi tin, B gọi tool đọc hộp thư | B nhận đúng tin của A qua SQLite dùng chung |
| Phiên bản giao thức thương lượng | `2026-07-28` |
| POST với `Host: evil.example` và `Origin` lạ | HTTP 421 |
| Import `mcp.server.fastmcp` | Không còn; lớp `FastMCP` đã đổi tên thành `MCPServer` trong bản 2 |

Phép thử này dùng client của chính SDK. Nó chưa chứng minh Claude Code, Codex hay Antigravity cùng nối được vào một hub, và chưa có xác thực.

## 6. Chưa kiểm chứng

- Mọi thứ trên Windows: AutoCAD, Revit, bridge Dhcb-Tools, `accoreconsole`, đường đi giữa WSL và Windows.
- Revit 2027 với Dhcb-Tools trên host thật (chính Dhcb-Tools cũng chưa có).
- Nhiều CLI khác hãng dùng chung một hub; hành vi của từng CLI khi máy chủ chỉ nói giao thức 2026-07-28.
- Bảng tương thích client: trang tổng hợp chính thức không mở được, nên mỗi dòng dựa vào tài liệu riêng của hãng. Tên trường của Devin/Windsurf và khả năng ngoài tools của Codex là thông tin thứ cấp.
- Ngày commit gần nhất của các repo ngoài; nội dung điều khoản bổ sung trong giấy phép của `mcp_agent_mail_rust`.
- Trang blog Autodesk về Revit MCP (trả 403); việc client bên thứ ba nối được vào MCP chính thức của AutoCAD.
- Chụp việc dở bằng `git stash create` có giữ được file chưa theo dõi hay không.
