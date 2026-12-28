# Rà soát X-Enterprise ngày 28/12/2026

Đợt đầu trên nhánh `feat/chat-providers` tại `dc13ad1`, trên nền `d6905f6`. Xem [sổ audit](AUDIT-STATUS.md) để biết trạng thái từng phát hiện.

## Kiểm tra trước phát hành sau PR #165

PR #165 đã gộp vào `2c53838`. Git xác nhận cây mã trùng `497e343`. Trên `2c53838`, `loop verify --all` đạt hai Gate và 58 lệnh Blueprint. Bộ cài cùng ZIP qua kiểm mã băm, phiên bản, nội dung gói add-in, mã nguồn nhúng và tệp ghi nhận. Hai tệp dựng lúc đó chưa chứa D-054 và không dùng để phát hành.

### Phạm vi và bằng chứng

- Đã rà phần thay đổi từ `807ccf1`, gồm ứng dụng desktop, Python, add-in, khung, CI, bộ cài, phụ thuộc và tài liệu. Dùng `audit plan --status docs/ops/AUDIT-STATUS.md` để đối chiếu thêm các mốc `1dc6086` và `d6905f6`. Phần khung chỉ rà tích hợp và các bản vá riêng. Không kiểm từng dòng mã của bên thứ ba.
- Đã kiểm lại bốn bằng chứng Blueprint đã thay đổi. RUNBOOK có chẩn đoán, mã 0/1/2 và đường lùi (BASE-DOC-004, PRF-CLI-001). Các bài auth kiểm lỗi bị từ chối (BASE-ERR-010). LICENSE và pyproject.toml đều ghi MIT (BASE-REPO-004). Trên Windows, `python -m unittest tests.test_auth tests.test_cli tests.test_release tests.test_security_policy tests.test_supply_chain tests.test_sync_xtyping tests.test_docs` đạt 110 bài và `python scripts/check_links.py internal` đạt.
- Đã so SHA-256 của 112 blob công cụ với manifest. 42 tệp đúng nguyên dạng, 68 tệp chỉ khác CRLF ở bản làm việc, 2 tệp có thay đổi thật (`xt.py` và `xt_blueprint_pair.py`, FB-001 và FB-010). Kiểm ComposeLock, đồng bộ X-Typing và cấu hình workflow đạt 21 bài trên cả WSL và Windows. Cấu hình 9 workflow qua `ci-check`. Chưa chứng minh lượt đồng bộ theo lịch trên GitHub.
- Hai cảnh báo Dependabot cùng chỉ tới GHSA-rr9w-vmjp-9cg9 trong Pillow. Không tìm thấy lời gọi ImageMath trong mã ứng dụng. Giữ thời hạn đã duyệt tại security-exceptions.json, kiểm lại trước ngày 22/01/2027.

### D-054 và cách tái hiện

| Trường hợp | Trước sửa | Kết quả sau sửa |
|---|---|---|
| Hai cửa sổ bắt đầu đọc cùng tám từ đầu hoặc dựng cùng bài | Hai lượt chọn một đường dẫn. Mô phỏng với tệp tạm trên Windows cho thấy kết quả đầu bị ghi đè. | Giữ tên trong suốt tác vụ và dọn khi hủy. Lượt sau chọn hậu tố (2). |
| Hai người sửa cùng bài tại hai cửa sổ rồi lưu lần lượt | Lượt hai làm mất cảnh đã sửa ở lượt đầu, kể cả khi mở lại bản nháp. | Kiểm phiên bản dưới khóa, giữ bản đã lưu và cho lưu bản sao riêng khi có xung đột. |
| Khởi chạy tiến trình con với biến khóa giả và WSLENV | Tiến trình con nhận được các biến này. | Giới hạn biến được truyền. Bài thử đạt trên Linux và Windows. Windows gọi được Bloodshot 0.1.1 qua WSL. |
| Cài thủ công khi chính sách máy chặn script | Lệnh PowerShell dừng trước khi cài. | README nêu điều kiện chạy và đường cài thay thế. Đã đối chiếu phiên bản gói với XML. |

Trên nhánh sửa, hai lớp LessonTests và StudioTests đạt 123 bài, bỏ qua hai bài cần giọng thật. Chạy riêng 36 bài Bloodshot, tài liệu và phát hành đều đạt. Lượt đối chiếu độc lập đã chạy lại ba ca hồi quy desktop và bài kiểm môi trường con. Kiểm thử giao diện dùng hai view model cùng tiến trình. Chưa chạy hai cửa sổ dựng phim thật cùng lúc, cài đè trên máy có dữ liệu thật hoặc thử thêm AutoCAD ngoài phạm vi đã ghi.

