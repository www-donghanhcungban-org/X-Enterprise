# Đối chiếu mẫu FAD ngày 29/12/2026

Chạy trên Windows với dữ liệu giả. [Báo cáo M1](m1.json) ghi ba dòng theo quy tắc DEMO-FAD-1. Nguồn tạm được dọn sau khi xuất. Mã băm Excel có thể thay đổi giữa các lần tạo mẫu.

| Ca | Đáp án | Kết quả | Thời gian bài thử |
|---|---|---|---:|
| M1 | H1 khớp dòng 5, dòng 6 chỉ có trong đơn, H2 chỉ có trên CAD | Đúng cả ba dòng | 22 ms |
| M2 | Giữ H1 và H3 để rà, không tự ghép | Đủ hai ứng viên | 29 ms |
| M3 | Chấp nhận lệch 5 mm, loại 6 mm và khác chiều cao, báo lỗi sai hệ hoặc thiếu chiều cao | Đúng cả năm trường hợp | 237 ms |
| M4 | Thay nguồn cùng tên và kích thước phải chặn xác nhận | Đã chặn | 54 ms |

Chạy lại bằng `.venv/Scripts/python.exe -m unittest discover -s tools -p test_mep_compare.py --durations 7`. Cả bảy bài đạt trong 0,469 giây, gồm kiểm tra vị trí nguồn, sửa bản xem trước và đếm trùng. Thời gian bao gồm tạo dữ liệu thử. Chưa đo thao tác thủ công nên chưa tính mức tiết kiệm.

T-113 vẫn mở. Cần biên bản T-112 trên máy Windows cô lập và kiểm tra liên kết bằng chứng trước khi nghiệm thu 0.7.
