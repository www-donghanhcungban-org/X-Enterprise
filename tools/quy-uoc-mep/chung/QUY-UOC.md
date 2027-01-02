# Quy ước chung MEP

Bộ quy ước dùng cho mọi dự án. Phần riêng của từng dự án (cao độ tầng, tên layer nguồn, bề rộng nét ống…) không nằm
ở đây mà nằm trong thư mục dự án, ngoài repo. Xem `../README.md` để biết cách tạo.

## 1. Nguyên tắc

1. **Một nguồn chung.** Tên hệ, tên loại phụ kiện, cách đặt tên layer/block và cách bóc khối lượng chỉ định nghĩa
   một lần ở đây. Dự án không tự đặt tên khác cho cùng một thứ.
2. **Dự án chỉ ghi phần khác biệt.** Khi dự án khác chuẩn (ví dụ ống đồng vẽ bề rộng khác), ghi đè bằng file riêng,
   không sửa bản chung.
3. **Dữ liệu dự án thật ở ngoài repo.** Repo là public. Tên dự án, tên tầng, tên nhà thầu và khối lượng thật chỉ để
   trong thư mục dự án.
4. **Suy luận phải ghi rõ.** Điều gì suy ra từ hình vẽ (không phải số liệu có sẵn) thì ghi "suy luận" kèm lý do, để
   người sau đối chiếu với thuyết minh.

## 2. Cấu trúc tên

| Đối tượng | Mẫu | Ví dụ |
|---|---|---|
| Phụ kiện | `Hệ-PK-Loại-Cỡ` | `OG-PK-CO90-W400`, `NN-PK-CO45-D21` |
| Ống | `Hệ-ONG-Cỡ` | `OG-ONG-W800`, `OD-ONG-D15.9` |
| Ống kéo giãn (block động) | `Hệ-ONG-Kiểu-KEO` | `OG-ONG-TDC-KEO` |
| Phụ kiện không có cỡ | `Hệ-PK-Loại` | `OG-PK-GIATREO`, `NN-PK-NOI` |

- **Tên block = tên layer.** Block chèn lên layer cùng tên, nên đếm theo layer là đếm được theo loại.
- **Ký tự:** chữ HOA không dấu, nối bằng dấu `-`. Chữ `x` thường chỉ dùng trong cỡ hai chiều (`1200x150`).
- **Cỡ:**
  - `W<mm>`: cạnh vẽ trên mặt bằng của ống gió chữ nhật, ví dụ `W400`.
  - `D<mm>`: đường kính danh định của ống tròn, ví dụ `D150`, `D21`. Ống đồng ghi theo mm có dấu chấm: `D9.5`.
  - Côn thu ghi hai đầu: `GIAM-W800-W1000`.
- **Hệ** là mã 2 chữ, định nghĩa ở `he-thong.json`. **Loại** định nghĩa ở `loai-phu-kien.json`.

## 3. Hệ

Xem `he-thong.json`. Đã có quy tắc và block: `OG` (ống gió), `NN` (nước ngưng uPVC), `OD` (ống đồng gas).
Các mã `CN`, `TN`, `CC`, `DI` được giữ chỗ để các dự án sau không đặt trùng; chưa có block và quy tắc.

## 4. Loại phụ kiện

Xem `loai-phu-kien.json`: mã loại, tên, nhóm, đơn vị tính, kiểu cỡ.

## 5. Block trong kho

- Mỗi block chỉ chứa phụ kiện đó, không lẫn nét ống, ghi chú hay tag.
- Vẽ bằng polyline; phần khép kín là một polyline kín. Chân rẽ, côn thu là một polyline kín.
- Nét nằm trên layer `0`, màu và linetype `ByBlock`, để block lấy màu theo layer nơi chèn. Hatch giữ màu riêng.
- Điểm chèn ở tâm phụ kiện. Block ống dài 1000, điểm chèn ở đầu ống.
- Kho nằm ở `src/xmcp/data/kho_block_mep/`; muốn thêm loại mới thì thêm block, dòng trong `danh-muc.json` và quy tắc trong
  `quy-tac.json` cùng một lần.

