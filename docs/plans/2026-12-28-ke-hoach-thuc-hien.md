# X-Enterprise · Kế hoạch thực hiện từ ứng viên 0.6.0 đến 1.0

Ngày 28/12/2026 · Mốc mã `1a59cb0` · [D-056 và D-057](../autopilot/DECISIONS.md) · [Rà soát toàn dự án](../ops/AUDIT-REPORT-2026-12-28.md) · [Lộ trình đến 2.0](2026-12-28-x-enterprise.md)

**Ưu tiên đầu tiên là bảo toàn công việc của người dùng.** Tạm dừng công bố ứng viên 0.6.0. Xử lý tám phát hiện, sau đó chứng minh một kỹ sư có thể đối soát bản vẽ ống gió với đơn Excel trên Windows và bàn giao cho người khác kiểm lại từng dòng. Mốc đầu tiên để quyết định có đầu tư tiếp là buổi trình diễn sau khoảng **16–17 ngày làm việc**.

## 1. Điểm xuất phát và quyết định

Khi chuyển từ mẫu đối soát sang ứng dụng thật, dùng [kế hoạch X-MEP theo phiên bản](x-mep.md) để theo dõi các lần thử và phục hồi.

| Việc | Đã biết vào ngày lập kế hoạch | Hành động |
|---|---|---|
| Bản 0.6.0 | [Chủ dự án đã ký GO](../ops/GO-NO-GO-v0.6.0.md) cho nội dung cũ. Hai gói trên máy khớp SHA-256. Vòng phát hành đang bị chặn tại bước công bố. | Giữ hai gói, chữ ký và mốc quay lui 0.5.0. Người phụ trách phát hành xác minh trạng thái phân phối trước khi chọn số phiên bản tiếp theo. |
| Chất lượng | [CI của main](https://github.com/www-donghanhcungban-org/X-Enterprise/actions/runs/52269059977) đạt. [Sổ rà soát](../ops/AUDIT-STATUS.md) có 5 lỗi chặn phát hành và 3 lỗi phải sửa trong đợt. Bốn ca đã tái hiện. Bốn ca C# còn thiếu lần chạy thực. | Bổ sung từng ca vào kiểm thử hồi quy. Giữ trạng thái mở đến khi có bằng chứng trên bản sửa. |
| Sản phẩm | [PR #169](https://github.com/www-donghanhcungban-org/X-Enterprise/pull/169) ở `b000cde` có lộ trình và T-104…T-113. Hai tài liệu được giữ nguyên trong bản làm việc này. | Dùng [sáu việc bổ sung](../autopilot/PLAN-harden-integrity.md) trước [mười việc sản phẩm](../autopilot/PLAN.md). Số hiệu giữ nguyên để đối chiếu PR. |
| Năng lực hiện có | Desktop Avalonia mở riêng các mô-đun. Hub X-MCP, add-in AutoCAD và [bộ ghép đơn](../../tools/mep_orders.py) đã có. [Thử nghiệm phân công](../adr/0004-xe-project.md) có kho và danh tính riêng. | Tái sử dụng bộ ghép và luồng tệp. Giữ X-MCP là thành phần kết nối. Đo thời gian trước khi quyết định thay công nghệ. |

**Phạm vi 1.0** gồm một kỹ sư, một máy Windows, một khung và hệ đã chọn, thân ống chữ nhật, số lượng nguyên theo cái. Quy trình chỉ đọc nguồn, xuất báo cáo mới, mở lại được khi mất mạng. AI giải thích theo bằng chứng và có thể tắt. Chưa đưa đơn giá, phụ kiện, duyệt BOQ, ghi vào DWG hoặc Excel gốc, Revit hay phân quyền công ty vào lời hứa của 1.0.

## 2. Lịch thực hiện 16–17 ngày

Dự toán cho một kỹ sư toàn thời gian kiêm các vai trò kỹ thuật, một người rà MEP theo buổi và máy thử Windows có AutoCAD 2026. Mỗi dòng là kết quả phải trình ra. Ngày tính từ lúc bắt đầu, chưa tính thời gian chờ quyền, máy hoặc người thử. Hai việc có thể tách nhánh khi phạm vi tệp độc lập và đang chờ CI. Không cộng hai suất nhân lực vào dự toán.

### Đợt A · Ngăn mất dữ liệu, 6–7 ngày công

| Ngày | Việc và phụ trách | Kết quả bắt buộc |
|---|---|---|
| A1 | T-114 · Add-in CAD | Ép bộ đếm giờ và Idle giành cùng một lệnh. Nếu báo chưa bắt đầu thì nhả Idle cũng không ghi DWG. Sau khi nhận lệnh phải trả trạng thái chưa rõ khi hết giờ. |
| A2 | T-115 · Studio và desktop | Đặt sẵn tệp `.xmcp-a.mp3` và `.xmcp-a.mp4`. Cả xuất thành công lẫn hủy sớm phải giữ đúng nội dung của chủ tệp. Hai cửa sổ chỉ dọn tệp của mình. |
| A3 | T-117 · X-Launch | Cửa sổ B sửa dự án A vừa nhập. A hoàn tác phải dừng cả lô khi xung đột. Cấu hình sai kiểu phải được giữ nguyên dù chỉ đổi tùy chọn. |
| A4 | T-118 · Hub CAD | Hai ứng dụng cùng mã job vẫn có kết quả riêng. Hỏi lại không tạo sự kiện trùng. Thời gian còn lại dành cho chuẩn bị phép thử A5. |
| A5 | T-116 · Studio | Người dùng tạo hoặc sửa tệp giữa lúc chép vẫn giữ được tệp. Lỗi ở bước cuối phải phục hồi đồng bộ phim, phụ đề và hồ sơ. Khi không phục hồi được, chỉ rõ nơi giữ bản cứu. |
| A6–A7 | T-119 · Kiểm thử và phát hành | Lưu biên bản có SHA, kết quả từng ca, CI, hai cửa sổ Windows và bản sao DWG. Kiểm lại sổ, tệp và thao tác sau khi khởi động lại. Dành một ngày dự phòng cho lỗi liên tiến trình. |

**Trong ngày đầu**, phụ trách kỹ thuật tái hiện T-114 bằng hàm đếm số lần ghi. Phụ trách kiểm thử chuẩn bị thư mục giả, hai bản cấu hình, hai cửa sổ và bản sao DWG cho A6. Người rà MEP viết đáp án M1 độc lập trước khi xem đầu ra. Nếu chỉ có một người, thực hiện lần lượt và lưu đáp án trước khi chạy thuật toán.

### Đợt B · Thử giá trị sử dụng, 10 ngày công

| Ngày | Việc và phụ trách | Bàn giao và điều kiện đạt |
|---|---|---|
| B1 | T-104 · MEP | Bản trích CAD giả, XLSX giả, đáp án độc lập và cách đo làm tay. Giữ nguyên handle, sheet, dòng và đơn vị. |
| B2 | T-105 · Desktop | Bảng thử chọn bộ cài theo tên mới và cũ. Từ chối trùng tên, sai bản, thiếu mã băm hoặc hai tệp khác nội dung. |
| B3 | T-106 · Desktop | Tích hợp trình cập nhật với máy chủ giả. Thử sai URL, kích thước, mã băm, hủy và tắt tự tải. |
| B4 | T-107 · Đóng gói | Bản kế tiếp có EXE và ZIP mang tên X-Enterprise. Khi còn hỗ trợ máy 0.6.0, cung cấp thêm EXE tên cũ giống từng byte ở mỗi bản ổn định. Giữ AppId, thư mục dữ liệu và lệnh `xmcp`. |
| B5 | T-108 · Dữ liệu MEP | Chọn đúng khung, hệ, đơn vị và sheet. Báo rõ thiếu chiều cao, ô rỗng, số 0, công thức chưa kiểm và nhiều sheet phù hợp. |
| B6 | T-109 · Dữ liệu MEP | Kiểm M1–M3, không ghép khác hệ hoặc chiều cao. Hiện mọi ứng viên nếu mơ hồ. Đếm mỗi phần tử đúng một lần. |
| B7 | T-110 · Dữ liệu MEP | Mỗi dòng có phiên bản quy tắc và dấu vết về nguồn. Thay tệp cùng tên làm mất hiệu lực kết quả cũ, vẫn đọc được lịch sử. |
| B8 | T-111 · Công cụ MEP | Một lệnh tạo JSON mới. Chạy hai lần và so nội dung nghiệp vụ. Hủy trước ghi, thử lại, thử trùng tên. Không thay đổi nguồn. |
| B9 | T-112 · Kiểm thử Windows | Máy cô lập với hồ sơ giả. Cài sạch, nâng thủ công từ 0.5.0, nâng từ ứng viên 0.6.0 và quay lui. Đối chiếu dữ liệu, cấu hình, bản nháp và mở từng mô-đun. |
| B10 | T-113 · Người rà MEP và phụ trách sản phẩm | Trình diễn M1–M4. Người thứ hai kiểm từng dòng, so với đáp án, xem số đo và bằng chứng nâng cấp. Ghi rõ đạt, cần sửa hoặc chưa đo cho từng tiêu chí. |

**Khi thiếu máy thử**, tiếp tục các bài thuần, mẫu MEP và HTTP giả. Có thể trình diễn T-111 độc lập. Giữ T-119, T-112 và phần nghiệm thu T-113 còn thiếu ở trạng thái mở. Lịch dự kiến được tính lại khi có kết quả A2, A7 và B10.

## 3. Buổi trình diễn quyết định đầu tư

Mở dự án giả `DEMO`, khung F1, hệ FAD. Cả hai phía có hai thân ống 400 × 200 mm. Dung sai thử 5 mm chỉ dùng cho mẫu. Người rà phải giải thích được vì sao hai tổng bằng nhau vẫn có hai sai khác.

| Kết quả M1 | Trích CAD | Sheet DonHang | Việc người rà làm |
|---|---|---|---|
| Khớp | H1, dài 1.000 mm | Dòng 5, dài 1.000 mm | Mở đúng hai nguồn và xác nhận |
| Chỉ có trong bản vẽ | H2, dài 1.200 mm | Không có | Rà phần chưa đặt |
| Chỉ có trong đơn | Không có | Dòng 6, dài 1.500 mm | Rà phần đặt khác bản vẽ |

- **M2** thêm H3 giống H1. Hệ thống hiển thị cả hai ứng viên để người rà chọn. **M3** bỏ đơn vị hoặc chiều cao, đổi hệ. Từng phần tử chưa đủ căn cứ phải có lý do riêng.
- **M4** đổi nội dung nguồn sau xem trước hoặc cung cấp hai sheet phù hợp. Chặn xác nhận cũ. Yêu cầu chạy lại hoặc chọn đúng sheet.
- **Được đi tiếp với 0.7** khi đáp án M1–M4 khớp, 100% dòng truy về được nguồn tương ứng, chạy lại cho cùng nội dung, không sửa nguồn và có biên bản về bảo toàn dữ liệu. Nếu sai ghép hoặc mất căn cứ, ưu tiên sửa bước nhập hoặc ghép. Nếu chỉ thiếu số đo năng suất, giữ nhãn thử nghiệm.
- **Trước 1.0**, bổ sung M5 về hủy, chạy trùng, mất kết nối và M6 về thu hồi quyền, ngoại tuyến. So sánh ba người, mỗi người hai cặp bài tương đương, đổi thứ tự làm tay và dùng ứng dụng. Tính tỷ lệ giảm của từng cặp từ lúc chọn nguồn đến báo cáo đã rà, gồm cả sửa lỗi. Mục tiêu trung vị giảm ít nhất 30% và không tăng bỏ sót. Ghi riêng ca thất bại. Chưa có số đo thực tế.

## 4. Lộ trình đầu tư sau buổi thử

| Mốc | Ước lượng kể từ khi vào mốc | Minh chứng để quyết định tiếp |
|---|---:|---|
| 0.7 · Không gian dự án | 3–5 tuần | Đóng, mở, chọn lại đúng nguồn dù trùng tên. Thử mất điện và hai cửa sổ ghi đồng thời. |
| 0.8 · Bàn làm việc | 4–6 tuần | Mở đúng đối tượng và ô Excel từ một dòng. Làm trọn luồng bằng bàn phím, kiểm DPI, sáng tối, lỗi và dữ liệu trống. |
| 0.9 · Tra cứu có nguồn | 4–6 tuần | Trả lời tiếng Việt có nguồn đúng bản. Đối soát cho cùng kết quả khi tắt AI. Thu hồi quyền thì không đọc được cả trích dẫn cũ. |
| 1.0 · Bàn giao hồ sơ | 5–8 tuần | Đọc bản sao DWG trong AutoCAD 2026, xuất XLSX mới kèm lịch sử. Người thứ hai mở và kiểm lại. Đạt M1–M6, phục hồi và nâng cấp. |
| 1.1 → 1.2 → 2.0 | Ước lượng lại khi có dữ liệu thí điểm | Tự động hóa luồng đã kiểm, rồi giao và duyệt giữa hai máy theo [đặc tả LAN](../specs/X-Enterprise.md). Chỉ sau đó thử tự triển khai, sao lưu và khôi phục trên máy mới. |

Nếu làm tuần tự, 16–17 ngày đầu cộng 16–25 tuần cho 0.7–1.0 tương đương **khoảng 19–29 tuần làm việc** với tuần 5 ngày. Đây là dự báo mới sau D-057. Mỗi hai tuần đối chiếu số việc nghiệm thu, thời gian chờ và lỗi làm lại. Nếu trễ, giảm tùy biến giao diện, hiệu ứng và mở rộng nhà cung cấp AI trước. Giữ tiêu chí đúng nguồn, quyền và phục hồi.

## 5. Vận hành và các việc có hạn

| Thời điểm | Chủ trì | Việc phải kiểm |
|---|---|---|
| Trước mỗi PR | Kỹ sư phụ trách | Một thay đổi nhỏ, bằng chứng trước và sau, bộ kiểm liên quan và cổng kho. Kiểm PR đang mở theo thứ tự. Không gộp sửa nghiệp vụ với sửa chính sách hay CI. |
| Trước 15/01/2027 | Phát hành và desktop | Rà AUD-CI-002, AUD-HAR-007, AUD-PERF-005, AUD-XFEAT-012. AUD-CI-001 đã tách môi trường tại #139, đối chiếu lại trong đợt này. |
| Trước 22/01/2027 | Phụ trách phụ thuộc | Kiểm lại ngoại lệ Pillow trong [sổ ngoại lệ](../../security-exceptions.json) với nguồn hiện hành và phạm vi thực dùng. Không mặc nhiên gia hạn. |
| Trước 24/01/2027 | Kỹ sư và kiểm thử | Rà AUD-CODE-013, AUD-TEST-002, AUD-DEP-005. Tách các ca còn tái hiện thành việc có bài kiểm cụ thể. |
| Trước công bố | Phát hành và chủ dự án | Tách PR về quy trình phát hành được phép. Thử sai commit, sai mã băm, thiếu duyệt, trùng tag, chạy lặp và quay lui. Kiểm G7, mã băm từng gói, CI, quyết định chủ dự án cho đúng nội dung mới. |

**Quy tắc dừng.** Không dùng dữ liệu khách hàng, tiền, khóa thật hay tự tạo tag trong kế hoạch. Nếu thử nghiệm gây ghi ngoài phạm vi, ngừng thao tác ghi, bảo toàn bản gốc cùng nhật ký đã lọc và quay lại [quy trình phục hồi](../ops/RUNBOOK.md). Kết quả buổi thử được ghi riêng với quyết định phát hành.
