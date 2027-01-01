# Bóc khối lượng ống gió từ AutoCAD sang Excel

Dùng khi bóc mới hoặc rà một tầng. Bàn giao một cặp Excel và DWG cùng phiên bản.
Người lập bảng chịu trách nhiệm truy vết số lượng. Người phụ trách MEP xác nhận
các kích thước và cấu tạo còn thiếu trước khi phát hành gia công.

## 1. Khoanh phạm vi và khóa nguồn

- Ghi công trình, tháp, tầng, hệ, đơn vị, ngày, mã bản vẽ, lần sửa và tình trạng duyệt.
  Liệt kê mặt bằng, trục đứng, mặt cắt, chi tiết chế tạo, bảng bóc đầu vào và tầng giáp ranh.
- Giữ nguyên bản gốc. Nếu hai tệp cùng tên, so đường dẫn và SHA-256, ghi riêng
  bản trình duyệt và bản đã chia đốt. Không chọn theo ngày lưu đơn thuần.
- Chọn số R kế tiếp còn trống cho cả hai tệp. Làm trên bản sao. Dữ liệu dự án,
  ảnh, thông tin xác thực và bản xuất trung gian ở ngoài Git.

## 2. Xác nhận trên CAD

Dùng [công cụ MCP](../mcp-reference.md). Kiểm tra theo thứ tự sau cho **từng** DWG.

1. Gọi `cad_status(app="autocad")`. Nếu mất kết nối, kiểm tra tiến trình AutoCAD,
   tài liệu đang mở và add-in. Trạng thái kết nối chưa xác nhận đúng bản vẽ.
2. Gọi `cad_query(app="autocad", query="drawing_info", limit=1)`.
   So đường dẫn, documentId và đơn vị. Dừng đo nếu sai nguồn hoặc chưa rõ tỷ lệ.
3. Tra `cad_catalog` rồi dùng `entity_geometry` cho lô handle cần đo.
   Kiểm documentId khi đổi tài liệu, danh sách thiếu, phân trang và thông báo cắt kết quả.
   Không suy tổng từ một trang. Với block lồng hoặc hình chiếu đảo trục, kiểm lại
   phép biến đổi và hai điểm đo trên hình gốc. Nếu dùng DXF bổ trợ, ghi DWG đã xuất.
4. Ghi khóa gồm bản nguồn, hệ, tuyến, đốt, handle và chỉ số phần tử trong cụm.
   Ghi riêng tọa độ gốc và độ dịch khi tách hệ. Phân biệt nhãn, hình chiếu và vật tư.
   Khi ghi qua bridge, dùng `cad_preview`, trình người dùng duyệt rồi mới
   `cad_commit`. Nếu kết quả chưa rõ, đọc lại trước khi quyết định bước tiếp.

## 3. Đo và xử lý sai khác

| Hạng mục | Cách kiểm | Khi thiếu căn cứ |
|---|---|---|
| Đốt thẳng, côn, chân rẽ | Đo cùng hai mặt trên mặt bằng và mặt cắt. Lưu số thô, hiệu có dấu, L dự toán và lý do làm tròn. | Tách xác nhận chiều dài khỏi xác nhận tiết diện. Đúng L chưa đủ để đổi cỡ cửa. |
| Trục đứng, hộp | Xác định cao độ hai đầu và mặt chuyển tiếp. Đo sâu hộp theo trục cổ. | Sơ đồ nguyên lý, ký hiệu đi lên, kích thước lưới và viền không xác định L. Để trống L đo, giữ riêng L tạm. |
| Gót và bích | Chiếu từng cửa về cùng trục đốt. Kiểm loại bích, cấp chịu lửa và giới hạn chiều dài theo đúng bảng chế tạo. | Nếu mọi cách chia đều giao, ghi yêu cầu chi tiết nối. Không tự đổi loại bích hoặc dùng tấm vượt giới hạn. |
| Giá đỡ | Đo tim hai tai, cỡ ống, bề rộng giá, khoảng đến bích và tuyến ngang. Phân biệt đầu ống với tim giá. | Ghi riêng phương án thêm, dịch, giữ hoặc chờ. Kiểm mặt cắt, tải và nền neo trước khi khoan. |

