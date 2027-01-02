# Đối soát hình học, đơn và vật tư MEP

D-007 · Tra cứu ngày 20/12/2026. Các giới hạn theo mẫu dưới đây là quyết định triển khai. Không dùng làm tiêu chuẩn nghiệm thu hoặc dung sai sản xuất.

| Câu hỏi | Căn cứ | Lựa chọn và giới hạn |
|---|---|---|
| Lấy hình nào của block động? | Autodesk AutoCAD 2026 [block động](https://help.autodesk.com/view/OARX/2026/ENU/?guid=OARX-RefGuide-AcDbDynBlockReference__anonymousBlockTableRecord), [biến đổi block](https://help.autodesk.com/view/OARX/2026/ENU/?guid=OARX-RefGuide-AcDbBlockReference) | Đọc định nghĩa đang hiển thị và biến đổi từng đầu cạnh sang WCS. Khung bao chỉ hỗ trợ định vị. Bỏ mảng và cạnh cong, giới hạn 256 cạnh thẳng trực tiếp mỗi block động. |
| Phân biệt co, côn và nhánh? | buildingSMART [IfcDuctFittingTypeEnum](https://standards.buildingsmart.org/IFC/DEV/IFC4_4_PREVIEW/HTML/lexical/IfcDuctFittingTypeEnum.html) (tham khảo phân loại bản xem trước) | Phân biệt đổi hướng, thay tiết diện và chia nhánh. Tên block chỉ gợi ý. So hai cửa và góc của co vát hoặc hai mặt bích và chiều dài côn. Không cấp chứng nhận IFC. |
| Tách tôn thân với phụ kiện? | buildingSMART [IFC 4.3.2.0 Qto_DuctSegmentBaseQuantities](https://standards.buildingsmart.org/IFC/RELEASE/IFC4_3/HTML/lexical/Qto_DuctSegmentBaseQuantities.htm) | Dùng chu vi ngoài nhân chiều dài cho thân chữ nhật trong đơn. Chưa tính bịt đầu, lỗ mở, lớp lót, EI hay hao hụt. |
| Tránh dùng một đối tượng hai lần? | [Google, bài toán gán](https://developers.google.com/optimization/assignment) | Ghép một đối một theo hệ và rộng làm tròn mm. Trong nhóm một chiều, sắp chiều dài rồi quy hoạch động, tối đa số ghép, sau đó tối thiểu tổng sai lệch tuyệt đối. Với hai cặp giao nhau, đổi thứ tự ghép vẫn thỏa ngưỡng và không tăng tổng sai lệch. Không cần cài bộ giải. |
| Đọc bảng tính mà không chạy công thức? | [openpyxl, Loading from a file](https://openpyxl.readthedocs.io/en/stable/tutorial.html) | Thử bằng openpyxl 3.1.5. Dùng giá trị lưu sẵn, không tính lại. Kiểm công thức và lưu lại đơn đã duyệt trước khi nhập. Cache có thể cũ hoặc thiếu. |
| Đặt định mức nào? | Ví dụ một hệ [Ductmate Rapidmate TDC/TDF](https://ductmate.com/wp-content/uploads/2024/04/Rapidmate_5_24.pdf#page=4) | Cấu tạo góc, gioăng và nẹp phụ thuộc hệ liên kết. Yêu cầu tài liệu nguồn cho từng hệ số, để trống nếu thiếu. Không suy khả năng chịu lực từ ký hiệu. |

## Điều kiện tái lập

- Dùng [quy trình dự án](../../x-workspaces/projects/README.md). Không đưa bản vẽ, tên người, mã đơn hay kích thước dành riêng cho dự án vào quy tắc chung.
- Hai cửa thẳng phải nối được bằng cả hai cạnh dọc, có chiều rộng khớp trong 0,05 mm. Trục hình chiếu lệch chiều dài tham số trên 0,05 mm phải rà. Đây là kiểm tra nội bộ giữa hai biểu diễn CAD. Không lấy ngưỡng ghép đơn để bỏ qua sai khác trong block.
- Mẫu TDC kéo dùng nét ngang dài hơn bề rộng 60 mm ở hai đầu và tại các đường chia. Mẫu côn dùng hai nét đồng tâm chênh 80 mm mỗi đầu. Nhận co vát từ đa tuyến 6 hoặc 8 đỉnh, hai cửa bằng nhau và góc đổi hướng 45° hoặc 90°. Đường hở chỉ hiển thị để kiểm. Các mẫu khác cần kiểm riêng.
- Hỗ trợ mũi tên MLeader và tam giác bằng LINE trên layer chứa TEXT với chân đường dẫn cách điểm chữ dưới 250 mm. Yêu cầu cùng hệ và chỉ có một trục phù hợp. Nhãn mâu thuẫn giữ nguyên số đo và gắn cờ. Thiếu nhãn không xác nhận chiều cao.
- Giá treo SP dùng mẫu hai lỗ, hai bản, sáu nét mỗi cặp. Tâm từng lỗ nằm trong đúng một khung bản. Ghép khi khoảng tâm bằng tham số rộng cộng 50 mm, lệch dưới 1 mm và có nghiệm duy nhất. Loại tâm lặp hoặc qua biên. Đây là quy ước hình vẽ mẫu.
- Ngưỡng ghép mặc định 5 mm, tùy chỉnh riêng với ngưỡng khe hở. Dữ liệu dài dùng mm, tọa độ WCS. Bảng ghép sau lọc bỏ cả hai block chồng trục cùng hệ và cùng rộng trên 0,1 mm cùng các trục có cờ. Có thể loại cả chồng có chủ ý. Cần xem mặt cắt.
- Giữ lại bảng dư ở cả hai phía và số ứng viên mỗi dòng. Tỷ lệ chỉ đánh giá các đơn vị đủ điều kiện ghép. Phạm vi mẫu số, hệ, vị trí, chiều cao, lớp cháy và tính tương đương quy cách cần người phụ trách xác nhận.
- Chạy `python tools/test_mep_evidence.py` cho ca tổng hợp. Chạy `python tools/project.py check MA R01` để kiểm dữ liệu thực. Hồ sơ nghiệm thu và Excel dự án ở máy người dùng.
