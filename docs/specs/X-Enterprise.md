# X-Enterprise | Đặc tả sản phẩm và triển khai mạng nội bộ

Bản 1 • Một doanh nghiệp, nhiều máy trạm • Nền tham chiếu X-MCP 0.5.0

## 1. Phạm vi và tiêu chí thành công

Một kỹ sư khởi tạo hồ sơ MEP trên máy A. Người kiểm tra trên máy B nhận bàn giao qua hub, truy được nguồn và phiên bản, ghi nhận sai khác rồi chuyển lại cho kỹ sư duyệt. Máy mới được vào mạng qua cấu hình thông thường của công ty. Quản trị viên cấp danh tính cho từng tác nhân, không phải duy trì danh sách tên máy.

**Trong PR này** có chế độ LAN cho hub HTTP, cấu hình URL máy khách, kiểm tra nguồn, tài liệu vận hành và kiểm thử. Tên kho, lệnh `xmcp`, gói, dữ liệu, token, cấu hình cũ và bộ cài giữ nguyên. Các mục 4–8 là yêu cầu phát triển tiếp. Chưa dùng hub hiện tại để cách ly các phòng ban có mức tin cậy khác nhau.

## 2. Hợp đồng mạng đang triển khai

| Thuộc tính | Một máy | LAN |
|---|---|---|
| Lệnh | `xmcp serve` | `xmcp serve --host 192.168.10.20 --port 8930` |
| Giao diện | Mặc định 127.0.0.1 | Một IP cụ thể của máy chủ trong RFC 1918 hoặc IPv6 ULA |
| Nguồn TCP | Loopback | Loopback, 10/8, 172.16/12, 192.168/16, fc00::/7 |
| HTTP Host | Danh sách loopback hiện hữu | Thêm IP riêng, tên máy đơn và tên DNS hợp lệ, kể cả hậu tố riêng |
| Origin | CLI có thể bỏ qua. Nếu gửi phải là HTTP(S) loopback hợp lệ | Giữ chính sách như một máy |
| Xác thực | Bearer từng request | Như một máy, kể cả khi tên máy đã từng kết nối |

Địa chỉ nghe quyết định chế độ. Cấm bind wildcard, IP Internet và tên miền. Cổng từ 1 đến 65535. Hub dùng nguồn socket thật, bỏ qua thông tin proxy. Mọi dải riêng có đường định tuyến tới máy chủ đều có thể tới bước xác thực. Dùng tường lửa để giới hạn VLAN. Tên DNS trong Host là bí danh, không chứng minh danh tính, không được tra cứu hoặc dùng làm đích gọi ra. Sau khi xác thực, hub đưa Host về IP và cổng lắng nghe trước khi chuyển vào SDK.

Cùng chính sách áp dụng cho `/mcp`, `/mcp/cad`, `/mcp/branch`. Header bảo mật lặp trả 400, nguồn hoặc Origin ngoài phạm vi trả 403, Host thiếu hoặc sai trả 421, token thiếu hoặc sai trả 401. Không thay đổi stdio. Add-in và bridge CAD vẫn chạy trên máy hub qua loopback. Quyền ghi CAD và bước xem trước vẫn bắt buộc.

## 3. Vận hành thử trên hai máy

1. Chọn máy hub có IP riêng ổn định, sao lưu kho theo [runbook](../ops/RUNBOOK.md). Dừng tiến trình hub cũ nếu cùng dùng kho. Chỉ mở TCP 8930 cho mạng dự kiến. Không chuyển tiếp cổng Internet hoặc đặt sau proxy chuyển tiếp nguồn thành IP riêng.
2. Trên hub, chạy `xmcp token create mep-b --program codex`. Cấp token một lần qua kênh riêng. Không dùng token quản trị chung. Khởi động bằng lệnh LAN ở bảng trên với IP thật.
3. Trên máy B, chạy `xmcp config codex --host 192.168.10.20`, thêm kết quả vào cấu hình và đặt biến bí mật `XMCP_TOKEN_CODEX` trước khi mở client. Có thể thay IP trong URL bằng tên DNS nội bộ tin cậy. Không chạy lệnh cấp token trên kho riêng của B.
4. Kiểm tra initialize và tools/list từ B. Đổi sang tên DNS mới của hub rồi kết nối lại. Thử thiếu token và token sai. Với máy A dùng client cục bộ, cập nhật URL sang IP LAN vì tiến trình chỉ nghe một địa chỉ.
5. HTTP thuần để lộ token và nội dung nếu đường truyền bị nghe lén. Chỉ thử trên LAN cách ly đáng tin hoặc qua VPN mã hóa. Khi nghi lộ, chạy `xmcp token rotate mep-b` trên hub và thay token tại B.
6. Hoàn tác bằng cách dừng hub LAN, đóng quy tắc tường lửa, chạy `xmcp serve` và khôi phục URL loopback. Kiểm tra B mất kết nối và A đọc được dữ liệu cũ. Không có migration cơ sở dữ liệu trong bước này.

