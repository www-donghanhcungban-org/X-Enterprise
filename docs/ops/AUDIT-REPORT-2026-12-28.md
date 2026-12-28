# Rà soát X-Enterprise ngày 28/12/2026

Nhánh `feat/chat-providers` tại `dc13ad1` và các thay đổi cục bộ, trên nền `d6905f6`. [Sổ audit](AUDIT-STATUS.md) giữ mở 1 mục đỏ và 6 mục cam đến khi có bằng chứng chạy và commit sửa. Chưa đủ điều kiện phát hành.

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
