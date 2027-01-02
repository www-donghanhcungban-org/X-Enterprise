# Quy ước MEP: chung và riêng theo dự án

Bộ quy ước chung cho mọi dự án MEP, cùng cách để từng dự án kế thừa hoặc sao chép phần chung rồi ghi thêm phần
riêng. Không cần AutoCAD, chỉ cần Python từ 3.9.

| Thư mục / file | Vai trò |
|---|---|
| `chung/QUY-UOC.md` | Quy ước chung: cách đặt tên, block, nhận diện, bóc khối lượng. **Đọc trước.** |
| `chung/QUY-TRINH-BOC-KL.md`, `chung/quy-trinh-boc.json` | Quy trình bóc 6 bước (B0–B5) có cổng kiểm và bằng chứng ảnh. |
| `chung/he-thong.json` | Mã hệ (`OG`, `NN`, `OD` đang dùng; `CN`, `TN`, `CC`, `DI` giữ chỗ). |
| `chung/loai-phu-kien.json` | Mã loại phụ kiện, đơn vị, kiểu cỡ. |
| `chung/thu-vien-hvac.json` | Từ vựng nhận diện: tên block hay gặp (tiếng Anh, viết tắt) → loại; bảng thuật ngữ Anh–Việt. |
| `../../src/xmcp/data/kho_block_mep/quy-tac.json` | Quy tắc nhận diện phụ kiện (phần chung, máy đọc). |
| `../../src/xmcp/data/kho_block_mep/danh-muc.json`, `KHO-BLOCK-MEP.dwg` | Danh mục và kho block. |
| `mau/du-an.sample.json`, `mau/DU-AN.sample.md` | Mẫu quy ước riêng của dự án. |
| `quy_uoc_mep.py` | Tạo quy ước dự án, gộp quy tắc, kiểm tên. |

## Mô hình

```
chung/ + kho_block_mep/quy-tac.json     (trong repo, dùng cho mọi dự án)
        │
        ├── kế thừa ──► <thư mục dự án>/du-an.json  + <MÃ>.md      (chỉ ghi phần khác)
        └── sao chép ─► <thư mục dự án>/quy-uoc-chung-<mã phiên bản>/ + du-an.json
```

Dữ liệu dự án **không được vào git**: repo là public, còn tên dự án, cao độ tầng và khối lượng là dữ liệu thật.
Lệnh `tao` từ chối thư mục nằm trong một kho git. Ngoại lệ duy nhất là `x-workspaces/projects/<mã>` của clone
([ADR-0013](../../docs/adr/0013-x-workspaces.md)), khi thư mục thật nằm ở đó và git bỏ qua mọi tệp sắp tạo.

## Tạo quy ước cho dự án mới

```powershell
python tools\quy-uoc-mep\quy_uoc_mep.py tao --ma DA01 --dich D:\DuAn\DA01
```

Tạo ra trong thư mục dự án:

- `du-an.json`: phần máy đọc (mã hệ dùng, cao độ tầng, quy ước riêng, `ghi_de`).
- `DA01.md`: phần người đọc, theo mẫu (cao độ tầng, thư mục, layer nguồn, quy ước bóc đã chốt).

Hai chế độ:

- **Kế thừa** (mặc định, `--che-do ke-thua`): dự án tham chiếu bản chung trong repo. Chung được cập nhật thì dự án
  nhận được khi chạy lại. Hợp với dự án đang làm.
- **Sao chép** (`--che-do sao-chep`): chụp bản chung vào `quy-uoc-chung-<mã>` trong thư mục dự án. Hợp với dự án
  đã giao hoặc cần cố định kết quả. Mã phiên bản (12 ký tự) cho biết đã chụp từ bản chung nào.

## Ghi phần riêng

Trong `du-an.json`, khóa `ghi_de.quy_tac` được trộn lên `quy-tac.json` chung:

