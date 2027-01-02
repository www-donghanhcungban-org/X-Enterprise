# Nhật ký quyết định tự duyệt

> Ghi bởi `xt.py loop decide`. Phiên chính tự duyệt điểm quyết định theo tiêu chí chất lượng cuối (`LOOP-STOP-018`, ADR-0008 của khung). Người xem lại bất cứ lúc nào; đổi ý → quyết định mới ghi "thay D-NNN", không sửa mục cũ. Chủ dự án quyết đề xuất "Khi chạy thật" bằng `xt.py loop decide-prod` (mục mới), không đổi nhãn dòng cũ.

### D-001 · 2026-12-20T01:15:15+00:00 · Kiểm bảo toàn phần tử khi dọn DWG ở đâu?

- Phương án: (1) Chỉ đếm tổng sau khi lưu · (2) So handle, layout và loại trong giao dịch trước khi commit
- Chọn: So handle, layout và loại trong giao dịch trước khi commit
- Lý do (tiêu chí chất lượng cuối): T053 mất Line và thêm Polyline. So định danh bắt cả thay thế bằng phần tử cùng loại, còn có thể huỷ giao dịch.
- Đường lùi: Revert PR và tạm dừng dọn hàng loạt

### D-002 · 2026-12-20T02:25:11+00:00 · Gỡ MEP nền đã bind thế nào?

- Phương án: (1) Xoá theo layer chung · (2) Lọc theo nguồn và tên, ghi DWG mới và mở lại đối chiếu
- Chọn: Lọc theo nguồn và tên, ghi DWG mới và mở lại đối chiếu
- Lý do (tiêu chí chất lượng cuối): Mẫu chứa cửa và thiết bị chung layer. Cần bảo toàn MEP chính và tránh QSAVE thay đổi phần tử.
- Đường lùi: Bỏ bản xuất và dùng bản gốc

### D-003 · 2026-12-20T02:44:18+00:00 · Đối soát khối lượng MEP theo dữ liệu nào?

- Phương án: (1) Cộng chiều dài mọi nét trên layer MEP · (2) Đọc hình học gốc, kiểm DIM độc lập, tách cảnh báo khỏi thống kê thô
- Chọn: Đọc hình học gốc, kiểm DIM độc lập, tách cảnh báo khỏi thống kê thô
- Lý do (tiêu chí chất lượng cuối): Nét biên, DIM ghi đè và block chồng làm sai khối lượng. Kiểm theo handle, không tự loại các trường hợp nghi vấn.
- Đường lùi: Dùng lại phiên bản MepClean trước kiểm hình học

### D-004 · 2026-12-20T02:54:47+00:00 · Xử lý số thứ tự lặp giữa các mặt bằng như thế nào?

- Phương án: (1) Đếm mỗi số một lần · (2) Ghép theo tiêu đề cùng tầng, số và tọa độ sau dịch, giữ riêng cặp không duy nhất
- Chọn: Ghép theo tiêu đề cùng tầng, số và tọa độ sau dịch, giữ riêng cặp không duy nhất
- Lý do (tiêu chí chất lượng cuối): Mỗi nhánh đánh lại từ 1. Tổng mặt bằng và từng hệ dùng lại nhãn. Tránh trừ các tầng riêng dù hình học giống nhau.
- Đường lùi: Dùng lại bảng chi tiết thô và tạm bỏ báo cáo ghép

### D-005 · 2026-12-20T03:05:22+00:00 · Đếm số giá treo từ block động bằng cách nào?

- Phương án: (1) Mỗi block là một bộ · (2) Đọc hình học hiện hành và kiểm mẫu lặp, báo số cặp có điều kiện
- Chọn: Đọc hình học hiện hành và kiểm mẫu lặp, báo số cặp có điều kiện
- Lý do (tiêu chí chất lượng cuối): Một tham chiếu có thể chứa nhiều vị trí. Không suy ra quy cách thi công từ hình.
- Đường lùi: Bỏ cột cặp, giữ dữ liệu hình học

### D-006 · 2026-12-20T03:44:13+00:00 · Cô lập việc bóc nhiều dự án thế nào?

- Phương án: (1) Dùng chung cad và ghi đè kết quả · (2) projects theo mã, tách nguồn và từng lần chạy có kiểm hash
- Chọn: projects theo mã, tách nguồn và từng lần chạy có kiểm hash
- Lý do (tiêu chí chất lượng cuối): Tránh nhầm tầng, giữ nguyên DWG nguồn, phát hiện kết quả cũ và tách dữ liệu khỏi Git.
- Đường lùi: Giữ nguyên cad, bỏ lệnh điều phối và dùng báo cáo đã xuất

### D-007 · 2026-12-20T05:00:57+00:00 · Ghép khối lượng MEP giữa CAD và hồ sơ khác mẫu thế nào?

- Phương án: (1) Suy số lượng từ tên block, tổng chiều dài và vị trí dòng cố định · (2) Giữ handle, vùng, hình học, cột nguồn, tham số ghép và định mức riêng theo từng lần chạy
- Chọn: Giữ handle, vùng, hình học, cột nguồn, tham số ghép và định mức riêng theo từng lần chạy
- Lý do (tiêu chí chất lượng cuối): Phân biệt ứng viên với phần kiểm được, khóa vùng lặp, báo phần còn dư hai chiều và không tự đặt định mức.
- Đường lùi: Dùng lại lần chạy cũ và cấu hình đã lưu.

### D-008 · 2026-12-20T06:34:07+00:00 · Tổ chức hub khi bổ sung VPS và ứng dụng web?

- Phương án: (1) Gắn ứng dụng vào từng VPS · (2) Tách tài nguyên, ứng dụng và liên kết triển khai theo môi trường
- Chọn: Tách tài nguyên, ứng dụng và liên kết triển khai theo môi trường
- Lý do (tiêu chí chất lượng cuối): Hỗ trợ máy dùng chung và ứng dụng nhiều máy, phân quyền độc lập
- Đường lùi: Giữ các tuyến hiện tại, tắt tích hợp mới

### D-009 · 2026-12-20T07:04:17+00:00 · Giao việc nhỏ cho Qwen3 1.7B bằng cách nào?

- Phương án: (1) CLI cục bộ theo tác vụ, AI chính kiểm lại · (2) Dịch vụ thường trú
- Chọn: CLI cục bộ theo tác vụ, AI chính kiểm lại
- Lý do (tiêu chí chất lượng cuối): Đã có llama.cpp, tránh giữ VRAM khi chạy CAD và không mở cổng.
- Đường lùi: Khôi phục launcher cũ và model.gguf đã giữ lại.

### D-010 · 2026-12-20T07:36:54+00:00 · Qwen tra hồ sơ và hỗ trợ AI chính theo cách nào?

- Phương án: (1) Đọc lại DU-AN.md và các sheet tra cứu theo từng dự án, chọn đoạn bằng từ khóa, in nguồn từ chương trình · (2) Nạp toàn bộ hồ sơ và giữ chỉ mục embedding thường trú
- Chọn: Đọc lại DU-AN.md và các sheet tra cứu theo từng dự án, chọn đoạn bằng từ khóa, in nguồn từ chương trình
- Lý do (tiêu chí chất lượng cuối): Đã có bảng tra cứu kèm trang. Giới hạn theo dự án và mã vật tư, tránh gửi dữ liệu ngoài máy, không có chỉ mục cũ.
- Đường lùi: Dùng lại lệnh delegate và chat độc lập.

