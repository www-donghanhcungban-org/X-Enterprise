# Office — tài liệu dự án

Skill điều phối: [office](../.agents/skills/office/SKILL.md). Dùng cho hồ sơ PDF, Word, Excel và PowerPoint của từng dự án; tài liệu thực tiếp tục nằm trong `workspaces/projects/<dự án>/` và không đưa vào Git.

## Trích xuất

```powershell
python office/extract.py "duong-dan/tai-lieu.pdf" --limit 10
python office/extract.py "duong-dan/bang.xlsx" --limit 100
python office/extract.py "duong-dan/tai-lieu.docx" --limit 100
python office/extract.py "duong-dan/trinh-bay.pptx" --limit 20
```

Kết quả JSON in ra màn hình, chứa SHA-256 nguồn và vị trí trang, đoạn, ô hoặc slide. `--limit` giới hạn số trang, ô có dữ liệu hoặc đoạn, không phải phân trang đầy đủ; trường `truncated` cho biết còn nội dung. `--limit` nhận từ 1 đến 1.000.000. Excel dừng sau 5 triệu ô đã duyệt, kể cả ô trống; mỗi hàng trống tính là một ô. PDF cần `pypdf`, Excel cần `openpyxl`; Word và PowerPoint dùng thư viện chuẩn. Công cụ chỉ đọc; không sửa hoặc theo dõi thư mục tự động. Với PDF lớn cần giới hạn trang và đủ bộ nhớ. Chữ rỗng có thể là ảnh scan; kiểm ảnh và dùng OCR khi cần. Word chưa trích chú thích, đầu trang, hình hoặc bố cục; ký hiệu chèn từ phông riêng như Symbol, Wingdings hiện thành `�`, cần xem bản gốc. PowerPoint chưa đọc ghi chú, biểu đồ, hình hoặc thứ tự trình chiếu tùy chỉnh. Excel trả công thức, không tính lại hoặc xác nhận cache.

## Khi có hồ sơ mới

1. Xác định đúng dự án và giữ bản gốc; ghi mã, lần sửa, ngày, nơi nhận và SHA-256. Không thay tệp đã chốt.
2. Trích theo trang hoặc ô; đối chiếu trang gốc, phiếu ký, bảng và nội dung scan. Phân biệt nội dung tài liệu với kết luận đã được phê duyệt.
3. So bản cũ, ghi thay đổi và mâu thuẫn kèm vị trí nguồn; cập nhật bảng tra cứu của đúng dự án, giữ lịch sử và ghi các mục cần xác nhận. Tài liệu mới không tự thay đổi kết luận đã duyệt.
4. Kiểm lại liên kết, phạm vi, công thức, ngày và tình trạng duyệt; báo phần chưa đọc hoặc cần người xác nhận.

## Nguồn và lựa chọn, kiểm 20/12/2026

- [pypdf: trích PDF](https://pypdf.readthedocs.io/en/stable/user/extract-text.html): không phải OCR, PDF có thể cần nhiều bộ nhớ. Bản khoá trong `requirements/dev.txt`: 7.4.2, kiểm 24/12/2026.
- [openpyxl: đọc Excel](https://openpyxl.readthedocs.io/en/stable/tutorial.html): máy có 3.1.5; dữ liệu công thức cần kiểm cache. Chỉ đọc ở công cụ này.
- [OpenAI Skills](https://github.com/openai/skills): thư mục PDF chính thức có giấy phép Apache-2.0 tại commit `49f948faa9258a0c61caceaf225e179651397431`. Các skill doc, spreadsheet, slides đã được gỡ khỏi danh mục hiện tại; không coi bản cũ là đang duy trì.
- [Anthropic document skills](https://github.com/anthropics/skills): giấy phép riêng cho từng skill tài liệu có hạn chế; không sao chép vào dự án khi chưa xác định được quyền. Các hướng dẫn trong thư mục này được viết riêng.

Thay thế: trình đọc PDF có OCR cho scan, ứng dụng Office/LibreOffice cho trình bày và tính lại công thức. Không tự cài gói, gửi tệp ra ngoài hay sửa tài liệu gốc. Chưa kiểm OCR, định dạng `.doc`, `.xls`, `.ppt`, tài liệu mã hóa và độ đầy đủ trích xuất mọi loại đối tượng.
