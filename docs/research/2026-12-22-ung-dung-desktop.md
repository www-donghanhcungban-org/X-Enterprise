# Ứng dụng desktop không dùng nền web

**22/12/2026.** Căn cứ cho [ADR-0005](../adr/0005-ung-dung-desktop-avalonia.md). Mọi nguồn được đọc trong ngày này.

## Kết luận

Chọn **Avalonia 12.2.2 trên .NET 10**. Ba lý do theo thứ tự quan trọng:

1. X-Typing viết bằng C#. Lõi ghép chữ dùng lại nguyên văn, không cần chuyển ngữ.
2. Avalonia tự vẽ toàn bộ giao diện, nên làm được kiểu LM Studio hoặc Claude Code.
3. Có sẵn cách kiểm cửa sổ không cần màn hình, chạy được trên CI Linux.

Không chuyển hub sang Rust. Hub chủ yếu chờ SQLite, Git và AutoCAD, nên đổi ngôn ngữ không làm nó nhanh lên đáng kể.

## So sánh

| Hướng | Điểm mạnh | Điểm yếu với dự án này | Giấy phép |
|---|---|---|---|
| **Avalonia 12** | Dùng lại C#, giao diện tùy biến, có bản headless | Nặng hơn WPF | MIT |
| WPF, .NET 10 | Nhẹ nhất trong nhóm .NET theo một phép đo | Chỉ Windows, chủ đề Fluent khó đổi sâu | MIT |
| WinUI 3 | Giống Windows 11 nhất | Bộ nhớ và gói cài lớn hơn WPF, chỉ Windows | MIT |
| Slint, egui (Rust) | Nhẹ, gõ IME tốt theo khảo sát | Viết lại lõi X-Typing, ít điều khiển Markdown | Slint: GPL, thương mại hoặc miễn phí có ghi nguồn |
| iced, GPUI (Rust) | Hiệu năng vẽ cao | Chưa tới 1.0. GPUI có vướng mắc GPL ở gói phụ thuộc | Khác nhau |

Nguồn: [thay đổi lớn ở Avalonia 12](https://docs.avaloniaui.net/docs/avalonia12-breaking-changes), [giới thiệu Avalonia 12](https://avaloniaui.net/blog/avalonia-12), [khảo sát Rust GUI 2026](https://blog.wybxc.cc/blog/rust-gui-survey-2026), [so sánh framework Rust](https://ruststudio.org/rust-gui-frameworks).

### Bộ nhớ

[Phép đo của benchbar](https://github.com/askysh/benchbar/pull/70) ghi WPF khoảng 25,5 MB và WinUI khoảng 94,8 MB. Đây là một dự án nhỏ, một máy. Các bài so sánh khác mâu thuẫn nhau và không nêu cách đo, nên không dùng làm căn cứ. Chưa tìm được số đo đáng tin cho Avalonia 12.

Số đo tại đây chỉ để tham khảo, vì đó là bản Debug trên Linux, vẽ bằng CPU. Sau một lượt hỏi đáp, ứng dụng chiếm 227 MB. **Cần đo lại trên Windows.** Tệp `.exe` tự chứa nặng 52 MB.

## Phiên bản

| Thành phần | Bản dùng | Ghi chú |
|---|---|---|
| .NET | 10 LTS | Hỗ trợ tới 14/11/2028. .NET 11 kết thúc cùng ngày nên chưa có lợi khi nâng. Theo [releases-index](https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/releases-index.json) |
| Avalonia | 12.2.2 | Bản mới nhất trên [NuGet](https://www.nuget.org/packages/Avalonia) |
| MarkView.Avalonia | 12.5.1 | MIT, commit cuối 20/12/2026. Coi Markdown là dữ liệu không tin cậy, lọc được URL |
| CommunityToolkit.Mvvm | 8.4.2 | MIT |

Loại `Avalonia.Controls.Markdown` vì cần giấy phép trả phí. LiveMarkdown.Avalonia (Apache-2.0) là phương án thay thế nếu MarkView ngừng bảo trì.

Các gói đi vào ứng dụng dùng MIT, riêng Markdig dùng BSD-2-Clause và gói ANGLE kèm tệp LICENSE riêng. Avalonia gửi thống kê ẩn danh khi biên dịch. [README của gói](https://www.nuget.org/packages/Avalonia.BuildServices) cho phép tắt khi máy không có giấy phép Avalonia, và dự án đã tắt.

## Vì sao đưa X-Typing vào trong ứng dụng

Bộ gõ hệ thống sửa chữ bằng cách gửi Backspace rồi gõ lại. Ứng dụng xử lý phím không đúng thứ tự sẽ mất hoặc lặp chữ. Lỗi này đã được báo ở các công cụ dòng lệnh: [claude-code #33891](https://github.com/anthropics/claude-code/issues/33891), [claude-code #30240](https://github.com/anthropics/claude-code/issues/30240), [oh-my-pi #20830](https://github.com/can1357/oh-my-pi/issues/20830).

Bản tích hợp thay thẳng đoạn chữ trong ô nhập, nên không phụ thuộc thứ tự phím. Khi con trỏ bị dời hoặc có đoạn đang chọn, nó bắt đầu từ mới.

## Nối LM Studio

| Việc | Cách dùng | Nguồn |
|---|---|---|
| Danh sách model | `GET /api/v1/models`, lùi về `/v1/models` với bản cũ | [REST](https://lmstudio.ai/docs/developer/rest/list) |
| Trò chuyện | `POST /v1/chat/completions`, nhận dần qua SSE | [OpenAI-compat](https://lmstudio.ai/docs/developer/openai-compat) |
| Phần suy nghĩ | Đọc cả `reasoning_content` và `reasoning`, vì tên trường đã đổi | [Nhật ký API](https://lmstudio.ai/docs/developer/api-changelog) |
| Xác thực | Token Bearer, tùy chọn | [Authentication](https://lmstudio.ai/docs/developer/core/authentication) |

## Thiết kế giao diện

**Người dùng và việc chính.** Kỹ sư MEP hỏi model trên máy, gõ tiếng Việt, đọc bảng số liệu và đoạn mã, rồi sao chép kết quả.

| Phương án | Nhận xét |
|---|---|
| A. Như LM Studio | Dễ tìm chức năng, nhưng nhiều bảng điều khiển làm hẹp phần đọc |
| B. Như Claude Code | Tập trung và nhanh bằng bàn phím, nhưng khó tìm lại hội thoại cũ |
| **C. Kết hợp (chọn)** | Thanh bên và ô chọn model của A, dòng hội thoại và lệnh `/` của B |

Logo `>_` được tách thành hai dấu trong hội thoại. `›` đứng trước câu của người dùng, `_` đứng trước câu trả lời và nhấp nháy khi model đang viết. Xanh mint là màu nhấn duy nhất, nên nút gửi và mục đang chọn luôn nổi bật.

## Đã kiểm

| Hạng mục | Kết quả |
|---|---|
| 104 test (sau khi lên X-Typing 1.6.0), gồm gõ qua cửa sổ headless và tương phản WCAG AA hai chủ đề | Pass |
| Cố ý phá sáu chỗ trong mã, test phải báo lỗi | Pass, bắt đủ sáu |
| Ứng dụng thật trên Linux, phím thật, máy chủ giả lập LM Studio | Pass |
| Dựng `.exe` cho Windows | Pass, chưa chạy |
| Windows, LM Studio thật, X-Typing của máy, trình đọc màn hình | Not tested |