### D-011 · 2026-12-20T08:00:17+00:00 · Lưu nhớ dài hạn X-MCP và các workspace thế nào?

- Phương án: (1) Kho SQLite tách phạm vi, nội dung và FTS đóng gói bằng DPAPI CurrentUser trên Windows · (2) Ghi chung vào hub.db · (3) Giữ file tra cứu như hiện tại
- Chọn: Kho SQLite tách phạm vi, nội dung và FTS đóng gói bằng DPAPI CurrentUser trên Windows
- Lý do (tiêu chí chất lượng cuối): Người dùng yêu cầu phân cấp, cho AI trên máy đọc và cấm host lạ. Tách dữ liệu khỏi hub, dùng bản nháp có duyệt và chặn phục hồi cũ.
- Đường lùi: Ngừng nạp bộ nhớ, dùng lại hub cũ và giữ kho mã hóa riêng.

### D-012 · 2026-12-20T08:08:07+00:00 · Tích hợp Qwen tra nguồn và CAD thế nào?

- Phương án: (1) Cho model tự tạo lệnh tự do · (2) Giới hạn công cụ MCP đọc, xác thực riêng, trả trích dẫn được kiểm tra
- Chọn: Giới hạn công cụ MCP đọc, xác thực riêng, trả trích dẫn được kiểm tra
- Lý do (tiêu chí chất lượng cuối): Cô lập dự án, ngăn tác dụng phụ và không cho model tác quyền duyệt
- Đường lùi: Thu hồi quyền trợ lý và dùng tra cứu thủ công

### D-013 · 2026-12-20T08:58:53+00:00 · Dạy Qwen 4B chọn nguồn và phân loại trong X-MCP bằng cách nào?

- Phương án: (1) Ví dụ có nhãn trong ngữ cảnh, đo trước và sau trên GPU · (2) Huấn luyện lại trọng số bằng bộ dữ liệu dự án
- Chọn: Ví dụ có nhãn trong ngữ cảnh, đo trước và sau trên GPU
- Lý do (tiêu chí chất lượng cuối): Máy có GGUF chạy Vulkan, chưa có dữ liệu huấn luyện đã duyệt hay môi trường PEFT. Dùng ví dụ giả lập, chấm bằng nhãn độc lập, giữ nguyên quyền.
- Đường lùi: Khôi phục chỉ dẫn cũ trong launcher/delegate.py

### D-014 · 2026-12-20T09:12:52+00:00 · Huấn luyện Qwen 4B trên GPU 6 GB theo cách nào?

- Phương án: (1) LoRA hạng 4 lớp output chọn A B C D X, đóng băng thân GGUF · (2) Tinh chỉnh nhiều lớp với bộ trọng số mới và môi trường huấn luyện ngoài
- Chọn: LoRA hạng 4 lớp output chọn A B C D X, đóng băng thân GGUF
- Lý do (tiêu chí chất lượng cuối): Đã trích được trạng thái cuối 2560 chiều và logits bằng Vulkan cục bộ. Phạm vi giới hạn ở chọn nguồn, kiểm tra trên bộ độc lập và giữ lại model gốc.
- Đường lùi: Bỏ cấu hình adapter chọn nguồn, dùng GGUF gốc theo D-013.

### D-015 · 2026-12-20T09:26:45+00:00 · Tự chọn cách xử lý câu hỏi và kiểm tra hồi quy thế nào?

- Phương án: (1) Quy tắc rõ trước, Qwen gốc khi cần, LoRA theo yêu cầu, thêm kiểm tra launcher và Office · (2) Dùng LoRA tự động cho mọi bảng nhiều dòng
- Chọn: Quy tắc rõ trước, Qwen gốc khi cần, LoRA theo yêu cầu, thêm kiểm tra launcher và Office
- Lý do (tiêu chí chất lượng cuối): Trên 12 ca bảng 4B gốc đúng 11, LoRA đúng 9. Hai ca hỏi đường dẫn và xung đột đã tốn mỗi ca một lần nạp GPU dù có thể xử lý bằng mã.
- Đường lùi: Giữ lệnh rõ, khôi phục chọn nguồn D-014. Không đổi quyền hay tệp model.

### D-016 · 2026-12-20T10:21:55+00:00 · Chuẩn bị phát hành gói X-MCP sau 0.4.0 như thế nào?

- Phương án: (1) 0.5.0 đồng bộ hub, add-in và bộ cài, xác minh trước khi công bố · (2) Bản vá 0.4.1
- Chọn: 0.5.0 đồng bộ hub, add-in và bộ cài, xác minh trước khi công bố
- Lý do (tiêu chí chất lượng cuối): Thêm công cụ MCP và launcher, vượt phạm vi sửa lỗi. Giữ dữ liệu người dùng khi gỡ và đóng gói từ mã đã kiểm.
- Đường lùi: Giữ bản cài 0.4.0 và bản sao kho riêng, dừng trước công bố nếu chưa đủ điều kiện.

### D-017 · 2026-12-20T10:27:48+00:00 · Xử lý hai cảnh báo về phạm vi quét phụ thuộc?

- Phương án: (1) Giữ chặn cả phụ thuộc kiểm thử và công cụ, rà lại trước 15/01/2027 · (2) Tách môi trường và thay đổi tập gói ngay
- Chọn: Giữ chặn cả phụ thuộc kiểm thử và công cụ, rà lại trước 15/01/2027
- Lý do (tiêu chí chất lượng cuối): Giữ độ bao phủ khi phát hành, chấp nhận khả năng báo lỗi ở phụ thuộc gián tiếp, không bỏ qua advisory
- Đường lùi: Tách báo cáo công cụ và sản phẩm nhưng vẫn quét cả hai

### D-018 · 2026-12-20T10:38:06+00:00 · PR #88: cách xác minh lại sau vòng sửa?

- Phương án: (1) Rà độc lập lại toàn bộ bản sửa và nhánh trước khi gộp · (2) Tách phần cắt bản ra khỏi PR
- Chọn: Rà độc lập lại toàn bộ bản sửa và nhánh trước khi gộp
- Lý do (tiêu chí chất lượng cuối): Đã xử lý cả bốn phát hiện, giữ nguyên các kiểm tra quyền, dữ liệu, phiên bản và CI
- Đường lùi: Giữ PR mở và tách bản phát hành nếu chưa đủ bằng chứng

### D-019 · 2026-12-20T10:42:21+00:00 · PR #88: xử lý hai hồi quy ở truy vấn mở rộng?

- Phương án: (1) Trả documentId từ bridge và giới hạn riêng lượt tra bộ nhớ · (2) Bắt buộc lưu trước và chia nhỏ mọi truy vấn
- Chọn: Trả documentId từ bridge và giới hạn riêng lượt tra bộ nhớ
- Lý do (tiêu chí chất lượng cuối): Dùng cùng định danh với FindDocument, giữ tra nguồn cho câu hỏi nhiều mã
- Đường lùi: Giữ tương thích với bridge cũ qua trường filename, dừng đếm nếu khác tài liệu

### D-020 · 2026-12-20T15:24:24+00:00 · Duyệt PLAN-harden kiểm tra phát hành sau #88?

