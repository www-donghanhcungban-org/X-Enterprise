# Bằng chứng: `layer_set` và `entity_delete` của add-in riêng 0.3.0 (2026-12-19)

Môi trường như `ghi-addin-rieng.md`: AutoCAD 2026 thật, bản sao `T053-ban-sao.dwg` (không lưu), gọi thẳng `POST /execute`.

## `layer_set`

- Tạo layer thử (màu 2), đổi `isOff=true, isLocked=true, colorIndex=6` → `layers` đọc lại đúng; đổi tiếp
  `isOff=false, isLocked=false, isFrozen=true` → đọc lại đúng (màu giữ 6).
- Từ chối: không trường nào (`E-LAYER-NOOP`), layer không có (`E-LAYER-MISSING`), layer xref `A|B` (`E-LAYER-XREF`),
  đóng băng layer hiện hành (`E-LAYER-CURRENT`).

## `entity_delete`

- Xoá 2 handle chữ: `stats.totalEntities` 65 170 → (preview không đổi) → 65 168 sau commit.
- Từ chối cả lệnh, chưa xoá gì: có handle không tồn tại, mảng rỗng, mảng 501 phần tử, xoá lại handle đã xoá, phần tử ở layer khoá.

## Chưa kiểm

Qua hub (`cad_preview`/`cad_commit`) cho hai lệnh mới — hub chọn bridge theo tên lệnh nên đường đi giống `layer_create` đã
kiểm ở `ghi-addin-rieng.md`; hoàn tác (UNDO) sau xoá; xoá phần tử trong block/khung nhìn paper space (chỉ thử model space).
