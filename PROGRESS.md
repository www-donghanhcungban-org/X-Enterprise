# PROGRESS.md — X-MCP

> Hub và CAD đã chạy trên AutoCAD 2026 · Cập nhật 2026-12-20

## Đang làm

- D-024 đến D-027 · [Ứng dụng desktop Avalonia](desktop/README.md) là bản mẫu trong `desktop/`, tách khỏi X-Launch. Kiểm bằng `python scripts/test_desktop.py`. Chờ thử trên Windows với LM Studio và X-Typing thật (gõ, chat dài, RAM, thời gian mở) trước khi chuyển thêm chức năng. Lõi gõ ghim ở PR #16 của X-typing (1.6.0, `65e4010`), ghim lại theo nhánh chính khi PR đó merge.

- [X-Launch](desktop/README.md#trang-x-launch) là một trang của ứng dụng desktop, bản riêng đã gỡ. Kiểm bằng `python scripts/test_desktop.py`. Repo ngoài chỉ quản lý đường dẫn và cách chạy. Khi clone mới dùng Double Folder.

- D-008 · [Hub đa năng](docs/plans/2026-12-20-hub-da-nang.md) theo [ADR-0003](docs/adr/0003-hub-da-nang.md). Office đang ở mức CLI. VPS, website và webapp là hướng tích hợp sau, chưa kết nối máy chủ.

- D-007 · [Đối soát hình học MEP](docs/research/2026-12-20-doi-soat-hinh-hoc.md) đã chạy với DWG mm, ghép đơn theo khung và xuất vật tư theo căn cứ. Xem cờ, phần dư hai chiều, mối chưa đủ chiều cao và các định mức còn thiếu trước khi chốt.

- D-006 · Tất cả dự án MEP mới vào [workspaces/projects/](workspaces/projects/README.md). Giữ cad/ làm kho nguồn cũ. Kiểm manifest, báo cáo khung bao và hai bảng Excel trước nghiệm thu. Coverage 99% áp dụng riêng cho phạm vi hub đã cấu hình.

- D-003 · Với DWG mới, chạy [MepClean](addin/MepClean/README.md) `--audit-only` trước, rà danh sách dự kiến gỡ rồi kiểm lại bản sao. Đối chiếu DIM, tim tuyến, chồng nét, khe hở và phạm vi thiếu trong báo cáo. Không dùng chiều dài nét vẽ làm BOQ đã duyệt.

- Quy ước dự án cho các DWG tiếp theo trong `cad/` (D-002) — trước khi bóc, tạo bản sao gỡ MEP trong nền Xref đã tích hợp bằng [MepClean](addin/MepClean/README.md). Giữ thiết kế chính và nguồn. Mẫu đã mở lại và đối chiếu 328.120 phần tử sau khi gỡ 3.785 phần tử Model và 328 phần tử lồng. Tên và layer là dấu hiệu nhận diện, cần rà CSV trước khi bóc.

- D-015 · X-Launch tra đường dẫn, phát hiện xung đột và tra bảng theo điều kiện trước khi gọi GPU. LoRA chỉ dùng qua `/lora`. [Đo và kiểm lại](launcher/README.md#kiểm-tra-quy-trình). [Lịch sử hub và CAD](docs/research/2026-12-20-lich-su-hub.md).

## Tiếp theo

- D-001 bổ sung kiểm tra bảo toàn phần tử trong giao dịch `drawing_purge` trước commit.
  Kiểm bằng `dotnet test addin/tests/XmcpPure.Tests` và `dotnet build addin/autocad`.
  Còn thử trên DWG mẫu có nhiều layout trong AutoCAD 2026, kiểm sau lưu và mở lại trước khi bật dọn hàng loạt.

1. Add-in: UNDO sau ghi chưa kiểm và chưa gộp một bước (API .NET không có đường gọn, cần thử); thử `text_replace` với MText có mã định dạng chen giữa; đo thời gian ghi trên bản vẽ nặng; job dài và `/cancel`.
2. Lệnh ghi còn ở Dhcb-Tools (import layer CSV, sửa thuộc tính phần tử, vẽ) để bỏ hẳn nó; `layer_set` đã qua hub, `entity_delete` mới kiểm thẳng add-in; add-in cho Revit và các năm AutoCAD khác (chưa có host thật để thử).
3. `T-034` còn lại: phiên Claude Code tương tác gọi tool CAD và Antigravity (Codex đã đọc/ghi thật, Claude Code đã nối: `docs/bang-chung/giai-doan-4/client-that-cad.md`); thử `cad_job` với job chạy lâu; DXF xuất từ AutoCAD thật.
4. Chưa làm có chủ ý: `T-044` (tuyến chỉ đọc cho X-Office, giao diện chưa rõ), `T-033`/`T-045` (CAD qua WSL, hoãn theo ADR-0001), bridge COM (chậm, thêm `pywin32`, không test được trên CI).

## Quyết định

- ADR-0001: hub chạy trên Windows (phương án C). ADR-0002: X-MCP độc lập Dhcb-Tools bằng add-in chạy trong AutoCAD.
- Hub thụ động: chỉ nghe `127.0.0.1`, không chạy script của repo khác (`loop_verdict` luôn `None`; git chạy với `core.fsmonitor` tắt), không ghi vào repo khác trừ ảnh chụp đã bật tường minh, không ghi lên GitHub.
- `xmcp stdio` mở thẳng kho SQLite (WAL, `BEGIN IMMEDIATE`); `search` chỉ trả tin AI gọi gửi/nhận, bàn giao thì cả hub thấy; `mcp==2.4.0` ghim đúng phiên bản (K-01, K-02; nâng từ 2.3.0 ngày 2026-12-19, snapshot tools bỏ các `title` sinh tự động).
- `merge_hard_exceptions: auto` theo chọn của chủ dự án (LOOP-STOP-005): máy merge PR chạm auth khi CI xanh; lớp đỡ là CI + bảo vệ `main`. Đổi thành `human` nếu hub bắt đầu giữ dữ liệu thật.
- `ai_attribution: forbid`: commit không ghi tên model/URL phiên. Mã công cụ điều phối cũ đã gỡ, giữ `LICENSE` (mã cũ ở commit `2fd4801`).
- `xmcp doctor` chỉ đọc, không đọc nội dung token. K-03…K-14 trong kế hoạch vẫn là đề xuất.

## Bàn giao phiên

- Mốc trước khi nâng X-Templates lên `v3.47.0` là `50940b9` (PR #96). Sau khi chuyển thư mục, kiểm tra đường dẫn gói bằng `.venv/Scripts/python.exe -c "import xmcp; print(xmcp.__file__)"` trên Windows.
- PR #88 đã vào main ở 37d086b, kiểm thử và quét mã đạt. PR #89 ở 516f23b mở quét phụ thuộc cho mỗi PR và bổ sung kiểm thử launcher, Office vào cổng cục bộ. Bản 0.5.0 đang chờ kiểm tra phát hành.
- Kiểm Python bằng `python scripts/check_project.py`. Thêm `--desktop` để dựng và kiểm ứng dụng desktop. Xem tách biệt bài đo GPU trong launcher/README.md.
- CI chạy logic C# thuần. Phần gọi API AutoCAD cần chạy thật, ghi bằng chứng ở `docs/bang-chung/`.
- Chưa kiểm: Revit; AutoCAD ngoài 2026; Antigravity nối hub; nhiều CLI khác hãng cùng lúc; bộ conformance MCP chính thức.
- Câu hỏi cần người: 7 câu ở mục 5 của kế hoạch.
