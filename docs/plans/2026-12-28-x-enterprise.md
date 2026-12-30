# X-Enterprise · Kế hoạch từ 0.6.0 đến 0.12.0 và định hướng tiếp theo

Ngày 28/12/2026 · Mốc đối chiếu `1a59cb0` · [Quyết định D-056](../autopilot/DECISIONS.md) · [Công việc đợt đầu](../autopilot/PLAN.md)

**Mục tiêu 0.12.0** là giúp một kỹ sư trên Windows đối chiếu bản vẽ thông gió với bảng đặt hàng Excel, chuyển cho người kiểm tra một báo cáo truy được từng dòng về nguồn và tiếp tục công việc sau khi đóng máy. Khi mất mạng hoặc tắt AI, phép đối chiếu vẫn cho cùng kết quả.

**Quyết định đầu tư.** Dùng quy trình này để kiểm tra liệu việc gom Tệp, CAD, Office và AI vào một không gian dự án có thực sự tiết kiệm thời gian. Trong hai tuần đầu phải có một bảng chênh lệch tái lập được từ dữ liệu giả. Nếu sai nguồn hoặc nhầm đơn vị, sửa luồng dữ liệu trước khi mở rộng giao diện. X-Enterprise là thương hiệu sản phẩm. X-MCP tiếp tục là tên thành phần kết nối.

## 1. Đích đến của người dùng

Một kỹ sư mở dự án hôm qua. Trang tổng quan hiện phiên bản hồ sơ, lần chạy dở và việc chờ duyệt. Kỹ sư nhấn `Ctrl+K`, chọn **Đối chiếu đơn ống gió**, xác nhận bản vẽ, khung, hệ, đơn vị, tệp Excel và sheet. Ứng dụng hiện hai cột nguồn, bảng sai khác và nút mở đúng vị trí. AI có thể giải thích một dòng bằng tiếng Việt kèm trích dẫn. Kỹ sư xuất một tệp mới. Người kiểm tra mở lại, xác minh và ghi nhận kết luận. Nếu bản vẽ đổi, kết luận cũ vẫn còn trong lịch sử nhưng mất hiệu lực cho lần hiện tại.

| Người dùng | Việc phải làm được | Dấu hiệu thất bại |
|---|---|---|
| Kỹ sư lập hồ sơ | Chọn phạm vi, chạy, hủy, mở lại và xuất báo cáo | Phải sửa bản gốc, nhập lại toàn bộ hay lệ thuộc API |
| Người kiểm tra | Từ một dòng lần về đúng bản vẽ và ô Excel, trả lại dòng nghi vấn | Mở nhầm bản, thiếu căn cứ hoặc chỉ thấy kết luận của AI |
| Người quản lý dự án | Thấy phần đã kiểm, chưa đủ dữ liệu và người chịu trách nhiệm | Báo cáo dở được hiểu là đã duyệt |
| Quản trị viên khi dùng X-Project | Cấp và thu hồi quyền theo dự án, kiểm tra lịch sử, phục hồi | Có thể đọc chéo dự án hoặc phục hồi nhầm phiên bản |

Bản 0.12.0 hỗ trợ **một máy, một phạm vi đã chọn, thân ống gió chữ nhật, số lượng nguyên theo cái**. Bàn giao bằng gói báo cáo. Phân quyền duyệt độc lập qua mạng thuộc X-Project. Chưa tính giá, định mức, toàn bộ BOQ, phụ kiện hay chứng nhận hồ sơ. Chưa ghi DWG, sửa Excel gốc hoặc điều khiển Revit trong quy trình này.

## 2. Xuất phát điểm và việc cần bảo toàn

