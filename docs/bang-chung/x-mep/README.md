# X-MEP · Đối chiếu trước nghiệm thu

## T-128 · Bridge riêng, Revit 2024.3, ngày 31/12/2026

Gói thử 0.7.0 theo [D-071](../../adr/0010-x-mep-revit-bridge.md). Kiểm 7 chữ ký Authenticode sau khi sao chép, cả 7 Valid. Hai manifest nạp Professional và Publish cùng thư mục. SHA-256 của Single là `57BBD883B9CDBA3CAC6BF57ADCEE83B01FE6F3D4088DCAE9BDB0C84EB7AE148D`, Route là `375E00E496D2E87A0F22980440D319AE696C8D81150B71328E883E342DE815BB`.

T128-Signed là bản sao Snowdon Towers HVAC. Ban đầu xmep:open_ducts rỗng. cad_preview từ chối ống 1365662, không cấp mã. Tại L2 tạo ống tròn bằng Create Similar từ 1447768. MCP đọc lại ống 1542928 dài 7.162,8 mm. Xem trước XMEP_ExtendDuct dự kiến thêm 2 đoạn 300 mm. Kiểm riêng quyền, mã đã sử dụng qua `python -m unittest tests.test_cad_write tests.test_xmep_revit` và ràng buộc phần tử, thời hạn qua `python addin/XMep/build_revit.py --core`.

## T-128 · Publish trên Revit 2024.3

Ngày 31/12/2026, Windows, gói thử của #209 (`6224397`, nhập vào `65dabd1`). Dùng bản sao Snowdon Towers Sample HVAC của Autodesk. Mã SHA-256 của RVT gốc và bản thử sau khi đóng đều là `585385991b1f8a168881c4bc36546bc90e7bfb427c263d801fe367fa2ebb0fa8`.

1. Sao lưu hai manifest, tạm trỏ tới DLL trong stage. Mở T128-HVAC.rvt. Revit báo 0 lỗi, 67 cảnh báo và hộp thoại riêng báo 6 tham chiếu chưa đọc được. Tiếp tục với liên kết còn thiếu để thử xuất. Không dùng kết quả kiểm nội dung bộ môn.
2. Mở **X-MEP → Phát hành bản vẽ** từ M000. Đọc được 17 sheet. Khi chưa phân nhóm, nút xuất bị khóa. Gán M000 và M001 vào khối A, tầng 01, hệ HVAC. Giữ ngày và Rev cũ, A3, nét đen. M000 chưa xác định được Rev, M001 báo Rev 1 khác giá trị chung 01. X-MEP báo 7 liên kết thiếu trên toàn dự án.
3. Chọn PDF và DWG mặc định. Kiểm trước xuất chặn vì mẫu tách Xref và thiếu bảng Layer. Thư mục đích vẫn trống. **Đạt ca chặn, chưa đạt ca xuất DWG.**
4. Bỏ DWG, chọn **Xuất và giữ khung cũ**. Ứng dụng báo 2 sheet, 2 tệp trong 8,30 giây. Từng PDF có một đối tượng Page, MediaBox rộng 1190,552 và cao 841,89 điểm, tương ứng 420 × 297 mm. Hai bộ riêng nên chưa xác nhận thứ tự trong một PDF nhiều trang.
5. Đóng Revit, khôi phục XMEP.addin và XMEP.Publish.addin. Kiểm cả hai trùng từng byte với bản sao lưu. Không đưa mô hình, tệp xuất hoặc cấu hình máy vào Git.

| PDF | SHA-256 |
|---|---|
| M000 - HVAC TẦNG 1.pdf | `36d6bc4eb3f4807ecd8065b61b6a51b32f7d0d79f918b50d5a3624fe9ffd52a3` |
| M001 - HVAC TẦNG 1.pdf | `58489657e52a0bffefdb893521bb11d56c0ad878b49fe9fb55938d1405027dbc` |

Lượt tiếp cần mô hình đủ liên kết, hai sheet có Rev xác định và mẫu DWG có bảng Layer, gộp các view trong từng sheet. Mở lại DWG để kiểm. Thử thêm dựng tuyến, giá đỡ, Undo, hủy và ghi đồng thời. Giữ T-128 mở theo bảng phiên bản bên dưới.

## T-128 · Cài cô lập và xuất hai lần trên AutoCAD 2026

Windows, 30/12/2026. Nền `eb150a2` cộng thay đổi kiểm family trong `scripts/build-installer.py` ở PR này. Dùng bản thử nội bộ 0.7.0. T-128 còn mở.