- Phương án: (1) Mở quét phụ thuộc cho mỗi PR, xác minh lại bằng chứng theo nhóm rồi kiểm tra công bố · (2) Chỉ ghi nhận các yêu cầu còn mở
- Chọn: Mở quét phụ thuộc cho mỗi PR, xác minh lại bằng chứng theo nhóm rồi kiểm tra công bố
- Lý do (tiêu chí chất lượng cuối): Quét cả thay đổi công cụ và tệp nguồn, giữ các cổng hiện có và chữ ký cuối
- Đường lùi: Hoàn nguyên từng PR nếu có lỗi, giữ bản 0.4.0

### D-021 · 2026-12-21T04:37:32+00:00 · Tổ chức giao diện X-Enterprise theo cách nào?

- Phương án: (1) Giữ tổ ong và thêm nhãn · (2) Trang chủ cố định theo tác vụ, lối tắt và bộ lọc
- Chọn: Trang chủ cố định theo tác vụ, lối tắt và bộ lọc
- Lý do (tiêu chí chất lượng cuối): Giảm bước mở dự án, nhìn thấy thao tác trước khi chạy và tách máy chủ khỏi trợ lý cục bộ. Kiểm qua Edge bằng dữ liệu mẫu.
- Đường lùi: Dựng lại launcher từ phiên bản trước. Cấu hình dự án và đường dẫn ứng dụng giữ nguyên.

### D-022 · 2026-12-21T05:49:38+00:00 · Cô lập dữ liệu X-Enterprise khi thử nghiệm nhiều dự án

- Phương án: (1) Dùng chung kho và tool cũ · (2) Kho xe.db riêng và chỉ mở tool theo dự án
- Chọn: Kho xe.db riêng và chỉ mở tool theo dự án
- Lý do (tiêu chí chất lượng cuối): Các tool toàn cục chưa có quyền theo dự án. Dùng lại Store và xác thực HTTP, giữ nguyên hub cũ.
- Đường lùi: Dừng máy chủ thử nghiệm, khởi động lại xmcp serve với hub.db cũ

### D-023 · 2026-12-21T07:41:39+00:00 · Cho phép gói pathspec (MPL-2.0) trong môi trường dev khi kiểm license?

- Phương án: (1) Cấm mọi license ngoài allowlist, bỏ mypy · (2) Ngoại lệ có hạn cho pathspec vì chỉ là công cụ dev gián tiếp, không đóng gói
- Chọn: Ngoại lệ có hạn cho pathspec vì chỉ là công cụ dev gián tiếp, không đóng gói
- Lý do (tiêu chí chất lượng cuối): Đúng và an toàn: MPL-2.0 chỉ ràng buộc tệp của chính gói, không lây sang mã dự án, không phân phối. Bỏ mypy làm giảm chất lượng kiểm kiểu.
- Đường lùi: Xoá mục pathspec ở license-policy.json và thay mypy bằng công cụ khác

### D-024 · 2026-12-22T21:30:29+00:00 · Dùng nền tảng nào cho ứng dụng desktop không dựa trên web?

- Phương án: (1) Avalonia 12 trên .NET 10 · (2) WPF hoặc WinUI 3 · (3) Rust với Slint hoặc egui
- Chọn: Avalonia 12 trên .NET 10
- Lý do (tiêu chí chất lượng cuối): Dùng lại nguyên văn lõi C# của X-Typing, tự vẽ được giao diện riêng, kiểm cửa sổ được trên CI Linux. Chi tiết ở ADR-0005.
- Đường lùi: Xóa desktop/ và các bước CI tương ứng. AI-Launch không đổi.

### D-025 · 2026-12-22T21:30:49+00:00 · Đưa X-Typing vào ứng dụng desktop bằng cách nào?

- Phương án: (1) Chép nguyên văn sáu tệp lõi, ghim commit và mã băm · (2) Git submodule tới repo X-typing · (3) Chỉ dựa vào ứng dụng X-Typing đang chạy trên máy
- Chọn: Chép nguyên văn sáu tệp lõi, ghim commit và mã băm
- Lý do (tiêu chí chất lượng cuối): Clone và CI không cần bước thêm, máy kiểm được tệp chưa bị sửa tay, vẫn gõ được khi X-Typing chưa mở. Tự nhường khi X-Typing đang chạy.
- Đường lùi: Chọn chế độ Tắt trong Cài đặt, hoặc xóa XTyping.Core và thư mục Typing.

### D-026 · 2026-12-22T22:00:36+00:00 · Cập nhật lõi X-Typing khi bản 1.5.0 còn nằm ở PR #14 chưa merge?

- Phương án: (1) Ghim commit 6dfe3f3 của PR #14 · (2) Chờ PR #14 merge rồi mới đồng bộ
- Chọn: Ghim commit 6dfe3f3 của PR #14
- Lý do (tiêu chí chất lượng cuối): Chủ dự án yêu cầu cập nhật và đây là thay đổi duy nhất so với bản đang ghim. Nguồn vẫn ghim theo commit và mã băm, test desktop đạt.
- Đường lùi: Checkout 836b1cf ở X-typing, chạy lại scripts/sync_xtyping.py và hoàn nguyên phần nối.

### D-027 · 2026-12-22T22:09:25+00:00 · Đưa phần nào của X-Typing 1.6.0 (PR #16, chưa merge) vào ứng dụng desktop?

- Phương án: (1) Lõi và phần soát câu bằng thống kê trong máy, tắt sẵn · (2) Toàn bộ, gồm hỏi AI bên ngoài, nhật ký và gửi báo cáo · (3) Chỉ lõi ghép chữ, không soát câu
- Chọn: Lõi và phần soát câu bằng thống kê trong máy, tắt sẵn
- Lý do (tiêu chí chất lượng cuối): Ứng dụng cam kết chỉ nối tới máy này. Phần gọi AI và nhật ký dựa vào .NET Framework, DPAPI và gửi chữ đang gõ ra ngoài. Phần thống kê không cần mạng và đã được đo ở X-typing.
- Đường lùi: Tắt Soát cả câu trong Cài đặt, hoặc đồng bộ lại từ cde0de0 và hoàn nguyên phần nối.

### D-028 · 2026-12-22T23:18:50+00:00 · Đặt trình duyệt tệp nhiều tab ở đâu và đổi tên ứng dụng desktop thế nào?

- Phương án: (1) Trang Tệp trong ứng dụng Avalonia, hiển thị Explorer, tệp chạy X-Explorer.exe · (2) Trang trong AI-Launch, mở API tệp qua HTTP cục bộ · (3) Ứng dụng riêng tên Explorer.exe
- Chọn: Trang Tệp trong ứng dụng Avalonia, hiển thị Explorer, tệp chạy X-Explorer.exe
- Lý do (tiêu chí chất lượng cuối): Chủ dự án yêu cầu tên Explorer và mọi tính năng chạy trong ứng dụng của dự án. Không phải mở API xoá tệp qua HTTP. Tên tệp chạy không trùng tiến trình của Windows.
- Đường lùi: Hoàn nguyên PR. Thư mục dữ liệu và không gian tên không đổi nên không mất hội thoại.

### D-029 · 2026-12-23T00:01:08+00:00 · Bộ máy giọng đọc và nhân bản giọng Việt, Anh nào chạy được trên GPU 6 GB?

