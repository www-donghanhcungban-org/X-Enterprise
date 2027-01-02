# Office — tài liệu dự án

Dùng [skill Office](../.agents/skills/office/SKILL.md) với bản gốc trong x-workspaces, ví dụ `Projects/<mã dự án>/`. Không đưa hồ sơ vào Git, gửi ra ngoài, tự cài gói hay sửa bản gốc.

## Trích xuất

```powershell
.venv\Scripts\python.exe office/extract.py "Projects/DA01/tai-lieu.pdf" --limit 10
.venv\Scripts\python.exe office/extract.py "Projects/DA01/bang.xlsx" --limit 100
.venv\Scripts\python.exe office/extract.py "Projects/DA01/tai-lieu.docx" --limit 100
.venv\Scripts\python.exe office/extract.py "Projects/DA01/trinh-bay.pptx" --limit 20
```

Công cụ chỉ đọc theo yêu cầu. JSON gồm SHA-256 nguồn, vị trí và `truncated` báo còn dữ liệu. `--limit` từ 1 đến 1.000.000 giới hạn phần trích, không hỗ trợ phân trang đầy đủ.

Ghi đường dẫn tính từ x-workspaces hoặc đường dẫn đầy đủ tới tệp trong kho. Kết quả chỉ ghi đường dẫn tính từ x-workspaces. Công cụ dùng quyền đọc của trợ lý cục bộ `qwen-local`, kiểm trước khi mở và trước khi in.

| Nơi đặt tệp | Quyền cần có |
|---|---|
| `Projects/<mã>`, `Exports/<mã>` | `projects/<mã>` |
| `Office` | `office` |
| Nơi khác, kể cả `Library` | Chưa hỗ trợ |

Tệp thiếu, tệp ngoài kho và tệp chưa được cấp quyền nhận cùng một câu từ chối. Xem [cách cấp và thu hồi quyền](../launcher/README.md#hỏi-hồ-sơ-trên-máy). Đóng tệp trong Word hoặc Excel trước khi trích, vì công cụ không đọc tệp đang mở để ghi.

| Tệp | Cách kiểm |
|---|---|
| PDF | [pypdf](https://pypdf.readthedocs.io/en/stable/user/extract-text.html) 7.4.2 ghim trong `requirements/dev.txt` (24/12/2026). Giới hạn trang để tránh thiếu RAM. Kiểm ảnh và cân nhắc OCR khi chữ rỗng. |
| Excel | [openpyxl](https://openpyxl.readthedocs.io/en/stable/tutorial.html) 3.1.5 trên máy. Giới hạn ô có dữ liệu, dừng sau 5 triệu ô đã duyệt kể cả ô trống trong hàng có dữ liệu. Công thức chưa tính lại, cache chưa xác nhận. |
| Word | Thư viện chuẩn đọc đoạn, bỏ chú thích, đầu trang, hình và bố cục. Xem bản gốc khi Symbol hoặc Wingdings hiện `�`. |
| PowerPoint | Thư viện chuẩn đọc slide, bỏ ghi chú, biểu đồ, hình và thứ tự chiếu tùy chỉnh. |

Dùng Office hoặc LibreOffice để kiểm trình bày và tính lại. Chưa kiểm OCR, `.doc`, `.xls`, `.ppt`, tệp mã hóa và độ đầy đủ mọi loại đối tượng.

## Khi có hồ sơ mới

1. Ghi mã dự án, lần sửa, ngày, nơi nhận và SHA-256. Giữ bản đã chốt.
2. So bản cũ, trang gốc, bảng, ảnh scan và phiếu ký. Ghi thay đổi, mâu thuẫn và vị trí vào bảng tra đúng dự án, giữ lịch sử.
3. Kiểm liên kết, phạm vi, công thức, ngày và trạng thái duyệt. Báo phần chưa đọc hoặc cần xác nhận. Hồ sơ mới không tự thay kết luận đã duyệt.

## Nguồn và lựa chọn, kiểm 20/12/2026

- [OpenAI Skills](https://github.com/openai/skills): thư mục PDF chính thức có giấy phép Apache-2.0 tại commit `49f948faa9258a0c61caceaf225e179651397431`. Các skill doc, spreadsheet, slides đã được gỡ khỏi danh mục hiện tại; không coi bản cũ là đang duy trì.
- [Anthropic document skills](https://github.com/anthropics/skills): giấy phép riêng cho từng skill tài liệu có hạn chế; không sao chép vào dự án khi chưa xác định được quyền. Các hướng dẫn trong thư mục này được viết riêng.
