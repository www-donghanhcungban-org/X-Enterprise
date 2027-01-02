# Changelog

## [Unreleased]

### Added

- `xmcp xdata inventory` kiểm kê chỉ đọc nguồn hồ sơ cũ và kho đang dùng, liệt kê xung đột trước khi chuyển. Xem [hướng dẫn](docs/ops/x-data.md). Chưa có lệnh chuyển.

## [0.7.0] - 2027-01-02

### Added

- Tab mở từ một thư mục trong kho lấy thư mục đó làm gốc. Ctrl+D ghim thư mục, Ctrl+bấm ở thanh bên mở thêm tab.
- Bộ quy ước MEP `tools/quy-uoc-mep`, nhận tên ống kéo giãn `OG-ONG-TDC-KEO`.
- 15 lệnh CAD cho bridge AutoCAD: block động, vẽ, sửa, tệp và plot (#244).
- Thuộc tính co, lượn, giảm trong kho block MEP, block `OG-PK-LUON-W400` và quy tắc ghi phụ kiện ống gió (#252).
- Skill `xuat-excel-pdf-anh` xuất Excel ra PDF và ảnh khổ A3, A4 (#254).
- Hộp lưu của X-Data cho đổi tên tệp. Tệp đi kèm video đổi tên theo.
- Studio có **Lưu vào X-Data** cho kết quả và bài hướng dẫn, chép vào thư mục con người dùng chọn trong kho, kèm các tệp đi cùng.
- Đối chiếu mẫu FAD với đơn hàng Excel, giữ danh sách ứng viên khi mơ hồ và xuất JSON kèm nguồn từng dòng. Tính năng đang thử nghiệm trên dữ liệu giả.

### Changed

- Kho X-Data đổi tên thành `x-workspaces` và nhận được thư mục `x-workspaces` đang có `projects` hoặc `office`. Kho tên cũ cùng ghim và tab trong kho vẫn dùng được. Ghim và tab trỏ ra ngoài kho của bản 0.6.0 bị bỏ, bản cũ được giữ ở `settings.truoc-x-workspaces.json`. Thư mục `workspaces/` của repo đổi thành `x-workspaces/`. Xem [ADR-0013](docs/adr/0013-x-workspaces.md).
- Trang Tệp không còn giới hạn 50 tab. Ghim và tab trong kho vẫn hiện khi ổ chưa cắm.
- Bộ cài chỉ đóng gói tệp có trong danh mục, dừng khi nguồn dựng khác HEAD, bỏ `site-packages/bin` và kèm `X-Enterprise-Files-<phiên bản>.json` để đối chiếu bản cài.
- Khi duyệt bằng X-Data, mục ngoài kho không được mở, hiện trong trang Tệp hay xóa từ ứng dụng. Video Studio vẫn nằm trong thư mục Video.
- Trình cập nhật nhận bộ cài X-Enterprise và tên XMCP tương thích, kiểm kích thước và SHA-256 trước khi lưu. Giữ bản 0.6.0 để quay lui.

### Removed

- **Không tương thích ngược.** Bỏ bridge Dhcb-Tools (cổng 8765 và 8766, `DHCB_BRIDGE_TOKEN`) và tool `cad_job`. AutoCAD chỉ dùng add-in X-MCP, Revit chỉ dùng X-MEP. `XMCP_CAD_BRIDGE=dhcb` bị từ chối lúc khởi động. Xem [ADR-0012](docs/adr/0012-bo-dhcb-tools.md).

### Fixed

- `plot_pdf` theo đúng khung nhìn và góc giấy; lệnh tệp CAD không chạm kho hồ sơ; chặn lồng và trùng tên block MEP (#248).
- Giữ ghim và tab khi kho tạm vắng, giữ ảnh bài nháp, đọc đường dẫn dài, tìm sâu bỏ dấu (#249).
- Ảnh chụp bàn giao từ chối liên kết hoặc hard link vào kho, kể cả qua đường cũ của tệp đã đổi tên; `project_search` bỏ qua mục đang bận và báo còn thiếu; log che giá trị bí mật chặt hơn (#250).
- X-MEP: chặn xoá nhầm đường khác cao độ, mất cài đặt và đặt chồng giá, ống (#251). X-MEP chưa nằm trong bộ cài 0.7.0.
- Lưu được bài Studio thứ hai vào cùng thư mục kho; lệnh sai cú pháp, `throw` hoặc `$ErrorActionPreference = 'Stop'` không còn đóng cửa sổ X-Launch, bấm Enter một lần là đóng, Ctrl+C không bị báo là lỗi; báo một lần khi giữ bản sao ghim và tab cũ.
- 9 thuộc tính mới của block MEP được ẩn; `block_insert` trả mã đối tượng vừa tạo và nhắc khi bản vẽ còn định nghĩa block cũ.
- Log che trọn giá trị bí mật ở nhiều cách viết hơn; `cad_catalog` không cắt mô tả lệnh; kho tạm vắng không còn bị báo là cần chuyển phạm vi.
- Dời đường dài 0 rồi thì bản xem trước cũ hết hiệu lực. Kho block MEP không còn mang tên người dùng và đường dẫn máy.
- Cổng bóc khối lượng không cho qua khi số ô lưới không phải số nguyên từ 1, hoặc khi số liệu là `nan`, `inf`; `setup_windows.py` che kho hồ sơ khỏi git trong clone và dừng khi git từ chối đọc repo.
- X-MEP: sửa thêm các lỗi đếm, xuất khối lượng, nhập thư viện, dựng tuyến từ CAD, kích thước tuyến và xuất bản vẽ. `XE_THUVIEN` nạp được nhiều block dùng chung block con giống hệt, kể cả khi tên layer, linetype, kiểu chữ khác hoa thường, và phân biệt MTEXT có khung; dọn hồ sơ tạm không xóa thư mục còn tệp mới sửa.

### Ghi chú lịch sử từ PROGRESS

- Lần chạy desktop đầu của T-106 phát hiện lỗi đổi tên thư mục khi đang tìm sâu. Trên `fix/files-rename-search`, bài `Late_search_results_cannot_restore_the_old_folder_name` giữ kết quả cũ đến khi tên đã đổi trên đĩa. Bài này thất bại trước sửa, đạt sau sửa. Chạy riêng `Found_files_follow_the_new_name_of_their_folder` từ 5/10 lên 10/10 lượt đạt.
- [GO 0.6.0](docs/ops/GO-NO-GO-v0.6.0.md) đã ký cho nội dung cũ. Vòng công bố đang bị chặn ở bước tạo tag. Tạm dừng phân phối vì phát hiện mới. Giữ nguyên hồ sơ, hai gói và bản quay lui 0.5.0. Cần kiểm G7 và ký đúng nội dung nếu dựng lại.
- D-049, D-050 · Nhánh `feat/chat-providers` thêm [chọn dịch vụ AI và lưu khóa theo tài khoản Windows](desktop/AI-PROVIDERS.md). Đạt 67 bài chat và 13 bài nhà cung cấp.

## [0.6.0] - 2026-12-28

### Added

- X-Enterprise cho phép mở riêng các mô-đun. X-Typing dùng lõi ghim từ kho chính, có kiểm tra cập nhật theo lịch và xuất bản vá để rà soát.
- Trò chuyện hỗ trợ [kết nối API](desktop/AI-PROVIDERS.md). Ứng dụng mã hóa khóa bằng Windows DPAPI theo tài khoản hiện tại trước khi ghi xuống đĩa.
- **Cài đặt → Chung** có nút **Cập nhật** và tùy chọn **Tự động cập nhật**. Ứng dụng kiểm tra SHA-256 của bộ cài Windows trước khi mở lúc thoát.
- Studio có tùy chọn xuất thêm dự án Bloodshot một clip và bảng hình sau khi dựng. Mặc định tắt. Trên Windows, tính năng này cần môi trường Studio của dự án và Bloodshot trong WSL Ubuntu. Khi xuất lỗi hoặc dừng sau bước lưu MP4, chọn **Thử xuất lại** để dùng video vừa lưu.

### Fixed

- Studio giữ tên tệp riêng cho từng lượt xuất đồng thời. Khi bài học đã thay đổi ở cửa sổ khác, bạn có thể lưu bản nháp thành bản sao. Công cụ xuất Bloodshot chỉ nhận các biến môi trường cần thiết.

- Trò chuyện giữ tùy chọn **Hoàn tác** khi dịch vụ trả về một phần câu trả lời và báo trạng thái kết thúc bất thường.
- Studio giữ cảnh báo bên cạnh kết quả, bảo toàn Hoàn tác và tránh vẽ lại khi chọn lại cùng thể loại. Khi đã mở 50 tab, việc xem kết quả trong Tệp giữ nguyên tab hiện tại.
- Hub áp dụng hạn bảy ngày cho khóa chống xử lý trùng ngay cả khi không có lượt ghi xen giữa. Bàn giao kiểm tra bằng chứng theo tên bài kiểm.
- Bộ máy giọng đọc chuyển sang CPU khi PyTorch không dùng được CUDA.

### Security

- Nâng PyTorch trong môi trường giọng đọc lên 2.16.0+cu132, giới hạn nguồn tải gói CUDA và kiểm tra nguồn trong tệp khóa.

## [0.5.0] - 2026-12-24

### Added

- Trang Trò chuyện có nút **Khởi động Qwen 9B** (hoặc lệnh `/khoidong`) ở mọi chỗ báo chưa nối được LM Studio hay chưa có model. Bấm là LM Studio được mở và model được nạp ngầm, xong thì tự nối và chọn đúng model. Không được thì hiện đúng lý do.
- X-Launch thành một trang trong ứng dụng desktop: danh sách dự án, mở terminal, chạy lệnh, mở VS Code, xem tệp, thêm và sửa dự án, tải kho mã từ Git, kiểm tra lệnh đã cài, tạo lối tắt trên màn hình nền, mở máy chủ SSH và trợ lý trên máy, nhập và xuất danh sách, sao chép lệnh để chạy trong PowerShell. Dùng chung danh sách với bản X-Launch riêng.
- Trang X-Launch có trang riêng cho từng máy chủ, mở được SSH kèm Qwen, và ghi rõ tệp nào còn thiếu khi chưa kết nối được.
- Trợ lý hồ sơ là một trang trong ứng dụng thay cho cửa sổ terminal: hỏi hồ sơ, bộ nhớ, tệp và bản vẽ đang mở, mở thẳng nguồn, đọc tài liệu và ảnh, soạn và duyệt bộ nhớ. Câu hỏi và câu trả lời không được lưu lại.
- Giao diện ứng dụng desktop dùng chung một bộ kiểu: cùng bề rộng nội dung, tiêu đề, thẻ, lời báo và ô chọn ở mọi trang. Mọi nút có tên cho trình đọc màn hình, nút chính có khung tiêu điểm thấy rõ, và bấm đúp vào Xoá… ở trang Dọn nhánh không xoá gì.
- Trang Studio dừng được mọi tiếng đang phát bằng nút hoặc Esc, soạn cảnh thấy ảnh và chữ cạnh nhau, hỏi trước khi xoá giọng và hoàn tác được khi bỏ cảnh. Trang X-Launch có Dọn nhánh trên thanh tiêu đề, câu hỏi xoá nhắc lại cảnh báo, nhánh vừa xoá lấy lại được tới khi đóng ứng dụng, lỗi khi lưu dự án nằm cạnh nút Lưu. Đổi bài lúc đang ở mục khác của Studio thì quay lại Video không còn thấy khung hình của bài cũ. Sửa bài trong lúc đang lưu thì phần sửa được giữ lại cho lần lưu sau, cảnh vừa bỏ vẫn hoàn tác được, và lưu lần nữa không chép ảnh thêm lần nữa. Mở lại bài đã đóng không làm mất bài khác đang soạn. Lấy lại nhánh dừng ngay ở nơi không trả lời.
- Bộ cài Windows mang cả ứng dụng desktop, kèm giấy phép của mọi gói bên trong. Mục X-Launch trong Start và lệnh `xmcp launcher open` mở thẳng trang X-Launch của nó. Lối tắt cũ vẫn chạy.
- Mở ứng dụng desktop lần nữa thì cửa sổ đang có hiện lên, thay vì có hai cửa sổ ghi đè cài đặt của nhau.
- Trang X-Launch dọn được nhánh đã merge và thư mục làm việc của chúng, trên cả Windows và Ubuntu. Trang Tệp có thêm ổ Ubuntu.
- Trang Tệp tìm được trong mọi thư mục con, có khung xem trước cho ảnh, bản vẽ, PDF, Excel, video và văn bản, kéo thả tệp giữa thư mục, tab và File Explorer, và hoàn tác khi chuyển nhầm.
- Trang Tệp hiện được hai thư mục cạnh nhau (Ctrl+\), kéo tệp thẳng từ khung này sang khung kia.
- Trang Tệp nói rõ đang đọc, đọc lỗi hay đang lọc, tô mục đang mở ở thanh bên, có nút “…” cho các cấp đầu của đường dẫn dài, mở nhiều tệp cùng lúc, ghi tên khi bấm ra ngoài ô đổi tên, và khoá nút không dùng được. Rời ô đổi tên bằng cách khác thì tên cũ giữ nguyên. Ô đổi tên đi theo tệp khi các dòng dịch chỗ, và chỉ tự đóng khi tệp không còn. Tên mới hiện ngay cả khi thư mục đọc chậm. Đổi tên thư mục có tệp đang mở thì báo đúng nguyên nhân. Tab hẹp không còn bị đóng nhầm khi bấm để chuyển.
- Trang Tệp có kiểu xem lưới ảnh: thấy ngay hình của bản vẽ, PDF, ảnh, Word và video trong thư mục.
- Explorer có trang Studio: đọc văn bản tiếng Việt và tiếng Anh, nhân bản giọng khi chủ giọng đồng ý, dựng video hướng dẫn với năm thể loại. Chạy trên máy bằng GPU, tự chuyển sang CPU khi GPU bận.
- Trang Studio soạn được bài hướng dẫn ngay trong ứng dụng: thêm nhiều ảnh một lúc hoặc dán ảnh vừa chụp, khoanh chỗ cần nhấn bằng chuột, gõ lời đọc, sắp xếp cảnh.
- Trang Studio có từ điển phát âm: dạy máy đọc từ viết tắt và tên riêng, nghe thử trước khi lưu.
- Lệnh `python -m launcher.voice` và `python -m launcher.tutorial`, cùng sáu bài mẫu về Explorer.
- Explorer có trang Tệp: trình duyệt tệp nhiều tab trên thanh tiêu đề, lọc không dấu, ghim thư mục, khôi phục tab khi mở lại.
- Bản mẫu ứng dụng desktop bằng Avalonia ở `desktop/`, trò chuyện qua LM Studio và gõ tiếng Việt bằng lõi X-Typing.
- Tra cứu tệp và trích nguồn Office theo quyền dự án. Bộ nhớ theo phạm vi có bước duyệt.
- Kiểm thử hồi quy cho AI-Launch, Office và gói cài Windows. Hai gói phát hành có tệp SHA-256 đi kèm.

- Kiểm chuỗi cung ứng trong CI: license theo allowlist, ngoại lệ lỗ hổng (`security-exceptions.json`) chỉ nhận CVE/GHSA/PYSEC, đủ
  `reason`, `approved_by`, `expires` và hết hạn tối đa sau 366 ngày, theo dõi vòng đời Python hằng tuần, PR thêm gói mới phải nêu tên gói.

### Changed

- Trang Trò chuyện không còn làm mất câu trả lời: sửa câu hỏi, tạo lại dở dang hay xoá hội thoại đều lấy lại được bằng Hoàn tác hoặc Ctrl+Z. Tạo lại dở dang nhiều lần liên tiếp thì mỗi lần Hoàn tác lấy lại một câu, tới câu trọn vẹn gần nhất. Đóng ứng dụng khi đang sửa câu hỏi cuối không còn làm mất lượt đó. Model đã chọn được giữ nguyên khi có hai bản trùng tên, kể cả trùng mô tả.
- Ở ô tìm hội thoại và ô tìm dự án, ↑ ↓ đi giữa các kết quả. Mở một mục trong Cài đặt rồi lăn chuột hay nhấn mũi tên thì chỉ cuộn trang, không đổi thiết lập.
- Trang Tệp không còn đứng hơn 20 giây khi máy có ổ mạng đang mất kết nối.
- Các tool của hub trả mỗi câu trả lời một lần, không kèm bản JSON trùng và lược đồ đầu ra. `cad_query` trả JSON gọn.
- `msg_inbox` và `handoff_read` có trần 6.000 ký tự, tăng bằng `max_chars`. Chỉ tin hiện trọn mới được đánh dấu đã đọc. Tin chưa đọc đứng trước.
- `search` tìm đủ các từ, không cần liền nhau.
- AI-Launch đổi tên thành X-Launch, cả tệp chạy, cửa sổ và lối tắt trong Start. Dự án, thiết lập và lối tắt cũ giữ nguyên.
- Ứng dụng desktop đổi tên thành Explorer, tệp chạy là `X-Explorer.exe`. Dữ liệu cũ giữ nguyên chỗ.
- `xmcp serve` và `xmcp stdio` kiểm biến môi trường lúc khởi động và thoát mã 2 nếu `XMCP_CAD_BRIDGE`, `XMCP_ALLOW_SNAPSHOTS`, `XMCP_HOME`
  hoặc `XMCP_DXF_DIR` sai; thông báo chỉ nêu tên biến. `XMCP_HOME` tương đối trước đây được nhận, nay bị từ chối.
- Tra cứu trực tiếp khi xác định được tệp hoặc ô duy nhất. Bộ chọn thử nghiệm chỉ chạy khi gọi `/lora`.
- Hồ sơ dùng `workspaces/projects/`. Sao lưu và đối chiếu trước khi chuyển thủ công từ `projects/`.

### Removed

- Bản X-Launch riêng dùng cửa sổ Edge, vì ứng dụng desktop đã làm đủ việc của nó. Danh sách dự án và lối tắt cũ giữ nguyên. Bộ cài thay tệp chạy cũ bằng một tệp nhỏ mở thẳng ứng dụng, và nhắc đóng bản cũ nếu nó đang chạy.

### Fixed

- Cài đè không còn để lại gói Python của bản trước, và bộ cài từ chối khi Python đó đang được dùng.
- Xem trước và kết quả ghi CAD nêu tên bản vẽ sẽ bị ghi.
- `block_explode` báo trước thuộc tính ẩn có giá trị sẽ mất, và đưa cảnh báo XCLIP lên đầu ghi chú.
- `entity_move` không còn chạy hai lần được trên tia và đường dựng bằng một bản xem trước cũ.
- Kết quả ghi không còn đếm danh sách handle bị cắt ở 200. `entity_geometry` với `limit` nhỏ không còn làm cụt toạ độ.
- `prime` luôn chừa chỗ cho claim, git và PROGRESS khi có tin hoặc bàn giao dài.
- Kho dữ liệu của hub được sao lại trước khi nâng lược đồ, không ghi đè bản sao cũ. Chỉ `xmcp serve` mới nâng, sau khi đã giữ được cổng. Trước đây một lệnh lẻ từ bản mới cũng nâng kho, làm hub cũ đang chạy không khởi động lại được.
- Hook commit không ở chế độ chặn thì không bao giờ làm hỏng `git commit`. Hook đã cài cần tạo lại bằng `xmcp precommit-hook`.
- `xmcp doctor` kiểm add-in riêng ở cổng 8776 và báo khi tác vụ Windows chạy hub từ một bản khác.
- `text_replace` giữ nguyên mã thụt lề, tab và mã ký tự như `\U+2205` trong MText. Trước đây số nằm trong mã cũng bị thay.
- `block_quantity` và lệnh đọc DXF đếm đủ số block trong mảng MINSERT. Trước đây mỗi mảng chỉ tính là một. Cần cài lại add-in; kết quả không có `minsertArrays` là từ add-in cũ. Lệnh đọc DXF không còn đếm block nằm ở layout giấy.
- Đơn vật tư ghi `1.110` dạng chữ, ở cột hay trong mô tả, được gắn cờ để kiểm, không còn đọc thành 1,11 hay 1. Thân ống có cạnh dưới 50 mm và dòng chỉ có kích thước mà một ô đọc không ra cũng được gắn cờ.
- Đối soát khối lượng nhận đủ các hệ gió, gồm khung EAD và chữ ghi PAF, FAF, EAF. Bản vẽ chỉ có một khung ghi EAD nay được hiểu là khung hệ như FAD, nên cần khai `frame`.
- `layer_translate` và `entity_layer_assign` từ chối layer nguồn đang đóng băng, đúng như mô tả lệnh.
- Bản xem trước lệnh ghi CAD nêu số dòng chưa hiện. Đơn sai cột được báo trước khi AutoCAD chạy.
- Trang Trò chuyện không còn làm mất chữ đang soạn khi mở hội thoại khác, và lấy lại được câu trả lời sau khi sửa câu hỏi hoặc tạo lại hỏng. Ctrl+Z bấm nút Hoàn tác của thông báo ở mọi trang, Esc ở trang khác không còn dừng câu trả lời, lỗi LM Studio nêu đúng lý do, Cài đặt và Phím tắt mở đúng phần của trang đang đứng.
- Hoàn tác xoá hội thoại trả lại cả tệp đã lưu khi đang tắt lưu hội thoại. Đổi tên một hội thoại đang sửa câu hỏi đầu không còn làm trống tệp của nó. Ctrl+K, Ctrl+M và Ctrl+R không còn chạy ngầm sau Cài đặt và Phím tắt. Mở Cài đặt, Phím tắt hoặc sang trang khác thì danh sách model đóng lại, không còn nằm đè lên.
- Ứng dụng không còn bị đóng khi mở nhiều tab hơn bề ngang của thanh tab.
- Page Up và Page Down trong trang Tệp chuyển mục đang chọn. Trước đây chỉ cuộn danh sách.
- `prime` đọc được trạng thái git của repo nằm trong WSL khi hub chạy trên Windows. Khi không đọc được thì nêu lý do, không đếm được tệp thay đổi thì ghi không rõ, và cảnh báo khi nhánh đang đứng thiếu commit của main.
- Nhảy tới một tệp trong trang Tệp giữ đúng tệp được chọn khi danh sách đọc lại ngay sau đó, kể cả khi thư mục chứa tệp đang mở sẵn.
- Shift+Enter trong ô câu hỏi trên Windows chèn đúng một ký tự xuống dòng. Tên ứng dụng không còn đè lên nút ở góc trái.
- Giữ dữ liệu khi gỡ bản mới. Trước khi nâng cấp, dừng hub và sao lưu toàn bộ thư mục dữ liệu. Tránh chạy trình gỡ 0.4.0 trên thư mục chứa dữ liệu.
- Giữ hiệu lực bản sao lưu khi phát lại yêu cầu không đổi. So khớp chủ đề Unicode và mã kỹ thuật đầy đủ.
- Xác minh SHA-256 của Python nhúng trước khi giải nén.
- Đóng ứng dụng khi trang Tệp đang chép hoặc chuyển thì được hỏi lại, và Windows làm nốt thay vì để lại tệp dở dang.
- Trang Tệp từ chối đổi tên, xoá và chuyển tệp có tên kết thúc bằng dấu chấm hoặc dấu cách, thay vì làm nhầm sang tệp cạnh đó. Cắt, sao chép và kéo thả cũng vậy.
- Dọn nhánh không còn đánh dấu sẵn thư mục có tệp của người dùng nằm ngay trong `node_modules` hay `.venv` (không soi thư mục con của gói), và không chạy `git status` trong kho có khai bộ lọc chạy lệnh.
- Ứng dụng không còn ghi đè `settings.json` khi đọc lỗi. Trình soạn bài không còn sập khi clipboard bận. Trang Trò chuyện không còn kẹt ở “Đang tìm model…” với máy chủ trả lời chậm.
- Trợ lý hồ sơ đọc được PDF. Trích Word giữ tab và xuống dòng nên số không còn dính vào nhau. Đoạn trích không cắt giữa mã, và báo khi còn đoạn chưa hiện.
- Xoá giọng nhân bản khi đang phát không còn xoá dở.
- `prime` hiện mọi bàn giao đang mở. Gửi lại khoá cũ của claim đã nhả hoặc hết hạn thì báo lỗi, không trả lời “đã giữ”.
- Lý do trả lại việc trong `xe_task` còn sau khi nhận lại.
- `xmcp serve` ở địa chỉ khác không còn nâng lược đồ kho dưới một hub đang chạy.
- Kho `xe.db` chỉ còn được nâng lược đồ bởi `python -m xmcp.xe serve`; lệnh khác gặp kho cũ thì từ chối và nêu lệnh cần chạy.
- `handoff_read` nhận thêm `handoff_id`, đọc được bàn giao không có mã việc mà không phải nhận.

### Security

- Mọi lệnh và tool từ chối đầu vào sai dạng: tham số lạ, ký tự điều khiển, số vượt 64 bit, tên quá dài. Trước đây gõ sai tên tham số người nhận của `msg_send` thì tin riêng thành tin gửi mọi AI. Vì vậy `limit` vượt trần báo lỗi thay vì tự hạ, `claim` chỉ nhận mã việc dạng `T-NNN` và tên nhánh hợp lệ, tham số tuỳ chọn không dùng thì bỏ hẳn thay vì gửi chuỗi rỗng.
- Add-in AutoCAD từ chối `params` hoặc `documentId` sai kiểu, không chạy trên bản vẽ đang mở. Cần build và cài lại add-in.
- Log che bí mật ở cả chuỗi nguyên nhân của ngoại lệ và ở các dòng do SDK MCP ghi.
- `document_id` trống hoặc toàn dấu cách bị từ chối, không âm thầm dùng bản vẽ đang mở.
- Công cụ quét phụ thuộc chạy ở môi trường riêng, ghim kèm mã băm, và quét cả gói NuGet của ứng dụng desktop.

- Tài khoản tra nguồn giữ quyền chỉ đọc khi cấp quyền CAD hàng loạt. Ẩn token bridge và môi trường khỏi chuỗi mô tả cấu hình.
- Cập nhật thư viện ảnh của bộ kiểm thử và quét phụ thuộc trên từng PR.

## [0.4.0] - 2026-12-19

### Added

- Phát hành bộ cài Windows và gói add-in AutoCAD tải riêng.

[Unreleased]: https://github.com/www-donghanhcungban-org/X-MCP/compare/v0.5.0...HEAD
[0.5.0]: https://github.com/www-donghanhcungban-org/X-MCP/releases/tag/v0.5.0
[0.4.0]: https://github.com/www-donghanhcungban-org/X-MCP/releases/tag/v0.4.0