Đã kiểm lại phần sửa tại f8b37c5 (PR #166).

### Cài thử bản ứng viên f8b37c5

Ngày 28/12/2026, cả 10 kiểm tra CI đạt trên [PR #166](https://github.com/www-donghanhcungban-org/X-Enterprise/pull/166). Lệnh dựng bộ cài và kiểm gói trả 0. Cài vào thư mục mới với `/SKIPSYSTEM=1 /NOICONS` trên Windows, đối chiếu SHA-256 của 1.805 tệp đã cài với thư mục đóng gói. Tất cả khớp. Python nhúng chạy `-B -m xmcp --version` trả `0.6.0` tại `f8b37c52b0cf5082b2f0402c92c94d8c29580112`. Lượt này không đăng ký tác vụ, không cài add-in vào AutoCAD và không ghi đè bản của người dùng.

| Tệp thử nghiệm | SHA-256 |
|---|---|
| XMCP-Setup-0.6.0.exe | `ef2d74bcc7075ae9130ea795ef5c918b051e906718d15ec1a29c6c6f5c94c452` |
| XmcpBridge-0.6.0.zip | `735519a212b1a35ec6625c8b06001a46bfff7c655112bc5fdcbcb2a948f26765` |

PR #166 đã gộp tại `a4e6a01`. Lệnh `git diff --exit-code f8b37c5 a4e6a01` trả 0. Các mã băm trên chỉ dùng đối chiếu bản thử. Xem hồ sơ ký của v0.6.0 để nhận diện đúng bộ cài phát hành.

## Kết quả Windows sau sửa D-053

Lượt `20261228-073700Z` tại `922d68a` có thay đổi chưa commit. Nhật ký nằm trong `.build/checks-060/20261228-073700Z/` trên máy dựng. Bộ cài cũ chưa chứa các thay đổi này.

| Nhật ký | Kết quả |
|---|---|
| `release-docs.err`, `inputs.err`, `addin.log` | 29 bài phát hành và tài liệu, 23 bài đầu vào và 257 bài add-in đạt |
| `desktop.log` | 1.079 bài đạt, 22 bỏ qua. ProviderTests đạt 31 bài, ChatTests đạt 67 bài |
| `gate.err`, `gate.log` | Gate trả 0. Hub 676 bài, launcher 167 bài, Office 21 bài. Coverage 99% |
| `release-check.log` | Blueprint đạt cả 58 lệnh, còn 10 mục cần rà bằng chứng. NO-GO do sổ audit tại thời điểm chạy, vòng bị chặn, cây chưa commit và 179 tệp cần rà |

Đã cập nhật ba dòng trong sổ theo kết quả trên. Các mốc rà tích lũy giữ nguyên. Sau khi tích hợp, cần kiểm tra lại đúng commit trên nhánh chính, đối chiếu gói mới và hoàn tất mục 5 cho 0.6.0.

## Lượt Linux trước khi kiểm trên Windows

**NO-GO** theo `python3 .xtemplates/scripts/xt.py release-check --json` (exit 1). Máy đã đọc được worktree và báo vòng đang bị chặn ở PR #165. Có 57 lệnh kiểm không đạt trong môi trường bị giới hạn Windows và GitHub, hai mục cam mở, cây chưa commit và 181 tệp trong phần nợ rà soát tính cả bản sửa. Chưa có chữ ký cho 0.6.0. Bộ cài từ 922d68a chưa chứa bản sửa D-053.

Trên Linux, Ruff kiểm định dạng và lint 135 tệp, mypy kiểm 90 tệp, tất cả trả 0. Lượt chạy mở rộng 116 bài đạt, bao gồm 38 bài nêu dưới đây.

```sh
python -m unittest tests.test_sync_xtyping tests.test_baseline tests.test_auth tests.test_release tests.test_docs tests.test_supply_chain tests.test_cli_store.CliStoreTest.test_packaged_launcher_failure_and_missing_app tests.test_cli_store.CliStoreTest.test_launcher_open tests.test_cli_store.CliStoreTest.test_launcher_sync launcher.test_inputs
```

Chưa đủ điều kiện phát hành. Còn hai mục cam và một mục xanh mới. Giữ mốc kiểm trên nhánh chính cho đến khi xử lý xong PR #165 và rà phần còn lại của khung 3.51.0. Đã đối chiếu mã ứng dụng, add-in, hub, launcher, tài liệu, đồng bộ X-Typing và quy trình CI. Chưa xác nhận toàn bộ thay đổi trong 179 tệp mà cổng phát hành yêu cầu rà.

- **AUD-CODE-017**. Khi tạo lại câu trả lời, trả JSON có nội dung `partial` và `finish_reason` bằng `error`. Hai lượt rà độc lập xác nhận đường đi qua `ChatViewModel.RegenerateAsync` xóa bản cũ vì không có cảnh báo. Bản sửa giữ cảnh báo chung và không hiện dữ liệu trạng thái từ máy chủ. Cần chạy `Partial_regeneration_can_be_undone` với JSON và SSE có hoặc thiếu dấu kết thúc.
- **AUD-DOC-003 và AUD-DOC-004**. Hai lượt rà độc lập đối chiếu hướng dẫn với VERSION và tên tệp trong thư mục đóng gói. Bài kiểm mới tái hiện sai phiên bản trước khi sửa. Sau sửa, `python -m unittest tests.test_release tests.test_docs launcher.test_inputs` đạt 38 bài trên Linux, exit 0. Cần dựng lại và kiểm cả tệp ghi nguồn bên cạnh X-Enterprise.exe.
- **BASE-SEC-001**. WSL chỉ tìm thấy `dotnet.exe` trên PATH. Lệnh kiểm nay gọi đích danh tệp này cùng Python Windows, giữ nguyên cả hai bộ kiểm. Các lượt riêng trước sửa đạt 23 bài Python và 257 bài .NET. Phiên WSL bị giới hạn socket chưa chạy được tệp Windows. Lượt Linux dừng khi đóng vòng lặp asyncio sau bài kiểm đầu vào, chưa có kết quả toàn bộ.

## Phạm vi và quyết định

Rà luồng API và DPAPI, cách mở từng mô-đun, X-Typing, lối tắt, bộ cài và CI. Ba lượt đọc độc lập đã đối chiếu chéo đường đi của dữ liệu, nhánh trả về sớm và trường hợp phản hồi hỏng. Kiểm thử Python dùng nguồn giả. Chưa xác nhận hành vi Windows hoặc gọi dịch vụ AI thật.

`xt.py audit plan` nhận 631 tệp ở mốc đầu phiên. Rà thêm giao diện Avalonia và dữ liệu trên đĩa vì máy dò bỏ qua hai nhóm này. Đối chiếu lại các mục blueprint trỏ tới RUNBOOK, kiểm thử xác thực và giấy phép MIT. Blueprint có 68 MUST đạt, 2 miễn, 0 mở. Mười mục đạt chưa có lệnh kiểm. Giữ mốc rà cũ cho các nhóm chưa đủ bằng chứng.

[D-051 và D-052](../autopilot/DECISIONS.md) ưu tiên cô lập bộ gõ, khôi phục bản ghim, bảo toàn câu trả lời và giảm việc khi mở mô-đun. Workflow cũ đòi quyền ghi trái với [quy định của kho](../../SECURITY.md). Bản sửa chỉ đồng bộ vào thư mục CI, lưu bản vá trước khi chạy mã vừa lấy và kiểm thử Windows. Việc đưa bản vá vào PR và phát hành vẫn tách riêng.

## Cách tái hiện và bản sửa

| ID | Tình huống trước khi sửa | Cách kiểm lại |
|---|---|---|
| AUD-SEC-010 | Đặt giá trị giả cho biến token từng client và hai bridge, tạo `TypingApp.StartInfo`. Bộ lọc cũ bỏ sót cả ba. Chưa có bằng chứng token thật bị đọc. | `ModuleTests.External_typing_receives_only_windows_environment` kiểm danh sách biến được truyền. |
| AUD-DATA-013 | Đổi Telex.cs trong lúc tải tệp cuối hoặc giả lập lỗi khi thay tệp thứ hai và SOURCE.json. | Kiểm lại đích trước khi thay, hoàn tác ngược thứ tự và giữ bản sao nếu phục hồi bị chặn. |
| AUD-SEC-011 | Dùng clone có origin khác, HEAD lệch nhánh mặc định hoặc tệp làm việc khác blob. | Ba trường hợp phải dừng. Clone hợp lệ lấy 13 blob cùng commit. Kiểm tra clone cục bộ không chứng minh độ mới trên GitHub. |
| AUD-CI-008 | Chạy hai bài `test_least_privilege_workflows_and_processes` và `test_every_suppression_has_a_reason`. Cả hai đều đỏ. | Cả hai đạt sau khi bỏ quyền ghi và giải thích hai chỗ gọi CLI trên PATH. |
| AUD-CODE-015 | Trả một đoạn hợp lệ rồi JSON hỏng và `[DONE]`, hoặc kết thúc bằng `content_filter` sau khi đã có chữ. Tạo lại câu có thể làm mất lựa chọn hoàn tác. | `ProviderTests` kiểm cảnh báo, khôi phục câu cũ và giới hạn 16 MiB kể cả khi chưa biết kích thước. Thanh bên hiển thị cấu hình API, chấm kết nối chỉ dành cho LM Studio. |
| AUD-XFEAT-011 | Chọn Luôn dùng tích hợp, báo X-Typing hệ thống đang chạy, bấm chạy riêng lần nữa. | `ModuleTests` kiểm chuyển sang Tự động, nhường bộ gõ và giữ nguyên lựa chọn Tắt. |
| AUD-PERF-004 | Mở riêng Tệp, Studio hoặc X-Launch vẫn hỏi danh sách model. Nạp N tin dẫn tới N(N+1)/2 lượt gán cờ tin cuối. | Đếm truy vấn trong `ModuleTests`, kiểm tin cuối với 400 tin, sửa và hoàn tác trong `ProviderTests`. Từ mã nguồn, khi nạp 400 tin số lần gán cờ giảm từ 80.200 xuống 1. Chưa đo thời gian thực tế. |

## Kiểm tra bổ sung sau đợt sửa

- Khi GitHub trả về cùng commit hoặc nội dung không đổi, công cụ vẫn kiểm tra lại bản ghim và các tệp ở đích. Hai ca sửa Telex.cs trong khi truy vấn và một ca còn thư mục giao dịch đều thất bại trước bản sửa, sau đó đạt.
- Bộ cài kiểm bản ghim trước khi dọn bản dựng cũ, ngay trước và sau khi biên dịch desktop. Trên bản sao tạm, hàm kiểm nhận lõi nguyên vẹn và từ chối cả giao dịch chưa xong lẫn tệp đã sửa.
- Nếu cấu hình thay đổi trong lúc tải danh sách model, kết quả cũ không được kích hoạt. Bộ đọc SSE ghép các dòng dữ liệu thuộc cùng sự kiện. Đã thêm kiểm thử cho cả hai, chưa chạy được C#.

## Bằng chứng và giới hạn

- Python 3.15.2 trên Linux dùng môi trường tạm, các gói dev từ cache đã đối chiếu mã băm, setuptools 84.2.1 lấy từ môi trường dự án. `pip check`, Ruff định dạng và lint 135 tệp, mypy 90 tệp, compileall đều trả 0.
- `python -m unittest tests.test_sync_xtyping tests.test_baseline tests.test_auth tests.test_release tests.test_docs tests.test_supply_chain tests.test_cli_store.CliStoreTest.test_packaged_launcher_failure_and_missing_app tests.test_cli_store.CliStoreTest.test_launcher_open tests.test_cli_store.CliStoreTest.test_launcher_sync` đạt 106 bài, gồm 15 bài đồng bộ. `python scripts/sync_xtyping.py --check` xác nhận 13 tệp khớp bản ghim `a454faf`.
- Trong lần kiểm trước, `python -m unittest discover -s launcher` đạt 161 bài, bỏ qua 4. `python -m unittest discover -s office` đạt 21 bài. `python -m launcher.bench_routes` trả 0. Hai lượt kiểm tra có tổng cộng 288 bài đạt và 4 bài bỏ qua.
- `xt.py ci-check` đạt 9 workflow. YAML, Bash, ShellCheck và 21 tệp AXAML hoặc csproj qua kiểm tra cú pháp. Nhật ký Gitleaks cùng phiên ghi nhận 411 commit đã quét. Quét thêm diff mã và tệp mới liên quan không có cảnh báo.
- `gate-fast` trả 1 khi gọi Python Windows từ WSL. `python scripts/test_desktop.py` trả 1 vì thiếu SDK .NET 10 trên PATH Linux. Lượt coverage toàn kho gặp nhiều lỗi tạo socket của máy chủ giả và đã dừng với mã 130 khi không còn tiến triển. Chưa có số coverage hợp lệ. Xem [lỗi môi trường](../../TRAPS.md).
- Cần chạy lại cổng dự án, kiểm thử desktop trên Windows gồm DPAPI, mở riêng từng mô-đun và kiểm thử bản vá từ GitHub Actions. Chưa đổi quyền, kích hoạt lịch trên GitHub hay dùng khóa thật.

## Kiểm tra lại trên Windows ngày 28/12

Chạy `.venv/bin/python scripts/test_desktop.py` từ WSL với Python Windows. Build không có lỗi hay cảnh báo. Bộ desktop đạt 1.072 bài, bỏ qua 22 bài, gồm RealWindowTests trong nhóm bỏ qua. ModuleTests đạt 9 bài, ProviderTests đạt 24 bài gồm lưu khóa thử bằng DPAPI. Chưa thử thủ công từng cửa sổ hoặc chạy lịch đồng bộ từ GitHub.
