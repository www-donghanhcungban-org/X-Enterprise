# Trợ lý trên máy, giọng đọc và video

Dùng Python để tra hồ sơ, giao việc cho Qwen, đọc văn bản và dựng video. [X-Launch](../desktop/README.md#trang-x-launch) quản lý dự án trong `X-Enterprise.exe`. Hai lối tắt `X-Launch.exe` và `AI-Launch.exe` dùng [Forward.cs](Forward.cs) để mở ứng dụng mới. Danh sách vẫn ở `%APPDATA%\AI-Launch\config.json`.

`qwen-local` chỉ tra nguồn, đọc bộ nhớ và truy vấn CAD. Hub loại tài khoản khỏi `token grant --all` và từ chối cấp ghi CAD trực tiếp. Chia câu hỏi bộ nhớ, kể cả `/nhoai`, thành nhóm tối đa bốn mã. Quá bốn mã, tra cứu thường chỉ tìm trong hồ sơ dự án.

### Qwen3.5 9B Q5_K_M trên máy đã cấu hình LM Studio

- Chuẩn bị PowerShell 7, LM Studio và bộ `%USERPROFILE%\LocalAI9B` gồm `AI.ps1`, `chat.py`, `bridge.py`, `cuda.ps1` cùng tệp đi kèm. Dấu `%LOCALAPPDATA%\XMCP\offline-ai\lmstudio-9b.enabled` bật 9B cho X-Launch, Hỏi hồ sơ và delegate, không tự cài phần mềm.
- Bridge nhận stdin cục bộ, chỉ lấy phản hồi hoàn tất từ `xe-qwen35-9b`. Ảnh dùng projector F16. Không tự chuyển sang 4B khi lỗi. **LoRA thử nghiệm chỉ dùng với 4B.** Kiểm hồ sơ gốc và lưu ý LM Studio có thể ghi log.
- `/exit` thoát chat, model hết hạn sau 10 phút rảnh. `/stop` trả VRAM khi rảnh. Muốn dùng lại bộ 4B còn trên máy, dừng AI, đổi đuôi dấu thành `.disabled` rồi mở lại X-Launch.

## Bộ nhớ dài hạn

Từ gốc repo, chạy `python -X utf8 -m launcher.knowledge` rồi chọn dự án.

1. Chọn `/chung` (X-MCP), `/office` hoặc `/duan`. Tra bằng `/tim D21`, quay lại hồ sơ bằng `/hoi`.
2. Chủ máy dùng `/nho` để soạn hoặc `/goiy` để lấy gợi ý từ câu trả lời trước. Khi sửa, nhập ID bản nền.
3. Kiểm nguồn và `/lichsu` trước khi `/duyet 1`, `/bo 1` hoặc thu hồi bằng `/rut 1`. Thay 1 bằng ID đúng kho. `file:DU-AN.md#11` được kiểm cả tệp, cần rà lại khi tệp đổi.

AI gọi `memory_recall`. Kho mới chưa cấp quyền. Sau khi đăng ký dự án qua Hỏi hồ sơ, chủ máy chọn **một** lệnh để cấp (`read`) hoặc thu hồi (`none`). Xem [lưu và phục hồi](../docs/adr/0004-bo-nho-dpapi.md).

```powershell
.venv/Scripts/python.exe -m xmcp memory grant projects/DA01 codex read
.venv/Scripts/python.exe -m xmcp memory grant projects/DA01 codex none
```

## Hỏi hồ sơ trên máy

Hỏi bằng tiếng Việt hoặc chọn lệnh cụ thể. Ví dụ `File DWG B2 ở đâu?` tra tên tệp trực tiếp. `Tra bộ nhớ Revit hiện tại` chỉ tra bộ nhớ. `/cad` và `/revit` đọc tài liệu đang mở. Câu hỏi mơ hồ về tệp vẫn có thể dùng Qwen để phân loại.

Ví dụ `Số lượng VT-19 tầng 6?` được tra trực tiếp nếu các dòng liên quan chỉ thuộc bảng Excel ba cột cùng cấu trúc Mã, Tầng, Số lượng và khớp duy nhất. Chương trình kiểm tra cả những dòng ngoài bốn trích đoạn đầu. Nhiều dòng trùng điều kiện sẽ hiện vị trí để rà lại. Dữ liệu Excel là giá trị khi lưu, cần đối chiếu công thức và tình trạng duyệt.

Nếu mọi trích đoạn đều có số cuối mâu thuẫn với dòng cùng mô tả và đơn vị, không dòng nào bao trùm các mã được hỏi, hoặc có lệnh ép chọn đáp án, chế độ thường trả nguồn để đối chiếu. Các trường hợp khác dùng Qwen gốc khi cần. Không tự gửi dữ liệu sang AI khác hay lưu câu hỏi để huấn luyện.

Đây là lối vào có công cụ X-MCP. Muốn trò chuyện riêng thì dùng trang Trò chuyện của ứng dụng. Khi chỉ có một dự án, chương trình tự chọn mã. Khi có nhiều dự án, chọn đúng mã trước khi hỏi.

| Nhập trong trình tra cứu dòng lệnh | Kết quả |
|---|---|
| Tại sao D21 có hai loại cách nhiệt? | Qwen chọn trích đoạn trong ghi chú, bảng tra hoặc bộ nhớ đã duyệt |
| /tep dwg | Đường dẫn tương đối trong dự án |
| /nhoai D21 | Tra bộ nhớ qua MCP theo quyền trợ lý |
| /doc DA01 - Tra cứu quy định và đệ trình vật tư.xlsx \| D21 | Ô Excel có nội dung phù hợp |
| Đọc "thư mục/tệp.pdf" D21 | Trích đoạn kèm số trang nếu PDF có lớp chữ |
| /anh thư mục/hình.png \| Đọc ký hiệu | Nhận xét của Qwen, cần đối chiếu ảnh gốc |
| AutoCAD đang mở có bao nhiêu layer? | Kiểm tra bản vẽ, đọc từng trang và đếm layer khi add-in hỗ trợ |
| /revit level | Tra tầng nếu bridge Revit công bố truy vấn tương ứng |

Tool `project_search` tìm dòng trong DU-AN.md và tên tệp trong thư mục đã đăng ký. Giới hạn 5 dòng, 15 đường dẫn, 5.000 tệp và độ sâu 10. Cùng quyền đọc bộ nhớ dự án cho phép thấy các tên tệp này. Chỉ đưa hồ sơ được phép chia sẻ vào workspace. Tệp đính kèm cần đường dẫn tương đối cụ thể, tối đa 32 MiB. Hỗ trợ PDF, Word DOCX, Excel XLSX/XLSM, PowerPoint PPTX, ảnh PNG/JPEG tối đa 25 megapixel. Xem tối đa 100 trang hoặc mục, 3.000 ô Excel, ảnh thu nhỏ tối đa 1536 px mỗi chiều. Chữ nhỏ, ảnh quét và công thức Excel cần kiểm tra ở bản gốc.

Khi cài lại trên Windows, chủ máy chạy `.venv/Scripts/python.exe -I launcher/connect_qwen.py DA01` sau khi đăng ký ba kho. Lệnh cấp quyền đọc cho qwen-local ở global, office và dự án đã nêu. Nếu một kho chưa gắn với x-workspaces hiện tại thì không cấp kho nào. Dùng `memory grant projects/DA01 qwen-local none` để thu hồi quyền dự án. Quyền được kiểm lại trước khi trả lời, nên câu hỏi đang chạy cũng bị bỏ kết quả. Truy vấn `/cad`, `/revit` và `office/extract.py` cần cùng quyền này. Kết nối cố định đến 127.0.0.1:8930, dùng token riêng lưu bằng DPAPI. Đã thử với hub MCP SDK 2.4.0, Python của launcher có MCP SDK 2.1.1, httpx2, openpyxl, pypdf và Pillow. Trình đọc ảnh cần bộ mmproj. Nguồn được xử lý cục bộ. Tệp tạm khi suy luận có thể chứa văn bản hoặc ảnh rõ.

Trợ lý giới hạn ở `project_search`, `memory_recall`, `cad_status`, `cad_catalog`, `cad_query`. Model chọn trong các phương án có sẵn. Chương trình lập tham số và chỉ gửi truy vấn CAD đọc đã biết có trong danh mục. CAD lấy tài liệu **đang mở**, có thể khác dự án đang chọn. Không tự mở tệp DWG/RVT. Truy vấn thường tối đa 30 mục. Đếm layer đọc tối đa 600 mục và dừng nếu không kiểm chứng được phân trang. Kiểm tra trích dẫn chỉ xác nhận đoạn trả về có trong nguồn. Nguồn có thể sai hoặc mâu thuẫn.

Khi ứng dụng nằm trong thư mục X-Enterprise, trang X-Launch có mục **Trợ lý hồ sơ** ở thanh bên. Chọn dự án và nơi tra rồi nhập từng câu hỏi độc lập, xem [cách dùng](../desktop/README.md#trợ-lý-hồ-sơ). Mục này dùng Python trong `.venv`, cần có `openpyxl` để đọc Excel và `pypdf` để đọc PDF.

Từ gốc repo, có thể chạy tương tác (Enter trên dòng trống để thoát) hoặc truyền câu hỏi qua PowerShell 7

```powershell
python -m launcher.knowledge DA01
"D21 dùng 10 mm hay 13 mm?" | python -m launcher.knowledge DA01
"Đối chiếu XN-01 và XN-18" | python -m launcher.knowledge DA01 --search
```

Mỗi câu hỏi tối đa 600 byte UTF-8. Công cụ đọc lại `Projects/<mã>/DU-AN.md` trong x-workspaces đã chọn ở ứng dụng và các bảng `* - Tra cứu *.xlsx` ngay trong thư mục này. Bảng cần có tiêu đề ở dòng 3 và dữ liệu từ dòng 4, tối đa 12 cột, trong các sheet hiện **Quy định**, **Vật tư**, **Hồ sơ**, **Cần xác nhận**, **Quạt**, **Rà đơn quạt**. Giá trị Excel dùng bản lưu gần nhất. Chỉ đặt dữ liệu được phép tra cứu ở đây.

Tra theo từ khóa không dấu hoặc mã. Tối đa bốn đoạn được gửi cho Qwen cục bộ. Chương trình chỉ nhận mã lựa chọn và lấy nội dung từ nguồn. Khi GPU lỗi, vẫn có thể đọc trích đoạn. Dùng `--search` để bỏ qua model. Hồ sơ gốc không tự được lập chỉ mục toàn văn.

### Lệnh cho ứng dụng desktop

Trang Trợ lý hồ sơ gọi `python -X utf8 -m launcher.records --json <lệnh>` từ gốc repo. Mỗi dòng ra là một JSON. Lỗi là `{"error": "…"}` kèm mã thoát 1, kể cả lỗi tham số. Khi có chi tiết kỹ thuật, stderr chỉ in mã tham chiếu. Tra mã đó trong `%LOCALAPPDATA%\xmcp\logs\records.log` (hoặc `logs` dưới `XMCP_HOME` nếu đã đặt). Log đã che token, giữ tối đa hai tệp, mỗi tệp 1 MB, và có thể chứa đường dẫn thật nên không gửi cho người khác. Không ghi log khi thư mục này nằm trong x-workspaces hoặc trong repo. Truyền chữ người dùng nhập bằng một tham số `--find=<chữ>` và `--file=<đường dẫn>`, để giá trị bắt đầu bằng `-` không bị hiểu là cờ. Bỏ `--json` để đọc bằng chữ thường.

| Lệnh | Kết quả |
|---|---|
| `status` | Model đang dùng, rồi mỗi dự án một dòng `ready` và `reason`. Không ghi gì vào kho nhớ |
| `open DA01` | Đăng ký ba kho global, office và dự án. Không cấp quyền cho trợ lý, `reason` ghi lệnh cần chạy |
| `ask DA01 --source notes` | Câu hỏi ở stdin. Nguồn là `notes`, `memory`, `files`, `autocad` hoặc `revit`. Thêm `--search` để chỉ lấy nguồn, `--office` để tra thêm kho office |
| `read DA01 --file "thư mục/tệp.pdf"` | Câu hỏi ở stdin. Đọc tài liệu hoặc ảnh theo đuôi tệp |
| `memory list projects/DA01 --find D21` | Mọi mục trong kho, mới nhất trước, kèm `digest` |
| `memory add projects/DA01` | Ghi bản nháp từ JSON `topic`, `body`, `source`, `base` ở stdin |
| `memory suggest` | Qwen tóm tắt JSON `answer` ở stdin thành một dữ kiện. Không lưu |
| `memory approve projects/DA01 1 --digest …` | Duyệt mục 1. `reject` bỏ nháp, `withdraw` thu hồi. Từ chối nếu mục đã khác bản trong `memory list` |

`ask` và `read` trả `kind`, `title`, `text`, `sources`, `files`, `more`. Khi đã chọn `--source`, câu chữ và lệnh gạch chéo trong câu hỏi không đổi được nguồn. Hỏi hồ sơ vẫn tra bộ nhớ qua hub bằng quyền của trợ lý. Nhóm lệnh `memory` dùng quyền chủ máy như `xmcp memory`.

### Kiểm tra Qwen chọn nguồn

Trong **Hỏi hồ sơ**, nhập `/lora D21 đi âm dùng bảo ôn nào?` để thử adapter cục bộ với ít nhất hai trích đoạn. Chỉ áp dụng cho câu đó. Hỏi bình thường dùng model gốc. LoRA có thể chọn sai hoặc bỏ qua dòng đúng, cần đối chiếu nguồn. Xem [kết quả, cách huấn luyện và cài lại](../docs/research/2026-12-20-qwen4b-lora.md). CLI nhận `python launcher/delegate.py select --lora` với các dòng A, B, C, D theo định dạng trong `launcher/qwen_data.py`.

Trong **Hỏi hồ sơ**, tác vụ `select` đưa ba ví dụ MEP giả lập vào mỗi yêu cầu. Qwen chọn một trích đoạn hoặc trả `X` khi thiếu thông tin hay có mâu thuẫn. Nếu dòng đã chọn và dòng khác cùng phần chữ phía trước và cùng đơn vị nhưng khác số cuối, chương trình cũng trả `X`. Kiểm tra này có thể bỏ sót cách viết khác, bảng nhiều cột hoặc đơn vị khác nhau. Hãy so các trích đoạn hiện kèm thông báo chưa đủ căn cứ. Ví dụ chỉ dùng để hướng dẫn cách chọn. Trọng số GGUF và cửa sổ chat riêng giữ nguyên.

Chạy từ gốc repo trên máy có Qwen và GPU. Dùng `dev` khi điều chỉnh ví dụ. Bộ `holdout` đã dùng để tìm lỗi nên các ca chọn nguồn từ hai bộ này nay nằm trong `regression`. Bộ `validation` dùng để đo sau khi chốt thay đổi. Nếu dùng lỗi trong bộ này để sửa, cần thêm bộ kiểm tra mới.

```powershell
python -m launcher.eval_qwen dev --baseline
python -m launcher.eval_qwen dev
python -m launcher.eval_qwen regression
python -m launcher.eval_qwen validation --baseline
python -m launcher.eval_qwen validation
```

Mỗi dòng ghi nhãn kỳ vọng, đáp án model (`raw`), kết quả sau kiểm tra (`got`), số token đầu vào và số giây gồm cả nạp model. Dòng cuối ghi số ca đúng và số lần chọn nhầm nguồn. Trả `X` khi có đáp án hợp lệ bị tính sai nhưng không tính là chọn nhầm nguồn. Bài đo dùng dữ liệu giả lập, không gọi CAD hay đọc hồ sơ thật.

## Kiểm tra quy trình

Tại gốc repo, tạo `.venv` bằng Python 3.13 trở lên và cài `.[dev]` theo [hướng dẫn](../README.md#khởi-động-từ-mã-nguồn). Các bài kiểm thử launcher và Office luôn chạy bằng Python trong `.venv`, kể cả khi gọi tập lệnh bằng Python hệ thống.

```powershell
python scripts/check_project.py --extras-only
python scripts/check_project.py --desktop
python scripts/check_project.py --framework doctor
python scripts/check_project.py --framework gate-fast
```

Lệnh đầu chạy kiểm thử launcher, Office và hai tình huống không cần GPU. Lệnh thứ hai chạy cả định dạng, lint, mypy, compileall, kiểm thử hub, độ bao phủ và kiểm ứng dụng desktop. Bỏ `--desktop` khi chỉ kiểm Python. CI kiểm thêm logic thuần của add-in .NET.

Hai lệnh cuối chạy riêng các kiểm tra của khung. Trên Windows, trình gọi dùng Bash đi kèm Git for Windows trong tiến trình con để tránh chuyển nhầm đường dẫn hook Windows sang WSL. Không sửa PATH của máy, tệp hook hoặc ngưỡng của cổng.

Đo D-015 ngày 20/12/2026 với `python -m launcher.bench_routes` trên máy phát triển, MCP giả lập. Trước sửa mỗi câu gọi GPU một lần, câu tìm DWG mất 8,08 giây và câu về DN65 có nguồn mâu thuẫn mất 6,51 giây. Sau sửa cả hai không gọi model, khoảng 0,01 giây mỗi câu. Bộ kiểm tra chấm nội dung và số lần gọi, không dùng số giây này làm cam kết với hồ sơ thật.

Đo riêng bằng `python -m launcher.eval_tables` sau khi dựng trọng số D-014. Trong 12 ca bảng giả lập, Qwen gốc đúng 11 và LoRA đúng 9 khi gọi trực tiếp qua Vulkan. Cả hai chọn sai một dòng màu khi được hỏi về nét layer. Giữ LoRA theo yêu cầu. Bài đo này không chấm luồng tra Excel trực tiếp.

## Giọng đọc và video hướng dẫn

Dùng trong trang **Studio** của [Explorer](../desktop/README.md#trang-studio), hoặc bằng lệnh. Tất cả chạy trên máy. Lý do chọn ở [ADR-0007](../docs/adr/0007-studio-giong-doc-va-video.md).

Nếu đã cài giọng đọc trước 0.7.0, chạy `python launcher/setup_voice.py --only ffmpeg` để tải lại FFmpeg và lưu kích thước hai tệp thực thi. Lệnh này giữ nguyên các model đã tải.

Cài trên Windows x64 với [uv](https://docs.astral.sh/uv/) và khoảng 11 GB trống. Bản GPU cần driver NVIDIA hỗ trợ CUDA 13.2. Chế độ tự động dùng CPU nếu thiếu VRAM hoặc PyTorch không dùng được CUDA. Khi ép dùng GPU, ứng dụng báo lỗi để bạn kiểm tra driver. Nếu đã cài bản CUDA 12.8, chạy `python launcher/setup_voice.py --only runtime` để cập nhật thư viện và giữ các model đã tải.

```powershell
python launcher\setup_voice.py
python -m launcher.voice status
```

### Đọc văn bản

```powershell
Get-Content loi-doc.txt -Raw -Encoding utf8 | python -m launcher.voice read --voice "Ngọc Huyền" --check vi --out loi-doc.mp3
```

`--check` cho máy nghe lại và đọc lại đoạn sai. Tệp ra là `.mp3`, `.wav` hoặc `.m4a`, kèm một tệp `.json` ghi rõ giọng do AI đọc. Chèn `[cười]`, `[thở dài]` hoặc `[hắng giọng]` vào văn bản để thêm sắc thái. Đọc tiếng Anh thì giọng `Adam` rõ nhất trong 12 giọng đã đo.

Dạy cách đọc từ viết tắt và tên riêng ở mục **Từ điển** của trang Studio, hoặc bằng lệnh:

```powershell
python -m launcher.voice words
python -m launcher.voice teach --word AHU --say "a hát u"
python -m launcher.voice unteach --word AHU
```

Từ riêng nằm trong `%LOCALAPPDATA%\XMCP\voice\words.json` và thắng [danh sách đi kèm](voice_words.json). Phân biệt chữ hoa và chữ thường. Cỡ ống (`DN400`), cấp áp (`PN16`) và đơn vị viết liền số (`5m³/h`) đọc theo quy tắc chung, không cần thêm.

### Nhân bản giọng

Chỉ nhân bản khi chủ giọng đồng ý. Mẫu dài 3 đến 60 giây, một người nói, ít tiếng ồn.

```powershell
python -m launcher.voice enroll giong-toi --sample mau.wav --owner "Họ tên" --self
python -m launcher.voice enroll chi-lan --sample lan.m4a --owner "Nguyễn Lan" --consent dong-y.m4a
python -m launcher.voice forget chi-lan
```

`forget` xoá mẫu, hồ sơ đồng ý và bản nghe thử. Những tệp đã tạo bằng giọng đó vẫn còn, cần tự xoá. Nếu tiếng của giọng đó đang phát hoặc tệp đang mở, lệnh báo lỗi và giữ nguyên mọi thứ.

### Dựng video

Cần thêm [X-Studio](https://github.com/www-donghanhcungban-org/X-Studio) ở `C:\X-Studio\X-Studio` đã chạy `uv sync --no-dev`. Để ở nơi khác thì đặt biến `XSTUDIO_HOME`.

```powershell
python -m launcher.tutorial list
python -m launcher.tutorial preview launcher\lessons\explorer\vi.json --scene 2 --at 3 --out thu.png
python -m launcher.tutorial build launcher\lessons\explorer\vi.json --voice "Ngọc Huyền"
python -m launcher.tutorial build launcher\lessons\explorer\vi.json --kind meo --music nhac.mp3
python -m launcher.tutorial build launcher\lessons\explorer\vi.json --bloodshot
```

**Chỉnh tiếp bằng [Bloodshot](https://github.com/anomalyco/bloodshot#install)** (tùy chọn, đã thử CLI 0.1.1 ngày 26/12/2026). Chạy `python -m launcher.tutorial bloodshot "..\Video\explorer-vi.mp4"`. Mỗi lần xuất tạo thư mục mới `bloodshot-*` cạnh MP4, gồm `film.json`, bản sao `video.mp4` và bảng xem nhanh `sheet.png`. Giữ cả thư mục khi di chuyển. Dự án có một clip đã dựng gồm cả lời đọc. Các cảnh và phụ đề rời vẫn ở bài gốc. Thêm `--json` trước `bloodshot` để nhận đường dẫn từ lệnh.

Trên Windows, cài CLI trong WSL Ubuntu tại `~/.local/bin/bloodshot` như trên Linux. Ubuntu 26.04 x64 cần `ffmpeg`, `libglu1-mesa`, `libexif12` và các thư viện FFmpeg 8. Chỉ dùng MP4 cục bộ tin cậy ở ổ đĩa WSL đọc được. Bloodshot 0.1.1 nhận tốc độ từ 1 đến 240 khung hình mỗi giây. Studio kiểm tra `bloodshot version` trước khi sao chép. Thư mục `bloodshot-*` cạnh video chỉ xuất hiện sau khi kiểm tra dự án và hai đầu tệp PNG. Các lệnh dựng bài cũ chạy độc lập với Bloodshot.

Video, phụ đề `.srt`, ảnh bìa và hồ sơ `.mp4.json` nằm trong thư mục `Video` cạnh clone chính. Dựng lại chỉ ghi đè tệp do lần trước tạo ra và chưa ai sửa, nên phụ đề bạn đã chỉnh tay luôn còn. `preview` vẽ một khung hình trong khoảng một giây, tiện khi soạn bài. `--at` từ 0 đến 20 giây. Chọn tên `.png` mới cho `--out`. Nếu đã có ảnh giống hệt, lệnh giữ nguyên ảnh đó. Nếu ảnh khác, lệnh yêu cầu chọn tên mới.

| Thể loại | Dùng khi |
|---|---|
| `huong-dan` | Chỉ từng bước. Chữ bên trái, máy quay phóng tới chỗ đang nói |
| `gioi-thieu` | Giới thiệu nhanh. Ảnh lớn ở giữa, nền mờ theo ảnh |
| `meo` | Một mẹo ngắn cho điện thoại. Khung dọc 9:16, phụ đề lớn |
| `co-gi-moi` | Thông báo phiên bản mới. Từng ý hiện ra theo lời đọc |
| `so-sanh` | Trước và sau. Thanh trượt giữa hai ảnh |

Một bài là tệp JSON nằm cạnh ảnh của nó. Cách nhanh nhất là bấm **Soạn bài mới** ở trang Studio: thêm hoặc dán ảnh chụp, khoanh chỗ cần nhấn, gõ lời đọc. Bài lưu thành tệp JSON trong `Video\bai-hoc\<tên bài>\`. Viết tay hoặc để AI viết tệp này cũng được, trang Studio thấy bài mới khi mở mục Video.

| Trường của cảnh | Ý nghĩa |
|---|---|
| `title`, `tip`, `say` | Tiêu đề, việc cần làm, lời đọc (tối đa 18,5 giây mỗi cảnh) |
| `image`, `after` | Ảnh chụp, ảnh sau khi đổi, cùng tỷ lệ với `size` của bài. Bỏ `image` thì cảnh chỉ có chữ lớn |
| `focus` | Vùng cần nhấn `[trái, trên, phải, dưới]`, tính theo `size` của bài |
| `click` | Điểm con trỏ bấm `[ngang, dọc]` |
| `points` | Các ý hiện dần, tối đa 5 |
| `transition` | `slide`, `push`, `zoom`, `wipe`, `fade` hoặc `none`, thay cho kiểu mặc định của thể loại |

Ảnh của các bài mẫu chụp bằng `XE_SHOTS_SCALE=2 python scripts/test_desktop.py --shots THƯ_MỤC`, dùng dữ liệu giả nên không lộ hồ sơ thật.

## Máy chủ VPS

Bấm tên máy chủ ở thanh bên của trang X-Launch để mở terminal SSH. Kiểm tra đúng máy và dấu vân tay trong terminal. AI không tự đọc kết quả SSH, gửi lệnh hay tải hồ sơ lên VPS. Phiên SSH cần mạng và gửi những lệnh bạn nhập. Trạng thái có hồ sơ chỉ phản ánh tệp trên máy.

| Hồ sơ | Trình kết nối cục bộ |
|---|---|
| DHCB | `C:\VPS\Connect-Vps.ps1 dhcb` |
| VPS cũ | `C:\VPS\Connect-Vps.ps1 vps-cu` |
| Instabox | `C:\VPS\INSTABOX.SH\XAgent.ps1 Shell` |
| Bí danh khác | Ghi trong `~/.ssh/config`, một tên cụ thể mỗi dòng Host. Không liệt kê wildcard hay Include. |

## Qwen3.5 4B trên máy

Chạy `python launcher/setup_ai.py --vulkan` trên Windows x64 có NVIDIA. Bộ cài kiểm SHA-256 của [llama.cpp b13527](https://github.com/ggml-org/llama.cpp/releases/tag/b13527) và [Qwen3.5 4B Q4_K_M](https://huggingface.co/unsloth/Qwen3.5-4B-GGUF/tree/e87f176479d0855a907a41277aca2f8ee7a09523) trong `%LOCALAPPDATA%\XMCP\offline-ai`. Khi đổi GPU hoặc cài lại driver, chạy lại thiết lập. Máy mới không có NVIDIA có thể bỏ cờ để chỉ dùng chat CPU. Chạy lại không cờ giữ lựa chọn GPU đã lưu.

Để cài thêm bộ đọc ảnh F16 cùng phiên bản, dùng `python launcher/setup_ai.py --vulkan --vision`. Lệnh `/anh` tự nạp bộ đọc ảnh với `--mmproj`. Có thể kiểm tra riêng bằng PowerShell ở thư mục gốc với ảnh biểu tượng của dự án. Chỉ dùng ảnh cục bộ được phép đọc.

```powershell
$ai = Join-Path $env:LOCALAPPDATA 'XMCP\offline-ai'
$gpu = (Get-Content -LiteralPath "$ai\device.txt" -Raw).Trim()
& "$ai\vulkan\llama-cli.exe" --offline -m "$ai\qwen3.5-4b.gguf" -dev $gpu -sm none -ngl all --fit off -ot "token_embd.weight=$gpu" -c 4096 -b 512 --reasoning off --no-warmup --mmproj "$ai\qwen3.5-4b-mmproj-f16.gguf" --mmproj-device $gpu --image launcher/assets/app-icon.png -st -p "Mô tả ngắn hình này."
```

AI chính trong repo giao việc văn bản qua stdin UTF-8 theo D-009. Mỗi lần chạy nạp model rồi nhả VRAM khi xong. Không mở dịch vụ. AI chính chọn tác vụ và công cụ áp dụng chế độ tương ứng.

| Tác vụ | Thinking | Ngữ cảnh | Token sinh tối đa | Thời gian chờ |
|---|---|---:|---:|---:|
| `classify`, `extract`, `summary`, `draft` | Tắt | 4.096 | 256 | 60 giây |
| `analyze` | Bật | 8.192 | 2.048 | 180 giây |

Chọn `analyze` khi cần đối chiếu hoặc kiểm tra nhiều điều kiện. Công cụ yêu cầu llama.cpp dành tối đa 1.024 trong 2.048 token cho suy luận. Nếu thiếu phần kết luận, AI chính kiểm tra lại. Ví dụ với PowerShell 7 và dữ liệu giả lập

```powershell
"Trích mã hồ sơ. Dữ liệu: Hồ sơ MEP-248 đã duyệt." | python launcher/delegate.py extract --profile
"Kiểm tra layer DWG" | python launcher/delegate.py classify --labels CAD,OFFICE,REVIT,OTHER
"Tầng 3 có 8 ống, trong đó 2 ống thuộc file liên kết." | python launcher/delegate.py summary
"Đặt tiêu đề cho báo cáo kiểm tra ống tầng 3." | python launcher/delegate.py draft
"Phiếu A ghi 8 ống DN50. Phiếu B ghi 6 ống DN50. Cùng phạm vi. Chênh lệch bao nhiêu ống?" | python launcher/delegate.py analyze
```

Chỉ gửi phần cần thiết, tối đa 3.200 byte kể cả mô tả nhãn. Nội dung tạm đặt trong thư mục tạm của tài khoản trong lúc chạy. Không gửi bí mật. Đối chiếu kết quả kể cả khi exit 0 vì model có thể chọn sai nhãn, cắt câu hoặc bỏ sót dữ liệu. Khi lỗi hoặc sai, AI chính tự xử lý. Qwen không được cấp quyền SSH, ghi CAD hay chạy lệnh. Các AI tùy chỉnh trong tab dự án có thể dùng mạng theo cấu hình riêng.

Nguồn [AI-Launch 1.4.1](https://github.com/www-donghanhcungban-org/AI-Launch/tree/6e48eb36593ecaa12c104bd8b4a1231e4ff11bc1) theo [MIT](LICENSE.txt). Nay chỉ còn giữ biểu tượng. Mã của bản riêng xem ở commit `fd0af0c` trở về trước.

X-Launch lưu đường dẫn, distro và lựa chọn lệnh ở `%APPDATA%\AI-Launch\config.json`. Lệnh sync chỉ nhập thông tin định vị vào sổ hub. Mã và phụ thuộc của từng dự án ở nguyên trong repo riêng. Chỉ kiểm tra hoặc sửa repo theo yêu cầu người dùng. Việc mở terminal do người dùng chọn trong ứng dụng. Hub MCP không cung cấp công cụ chạy shell.
