# X-Enterprise

Khi bật cập nhật, ứng dụng ưu tiên `X-Enterprise-Setup-<phiên bản>.exe` và nhận tên cũ `XMCP-Setup-<phiên bản>.exe` nếu thiếu tên mới. Nếu có cả hai, kích thước và SHA-256 phải giống nhau. Xem [cách nâng cấp](../docs/ops/RUNBOOK.md).

Ứng dụng C# và Avalonia của X-Enterprise, không dùng Electron hay WebView. Mở **Tệp** để duyệt thư mục, **Trò chuyện** để dùng LM Studio hoặc [dịch vụ AI qua API](AI-PROVIDERS.md) với X-Typing, **Studio** để tạo giọng và video, **X-Launch** để mở dự án, terminal hoặc VS Code. [Lối tắt cũ](../launcher/README.md) trỏ về X-Enterprise.

Lý do chọn ở [ADR-0005](../docs/adr/0005-ung-dung-desktop-avalonia.md), [ADR-0006](../docs/adr/0006-explorer-trinh-duyet-tep.md) và [ADR-0007](../docs/adr/0007-studio-giong-doc-va-video.md), số liệu và nguồn ở [bản nghiên cứu](../docs/research/2026-12-22-ung-dung-desktop.md). Xem [ADR-0008 về X-Launch](../docs/adr/0008-x-launch-la-module-cua-ung-dung.md).

## Chạy

Cần [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0). Mặc định Trò chuyện dùng LM Studio đã nạp một model và bật máy chủ cục bộ (cổng 1234), hoặc bấm **Khởi động Qwen 9B** nếu máy đã cài Qwen. Trang Tệp cần chọn kho `x-workspaces` ở **Cài đặt** trước.

```powershell
dotnet run --project desktop/XEnterprise
```

Dựng một tệp `.exe` chạy được trên máy chưa cài .NET:

```powershell
dotnet publish desktop/XEnterprise -c Release -r win-x64 -o .build/desktop
```

Tệp chạy là `X-Enterprise.exe`. Chọn **Tệp**, **Trò chuyện**, **Studio** hoặc **X-Launch** và bấm **↗** ở cuối dãy trang để chạy độc lập. Mỗi mô-đun chạy trong một tiến trình riêng, vẫn dùng được sau khi đóng cửa sổ chính. Mở lại cùng mô-đun sẽ đưa cửa sổ đó lên trước.

Dùng `X-Enterprise.exe --module chat` để mở riêng Trò chuyện. Thay `chat` bằng `files`, `studio` hoặc `launch` cho các trang còn lại. Cửa sổ độc lập lưu cài đặt, lịch sử và bản nháp riêng trong `modules/<tên trang>`. Các cửa sổ dùng chung kho khóa API theo tài khoản Windows và danh sách dự án X-Launch.

Mở `X-Enterprise.exe` để trở về ứng dụng chính. Thêm `--page files`, `chat`, `studio` hoặc `launch` để mở thẳng một trang. Tệp chưa ký số nên SmartScreen có thể cảnh báo. Nếu LM Studio bật xác thực, đặt token vào biến môi trường `LM_API_TOKEN` trước khi mở ứng dụng. Ứng dụng không lưu token.

## Cập nhật ứng dụng

Trong cửa sổ chính, mở **Cài đặt → Chung → Cập nhật** để tìm và tải bản ổn định mới hơn. Bật **Tự động cập nhật** để thực hiện việc này khi mở ứng dụng. Mặc định tắt. Chọn **Hủy cập nhật** để bỏ lượt hiện tại. Tắt công tắc để ngừng những lần tự động sau. Tệp, Studio và X-Launch khi chạy riêng không tải lịch sử chat hoặc hỏi danh sách model lúc mở.

Khi báo đã kiểm tra bản mới, lưu công việc, đóng AutoCAD và các công cụ AI đang dùng X-MCP rồi thoát X-Enterprise và các cửa sổ độc lập. Bản đã cài chạy trình nâng cấp ngay tại thư mục hiện tại. Bản chạy từ mã nguồn mở trình cài có giao diện. Máy không tự khởi động lại. Nếu thoát khi còn tải, lần sau hãy kiểm tra lại.

Ứng dụng chỉ hỏi GitHub Releases của dự án, không gửi tệp hay nội dung trò chuyện. Ứng dụng kiểm tra kích thước và SHA-256 do GitHub cung cấp trước khi lưu và kiểm tra lại SHA-256 trước khi chạy. Bộ cài chưa ký số. Với bản 0.5.0 trở về trước, hãy cài thủ công bản có tính năng cập nhật trước.

