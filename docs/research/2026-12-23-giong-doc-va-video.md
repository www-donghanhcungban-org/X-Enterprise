# Giọng đọc và video hướng dẫn trên máy

Ngày tra và đo: 23/12/2026. Máy đo: RTX A1000 6 GB, Windows 11. Quyết định ở [ADR-0007](../adr/0007-studio-giong-doc-va-video.md).

## Chọn bộ máy giọng

Điều kiện: đọc cả tiếng Việt và tiếng Anh, nhân bản được giọng, giấy phép cho dùng trong công việc, vừa GPU 6 GB và chạy được bằng CPU.

| Bộ máy | Kết luận | Lý do |
|---|---|---|
| VieNeu-TTS v3 Turbo | Chọn | Apache-2.0, đủ mọi điều kiện |
| VoxCPM2 | Loại | Khoảng 8 GB bộ nhớ GPU |
| F5-TTS-VN, viXTTS, OmniVoice, ZipVoice, V-TTS, S1-mini, VieNeu 0.3B | Loại | Trọng số không cho dùng thương mại |
| Fish S2 | Loại | Điều khoản giấy phép |
| Chatterbox, Qwen3-TTS, CosyVoice3 | Loại | Không có tiếng Việt |
| ZeroTTS, Piper | Loại | Không nhân bản được giọng |

Máy nghe lại là Whisper large-v3-turbo (MIT). MMS_FA bị loại vì giấy phép CC-BY-NC.

## Số đo

| Việc | Kết quả |
|---|---|
| Đọc bằng GPU | 6,48 giây âm thanh trong 0,92 giây, 702 MiB bộ nhớ GPU |
| Đọc bằng CPU | 6,56 giây âm thanh trong 3,09 giây |
| Nghe lại | Đỉnh 4.812 MiB bộ nhớ GPU |
| Đọc và nghe lại 2.815 ký tự, bốn đoạn | 166 giây âm thanh trong 90 giây, lệch 2,2%, cả máy dùng tới 5.831 MiB bộ nhớ GPU |
| Dựng video 52 giây, 1080p, 30 khung/giây | 99 giây từ đầu đến cuối |
| Dựng hình một cảnh 8 giây, giữ khung khi cảnh đứng yên | 6,0 giây, trước đó 10,9 giây, mọi khung giống hệt |
| Âm lượng sáu video mẫu | −15,9 đến −16,2 LUFS, mục tiêu −16 |

**Mã hoá bằng GPU: không dùng.** Vẽ một khung mất khoảng 50 ms, `libx264` mất 29 ms và chạy song song với việc vẽ, nên chuyển mã hoá sang GPU không rút ngắn được bao nhiêu. Bản FFmpeg đang ghim còn đòi driver NVIDIA 610 trở lên, máy phát triển đang có 596.71. Muốn nhanh hơn nữa thì giảm việc vẽ ở đoạn máy quay chuyển động.

Tỷ lệ lệch là số từ máy nghe khác với văn bản. Máy nghe cũng nhầm từ đồng âm, ví dụ “dấu” thành “giấu”, nên đây là chỉ dấu để đọc lại, không phải điểm chất lượng.

**Tiếng Việt**, giọng Ngọc Huyền, 23 cảnh trong năm bài mẫu: 15 cảnh khớp hoàn toàn, trung bình lệch 2,7%, cảnh lệch nhiều nhất 11%. Từ “tệp” đôi khi nghe thành “tiệp”.

**Tiếng Anh**, bốn câu cho mỗi giọng trong 12 giọng có sẵn:

| Giọng | Lệch trung bình |
|---|---:|
| Adam | 3,1% |
| Hải Đăng | 4,7% |
| Quốc Tuấn | 5,2% |
| Minh Đức | 6,2% |
| Ngọc Huyền | 13,0% |
| Quang Sơn | 35,9% |

Mẫu nhỏ, chỉ đủ để chọn giọng mặc định. Vì vậy bài tiếng Anh dùng Adam. Trong video mẫu, 5 trên 7 cảnh khớp hoàn toàn, cảnh lệch nhiều nhất 10%. Các giọng vẫn mang âm Việt. Muốn giọng Anh bản xứ thì nhân bản từ người nói tiếng Anh đã đồng ý.

## Gói phụ thuộc

Bản khoá đầu tiên có 61 lỗ hổng đã biết, nằm ở Pillow, transformers 4 và orjson. Bỏ Gradio và nâng transformers lên 5.27.1 thì pip-audit không còn báo gói nào. Ba câu thử sau khi nâng vẫn đọc được bằng GPU và CPU, máy nghe lại trên GPU khớp hoàn toàn.

pip-audit không tra được torch bản CUDA. Quét riêng torch 2.8.0 ra 9 lỗ hổng, cách xử lý ở [ADR-0007](../adr/0007-studio-giong-doc-va-video.md).

## Chưa kiểm

- Nhân bản mới thử bằng mẫu do chính giọng có sẵn tạo ra. Chưa thử với giọng người thật và micro thật.
- Chưa có người nghe chấm điểm, mọi con số ở trên do máy đo.
- Chưa chạy trên máy không có GPU NVIDIA hoặc máy khác.
- Chưa đóng dấu chìm vào âm thanh, xem hệ quả ở ADR-0007.

## Pháp lý

Giọng nói là dữ liệu cá nhân theo Luật 91/2025/QH15 và Nghị định 356/2025, nên cần chủ giọng đồng ý và rút lại được. Luật Trí tuệ nhân tạo 134/2025 và Nghị định 142/2026 yêu cầu đánh dấu nội dung âm thanh do AI tạo. Đây là cách hiểu khi thiết kế, không thay cho ý kiến luật sư.

## Nguồn

- [VieNeu-TTS](https://github.com/pnnbao97/VieNeu-TTS)
- [Whisper large-v3-turbo](https://huggingface.co/openai/whisper-large-v3-turbo)
- [FFmpeg, bản dựng cho Windows](https://github.com/GyanD/codexffmpeg/releases/tag/9.1)
- [X-Studio](https://github.com/www-donghanhcungban-org/X-Studio), commit `9dae05d`
