# Bằng chứng: `xref_audit` và `layer_standard_check` chạy thật trên AutoCAD 2026 (2026-12-19)

Môi trường: AutoCAD 2026 thật, bản sao `T053-ban-sao.dwg` (chỉ đọc, không lưu), add-in từ nhánh `feat/doc-xref-layer-chuan`, gọi qua `cad_query`.

| Truy vấn | Kết quả |
|---|---|
| `xref_audit` | `count` 0: bản vẽ thử không gắn xref nào |
| `layer_standard_check` (mẫu mặc định AIA) | 427 layer, 324 sai chuẩn, `usedDefaultPattern` true (vd `!TAG_DAY`, `.E-ELV-TRUNKING`, `0 CHUA CHAY`) |
| `patterns: ["^[0-9]+$"]` | 423 sai chuẩn trên 427: có 4 layer đặt tên bằng số |
| `patterns: ["(["]` | từ chối `E-PATTERN` (regex sai cú pháp) |
| `patterns: [""]` | từ chối `E-PATTERN` (mẫu rỗng khớp mọi tên) |
| `patterns: ["^(A+)+$"]` | chạy bình thường, 427 sai chuẩn (tên layer thật ngắn nên không kích hoạt hết giờ); nhánh hết giờ 250 ms có xunit riêng |
| `patterns: "abc"` | từ chối `E-ARGS` (phải là mảng) |

Khác bản Dhcb-Tools (chủ ý): mẫu do AI đưa trực tiếp trong lời gọi (không đọc file quy tắc trên đĩa, không ghi báo cáo HTML); tối đa 20 mẫu ×
200 ký tự; mỗi lần khớp có timeout 250 ms (Dhcb: 2 giây); `xref_audit` không dò đường dẫn trên đĩa hay mạng, chỉ đọc trạng thái nạp mà AutoCAD đã ghi.

Chưa kiểm trên dữ liệu thật: `xref_audit` với xref thật (các trạng thái Resolved/FileNotFound/Unloaded, overlay).