1. Chạy `.venv/Scripts/python.exe scripts/build-installer.py --preview --revit` với thư mục đầu ra mới. Nếu còn EXE tương thích khác nội dung, bộ dựng dừng. Giữ riêng thư mục cũ trước khi dựng lại. Kiểm 2 manifest, 8 DLL, script CAD, thông báo bản quyền và 25 family theo đường dẫn và nội dung nguồn. Trước sửa, bỏ một family vẫn tạo được tham số biên dịch. Sau sửa, gói thiếu, sai một byte hoặc thừa RFA đều bị từ chối. Chạy `.venv/Scripts/python.exe -m unittest tests.test_xmep tests.test_release` đạt 25/25.
2. Tạo DWG mẫu từ bản sao acadiso.dwt có một LINE trên layer 0, từ (0,0) tới (1000,0) mm. Lấy mã băm sau khi lưu. Trong AutoCAD Core Console 2026, dùng NETLOAD nạp DLL ở bảng dưới. Chạy XE_XUATKL hai lần, mỗi lần Enter chọn tất cả, thoát bỏ thay đổi. Hai tệp cùng giây 23:50:38, tệp sau thêm `_2`. Cả hai có Block, ChieuDai, DienTich, Dim và Chu. Trình đọc `tools/xmep.py` với hai đơn vị mm trả đúng một dòng 1 m tại dòng 2 của ChieuDai. DWG giữ nguyên.
3. Đối chiếu hai EXE với nhau và với tệp SHA-256 đi kèm. Cả 6 tệp trong ZIP trùng từng byte với bundle trong stage. Trong thư mục thử riêng, đặt DWG và hai XLSX trong thư mục con data. Chạy X-Enterprise-Setup rồi XMCP-Setup cùng bản với `/SKIPSYSTEM=1 /SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR=<thư mục thử>`. Cả hai trả 0. Sau mỗi lượt, ba tệp mẫu giữ nguyên, desktop, launcher, Python và chay_hub.pyw khớp stage. Chế độ này bỏ qua đăng ký add-in.

| Tệp thử | SHA-256 |
|---|---|
| Hai EXE 0.7.0 | `a5ce0ed1aded4c0bacad41525da8b8cb685152604b9b5d8560c4bde1776aaa26` |
| X-Enterprise-Bridge-0.7.0.zip | `a65bcdd182648b45c29d874ef22735b51c5b93b3c1833838378ed8e5a35c7f44` |
| XEnterprise.Mep.AutoCAD.dll | `fbab8f340f3bf6232a13bfce960ab6ef0a7e99a670e1798fc465843b5a071b3f` |
| DWG | `f9345bf5b87b2e85d08c20411637fad2375c30ae9e7cc6224c4ff4f4b5bb83a5` |
| Mỗi XLSX | `32fa137750b69592fc98241f812bde03cd4b2726b3225ee1bf868279451572d6` |

## T-125 · Tổng số đo Excel

Trên `36e43dc`, trình đọc nhận hai báo cáo sai. Một dòng 1 m ghi tổng 1,001 m và một bảng chỉ có góc 30° ghi tổng DIM thẳng 0,0004 m. Sau sửa, cả hai bị từ chối. Tổng đúng lần lượt là 1 m và 0 m. Hai dòng 0,333 m được phép có tổng 0,667 m do làm tròn độc lập, nhưng 0,668 m bị từ chối.

Chạy `.venv/Scripts/python.exe -m unittest discover -s tools -p test_xmep.py` trên Windows đạt 9/9 bài. Chạy thêm với mẫu `test_mep*.py` đạt 35/35. Các bài dùng XLSX tạo trong thư mục tạm. T-128 vẫn cần thử trên ứng dụng thật.

## T-128 · Dựng thử với API Revit 2024

Ngày 30/12/2026 trên Windows, cây Git `addin/XMep` tại `36e43dc` có mã `3de7f030e97f45f003b414bf00a1002e44f02d27`. Chạy lệnh sau với thư mục đầu ra mới, ngoài thư mục Addins của người dùng.

```powershell
.venv/Scripts/python.exe addin/XMep/build_revit.py --api "C:/Program Files/Autodesk/Revit 2024" --output .build/revit-check
```

