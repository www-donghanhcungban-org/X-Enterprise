# Đối soát thử đơn hàng và bản vẽ MEP

Từ gốc repo trên Windows, chọn một tên JSON chưa có trong thư mục hỗ trợ liên kết cứng.

```powershell
.venv/Scripts/python.exe tools/mep_demo.py doi-soat.json
```

Lệnh tạo hai nguồn giả trong thư mục tạm và dọn chúng sau khi xuất. Không cần AutoCAD, GPU, API hay hồ sơ thật. Mỗi lượt tạo một đơn Excel mới nên mã băm tệp có thể khác. Báo cáo giữ mã lượt, thời điểm UTC, quy tắc, mã băm hai nguồn và vị trí từng dòng. Đây là bản trình diễn, chưa có người xác nhận.

## Đọc kết quả M1

Mẫu DEMO dùng khung F1, hệ FAD, tiết diện 400 × 200 mm. Dung sai chiều dài 5 mm chỉ dành cho mẫu. Cả hai nguồn đều có hai thân ống, nhưng chỉ một cặp khớp.

| Trạng thái | CAD | Sheet DonHang | Giải thích |
|---|---|---|---|
| matched | H1, đoạn 1 | Dòng 5, đơn vị 1 | Cả hai dài 1000 mm |
| order_only | Không có | Dòng 6, đơn vị 1 | Đơn đặt 1500 mm |
| cad_only | H2, đoạn 1 | Không có | Bản vẽ ghi 1200 mm |

Khi có nhiều cách ghép, mỗi phần tử cần rà có trạng thái `review`. Danh sách ứng viên của đơn ghi handle và đoạn, phía CAD ghi dòng và thứ tự đơn vị. Không cộng các ứng viên vào tổng.

Chạy lại với tên mới. Nếu đích tồn tại hoặc hệ tệp không hỗ trợ liên kết cứng, lệnh dừng và giữ nguyên tệp có sẵn. Kiểm các tình huống M1–M4, hủy và xuất đồng thời bằng lệnh dưới đây.

```powershell
.venv/Scripts/python.exe -m unittest discover -s tools -p "test_mep*.py"
```