## Trang Tệp

- **Tab và khung** lưu thư mục, lịch sử, sắp xếp và lọc riêng. Kéo tab để đổi chỗ, bấm giữa để đóng, lăn để cuộn. Kéo tệp tới mép để cuộn tự động. Ứng dụng khôi phục tab và hai khung khi mở lại. Đường dẫn, lọc, xem trước và phím tắt theo khung đang dùng. Cửa sổ hẹp chỉ hiện khung đó.
- **Mở nhanh** một thư mục trong kho: bấm giữa, Ctrl+Enter hoặc **Mở trong tab mới** để có tab riêng, lặp lại bao nhiêu lần cũng được. Tab đó lấy thư mục làm gốc, nên nút Lên, thanh địa chỉ và tìm sâu không ra ngoài. Ctrl+D ghim thư mục vào thanh bên. Bấm mục đã ghim thì sang tab của nó, Ctrl+bấm hoặc bấm giữa thì mở thêm tab nền. Ctrl+T mở tab cho cả kho. Bỏ ghim không xóa gì trên đĩa.
- **Tìm** bằng cách gõ không dấu (`tang 2` khớp `Tầng 2.dwg`). Tên xếp theo giá trị số. Thanh trạng thái hiện số khớp trên tổng. Tìm trong thư mục con trả dần tối đa 5.000 mục. Bấm phải để mở nơi chứa. Nhấn F5 nếu ổ mạng chưa cập nhật.
Từ bản 0.7.0 trang Tệp chỉ duyệt trong kho `x-workspaces`. Chọn kho ở **Cài đặt → Mở x-workspaces** trước khi dùng. Nâng từ bản 0.6.0 trở về trước thì ghim và tab ngoài kho bị bỏ. Ứng dụng báo một lần và giữ cài đặt cũ ở `settings.truoc-x-workspaces.json`, trong [thư mục dữ liệu](#dữ-liệu-và-quyền-riêng-tư).

- **Xem trước** chỉ với tệp văn bản `.txt`, `.md`, `.csv`. Ảnh, DWG, PDF, Excel và video chưa xem trước được, cũng không có ảnh thu nhỏ.
- **Đổi tên** một tệp bằng F2. Thư mục chưa đổi tên được.
- **Chép hoặc chuyển** từng tệp một giữa các thư mục trong kho. Trùng tên thì từ chối, không ghi đè.
- **Chưa hỗ trợ** trong kho: mở tệp bằng chương trình ngoài, tạo thư mục, đưa vào Thùng rác, đo dung lượng thư mục và thao tác nhiều tệp cùng lúc. Làm các việc này trong File Explorer rồi nhấn F5.

| Phím | Việc |
|---|---|
| Ctrl+T, Ctrl+W, Ctrl+Shift+T | Tab mới, đóng tab, mở lại tab vừa đóng |
| Ctrl+Tab, Ctrl+1 đến Ctrl+9 | Tab kế, tab theo thứ tự |
| Alt+←, Alt+→, Alt+↑ | Quay lại, tiến tới, lên một cấp |
| Ctrl+L, Ctrl+F | Nhập đường dẫn, lọc |
| Ctrl+Shift+F, Alt+P | Tìm trong thư mục con, khung xem trước |
| Ctrl+Shift+2, Ctrl+Shift+6 | Lưới ảnh, danh sách |
| Ctrl+\, F6 | Hai khung cạnh nhau, sang khung kia |
| Enter, Ctrl+Enter | Mở thư mục đang chọn, mở thư mục trong tab mới |
| Ctrl+D | Ghim hoặc bỏ ghim thư mục đang chọn, chưa chọn gì thì lấy thư mục đang xem |
| Bấm giữa vào thư mục, Ctrl+bấm ở thanh bên | Mở thêm một tab nền |
| F2 | Đổi tên tệp |
| Ctrl+Shift+E, A, G, L | Sang trang Tệp, Trò chuyện, Studio, X-Launch |

## Trang Trò chuyện

- Chữ đang soạn ở hội thoại mới vẫn còn khi mở hội thoại khác rồi quay lại.
- Sửa câu hỏi cuối thì câu trả lời của nó bị gỡ, bấm Hoàn tác hoặc Ctrl+Z để lấy lại. Tệp đã lưu chỉ đổi khi gửi câu hỏi mới, nên đóng ứng dụng lúc đang sửa cũng không mất. Tạo lại mà không ra chữ nào thì câu trả lời cũ được giữ. Ra được một phần rồi lỗi hoặc bị dừng thì bấm Hoàn tác để lấy lại câu trước đó. Tạo lại dở dang mấy lần thì bấm bấy nhiêu lần để về câu trọn vẹn gần nhất. Nút Hoàn tác hiện trong 15 giây, hết thời gian đó thì Ctrl+Z không còn lấy lại câu trả lời trước. Đóng ứng dụng khi đang tạo lại thì tệp giữ câu trả lời trước đó.
- Xoá nhầm hội thoại thì bấm Hoàn tác, tệp đã lưu cũng trở lại kể cả khi đang tắt lưu hội thoại.
- Khi Cài đặt hoặc Phím tắt đang mở, Ctrl+K, Ctrl+M và Ctrl+R không có tác dụng.
- Bấm một thẻ gợi ý khi đã có chữ trong ô thì mẫu bao quanh chữ đó, con trỏ đứng ở chỗ cần dán.
- **Khởi động Qwen 9B** mở LM Studio, bật máy chủ và nạp model mà không hiện cửa sổ nào. Nút có ở khung hướng dẫn, ở dòng báo trên ô soạn, trong bảng chọn model, và là lệnh `/khoidong`. Xong thì ứng dụng tự nối và chọn Qwen 9B. Không được thì câu lỗi của `AI.ps1` ở lại cho tới lần thử sau, khi bạn gửi câu hỏi, hoặc khi Qwen 9B đã được nạp bằng cách khác, ví dụ lối tắt START AI.
  - Nút chỉ hiện khi chưa nối được hoặc chưa có model, địa chỉ đang đặt là `127.0.0.1:1234` và máy đủ các tệp của mục **Qwen** ở trang X-Launch (`LocalAI9B\AI.ps1`, model, công tắc 9B, PowerShell 7).
  - Ứng dụng không bao giờ dừng `AI.ps1` giữa chừng, kể cả khi bạn đóng cửa sổ, để thiết lập GPU không bị bỏ dở. Đóng cửa sổ trước khi máy chủ mở xong thì lượt đó có thể không nạp được model.
- Chưa gửi được thì lý do hiện cạnh nút Gửi. Chọn model chưa nạp thì câu trả lời đầu ghi rõ đang nạp.

| Phím | Việc |
|---|---|
| Enter, Shift+Enter | Gửi, xuống dòng |
| `/` | Mở danh sách lệnh |
| Ctrl+Space | Bật hoặc tắt gõ tiếng Việt |
| ↑ khi ô nhập trống | Sửa câu hỏi cuối |
| Ctrl+R, Esc | Tạo lại, dừng câu trả lời |
| Ctrl+N, Ctrl+K, Ctrl+M | Hội thoại mới, tìm, chọn model |

## Phím chung cho mọi trang

| Phím | Việc |
|---|---|
| Ctrl+Z | Bấm nút Hoàn tác của thông báo đang hiện. Ô đang gõ có chữ để hoàn tác thì ô đó được trước |
| Enter hoặc ↓ trong ô tìm | Sang kết quả đầu, ↑ ↓ để đi giữa các kết quả, Enter để mở. ↑ ở kết quả đầu thì về ô tìm |
| Ctrl+B, Ctrl+`,`, F1 | Ẩn thanh bên, Cài đặt, xem mọi phím tắt |
| Esc | Đóng lớp đang mở. Chỉ dừng câu trả lời khi đang ở trang Trò chuyện |

Cài đặt mở đúng mục của trang đang đứng, bảng phím tắt đưa phím của trang đó lên đầu.

## Trang X-Launch

Cần WSL với Ubuntu. Danh sách dự án của bản X-Launch riêng trước đây hiện sẵn, không phải nhập lại. Lối tắt cũ của nó vẫn chạy, sau khi cài bộ cài mới thì mở vào ứng dụng này.

- Bấm đúp vào dự án, hoặc bấm ▶ ở cuối dòng, để mở bằng cách mặc định của nó. Bấm một lần để xem mọi lệnh.
- Thêm dự án bằng cách dán đường dẫn Windows (`C:\X-Enterprise`) hoặc Linux (`~/du-an`). Để trống tên thì lấy tên thư mục.
- **Xem tệp** mở thư mục dự án ở một tab mới trong trang Tệp khi thư mục nằm trong kho `x-workspaces`. Thư mục ngoài kho, kể cả trong Linux, bị báo ngoài kho.
- Dán địa chỉ kho mã vào ô **Tải từ Git** thì ứng dụng tải về rồi mới thêm. Đường dẫn được điền sẵn theo kiểu hai thư mục cùng tên (`~/projects/kho/kho`). Chỉ nhận HTTPS và SSH, không chạy hook của kho vừa tải. Kho riêng tư cần đăng nhập Git trong Ubuntu trước. Tải chạy nền, vẫn dùng được các dự án khác trong lúc chờ.
- **Kiểm tra** cho biết thư mục còn đó và lệnh nào chưa cài trong Linux, không chạy lệnh nào.
- Nút lối tắt ở mỗi lệnh tạo biểu tượng trên màn hình nền, bấm vào là chạy thẳng lệnh đó. Giữ `X-Enterprise.exe` nguyên chỗ để lối tắt còn dùng được.
- Nút sao chép ở mỗi lệnh cho một dòng dán vào PowerShell là chạy, ở đúng thư mục dự án.
- **Cài đặt › Danh sách dự án** xuất cả danh sách ra một tệp để chuyển sang máy khác. Tệp có nguyên nội dung các lệnh, nên đừng gửi đi nếu trong lệnh có mật khẩu hay token. Khi nhập, dự án mới được thêm vào, dự án trùng mã được cập nhật, dự án khác và cài đặt giữ nguyên. Mỗi dự án có một mã riêng từ lúc thêm, nên cùng một kho mà thêm tay ở hai máy thì nhập xong thành hai mục. Bấm Hoàn tác để trả lại như cũ. Không lệnh nào tự chạy khi nhập.
- **Cài đặt › Nơi đặt kho mã mới** là thư mục điền sẵn khi tải kho từ Git.
- Chọn Windows Terminal hay console, và có giữ cửa sổ khi lệnh xong không, ở **Cài đặt**. Khi tắt giữ cửa sổ, lệnh PowerShell bị lỗi hoặc viết sai cú pháp vẫn chờ bạn bấm Enter để đọc lỗi. Bấm Ctrl+C khi chưa có lỗi nào thì cửa sổ đóng luôn.
- Thanh bên có thêm máy chủ: ba máy chủ có tập lệnh kết nối ở `C:\VPS` và các máy chủ trong `~/.ssh/config` (mỗi dòng `Host` một tên, không đọc `Include`). Bấm một lần để xem trang của máy chủ, bấm đúp hoặc bấm ▶ để mở SSH ngay.
  - **SSH kèm Qwen** mở một terminal Qwen rồi mở SSH ở cửa sổ khác. Hai cửa sổ không nối với nhau, nội dung terminal không được tự chia sẻ cho AI.
  - **Sửa cấu hình** mở `~/.ssh/config`. Lưu xong, quay lại ứng dụng là danh sách tự đọc lại.
  - Máy chủ ở `C:\VPS` thiếu tệp thì vẫn hiện, trang ghi rõ thiếu tệp nào. Ứng dụng chỉ xem tệp có tồn tại không, không đọc `.env` hay khoá.
- Thanh bên còn có **Qwen**, bấm là mở trong terminal, và **Trợ lý hồ sơ**. Máy chưa cài thì hai dòng này không hiện.
- Bỏ nhầm dự án thì bấm Hoàn tác. Thư mục trên máy không bị xoá.
- **Dọn nhánh** trên thanh tiêu đề tìm mọi kho mã trong Windows và Ubuntu, rồi liệt kê nhánh đã merge cùng thư mục làm việc và dung lượng. Bấm Xoá rồi Xoá hẳn thì mới xoá. Chỉ xoá trên máy, không đụng GitHub. Nhánh gộp kiểu squash cần `gh` đã đăng nhập mới nhận ra được.
  - Luôn giữ: nhánh còn commit chưa merge, thư mục còn thay đổi chưa commit, thao tác Git dở dang, thư mục đang khoá hoặc đang có chương trình dùng, thư mục có kho Git khác bên trong, kho tự khai lệnh lọc `filter.*` trong cấu hình của nó (xem trạng thái là chạy lệnh đó), thư mục chính của kho, các nhánh sống lâu như `main`, `develop`, `release/…`.
  - Không chọn sẵn, phải tự đánh dấu: thư mục có tệp ngoài Git như `.env` hay bản vẽ để nhờ trong `build`, `node_modules` hay `.venv`, thư mục vừa dùng trong ngày.
  - Ngay trước khi xoá, ứng dụng kiểm lại từng thư mục. Có tệp nào đổi so với lúc quét thì dừng.
  - Nhánh vừa xoá nằm trên trang kèm mã commit, bấm **Lấy lại nhánh** để dựng lại, tới khi đóng ứng dụng. Nhánh đã có lại trong kho thì không còn trong danh sách này. Nếu tên cũ nay dùng cho việc khác, mã commit cũ vẫn ở lại để bạn tự dựng dưới tên khác. Thư mục thì không lấy lại được. Nơi nào không trả lời, ví dụ Ubuntu đang treo, thì ứng dụng báo và bỏ qua các nhánh còn lại ở đó, bạn bấm lại sau.
  - Chỗ xoá trong Ubuntu có thể chưa về lại Windows ngay, vì nó nằm trong ổ ảo của WSL. Trang có ghi ổ ảo đang chiếm bao nhiêu. Ứng dụng không tự thu gọn ổ ảo, vì việc đó có báo cáo làm hỏng đĩa ([WSL #42545](https://github.com/microsoft/WSL/issues/42545)). Sao lưu trước khi tự làm.
- Khi bản X-Launch riêng của bộ cài cũ đang mở, trang này vẫn mở được dự án nhưng không lưu thay đổi, để hai bên không ghi đè nhau.

| Phím | Việc |
|---|---|
| Enter | Mở dự án đang chọn bằng cách mặc định |
| Ctrl+N, Ctrl+K | Thêm dự án, tìm dự án |
| Esc | Đóng phần đang sửa, huỷ câu hỏi xoá nhánh |

### Trợ lý hồ sơ

Hỏi từng câu độc lập về một dự án trong `x-workspaces/projects`. Ứng dụng gọi [`launcher.records`](../launcher/README.md#lệnh-cho-ứng-dụng-desktop) bằng `.venv` của dự án. Câu hỏi và câu trả lời chỉ ở trong bộ nhớ, đóng ứng dụng là mất.

- **Hỏi**: chọn dự án, chọn nơi tra (hồ sơ, bộ nhớ, tên tệp, AutoCAD hoặc Revit đang mở), gõ câu hỏi rồi nhấn Enter. Câu hỏi dài tối đa 600 byte, một chữ có dấu chiếm 2 đến 3 byte. **Chỉ trích nguồn** trả về các trích đoạn mà không hỏi Qwen. **Cả hồ sơ chung** tra thêm bộ nhớ tài liệu văn phòng.
- Bấm tên nguồn để tới tệp đó trong trang Tệp. Luôn đối chiếu với bản gốc trước khi dùng số liệu.
- **Chọn tệp…** để hỏi về một tài liệu hoặc ảnh trong dự án. Để trống câu hỏi thì đọc phần đầu tài liệu.
- Dự án chưa sẵn sàng thì trang ghi lý do. **Đăng ký** ghi dự án vào bộ nhớ trên máy, không cấp quyền đọc cho trợ lý. Quyền đọc cấp bằng lệnh ghi trong lý do đó.
- Bấm **Dừng**, sang trang khác, đổi dự án hoặc đóng ứng dụng thì lượt đang tra bị dừng, kể cả Qwen. Nếu lượt đó đang mở LM Studio hoặc nạp model thì việc ấy vẫn có thể chạy cho xong. Lượt ghi bộ nhớ thì luôn chạy cho xong.
- **Bộ nhớ**: xem và lọc các mục, soạn nháp, để Qwen gợi ý nội dung từ câu trả lời vừa rồi. Duyệt và Thu hồi có hỏi lại. Mục đã đổi so với lúc bạn xem thì không duyệt được, danh sách tự đọc lại. **Soạn bản mới** điền sẵn mã bản nền.

| Phím | Việc |
|---|---|
| Enter | Gửi câu hỏi |
| Esc | Dừng tra, huỷ câu hỏi duyệt, đóng bản nháp |

## Trang Studio

Trong **Video**, bật **Tạo dự án phim Bloodshot** để lưu thêm dự án một clip và bảng hình. Công tắc mặc định tắt và ghi nhớ lựa chọn trên máy. Khi Studio báo **Đã lưu MP4**, bạn có thể dừng xuất phim mà vẫn giữ video. Nếu xuất lỗi, sửa theo cảnh báo cạnh video rồi chọn **Thử xuất lại**. Studio dùng lại MP4, bỏ qua bước đọc và dựng. Chọn **Mở thư mục dự án Bloodshot** để tìm `film.json`. Bạn cũng có thể [xuất MP4 có sẵn bằng dòng lệnh](../launcher/README.md).

Cần [cài giọng đọc](../launcher/README.md#giọng-đọc-và-video-hướng-dẫn) một lần. Ứng dụng phải nằm trong thư mục X-Enterprise, vì nó gọi bộ máy ở `launcher/` bằng `.venv` của dự án.

- **Đọc**: gõ hoặc dán văn bản, chọn giọng, nhấn Ctrl+Enter. Kết quả là tệp MP3 nghe được ngay.
- **Video**: chọn bài, rồi một trong năm thể loại, xem khung hình thử rồi dựng. Đổi bài thì thể loại về mặc định của bài đó. **Soạn bài mới** ghép ảnh chụp thành bài: mỗi ảnh một cảnh, kéo chuột để khoanh chỗ video phóng tới, gõ tiêu đề và lời đọc. Cảnh còn thiếu có chấm vàng, bấm câu báo ở dưới trang để tới đúng ô cần điền. Bỏ nhầm cảnh thì bấm Hoàn tác. Sửa bài mẫu thì mở ra bản sao. Bài chưa lưu được giữ thành bản nháp và hiện lại ở lần mở sau. Đóng bài chưa lưu thì bấm Mở lại để soạn tiếp, bài khác đang soạn dở sẽ đổi chỗ với nó. Bài nhiều ảnh lớn có thể ghi mất vài giây, dưới trang có dòng Đang lưu bài. Trong lúc đó vẫn sửa tiếp được: bài ở lại để bạn lưu lần nữa phần vừa sửa. Video 52 giây mất khoảng một phút rưỡi trên máy phát triển.
- **Giọng**: nghe thử, thêm giọng khi chủ giọng đã đồng ý, xoá giọng. Xoá là mất hẳn mẫu và hồ sơ đồng ý, nên ứng dụng hỏi trước. Hai giọng nhân bản trùng tên thì tên kèm mã, ví dụ `An (an-2)`. Mã cũng nằm ở dòng dưới nhãn Giọng đọc, phòng khi ô chọn cắt bớt tên dài.
- **Từ điển**: dạy máy đọc từ viết tắt và tên riêng, nghe thử trước khi lưu. Áp dụng cho mọi giọng và mọi video.

Đang có tiếng thì dưới trang có dòng **Đang phát** kèm nút **Dừng tiếng**, ở mục nào cũng thấy. Esc cũng dừng tiếng.

**Lưu vào x-workspaces** chép kết quả vào thư mục con bạn chọn trong kho. Bạn đổi được tên tệp ngay trong hộp lưu, phần mở rộng giữ nguyên. Tệp đi kèm video đổi tên theo. Ảnh của bài giữ tên cũ. Ảnh trùng tên với tệp đã có trong thư mục thì nhận tên còn trống như `anh-3.png`, và tệp bài trong kho trỏ theo tên mới. Nhờ vậy nhiều bài nằm chung một thư mục được, miễn là mỗi tệp bài một tên. Nút nằm cạnh kết quả, trong menu chuột phải của tệp đã tạo, và cạnh ô chọn bài (chép `bai.json` cùng ảnh bài dùng). Tệp đi kèm như phụ đề, ảnh bìa và hồ sơ giọng AI được chép cùng. Trùng tên tệp chính, trùng tên tệp đi kèm video hoặc lỗi giữa chừng thì không giữ lại gì, bấm Hủy thì không ghi gì. Đóng ứng dụng khi đang lưu sẽ được hỏi lại. Nếu vẫn thoát, tệp đang chép dở tự mất, các tệp kèm đã chép xong còn lại trong thư mục.

Kho hồ sơ là thư mục `x-workspaces`, chọn ở **Cài đặt → Mở x-workspaces**. Thư mục đã có `projects` hoặc `office` được dùng nguyên trạng. Trang Tệp chỉ hiện `Projects`, `Office`, `Library` và `Exports`. Kho tên `X-Data` từ bản trước vẫn mở được. Nếu kho nằm trong một clone Git, hub từ chối công cụ đọc repo của clone đó ([ADR-0013](../docs/adr/0013-x-workspaces.md)).

Khi duyệt bằng x-workspaces, ứng dụng không mở, hiện hay xóa mục nằm ngoài kho: video Studio không mở bằng chương trình ngoài, không đưa được vào Thùng rác, và **Xem trong trang Tệp** chỉ báo mục đó ngoài kho. Tệp vẫn ở thư mục Video của Studio.

Ảnh, nhạc và mẫu giọng chọn từ kho được chép vào `xdata-imports` trong thư mục dữ liệu của ứng dụng. Lúc khởi động và mỗi lần chọn thêm tệp, ứng dụng xóa bản sao cũ hơn một ngày, trừ bản phiên đang mở đã nhận và bản mà bài nháp còn nhắc tới.

Khi kho tạm mất, ví dụ chưa cắm ổ, ghim và tab trong kho vẫn hiện. Bấm vào thì ứng dụng báo chưa mở được, cắm lại rồi bấm **Thử lại**. **Tìm cả thư mục con** bỏ qua thư mục không đọc được và ghi số thư mục bị bỏ qua ở dòng trạng thái.

Thanh bên liệt kê tệp đã tạo, mới nhất trước. Bấm **Dừng** ở việc đang chạy thì phần dở dang được xoá. Mỗi lúc chạy một việc, để không tranh GPU với nhau.

| Phím | Việc |
|---|---|
| Ctrl+Enter | Đọc thành tiếng |
| Esc | Dừng tiếng đang phát |

## Gõ tiếng Việt

Bấm **↗** cạnh **X-Typing** trong ô chat hoặc **Cài đặt → Gõ tiếng Việt → Chạy độc lập**. Lần đầu, chọn `X-Typing.exe` từ nguồn bạn tin cậy. Ứng dụng nhớ đường dẫn và SHA-256 theo hồ sơ. Khi tệp thay đổi, kể cả sau cập nhật, hãy chọn lại. Nếu đang dùng chế độ **Luôn dùng tích hợp**, cửa sổ khởi chạy sẽ chuyển sang **Tự động** để tránh gõ dấu hai lần.

**Bản độc lập** dùng [cơ chế cập nhật của X-Typing](https://github.com/www-donghanhcungban-org/X-typing/blob/HEAD/src/Updates.cs). Bật **Tự động cập nhật** ở khay hệ thống để kiểm tra GitHub Releases khi mở và mỗi 12 giờ. Bản có khóa công khai kiểm chữ ký và SHA-256 trước khi thay tệp. Thoát hẳn rồi mở lại để dùng bản mới.

**Bản tích hợp** dùng 13 tệp từ [repo chính X-Typing](https://github.com/www-donghanhcungban-org/X-typing), ghim ở [SOURCE.json](XTyping.Core/SOURCE.json). Sau khi có trên nhánh mặc định, [quy trình đồng bộ](../.github/workflows/sync-xtyping.yml) được lên lịch lúc 06:17 giờ Việt Nam mỗi ngày. Khi lõi thay đổi, GitHub Actions đồng bộ vào thư mục làm việc tạm, lưu `xtyping.patch` trong 7 ngày và chạy kiểm thử Windows. Quy trình chỉ có quyền đọc kho. Chỉ dùng bản vá của lượt đã đạt, đối chiếu commit nguồn rồi đưa vào PR. Bản tích hợp đến máy sau khi hợp nhất và phát hành X-Enterprise. Bật **Cài đặt → Chung → Tự động cập nhật** ở cửa sổ chính để nhận bản phát hành.

Để đồng bộ thủ công, dùng GitHub CLI đã đăng nhập hoặc truyền đường dẫn bản clone chính thay cho `--upstream`. Clone cần có `HEAD` trùng `origin/HEAD` và 13 tệp lõi khớp với commit đó. Công cụ kiểm tra bản ghim trước khi tải và trước khi ghi. Nếu không thể hoàn tác, giữ thư mục `desktop/XTyping.Core/.sync-xtyping` để đối chiếu các tệp `.old` với bản ghim trước khi khôi phục.

```powershell
python scripts/sync_xtyping.py --upstream
python scripts/sync_xtyping.py --check
```

| Chế độ | Cách hoạt động |
|---|---|
| Tự động | Nhường ứng dụng X-Typing khi nó đang chạy, còn lại dùng bản tích hợp |
| Tích hợp | Luôn dùng bản trong ứng dụng. Tắt X-Typing của máy để tránh ghép dấu hai lần |
| Tắt | Dành cho bộ gõ khác như UniKey |

Trong chế độ Tích hợp, các từ như `webchat`, `webapp` và `webhook` giữ nguyên ngay khi đang gõ. Có thể tắt tự sửa và viết hoa đầu câu trong Cài đặt. F9 đổi từ đang gõ giữa phím gốc và cách đọc Telex. Muốn đổi cố định một từ thì thêm vào từ điển riêng của X-Typing.

**Soát cả câu** tắt sẵn, bật trong Cài đặt. Sau mỗi từ, ứng dụng xét các từ bên cạnh và sửa từ gần như chắc chắn sai (`xây dưng` thành xây dựng). Backspace ngay sau đó để lấy lại. Phần này chạy trong máy. Từ còn lưỡng lự (`sử dung`) được để nguyên. Bộ gõ tích hợp không hỏi AI, ghi nhật ký gõ hay gửi báo cáo. Khi ứng dụng nhường cho X-Typing của máy thì các cài đặt của X-Typing áp dụng.

Bản tích hợp đọc từ điển riêng `%LOCALAPPDATA%\X-Typing\words.txt` và không ghi vào đó.

## Dữ liệu và quyền riêng tư

- Hội thoại, cài đặt, các tab đang mở, thư mục đã ghim và bài hướng dẫn đang soạn dở là tệp JSON ở `%LOCALAPPDATA%\X-Enterprise\desktop`, không mã hóa. Có thể tắt lưu hội thoại trong Cài đặt. Đổi thư mục bằng biến `XE_DESKTOP_DATA`. Tệp cài đặt có chỗ không đọc được thì chỉ chỗ đó về mặc định, và tệp cũ được giữ lại với tên `settings.hong-….json`. Bản nháp bài hướng dẫn không đọc được cũng được giữ, với tên `bai-dang-soan.hong-….json`.
- Trang Tệp không gửi gì ra ngoài. Tên và nội dung tệp không được đưa cho model.
- LM Studio chỉ nối trên máy. Dịch vụ [AI qua API](AI-PROVIDERS.md) được chọn riêng trong Cài đặt, dùng HTTPS hoặc HTTP với IP loopback. Không theo chuyển hướng. Khóa được lưu bằng DPAPI cho người dùng Windows hiện tại.
- Ảnh từ xa trong câu trả lời bị chặn, vì một câu trả lời bị cài cắm có thể dùng địa chỉ ảnh để gửi dữ liệu ra ngoài. Liên kết chỉ mở khi bấm.

## Kiểm

```powershell
python scripts/test_desktop.py
python scripts/test_desktop.py --shots .build/shots
```

Lệnh này kiểm lõi X-Typing chưa bị sửa tay, khôi phục gói theo khóa, rồi chạy từng lớp test trong tiến trình riêng. Test mở cửa sổ thật ở chế độ không màn hình, gõ bằng sự kiện phím và đo tương phản WCAG AA của hai chủ đề. `--shots` ghi ảnh các màn hình.

Đặt `XE_REAL_WINDOW=1` rồi chạy lại để thử thêm menu và phím trên cửa sổ Windows thật, khoảng bảy giây. Chạy bài này khi sửa menu, ô đổi tên hoặc tiêu điểm, vì chế độ không màn hình làm khác Windows ở đó.

Mỗi lần biên dịch, gói Avalonia có thể gửi thống kê ẩn danh. `Directory.Build.targets` tắt bước này.

## Giấy phép dữ liệu gõ

- `engine/syllables.txt` theo [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/), đếm từ Wikipedia và Wiktionary tiếng Việt cùng [FrequencyWords](https://github.com/hermitdave/FrequencyWords). Tệp này không theo giấy phép MIT của kho. Khi phân phối phải ghi nguồn, bản sửa đổi của tệp phải giữ cùng giấy phép.
- `engine/english.txt` lấy từ [SCOWL](http://wordlist.aspell.net), Copyright 2000-2018 by Kevin Atkinson. Thông báo đầy đủ nằm ở đầu tệp và phải đi kèm mọi bản sao.

## Chưa có

- Đã mở và chụp cửa sổ thật trên Windows 11, chưa thử trò chuyện với LM Studio và X-Typing thật.
- Chưa gửi được ảnh hay tệp, chưa gọi công cụ MCP của hub.
- Bộ cài kèm `THIRD-PARTY.txt` với giấy phép của mọi gói. Tự phát hành riêng tệp `.exe` thì cũng phải kèm tệp này. Chưa ký số.
