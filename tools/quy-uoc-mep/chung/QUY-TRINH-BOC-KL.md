# Quy trình bóc khối lượng MEP (cổng kiểm)

Áp dụng cho từng hệ: ống gió, ống đồng, nước ngưng, và các hệ sau này (cứu hỏa, điện, cấp thoát nước). Mục tiêu là
**không bóc khi chưa kiểm đủ**, và **mọi con số đều có bằng chứng**, không dựa vào trí nhớ.

## 1. Nguyên tắc

1. **Bằng chứng trước, số sau.** Một bước chỉ được tính là xong khi đã ghi số liệu và ảnh bằng chứng bằng lệnh
   `quy_uoc_mep.py xong`. Ghi miệng hay "nhớ là đã làm" không có giá trị.
2. **Cổng kiểm chặn bước sau.** Chưa xong bước trước thì lệnh `cong` báo thiếu và bước sau không ghi được.
3. **Ảnh và dữ liệu đi cùng nhau.** Ảnh để mắt người thấy chỗ sai; dữ liệu (đếm, so khớp hình học) để bắt chỗ mắt
   bỏ sót. Chỉ có một trong hai là chưa đủ.
4. **Gốc bất khả xâm phạm.** Mọi sửa, nối, dim chỉ làm trên bản nhân bản. Bản gốc giữ nguyên để đối chiếu.
5. **Bản vẽ đổi thì kiểm lại.** Dấu SHA-256 của bản vẽ được ghi lúc xác nhận; đổi bản vẽ sau đó thì cổng giao bị chặn.

## 2. Sáu bước

| Bước | Nội dung | Phạm vi |
|---|---|---|
| **B0** | Chốt phạm vi và nguồn số liệu | cả dự án |
| **B1** | Phân chia và tối ưu layer | từng hệ |
| **B2** | Phân chia bản vẽ: nhân bản từng hệ sang phải | từng hệ |
| **B3** | Vẽ lại bản nhân bản, đối chiếu với bản gốc | từng hệ |
| **B4** | Bóc khối lượng theo từng hệ, từng nhóm | từng hệ |
| **B5** | Đối chiếu và xác nhận khối lượng | từng hệ |

Chi tiết từng bước, số liệu bắt buộc và điều kiện đạt nằm trong `quy-trinh-boc.json`; phần dưới giải thích cách làm.

### B0. Chốt phạm vi và nguồn số liệu

Bước này thêm vào so với 5 bước ban đầu, vì sai ở đây thì sai cả các bước sau.

- Đơn vị bản vẽ là mm.
- Khoanh khung mặt bằng cần bóc. Loại mặt cắt, chi tiết lắp đặt, bảng ký hiệu, xref; nếu không sẽ cộng trùng.
- Chốt nguồn cao độ tầng của dự án nếu có ống đứng; không tự đọc từ mặt bằng.
- Sao lưu bản vẽ.

### B1. Layer

- Chạy `nhan_dien_phu_kien.py --long` ở chế độ chạy thử. Cờ `--long` quét cả block lồng: nội dung nằm trong
  cụm vô danh `A$C…` rất dễ bị bỏ sót.
- Với mỗi tên block lạ, xem hình rồi quyết định; không tự đoán theo tên. Thư viện từ vựng chỉ gợi ý.
- Áp dụng bằng `--apply` và giữ file nhật ký để hoàn tác.
- Số block đã đổi phải bằng số dự kiến.

### B2. Nhân bản từng hệ sang phải

- Mỗi hệ một bản, độ dời cố định, ví dụ +100000 theo x cho hệ thứ nhất, +200000 cho hệ thứ hai. Ghi độ dời lại.
- Bản nhân bản phải lấy cả đối tượng trong block lồng. Chỉ nổ block trong bản sao.
- **Lưới kiểm thay cho "từng ngóc ngách".** Chia khung thành các ô (3x3 trở lên; chỗ dày thì mịn hơn). Mỗi ô có
  một ảnh gốc và một ảnh bản sao cùng tỉ lệ. Ô nào chưa có ảnh là chưa kiểm; lệnh `xong` đòi đủ số ảnh.
- Số đối tượng của hệ ở bản gốc phải bằng bản sao, tính cả đối tượng trong block lồng.

### B3. Vẽ lại và đối chiếu

