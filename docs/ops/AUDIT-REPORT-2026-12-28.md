# Rà soát X-Enterprise ngày 28/12/2026

## Đối chiếu ngày 29/12 trên main sau PR #176

Ba lượt rà độc lập từ `1a59cb0` đến `9037226` bao phủ các nhóm ARCH, SEC, CODE, TEST, DEP, DOC, XFEAT và HAR do `audit plan` chỉ ra. Cụm CAD đạt 10 bài sổ job và 5 bài điều phối. Cụm Launch và Studio đạt 11 bài chọn lọc trên bản dựng có sẵn. Cụm launcher đạt 67 bài và tài liệu đạt 17 bài. Không có thay đổi gói trong hai dự án .NET được rà. Chưa kiểm lại lịch sử bằng gitleaks cục bộ.

- Kế hoạch còn giao lại T-114 đến T-118 dù đã có bằng chứng. Đồng bộ với PROGRESS và kiểm bằng `python .xtemplates/scripts/xt.py plan waves --plan docs/autopilot/PLAN-harden-integrity.md --max 2`.
- Đường dẫn DLL chứa dấu làm hỏng bước ghi script ASCII. Chuyển đường dẫn sang biến môi trường của tiến trình AutoCAD riêng. Chạy lại `python docs/bang-chung/integrity/idle/run.py` trong thư mục có chữ “bản thử” đạt `rejected=True calls=0 Idle=True pass=True`. DWG giữ nguyên SHA-256 `9ec783cbcc526c18527be0173759e493a2d24520f0c7d29f598e15aadf780914`.
- G7 trên `9037226` trả NO-GO do verify và review_debt dù 58 lệnh blueprint đạt. Doctor qua Git Bash báo 0 lỗi, cảnh báo D-057, dung lượng tạm thấp và phiên bản khung. Giữ T-103 dừng.

## Đối chiếu ngày 29/12/2026

**AUD-CODE-018 đã kiểm trên AutoCAD 2026 có giao diện.** Chạy `python docs/bang-chung/integrity/idle/run.py` trên Windows với .NET SDK 10 và bản mẫu Label Block.dwg đi kèm Autodesk. Bài thử biên dịch trực tiếp MainThread và PureDispatch của main tại `f9e75f6`. Trong phiên riêng, lệnh giữ luồng chính đến khi yêu cầu hết hạn sau 200 ms. Hàm đếm thay thao tác ghi để kiểm số lần được gọi. Một yêu cầu thứ hai chạy ở Idle xác nhận hàng đợi đã được xử lý. Không lưu DWG.

- Kết quả `rejected=True calls=0 Idle=True pass=True`. Có 3 layout, 1 đối tượng, SHA-256 của danh sách layout và handle trước và sau đều là `E195512D29C93BDFED7540DA33453C071ECD7A4320C54004EDC18C2AE0111961`.
- Tệp nguồn và bản sao sau khi AutoCAD thoát đều khớp dữ liệu ban đầu, SHA-256 `9ec783cbcc526c18527be0173759e493a2d24520f0c7d29f598e15aadf780914`.
- `dotnet test addin/tests/XmcpPure.Tests` đạt 262 bài, không bỏ qua. Ca đã nhận việc rồi mới hết giờ được kiểm ở bộ .NET với cả nhánh trả kết quả và ném lỗi, không gửi lại. Chưa thử nhánh này bằng thao tác ghi lên DWG thật.

