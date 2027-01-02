# Add-in X-MCP cho AutoCAD

Bridge HTTP chạy **trong** tiến trình AutoCAD (không COM). Đây là đường duy nhất từ hub tới AutoCAD. Add-in chưa chạy thì
hub báo `unreachable`, không chuyển sang bridge khác ([ADR-0012](../docs/adr/0012-bo-dhcb-tools.md)).

## Trạng thái (bản 0.5.1)

- **Đọc**: `drawing_info`, `layers`, `blocks`, `text`, `stats`.
  Từ 0.5.0, dùng `drawing_info.documentId` làm `document_id` cho từng trang. Trường `filename` có thể chỉ tới tệp mẫu khi bản vẽ chưa lưu.
- `cad_query` trả [số lượng và thuộc tính block](../docs/bang-chung/giai-doan-3/block-quantity-that.md). `block_quantity` nhóm theo tên hoặc `groupByAttribute`, lọc `nameContains` và `excludeAnonymous`. MINSERT tính hàng × cột, `minsertArrays` đếm mảng. `block_attributes` trả tối đa 50 thuộc tính mỗi tham chiếu.
- [Kiểm Xref và layer](../docs/bang-chung/giai-doan-3/xref-layer-chuan-that.md) bằng `xref_audit` (trạng thái gắn, nạp) và `layer_standard_check` (regex `patterns`, mặc định AIA). Tối đa 20 mẫu × 200 ký tự, 250 ms mỗi lần khớp. Từ chối mẫu rỗng hoặc sai.
- **Ghi có kiểm soát** (`POST /execute`, hub dùng qua `cad_preview` → `cad_commit`):
  - `layer_create`: tạo layer mới, không sửa layer có sẵn.
  - `layer_set`: đổi tắt/đóng băng/khoá/màu của layer đã có (từ chối layer xref và việc đóng băng layer hiện hành).
  - `text_replace`: thay chuỗi trong TEXT/MTEXT không gian mô hình, bỏ qua layer khoá, tối đa 5000 phần tử.
  - `block_insert`: chèn block từ kho block MEP (`name` dạng Hệ-PK-Loại-Cỡ / Hệ-ONG-Cỡ, `x`, `y`, tuỳ chọn `rotationDeg`, `scale`,
    `layer`, `colorIndex`) vào không gian mô hình; nhập định nghĩa từ `KHO-BLOCK-MEP.dwg` nếu bản vẽ chưa có, tạo layer cùng tên block nếu
    chưa có, từ chối layer khoá/đóng băng. Đường dẫn kho do hub điền (add-in chỉ nhận file tên `KHO-BLOCK-MEP.dwg`, không nhận UNC).
    Đã chạy thật: `docs/bang-chung/giai-doan-4/block-insert-that.md`.
  - `layer_import`: nhập hàng loạt layer từ mảng `layers` (tối đa 500 dòng, thực tế theo trần cấu hình 64 KB): tạo layer chưa có,
    cập nhật layer đã có theo các ô được cho (`colorIndex`, `linetype` đã nạp, `lineWeight`, `isPlottable`, `description`, `isFrozen`,
    `isOff`, `isLocked`); ô vắng giữ nguyên. Dòng lặp y hệt thì bỏ bản lặp; trùng tên mà khác nhau, linetype chưa nạp, lineWeight
    ngoài bảng chuẩn, đóng băng layer hiện hành thì từ chối cả lệnh; không đụng layer xref. Đã chạy thật: `docs/bang-chung/giai-doan-4/layer-import-that.md`.
  - `entity_layer_assign`: chuyển từng phần tử sang layer đích, `assignments` [{`handle`, `layer`, `colorIndex`?}] (tối đa 500) và
    `createMissingLayers` (mặc định true; `colorIndex` chỉ dùng khi tạo). Từ chối cả lệnh nếu handle không thấy, phần tử trong block/xref,
    layer hiện tại hoặc layer đích khoá/đóng băng, một handle hai layer, hoặc một layer đích hai màu. Đã chạy thật:
    `docs/bang-chung/giai-doan-4/entity-layer-assign-that.md`.
  - `layer_translate`: đổi layer của MỌI phần tử (không gian mô hình, layout, định nghĩa block thường, thuộc tính block; không xref, không
    block ẩn danh) theo `map` [{`source`, `target`, `colorIndex`?}] (tối đa 200 quy tắc, 100.000 phần tử). `source` là tên chính xác hoặc
    tiền tố kết thúc bằng `*`; tên chính xác thắng tiền tố, tiền tố chồng nhau mà khác đích là lỗi; layer `0` và Defpoints không là nguồn.
    Tạo layer đích chưa có; không xoá layer nguồn; từ chối nếu layer nguồn hoặc đích khoá/đóng băng. Đã chạy thật: `docs/bang-chung/giai-doan-4/layer-translate-that.md`.
  - `attribute_set`: đặt giá trị thuộc tính của tham chiếu block, `edits` [{`handle`, `tag`, `value`}] (tối đa 500; tag không phân biệt hoa
    thường). Muốn nhập, tăng hay đánh số thuộc tính thì AI tự tính dãy giá trị (vị trí từ `block_attributes`) rồi gửi. Từ chối cả
    lệnh nếu handle không phải tham chiếu block ở không gian mô hình/layout, thẻ thiếu hoặc trùng, layer của block hoặc thuộc tính khoá,
    một (handle, tag) hai giá trị. Đã chạy thật (DXF thử có thuộc tính): `docs/bang-chung/giai-doan-4/attribute-set-that.md`.
  - `drawing_purge`: dọn đối tượng không dùng bằng chính API `Database.Purge` của AutoCAD; bật từng loại `layers`, `blocks`, `linetypes`,
    `textStyles`, `dimStyles` (mặc định KHÔNG dọn gì, phải bật ít nhất một; khoá lạ là lỗi); `keepLayerNameContains` giữ layer theo tên. Không
    đụng layer 0, Defpoints, layer hiện hành, layer/block xref, block ẩn danh, Continuous/ByLayer/ByBlock/Standard. Một lượt mỗi lần gọi:
    thứ chỉ hết dùng sau lượt này cần chạy lại (xem trước + token mỗi lượt). Đã chạy thật: `docs/bang-chung/giai-doan-4/drawing-purge-that.md`.
    Khi có đối tượng cần xoá, add-in đối chiếu handle và loại của từng phần tử trực tiếp trong Model và mọi layout trước và sau khi xoá.
    Nếu danh sách thay đổi, `E-PURGE-CONTENT` huỷ giao dịch. Phép kiểm này không so hình học, nội dung bên trong block hay dữ liệu sau khi lưu DWG.
    Phần kiểm tra mới đã có test thuần, còn cần thử trong AutoCAD.
  - `entity_delete`: xoá theo handle (tối đa 5000); từ chối cả lệnh nếu có handle không thấy hoặc ở layer khoá.
  - `entity_move`, `entity_copy`: dời hoặc chép theo `groups` [{`handles`, `dx`, `dy`, `dz`?}], tổng tối đa 5000 phần tử. Dời thì mỗi handle chỉ
    ở một nhóm; chép thì một handle tới được nhiều chỗ, hai bản chồng khít là lỗi. Từ chối cả lệnh nếu có phần tử ở layer khoá/đóng băng.
  - `block_explode`: phá tham chiếu block một cấp (`handles`, tối đa 100 block, 20.000 mảnh). Mảnh ở layer 0 hoặc ByBlock nhận layer, màu, nét của
    block; thuộc tính hiện thành TEXT giữ giá trị, thuộc tính ẩn **mất** (bản xem trước nêu tên thẻ); bỏ mảnh đang ẩn của block động. Từ chối xref, MINSERT, block đặt không cho phá; cảnh báo khi block
    có XCLIP. Mảnh mới nằm trên cùng thứ tự vẽ. Xem trước chỉ đọc định nghĩa, không phá thử, vì phá thử block chứa block động có thể đổi bảng block.
  - `block_place`: đặt block đã có định nghĩa trong bản vẽ (`name`, `x`, `y`, `z`?, `rotationDeg`?, `scale`?, `layer` đã có), kèm thuộc tính mặc định.
    Block của kho MEP dùng `block_insert`.
  - `dimension_create`: vẽ DIM thẳng, `dimensions` [{`x1`, `y1`, `x2`, `y2`, `px`, `py`, `layer`, `style`?, `rotationDeg`?, `text`?}] (tối đa 500).
    (`px`, `py`) là điểm đường kích thước đi qua; thiếu `rotationDeg` thì đo dọc theo hai điểm. Layer và DimStyle phải có sẵn.
  - `block_dynamic_set`: đổi tham số block động, `edits` [{`handle`, `name`, `value`}] (tối đa 500). Tra tên tham số bằng `entity_geometry`. Ghi xong đọc
    lại; AutoCAD không nhận đúng giá trị thì huỷ cả lệnh.
  - `block_import`: nhập định nghĩa block từ tệp DWG khác (`path` trên ổ đĩa, không nhận UNC; `names` tối đa 50). Không ghi đè định nghĩa đã có, không
    chèn; chèn bằng `block_place`. Từ chối mã của kho MEP (`OG-PK-…`, dùng `block_insert`) và block có block con trùng tên block đã có trong bản vẽ
    (`E-IMPORT-NESTED`, nêu tên): nhập các block dùng chung block con trong cùng một lệnh. API không cho tạo tham số động:
    block động vẫn phải dựng trong Block Editor rồi nhập qua lệnh này.
  - `entity_create`: vẽ đoạn thẳng, polyline, chữ (`entities`, tối đa 500), layer phải có sẵn.
  - `entity_transform`: xoay (`rotate` {`x`, `y`, `angleDeg`}) hoặc lật (`mirror` {`x1`, `y1`, `x2`, `y2`}) tại chỗ.
  - `entity_stretch`: kéo giãn theo `handles`, `window`, `dx`, `dy`. Đầu đoạn thẳng, đỉnh polyline, điểm DIM nằm trong `window` mới dời; block và chữ
    dời cả khi điểm chèn nằm trong `window`.
  - `entity_create` vẽ thêm `circle` và `arc`. `entity_offset` (`handles`, `distance`), `hatch_create` (`boundaries` là đường khép kín, `pattern`),
    `entity_appearance` (`colorIndex`, `linetype`, `linetypeScale`).
  - `text_set`: sửa TEXT, MTEXT, chữ ghi đè DIM theo `edits` [{`handle`, `text`}]. Chữ cho MTEXT không được chứa `\`, `{`, `}` (mã định dạng).
  - `block_define`: tạo định nghĩa block thường từ phần tử có sẵn; giữ nguyên bản gốc. Từ chối tên MEP, mã kho và phần tử lồng block MEP
    (`E-FLAT-BLOCK`), vì block lồng như vậy khoá mọi `block_insert` sau đó.
  - `drawing_open`, `drawing_close` (từ chối khi còn thay đổi chưa lưu), `drawing_save_copy` (tệp mới, không ghi đè), `view_zoom`, `plot_pdf`
    (vùng của Model theo toạ độ mô hình, in theo hướng khung nhìn hiện hành, khổ A0–A4, không ghi đè). Đường dẫn phải trên ổ đĩa, không nhận UNC.
    Hub từ chối đường dẫn chạm kho x-workspaces hoặc không xác minh được (thư mục chưa có, liên kết, hardlink) cho `drawing_open`, `drawing_save_copy`,
    `plot_pdf`, `block_import`, ở cả xem trước lẫn lúc ghi; gọi thẳng bridge thì không có lớp này. `drawing_open`, `drawing_close`, `view_zoom` cần AutoCAD có
    giao diện nên không nằm trong bài thử accoreconsole. Đổi vùng in theo khung nhìn, kiểm block lồng của `block_define`, `block_import` và chặn mã
    định dạng MTEXT đã có ca trong `addin/tests/AcadConsole` nhưng chưa chạy trên AutoCAD.
  - `drawing_save`: lưu **trạng thái lúc ghi** (kể cả sửa đổi sau lần xem trước) về đúng tệp đang mở, giữ định dạng DWG; không nhận đường dẫn. Kiểm lại giờ ghi và định dạng của tệp sau khi lưu. Lệnh này
    KHÔNG lùi được và không tự sao lưu: sao lưu tệp trước. Tệp bị chương trình khác ghi sau lần xem trước thì từ chối.
  - Lệnh sinh phần tử mới trả `createdIds` theo đúng thứ tự yêu cầu (tối đa 2000); hub in tối đa 1000 handle ở kết quả `cad_commit`.
  - Truy vấn `entity_geometry`: hình học theo `handles` (tối đa 500), hoặc duyệt không gian mô hình lọc `layer`, `type`; phân trang. Gồm điểm
    đầu/cuối, đỉnh Polyline (`[x, y, độ cong]`, tối đa 500), block (vị trí, góc, tỉ lệ, tham số động), DIM, chữ và khung bao. `limit` của hub cũng
    cắt danh sách đỉnh: so với `vertexCount` để biết đã đủ chưa.
  Mặc định `dryRun`: chỉ tính và cấp `previewToken`. Ghi thật cần token còn hạn 10 phút, dùng **một lần** (tiêu thụ trước khi
  ghi), khớp lệnh + cấu hình + tài liệu của lần xem trước; ghi trong một giao dịch, lỗi thì huỷ cả giao dịch.
  Không có job nền hay lệnh huỷ; chưa gộp thành một bước UNDO riêng.
- **Giao diện (0.2.0)**: tab ribbon **X-MCP** với nút *Trạng thái* (lệnh `XMCPSTATUS`: bridge đang nghe ở đâu, hub 8930 có sống không)
  và *Log hub* (lệnh `XMCPLOG`: mở `%LOCALAPPDATA%\xmcp\hub.log`). Chỉ đọc, không đổi bản vẽ. Tab dựng lại khi đổi workspace.
- Chỉ AutoCAD 2026 (.NET 10), đã chạy thử thật trên AutoCAD 2026. Chưa có Revit, chưa có các năm AutoCAD khác.
- Nghe `127.0.0.1:8776` (đổi bằng `XMCP_AUTOCAD_PORT`), token riêng, từ chối `Origin`/`Sec-Fetch-Site`, từ chối `Host` lạ.

## Cài một lệnh (add-in + hub chạy nền)

Mở PowerShell tại thư mục gốc của repo nếu chính sách máy cho phép chạy script. Nếu máy chặn script, dùng bộ cài Windows đã phát hành hoặc liên hệ quản trị viên.

```powershell
.\scripts\cai-dat.ps1          # đóng AutoCAD trước
.\scripts\cai-dat.ps1 -ChiHub  # chỉ hub
.\scripts\cai-dat.ps1 -Go      # gỡ cả hai
```

Script dựng add-in vào `ApplicationPlugins` để AutoCAD tự nạp. Tác vụ `XMCP-Hub` chạy nền khi đăng nhập Windows trên `127.0.0.1:8930`. `pythonw.exe` chạy `scripts/chay_hub.pyw` để mở lại hub sau 5 giây nếu lỗi. Nếu cả vòng lặp dừng, tác vụ thử lại mỗi 5 phút. Xem `%LOCALAPPDATA%\xmcp\hub.log`.

Giữ `cai-dat.ps1` ở ASCII vì PowerShell 5.1 đọc UTF-8 thiếu BOM theo ANSI. Gói 0.6.0 dùng giao thức 0.5.1 trong `cad_status`.

## Thử lệnh vẽ trên AutoCAD thật

Bài thử chạy bằng `accoreconsole` (AutoCAD không giao diện), không cần đóng AutoCAD và không lưu bản vẽ. Chỉ đưa vào bản sao DWG.

```
dotnet build addin/tests/AcadConsole -c Release -o .build/acad-console
python addin/tests/AcadConsole/chay.py                      # dữ liệu mẫu, mọi lệnh trừ drawing_save
python addin/tests/AcadConsole/chay.py ban-sao.dwg 1A2B,3C  # phá các block thật theo handle
python addin/tests/AcadConsole/chay.py --kho                # kho block MEP khớp danh-muc.json, thuộc tính ghi phụ kiện đều ẩn
dotnet build addin/XMep/AutoCAD -c Release -o .build/xmep
python addin/tests/AcadConsole/thu_vien.py .build/xmep/XEnterprise.Mep.AutoCAD.dll  # XE_THUVIEN với thư viện giả
```

`drawing_save`, `drawing_open`, `drawing_close` cần AutoCAD có giao diện: `python addin/tests/AcadConsole/chay_luu.py nguon.dwg` mở một phiên `acad.exe` riêng trên bản sao trong thư mục tạm, lưu, mở rồi đóng, sau đó tự thoát.

## Build và cài thủ công (không cần quyền quản trị)

Cần .NET SDK 10 và AutoCAD 2026 (build tham chiếu DLL của chính AutoCAD). Đóng AutoCAD trước khi cài.

```
cd addin/autocad
dotnet build -c Release -o ../../.build/xmcp-addin
```

Chép `XmcpBridge.AutoCAD.dll`, `.deps.json`, `.runtimeconfig.json` vào
`%APPDATA%\Autodesk\ApplicationPlugins\XmcpBridge.bundle\Contents\2026\` và `PackageContents.xml` vào
`%APPDATA%\Autodesk\ApplicationPlugins\XmcpBridge.bundle\`. Mở AutoCAD: dòng lệnh in `[XMCP] bridge nghe tại …`.

Gỡ: xoá thư mục `XmcpBridge.bundle`.

## Token

Lần chạy đầu add-in tạo `%APPDATA%\XMCP\autocad-bridge-token.txt` (256 bit ngẫu nhiên). Hub đọc file đó lúc gọi
(hoặc biến `XMCP_AUTOCAD_BRIDGE_TOKEN`); không in, không ghi log, không commit.

## Hợp đồng

Cùng dạng bridge hiện có để hub dùng chung mã: `GET /health` (không cần token), `GET /tools`,
`POST /query {query, params{limit,offset}, documentId?}`. Truy vấn quá 30 giây bị huỷ, không chạy muộn.
Việc chạy trên luồng chính của AutoCAD khi AutoCAD rảnh (sự kiện `Idle`), nên không chen vào lệnh đang chạy; chưa có
bản vẽ nào mở thì truy vấn quá hạn (504).

`params`, `config` phải là object, `documentId` phải là chuỗi, `limit`/`offset` phải là số nguyên. Sai kiểu thì trả
400 `E-ARGS` trước khi chọn bản vẽ, không âm thầm chạy trên bản vẽ đang mở. Bỏ trống hoặc `null` vẫn được nhận.
