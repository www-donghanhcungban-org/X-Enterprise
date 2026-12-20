# Tách MEP khỏi nền đã bind của dự án

Dùng AutoCAD 2026 trên Windows. Từ gốc repo, build lại sau mỗi lần đổi quy tắc rồi chạy cho từng nguồn, mỗi lần một thư mục đích mới.

```powershell
dotnet build addin/MepClean -o .build/mep
dotnet test addin/tests/XmcpPure.Tests
python addin/MepClean/run.py cad/mau.dwg cad/ket-qua-mau
```

Đưa từng DWG mới vào `cad/` và chạy trước khi bóc. Chỉ dùng bản `*-nen-sach.dwg` cùng cấp với `da-go.csv` và `kiem-tra.txt`. Không dùng tệp trung gian trong `work/`. Nếu không có mục khớp thì không xuất DWG. Để hoàn tác, dùng lại bản nguồn. Không tự theo dõi thư mục.

## Phạm vi D-002

- Chỉ dùng khi dự án vẫn theo quy ước mẫu. Nhận nền trong Model qua layer 8, tiền tố XREF. hoặc XREF_, XREF- và dấu bind $n$ ở layer hay tên block. Layer 8 có cả kiến trúc và thiết bị.
- `MepPlan.cs` nhận diện theo tên cục bộ và layer, gồm thiết bị vệ sinh, máy giặt, tủ điện, điều hòa, thông gió và chữa cháy. Xem CSV trước khi bóc, nhất là cửa gió, thiết bị và ký hiệu có tên chung. Chi tiết rời không còn dấu hiệu MEP có thể sót. Không dùng số dòng CSV làm khối lượng vì một định nghĩa lồng có thể được chèn nhiều lần.
- Duyệt lồng từ nền, giữ định nghĩa dùng chung với phần chính và Paper Space. Không purge định nghĩa không dùng. Từ chối DWG có Xref ngoài chưa bind. Không mở đường dẫn tham chiếu.
- Chạy trên cơ sở dữ liệu riêng, không QSAVE. Xuất theo định dạng hiện hành vì lưu ngược về DWG 2007 đã làm phát sinh polyline trong mẫu. Sau khi mở lại, đối chiếu handle, loại, layer, tên và định nghĩa chứa của các phần tử đã đọc, rồi chạy lại bộ lọc. Không xác nhận hình học, thuộc tính hay hiển thị giống hệt.
- Không đưa bản vẽ hoặc báo cáo dự án lên Git. Chỉ chạy với DWG tin cậy.