- Phương án: (1) VieNeu-TTS v3 Turbo, máy nghe lại bằng Whisper large-v3-turbo · (2) VoxCPM2 · (3) F5-TTS-VN hoặc viXTTS · (4) Dịch vụ giọng trên mạng
- Chọn: VieNeu-TTS v3 Turbo, máy nghe lại bằng Whisper large-v3-turbo
- Lý do (tiêu chí chất lượng cuối): Giấy phép Apache-2.0 và MIT dùng được cho công việc, đọc cả hai ngôn ngữ, chỉ cần 0,7 GB bộ nhớ GPU, mẫu giọng không rời máy. Các lựa chọn khác vướng giấy phép, bộ nhớ hoặc phải gửi giọng ra ngoài.
- Đường lùi: Xoá %LOCALAPPDATA%/XMCP/voice và hoàn nguyên PR. Hub không phụ thuộc phần này.

### D-030 · 2026-12-23T00:01:14+00:00 · Dùng X-Studio thế nào để dựng video hướng dẫn mà không sửa repo đó?

- Phương án: (1) Chạy bằng môi trường của X-Studio, dùng lại phần thời lượng, phụ đề, FFmpeg và tự vẽ hình bằng Pillow · (2) Sửa thẳng thẻ cảnh trong X-Studio · (3) Remotion hoặc trình duyệt để vẽ hoạt cảnh
- Chọn: Chạy bằng môi trường của X-Studio, dùng lại phần thời lượng, phụ đề, FFmpeg và tự vẽ hình bằng Pillow
- Lý do (tiêu chí chất lượng cuối): X-Studio là repo riêng, dự án này chỉ quản lý đường dẫn và cách chạy. Thẻ cảnh có sẵn là ảnh tĩnh nên phải tự vẽ máy quay, con trỏ và phụ đề. Không thêm Node hay Chromium.
- Đường lùi: Hoàn nguyên PR. X-Studio không đổi.

### D-031 · 2026-12-23T00:01:22+00:00 · Đặt tính năng giọng và video ở đâu trong ứng dụng?

- Phương án: (1) Trang Studio trong Explorer, gọi lệnh Python ở nền qua luồng JSON · (2) Ứng dụng riêng · (3) Trang trong AI-Launch qua HTTP cục bộ
- Chọn: Trang Studio trong Explorer, gọi lệnh Python ở nền qua luồng JSON
- Lý do (tiêu chí chất lượng cuối): Chủ dự án yêu cầu mọi tính năng chạy trong ứng dụng của dự án. Gọi tiến trình nền không mở cổng mạng, dừng giữa chừng thì xoá được trọn phần dở dang.
- Đường lùi: Hoàn nguyên phần desktop, các lệnh Python vẫn dùng được.

### D-033 · 2026-12-23T07:59:04+00:00 · Đưa X-Launch vào ứng dụng desktop bằng cách nào

- Phương án: (1) Module mã riêng trong desktop, hiện thành một trang, dùng chung config.json cũ · (2) Nhúng giao diện web cũ bằng WebView · (3) Tệp cấu hình mới, chuyển dữ liệu một lần
- Chọn: Module mã riêng trong desktop, hiện thành một trang, dùng chung config.json cũ
- Lý do (tiêu chí chất lượng cuối): Chủ dự án yêu cầu X-Launch là một module của X-Enterprise. Dùng chung cấu hình nên chuyển dần được, không mất dữ liệu. Chi tiết ở docs/adr/0008.
- Đường lùi: Xoá thư mục Launch và phần nối, bản X-Launch riêng vẫn dùng nguyên cấu hình.

### D-034 · 2026-12-23T09:25:56+00:00 · Nhận ra nhánh đã merge và xoá thế nào cho an toàn

- Phương án: (1) Hỏi Git (ancestor) và PR đã merge trên GitHub, không chắc thì giữ, kiểm lại ngay trước khi xoá, hỏi hai bước · (2) Chỉ dùng git branch --merged · (3) Tự xoá sau khi merge
- Chọn: Hỏi Git (ancestor) và PR đã merge trên GitHub, không chắc thì giữ, kiểm lại ngay trước khi xoá, hỏi hai bước
- Lý do (tiêu chí chất lượng cuối): PR squash không có trong lịch sử main nên git branch --merged bỏ sót gần hết; tự xoá thì mất tệp ngoài Git như .env
- Đường lùi: Gỡ thư mục desktop/XEnterprise/Cleanup và nút ở ProjectList

### D-035 · 2026-12-23T11:30:34+00:00 · Bộ cài đưa X-Launch mới tới người dùng thế nào khi máy còn lối tắt của bản cũ?

- Phương án: (1) Mang ứng dụng desktop, Start và xmcp launcher open mở trang X-Launch của nó, giữ tệp bản cũ cho lối tắt đã ghim, mỗi thư mục dữ liệu chỉ một cửa sổ · (2) Thay hẳn bản cũ và bỏ tệp X-Launch.exe · (3) Hai bộ cài riêng
- Chọn: Mang ứng dụng desktop, Start và xmcp launcher open mở trang X-Launch của nó, giữ tệp bản cũ cho lối tắt đã ghim, mỗi thư mục dữ liệu chỉ một cửa sổ
- Lý do (tiêu chí chất lượng cuối): Lối tắt đã ghim không chết, và hai mục Start không mở ra hai cửa sổ ghi đè cài đặt của nhau. Đổi lại bộ cài lớn thêm khoảng 50 MB
- Đường lùi: Bỏ dòng desktop trong installer/xmcp.iss và bước 5 của scripts/build-installer.py

### D-036 · 2026-12-23T14:24:09+00:00 · Gỡ bản X-Launch riêng thế nào để lối tắt cũ đã ghim vẫn chạy

- Phương án: (1) Gỡ mã backend và giao diện web, thay tệp chạy cũ bằng một tệp nhỏ chuyển lời gọi sang ứng dụng desktop · (2) Gỡ hẳn, để lối tắt cũ hỏng và nhắc người dùng tạo lại · (3) Giữ bản riêng thêm một thời gian
- Chọn: Gỡ mã backend và giao diện web, thay tệp chạy cũ bằng một tệp nhỏ chuyển lời gọi sang ứng dụng desktop
- Lý do (tiêu chí chất lượng cuối): Ứng dụng mới đã làm đủ việc và dùng cùng tham số, nên bỏ được khoảng 3.700 dòng mà không lối tắt nào hỏng. Giữ hai bản thì hai nơi cùng ghi một tệp cấu hình.
- Đường lùi: Lấy lại launcher/backend, launcher/ui, launcher/smoke.py từ commit fd0af0c

### D-037 · 2026-12-23T14:52:15+00:00 · Chuyển nốt máy chủ VPS và trợ lý hồ sơ vào ứng dụng desktop bằng cách nào

- Phương án: (1) Trang riêng trong X-Launch cho từng máy chủ và cho trợ lý hồ sơ, trợ lý gọi launcher.knowledge qua JSON như Studio gọi bộ máy giọng · (2) Giữ cách mở trong terminal, chỉ thêm nút · (3) Đưa trợ lý hồ sơ vào trang Trò chuyện
- Chọn: Trang riêng trong X-Launch cho từng máy chủ và cho trợ lý hồ sơ, trợ lý gọi launcher.knowledge qua JSON như Studio gọi bộ máy giọng
- Lý do (tiêu chí chất lượng cuối): Người dùng yêu cầu chuyển nốt. Dùng lại lõi tra cứu và kiểm quyền đã có, không viết lại bằng C#. Hỏi hồ sơ là từng câu độc lập và không lưu ra đĩa, khác hội thoại ở trang Trò chuyện. Mở SSH kèm Qwen nay được chuyển, thay cho phần không chuyển ghi ở ADR-0008.
- Đường lùi: Bỏ hai trang mới, dòng công cụ lại mở terminal như trước