## 4. Kiến trúc đích

### Chạy thử luồng phân công biệt lập

Theo [ADR-0004](../adr/0004-xe-project.md), dùng môi trường phát triển đã cài gói xmcp, tài khoản thử và dữ liệu giả. Chạy trên một máy. Chuẩn bị thư mục riêng chỉ tài khoản quản trị đọc được để chứa token. Trên Windows kiểm ACL của thư mục trước khi tạo tệp. Ví dụ dưới đây dùng thư mục riêng đã có trong hồ sơ người dùng. Tệp token phải chưa tồn tại.

```powershell
python -m xmcp.xe register lead --token-file "$HOME/xe-private/lead.token"
python -m xmcp.xe register engineer --token-file "$HOME/xe-private/engineer.token"
python -m xmcp.xe register bot --owner engineer --token-file "$HOME/xe-private/bot.token"
python -m xmcp.xe register reviewer --token-file "$HOME/xe-private/reviewer.token"
python -m xmcp.xe grant lead DEMO lead
python -m xmcp.xe grant engineer DEMO engineer
python -m xmcp.xe grant bot DEMO engineer
python -m xmcp.xe grant reviewer DEMO reviewer
python -m xmcp.xe serve
```

Máy khách dùng Bearer riêng tại `http://127.0.0.1:8931/mcp`. Công cụ `xe_task` nhận `project=DEMO` và mã `task`. Khi ghi, chuyển phiên bản nhận được sang bước kế tiếp.

| Vai trò | action | Dữ liệu |
|---|---|---|
| Chủ nhiệm | create | version 0, assignee bot, source ghi tệp và phiên bản, digest SHA-256 chữ thường, text mô tả mục tiêu |
| Chủ nhiệm | ready | version 1 |
| Bot | claim | version 2, giữ 15 phút. Khi hết hạn nhận lại bằng phiên bản hiện tại |
| Bot | submit | version 3, digest của nguồn, text ghi thay đổi, bằng chứng, lỗi và phần còn lại |
| Người duyệt độc lập | approve hoặc return | version 4, digest đã đối chiếu, thêm text ghi lý do nếu trả lại |
| Thành viên | list, read hoặc search | read cần mã việc. search lọc text trên kết quả đã duyệt. Tối đa 50 dòng |
| Chủ nhiệm | withdraw | Phiên bản hiện tại. Ẩn khỏi truy vấn và chặn ghi tiếp |

Thu hồi toàn bộ danh tính thử bằng `python -m xmcp.xe revoke engineer`. Bot của người đó cũng mất quyền. Kiểm thử tự động bằng `python -m unittest tests.test_enterprise`.

Giới hạn thử nghiệm gồm quyền mặc định 30 ngày và kết quả đã duyệt hiển thị 30 ngày. Bản ghi vẫn tồn tại trong SQLite. Digest do máy khách cung cấp, máy chủ chưa kiểm tệp gốc. Phê duyệt tạo bản ghi nội bộ, chưa xuất tài liệu hoặc ghi CAD. Chưa nghiệm thu triển khai công ty.

Giữ một ứng dụng chia module. XE Core quản lý giao dịch, cấu hình và nhật ký. XE Launch chọn dự án và kết nối. XE Agents quản lý tác vụ. XE Memory quản lý tri thức. XE Bridge chuyển yêu cầu đến phần mềm trên đúng máy. Mọi đường vào dùng chung kiểm tra quyền ở máy chủ.

Hub sở hữu SQLite trên đĩa cục bộ. Máy trạm chỉ gọi API, không mở trực tiếp tệp DB qua mạng. Khi mất WAN, tra cứu, phân công và bàn giao nội bộ vẫn hoạt động nếu hub còn kết nối. Tính năng phụ thuộc nhà cung cấp bên ngoài phải báo tình trạng ngoại tuyến. Khi mất hub, cho lưu bản nháp cục bộ và yêu cầu xác nhận lại phiên bản trước khi gửi. Không tự phát lại lệnh ghi CAD.

## 5. Dữ liệu và quyền đích

| Thực thể | Trường bắt buộc và ràng buộc |
|---|---|
| Company, Department | ID bền vững, tên, trạng thái. Một phòng thuộc một công ty |
| Principal | ID, loại người hoặc agent, chủ sở hữu, trạng thái, thời điểm thu hồi |
| Membership | Principal, phạm vi, vai trò, hạn dùng. Không trùng bộ ba đầu |
| Project, Document | Mã dự án duy nhất trong công ty. Tài liệu có nguồn, phiên bản, dấu kiểm nội dung và trạng thái duyệt |
| Task, Lease | Dự án, người giao, bên nhận, trạng thái, phiên bản, hạn giữ UTC. Tối đa một lease còn hiệu lực |
| Memory | Phạm vi, nguồn và phiên bản, người đề xuất, người duyệt, trạng thái, hạn lưu |
| AuditEvent | ID yêu cầu, chủ thể, hành động, đối tượng, kết quả, thời điểm UTC. Loại bỏ token và nội dung nhạy cảm |

