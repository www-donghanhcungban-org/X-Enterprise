# Kho block phụ kiện & ống MEP

Kho block dùng để nhận diện và bóc khối lượng phụ kiện ống gió, nước ngưng uPVC và ống đồng trên bản vẽ AutoCAD
xuất từ Revit.

| File | Nội dung |
|---|---|
| `KHO-BLOCK-MEP.dwg` | 42 block phụ kiện và 12 block ống. Có bảng phân loại kèm hình ký hiệu (layer `KHO-BANG`). |
| `danh-muc.json` | Danh mục cho từng block: mã, hệ, nhóm, tên, cỡ, đơn vị tính, quy tắc nhận diện, block gốc. |
| `quy-tac.json` | Quy tắc mà script dùng để nhận diện. |
| `nhan_dien_phu_kien.py` | Script nhận diện và chuyển phụ kiện lên layer chuẩn trong bản vẽ đang mở. |

Thư mục này không chứa dữ liệu dự án. Khối lượng của dự án thật vẫn chỉ lưu trong `Bóc-Khối-Lượng/`, thư mục đã
bị loại khỏi repo.

## Quy ước tên

Tên block trùng tên layer.

- **Phụ kiện:** `Hệ-PK-Loại-Cỡ`, ví dụ `OG-PK-CO90-W400` hay `NN-PK-CO45-D21`.
- **Ống:** `Hệ-ONG-Cỡ`, ví dụ `OG-ONG-W800` hay `OD-ONG-D15.9`.

**Hệ:**

| Mã | Hệ |
|---|---|
| `OG` | Ống gió |
| `NN` | Nước ngưng uPVC |
| `OD` | Ống đồng gas |

**Loại:**

| Mã | Loại |
|---|---|
| `CO45`, `CO90` | Co |
| `GIAM` | Côn thu |
| `VUONGTRON` | Côn vuông–tròn |
| `CHANRE`, `CHANRE-TRON` | Chân rẽ (tap) |
| `NOI` | Mối nối bích (ống gió) hoặc rắc co (uPVC) |
| `BIT` | Bịt đầu |
| `NOIMEM` | Nối mềm canvas |
| `VAN-*` | Van |
| `MIENGGIO-*` | Miệng gió |
| `HOPGIO-*` | Hộp gió |
| `GIATREO` | Giá treo |

Cỡ của ống gió là cạnh vẽ trên mặt bằng (`W`). Cỡ của ống tròn ghi là `D`.

## Block trong kho

- **Vẽ lại bằng polyline:** các nét rời được nối thành polyline, và chỗ nào khép kín thì thành khối kín (rec).
  - Nét nằm trên layer `0` với màu và linetype `ByBlock`, nên block lấy màu theo layer nơi chèn.
  - Hatch giữ màu riêng.
- **Điểm chèn:**
  - Phụ kiện: tâm của phụ kiện.
  - Ống: đầu trái, ở giữa bề rộng. Mỗi block ống là hình chữ nhật dài 1000 × bề rộng vẽ.
- **Chỉ có phụ kiện:** block không chứa nét ống, tag hay ghi chú.

## Quy tắc nhận diện

Các quy tắc dưới đây đã được kiểm bằng ảnh chụp trên bản vẽ thật.

**Co uPVC** (`Dirit_uPVC TienPhong Elbow`):

- **Góc:** mọi co đều là 45°.
  - Trên mặt bằng, hai hướng ống lệch nhau 135°.
  - Ở co đứng, elip mặt cắt có tỉ số trục ≈ 0,71, đúng bằng cos45°.
  - Co 90° của Revit luôn được vẽ thành 2 co 45°.
- **Cỡ:** suy từ bán kính lớn nhất của elip: 11 → D21, 14–15 → D27, 18–19 → D34.

**Phụ kiện ống gió** (`VHT_M_DF_Rec_*`): cỡ đọc từ hình học local của định nghĩa block.

| Phụ kiện | Cách đọc cỡ |
|---|---|
| Union, Cap_End | `W` = cạnh dài nhất. |
| Elbow | `W` = R ngoài − R trong. Góc cung > 67° là co 90°, còn lại là co 45°. |
| Transition | 2 cạnh vuông góc trục local cho `W1`, `W2`. |
| Tap, Tap_Round | Bề rộng mặt cuối tại x lớn nhất, gộp cả các đoạn bị cắt rời. Nếu chỉ lấy một nét cuối sẽ ra cỡ sai. |

**Giá treo:**

- `KEY_Hanger_REC` là giá ống gió.
- `KEY_Hanger_RO` (quang tròn) lấy theo hệ của nét ống gần nhất trong bán kính 800, khai báo ở `lop_ong`.
- Khi block nằm lồng trong block khác, lấy theo hệ chiếm đa số trong khối chứa nó.

**Phụ kiện phụ** (van, miệng gió, nối mềm, hộp gió…): nhận theo tên block gốc, khai báo ở `theo_ten`.

**Ống:** hai nét song song.

- Ống gió: khoảng cách giữa hai nét là `W`.
- uPVC: khoảng cách 21, 27 hoặc 34.
- Ống đồng: bề rộng vẽ 76 / 82 được hiểu là Ø9.5 / Ø15.9 cộng bảo ôn ~33 mm. Đây là suy luận, cần đối chiếu
  thuyết minh.

## Dùng script

Mở bản vẽ cần xử lý trong AutoCAD, rồi chạy:

```powershell
python tools\kho-block-mep\nhan_dien_phu_kien.py
```

Lệnh trên chỉ chạy thử: in số lượng theo layer dự kiến và không sửa gì.

```powershell
python tools\kho-block-mep\nhan_dien_phu_kien.py --long --apply
```

- `--long`: tính cả block lồng trong block khác.
- `--apply`: đổi layer thật và ghi nhật ký `nhat-ky-phu-kien.json`.

Để trả lại layer cũ:

```powershell
python tools\kho-block-mep\nhan_dien_phu_kien.py --undo nhat-ky-phu-kien.json
```

Quy tắc riêng của từng dự án (tên layer nguồn, block đặt tên khác) ghi trong `du-an.json`, rồi chạy với
`--du-an <du-an.json>`; cách tạo và cú pháp ghi đè ở `../quy-uoc-mep/README.md`. Cuối lần chạy thử, script liệt kê
tên block chưa phân loại kèm gợi ý theo `../quy-uoc-mep/chung/thu-vien-hvac.json`.

Lớp nào có `?` là chưa xác định được: kiểm tra bằng mắt trước khi `--apply`.

`--long` cũng quét cả các cụm vô danh `A$C…` (cụm quạt, hộp gió…). Phụ kiện nằm trong các cụm đó cũng được đếm,
nên khi bóc thì cần cân nhắc có tính phần này hay không.

## Giới hạn

- **Không có block nên không đếm theo layer:**
  - phụ kiện vẽ bằng nét rời: co ống đồng (line/spline), tê và măng sông nước ngưng vẽ bằng line;
  - phụ kiện của ống gió tròn.
- **Bỏ qua có chủ ý:** `SP CAP` / `SP NGAN` (chưa rõ công dụng), dàn nóng, khung tên và chú thích.
- **Chưa chắc:** `OG-PK-MIENGGIO-AD` (block gốc `AD X SC50`) cần kiểm lại.