### D-038 · 2026-12-24T01:47:01+00:00 · BASE-GATE-009 đòi người duyệt khi sửa cấu hình cổng, repo chỉ có một người bảo trì. Xử lý thế nào?

- Phương án: (1) Miễn có hạn 6 tháng, giữ CI bắt buộc và lượt rà độc lập cho PR chạm workflow, hook · (2) Bật CODEOWNERS bắt chủ repo duyệt · (3) Để mục mở
- Chọn: Miễn có hạn 6 tháng, giữ CI bắt buộc và lượt rà độc lập cho PR chạm workflow, hook
- Lý do (tiêu chí chất lượng cuối): Chủ dự án chọn trong phiên ngày 2026-12-24. Một người bảo trì không tự duyệt được PR của mình nên CODEOWNERS làm kẹt mọi PR cấu hình.
- Đường lùi: Bỏ dòng miễn ở BASE-GATE-009, thêm CODEOWNERS và bật require_code_owner_review khi có người duyệt thứ hai

### D-039 · 2026-12-24T01:47:15+00:00 · Hub trên Windows đọc git của repo nằm trong WSL bằng cách nào? (ghi lại D-032 ngày 2026-12-23, mục này chưa vào main)

- Phương án: (1) Git của Windows kèm safe.directory cho đúng đường dẫn đã đăng ký · (2) Git bên trong distro qua wsl.exe --exec với tham số cố định
- Chọn: Git bên trong distro qua wsl.exe --exec với tham số cố định
- Lý do (tiêu chí chất lượng cuối): Đúng trước: trên repo thật, cách 1 đếm 24 tệp sửa trong 2,1 giây, cách 2 đếm đúng 8 trong 0,16 giây. Không đụng cấu hình git của người dùng, không nới kiểm tra chủ sở hữu.
- Đường lùi: Hoàn nguyên PR #117, prime trở lại báo không đọc được repo trong WSL

### D-040 · 2026-12-24T08:14:13+00:00 · Các phát hiện mức thấp còn lại trước 0.5.0 (torch của phần giọng nói, ba kiểm tra chưa bắt buộc ở ruleset, lỗi nhỏ add-in, launcher, chuỗi cung ứng) xử lý thế nào?

- Phương án: (1) Chấp nhận có chủ và hạn 2027-01-24, ghi sổ rà; sửa sau 0.5.0 · (2) Sửa hết trước khi ký 0.5.0
- Chọn: Chấp nhận có chủ và hạn 2027-01-24, ghi sổ rà; sửa sau 0.5.0
- Lý do (tiêu chí chất lượng cuối): Không mục nào làm sai hay mất dữ liệu trong đường dùng thường; torch: kho chỉ tải onnx/safetensors/npz ghim mã băm, không nạp checkpoint pickle; sửa gấp nhiều nơi trước phát hành tăng rủi ro hồi quy
- Đường lùi: Đổi trạng thái dòng AUD tương ứng về mở rồi sửa bằng PR riêng

### D-041 · 2026-12-26T07:16:17+00:00 · Duyệt PLAN-harden-handoff và cách ghi bằng chứng?

- Phương án: (1) Thêm check_name, giữ cmd cũ · (2) Chỉ dùng cmd
- Chọn: Thêm check_name, giữ cmd cũ
- Lý do (tiêu chí chất lượng cuối): Tên bài kiểm và mã thoát đủ cho bàn giao, không thay đổi hook
- Đường lùi: Bỏ trường nhập mới, giữ định dạng lưu cũ

### D-042 · 2026-12-26T12:02:01+00:00 · Audit 26-12: sửa hạn khóa và hướng dẫn cấp quyền?

- Phương án: (1) Kiểm hạn khi tra trong giao dịch, giữ payload gốc và sửa tài liệu · (2) Chỉ dọn khi ghi khóa khác
- Chọn: Kiểm hạn khi tra trong giao dịch, giữ payload gốc và sửa tài liệu
- Lý do (tiêu chí chất lượng cuối): Khóa hết hạn phải dùng lại được kể cả khi kho ít hoạt động. Giữ tương thích dữ liệu.
- Đường lùi: Hoàn tác thay đổi tra khóa và tài liệu, không đổi schema

### D-043 · 2026-12-26T13:08:45+00:00 · Xử lý cảnh báo PyTorch và Pillow ngày 26-12

- Phương án: (1) Nâng torch 2.16 CUDA 13.2, quét cả bản gốc, chặn ImageMath trong mã · (2) Giữ torch 2.8 theo extra cuda của VieNeu
- Chọn: Nâng torch 2.16 CUDA 13.2, quét cả bản gốc, chặn ImageMath trong mã
- Lý do (tiêu chí chất lượng cuối): Máy hỗ trợ CUDA 13.2. Đã thử đọc và nghe trên GPU. Pillow 13.0.0 chưa có bản vá phát hành, giữ ngoại lệ có hạn.
- Đường lùi: Hoàn tác PR và ngừng dùng runtime cũ có lỗ hổng cho đến khi có bản thay thế.

### D-044 · 2026-12-26T15:22:22+00:00 · Giới hạn nguồn tải giọng đọc và đối chiếu cảnh báo còn trỏ khóa cũ

- Phương án: (1) Ghi nguồn từng gói khi khóa, chỉ thêm hai trang wheel CUDA khi cài · (2) Tìm tất cả gói trên cả hai kho
- Chọn: Ghi nguồn từng gói khi khóa, chỉ thêm hai trang wheel CUDA khi cài
- Lý do (tiêu chí chất lượng cuối): Giữ nguyên 84 phiên bản và 1489 mã băm, kiểm được nguồn và hạn chế tìm chéo kho.
- Đường lùi: Hoàn tác PR nguồn gói, giữ PyTorch đã vá ở D-043.

### D-045 · 2026-12-26T15:54:12+00:00 · Tích hợp Bloodshot vào X-Studio thế nào?

- Phương án: (1) Xuất MP4 thành dự án độc lập bằng CLI Linux qua WSL hoặc Linux trực tiếp · (2) Thay bộ dựng hiện có bằng bản Windows thử nghiệm
- Chọn: Xuất MP4 thành dự án độc lập bằng CLI Linux qua WSL hoặc Linux trực tiếp
- Lý do (tiêu chí chất lượng cuối): Bản 0.1.1 chạy thật trên Ubuntu, giữ nguyên giọng đọc và video gốc, chỉ gọi khi yêu cầu
- Đường lùi: Bỏ lệnh xuất bloodshot, các bài và MP4 vẫn dùng được

### D-046 · 2026-12-26T17:13:15+00:00 · Ưu tiên cải tiến nào sau rà ngày 27/12?

