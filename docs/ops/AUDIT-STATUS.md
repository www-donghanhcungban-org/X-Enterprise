# AUDIT-STATUS — X-MCP

> Cập nhật ngày 2026-12-24 · [Báo cáo](AUDIT-REPORT-2026-12-20.md)

## Nhóm

| # | Mã | Nhóm | Trạng thái | SHA | Ngày | Ghi chú |
|---|---|---|---|---|---|---|
| 1 | ARCH | Kiến trúc & ranh giới | rút gọn | 807ccf1 | 2026-12-24 | ranh giới hub, launcher và cầu CAD |
| 2 | SEC | Bảo mật | rút gọn | 807ccf1 | 2026-12-24 | quyền ghi, DPAPI và gỡ cài đặt |
| 3 | CODE | Chất lượng mã | rút gọn | 807ccf1 | 2026-12-24 | so khớp mã và Unicode |
| 4 | TEST | Kiểm thử | rút gọn | 807ccf1 | 2026-12-24 | hồi quy hub, launcher, Office, C# |
| 5 | PERF | Hiệu năng | rút gọn | 807ccf1 | 2026-12-24 | launcher.bench_routes trong cổng, chưa đo tải |
| 6 | A11Y | A11y & UX | rút gọn | 807ccf1 | 2026-12-24 | bài tự động về tên nút và bàn phím của desktop, chưa thử trình đọc màn hình |
| 7 | DEP | Phụ thuộc | rút gọn | 807ccf1 | 2026-12-24 | hash Python nhúng, thiếu khoá toàn cây |
| 8 | CI | CI/CD | rút gọn | 807ccf1 | 2026-12-24 | sáu kiểm tra bắt buộc và cấu hình CI |
| 9 | DOC | Tài liệu | rút gọn | 807ccf1 | 2026-12-24 | hướng dẫn nâng cấp, giới hạn CAD |
| 10 | DATA | Dữ liệu | rút gọn | 807ccf1 | 2026-12-24 | phát lại, sao lưu và chuẩn hoá |
| 11 | CFG | Cấu hình & bí mật | rút gọn | 807ccf1 | 2026-12-24 | chế độ cài thử và bí mật lúc chạy |
| 12 | XFEAT | Thống nhất chéo tính năng | rút gọn | 807ccf1 | 2026-12-24 | đối chiếu phiên bản hub và add-in |
| 13 | HAR | Harness & quy trình agent | rút gọn | 807ccf1 | 2026-12-24 | rà phần dự án; chưa so .xtemplates/scripts với bản phát hành gốc |

## Phát hiện