Dùng dung sai và giới hạn của hồ sơ đang xét. Hai phép kiểm hình chiếu dưới đây
chưa tính bề rộng bích, khoảng hở và khả năng chịu tải.

- Đốt dài L chia hai phần dương, mỗi phần tối đa M. Vị trí chia x phải thỏa
  `0 < x < L` và `L − M ≤ x ≤ M`. Nếu L > 2M thì hai phần không đủ.
  Hợp các vùng mở trên cùng đốt trước khi tìm khoảng trống. Giữ số đo vượt mép
  để kiểm đốt bên cạnh. Ví dụ L = 1.400 và M = 1.110 mm cho dải 290–1.110 mm.
  Cửa từ 50 đến 1.350 mm phủ cả dải.
- Hai tim tại A < B, giới hạn nhịp S. Tim bổ sung phải nằm giữa A và B và trong
  `[B − S, A + S]`. Nếu B − A > 2S thì một tim không đủ. So dải này với
  hình chiếu cửa và ống khác. Giao trên mặt bằng cần kiểm thêm cao độ.
  Nếu dịch giá, tính lại cả hai nhịp kề và phần đầu vươn.

## 4. Chốt bảng và nghiệm thu bản giao

- Excel gồm tổng theo tuyến và chiều dày, chi tiết, liên kết đốt CAD, phần loại trừ
  và danh sách chờ. Tính diện tích theo công thức đã duyệt cho từng loại.
  Với dòng gộp, đối chiếu tổng diện tích từng đốt và số lượng, không nhân lặp.
  Tách phần đã tính tầng khác, cửa, phụ kiện và giá. Diện tích chờ đã trong tổng
  chỉ là tập con. Ô đo trống khác số 0. Cột tính thử không ghi đè dự toán.
- DWG có bảng tra theo cùng mã, đơn vị và tọa độ. Tách lớp phương án khỏi
  hình đã duyệt. Ghi rõ trạng thái dự toán hay phát hành trên cả hai tệp.
- Mở lại Excel, tính lại công thức, kiểm ô lỗi, liên kết ngoài và ảnh.
  Thử nhập L bằng dự toán để kiểm chênh lệch bằng 0, rồi trả ô thử về trạng thái đầu.
  So tổng chi tiết với tổng đốt và tổng từng tuyến trước làm tròn.
- Mở lại đúng DWG giao qua bridge. Đối chiếu lớp, mã, hình học đã sửa và các
  đối tượng phải giữ. Kiểm từng ngoại lệ ở cả hai tệp. Nếu sai, giữ bản trước
  và sửa trên bản sao. Báo rõ phần chưa đo hoặc chưa kiểm qua bridge.

### Mẫu biên bản cho mỗi lần giao

| Mã / tuyến / đốt | Nguồn, lần sửa, handle | Mốc đo, đơn vị | Đo / dự toán / chênh | Đã trong tổng? | Quyết định, người xác nhận |
|---|---|---|---|---|---|
| … | … | … | … | … | … |

Ghi thêm tên hai tệp, tổng cấu kiện, m² theo độ dày, giá hiện hữu và đề xuất,
sai lệch kiểm chéo, các mã chờ và bằng chứng cần bổ sung.

## 5. Dọn phiên bản khi được yêu cầu

Chỉ dọn sau nghiệm thu trong đúng thư mục đã giao. Lập danh sách giữ và danh sách
dọn theo đường dẫn thực. Giữ nguồn và cặp mới nhất. Kiểm bản sao duy nhất trong
thư mục sao lưu, liên kết và tệp đang mở. Bỏ qua tệp có thay đổi chưa lưu.
Chỉ dọn bản sao lưu khi yêu cầu bao gồm chúng. Ưu tiên Thùng rác, đối chiếu lại
danh sách và SHA-256 của tệp giữ. Nếu tệp bị khóa, ghi rõ phần chưa kiểm.

Người duy trì tài liệu CAD cập nhật hướng dẫn khi đổi hợp đồng bridge, mẫu bảng
hoặc quy tắc nghiệm thu.