- Phương án: (1) Giữ MP4, quản lý phần xuất dở, thử lại và bảo toàn tab ngay trong PR Studio · (2) Đổi toàn bộ giao diện và thêm công cụ ngoài
- Chọn: Giữ MP4, quản lý phần xuất dở, thử lại và bảo toàn tab ngay trong PR Studio
- Lý do (tiêu chí chất lượng cuối): Hai lỗi gián đoạn, cảnh báo mất nhanh và thao tác liên trang có đường tái hiện. Tái dùng tiến trình, điều khiển và test đã có.
- Đường lùi: Hoàn tác các commit sửa trong PR 162, giữ các tệp đã xuất.

### D-047 · 2026-12-26T22:45:28+00:00 · Duyệt PLAN-harden 0.6.0 đồng bộ hub, Desktop và add-in?

- Phương án: (1) 0.6.0, đồng bộ phiên bản, kiểm bộ cài và cổng phát hành · (2) 0.5.1 chỉ phát hành bản vá
- Chọn: 0.6.0, đồng bộ phiên bản, kiểm bộ cài và cổng phát hành
- Lý do (tiêu chí chất lượng cuối): Có chức năng Studio mới và bản vá, test yêu cầu đồng bộ phiên bản
- Đường lùi: Giữ v0.5.0 và bộ cài cũ trên GitHub

### D-048 · 2026-12-26T23:07:19+00:00 · Cập nhật 0.6.0 trên Windows thế nào?

- Phương án: (1) Bật theo lựa chọn, kiểm và tải từ GitHub, xác minh SHA-256, chạy lúc thoát tự nguyện. Có nút thủ công. · (2) Chỉ mở trang tải bản mới
- Chọn: Bật theo lựa chọn, kiểm và tải từ GitHub, xác minh SHA-256, chạy lúc thoát tự nguyện. Có nút thủ công.
- Lý do (tiêu chí chất lượng cuối): Đúng yêu cầu tự động và thủ công, không ngắt tác vụ hoặc tự khởi động lại máy.
- Đường lùi: Tắt cập nhật, giữ cài thủ công.

### D-049 · 2026-12-27T00:02:17+00:00 · Kết nối AI đa nhà cung cấp cho Trò chuyện?

- Phương án: (1) API Chat Completions, URL chọn sẵn hoặc riêng, khóa trong phiên · (2) Cài và gọi CLI từng hãng
- Chọn: API Chat Completions, URL chọn sẵn hoặc riêng, khóa trong phiên
- Lý do (tiêu chí chất lượng cuối): Dùng chung giao thức, tách lịch sử theo đích, giữ LM Studio mặc định, tránh shell và phụ thuộc mới
- Đường lùi: Gỡ bộ chọn và API, giữ lịch sử cục bộ

### D-050 · 2026-12-27T00:05:59+00:00 · Lưu khóa API một lần theo yêu cầu mới?

- Phương án: (1) Windows DPAPI CurrentUser, entropy theo URL gốc · (2) Chỉ lưu trong phiên
- Chọn: Windows DPAPI CurrentUser, entropy theo URL gốc
- Lý do (tiêu chí chất lượng cuối): Nhập một lần, không lưu rõ, không dùng chung khóa giữa các đích
- Đường lùi: Xóa khóa và tắt mục API

### D-051 · 2026-12-28T02:41:22+00:00 · Duyệt sửa sau rà soát X-Enterprise và X-Typing ngày 28/12?

- Phương án: (1) Cô lập môi trường bộ gõ, bảo vệ đồng bộ, chặn phản hồi sai và giới hạn hoạt động theo mô-đun · (2) Chỉ đổi giao diện và giữ logic chạy hiện tại
- Chọn: Cô lập môi trường bộ gõ, bảo vệ đồng bộ, chặn phản hồi sai và giới hạn hoạt động theo mô-đun
- Lý do (tiêu chí chất lượng cuối): Ứng dụng con đang nhận biến môi trường không cần thiết, đồng bộ có thể ghi dở, mô-đun ngoài chat gọi API khi khởi động. Sửa kèm kiểm thử và giữ cơ chế cập nhật có ký.
- Đường lùi: Hoàn tác theo từng nhóm. Giữ nguyên khóa DPAPI và bộ lõi đã ghim.

### D-052 · 2026-12-28T03:07:15+00:00 · Đồng bộ lõi X-Typing hằng ngày thế nào khi CI chỉ có quyền đọc?

- Phương án: (1) Đồng bộ vào thư mục làm việc CI, chạy bộ kiểm Windows và lưu bản vá đúng commit · (2) Cho workflow quyền ghi để tự đẩy nhánh và mở PR
- Chọn: Đồng bộ vào thư mục làm việc CI, chạy bộ kiểm Windows và lưu bản vá đúng commit
- Lý do (tiêu chí chất lượng cuối): SECURITY.md và test_least_privilege_workflows_and_processes giới hạn contents: read. Người dùng yêu cầu giữ nguyên quyền. Không chạy mã mới với quyền ghi hoặc sửa ngưỡng kiểm tra.
- Đường lùi: Dừng lịch kiểm, vẫn có thể đồng bộ từ nguồn chính bằng scripts/sync_xtyping.py

### D-053 · 2026-12-28T07:24:59+00:00 · Xử lý lỗi hoàn tác API và hướng dẫn nâng cấp trước khi ký 0.6.0?

- Phương án: (1) Giữ bản gốc khi trạng thái API bất thường, sửa hướng dẫn, ghi nguồn và kiểm lại bản dựng · (2) Hoãn đến bản sau
- Chọn: Giữ bản gốc khi trạng thái API bất thường, sửa hướng dẫn, ghi nguồn và kiểm lại bản dựng
- Lý do (tiêu chí chất lượng cuối): Hai lỗi đã đối chiếu độc lập. Tránh mất câu trả lời và xác minh nhầm bộ cài. Chỉ ký sau khi kiểm lại bản dựng.
- Đường lùi: Giữ bản phát hành 0.5.0 và gỡ bản ứng viên nếu kiểm thử không đạt

### D-054 · 2026-12-28T08:41:26+00:00 · Bảo vệ dữ liệu khi hai cửa sổ Studio làm việc đồng thời như thế nào?

- Phương án: (1) Giữ chỗ tên đầu ra xuyên tiến trình, kiểm phiên bản khi lưu bài và giới hạn môi trường công cụ xuất · (2) Tắt mở Studio độc lập
- Chọn: Giữ chỗ tên đầu ra xuyên tiến trình, kiểm phiên bản khi lưu bài và giới hạn môi trường công cụ xuất
- Lý do (tiêu chí chất lượng cuối): Hai bài trùng đầu ra và một bài sửa bản cũ đều làm mất kết quả. Tiến trình con nhận biến khóa giả. Cần giữ tính năng chạy riêng và giữ cả hai bản khi xung đột.
- Đường lùi: Giữ bản phát hành 0.5.0 nếu ứng viên không vượt cổng.

### D-055 · 2026-12-28T08:54:53+00:00 · Xử lý các điểm nhẹ còn lại trước khi ký 0.6.0?

- Phương án: (1) Theo dõi đến 15/01/2027 và giữ điều kiện ký trên bản đã gộp · (2) Đổi khung và luồng cập nhật trong cùng bản sửa Studio
- Chọn: Theo dõi đến 15/01/2027 và giữ điều kiện ký trên bản đã gộp
- Lý do (tiêu chí chất lượng cuối): D-054 xử lý mất dữ liệu và rò biến môi trường. Sai khác CRLF đã đối chiếu bằng blob, nhãn mở thư mục và việc tải lại bộ cài không làm sai nội dung. Giao X-Enterprise xử lý riêng.
- Đường lùi: Dừng ký nếu có bằng chứng ảnh hưởng an toàn hoặc toàn vẹn.