- Nối nét đứt, ghép cặp nét ống song song thành ống (đo theo tim), bù khe ở tường.
- Mọi nét chưa ghép cặp phải xử lý từng cái: nối, bỏ có lý do, hoặc ghi chú.
- Dim bù kích thước còn thiếu trên bản sao.
- Chuẩn hoá layer theo quy ước của dự án.
- Đối chiếu từng ô bằng ảnh cạnh nhau hoặc chồng nhau, **và** bằng dữ liệu hình học: mọi nét của hệ ở bản gốc có nét
  tương ứng ở bản vẽ lại. Chọn khung trên màn hình chỉ thấy phần đang hiển thị, nên không dùng để đối chiếu.

### B4. Bóc theo hệ, theo nhóm

- Thứ tự nhóm khai trong `du-an.json` (`nhom_boc`), ví dụ ống gió: SEAD, PAD, EAD, SAD, FAF. Bóc trọn một nhóm từ trái
  sang phải, xong mới sang nhóm kế tiếp. Lệnh `xong-nhom` không cho ghi nhóm sau khi chưa xong nhóm trước.
- **Đánh dấu đã bóc.** Đối tượng nào bóc xong thì đổi sang layer hoặc màu "đã bóc". Sau nhóm cuối, phần còn nguyên màu
  là phần sót; số đó phải bằng 0.
- Ghi bảng: STT, vị trí x, cỡ, chiều dài hoặc số lượng, handle nguồn, để truy ngược được.

### B5. Đối chiếu và xác nhận

- **Hai phương pháp độc lập.** A: đo từ hình học. B: cộng từ dim, tag hoặc bảng thiết bị. Lệch phải nằm trong
  ngưỡng (`nguong_phan_tram`, dự án tự đặt). Hai phương pháp dùng chung một nguồn thì không còn độc lập.
- Tổng theo layer phải bằng tổng trong bảng khối lượng.
- Ảnh từng ô của bản vẽ tô màu "đã bóc" để soi sót.
- Người xác nhận ghi tên (`--nguoi`). Sau đó đóng dấu bản vẽ.

## 3. Lệnh

Làm trong thư mục có `du-an.json` (xem `../README.md` để tạo). Ví dụ cho hệ ống gió `OG`:

```powershell
# Khởi tạo bảng tiến độ, ghi bản vẽ để đóng dấu SHA-256
python tools\quy-uoc-mep\quy_uoc_mep.py tien-do --du-an D:\DuAn\X\du-an.json --dwg "D:\DuAn\X\ban-ve.dwg"

# Ghi B0 (bước dùng chung, không cần --he)
python tools\quy-uoc-mep\quy_uoc_mep.py xong --du-an D:\DuAn\X\du-an.json --buoc B0 `
  --so-lieu don_vi=mm khung_mat_bang=T1 nguon_cao_do=AVIO-TA ban_sao_luu=ban-ve.bak --anh bang-chung\B0\khung.png

# Ghi B2: số đối tượng gốc và sao bằng nhau, 9 ô lưới = 18 ảnh
python tools\quy-uoc-mep\quy_uoc_mep.py xong --du-an D:\DuAn\X\du-an.json --he OG --buoc B2 `
  --so-lieu do_doi_x=100000 so_o_luoi=9 n_goc=1250 n_sao=1250 --anh bang-chung\OG\B2\*.png

# Bóc từng nhóm theo thứ tự
python tools\quy-uoc-mep\quy_uoc_mep.py xong-nhom --du-an D:\DuAn\X\du-an.json --he OG --nhom SEAD `
  --so-lieu tong=312.4 don_vi=m so_dong=48 da_danh_dau=48 --anh bang-chung\OG\B4\SEAD.png

# Kiểm cổng: đủ điều kiện làm B4 chưa? Thoát 0 là đủ, 1 là thiếu
python tools\quy-uoc-mep\quy_uoc_mep.py cong --du-an D:\DuAn\X\du-an.json --he OG --buoc B4