## 6. Nhận diện phụ kiện từ bản vẽ

Quy tắc nằm ở `src/xmcp/data/kho_block_mep/quy-tac.json`, giải thích ở README cùng thư mục. Tóm tắt:

- Cỡ đọc từ hình học trong định nghĩa block (cạnh dài nhất, hiệu hai bán kính cung, mặt cuối…), không đọc từ tên.
- Co uPVC: mọi co đều là 45° (elip có tỉ số trục ≈ 0,71 = cos45°). Co 90° được vẽ thành 2 co 45°.
- Giá treo: lấy theo hệ của ống gần nhất.
- Chỉ chạy thử trước; đổi layer thật phải kèm nhật ký để hoàn tác.
- Kết quả phải được kiểm bằng ảnh chụp trước khi dùng để bóc.

### Thư viện từ vựng

`thu-vien-hvac.json` ghi tên block hay gặp trong các thư viện HVAC bên ngoài (tên tiếng Anh, viết tắt) và loại
tương ứng theo quy ước này. Khi gặp block lạ, script nhận diện dùng file này để **gợi ý** loại. Đó chỉ là gợi ý
theo tên: cỡ, góc và hệ vẫn phải đọc từ hình học và kiểm bằng ảnh. File chỉ chứa tên và mô tả, không chứa block
của bên thứ ba.

## 7. Quy ước bóc khối lượng chung

- **Ống:** đo theo tim tuyến trên mặt bằng, theo từng cỡ. Chưa gồm hao hụt, đoạn ống đứng và đoạn nối vào thiết bị,
  trừ khi dự án ghi khác.
- **Phụ kiện:** đếm theo layer (một layer là một dòng). Co 90° uPVC tính bằng 2 co 45°.
- **Giá đỡ:** đếm theo block giá treo; ghi riêng theo hệ.
- **Phụ kiện vẽ bằng nét rời** (không có block) không đếm theo layer được. Phải đếm bằng hình học hoặc bằng mắt và
  ghi rõ cách đếm trong cột ghi chú.
- **Ghi chú bắt buộc:** nêu nguồn bản vẽ, nguồn cao độ (nếu dùng) và những phần chưa tính.
- Bảng khối lượng dùng mẫu của dự án; phần chung chỉ quy định nội dung ở trên.
- **Trình tự và cổng kiểm** (B0–B5, bằng chứng bằng ảnh, đối chiếu hai phương pháp) nằm ở `QUY-TRINH-BOC-KL.md`. Chưa qua cổng thì chưa bóc.

## 8. Quan hệ giữa chung và riêng

```
chung/ (repo)             tên hệ, loại, quy tắc nhận diện, quy ước bóc
   │
   ├─ kế thừa ───────────► du-an.json (thư mục dự án): chỉ ghi phần khác
   └─ sao chép (chốt) ───► bản chụp chung + du-an.json: dùng khi cần cố định phiên bản
```

- **Kế thừa** là mặc định: dự án tham chiếu bản chung, ai cập nhật chung thì dự án nhận được.
- **Sao chép** dùng cho dự án đã giao hoặc cần cố định kết quả: bản chụp được ghi mã phiên bản.
- Cả hai cách đều ghi đè bằng `ghi_de` trong `du-an.json`.

## 9. Thêm hệ hoặc loại mới

1. Thêm dòng vào `he-thong.json` hoặc `loai-phu-kien.json`.
2. Thêm block vào kho, dòng vào `danh-muc.json`, quy tắc vào `quy-tac.json`.
3. Chạy `python quy_uoc_mep.py kiem` để kiểm tên.
4. Gửi qua PR; dự án nào cần riêng thì ghi đè, không sửa chung.
