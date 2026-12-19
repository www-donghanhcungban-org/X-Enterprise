# Add-in riêng của X-MCP (độc lập Dhcb-Tools)

Bridge HTTP chạy **trong** tiến trình AutoCAD (không COM, không cần Dhcb-Tools). Hub X-MCP tự dùng nó khi nó đang chạy,
nếu không thì dự phòng bằng bridge của Dhcb-Tools (`XMCP_CAD_BRIDGE=auto|xmcp|dhcb` để ép).

## Trạng thái (bản 0.3.0)

- **Đọc**: `drawing_info`, `layers`, `blocks`, `text`, `stats`.
- **Ghi có kiểm soát** (`POST /execute`, hub dùng qua `cad_preview` → `cad_commit`):
  - `layer_create`: tạo layer mới, không sửa layer có sẵn.
  - `layer_set`: đổi tắt/đóng băng/khoá/màu của layer đã có (từ chối layer xref và việc đóng băng layer hiện hành).
  - `text_replace`: thay chuỗi trong TEXT/MTEXT không gian mô hình, bỏ qua layer khoá, tối đa 5000 phần tử.
  - `entity_delete`: xoá theo handle (tối đa 500); từ chối cả lệnh nếu có handle không thấy hoặc ở layer khoá.
  Mặc định `dryRun`: chỉ tính và cấp `previewToken`. Ghi thật cần token còn hạn 10 phút, dùng **một lần** (tiêu thụ trước khi
  ghi), khớp lệnh + cấu hình + tài liệu của lần xem trước; ghi trong một giao dịch, lỗi thì huỷ cả giao dịch.
  Chưa có job dài/`/cancel`; chưa gộp thành một bước UNDO riêng.
- Chỉ AutoCAD 2026 (.NET 10), đã chạy thử thật trên AutoCAD 2026. Chưa có Revit, chưa có các năm AutoCAD khác.
- Nghe `127.0.0.1:8776` (đổi bằng `XMCP_AUTOCAD_PORT`), token riêng, từ chối `Origin`/`Sec-Fetch-Site`, từ chối `Host` lạ.

## Build và cài (không cần quyền quản trị)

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
