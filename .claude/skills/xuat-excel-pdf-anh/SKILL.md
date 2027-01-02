---
name: xuat-excel-pdf-anh
description: Xuất file Excel (bảng khối lượng, BOQ, bảng tính bất kỳ) ra PDF rồi ra ảnh PNG khổ A4 hoặc A3, chia trang đều, lặp dòng tiêu đề, không cắt chữ, không sửa file gốc. Dùng khi người dùng nói xuất PDF từ Excel, xuất ảnh khổ A4/A3 cho file Excel, in bảng khối lượng ra ảnh.
---

# Xuất Excel → PDF → ảnh

Cần Windows có Microsoft Excel, Python với `pywin32` và `PyMuPDF` (`fitz`).

## Chạy

`xuat.py` nằm cạnh file này, trong thư mục của skill.

```bash
python "<thư mục skill>/xuat.py" "<file.xlsx>" --kho A4 A3
```

| Tuỳ chọn | Nghĩa |
|---|---|
| `--kho A4 A3` | Khổ giấy, mặc định A4 |
| `--ngang` | Giấy ngang, mặc định dọc |
| `--sheet "Tên" ...` | Chỉ xuất các sheet này, mặc định mọi sheet đang hiện |
| `--tieu-de "Tên=6:7"` | Ép dòng tiêu đề lặp khi tự dò sai |
| `--ra <thư mục>` | Nơi ghi, mặc định cạnh file Excel |
| `--dpi 200` | Độ nét ảnh |

Kết quả: thư mục `Ảnh A4`, `Ảnh A3`, mỗi sheet một PDF và các ảnh `<sheet> - trang NN.png`.

## Bắt buộc kiểm trước khi báo xong

1. Dòng in ra có `CẦN KIỂM` nghĩa là số trang thật lệch dự kiến.
2. Mở xem ảnh: chữ cụt ở ô nhiều dòng, cột ghi chú, tiêu đề; trang chia có đều; dòng đề mục không nằm cuối trang; tiêu đề lặp đúng.
3. Nói rõ trang nào chưa xem.

Script làm trên bản sao tạm, nới cột và chiều cao dòng trong bộ nhớ, giữ nguyên dòng và cột đang ẩn.