| Cú pháp | Tác dụng |
|---|---|
| `"lop_ong": {"LAYER-RIENG": "OD"}` | Trộn sâu: thêm hoặc đổi từng khóa. |
| `"+bo_qua": ["TÊN BLOCK"]` | Nối thêm vào danh sách, bỏ trùng. |
| `"-theo_ten": ["GIAM"]` | Bỏ khóa khỏi từ điển (hoặc phần tử khỏi danh sách). |
| `"khóa": giá trị` | Thay hẳn giá trị cũ. |

Ví dụ hay gặp: dự án có tên layer ống đồng khác thì thêm vào `lop_ong`; có block gốc đặt tên khác thì thêm vào
`theo_ten` với tên layer theo quy ước.

Xem kết quả sau khi gộp và kiểm tên:

```powershell
python tools\quy-uoc-mep\quy_uoc_mep.py gop --du-an D:\DuAn\DA01\du-an.json
python tools\quy-uoc-mep\quy_uoc_mep.py kiem --du-an D:\DuAn\DA01\du-an.json
```

`kiem` báo: khóa lạ, thiếu `ma_du_an`/`ke_thua`, hệ không có trong `he-thong.json`, tên layer sai quy ước, thư mục
chung không tồn tại. Không có `--du-an` thì kiểm chính bản chung (tên hệ, tên loại, mọi layer trong danh mục kho).

## Dùng khi nhận diện phụ kiện

```powershell
python tools\kho-block-mep\nhan_dien_phu_kien.py --du-an D:\DuAn\DA01\du-an.json
```

Script đọc quy tắc đã gộp. Lệnh chạy thử là mặc định; thêm `--apply` mới đổi layer (xem README của kho block).

Cuối kết quả chạy thử, script liệt kê các tên block chưa phân loại được, kèm **gợi ý** từ `thu-vien-hvac.json`
(ví dụ `UPVC_2-2_Y` → `NN-PK-TE-CHECH`). Gợi ý chỉ theo tên; muốn dùng thì thêm vào `theo_ten` trong `ghi_de`
của dự án sau khi kiểm bằng ảnh.

## Cổng kiểm trước khi bóc

Chưa bóc khối lượng khi chưa qua đủ các bước (layer, nhân bản từng hệ, vẽ lại và đối chiếu); mỗi bước ghi số liệu và
ảnh bằng chứng:

```powershell
python tools\quy-uoc-mep\quy_uoc_mep.py tien-do --du-an D:\DuAn\DA01\du-an.json --dwg "D:\DuAn\DA01\ban-ve.dwg"
python tools\quy-uoc-mep\quy_uoc_mep.py cong --du-an D:\DuAn\DA01\du-an.json --he OG --buoc B4
```

Quy trình đầy đủ, các lệnh `xong`, `xong-nhom` và danh sách bẫy: `chung/QUY-TRINH-BOC-KL.md`.

`checklist_excel.py` thêm cột Kiểm tra vào bảng Excel: dòng đã đối chiếu 100% tick xanh, còn lại tô vàng chờ người xác nhận.

## Thư viện HVAC bên ngoài

Thư viện block HVAC bên thứ ba (4 file DWG, 2021) được đọc để lấy **tên** và chú giải, đưa vào
`thu-vien-hvac.json`. File DWG gốc không nằm trong repo: chưa rõ bản quyền và nặng khoảng 36 MB. Muốn thêm thư
viện khác thì đọc tên block rồi bổ sung dòng vào `ten_block`; `kiem` sẽ báo regex hỏng hoặc loại không tồn tại.

## Cập nhật bản chung

Sửa `chung/` hoặc `quy-tac.json` qua PR, kèm `python tools\quy-uoc-mep\quy_uoc_mep.py kiem` và test:

```powershell
python -m unittest discover -s tests -t . -p "test_quy_uoc_mep.py"
```

Dự án nào cần khác thì ghi đè trong `du-an.json`, không sửa bản chung.

## Nguồn

Chép từ `tools/quy-uoc-mep/` của repo Dhcb-Tools, commit `2b6ef74`, cùng tác giả, giấy phép Apache-2.0 (`LICENSE-Apache-2.0`). Từ ngày 2027-01-02 bản trong repo này là bản duy nhất được duy trì.