| Bằng chứng trong kho ở mốc đối chiếu | Khoảng trống cần xử lý |
|---|---|
| [Desktop](../../desktop/README.md) dùng C# và Avalonia. Tệp, Trò chuyện, Studio, X-Launch và X-Typing có lối mở riêng. | Liên kết theo dự án mà vẫn giữ bản nháp và lịch sử riêng của từng cửa sổ. |
| [Trình cập nhật](../../desktop/XEnterprise/Services/ReleaseUpdate.cs) ghép đúng tên `XMCP-Setup-<version>.exe` từ bản ổn định mới nhất. [Bộ dựng](../../scripts/build-installer.py) dùng tên cũ cho cả EXE và ZIP. | Máy 0.6.0 sẽ bỏ lỡ bản chỉ có tên mới. Xem kế hoạch chuyển tiếp bên dưới. |
| [Công cụ MEP](../../tools/mep_audit.py), [bộ ghép đơn](../../tools/mep_orders.py) và [bài thử hình học](../../tools/test_mep_evidence.py) đã có. [Nghiên cứu đối soát](../research/2026-12-20-doi-soat-hinh-hoc.md) nêu giới hạn. | Chứng minh được phạm vi, nguồn, tính duy nhất và cách xử lý thiếu dữ liệu ở luồng desktop. |
| [Tìm kiếm dự án](../../src/xmcp/project_search.py), [bộ nhớ](../../src/xmcp/memory.py) và [dịch vụ AI](../../desktop/AI-PROVIDERS.md) có sẵn. | Kiểm quyền lại khi mở trích dẫn và trước khi gửi dữ liệu. Tách bằng chứng gốc khỏi ghi nhớ của AI. |
| [Thử nghiệm phân công](../adr/0004-xe-project.md) có kho và danh tính riêng. [Đặc tả LAN](../specs/X-Enterprise.md) giới hạn mức tin cậy. | Chưa thể coi hub hiện hành là ranh giới bảo mật giữa phòng ban. Revit chưa có bằng chứng nghiệm thu. |

### Phát hành và đổi tên

Ngày lập kế hoạch, GitHub đang công bố 0.5.0. [GO 0.6.0](../ops/GO-NO-GO-v0.6.0.md) gắn với nội dung ứng viên. Đã có lần kiểm đạt trên `1a59cb0`. Vòng phát hành sau đó dừng vì thiếu workflow tạo tag được phép. Giữ nguyên hai gói, hồ sơ và lịch sử của ứng viên. **Không chuyển chữ ký sang HEAD mới.**

1. **Phụ trách phát hành** xử lý đường phát hành được phép ở PR riêng, tách khỏi đợt tính năng. Thử trên dữ liệu giả các ca sai commit, sai hash, thiếu phê duyệt, tag đã tồn tại và chạy lại. Chỉ công bố sau khi kiểm lại đúng ứng viên, xác minh quyền và điều kiện G7. Nếu phải dựng lại nội dung khác, xin GO cho đúng nội dung đó. Không tạo tag thủ công để lách chặn.
2. **Từ bản tiếp theo**, tiêu đề `X-Enterprise v<version>`, tệp chính `X-Enterprise-Setup-<version>.exe` và `X-Enterprise-Bridge-<version>.zip`. Giữ `AppId`, thư mục dữ liệu, lệnh `xmcp` và nhận dạng add-in. Kiểm các tham chiếu đến tên cũ trong trình dựng, kiểm thử, hướng dẫn và trình cập nhật.
3. Nếu hỗ trợ máy 0.6.0, mỗi bản ổn định mới phải kèm bản sao EXE mang tên cũ, cùng số byte và SHA-256. Một bản chuyển tiếp duy nhất dễ bị bỏ qua vì máy cũ chỉ hỏi bản mới nhất. Trình mới ưu tiên tên mới, nhận tên cũ khi vắng tên mới. Từ chối tệp trùng, sai phiên bản, sai hash hoặc hai tên cho nội dung khác nhau. Chỉ ngừng tên phụ sau khi công bố kết thúc hỗ trợ và đường cài thủ công. Với 0.5.0, thử nâng cấp thủ công.
4. Thử cài sạch, nâng cấp và quay lui trên môi trường Windows cô lập có hồ sơ giả. So bản nháp, dữ liệu, cấu hình và khởi động từng mô-đun. Lưu nhật ký đã lọc, hash và kết quả theo [runbook](../ops/RUNBOOK.md). Ký số bộ cài là việc riêng cần chủ dự án cung cấp điều kiện ký. Không đồng nhất chữ ký GO với chữ ký số của EXE.

