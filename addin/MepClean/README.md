# Tách MEP khỏi nền đã bind của dự án

Dùng AutoCAD 2026 trên Windows. Từ gốc repo, build lại sau mỗi lần đổi quy tắc rồi chạy cho từng nguồn, mỗi lần một thư mục đích mới.

```powershell
dotnet build addin/MepClean -o .build/mep
dotnet test addin/tests/XmcpPure.Tests
python addin/MepClean/run.py cad/mau.dwg cad/01-goc --audit-only --gap 5
python addin/MepClean/run.py cad/mau.dwg cad/02-sau-loc --gap 5
```

Đưa từng DWG mới vào `cad/`. Chạy bước đầu để xem `du-kien-go.csv`, rà tên thiết bị và các layer dùng chung. Chỉ chạy bước hai khi phạm vi lọc phù hợp. Hai bước đọc độc lập, đối chiếu SHA256 nguồn trong `kiem-tra.txt`. Chỉ dùng bản `*-nen-sach.dwg` cùng cấp với `da-go.csv` và `kiem-tra.txt`. Không dùng tệp trung gian trong `work/`. Nếu không có mục khớp thì chỉ xuất báo cáo. Để hoàn tác, dùng lại bản nguồn. Không tự theo dõi thư mục.

## Kiểm trước khi bóc theo D-003

1. Xác nhận đơn vị, phạm vi mặt bằng và tỷ lệ theo từng vùng. `--gap 5` là ví dụ cho bản vẽ mm. Bỏ tham số để tắt tìm khe. Chỉ so hai đầu mút gần nhất lẫn nhau cùng layer trong 3D, lớn hơn 0,01 mm (đơn vị khác dùng 0,000001 đơn vị vẽ). Giao chữ T, đầu nối, mặt cắt và chênh cao cần rà riêng.
2. Xem `bao-cao.md` và `uu-tien.csv`. Lấy Handle và Peer để tra trong `chi-tiet.csv`. DUP_SEGMENT là trùng đoạn, OVERLAP là chồng một phần, SELF_OVERLAP là tự chồng. Value ghi chiều dài chồng hoặc khoảng hở GAP. Hai cạnh biên có thể trùng có chủ đích. ZERO_LENGTH và ZERO_SEGMENT có thể cùng một đối tượng. Bảng đầy đủ `canh-bao.csv` còn chứa nền, nét kín, block cùng vị trí và đối tượng ẩn. Không cộng số dòng thành số lỗi.
3. Đối chiếu `dim.csv` với hình vẽ. Geometry là khoảng cách hoặc chiều dài chiếu, Expected đã áp hệ số. Delta là chữ số trừ Expected. DeltaZ là chênh cao hai điểm gióng. DIM_Z cần kiểm mặt phẳng. DIM_OVERRIDE là chữ thay thế, DIM_MISMATCH và DIM_LABEL_MISMATCH vượt biên làm tròn. DIM_TEXT_REVIEW cần đọc thủ công. DIM_UNSUPPORTED không có kết luận. DIM_NO_CACHE là thiếu số đo API. Xem gợi ý DN, Ø và tiết diện trong `ghi-chu.csv` theo tọa độ, chưa tự gán cho tuyến.
4. So `tim-tuyen.csv` với sơ đồ hệ. Chỉ chọn nét có tên layer MEP kèm CNTR hoặc CENTERLINE. Không suy khối lượng từ tổng nét trong `thong-ke.csv`. Rà mô hình lặp, block động, mảng, phụ kiện và trục đứng. Chỉ đếm trực tiếp Model, không nhân số lượng block con. Xem danh sách loại chưa đo trong `tong-quan.json`.
5. Sau lưu, kiểm lại dữ liệu xuất trong Model theo handle với sai số tuyệt đối 1e-7. Có kiểm điểm, cung, bulge, chiều dài, biến đổi chèn, thuộc tính, số DIM và chữ trong phạm vi hỗ trợ. Spline chỉ so mẫu, điểm đầu cuối và chiều dài. Nếu thay đổi, xem `work/changed.json`. Không chứng nhận toàn bộ hình học bên trong định nghĩa block hoặc layout.

[Nguồn và giới hạn](../../docs/research/2026-12-20-doi-soat-mep.md)

## Phạm vi D-002

- Chỉ dùng khi dự án vẫn theo quy ước mẫu. Nhận nền trong Model qua layer 8, tiền tố XREF. hoặc XREF_, XREF- và dấu bind $n$ ở layer hay tên block. Layer 8 có cả kiến trúc và thiết bị.
- `MepPlan.cs` nhận diện theo tên cục bộ và layer, gồm thiết bị vệ sinh, máy giặt, tủ điện, điều hòa, thông gió và chữa cháy. Xem CSV trước khi bóc, nhất là cửa gió, thiết bị và ký hiệu có tên chung. Chi tiết rời không còn dấu hiệu MEP có thể sót. Không dùng số dòng CSV làm khối lượng vì một định nghĩa lồng có thể được chèn nhiều lần.
- Duyệt lồng từ nền, giữ định nghĩa dùng chung với phần chính và Paper Space. Không purge định nghĩa không dùng. Từ chối DWG có Xref ngoài chưa bind. Không mở đường dẫn tham chiếu.
- Chạy trên cơ sở dữ liệu riêng, không QSAVE. Xuất theo định dạng hiện hành vì lưu ngược về DWG 2007 đã làm phát sinh polyline trong mẫu. Sau khi mở lại, đối chiếu handle, loại, layer, tên và định nghĩa chứa của các phần tử đã đọc, rồi chạy lại bộ lọc. Không xác nhận hình học, thuộc tính hay hiển thị giống hệt.
- Không đưa bản vẽ hoặc báo cáo dự án lên Git. Chỉ chạy với DWG tin cậy.