Lệnh trả mã 0. Đếm được 2 manifest, 8 DLL và 25 family. SHA-256 của `XMEP.Pro.Main.dll` trong lần thử là `1BA6FF96B905DAF26D9489DAC5B4842333AD7F41DDB4CA6B70B6057C764478B1`. Bộ kiểm đi kèm đạt 146 lựa chọn tuyến, từ chối 255 đầu vào sai và đạt ca hủy, phục hồi, thử lại Publish trên tệp giả. Chưa nạp add-in trong Revit, thao tác trên RVT hay xuất bản vẽ thật.

## Khổ và nét in · D-068

Trong **Phát hành bản vẽ**, chọn **Khổ in** cho cả PDF và DWG. A3 (420 × 297 mm) và **Nét đen** là mặc định. Các khổ A0, A1, A2, A3, A4 đều căn giữa và vừa trang. Tỷ lệ trên nhãn viewport có thể khác tỷ lệ đo trên giấy. Khi cần đo, chọn **Theo mẫu**, kiểm khổ khung, in 100% và đo một đoạn chuẩn theo hai phương. Chế độ này giữ thông số mẫu, kể cả khổ Letter nếu DWG gốc đặt Letter.

| Lựa chọn | PDF Revit | DWG AutoCAD |
|---|---|---|
| Nét đen | BlackLine, ưu tiên vector, ảnh ở mức Presentation | Dùng monochrome.ctb cho màu ACI. TrueColor và ảnh có thể vẫn có màu. Kiểm tra CTB trên máy in. |
| Giữ màu | Color | In màu đối tượng, không áp bảng kiểu in. |
| Theo mẫu | Giữ mẫu PDF | Giữ thiết lập Layout. Không áp chế độ nét của X-MEP. |

Trên bản DWG theo khổ chọn, chương trình giữ thuộc tính Layer, bật độ dày nét, không thu phóng độ dày theo hình và đặt cửa sổ in quanh nội dung Layout. Giữ Layout trống. Chỉ gộp khi khung nguồn đáp ứng kiểm tra khổ và hình học của bộ gộp. Nếu không đạt, xuất riêng từng Sheet. Xem thử cả vùng ngoài khung vì chữ và hình thừa có thể làm nhỏ phần hữu ích.