### D-056 · 2026-12-28T11:39:17+00:00 · Nên triển khai tầm nhìn X-Enterprise theo thứ tự nào?

- Phương án: (1) Bảo toàn đường nâng cấp, kiểm chứng đối soát bản vẽ và Excel trên một máy rồi mới mở rộng tự động hóa và cộng tác · (2) Xây đồng loạt toàn bộ mô-đun và chuyển lõi sang Rust trước khi thử nghiệp vụ
- Chọn: Bảo toàn đường nâng cấp, kiểm chứng đối soát bản vẽ và Excel trên một máy rồi mới mở rộng tự động hóa và cộng tác
- Lý do (tiêu chí chất lượng cuối): Bộ cập nhật 0.6.0 chỉ nhận tên cũ. Đã có công cụ ghép đơn MEP, desktop và hub để đo giá trị trên dữ liệu mẫu. Thử theo từng lát giới hạn rủi ro mất nguồn, sai số và chi phí viết lại.
- Đường lùi: Giữ nguyên ứng viên 0.6.0, tách các thay đổi theo PR. Nếu thí điểm chưa đạt, giữ luồng kiểm thủ công và điều chỉnh mốc sau theo bằng chứng.

### D-057 · 2026-12-28T12:08:12+00:00 · Sau lần quét 1a59cb0, ưu tiên phát hành, sửa tính toàn vẹn hay thử đối soát MEP?

- Phương án: (1) Sửa các lỗi có thể làm mất dữ liệu và ghi CAD sai trước, kiểm lại trên ứng viên mới, rồi thực hiện T-104 đến T-113 theo D-056 · (2) Đi tiếp theo lịch trình diễn cũ và xử lý các lỗi đã phát hiện ở đợt kế
- Chọn: Sửa các lỗi có thể làm mất dữ liệu và ghi CAD sai trước, kiểm lại trên ứng viên mới, rồi thực hiện T-104 đến T-113 theo D-056
- Lý do (tiêu chí chất lượng cuối): Bốn tình huống tái hiện trên dữ liệu giả và bốn đường lỗi C# được đối chiếu độc lập. Chữ ký cũ chỉ gắn với ứng viên cũ. Giữ các thử nghiệm độc lập khi thiếu máy Windows, hoãn công bố đến khi đủ bằng chứng.
- Đường lùi: Giữ nguyên hai gói và hồ sơ 0.6.0, giữ 0.5.0 để quay lui. Có thể thu hẹp bản thử về đọc và đối chiếu thủ công.

### D-058 · 2026-12-29T02:53:02+00:00 · Xử lý G7 sau khi gộp 177 đến 182 thế nào?

- Phương án: (1) Rà thay đổi, đồng bộ kế hoạch theo Gate thật và kiểm lại trên main · (2) Chờ đến cuối đợt 0.7 mới rà lại
- Chọn: Rà thay đổi, đồng bộ kế hoạch theo Gate thật và kiểm lại trên main
- Lý do (tiêu chí chất lượng cuối): Tránh giao lại việc đã gộp. Giữ nguyên chặn phát hành và chờ xác nhận cho cờ D-057.
- Đường lùi: Mở lại mục tương ứng khi kiểm thử phát hiện hồi quy.

### D-059 · 2026-12-29T04:49:41+00:00 · Công bố v0.6.0 qua workflow bằng quyền nào?

- Phương án: (1) Token ngắn hạn chỉ ở job phát hành sau G7 · (2) Khóa ghi dài hạn riêng
- Chọn: Token ngắn hạn chỉ ở job phát hành sau G7
- Lý do (tiêu chí chất lượng cuối): Chỉ workflow_dispatch trên main, job ghi không checkout hay thực thi mã ứng viên, kiểm CI và digest, không lưu khóa
- Đường lùi: Gỡ workflow release và khôi phục chính sách chỉ đọc toàn bộ

### D-060 · 2026-12-29T07:47:41+00:00 · Thử nâng cấp 0.7 và kiểm lại lỗi tiêu điểm ở đâu?

- Phương án: (1) Máy Windows dùng một lần trên GitHub Actions với dữ liệu giả và bộ cài kiểm SHA-256 · (2) Cài đè máy phát triển
- Chọn: Máy Windows dùng một lần trên GitHub Actions với dữ liệu giả và bộ cài kiểm SHA-256
- Lý do (tiêu chí chất lượng cuối): Máy phát triển có dữ liệu thật. Lỗi tiêu điểm chỉ ghi nhận trên CI. Giữ kiểm tra nhấp chuột và đợi trạng thái giao diện.
- Đường lùi: Dừng job, giữ bản 0.6.0

### D-061 · 2026-12-29T12:53:51+00:00 · Xử lý hai ngoại lệ còn lại sau PR 196 thế nào?

- Phương án: (1) Giữ kiểm tra NuGet nghiêm ngặt và theo dõi lỗi LaunchTests với bằng chứng khởi động mới · (2) Đóng cả hai vì CI lần này đã đạt
- Chọn: Giữ kiểm tra NuGet nghiêm ngặt và theo dõi lỗi LaunchTests với bằng chứng khởi động mới
- Lý do (tiêu chí chất lượng cuối): Một lượt CI đạt không loại trừ cảnh báo mới hay lỗi khởi động hiếm. Giữ hạn và chủ của cả hai mục.
- Đường lùi: Rà lại khi tái hiện được hoặc có biện pháp phòng ngừa đã kiểm.

### D-062 · 2026-12-29T12:54:40+00:00 · Xử lý phát hiện sau rà #196 thế nào?

- Phương án: (1) Kiểm allowlist SPDX, chỉ chấp nhận BSD-2-Clause cho Markdig 1.8.0 theo nuspec, kiểm dữ liệu con và sửa hướng dẫn · (2) Chỉ đối chiếu contentHash và tên license
- Chọn: Kiểm allowlist SPDX, chỉ chấp nhận BSD-2-Clause cho Markdig 1.8.0 theo nuspec, kiểm dữ liệu con và sửa hướng dẫn
- Lý do (tiêu chí chất lượng cuối): UNKNOWN lọt qua khi khớp contentHash. ANGLE kèm LICENSE BSD ba điều khoản, xunit.abstractions trỏ tới giấy phép Apache 2.0. Giới hạn Markdig theo đúng phiên bản.
- Đường lùi: Gỡ mục theo phiên bản khi đổi phụ thuộc, giữ kiểm tra bắt buộc.

### D-065 · 2026-12-30T04:07:23+00:00 · Duyệt PLAN-harden-mep cho M5 và M6 trong T-128?

- Phương án: (1) Thử riêng từng phần trên dữ liệu mẫu, sửa lỗi xuất và quyền theo ca tái hiện, giữ T-128 mở · (2) Đợi có Revit 2024 rồi thử chung toàn bộ
- Chọn: Thử riêng từng phần trên dữ liệu mẫu, sửa lỗi xuất và quyền theo ca tái hiện, giữ T-128 mở
- Lý do (tiêu chí chất lượng cuối): Xlsx.Write mở thẳng tệp đích bằng FileMode.Create sau khi chọn tên. Có thể kiểm ngay việc bảo toàn báo cáo AutoCAD và quyền đọc dự án khi đang truy vấn trên Windows.
- Đường lùi: Hoàn tác từng PR, tạm dừng xuất đồng thời và giữ nguyên các tệp đã có.