## 3. Lộ trình bàn giao

Theo [kế hoạch chi tiết X-MEP](x-mep.md) để ghép kết quả AutoCAD, Revit, Excel và Publish vào từng mốc 0.8.0–0.12.0. T-128 tập hợp bằng chứng trước khi bàn giao.

Ước lượng ban đầu cho một kỹ sư làm toàn thời gian, có người kiểm tra nghiệp vụ theo buổi và máy Windows có AutoCAD 2026 khi thử thật. Thời lượng tính từ lúc bắt đầu từng mốc, chưa có hạn hợp đồng. Các số phiên bản là mục tiêu. Mỗi mốc kế thừa kết quả mốc trước, có thể thử phần độc lập trên mẫu khi đường phát hành còn bị chặn.

| Mốc | Thời lượng dự kiến | Kết quả phải trình diễn và cách nghiệm thu |
|---|---:|---|
| **0.6.x · Tương thích và kiểm chứng** | 2–3 tuần | Đợt đầu theo PLAN. Kiểm tên cũ/mới với trình cập nhật giả, kiểm bản cài ở máy thử. Chạy mẫu đối soát cục bộ hai lần cho cùng bảng và không đổi nguồn. Đo cách làm tay. |
| **0.7.0 · Không gian dự án** | 3–5 tuần | X-Core lưu dự án, nguồn và lần chạy. Từ X-Explorer chọn hai nguồn, hủy rồi tiếp tục đúng bản. Đóng cửa sổ chính vẫn dùng được mô-đun riêng. Kiểm hai cửa sổ cùng ghi và mất điện giữa chừng. |
| **0.8.0 · Bàn làm việc** | 4–6 tuần | Trang tổng quan, `Ctrl+K`, bảng nguồn và sai khác, mở đúng dòng và đối tượng. Thử chỉ bàn phím, DPI 100/150/200%, hai màn hình, sáng/tối, lỗi và dữ liệu rỗng. Lưu ảnh và thời gian hoàn thành tác vụ. X-MEP thêm 72 lệnh AutoCAD và kiểm đơn vị. |
| **0.9.0 · Tra cứu có nguồn** | 4–6 tuần | X-Knowledge và X-AI giải thích từng dòng, dẫn nguồn đúng phiên bản. Thử offline, API giả lỗi, thu hồi quyền, tài liệu mâu thuẫn, chỉ dẫn giả trong hồ sơ. Kiểm không gửi dữ liệu khi bị cấm. X-MEP Revit 2024 bổ sung bóc tuyến và kiểm nguồn Excel. |
| **0.10.0 · Kiểm hồ sơ MEP** | Sau 0.9.0 | T-126 xuất PDF, DWG trên bản sao, kiểm thứ tự Sheet, Rev, trang và trùng tên. Xem [T-122 đến T-128](../autopilot/PLAN.md#x-mep). |
| **0.11.0 · AI và quyền thao tác MEP** | Sau 0.10.0 | T-127 tra cứu lệnh cục bộ. Kiểm M6 với ứng dụng đóng, token thử bị thu hồi và lệnh ngoài danh mục. Tách tra cứu cục bộ khỏi ghi qua bridge. Chỉ thao tác đã hỗ trợ mới có thể xem trước và xin duyệt. |
| **0.12.0 · Bàn giao hồ sơ** | 5–8 tuần | Đọc bản sao DWG trên AutoCAD 2026, đối chiếu XLSX, xuất báo cáo và lịch sử. Thử phục hồi, cập nhật và các ca nghiệm thu mục 4–5. Bàn giao cho người thứ hai chỉ bằng gói kết quả và nguồn được phép. T-128 kiểm bộ cài X-MEP và khôi phục DWG, RVT, XLSX. |

**Định hướng sau 0.12.0.** Giữ thứ tự ưu tiên, chưa ấn định số phiên bản. Mỗi đợt tăng một phiên bản phụ, kiểm nâng cấp từ bản liền trước và quay lui về bản đó.

| Hạng mục | Thời lượng dự kiến | Kết quả phải trình diễn và cách nghiệm thu |
|---|---:|---|
| **X-Flow** | 3–5 tuần | Sau khi nghiệm thu bàn giao hồ sơ, đóng gói quy trình đã kiểm thành mẫu tự chạy. Mô phỏng gửi sự kiện trùng, mất điện và lỗi giữa chừng. Một đầu vào cho một kết quả, bước ghi phải chờ duyệt. |
| **X-Project** | 5–8 tuần | Dựa trên luồng phân công thử nghiệm. Hai máy, hai người, hai dự án giả. Thử giao, trả, duyệt độc lập, thu hồi, phiên cũ và truy cập chéo. Chỉ thử mạng với kênh được bảo vệ. |
| **Tự triển khai** | Ước lượng lại sau X-Project | Thí điểm tại một đơn vị. Quản trị danh tính, chính sách lưu giữ, nhật ký, sao lưu và phục hồi trên máy mới. Đo tải trước khi chọn kho nhiều người dùng. Không dùng chung tệp SQLite qua mạng. |

Ước lượng cũ 18–28 tuần chưa tính riêng công việc ở 0.10.0 và 0.11.0. Cập nhật dự báo khi có số đo cho hai mốc này. Sau 10 ngày xem lại số việc nghiệm thu, thời gian chờ và việc phải làm lại. Cập nhật dự báo mỗi hai tuần. Nếu chậm, cắt hiệu ứng, tùy biến dashboard và mở rộng nhà cung cấp trước. Giữ kiểm nguồn, quyền, khôi phục và tính đúng của báo cáo.

### Ba lần trình diễn trong 90 ngày đầu

- **Ngày 10 làm việc** · Kỹ sư chạy bộ mẫu, giải thích từng dòng sai lệch. Người kiểm tra đối chiếu độc lập. Cùng buổi xem kết quả kiểm nâng cấp giả lập.
- **Khoảng ngày 45** · Chọn lại dự án, tiếp tục phiên bị gián đoạn và mở đúng nguồn dù có hai tệp trùng tên. Nếu chưa đạt, giữ bước chọn nguồn thủ công.
- **Khoảng ngày 90** · Làm trọn luồng bằng bàn phím trên dữ liệu mẫu, so với cách làm tay. Nếu đã đến 0.9.0, trình diễn thêm giải thích offline. Dùng kết quả để chốt phạm vi thí điểm 0.12.0.

## 4. Hợp đồng đối soát cho đợt thử

**Dữ liệu giả.** Mã mẫu `DEMO`, khung F1, hệ FAD, đơn vị chiều dài mm. Bản trích xuất có phiên bản và mã băm, hai thân ống cùng tiết diện 400 × 200, dài 1000 và 1200 mm, định danh H1 và H2. Sheet `DonHang` dòng 5 đặt một thân dài 1000, dòng 6 đặt một thân dài 1500. Chạy mẫu với dung sai 5 mm cho các số nguyên này. Không coi dung sai thử là tiêu chuẩn thi công.

| Ca | Thay đổi đầu vào | Kết quả bắt buộc |
|---|---|---|
| M1 | Mẫu nguyên trạng | Ghép H1 với dòng 5. Dòng 6 chỉ có ở đơn. H2 chỉ có ở bản vẽ. Ba dòng, tổng hai phía cùng bằng 2 vẫn phát hiện hai sai khác. |
| M2 | Thêm H3 giống H1 | Hiện các ứng viên, đánh dấu cần rà. Không tự xác nhận theo thứ tự đọc hay dùng một phần tử hai lần. |
| M3 | Bỏ đơn vị, chiều cao hoặc thay hệ | Không tự đoán. Thiếu dữ liệu phải có lý do. Khác hệ không ghép. Phân biệt số 0, ô trống, công thức chưa xác minh và dòng ngoài phạm vi. |
| M4 | Đổi một nguồn sau khi xem trước, hoặc hai sheet phù hợp | Chặn xác nhận kết quả cũ, yêu cầu chọn đúng sheet hoặc chạy lại. Giữ lịch sử cũ gắn phiên bản cũ. |
| M5 | Mất kết nối, hủy, hai tiến trình cùng xuất | Không sửa đầu vào, không công bố tệp dở hay đè bản đã có. Thử lại trên cùng nguồn không nhân đôi kết quả. |
| M6 | Bỏ quyền dự án hoặc tắt mạng | Không lộ nội dung, trích dẫn hay chỉ mục đã mất quyền. Nguồn cục bộ còn quyền vẫn đối soát được khi offline. |

**Đầu ra.** Bản mẫu là bảng dữ liệu có cấu trúc. Bản 0.12.0 xuất XLSX mới gồm tóm tắt phạm vi, khớp, chỉ có ở từng phía, cần rà và nhật ký. Lưu mã lần chạy, phiên bản quy tắc, mã băm nguồn, khung, hệ, đơn vị, handle và chỉ số đoạn nếu có, sheet, dòng, thứ tự trong dòng, lý do và người xác nhận. Ô nguồn không tồn tại ở một phía phải ghi rõ. Dữ liệu văn bản từ hồ sơ không được thực thi như công thức.

**Vòng đời.** Chọn nguồn → kiểm phạm vi → tính → chờ rà → xác nhận → xuất. Hủy hoặc thất bại giữ bản tốt cuối. Nguồn đổi làm kết quả cũ hết hiệu lực. Khi chưa rõ phạm vi không được đóng dấu hoàn tất. Với từng phía, số phần tử đủ điều kiện bằng số đã ghép cộng số chỉ có phía đó cộng số chờ rà, đếm mỗi phần tử một lần. Liệt kê riêng dòng không thể quy đổi, tránh cộng vào tổng.

## 5. Thước đo và bằng chứng

| Câu hỏi | Cách đo và mục tiêu đề xuất | Chủ trì |
|---|---|---|
| Có đúng và kiểm lại được? | Bộ chuẩn có đủ M1–M6, người kiểm tra lập đáp án độc lập trước khi chạy. Đúng mọi ca chuẩn và 100% dòng truy được về nguồn tương ứng. Một ghép sai được tự duyệt là lỗi chặn. | Kỹ sư MEP |
| Có tiết kiệm thời gian? | Ba người, mỗi người hai cặp bài tương đương, đổi thứ tự làm tay và dùng app. Đo từ chọn hồ sơ đến báo cáo đã rà, gồm thời gian sửa. Mục tiêu giảm ít nhất 30% trung vị thời gian theo cặp mà không tăng lỗi bỏ sót. Ghi cả lần thất bại. | Phụ trách sản phẩm |
| Có an toàn khi gián đoạn? | So hash đầu vào trước và sau, kiểm không ghi ngoài vùng cho phép, không gửi ra mạng trong chế độ offline, khôi phục được bản tốt cuối cho mọi ca thử. | Phụ trách kiểm thử |
| Có phản hồi nhanh? | Ghi cấu hình máy, số tệp và kích thước chỉ mục. Đo 20 lượt mở lạnh và 100 thao tác trên cùng bộ 10.000 mục. Mục tiêu p95 mở dưới 2 giây, thao tác dưới 100 ms, tìm dưới 300 ms. Đo riêng khi nạp AI. | Desktop |
| Có nhẹ khi nghỉ? | Trên máy chuẩn, sau 5 phút ổn định đo tổng tiến trình ứng dụng chưa nạp mô hình trong 60 giây. Mục tiêu ban đầu RAM dưới 200 MB, CPU trung bình dưới 1%. | Desktop |

Các con số là giả thuyết sản phẩm cần đo. Lưu bảng kết quả gồm mã ca, commit, môi trường, dữ liệu giả, đáp án, kết quả thực, thời gian, người rà và liên kết bằng chứng. Nếu thiếu máy hoặc người thử, ghi **chưa kiểm chứng**. Không dùng kết quả mô phỏng để tuyên bố tương thích AutoCAD hay năng suất thực tế.

## 6. Phạm vi kỹ thuật và vận hành

- **X-Core, X-Explorer, X-Command, X-Timeline.** Giữ desktop C# và Avalonia, không WebView. Dùng chung mã dự án, nguồn và mã lần chạy. Giữ tiến trình độc lập và chỉ mở dịch vụ nặng khi cần. Lịch sử có thể phục hồi kết quả do ứng dụng quản lý, không hứa hoàn tác mọi thay đổi bên ngoài.
- **X-CAD, X-Office, X-MCP.** Giữ add-in C# và hub Python. Mã xác định tính toán và kiểm đơn vị. Kiểm lại đúng tài liệu, phạm vi và quyền lúc dùng. Nếu phát triển tính năng ghi riêng sau này, phải có xem trước, phê duyệt, bản sao và diễn tập phục hồi.
- **X-AI và X-Knowledge.** Mặc định xử lý cục bộ. Chế độ kết hợp hoặc API phải hiển thị đích, nội dung được gửi và giới hạn chi phí. Giữ DPAPI theo tài khoản Windows. Không gửi khóa cho mô hình, không tự chuyển sang dịch vụ ngoài khi mô hình cục bộ lỗi. AI chỉ giải thích hoặc đề xuất.
- **X-Resource.** Đo I/O, tìm kiếm, RAM và GPU trước. Nếu có điểm nghẽn, thử một thành phần Rust sau giao diện nhỏ trong tối đa ba ngày, so cùng dữ liệu với bản hiện tại. Chỉ giữ khi kết quả đúng, cải thiện đáng kể và có đường lùi. Ghi ADR khi chốt thay đổi kiến trúc.
- **X-Studio, X-Launch, X-Typing.** Duy trì khả năng mở riêng, kiểm tương thích mỗi bản. X-Typing theo nguồn chính đã ghim, kiểm bản vá và thử gõ tiếng Việt. X-Launch chỉ quản lý đường dẫn và cách mở repo ngoài. Hoãn mở rộng dựng phim, kho tiện ích, tự cập nhật độc lập từng mô-đun và các gói thương mại đến khi có số liệu sử dụng và hợp đồng tương thích.

## 7. Rủi ro cần xử lý trước khi mở rộng

| Mốc kiểm | Dấu hiệu | Chủ trì và ứng phó |
|---|---|---|
| Trước mỗi phát hành | Chưa có đường tạo tag hợp lệ, sai chữ ký hoặc thiếu tệp tương thích | Phát hành giữ bản ổn định trước, xử lý riêng quy trình và thử phục hồi. Tiếp tục thử tính năng trên nhánh riêng. |
| Ngày 10 và trước 0.12.0 | Hình học thiếu chiều cao hoặc dữ liệu nhiều khung bị cộng lẫn | MEP thu hẹp mẫu, tách khung, hiển thị danh sách loại trừ. Chưa mở rộng sang hệ khác. |
| Trước 0.9.0 | Trích dẫn cũ còn đọc được sau thu hồi | Hub chặn truy cập, làm mới quyền và hủy chỉ mục liên quan. Tắt tra cứu phạm vi đó đến khi kiểm lại. |
| Trước 0.12.0 | Thiếu bản thử AutoCAD thật hoặc thời gian không cải thiện | Sản phẩm giữ nhãn thử nghiệm, xem lại thao tác tốn thời gian nhất với người dùng. |
| Trước X-Project | Hai vai trò thấy dữ liệu của nhau ngoài quyền | Dừng thí điểm LAN, giữ vận hành một máy, thử lại với tài khoản và dữ liệu giả. |

Ở cuối mỗi mốc, lập PLAN tiếp theo từ kết quả trình diễn, danh sách lỗi và số đo thực tế. Mỗi lát một PR theo quy định kho. Tách thay đổi chính sách, CI và migration khỏi thay đổi nghiệp vụ. Không tự cấp quyền production trong kế hoạch.