**Kiểm nét tại khổ giao.** Tham khảo [ISO 5457](https://www.iso.org/standard/29017.html) về khổ bản vẽ và [ISO 128-2:2022](https://www.iso.org/standard/83355.html) về quy ước nét, tra ngày 30/12/2026. Với bản MEP A3, có thể thử nhóm 0,18 / 0,35 / 0,70 mm cho nét mảnh, đậm và rất đậm. Chọn nhóm theo mật độ và quy định dự án. So chữ, kích thước, nét khuất, trục, đường ống, ký hiệu, nền kiến trúc và viền khung ở 100%. Nếu chi tiết dính nét, tăng khổ hoặc chia view và kiểm lại. Không gán đồng loạt độ dày cho toàn bộ Layer.

**Kiểm thử trên máy.** Chạy `dotnet test addin/tests/XmcpPure.Tests --filter PrintSpecTests` và dựng gói vào thư mục mới bằng `python addin/XMep/build_revit.py --output build/QA068/release/2024`. Mở lại bản DWG, kiểm bản ghi PRINT trong Pack76.log rồi in thử Layout có nội dung. Lượt thử AutoCAD Core Console 2026 trên M000 và M001 xuất mỗi tệp một trang A3, MediaBox 1191 × 842 pt. Cần duyệt riêng độ rõ của vùng dày nét và chữ HVAC ngoài khung M000.

## Quy trình phát hành PDF và DWG · D-067

1. **Chốt đầu vào.** Dùng bản sao RVT, ghi phiên bản Revit, tên mẫu xuất, mã dự án, danh sách Sheet theo thứ tự, Rev từng Sheet và liên kết chưa nạp. Đối chiếu danh sách với hồ sơ được duyệt. Nếu chưa có bảng Layer của dự án, dùng mẫu AIA để thử và giữ trạng thái chờ duyệt.
2. **Chốt quy cách.** Lưu mẫu DWG có bảng Layer và gộp View trong từng Sheet. Đối chiếu tên Layer của ống, gió, điện, PCCC, giá đỡ, chữ và khung với bảng dự án. Kiểm màu, nét, độ dày, lớp không in và các ngoại lệ ByLayer trên bản in thử. Giữ nguyên override có chủ đích, tránh đổi hàng loạt hoặc purge trên bản gốc.
3. **Kiểm tra trước.** Chọn khổ, tỷ lệ, nhóm, mẫu PDF và thư mục đích mới. So tên tệp dự kiến, số trang, Rev và ngày. Xem thử một Sheet đại diện mỗi khổ. Nếu chỉ xuất kiểm tra, giữ khung cũ. Hoãn phát hành chính thức khi chưa giải quyết cảnh báo liên kết hoặc Rev.
4. **Xuất và kiểm lại.** Gộp Layout khi các Layer chung thống nhất màu, độ dày, tên kiểu nét, trạng thái tắt, đóng băng và in. Nếu khác, sửa mẫu nguồn và xuất lại hoặc tách DWG. Không mặc định lấy nét Sheet đầu. Khi đóng gói, đối chiếu bảng Layer trước và sau, Xref, ảnh, vị trí logo và Layout. Bản không có ảnh được sao chép nguyên byte. Bản dùng lại phải khớp mã băm.
5. **Nghiệm thu độc lập.** Mở lại DWG trong AutoCAD, kiểm tọa độ mốc, đơn vị, viewport, Layout trống, chữ và hình bị cắt. Đối chiếu PDF theo thứ tự, khổ, tỷ lệ, Rev và độ đậm nét với bản duyệt. Ghi dung lượng, thời gian và kết quả trước khi chấp nhận tối ưu. Không dùng riêng số Layer để kết luận bản vẽ đúng.
6. **Bàn giao và khôi phục.** Lưu bảng kê đường dẫn tương đối, SHA-256, mẫu xuất, cảnh báo đã xử lý và người duyệt cùng bộ phát hành. Giữ bộ trước để đối chiếu. Khi lỗi, dừng giao cả bộ, xem Log.txt và Pack76.log trong thư mục QA của lượt xuất, kiểm mã băm bộ cũ rồi thử lại trong thư mục mới.

### Đối chiếu ngày 30/12/2026

Ca chặn gộp trên bản sao M000 và M001 dùng AutoCAD 2026. Đổi màu ACI của Layer `G-ANNO-REFR` từ 1 sang 4 chỉ trên M001. Khi chạy `XMEPMERGE929`, Status.txt nêu đúng X-MEP-002, tên Layer và hai thuộc tính khác nhau. Không tạo Result.dwg.

Chạy `dotnet test addin/tests/XmcpPure.Tests` và `python addin/XMep/build_revit.py --output build/QA067/final/2024` (dùng thư mục trống mới khi chạy lại). Trên Windows, 295 bài đạt. AutoCAD Core Console 2026 chạy DLL vừa dựng trên bản sao đầu vào Snowdon Towers từ Revit 2024.3. M000 giữ 64 Layer và 11 tham chiếu ảnh chuyển thành block, M001 giữ 12 Layer và 5 tham chiếu. Một bản M001 không còn ảnh ngoài giữ nguyên từng byte. Cả ba không có Xref. Kết quả này chưa xác nhận in thực tế, gộp nhiều Layout hay cập nhật Rev trên dự án thật.

## Kiểm tra D-065

Ngày 30/12/2026 trên Windows, nhánh `fix/mep-safety` từ `eb588a7`. Lệnh kiểm lại trong [kế hoạch](../../autopilot/PLAN-harden-mep.md).

- T-129 · Ba bài mới trong `XlsxTests` thất bại trước sửa. Sau sửa đạt 265/265 bài. Thử riêng hai tiến trình Windows cùng ghi `Ống.xlsx`. Tiến trình chậm dừng ở bước dựng ô, tiến trình nhanh ghi xong trước. Khi tiếp tục, tiến trình chậm nhận `IOException`. ZIP còn đủ sáu mục, kiểm CRC đạt, sheet chứa dữ liệu của tiến trình nhanh.
- Dựng bản Release của `addin/XMep/AutoCAD` vào `.build/installer/with-launcher/stage/addin/XmcpBridge.bundle/Contents/2026` rồi chạy `addin/tests/AcadConsole/xmep.py --preview`. AutoCAD 2026 xuất đủ năm sheet. Trình đọc với đơn vị mm trả một đoạn dài 1 m ở dòng 2 của ChieuDai, layer 0. SHA-256 của báo cáo mẫu là `2bec294055732f3e06648bbddf545b1eb1b156ec55d208eaa08a191bf87ffe6d`.
- T-130 · Bốn bài `test_inflight_*` thất bại trước sửa. Sau sửa đạt 55/55 bài. Dùng MCP trong tiến trình với dữ liệu giả, thay quyền hoặc đổi token sau khi đọc. Cả `project_search` và `memory_recall` trả lỗi, không kèm ghi chú, nguồn hay tên tệp. Truy vấn trước khi thu hồi trả đúng ghi chú.

- Ngoại tuyến · Chặn sự kiện Python `socket.connect` ngoài 127.0.0.1 và ::1. Bài `test_memory_scope_and_prime` và hai bài trong `tests.test_xmep_catalog` đạt, không có yêu cầu kết nối ra ngoài. Giữ kết nối nội bộ để asyncio khởi động trên Windows.

Các phép thử này chưa kiểm mất kết nối giữa chừng, Revit 2024 hoặc nâng cấp và quay lui từng mốc.

Theo [D-063](../../adr/0009-x-mep.md) và [kế hoạch chung](../../autopilot/PLAN.md#x-mep). Chỉ thử trên dữ liệu mẫu và bản sao. Dùng môi trường phát triển của repo từ thư mục gốc.

## Đọc báo cáo AutoCAD

Đối chiếu đơn vị bản vẽ với `XE_CAIDAT` trước khi nhập. Ví dụ cho bản vẽ mm và cấu hình mm.

```powershell
.venv/Scripts/python.exe tools/xmep.py DEMO.xlsx --drawing-unit mm --configured-unit mm
```

| Lệnh xuất | Dữ liệu cần kiểm |
|---|---|
| `XE_XUATKL` | Block theo layer, chiều dài m, diện tích m², DIM và chữ. Tổng DIM chỉ cộng số đo thẳng. Tọa độ chữ giữ đơn vị bản vẽ. |
| `XE_KLNHAN` | Số đoạn và mét theo layer, kích thước. Đối chiếu cả tổng nhóm và tổng cuối. Ghi lại lựa chọn vẽ hai nét khi chạy lệnh. |
| `XE_KLVUNG` | Từng vùng và phần ngoài vùng. Trong ma trận này, ô số trống do lệnh xuất tương ứng 0. Kiểm tổng riêng theo đơn vị cái hoặc m. |

Đầu ra JSON giữ SHA-256 của tệp nguồn, tên sheet và số dòng. Lệnh yêu cầu hai đơn vị khai báo trùng nhau. Người rà vẫn phải xác minh thiết lập khi xuất. Các số đo đã quy đổi giữ nguyên. Dừng nếu có công thức, lỗi ô, tổng sai hay thiếu dữ liệu bắt buộc. `review_required=true` và `segment_matching=false` vì bảng gộp thiếu định danh từng đoạn. Đối soát từng đoạn theo [M1–M4](../mep-demo/README.md). Kiểm riêng cách đếm block lồng, Xref và vùng chồng lấn.

## Kiểm tự động

```powershell
.venv/Scripts/python.exe -m unittest tests.test_xmep tests.test_release_assets
.venv/Scripts/python.exe -m unittest discover -s tools -p "test*me*.py"
.venv/Scripts/python.exe -m unittest tests.test_xmep_catalog
.venv/Scripts/python.exe addin/XMep/build_revit.py --core
.venv/Scripts/python.exe scripts/build-installer.py --preview
.venv/Scripts/python.exe addin/tests/AcadConsole/xmep.py --preview
```

Tra danh mục khi AutoCAD đóng bằng `cad_catalog(app="autocad", search="xmep:KL", limit=10)`. So kết quả với tên lệnh đăng ký trong module AutoCAD. Kiểm riêng việc thu hồi quyền. Tra cứu chỉ trả mô tả. Việc ghi qua hub vẫn cần quyền, bản xem trước và phê duyệt cho đúng tài liệu.

## Mốc kiểm ngày 30/12/2026

- Nhánh `feat/x-mep` từ `e6fa888`, bản thử Windows trước commit. AutoCAD Core Console 2026 nạp DLL từ thư mục dựng thử. `XE_THONGTIN` trả số bản trong `VERSION`. `XE_XUATKL` xuất đủ năm sheet. Một LINE từ (0,0) đến (1000,0) cho 1 m ở `ChieuDai!D2`. Trình đọc trả một dòng trên layer 0, yêu cầu rà lại. SHA-256 XLSX là `f92d73285b082b0a7b4a61d99d2e9a422a54e5306f2cce290d3764a0de412e8d`.
- Hai EXE thử có cùng SHA-256 `b32b819ffdc5beedeee0dde95056e5eed03321569b42e9a8873220668699dc26`. ZIP có SHA-256 `f0999e086967f2e0ac875b68179440b4ae529c7bc13e4a7f724fd680f52c09ba`. Cả ba khớp tệp kiểm đi kèm. Sáu tệp trong ZIP khớp từng byte với thư mục dựng, gồm hai DLL và thông báo MIT. Bản thử nội bộ 0.7.0 chưa có Revit, tách khỏi ứng viên phát hành.
- Trên Windows đạt 19 bài về lộ trình, add-in, tra cứu MCP và đóng gói cùng 42 bài Excel và MEP. MCP tìm được đúng 72 lệnh mà không mở bridge. Phiên thử từ chối token cũ ngay sau khi đổi và nhận token mới. Hai dự án AutoCAD và Layout biên dịch không lỗi, không cảnh báo. Ba ca kiểm lõi Revit đạt. Máy thiếu Revit 2024 nên chưa nghiệm thu thao tác trên RVT, xuất PDF, DWG và Rev.

## Nghiệm thu từng phiên bản

| Bản đích | Thử nâng cấp từ và quay lui về | Phần kiểm tăng thêm |
|---|---|---|
| 0.8.0 | 0.7.0 | 72 lệnh AutoCAD và bundle |
| 0.9.0 | 0.8.0 | Revit, tài nguyên và ba dạng báo cáo Excel |
| 0.10.0 | 0.9.0 | PDF, DWG, Rev và bảo toàn bản cũ |
| 0.11.0 | 0.10.0 | Danh mục cục bộ, quyền và ngoại tuyến |
| 0.12.0 | 0.11.0 | Thử M1–M6 và bàn giao hồ sơ có thể khôi phục |

Các dòng này là kế hoạch. Chưa có bằng chứng phát hành cho các mốc trên.

## T-128 · Thử trên Revit 2024.3 ngày 31/12/2026

Gói check3 đã ký (7 DLL), mã nguồn d736e51 trùng cây 16b54c1 (#214). Bridge riêng X-MEP 0.7.0.0 nhận bản sao HVAC `T128-Signed.rvt` ở Cover Sheet qua `xmep:status`. Gọi `cad_preview` cho `XMEP_CheckDuct` với `ductId=1447768`, sau khi người dùng duyệt gọi `cad_commit` một lần trong cùng phiên.

- Dựng ống tạm dài 7.162,8 mm lệch ngang 1.500 mm, nối mỗi đầu 300 mm. Lệnh kiểm số ống tăng đúng 3 và hai đầu ống tạm đã nối.
- Đặt giá ngang lần đầu tạo 5 giá. Cả 5 có HT_Ong khớp ống tạm. Đặt lần hai giữ nguyên tập ID, tổng tăng vẫn là 5.
- Sau `TransactionGroup.RollBack`, ống tạm không còn, số ống và tập ID giá X-MEP trở về ban đầu. Bridge báo ảnh hưởng 0. SHA-256 của RVT trước và sau đều là `585385991B1F8A168881C4BC36546BC90E7BFB427C263D801FE367FA2EBB0FA8`.

Không lưu RVT. Kết quả chỉ áp dụng cho mẫu trên. Chưa kiểm Ctrl+Z sau giao dịch đã ghi, chiều dài ty tới kết cấu liên kết hoặc việc cập nhật giá khi đổi tuyến.

## T-128 · Dời tuyến và Undo thật ngày 31/12/2026

Revit 2024.3, mã lệnh 48d3efc, bản thử convert1, cùng RVT và SHA-256 như trên. Sau khi duyệt `XMEP_CheckUndo` cho ống mẫu 1447768, bridge dựng ba đoạn và đặt 5 giá. Dời ngang cả ba đoạn 300 mm, cập nhật 5 giá liên kết, kiểm vị trí rồi đặt lại. Không tăng số giá, giữ đúng ID và liên kết. Đây là phép dời có cập nhật trong lệnh thử. Chưa kiểm tự động bám khi người dùng sửa tuyến tự do hoặc khi đổi tiết diện.

Sau khi gộp giao dịch và gửi Undo một lần, `xmep:status` trả về “TransactionUndone đúng nhóm, tập ID ống và giá trở về ban đầu.” SHA-256 RVT không đổi. Ở lần đầu (undo1), journal ghi ID_BUTTON_UNDO nhưng mất trường undoCheck vì so tham chiếu Document. Bản kiểm lại dùng Document.Equals giữa các lượt ExternalEvent.

## T-128 · Bộ 11 family giá đỡ XMEP, phiên bản 2026123108

Revit 2024.3 ngày 31/12/2026. Chuyển trên bản sao bằng FamilyManager. Thay tham số dùng chung bằng tham số thường tạm, gỡ định nghĩa cũ đã tách trong bản sao sau khi kiểm không kéo theo phần tử khác, rồi thay bằng định nghĩa XMEP cùng GUID. Nếu giữ định nghĩa cũ, Revit vẫn trả tên cũ (lần thử convert1). Không xóa định nghĩa trong dự án của người dùng.

Đã lưu và mở lại 11/11 RFA bằng Revit (convert2). Kiểm không còn tên tham số bắt đầu bằng HT_, kiểm cả hai tham số instance dùng chung và giá trị phiên bản cho mọi type.

| Tên mới | Tên cũ để đọc dữ liệu | Định danh |
|---|---|---|
| XMEP_He | HT_He | 16338f11-83dc-4aed-924b-e2b97cb77967 |
| XMEP_Ong | HT_Ong | 62a796da-2181-4b7d-a89c-40a05b13b766 |
| XMEP_Phien_ban | HT_Phien_ban | Số nguyên theo type |

Gói cài xmep1 ký 7 DLL, khớp bản dựng 36/36 tệp. SHA-256 danh mục cục bộ `.build/xmep1-sha256.json` là `cc85fa181d290c0550413e0a22d4f8cd0b944bed4437488e4930369f1d0ef144`. Công cụ chuyển đổi dùng một lần không đi kèm gói. Dự án cũ có thể giữ tên định nghĩa theo GUID. Cần kiểm riêng dự án đã có giá, bộ lọc và bảng thống kê cũ trước khi triển khai diện rộng.

Thử lại trên gói xmep1 với `XMEP_CheckUndo`, cùng RVT và ống mẫu 1447768. Cả 5 giá có tên định nghĩa XMEP_He, XMEP_Ong đúng GUID, phiên bản 2026123108 và XMEP_Ong khớp UniqueId của ống. Dời 3 đoạn và 5 giá 300 mm, đặt lại giữ nguyên ID và liên kết. Bridge xác nhận TransactionUndone đúng nhóm và cả hai tập ID ban đầu. Truy vấn supports trả rỗng, SHA-256 RVT vẫn như trước thử. Không lưu RVT.

## T-128 · Đai tự cập nhật khi sửa riêng tuyến

T-128 · Revit 2024.3 ngày 31/12/2026 · gói auto1, mã nguồn 90c1077, 7 DLL có chữ ký hợp lệ, 36 tệp khớp bản dựng. SHA-256 danh mục .build/auto1-sha256.json là ad515a1ca3df34b1250c1aab689155298eb914066942436b19963005b5e0bd4c.

Qua bridge X-MEP, cad_preview rồi cad_commit XMEP_CheckUndo trên T128-Signed.rvt theo ductId 1447768. Dựng 3 đoạn, đặt 5 đai, đặt lại không trùng. Hai giao dịch chỉ sửa ống. Cả 5 đai tự đổi đường kính từ 203,2 thành 254 mm, sau đó tự dời ngang 300 mm. Đã kiểm IUpdater chạy ở cả hai giao dịch, kiểm kích thước và vị trí trước lần đặt cuối. Đặt lại giữ nguyên 5 ID và XMEP_Ong.

xmep:status trả TransactionUndone đúng nhóm, tập ID ống và giá trở về ban đầu. Journal ghi ID_BUTTON_UNDO. Truy vấn supports rỗng. Không lưu, SHA-256 RVT trước và sau là 585385991B1F8A168881C4BC36546BC90E7BFB427C263D801FE367FA2EBB0FA8.

Gate-fast đạt 920 bài, coverage 99%. Chỉ đăng ký trong ca thử cho ống tròn ngang không bảo ôn. Chưa kích hoạt cho dự án thường, chưa kiểm ống chữ nhật, đổi hướng, cao độ, ty và tải.

## T-128 · Ống chữ nhật và chiều dài ty theo cao độ

Ngày 31/12/2026, Revit 2024.3, gói rect1 từ mã f4221a8. Bảy DLL có chữ ký hợp lệ. Cả 36 tệp khớp bản dựng. SHA-256 danh mục cục bộ `.build/rect1-sha256.json` là `fc9b9723b6c94fe923806fafe5baa15ffddee7a476c3f7c3fe6b546f1d4126a5`.

Trên T128-Signed.rvt, chọn ống ngang 1382145 qua `xmep:routes`, duyệt và chạy `XMEP_CheckUndo`. Tạo 3 đoạn 406,4 × 254 mm và một sàn phẳng tạm. Đo từ hai vị trí ty đến mặt dưới sàn, lấy giá trị ngắn hơn và làm tròn xuống theo bước 10 mm. Cả 5 giá đạt các mốc dưới đây trước khi đặt lại.

| Thao tác chỉ trên ống | Khoảng tới sàn (mm) | Chiều dài ty (mm) |
|---|---:|---:|
| Ban đầu | 1.205 | 1.200 |
| Nâng 200 mm | 1.005 | 1.000 |
| Hạ 100 mm từ mốc vừa nâng | 1.105 | 1.100 |

Đặt lại giữ nguyên 5 ID và XMEP_Ong. Nhật ký có ID_BUTTON_UNDO, `xmep:status` xác nhận TransactionUndone đúng nhóm, khôi phục tập ID ống và giá, gỡ sàn tạm. Truy vấn supports rỗng. Không lưu, SHA-256 RVT trước và sau đều là `585385991B1F8A168881C4BC36546BC90E7BFB427C263D801FE367FA2EBB0FA8`.

IUpdater chỉ đăng ký trong ca thử. Chưa kiểm sàn liên kết, dầm nghiêng, vật cản, bảo ôn hoặc tải trọng.

## Sửa theo đợt rà mã ngày 02/01/2027

Bằng chứng hiện có là bài thử logic thuần (`dotnet test addin/tests/XmcpPure.Tests`) và biên dịch hai add-in. Chưa chạy trong AutoCAD hoặc Revit.

| Chỗ sửa | Cần thử trên ứng dụng thật |
|---|---|
| XE_TRUNG so cả cao độ | Hai ống trùng mặt bằng, khác cao độ: không bị xoá, không bị khoanh chồng |
| Cài đặt chung giữa các phiên | Hai phiên AutoCAD đổi tỷ lệ và đơn vị xen kẽ, mở lại phải còn cả hai |
| XE_NOIPLINE giữ XE_CTN | Nối ống cùng hệ và DN rồi thống kê, thay ống. Chuỗi lẫn DN phải giữ nguyên |
| Đổi Level | View có phần tử ghim: cửa sổ nêu số đổi, số giữ, ID và lý do |
| Giá đỡ ngang | Đổi cỡ hoặc cao độ ống đã có giá rồi chạy lại: không thêm giá, có dòng Cần kiểm |
| Giá đỡ ống đứng | Hai ống nhỏ cách tim dưới 100 mm: giá của ống này không tính cho ống kia |
| Dựng ống gió từ CAD | Đổi cỡ trong CAD rồi dựng lại, và dời ống đã dựng rồi dựng lại: không thêm ống, có dòng Cần kiểm |

Giá cũ không ghi XMEP_Ong vẫn không nhận ra được khi ống đổi cao độ quá 60 mm.

## Còn phải thử trên Windows

1. Lặp lại bước dựng và cài cô lập trên từng phiên bản đích. Xác minh quyền phân phối tài nguyên trước khi đưa gói ra ngoài. Thiếu API thì giữ nguyên gói trước.
2. Kiểm cả chế độ cài cô lập và cài trên máy thử. `/SKIPSYSTEM=1` bỏ qua đăng ký add-in. Thử Ribbon, bàn phím và DPI trên ứng dụng thật. Dùng bản sao RVT để thử dựng tuyến, giá đỡ, thay đổi và Undo. Kiểm các tham số dùng chung của family cũ và chạy lại để phát hiện đặt trùng.
3. Xuất từ ít nhất hai sheet có Rev khác nhau, kiểm đúng thứ tự, tên, số trang và giá trị trong khung. Thử tên DWG trùng, đường dẫn bị từ chối, hủy và hai tiến trình. So SHA-256 nguồn và kết quả cũ. Xem trước phải giữ nguyên mô hình.
4. Thử M5–M6, nâng cấp và quay lui trên hồ sơ giả. Khi cần khôi phục, đóng Autodesk, phục hồi bundle cũ, gỡ đúng hai manifest X-MEP của lần thử và khôi phục cấu hình đã sao lưu. Không xóa thư mục Addins dùng chung. Ghi commit, mã băm, môi trường, lệnh và kết quả thực tế cho T-128.
