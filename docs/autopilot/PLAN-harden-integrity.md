# X-Enterprise · Bảo toàn dữ liệu trước đợt thử MEP

Ngày 28/12/2026 · [D-057](DECISIONS.md) · [Kế hoạch tổng hợp](../plans/2026-12-28-ke-hoach-thuc-hien.md) · [Tám ca cần kiểm](../ops/AUDIT-REPORT-2026-12-28.md) · [Sổ audit](../ops/AUDIT-STATUS.md)

## Đầu ra và phạm vi

Sáu việc bổ sung trước [T-104 đến T-113](PLAN.md). Số thứ tự tiếp nối sổ đã có trên PR #169. Lịch dự kiến 6–7 ngày công, một kỹ sư, tối đa hai nhánh đang làm khi chờ CI. Chưa khởi động lại vòng phát hành bị chặn. Không sửa tệp cài đặt, quyết định GO hoặc VERSION trong đợt này.

- Dùng dữ liệu giả. Tạo bài tái hiện đỏ ở mã cũ, sửa, chạy lại bài đó và bộ liên quan. Lưu tên bài, SHA trước/sau, kết quả, số bỏ qua và đường dẫn CI ở mỗi PR. Các lệnh Gate bên dưới là lệnh nghiệm thu dự kiến trên Windows từ gốc kho.
- Mỗi việc một PR. Kiểm tra đúng SHA ở nhánh đích sau gộp. T-119 cập nhật sổ chung sau khi có bằng chứng cho từng bản sửa. Chạy `python3 .xtemplates/scripts/xt.py plan waves --plan docs/autopilot/PLAN-harden-integrity.md --max 2` để kiểm phụ thuộc.
- Dự toán tối đa 24 vòng, 1.200 giây mỗi lệnh kiểm, 0 đồng dịch vụ mới. Rà tiến độ sau hai ngày và sau bảy ngày. Giữ mốc xem lại 31/01/2027 của đợt thử khi lập lịch. Không tự cấp quyền ghi hồ sơ thật.

## Việc cần làm

- [ ] `T-114` CAD · AUD-CODE-018. Tách logic tranh lượt giữa hàng đợi và bộ đếm giờ để kiểm được bằng .NET thuần. Chỉ một phía được nhận việc. Nếu trả 503 vì chưa chạy thì số lần gọi hàm ghi phải bằng 0 kể cả khi Idle đến muộn. Nếu đã nhận việc, hết giờ phải trả trạng thái chưa rõ, không tự gửi lại. Ép thứ tự hai phía bằng điểm đồng bộ, kiểm cả trả kết quả và ném lỗi (files: addin/autocad/MainThread.cs, addin/autocad/PureDispatch.cs, addin/tests/XmcpPure.Tests/) — Gate: `dotnet test addin/tests/XmcpPure.Tests`
- [ ] `T-115` Studio · AUD-DATA-017, AUD-DATA-018. Mỗi lượt sở hữu vùng tạm riêng trên ổ đích. Sửa đồng thời Python và xử lý hủy của desktop. Tạo sẵn tệp cùng tên tạm cũ, hủy trước khi chép, giữa lúc chép và khi một lượt khác đang chạy. Giữ tệp lạ nguyên byte và dọn đúng phần của lượt đã hủy. Kiểm cả `.venv/Scripts/python.exe -m unittest launcher.test_voice` (files: launcher/voice.py, launcher/test_voice.py, desktop/XEnterprise/Services/Studio.cs, desktop/XEnterprise/ViewModels/StudioViewModel.cs, desktop/XEnterprise.Tests/StudioTests.cs) — Gate: `.venv/Scripts/python.exe scripts/test_desktop.py`
- [ ] `T-116` Studio · AUD-DATA-019, AUD-DATA-020. Bảo vệ đích mới và phiên bản cũ trong suốt lúc xuất. Tạo hoặc sửa đích ngay trước khi ghi, gây lỗi ở từng lần chuyển hồ sơ, phụ đề, tệp chính và cả khi phục hồi. Từ chối ghi đè thay đổi ngoài, phục hồi cả bộ cũ khi có thể, giữ bản cứu và chỉ rõ đường dẫn nếu bị khóa. Kiểm thử lại thành công sau khi hết lỗi (sau: T-115; files: launcher/voice.py, launcher/test_voice.py) — Gate: `.venv/Scripts/python.exe -m unittest launcher.test_voice`
- [ ] `T-117` X-Launch · AUD-DATA-021, AUD-DATA-022. So sánh trạng thái sau nhập dưới khóa trước khi hoàn tác toàn lô. Thử thêm mới, cập nhật, sửa hoặc xóa tại cửa sổ khác, chỉnh dự án ngoài lô và khôi phục bình thường. Từ chối cấu hình sai kiểu trước khi lưu thiết lập hoặc nhập, bảo toàn tệp và bản sao. Kiểm riêng trường vắng theo dữ liệu cũ (files: desktop/XEnterprise/Launch/ProjectBook.cs, desktop/XEnterprise.Tests/LaunchTests.cs) — Gate: `.venv/Scripts/python.exe scripts/test_desktop.py`
- [ ] `T-118` Hub · AUD-XFEAT-013. Giới hạn cập nhật theo ứng dụng, agent, mã job, pha và trạng thái chưa rõ. Thử trùng mã ở hai ứng dụng, hai agent, phản hồi sai mã, hỏi lại và kết quả đã chốt. Một lần đối soát hợp lệ chỉ ghi đúng sự kiện tương ứng (files: src/xmcp/cad_write.py, tests/test_cad_job.py) — Gate: `.venv/Scripts/python.exe -m unittest tests.test_cad_job`
- [ ] `T-119` Xác minh · Đối chiếu tám phát hiện với các PR đã gộp. Chạy lại bộ Python, .NET thuần, desktop Windows, xác minh trên hai cửa sổ cùng thư mục và bản sao DWG trong AutoCAD 2026. Lưu kết quả thực, mã băm và phần còn thiếu. Chỉ đổi từng hàng đã chứng minh, rà lại nhóm bị chạm (sau: T-114, T-115, T-116, T-117, T-118; files: docs/ops/AUDIT-STATUS.md, docs/ops/AUDIT-REPORT-2026-12-28.md, docs/bang-chung/integrity/) — Gate: `python3 .xtemplates/scripts/xt.py audit check docs/ops/AUDIT-STATUS.md --strict`

## Kiểm thật và đường lùi

1. T-114 và T-118 được kiểm riêng ở tầng logic. Khi có máy thử, dựng `dotnet build addin/autocad`, giữ AutoCAD bận trên bản sao DWG, đợi hết hạn rồi nhả Idle. Đối chiếu handle, layout và số đối tượng. Trường hợp đã nhận lệnh phải đối soát trước mọi lần thử lại. Giữ việc kiểm thật mở nếu thiếu host.
2. T-115 đến T-117 dùng hai cửa sổ độc lập, một thư mục dành cho thử nghiệm. Ghi mã băm trước và sau. Kiểm cả đường dẫn có dấu và thư mục bị từ chối ghi. Nếu lỗi, ngừng xuất hoặc hoàn tác tự động, giữ mọi bản phục hồi, quay về thao tác trên bản sao.
3. T-119 cần cả bằng chứng chạy thật ở trên và sổ đạt. Khi thiếu máy, chuyển sang mẫu độc lập T-104 hoặc kiểm tên giả T-105. Giữ T-119 mở. Không dùng kết quả CI cũ để ký lại. Đường phát hành được phép và ký cho nội dung mới là việc riêng theo G7.