Sau [PR #174](https://github.com/www-donghanhcungban-org/X-Enterprise/pull/174), mã ứng dụng tại `f9e75f6` trùng bản đã chạy 1.093 bài desktop trên Windows, bỏ qua 22. Có 186 bài Launch và 65 bài Studio đạt. Kiểm lại hai cửa sổ trên cùng mã ứng dụng với [bài thử riêng](https://github.com/www-donghanhcungban-org/X-Enterprise/blob/32980d8/docs/bang-chung/integrity/2026-12-29-windows.md) cho đúng các SHA-256 đã lưu. Đã rà lại đường hoàn tác cả lô và đọc cấu hình X-Launch. Cấu hình sai kiểu bị từ chối trước khi thay tệp hoặc bản sao.

Studio đã qua các ca xung đột, hủy và phục hồi của PR #170. Thử trên thư mục tạm Windows có dấu, từ chối tạo tệp và thư mục con bằng ACL, xác nhận tạo thư mục con bị từ chối. Lệnh xuất dừng khi không tạo được vùng tạm. SHA-256 của phim cũ, hồ sơ JSON và tệp riêng không đổi. Chỉ thay ACL của thư mục thử và khôi phục ngay sau kiểm tra.

Chạy `.venv/Scripts/python.exe -m docs.bang-chung.integrity.studio_race` từ gốc repo. Cả 10 lượt với hai tiến trình cùng xuất vào đích mới đều có đúng một lượt thành công. Phim, phụ đề và mã băm trong hồ sơ khớp cùng lượt, tệp riêng nguyên vẹn. Bài dùng dữ liệu giả và đồng bộ ngay trước khi đặt tệp, không gọi FFmpeg. Chưa kiểm mất điện. [Sổ hiện tại](AUDIT-STATUS.md) đã ghi nhận kết quả Idle của AUD-CODE-018 trên bản sao DWG.

Tại `a8547d4`, nguồn và bài kiểm tra của nhánh tài liệu trùng với main. [PR #171](https://github.com/www-donghanhcungban-org/X-Enterprise/pull/171) sửa AUD-XFEAT-013. Đã rà lại điều kiện cập nhật trong `record_job` và chạy cả ca trùng mã giữa ứng dụng, khác tác nhân, khác pha, phản hồi sai mã và đối soát lặp. Kết quả Windows đạt 106 bài và doctest trả 0.

```powershell
.venv/Scripts/python.exe -m unittest tests.test_cad_job launcher.test_voice launcher.test_tutorial
.venv/Scripts/python.exe -B -m doctest docs/bang-chung/2026-12-28-toan-ven.md
```

Bảng dưới lưu số liệu lần rà đầu.

## Rà toàn dự án sau PR #168 tại `1a59cb0`

**Đề nghị giữ lại ứng viên 0.6.0.** Năm phát hiện mới có thể làm mất thay đổi hoặc ghi sau khi đã báo chưa chạy. Ba phát hiện khác có thể làm sai trạng thái hoặc kết quả. [D-057](../autopilot/DECISIONS.md) ưu tiên xử lý trước đợt trình diễn MEP. [Hồ sơ GO](GO-NO-GO-v0.6.0.md) ghi quyết định ở thời điểm ký và được giữ nguyên.

| Mức | Mở mới | Đã sửa lũy kế | Chấp nhận còn hạn |
|---|---:|---:|---:|
| 🔴 | 5 | 10 | 0 |
| 🟠 | 3 | 63 | 0 |
| 🟢 | 0 | 13 | 7 |

### Phạm vi và bằng chứng đợt tiếp quản

Có 1.071 đường dẫn do Git quản lý. `xt.py audit plan` nhận diện 644 tệp theo bộ lọc của khung, gồm 163 Python, 132 .NET, 17 shell, 85 tệp kiểm thử, 9 workflow. Đã khảo sát 13 nhóm ở mức rút gọn. Đọc theo luồng hub, Office và CAD, desktop Avalonia, launcher và công cụ đóng gói, cấu hình, CI và tài liệu. Có kiểm dữ liệu SQLite và giao diện AXAML dù bộ dò tự động đánh dấu hai nhóm này không áp dụng. Phần khung và phụ thuộc được kiểm tại các điểm tích hợp. Không kiểm từng dòng mã nguồn bên thứ ba, dữ liệu ngoài Git hay hồ sơ khách hàng.

| Kiểm tra | Kết quả và giới hạn |
|---|---|
| `xt.py doctor --json`, `ci-check`, `progress-check`, `blueprint-status BLUEPRINT.md --json` | Exit 0. Doctor cảnh báo vòng phát hành bị chặn và mức tự gộp L3. Có 68 MUST đạt, hai mục miễn hoặc không áp dụng, 10 mục đạt không có lệnh kiểm và 924 SHOULD còn mở. Không đổi Blueprint. |
| Bốn bằng chứng có thay đổi | BASE-DOC-004 và PRF-CLI-001 có nâng cấp, chẩn đoán, mã 0/1/2 và quay lui trong [runbook](RUNBOOK.md). BASE-ERR-010 có bài từ chối token và yêu cầu ngoài phạm vi trong [test_auth.py](../../tests/test_auth.py). BASE-REPO-004 khớp MIT giữa [manifest](../../pyproject.toml) và [LICENSE](../../LICENSE). |
| [CI trên main](https://github.com/www-donghanhcungban-org/X-Enterprise/actions/runs/52269059977) | Đọc nhật ký đúng SHA. Python 3.13 và 3.15 mỗi bản 676 bài. Coverage 99% chỉ cho hub đã cấu hình. Launcher 168 bài gồm 4 bỏ qua, Office 21 bài, add-in thuần 257 bài đạt. Desktop Linux 1.057 đạt, 47 bỏ qua. |
| [Desktop Windows](https://github.com/www-donghanhcungban-org/X-Enterprise/actions/runs/52269059977/job/161641205807) | 1.080 đạt, 24 bỏ qua. Đối chiếu 20 ContrastTests với kiểm sáng/tối và chữ được chọn, 6 LookTests với nhãn và bố cục, 33 SplitTests gồm chuyển tiêu điểm bằng bàn phím. Chưa thử trực tiếp DPI hoặc trình đọc màn hình. |
| [Quét bí mật](https://github.com/www-donghanhcungban-org/X-Enterprise/actions/runs/52269059998) và [phụ thuộc](https://github.com/www-donghanhcungban-org/X-Enterprise/actions/runs/52269059991) | Hai workflow đạt. CodeQL và readme-smoke cũng đạt. AUD-CI-001 đã xử lý tại #139 bằng môi trường quét riêng. Lệnh Gitleaks cục bộ bị hook chặn. Chưa có kết quả quét phụ thuộc mới tại máy. |
| `bash .xtemplates/scripts/dev-task.sh gate` tại máy | Exit 1 ở build vì trình bao .venv gọi Python Windows và WSL báo `UtilBindVsockAnyPort`. .NET Windows cùng lỗi. Lượt Python rộng trên Linux thiếu thư viện và socket. Guard chặn một số lệnh gộp. Chưa đo lại toàn bộ cổng tại máy. |
| Kiểm cục bộ từng cụm | `ruff check --no-cache src tests office`, `python3 -B scripts/sync_xtyping.py --check` và `python3 -B -m unittest discover -s tools -p test_mep_evidence.py` đều exit 0, bộ MEP có 17 bài. Đọc thử một mục giả 40 lần, p95 1,674 ms. Số này chưa đo thời gian một quy trình người dùng. |
| [Bốn ca tái hiện Python](../bang-chung/2026-12-28-toan-ven.md) | `PYTHONPATH=src python3 -B -m doctest docs/bang-chung/2026-12-28-toan-ven.md` exit 1, đúng bốn so sánh thất bại trên dữ liệu giả. |
| Kiểm sổ và kế hoạch | `xt.py audit check docs/ops/AUDIT-STATUS.md` exit 0 về cấu trúc. Thêm `--strict` exit 1 vì tám phát hiện còn mở. Hai lệnh `plan waves` với `--max 2` exit 0, lần lượt 6 việc trong 4 đợt và 10 việc trong 6 đợt. |

### Tám đường tái hiện và xác minh độc lập

Các lượt rà độc lập theo cụm đã kiểm chéo lẫn nhau. Ba lỗi xuất tệp được nhóm desktop kiểm lại. Nhóm launcher kiểm lại việc hủy desktop và hai lỗi CAD. Nhóm hub kiểm lại hai lỗi X-Launch. Phiên chính chạy lại bốn ca đo được. Bốn ca còn lại là suy luận có thứ tự thao tác cụ thể, chưa đo trong ứng dụng thật.

| ID | Tái hiện trên dữ liệu thử | Kết quả cần bảo vệ và việc sửa |
|---|---|---|
| 🔴 AUD-CODE-018 | [MainThread.cs](../../addin/autocad/MainThread.cs) dòng 27–41. Dừng Idle sau khi đọc IsCompleted là false. Timer đọc started bằng 0, kết thúc Task. [BridgeServer.cs](../../addin/autocad/BridgeServer.cs) dòng 174–184 trả 503. Cho Idle chạy tiếp, biểu thức work() vẫn được gọi. | T-114. Giành quyền bắt đầu một lần. 503 phải bảo đảm số lần ghi bằng 0. Nếu đã nhận việc thì trạng thái quá hạn là chưa rõ. |
| 🔴 AUD-DATA-017 | [voice.py](../../launcher/voice.py) dòng 647–668. Đặt sẵn `.xmcp-a.mp4`, xuất `a.mp4`. Đích được tạo nhưng tệp riêng đã mất. | T-115. Chỉ ghi vào vùng tạm do chính lượt đó tạo. |
| 🔴 AUD-DATA-018 | [StudioViewModel.cs](../../desktop/XEnterprise/ViewModels/StudioViewModel.cs) dòng 316 và 754–782. Chỉ tạo `.xmcp-a.mp3`, đọc bài tên a, hủy khi worker còn chờ. DiscardAsync gọi xóa theo tên suy ra. | T-115. Kiểm ngay cả khi chưa hề chép. Nếu đích chính đã tồn tại, phải thử riêng nhánh chọn tên khác. |
| 🔴 AUD-DATA-019 | [voice.py](../../launcher/voice.py) dòng 633–660. Trong lúc chép, tạo mới `a.mp3` bằng chế độ độc quyền. Lượt xuất thành công, nội dung người dùng bị thay. | T-116. Từ chối thay tệp mới xuất hiện trong lúc ghi. |
| 🟠 AUD-DATA-020 | Cùng hàm, dòng 659–664. Xuất lần đầu, thay nội dung, gây PermissionError chỉ khi đổi tên phim ở lần hai. Phim cũ còn, phụ đề và hồ sơ đã đổi. | T-116. Thử phục hồi cả bộ và thử lại sau khi hết lỗi. |
| 🔴 AUD-DATA-021 | [ProjectBook.cs](../../desktop/XEnterprise/Launch/ProjectBook.cs) dòng 138–142. A nhập dự án, B đổi lệnh rồi lưu, A hoàn tác. Nhánh thêm xóa theo id, nhánh đổi chép lại toàn bộ giá trị cũ. | T-117. Phải giữ thay đổi của B và từ chối hoàn tác cả lô có xung đột. |
| 🟠 AUD-DATA-022 | Cùng tệp, dòng 228–233 và 290–306. Đặt version bằng 1 và projects là object. Đổi KeepOpen rồi lưu. Projects thay object bằng mảng trống trước khi ghi. | T-117. Báo tệp sai kiểu, giữ nguyên từng byte, kiểm trường vắng riêng. |
| 🟠 AUD-XFEAT-013 | [cad_write.py](../../src/xmcp/cad_write.py) dòng 327–328. Một agent có hai dòng đang chờ cùng job-9 ở AutoCAD và Revit. Đối soát Revit khiến dòng AutoCAD cũng nhận thành công. | T-118. Giới hạn theo ứng dụng và giữ tính lặp an toàn. |

### Xử lý và đối chiếu phát hành

[Đợt bảo toàn dữ liệu](../autopilot/PLAN-harden-integrity.md) giao từng lỗi cho một PR và bộ kiểm tương ứng. T-119 kiểm lại sau gộp. [Kế hoạch tổng hợp](../plans/2026-12-28-ke-hoach-thuc-hien.md) ghi việc có thể tiếp tục khi thiếu host và lịch rà bảy khoản nợ đã có chủ trong sổ, bốn khoản hạn 15/01 và ba khoản hạn 24/01/2027.

Trên máy dựng, `sha256sum --check` cho cả hai tệp và `unzip -t` cho ZIP đều đạt. Mã dưới đây khớp ghi chú dựng từ `a4e6a01`. Từ đó đến `1a59cb0` chỉ đổi tài liệu. Bản ghi kiểm phát hành trước đó có `promotion.state=approved`, `distributed=not_configured` và danh sách artifacts rỗng. Phép so cục bộ chưa chứng minh tệp đã phát hành hoặc được ký số.

| Tệp đang giữ tại máy | SHA-256 ngày 28/12/2026 |
|---|---|
| XMCP-Setup-0.6.0.exe | `12b8b2eccd7478677163fe89c09507939e7eb0185ddc41527305dd07b9b60ece` |
| XmcpBridge-0.6.0.zip | `84bf4b02d768fbea770021edfaabe6e46d658f1db815d3a7b8a2f3ee1565c1ed` |

Các mục dưới đây là biên bản trước đợt tiếp quản. Tệp thử và số liệu của từng mốc chỉ áp dụng cho đúng phiên bản ghi tại đó.

Đợt đầu trên nhánh `feat/chat-providers` tại `dc13ad1`, trên nền `d6905f6`. Xem [sổ audit](AUDIT-STATUS.md) để biết trạng thái từng phát hiện.

## Kiểm tra trước phát hành sau PR #165

PR #165 đã gộp vào `2c53838`. Git xác nhận cây mã trùng `497e343`. Trên `2c53838`, `loop verify --all` đạt hai Gate và 58 lệnh Blueprint. Bộ cài cùng ZIP qua kiểm mã băm, phiên bản, nội dung gói add-in, mã nguồn nhúng và tệp ghi nhận. Hai tệp dựng lúc đó chưa chứa D-054 và không dùng để phát hành.

### Phạm vi và bằng chứng

- Đã rà phần thay đổi từ `807ccf1`, gồm ứng dụng desktop, Python, add-in, khung, CI, bộ cài, phụ thuộc và tài liệu. Dùng `audit plan --status docs/ops/AUDIT-STATUS.md` để đối chiếu thêm các mốc `1dc6086` và `d6905f6`. Phần khung chỉ rà tích hợp và các bản vá riêng. Không kiểm từng dòng mã của bên thứ ba.
- Đã kiểm lại bốn bằng chứng Blueprint đã thay đổi. RUNBOOK có chẩn đoán, mã 0/1/2 và đường lùi (BASE-DOC-004, PRF-CLI-001). Các bài auth kiểm lỗi bị từ chối (BASE-ERR-010). LICENSE và pyproject.toml đều ghi MIT (BASE-REPO-004). Trên Windows, `python -m unittest tests.test_auth tests.test_cli tests.test_release tests.test_security_policy tests.test_supply_chain tests.test_sync_xtyping tests.test_docs` đạt 110 bài và `python scripts/check_links.py internal` đạt.
- Đã so SHA-256 của 112 blob công cụ với manifest. 42 tệp đúng nguyên dạng, 68 tệp chỉ khác CRLF ở bản làm việc, 2 tệp có thay đổi thật (`xt.py` và `xt_blueprint_pair.py`, FB-001 và FB-010). Kiểm ComposeLock, đồng bộ X-Typing và cấu hình workflow đạt 21 bài trên cả WSL và Windows. Cấu hình 9 workflow qua `ci-check`. Chưa chứng minh lượt đồng bộ theo lịch trên GitHub.
- Hai cảnh báo Dependabot cùng chỉ tới GHSA-rr9w-vmjp-9cg9 trong Pillow. Không tìm thấy lời gọi ImageMath trong mã ứng dụng. Giữ thời hạn đã duyệt tại security-exceptions.json, kiểm lại trước ngày 22/01/2027.

### D-054 và cách tái hiện

| Trường hợp | Trước sửa | Kết quả sau sửa |
|---|---|---|
| Hai cửa sổ bắt đầu đọc cùng tám từ đầu hoặc dựng cùng bài | Hai lượt chọn một đường dẫn. Mô phỏng với tệp tạm trên Windows cho thấy kết quả đầu bị ghi đè. | Giữ tên trong suốt tác vụ và dọn khi hủy. Lượt sau chọn hậu tố (2). |
| Hai người sửa cùng bài tại hai cửa sổ rồi lưu lần lượt | Lượt hai làm mất cảnh đã sửa ở lượt đầu, kể cả khi mở lại bản nháp. | Kiểm phiên bản dưới khóa, giữ bản đã lưu và cho lưu bản sao riêng khi có xung đột. |
| Khởi chạy tiến trình con với biến khóa giả và WSLENV | Tiến trình con nhận được các biến này. | Giới hạn biến được truyền. Bài thử đạt trên Linux và Windows. Windows gọi được Bloodshot 0.1.1 qua WSL. |
| Cài thủ công khi chính sách máy chặn script | Lệnh PowerShell dừng trước khi cài. | README nêu điều kiện chạy và đường cài thay thế. Đã đối chiếu phiên bản gói với XML. |

Trên nhánh sửa, hai lớp LessonTests và StudioTests đạt 123 bài, bỏ qua hai bài cần giọng thật. Chạy riêng 36 bài Bloodshot, tài liệu và phát hành đều đạt. Lượt đối chiếu độc lập đã chạy lại ba ca hồi quy desktop và bài kiểm môi trường con. Kiểm thử giao diện dùng hai view model cùng tiến trình. Chưa chạy hai cửa sổ dựng phim thật cùng lúc, cài đè trên máy có dữ liệu thật hoặc thử thêm AutoCAD ngoài phạm vi đã ghi.

Đã kiểm lại phần sửa tại f8b37c5 (PR #166).

### Cài thử bản ứng viên f8b37c5

Ngày 28/12/2026, cả 10 kiểm tra CI đạt trên [PR #166](https://github.com/www-donghanhcungban-org/X-Enterprise/pull/166). Lệnh dựng bộ cài và kiểm gói trả 0. Cài vào thư mục mới với `/SKIPSYSTEM=1 /NOICONS` trên Windows, đối chiếu SHA-256 của 1.805 tệp đã cài với thư mục đóng gói. Tất cả khớp. Python nhúng chạy `-B -m xmcp --version` trả `0.6.0` tại `f8b37c52b0cf5082b2f0402c92c94d8c29580112`. Lượt này không đăng ký tác vụ, không cài add-in vào AutoCAD và không ghi đè bản của người dùng.

| Tệp thử nghiệm | SHA-256 |
|---|---|
| XMCP-Setup-0.6.0.exe | `ef2d74bcc7075ae9130ea795ef5c918b051e906718d15ec1a29c6c6f5c94c452` |
| XmcpBridge-0.6.0.zip | `735519a212b1a35ec6625c8b06001a46bfff7c655112bc5fdcbcb2a948f26765` |

PR #166 đã gộp tại `a4e6a01`. Lệnh `git diff --exit-code f8b37c5 a4e6a01` trả 0. Các mã băm trên chỉ dùng đối chiếu bản thử. Xem hồ sơ ký của v0.6.0 để nhận diện đúng bộ cài phát hành.

## Kết quả Windows sau sửa D-053

Lượt `20261228-073700Z` tại `922d68a` có thay đổi chưa commit. Nhật ký nằm trong `.build/checks-060/20261228-073700Z/` trên máy dựng. Bộ cài cũ chưa chứa các thay đổi này.

| Nhật ký | Kết quả |
|---|---|
| `release-docs.err`, `inputs.err`, `addin.log` | 29 bài phát hành và tài liệu, 23 bài đầu vào và 257 bài add-in đạt |
| `desktop.log` | 1.079 bài đạt, 22 bỏ qua. ProviderTests đạt 31 bài, ChatTests đạt 67 bài |
| `gate.err`, `gate.log` | Gate trả 0. Hub 676 bài, launcher 167 bài, Office 21 bài. Coverage 99% |
| `release-check.log` | Blueprint đạt cả 58 lệnh, còn 10 mục cần rà bằng chứng. NO-GO do sổ audit tại thời điểm chạy, vòng bị chặn, cây chưa commit và 179 tệp cần rà |

Đã cập nhật ba dòng trong sổ theo kết quả trên. Các mốc rà tích lũy giữ nguyên. Sau khi tích hợp, cần kiểm tra lại đúng commit trên nhánh chính, đối chiếu gói mới và hoàn tất mục 5 cho 0.6.0.

## Lượt Linux trước khi kiểm trên Windows

**NO-GO** theo `python3 .xtemplates/scripts/xt.py release-check --json` (exit 1). Máy đã đọc được worktree và báo vòng đang bị chặn ở PR #165. Có 57 lệnh kiểm không đạt trong môi trường bị giới hạn Windows và GitHub, hai mục cam mở, cây chưa commit và 181 tệp trong phần nợ rà soát tính cả bản sửa. Chưa có chữ ký cho 0.6.0. Bộ cài từ 922d68a chưa chứa bản sửa D-053.

Trên Linux, Ruff kiểm định dạng và lint 135 tệp, mypy kiểm 90 tệp, tất cả trả 0. Lượt chạy mở rộng 116 bài đạt, bao gồm 38 bài nêu dưới đây.

```sh
python -m unittest tests.test_sync_xtyping tests.test_baseline tests.test_auth tests.test_release tests.test_docs tests.test_supply_chain tests.test_cli_store.CliStoreTest.test_packaged_launcher_failure_and_missing_app tests.test_cli_store.CliStoreTest.test_launcher_open tests.test_cli_store.CliStoreTest.test_launcher_sync launcher.test_inputs
```

Chưa đủ điều kiện phát hành. Còn hai mục cam và một mục xanh mới. Giữ mốc kiểm trên nhánh chính cho đến khi xử lý xong PR #165 và rà phần còn lại của khung 3.51.0. Đã đối chiếu mã ứng dụng, add-in, hub, launcher, tài liệu, đồng bộ X-Typing và quy trình CI. Chưa xác nhận toàn bộ thay đổi trong 179 tệp mà cổng phát hành yêu cầu rà.

- **AUD-CODE-017**. Khi tạo lại câu trả lời, trả JSON có nội dung `partial` và `finish_reason` bằng `error`. Hai lượt rà độc lập xác nhận đường đi qua `ChatViewModel.RegenerateAsync` xóa bản cũ vì không có cảnh báo. Bản sửa giữ cảnh báo chung và không hiện dữ liệu trạng thái từ máy chủ. Cần chạy `Partial_regeneration_can_be_undone` với JSON và SSE có hoặc thiếu dấu kết thúc.
- **AUD-DOC-003 và AUD-DOC-004**. Hai lượt rà độc lập đối chiếu hướng dẫn với VERSION và tên tệp trong thư mục đóng gói. Bài kiểm mới tái hiện sai phiên bản trước khi sửa. Sau sửa, `python -m unittest tests.test_release tests.test_docs launcher.test_inputs` đạt 38 bài trên Linux, exit 0. Cần dựng lại và kiểm cả tệp ghi nguồn bên cạnh X-Enterprise.exe.
- **BASE-SEC-001**. WSL chỉ tìm thấy `dotnet.exe` trên PATH. Lệnh kiểm nay gọi đích danh tệp này cùng Python Windows, giữ nguyên cả hai bộ kiểm. Các lượt riêng trước sửa đạt 23 bài Python và 257 bài .NET. Phiên WSL bị giới hạn socket chưa chạy được tệp Windows. Lượt Linux dừng khi đóng vòng lặp asyncio sau bài kiểm đầu vào, chưa có kết quả toàn bộ.

## Phạm vi và quyết định

Rà luồng API và DPAPI, cách mở từng mô-đun, X-Typing, lối tắt, bộ cài và CI. Ba lượt đọc độc lập đã đối chiếu chéo đường đi của dữ liệu, nhánh trả về sớm và trường hợp phản hồi hỏng. Kiểm thử Python dùng nguồn giả. Chưa xác nhận hành vi Windows hoặc gọi dịch vụ AI thật.

`xt.py audit plan` nhận 631 tệp ở mốc đầu phiên. Rà thêm giao diện Avalonia và dữ liệu trên đĩa vì máy dò bỏ qua hai nhóm này. Đối chiếu lại các mục blueprint trỏ tới RUNBOOK, kiểm thử xác thực và giấy phép MIT. Blueprint có 68 MUST đạt, 2 miễn, 0 mở. Mười mục đạt chưa có lệnh kiểm. Giữ mốc rà cũ cho các nhóm chưa đủ bằng chứng.

[D-051 và D-052](../autopilot/DECISIONS.md) ưu tiên cô lập bộ gõ, khôi phục bản ghim, bảo toàn câu trả lời và giảm việc khi mở mô-đun. Workflow cũ đòi quyền ghi trái với [quy định của kho](../../SECURITY.md). Bản sửa chỉ đồng bộ vào thư mục CI, lưu bản vá trước khi chạy mã vừa lấy và kiểm thử Windows. Việc đưa bản vá vào PR và phát hành vẫn tách riêng.

## Cách tái hiện và bản sửa

| ID | Tình huống trước khi sửa | Cách kiểm lại |
|---|---|---|
| AUD-SEC-010 | Đặt giá trị giả cho biến token từng client và hai bridge, tạo `TypingApp.StartInfo`. Bộ lọc cũ bỏ sót cả ba. Chưa có bằng chứng token thật bị đọc. | `ModuleTests.External_typing_receives_only_windows_environment` kiểm danh sách biến được truyền. |
| AUD-DATA-013 | Đổi Telex.cs trong lúc tải tệp cuối hoặc giả lập lỗi khi thay tệp thứ hai và SOURCE.json. | Kiểm lại đích trước khi thay, hoàn tác ngược thứ tự và giữ bản sao nếu phục hồi bị chặn. |
| AUD-SEC-011 | Dùng clone có origin khác, HEAD lệch nhánh mặc định hoặc tệp làm việc khác blob. | Ba trường hợp phải dừng. Clone hợp lệ lấy 13 blob cùng commit. Kiểm tra clone cục bộ không chứng minh độ mới trên GitHub. |
| AUD-CI-008 | Chạy hai bài `test_least_privilege_workflows_and_processes` và `test_every_suppression_has_a_reason`. Cả hai đều đỏ. | Cả hai đạt sau khi bỏ quyền ghi và giải thích hai chỗ gọi CLI trên PATH. |
| AUD-CODE-015 | Trả một đoạn hợp lệ rồi JSON hỏng và `[DONE]`, hoặc kết thúc bằng `content_filter` sau khi đã có chữ. Tạo lại câu có thể làm mất lựa chọn hoàn tác. | `ProviderTests` kiểm cảnh báo, khôi phục câu cũ và giới hạn 16 MiB kể cả khi chưa biết kích thước. Thanh bên hiển thị cấu hình API, chấm kết nối chỉ dành cho LM Studio. |
| AUD-XFEAT-011 | Chọn Luôn dùng tích hợp, báo X-Typing hệ thống đang chạy, bấm chạy riêng lần nữa. | `ModuleTests` kiểm chuyển sang Tự động, nhường bộ gõ và giữ nguyên lựa chọn Tắt. |
| AUD-PERF-004 | Mở riêng Tệp, Studio hoặc X-Launch vẫn hỏi danh sách model. Nạp N tin dẫn tới N(N+1)/2 lượt gán cờ tin cuối. | Đếm truy vấn trong `ModuleTests`, kiểm tin cuối với 400 tin, sửa và hoàn tác trong `ProviderTests`. Từ mã nguồn, khi nạp 400 tin số lần gán cờ giảm từ 80.200 xuống 1. Chưa đo thời gian thực tế. |

## Kiểm tra bổ sung sau đợt sửa

- Khi GitHub trả về cùng commit hoặc nội dung không đổi, công cụ vẫn kiểm tra lại bản ghim và các tệp ở đích. Hai ca sửa Telex.cs trong khi truy vấn và một ca còn thư mục giao dịch đều thất bại trước bản sửa, sau đó đạt.
- Bộ cài kiểm bản ghim trước khi dọn bản dựng cũ, ngay trước và sau khi biên dịch desktop. Trên bản sao tạm, hàm kiểm nhận lõi nguyên vẹn và từ chối cả giao dịch chưa xong lẫn tệp đã sửa.
- Nếu cấu hình thay đổi trong lúc tải danh sách model, kết quả cũ không được kích hoạt. Bộ đọc SSE ghép các dòng dữ liệu thuộc cùng sự kiện. Đã thêm kiểm thử cho cả hai, chưa chạy được C#.

## Bằng chứng và giới hạn

- Python 3.15.2 trên Linux dùng môi trường tạm, các gói dev từ cache đã đối chiếu mã băm, setuptools 84.2.1 lấy từ môi trường dự án. `pip check`, Ruff định dạng và lint 135 tệp, mypy 90 tệp, compileall đều trả 0.
- `python -m unittest tests.test_sync_xtyping tests.test_baseline tests.test_auth tests.test_release tests.test_docs tests.test_supply_chain tests.test_cli_store.CliStoreTest.test_packaged_launcher_failure_and_missing_app tests.test_cli_store.CliStoreTest.test_launcher_open tests.test_cli_store.CliStoreTest.test_launcher_sync` đạt 106 bài, gồm 15 bài đồng bộ. `python scripts/sync_xtyping.py --check` xác nhận 13 tệp khớp bản ghim `a454faf`.
- Trong lần kiểm trước, `python -m unittest discover -s launcher` đạt 161 bài, bỏ qua 4. `python -m unittest discover -s office` đạt 21 bài. `python -m launcher.bench_routes` trả 0. Hai lượt kiểm tra có tổng cộng 288 bài đạt và 4 bài bỏ qua.
- `xt.py ci-check` đạt 9 workflow. YAML, Bash, ShellCheck và 21 tệp AXAML hoặc csproj qua kiểm tra cú pháp. Nhật ký Gitleaks cùng phiên ghi nhận 411 commit đã quét. Quét thêm diff mã và tệp mới liên quan không có cảnh báo.
- `gate-fast` trả 1 khi gọi Python Windows từ WSL. `python scripts/test_desktop.py` trả 1 vì thiếu SDK .NET 10 trên PATH Linux. Lượt coverage toàn kho gặp nhiều lỗi tạo socket của máy chủ giả và đã dừng với mã 130 khi không còn tiến triển. Chưa có số coverage hợp lệ. Xem [lỗi môi trường](../../TRAPS.md).
- Cần chạy lại cổng dự án, kiểm thử desktop trên Windows gồm DPAPI, mở riêng từng mô-đun và kiểm thử bản vá từ GitHub Actions. Chưa đổi quyền, kích hoạt lịch trên GitHub hay dùng khóa thật.

## Kiểm tra lại trên Windows ngày 28/12

Chạy `.venv/bin/python scripts/test_desktop.py` từ WSL với Python Windows. Build không có lỗi hay cảnh báo. Bộ desktop đạt 1.072 bài, bỏ qua 22 bài, gồm RealWindowTests trong nhóm bỏ qua. ModuleTests đạt 9 bài, ProviderTests đạt 24 bài gồm lưu khóa thử bằng DPAPI. Chưa thử thủ công từng cửa sổ hoặc chạy lịch đồng bộ từ GitHub.