Mặc định từ chối. Quản trị viên cấp và thu hồi quyền. Chủ nhiệm phân công trong dự án. Kỹ sư đề xuất thay đổi. Người duyệt xác nhận phát hành. Quyền agent là giao của quyền được cấp, quyền người ủy nhiệm và phạm vi nhiệm vụ. Kiểm lại khi đọc nguồn, tìm kiếm, nhận bàn giao và ngay trước khi ghi. Thu hồi phải có hiệu lực từ yêu cầu tiếp theo, kể cả với phiên đang mở.

## 6. Luồng nghiệp vụ đích

1. **Tiếp nhận**. Lưu danh sách tệp, phiên bản, đơn vị, người nhập và mã dự án. Tệp không đọc được phải có lỗi riêng. Giữ nguyên bản gốc.
2. **Nhận việc**. Chuyển nháp → sẵn sàng → đang xử lý bằng giao dịch kiểm phiên bản. Hai agent nhận cùng lúc chỉ một bên thắng. Hết hạn giữ thì bên cũ mất quyền hoàn tất.
3. **Rà soát**. Phân loại DWG, kiểm Xref, đối chiếu danh mục, xuất PDF và bảng Excel vào thư mục riêng từng lần chạy. Ghi rõ nguồn tới bản vẽ, trang hoặc ô. Không tự suy khối lượng từ kết quả thiếu.
4. **Bàn giao**. Gói gồm mục tiêu, đầu vào, thay đổi, bằng chứng, lỗi và việc còn lại. Người nhận xác nhận hoặc trả lại kèm lý do. Nếu nguồn thay đổi, hủy hiệu lực bản xem trước.
5. **Phê duyệt**. Đang xử lý → chờ duyệt → hoàn tất hoặc trả lại. Yêu cầu ghi gắn với đúng chủ thể, tài liệu và phiên bản đã xem trước. Khóa chống lặp bảo đảm gửi lại cùng yêu cầu không phát hành hai lần.
6. **Tri thức**. Chỉ bản đã duyệt mới vào kho dùng chung. Khi thu hồi, loại khỏi tìm kiếm và bộ nhớ đệm. Chỉ gửi dữ liệu cho AI ngoài công ty khi chính sách dự án cho phép.

## 7. Lộ trình và cổng nghiệm thu

| Giai đoạn | Bằng chứng cần có trước khi mở rộng |
|---|---|
| 0. Chuyển tên | Kiểm tra xung đột tên, lập bảng ánh xạ CLI, biến môi trường, đường dẫn và bộ cài. Nâng cấp rồi quay lại trên bản sao có dữ liệu |
| 1. Core và LAN | Kiểm thử cả ba endpoint, nguồn công cộng bị từ chối, máy mới có token kết nối được. Thử trực tiếp trên hai máy trước triển khai |
| 2. Tổ chức | Hai dự án độc lập không thấy dữ liệu nhau qua danh sách, tìm kiếm, đường dẫn trực tiếp hoặc bàn giao |
| 3. Agents | Mô phỏng tranh chấp, mất phiên, nhận lại việc và từ chối kết quả từ lease cũ |
| 4. Knowledge | Truy ngược được nguồn. Kiểm thử thu hồi cả khi có cache và khi mất WAN |
| 5. Engineering | Kỹ sư so sánh đầu ra với bộ hồ sơ chuẩn. Nghiệm thu AutoCAD và Revit riêng |
| 6. Workflow | Ngắt giữa lúc xuất, thử lại không ghi đè bản gốc hoặc tạo hai lần phát hành |
| 7. Công ty | Diễn tập phục hồi, giới hạn mạng, kiểm quyền, mã hóa đường truyền, đo tải thực và ký duyệt vận hành |

## 8. Chuyển đổi và quyết định còn mở

Chỉ chuyển sang PostgreSQL sau khi đo được nhu cầu ghi đồng thời. Trước mỗi migration, dừng ghi, sao lưu, chạy trên bản sao, đối chiếu số bản ghi, quyền và tệp đính kèm. Nếu sai, giữ bản lỗi để điều tra và phục hồi cả ứng dụng lẫn dữ liệu cùng phiên bản. Chưa chốt hệ thống đăng nhập, thời hạn lưu, mức tải, thời gian khôi phục và mức mất dữ liệu chấp nhận được. Chủ hệ thống và phụ trách nghiệp vụ cần xác nhận trước giai đoạn 7.
