# ADR-0007 · Studio: giọng đọc và video hướng dẫn trên máy

Ngày 23/12/2026 · D-029, D-030, D-031 · Áp dụng cho `launcher/` và `desktop/`

## Bối cảnh

Chủ dự án cần nhân bản giọng tiếng Việt và tiếng Anh, kết hợp X-Studio để làm video hướng dẫn cho dự án, có GPU hỗ trợ, và mọi thứ chạy trong ứng dụng của dự án. Máy có RTX A1000 6 GB, dùng chung với Qwen 9B.

## Quyết định

1. **Giọng đọc dùng VieNeu-TTS v3 Turbo** (Apache-2.0). Một model đọc được cả hai ngôn ngữ và nhân bản từ mẫu 3 đến 60 giây. GPU chạy PyTorch CUDA, CPU chạy ONNX. Thiếu bộ nhớ GPU thì tự chuyển sang CPU, kể cả khi đang đọc dở.
2. **Máy nghe lại bằng Whisper large-v3-turbo** (MIT). Câu đọc lệch quá một phần tám số từ được đọc lại, tối đa ba lần, giữ bản tốt nhất. Mốc thời gian từng từ dùng cho phụ đề.
3. **Môi trường riêng** ở `%LOCALAPPDATA%\XMCP\voice`. Hub không thêm phụ thuộc nào. Gói Python khoá bằng mã băm, model khoá theo commit và kiểm từng tệp, lúc chạy không nối mạng.
4. **Nhân bản giọng phải có đồng ý.** Lệnh tạo giọng bắt buộc nêu tên chủ giọng, kèm xác nhận “giọng của tôi” hoặc tệp đồng ý. Mẫu bị thay sau đó thì từ chối đọc. Rút đồng ý là xoá mẫu, hồ sơ và bản nghe thử.
5. **Mọi tệp tạo ra đều ghi rõ giọng do AI đọc**, trong siêu dữ liệu, tệp `.json` đi kèm và một dòng chữ trên hình.
6. **X-Studio giữ nguyên, không sửa.** Tiến trình dựng chạy bằng môi trường của X-Studio, dùng lại phần chia thời lượng, phụ đề, gọi FFmpeg và kiểm tệp. Phần vẽ hình viết riêng vì thẻ cảnh có sẵn là ảnh tĩnh dành cho trang web.
7. **Năm thể loại**: hướng dẫn, giới thiệu, mẹo nhanh khung dọc, có gì mới, trước và sau. Năm kiểu chuyển cảnh, máy quay phóng tới chỗ đang nói, con trỏ bấm, vùng nhấn, phụ đề sáng theo từng từ. Tiếng lướt và tiếng bấm tự tạo nên không dính bản quyền.
8. **Trang Studio trong Explorer** gọi các lệnh trên ở nền và nhận từng dòng JSON. Không có cổng mạng, không có ứng dụng rời.

## Phương án đã loại

| Phương án | Lý do |
|---|---|
| F5-TTS-VN, viXTTS, OmniVoice, ZipVoice | Trọng số cấm dùng thương mại |
| VoxCPM2 | Cần khoảng 8 GB bộ nhớ GPU |
| Chatterbox, Qwen3-TTS, CosyVoice3 | Không đọc tiếng Việt |
| ZeroTTS, Piper | Không nhân bản được giọng |
| Dịch vụ giọng trên mạng | Phải gửi mẫu giọng ra ngoài, trả phí, cần mạng |
| Sửa thẳng X-Studio | X-Studio là repo riêng, dự án này chỉ quản lý đường dẫn và cách chạy |
| Remotion hoặc trình duyệt để vẽ hoạt cảnh | Thêm Node và Chromium, Pillow và FFmpeg đã đủ |
| Phát video ngay trong Explorer | Cần thêm khoảng 100 MB thư viện, trong khi Windows có sẵn trình phát |

## Hệ quả

- Cài một lần, tải khoảng 9 GB. Model giọng cần 0,7 GB bộ nhớ GPU, máy nghe lại cần 4,8 GB nên không chạy cùng lúc với Qwen 9B trên GPU.
- Khoá gói bỏ Gradio và dùng transformers 5, nên hết 61 lỗ hổng đã biết của bản khoá đầu tiên. CI quét lại tệp khoá này. Còn torch 2.8.0, bản mà VieNeu yêu cầu, có 9 lỗ hổng. Chúng cần tệp model độc hoặc người đã vào được máy. Bộ đọc không nhận model từ ngoài, trọng số không ở dạng pickle và được kiểm mã băm khi cài. Nâng torch khi VieNeu hỗ trợ.
- Bộ giải mã âm thanh của model kèm tệp mã Python được chạy lúc nạp. Mã băm của tệp này được kiểm lại trước mỗi lượt đọc, và mỗi lượt chạy từ một bản sao mới của tệp vừa kiểm.
- Dấu nhận biết giọng AI nằm trong metadata, tệp hồ sơ và trên hình. Chưa đóng dấu chìm vào chính âm thanh, nên dấu sẽ mất nếu ai đó mã hoá lại tệp MP3. VieNeu có tuỳ chọn này qua gói `resemble-perth`, chưa bật vì chưa kiểm trọng số của gói đó.
- Chỉ chạy trên Windows. Bài kiểm phần quy tắc, bố cục và hiệu ứng chạy được trên Linux trong CI.
- Tiếng Anh đọc bằng giọng Việt còn nặng âm Việt, xem số đo trong [bản nghiên cứu](../research/2026-12-23-giong-doc-va-video.md).

Đường lùi là hoàn nguyên PR và chạy lại không cần gì thêm. Xoá `%LOCALAPPDATA%\XMCP\voice` để lấy lại dung lượng. Giọng nhân bản nằm trong đó, nên sao lưu thư mục `voices` trước nếu còn dùng.