# Cổng giao: B0–B5 xong và bản vẽ chưa đổi kể từ lúc xác nhận B5
python tools\quy-uoc-mep\quy_uoc_mep.py cong --du-an D:\DuAn\X\du-an.json --he OG --giao
```

`tien-do` in bảng tiến độ (`v` là xong). Bảng tiến độ nằm ở `tien-do-boc.json` cạnh `du-an.json`, ngoài repo.

Mã thoát: **0** đạt, **1** còn thiếu hoặc không đạt, **2** lỗi khai báo (sai mã hệ, thiếu file ảnh…).

## 4. Bẫy đã gặp thật

Mỗi bẫy dưới đây đã xảy ra khi bóc Tầng 1 Tháp B; cổng kiểm bắt chúng ở bước nào thì ghi bên cạnh.

| Bẫy | Hậu quả | Bắt ở |
|---|---|---|
| Nội dung nằm trong block lồng (`A$C…`) | Bản sao thiếu: giá treo nước ngưng gốc 152, bản sao chỉ 73 | B2 (`n_goc` ≠ `n_sao`) |
| Gót nối chân, số thứ tự, kích thước ở layer trung tính nằm sang khung hệ khác (ảnh tổng vẫn "đủ" vì khung kia chứa chúng) | Khung hệ thiếu phụ kiện, ống mềm hở | B3 (`audit_frames.py` trong skill `boc-ong-gio-3-giai-doan`, rồi so ảnh quanh từng quạt) |
| Chọn khung chỉ hoạt động trên màn hình | Đối chiếu "đủ" nhưng sót phần ngoài màn hình | B3 (đối chiếu bằng dữ liệu) |
| Hai mép của một ống lệch nhau 5 mm ở chỗ qua tường | Không ghép cặp, mất đoạn ống | B3 (`net_chua_ghep_con_lai`) |
| Ghép nhầm mép ống này với mép ống kia ở chỗ hai ống chạm nhau | Đường ống nối sai | B3 (ảnh phóng to chỗ rẽ) |
| Bề rộng nét ống đồng gồm cả bảo ôn | Cỡ ống đọc sai | B0/B3 (ghi ánh xạ bề rộng → cỡ, đối chiếu thuyết minh) |
| Block động có tên `*U…` | Đếm theo tên block ra sai | B1 (dùng `EffectiveName`) |
| Tê, co vẽ bằng nét rời, không có block | Không đếm theo layer được | B3, B4 (đếm hình học và kiểm bằng ảnh) |
| Co 90° được vẽ thành 2 co 45° | Đếm gấp đôi hoặc sai loại | B1 (quy tắc co uPVC) |

## 5. Khi bản vẽ đổi

Bản vẽ đổi sau B5 thì `cong --giao` báo **BẢN VẼ ĐÃ ĐỔI**. Khi đó:

1. Xác định phần nào đổi (hệ nào, khu nào).
2. Làm lại các bước liên quan cho hệ đó, ghi lại bằng `xong` (bản ghi cũ bị thay).
3. Đóng dấu lại ở B5.

## 5a. Checklist trong file Excel

Bảng khối lượng xuất ra Excel có cột **Kiểm tra** (J) và cột **Căn cứ / việc cần người kiểm tra** (K):

- **Dấu tick xanh** chỉ cho dòng 100% chính xác: đã có đối chiếu **độc lập** khớp tuyệt đối, và cột K ghi căn cứ.
- **Dòng tô vàng, không tick** là mọi dòng còn lại; cột K nói rõ cần kiểm gì. Người kiểm xong chọn dấu tick ở cột J
  thì dòng tự hết vàng (định dạng có điều kiện), không phải tô tay.

Tiêu chí được tick (mặc định, không chắc thì không tick):

| Loại dòng | Được tick khi |
|---|---|
| Đếm block (giá treo, co, rắc co) | Số đếm khớp giữa bản gốc và bản nhân bản, kể cả block lồng; vị trí khớp hình học (nằm trên tim ống, cỡ trùng bề rộng cặp nét); không trùng vị trí |
| Chiều dài ống | Có hai phương pháp độc lập (đo hình học và cộng dim/tag) lệch trong ngưỡng, và không còn nét lẻ chưa ghép cặp |
| Tê, chuyển hướng nhận bằng hình học | Đã xem ảnh **từng** vị trí |
| Bảo ôn, vật liệu, kiểu nối, hãng | Chỉ khi bản vẽ hoặc thuyết minh ghi rõ; nếu không thì để trống ô và để vàng |

Đo hình học một mình (một phương pháp) thì **không** được tick xanh, dù số trông hợp lý.
Script: `checklist_excel.py` (đọc file khai JSON đặt ngoài repo, sửa tại chỗ từng ô, không tạo lại file).

## 6. Điều dự án có thể chỉnh

- Thứ tự nhóm trong `nhom_boc` (khai theo hệ).
- Ngưỡng lệch trong B5 (`nguong_phan_tram`).
- Mức mịn của lưới ô (`so_o_luoi`).

Không chỉnh: danh sách bước và điều kiện đạt trong `quy-trinh-boc.json`. Thấy cần đổi thì đổi ở bản chung qua PR.