### D-067 · 2026-12-30T12:26:33+00:00 · Chuẩn Layer khi phát hành X-MEP?

- Phương án: (1) Giữ mẫu dự án, chặn xung đột khi gộp và kiểm lại DWG · (2) Ghi đè Layer theo mẫu chung
- Chọn: Giữ mẫu dự án, chặn xung đột khi gộp và kiểm lại DWG
- Lý do (tiêu chí chất lượng cuối): Giữ nét thiết kế và tránh mất thuộc tính khi clone
- Đường lùi: Quay lại xuất từng Sheet độc lập

### D-068 · 2026-12-30T13:06:55+00:00 · Khổ và nét in X-MEP?

- Phương án: (1) A3 mặc định, A0–A4 tùy chọn, giữ được mẫu gốc, cảnh báo vừa trang · (2) Ép mọi bản vẽ về A3 và đổi đồng loạt nét
- Chọn: A3 mặc định, A0–A4 tùy chọn, giữ được mẫu gốc, cảnh báo vừa trang
- Lý do (tiêu chí chất lượng cuối): Giữ phân cấp nét dự án, không đổi hình học, phân biệt in vừa trang và đúng tỷ lệ
- Đường lùi: Chọn Theo mẫu

### D-069 · 2026-12-30T15:59:30+00:00 · PR #207 quản lý worktree dùng chung sau khi nâng 3.52.0 thế nào?

- Phương án: (1) Để trình cài bật dọn tự động · (2) Chỉ quét việc dở, giữ worktree và kiểm chính sách bằng test
- Chọn: Chỉ quét việc dở, giữ worktree và kiểm chính sách bằng test
- Lý do (tiêu chí chất lượng cuối): Giữ môi trường thử và nhánh của phiên khác, tránh thay đổi ngoài dự kiến khi mở phiên. Kiểm lại cấu hình sau mỗi lần nâng.
- Đường lùi: Rà các worktree rồi đổi cấu hình và test trong PR riêng.

### D-070 · 2026-12-30T23:17:03+00:00 · Bridge riêng X-MEP Revit?

- Phương án: (1) Endpoint riêng trong XMEP.Pro.Single, định tuyến xmep: tường minh · (2) Gắn vào Dhcb-Tools
- Chọn: Endpoint riêng trong XMEP.Pro.Single, định tuyến xmep: tường minh
- Lý do (tiêu chí chất lượng cuối): Không cần Dhcb, giữ lệnh cũ độc lập, chỉ mở khi bật
- Đường lùi: Tắt endpoint và bỏ định tuyến xmep: của Revit

### D-071 · 2026-12-31T00:44:42+00:00 · Bật ký và ghi X-MEP Revit bằng cách nào?

- Phương án: (1) Chỉ định chứng thư khi build, bật ghi riêng, duyệt từng preview · (2) Tự chọn chứng thư và bật ghi cùng cổng đọc
- Chọn: Chỉ định chứng thư khi build, bật ghi riêng, duyệt từng preview
- Lý do (tiêu chí chất lượng cuối): Giữ quyền dùng khóa theo từng gói. Không mở ghi cho bản cài chỉ đọc. Một preview còn hiệu lực mỗi phiên, kiểm lại tài liệu trước khi ghi.
- Đường lùi: Đóng Revit, bỏ write-enabled và phục hồi hai manifest của bản trước.

### D-072 · 2027-01-01T01:36:13+00:00 · Chọn nơi lưu và giới hạn duyệt hồ sơ X-Data thế nào?

- Phương án: (1) Giữ trình duyệt toàn máy và gợi ý thư mục ban đầu · (2) Chỉ ẩn ổ đĩa trên màn hình Tệp · (3) Chủ máy chọn vị trí, một gốc X-Data có định danh, chỉ duyệt mục con được cấp quyền và kiểm khi thao tác ở từng thành phần
- Chọn: Chủ máy chọn vị trí, một gốc X-Data có định danh, chỉ duyệt mục con được cấp quyền và kiểm khi thao tác ở từng thành phần
- Lý do (tiêu chí chất lượng cuối): Đáp ứng lựa chọn của chủ dự án. Chỉ đổi giao diện vẫn còn đường mở, lưu và tra cứu ngoài gốc. ADR-0011 và PLAN-x-data quy định ca thử và thứ tự triển khai.
- Đường lùi: Khóa tác vụ, giữ dữ liệu, phục hồi cấu hình và ánh xạ quyền đã kiểm của gốc trước. Nếu không xác minh được thì giữ khóa.

### D-073 · 2027-01-01T16:32:27+00:00 · T-142: dinh kem trong Tro chuyen nghia la gi khi Tro chuyen chua co dinh kem

- Phương án: (1) Giu Tro chuyen chi van ban, khoa bang test · (2) Them dinh kem tep chu tu cay X-Data, chi cho model tren may
- Chọn: Giu Tro chuyen chi van ban, khoa bang test
- Lý do (tiêu chí chất lượng cuối): Khong them duong lo du lieu; T-142 la gioi han duong vao, khong them tinh nang moi
- Đường lùi: Them dinh kem tu cay X-Data o mot task rieng

### D-074 · 2027-01-01T16:37:25+00:00 · T-143: bon diem ho - pham vi Library, danh tinh extract.py, records status liet ke ten du an, tu choi tep dang mo de ghi

- Phương án: (1) Giu muc chat va hien trang: Library khoa, dung qwen-local, status cho chu may, tu choi tep dang ghi · (2) Noi: them pham vi library, token rieng tung AI, an du an chua cap, doc tep dang ghi
- Chọn: Giu muc chat va hien trang: Library khoa, dung qwen-local, status cho chu may, tu choi tep dang ghi
- Lý do (tiêu chí chất lượng cuối): Cach hieu chat hon, khong mo them quyen; doi status hoac danh tinh can task rieng co duong dang ky
- Đường lùi: Mo task rieng cho tung diem

### D-075 · 2027-01-01T16:56:10+00:00 · launcher.records ghi traceback kem duong dan that ra stderr

- Phương án: (1) Giu de chu may do loi · (2) Ghi vao log rieng ngoai kho, stderr chi in ma tham chieu
- Chọn: Ghi vao log rieng ngoai kho, stderr chi in ma tham chieu
- Lý do (tiêu chí chất lượng cuối): Dung ADR-0011 va cach hieu chat hon; AI goi truc tiep khong thay vi tri kho
- Đường lùi: Khoi phuc in traceback

### D-076 · 2027-01-01T17:07:53+00:00 · Studio: mo video va bo Thung rac bi khoa vi app dung VaultBrowser

- Phương án: (1) Giu khoa toi T-148, bao ro cho nguoi dung · (2) Cho mo va xoa rieng tep do Studio tao trong thu muc Video
- Chọn: Giu khoa toi T-148, bao ro cho nguoi dung
- Lý do (tiêu chí chất lượng cuối): Mo lai can co che ghim ngoai kho; cach chat hon. Mat chuc nang phai neu truoc khi phat hanh
- Đường lùi: Task rieng cho phep thu muc Video cua Studio