| ID | Mức | Trạng thái | Tóm tắt | Bằng chứng | Gate | Ghi chú |
|---|---|---|---|---|---|---|
| AUD-SEC-001 | 🔴 | đã sửa | SECURITY.md hứa nút Report a vulnerability trong khi repo chưa bật tính năng này, nên người báo lỗi không có kênh riêng tư | đo được: `gh api repos/www-donghanhcungban-org/X-MCP/private-vulnerability-reporting` → `{"enabled":false}`; SECURITY.md:5 | `gh api repos/www-donghanhcungban-org/X-MCP/private-vulnerability-reporting --jq .enabled` → true | đã sửa ở PR #63 (câu chữ), bật tính năng 2026-12-19; nợ-review: #63 |
| AUD-CI-001 | 🟢 | chấp nhận | dependency-audit chạy pip-audit trên cả môi trường có pip-audit và gói phụ thuộc của nó, nên advisory mới cho công cụ có thể làm đỏ oan | suy luận: `.venv-audit` cài `-e . pip-audit` (dependency-audit.yml); chưa tái hiện | | nợ-review: #63, D-017, chủ: X-MCP, hạn: 2027-01-15 |
| AUD-CI-002 | 🟢 | chấp nhận | job gate chạy `dotnet test`, mà csproj bật TreatWarningsAsErrors cộng NuGetAudit; advisory mới cho gói test làm gate đỏ trên mọi PR, kể cả PR không đụng .NET | đo được: thử thêm SharpZipLib 1.3.2 → `error NU1903` làm restore thất bại (báo cáo reviewer PR #63) | | có từ trước PR #63; nợ-review: #63, D-017, chủ: X-MCP, hạn: 2027-01-15 |
| AUD-DATA-001 | 🔴 | đã sửa | Gỡ cài đặt có thể xoá kho người dùng | suy luận: UninstallDelete bao trùm thư mục ứng dụng ở 68e6bc5 | `python -m unittest tests.test_release` | 539648d |
| AUD-DATA-002 | 🟠 | đã sửa | Phát lại làm mất hiệu lực sao lưu, chủ đề Unicode có thể trùng | suy luận: ghi lặp và hai dạng Unicode trong tests/test_memory.py | `.venv/Scripts/python.exe -m unittest tests.test_memory` | 539648d |
| AUD-DEP-001 | 🟠 | đã sửa | Thiếu kiểm tra Python nhúng | suy luận: bản cũ chỉ in hash, bản mới so sánh trước giải nén | `python scripts/build-installer.py` | 539648d |
| AUD-CODE-001 | 🟠 | đã sửa | Nhầm mã kỹ thuật có dấu nối và phần thập phân | suy luận: ca DN20-1 và Ø21.5 trong launcher/test_knowledge.py | `python scripts/check_project.py --extras-only` | 539648d |
| AUD-PERF-001 | 🟠 | đã sửa | Đọc tiếp sau giới hạn trích nguồn | suy luận: vòng đọc slide ở office/extract.py trước bản sửa | `python scripts/check_project.py --extras-only` | 539648d |
| AUD-SEC-002 | 🔴 | đã sửa | Cấp ghi CAD hàng loạt chạm tài khoản tra nguồn | đo được: trên 94ec7b7, set_cad_write với names=None bật cờ trong SQLite cho tài khoản này | `.venv/Scripts/python.exe -m unittest tests.test_auth` | PR #88, chặn cả khi sổ cũ đã bật cờ |
| AUD-XFEAT-001 | 🟠 | đã sửa | Phân trang layer có thể trộn tài liệu | đo được: đổi bản vẽ ở trang hai rồi quay lại khi đọc tên cho kết quả trộn trong mô phỏng | `python scripts/check_project.py --extras-only` | PR #88, ràng buộc tài liệu từng trang |
| AUD-CODE-002 | 🟠 | đã sửa | Mã Ø21,5 bị tìm nhầm thành D21 | đo được: identifiers trả d21 trên 94ec7b7 | `python scripts/check_project.py --extras-only` | PR #88 |
| AUD-CODE-003 | 🟠 | đã sửa | Tra bộ nhớ nhiều mã chỉ gửi một mã | đo được: XN-19 và XN-18 chỉ gửi xn-18 ở 94ec7b7 | `python scripts/check_project.py --extras-only` | PR #88, tra từng mã và đối chiếu lại từng nguồn |
| AUD-DEP-002 | 🔴 | đã sửa | Pillow cũ có cảnh báo trong bộ kiểm thử ảnh | đo được: job 156269999337 báo 42 mục cho 12.3.0 | `gh pr checks 89` | b854276 cập nhật 13.0.0, nợ-review: #89 |
| AUD-CI-003 | 🟠 | đã sửa | Kiểm tra đồng bộ phụ thuộc ảnh giữa CI, máy phát triển và quét định kỳ | đo được: f7c9c2e lặp pin ở ba tệp, b854276 đã gom về dev, đã kiểm runner dùng .venv ở ee6beed | `.venv/Scripts/python.exe -m unittest tests.test_security_policy` | PR #89 và ee6beed, nợ-review: #89 |
| AUD-CODE-004 | 🟠 | đã sửa | MCP nhầm D21 với Ø21,5 và DN20 với DN20-1 | đo được: ghi chú giả và kho FTS trả nhầm mã trước khi lọc | `.venv/Scripts/python.exe -m unittest tests.test_memory tests.test_project_search` | ee6beed |
| AUD-DATA-003 | 🟠 | đã sửa | Không phục hồi được tệp SQLite hỏng | đo được: tệp đích sai header, thử lại khi giải mã thất bại và khi thành công | `.venv/Scripts/python.exe -m unittest tests.test_memory` | ee6beed |
| AUD-DATA-004 | 🟠 | đã sửa | Lỗi giải mã bị trả thành kho rỗng | đo được: mô phỏng lỗi bảo vệ kho sau khi cấp quyền đọc | `.venv/Scripts/python.exe -m unittest tests.test_memory` | ee6beed |
| AUD-DATA-005 | 🟠 | đã sửa | Khóa chủ đề khác hoa thường và ID vượt INTEGER | đo được: Quạt và QUẠT có thể cùng hoạt động, base 2**63 gây tràn | `.venv/Scripts/python.exe -m unittest tests.test_memory` | ee6beed |
| AUD-XFEAT-002 | 🟠 | đã sửa | B2 khớp nhầm tệp B2A | đo được: ca tra DWG sai trước khi siết biên mã | `python scripts/check_project.py --extras-only` | ee6beed |
| AUD-XFEAT-003 | 🟠 | đã sửa | Thứ tự slide khác thứ tự tệp | đo được: mẫu PPTX có slide 2 đứng đầu | `python scripts/check_project.py --extras-only` | ee6beed |
| AUD-XFEAT-004 | 🟠 | đã sửa | Số layer thay đổi giữa hai trang | đo được: đổi tổng 32 thành 31 hoặc trang sau rỗng | `python scripts/check_project.py --extras-only` | ee6beed |
| AUD-CFG-001 | 🟠 | đã sửa | Chuỗi mô tả cấu hình có thể chứa token | đo được: kiểm tra repr của BridgeClient và biến doctor với dấu hiệu giả | `.venv/Scripts/python.exe -m unittest tests.test_release` | ee6beed |
| AUD-CFG-009 | 🟠 | đã sửa | Bộ cài chép đè để lại gói Python của bản trước | đo được: máy chủ dự án còn x-mcp 0.0.1 cạnh 0.5.0, hai bản starlette; tái hiện bằng cài đè với /SKIPSYSTEM=1 | `.venv/Scripts/python.exe -m unittest tests.test_release` | PR #149 |
| AUD-CODE-005 | 🟠 | đã sửa | Mất kết quả D21.dwg | đo được: D21 bị loại khi có đuôi tệp | `.venv/Scripts/python.exe -m unittest tests.test_memory tests.test_project_search` | PR #94 |
| AUD-XFEAT-005 | 🟠 | đã sửa | Đường dẫn tương đối của slide | đo được: ./slides/slide2.xml không khớp tên trong ZIP | `python scripts/check_project.py --extras-only` | PR #94 |
| AUD-DEP-003 | 🟠 | đã sửa | Xóa phụ thuộc trực tiếp chưa làm đỏ cổng | đo được: bỏ Pillow trong bộ nhớ trên 8d184c1 vẫn qua kiểm tra | `.venv/Scripts/python.exe -m unittest tests.test_locks` | PR #95; đối chiếu hai chiều đã chứng minh bằng đột biến ở 3c16354 |
| AUD-CI-004 | 🟠 | đã sửa | Công cụ quét có thể thay đổi môi trường đích | đo được: job 156284361629 tải pip-audit từ khoảng phiên bản | `gh pr checks 139` | PR #139: công cụ ở môi trường riêng, ghim kèm mã băm |
| AUD-CI-005 | 🟠 | đã sửa | Quét NuGet khôi phục gói lần hai | đo được: job 156284361629 chạy restore hai lần | `gh pr checks 139` | PR #139: khôi phục một lần theo tệp khoá rồi quét |
| AUD-CODE-006 | 🟠 | đã sửa | Gửi lại khoá của claim đã nhả, đã chuyển hoặc hết hạn giờ báo lỗi thay vì trả lời như còn giữ. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `.venv/Scripts/python.exe -m unittest tests.test_idempotency.IdempotencyTest.test_claim_replay_never_revives_a_dead_claim` | PR #139 |
| AUD-XFEAT-006 | 🟠 | đã sửa | prime liệt kê mọi bàn giao đang mở và handoff_read đọc được từng bản theo handoff_id. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `.venv/Scripts/python.exe -m unittest tests.test_prime.ToolsTest.test_prime_lists_every_open_handoff` | PR #139 |
| AUD-DEP-004 | 🔴 | đã sửa | pypdf được ghim trong phụ thuộc dev kèm mã băm, đọc được PDF thật, và thiếu thư viện thì báo đúng tên. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `python scripts/check_project.py --extras-only` | PR #139 |
| AUD-DATA-006 | 🟠 | đã sửa | Xoá giọng đổi tên cả thư mục trước, nên tệp đang mở thì không mất gì, và ứng dụng dừng tiếng trước khi xoá. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `python scripts/check_project.py --extras-only` | PR #139 |
| AUD-CODE-007 | 🟠 | đã sửa | Tab, ngắt dòng và gạch nối cứng trong Word được đổi thành dấu ngăn cách nên số và mã không còn dính nhau. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `python scripts/check_project.py --extras-only` | PR #139 |
| AUD-CODE-008 | 🟠 | đã sửa | Trích đoạn cắt ở khoảng trắng hoặc dấu ngăn cách và đánh dấu … nên nửa mã hay nửa số không trông như đủ. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `python scripts/check_project.py --extras-only` | PR #139 |
| AUD-CODE-009 | 🟠 | đã sửa | Có nhiều hơn bốn đoạn khớp thì câu trả lời nói rõ còn đoạn chưa hiện. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `python scripts/check_project.py --extras-only` | PR #139 |
| AUD-DATA-007 | 🔴 | đã sửa | Đóng ứng dụng khi đang chép, chuyển hay xoá tệp thì phải bấm lần hai, và tiến trình chờ luồng chép của Windows xong mới thoát. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `python scripts/test_desktop.py` | PR #139 |
| AUD-DATA-008 | 🟠 | đã sửa | Tệp riêng nằm trong thư mục công cụ được nhận ra dù Git liệt kê từng tệp hay cả thư mục, nên không bị xoá im lặng. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `python scripts/test_desktop.py` | PR #139 |
| AUD-SEC-003 | 🟠 | đã sửa | Kho tự khai lệnh lọc thì trang dọn dẹp không xem trạng thái, và kho không thể đòi chạy chương trình kiểm chữ ký. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `python scripts/test_desktop.py` | PR #139 |
| AUD-CODE-010 | 🟠 | đã sửa | Clipboard bị chương trình khác giữ khi dán trong trình soạn bài thì hiện lời báo thay vì làm sập ứng dụng. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `python scripts/test_desktop.py` | PR #139 |
| AUD-DATA-009 | 🟠 | đã sửa | Cài đặt hỏng được cứu từng trường, bản cũ được giữ lại và người dùng được báo thay vì mất tab, thư mục ghim và chỉ dẫn. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `python scripts/test_desktop.py` | PR #139 |
| AUD-CODE-011 | 🟠 | đã sửa | Đang hỏi dở đúng địa chỉ thì lần kiểm định kỳ không hỏi chồng, nên máy chủ chậm vẫn trả được danh sách model. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `python scripts/test_desktop.py` | PR #139 |
| AUD-TEST-001 | 🟠 | đã sửa | Lời gọi rơi vào ống đang đóng được hỏi lại tới hết giờ, và năm lượt CI gần nhất từ 2feccee đến HEAD đều xanh, dù số lượt còn ít để kết luận hết hẳn chập chờn. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `python scripts/test_desktop.py` | PR #139 |
| AUD-SEC-004 | 🟠 | đã sửa | Số nguyên vượt trần SQLite ở mọi tham số tool giờ báo số nguyên quá lớn thay vì Lỗi nội bộ. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `.venv/Scripts/python.exe -m unittest tests.test_entrypoint_inputs.ToolInputsTest.test_every_parameter_rejects_bad_values` | PR #139 |
| AUD-SEC-005 | 🟠 | đã sửa | Tham số lạ bị từ chối ở mọi máy chủ MCP nên gõ sai to không còn thành tin gửi cho mọi AI. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `.venv/Scripts/python.exe -m unittest tests.test_entrypoint_inputs.ToolInputsTest.test_unknown_parameter_never_widens_the_audience` | PR #139 |
| AUD-SEC-006 | 🟠 | đã sửa | claim acquire kiểm task_ref, branch, worktree và vùng file là một dòng đúng dạng, nên không chèn được dòng vào prime của AI khác. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `.venv/Scripts/python.exe -m unittest tests.test_entrypoint_inputs.ToolInputsTest.test_broken_relations_and_unknown_parameters` | PR #139 |
| AUD-SEC-007 | 🟠 | đã sửa | Tên AI được chuẩn hoá NFC và giới hạn ký tự, sổ repo từ chối slug, distro và đường dẫn vô nghĩa. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `.venv/Scripts/python.exe -m unittest tests.test_auth.AgentNameTest.test_names_are_readable_and_never_look_alike` | PR #139 |
| AUD-SEC-008 | 🟠 | đã sửa | Các mẫu đã nêu đều dùng fullmatch và [0-9], nên xuống dòng cuối và chữ số của hệ chữ khác bị từ chối. | suy luận: phát hiện ở 41e0f07, đối chiếu lại mã ở 3c16354 | `.venv/Scripts/python.exe -m unittest tests.test_entrypoint_inputs.ToolInputsTest.test_a_trailing_newline_is_refused_by_the_format_check_itself` | PR #139 |
| AUD-CI-006 | 🟠 | đã sửa | Bài desktop chỉ chạy trên Windows chưa từng chạy ở CI | đo được: run 51522708803 bỏ qua 47 bài trên Linux, gồm bài chỉ chạy trên Windows và bài cần công cụ thật | `gh pr checks 141` | PR #141 thêm job test-desktop-windows |
| AUD-XFEAT-007 | 🟠 | đã sửa | Xem trước và kết quả ghi CAD không nêu bản vẽ sẽ bị ghi | đo được: bài mới đỏ trước khi sửa | `.venv/Scripts/python.exe -m unittest tests.test_cad_write` | PR #141, có từ #138 |
| AUD-DATA-010 | 🟠 | đã sửa | block_explode làm mất giá trị thuộc tính ẩn mà không báo | đo được: AcadConsole 2 ca đỏ trước khi sửa | `dotnet build addin/tests/AcadConsole -c Release -o .build/acad-console && python addin/tests/AcadConsole/chay.py` | PR #141, có từ #138; chỉ chạy được trên máy có AutoCAD |
| AUD-HAR-001 | 🟠 | đã sửa | Lần nâng khung ghi đè bản vá khoá Windows nên không ghi được trạng thái vòng lặp | đo được: bài mới đỏ, hook-stop.log ghi không có fcntl | `.venv/Scripts/python.exe -m unittest tests.test_xt_lock` | PR #141, FB-001 |
| AUD-CODE-012 | 🟢 | đã sửa | Tia và đường dựng dời được hai lần bằng xem trước cũ; kết quả ghi đếm danh sách handle bị cắt; limit nhỏ làm cụt toạ độ | đo được: bài hub đỏ trước khi sửa | `.venv/Scripts/python.exe -m unittest tests.test_cad_tools tests.test_cad_write` | PR #141; ca tia và đường dựng chỉ kiểm ở AcadConsole |
| AUD-SEC-009 | 🟢 | chấp nhận | torch 2.8.0+cu128 của phần giọng nói có 4 cảnh báo Dependabot (1 high: chạy mã qua checkpoint pickle), pip-audit không quét được bản +cu128; kho chỉ tải model không pickle (launcher/test_voice.py) | đo được: GHSA-63cw-57p8-fm3p, GHSA-vgrw-7cvw-pwgx, GHSA-qfhq-4f3w-5fph, GHSA-rrmf-rvhw-rf47 |  | D-040, chủ: X-MCP, hạn: 2027-01-24; mức high có ngoại lệ CVE-2026-24747 trong security-exceptions.json |
| AUD-CI-007 | 🟢 | đã sửa | audit, new-dependencies, readme-smoke, test-desktop-windows chạy nhưng chưa nằm trong kiểm tra bắt buộc của main | đo được: ngày 2026-12-24 gh api rules/branches/main có đủ mười kiểm tra | `.venv/Scripts/python.exe -m unittest tests.test_supply_chain` | chủ dự án sửa ruleset; PR #147 ghi lại và khoá bằng bài kiểm |
| AUD-CODE-013 | 🟢 | chấp nhận | Lỗi nhỏ còn lại: phá block làm đổi màu mảnh ByBlock ngoài layer 0 (đổi hình hiển thị, không mất dữ liệu), FFmpeg cụt vẫn coi là đã cài, voice_worker và tutorial_render đọc stdin không kiểm dạng, tutorial --out ghi đè PNG có sẵn, đường dẫn Windows nhận xuống dòng cuối | suy luận: rà 41e0f07 và 3c16354 |  | D-040, chủ: X-MCP, hạn: 2027-01-24 |
| AUD-TEST-002 | 🟢 | chấp nhận | LaunchTests từng đỏ một lần khi dựng phiên headless | suy luận: rà 3c16354 |  | D-040, chủ: X-MCP, hạn: 2027-01-24 |
| AUD-DEP-005 | 🟢 | chấp nhận | Cổng license chỉ quét Python, ngoại lệ license không giới hạn phạm vi, newdeps bỏ sót gói chuyển giữa các tệp khoá | suy luận: scripts/supply_chain.py ở 3c16354 |  | D-040, chủ: X-MCP, hạn: 2027-01-24 |
| AUD-TEST-003 | 🟠 | đã sửa | Tầng HTTP của add-in, cửa mà tiến trình nào trên máy cũng gọi được, chưa có bài kiểm input xấu | suy luận: kiểm kê đầu vào ở 41e0f07, còn mở ở 3c16354 | `dotnet test addin/tests/XmcpPure.Tests` | PR #142: tách phép kiểm ra PureHttp.cs |
