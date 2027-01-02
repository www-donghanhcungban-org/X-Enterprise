---
status: accepted
implementation-status: done
date: 2027-01-02
---

# ADR-0013 · Kho hồ sơ tên x-workspaces, tab mở nhanh nằm trong kho

Sửa đổi [ADR-0011](0011-x-data.md). Những điểm không nêu ở đây giữ nguyên.

## Bối cảnh

Chủ dự án yêu cầu thay X-Data bằng `x-workspaces`, dùng ngay thư mục đã có trong dự án (`projects`, `office`, `temp`), và mở nhanh được thư mục con thành tab. Dữ liệu người dùng mở trong ứng dụng phải nằm trong kho này. ADR-0011 chỉ nhận thư mục trống, từ chối mọi vị trí bên trong kho mã Git, và so tên `Projects`, `Office` đúng chữ hoa.

## Quyết định

1. **Tên.** Kho mới luôn tên `x-workspaces`, giao diện và thông báo dùng tên này. Kho đã đăng ký dưới tên `X-Data` vẫn mở được. Tệp `%LOCALAPPDATA%\X-Enterprise\XData\xdata-location.json` giữ nguyên tên và định dạng. Muốn đổi tên thư mục cũ thì đổi trong Windows rồi dùng **Kết nối lại**. Định danh thư mục phải khớp. Không lồng kho trong thư mục mang một trong hai tên.
2. **Dùng lại thư mục đang có.** `x-workspaces` đã có `projects` hoặc `office` là thư mục thật thì được nhận nguyên trạng. Ứng dụng không chuyển, đổi tên hay xóa gì, chỉ tạo thư mục con còn thiếu sau khi người dùng xác nhận. Thư mục có dữ liệu khác vẫn bị từ chối.
3. **Chữ hoa thường.** Chỉ tên khu vực ở cấp đầu (`Projects`, `Office`, `Library`, `Exports`) không phân biệt hoa thường. Các cấp dưới vẫn so đúng tên trong danh sách.
4. **Nội dung mở được.** Người dùng chỉ thấy bốn khu vực trên. `Models`, `Knowledge`, `Temp` và `Backups` vẫn khóa.
5. **Kho trong kho mã Git.** Không tạo kho mới trong kho mã. Thư mục hồ sơ đã nằm sẵn ở đó thì nhận được, kèm cảnh báo trước khi xác nhận.
6. **Tab mở nhanh.** Dùng lại ghim và tab sẵn có. Tab mở từ một thư mục trong kho lấy thư mục đó làm gốc: nút Lên, thanh địa chỉ, lịch sử và tìm sâu không ra ngoài. Gốc tab được lưu cạnh danh sách tab. Không giới hạn số tab. Chỉ tab đang hiện mới đọc ổ đĩa. Bỏ ghim không xóa gì trên đĩa. Thư mục tạm mất thì mục vẫn còn, bấm vào mới báo.

Gốc tab là cách sắp xếp chỗ làm việc, không phải quyền truy cập. Ranh giới bảo vệ vẫn là kho và được kiểm ở mỗi lần đọc ghi.

Không làm liên kết tới thư mục ngoài kho. Ứng dụng không có gốc duyệt thứ hai. Bản sao riêng trong `xdata-imports` và thư mục Video của Studio giữ như trước.

## Phương án đã loại

| Phương án | Lý do loại |
|---|---|
| Gốc thứ hai trỏ tới thư mục ngoài kho | Chủ dự án làm rõ chỉ cần thư mục con trong kho. Thêm một đường truy cập phải bảo vệ |
| Đổi tên `projects` thành `Projects` khi nhận thư mục cũ | Đụng vào thư mục của người dùng chỉ để hợp với mã |
| Nới `xdata.overlaps` để hub đọc được kho mã chứa kho | Lộ tên và nội dung hồ sơ qua `git status` và ảnh chụp nhánh |

## Hệ quả

- **Đặt kho bên trong một clone Git thì hub từ chối công cụ đọc repo và chụp nhánh của chính clone đó**, kể cả khi hồ sơ nằm trong `.gitignore`. `xdata.overlaps` trả đúng khi thư mục này chứa thư mục kia theo chiều nào cũng vậy. Bài `test_clone_that_holds_the_vault_is_closed_to_repository_tools` xác nhận, clone nằm cạnh vẫn đọc được. Muốn dùng lại công cụ đó, làm việc ở worktree cùng cấp hoặc chuyển kho ra ngoài clone rồi **Kết nối lại**.
- `git clean -fdx` hoặc xóa clone sẽ xóa luôn hồ sơ. Cần bản sao lưu ngoài Git.
- Đổi vị trí kho tăng thế hệ, nên các phạm vi bộ nhớ đã gắn với vị trí cũ phải chuyển theo [RUNBOOK](../ops/RUNBOOK.md).
- `.gitignore` bỏ qua toàn bộ `x-workspaces/` trừ hai README, và bỏ qua cả `workspaces/` để clone chưa đổi tên không lộ hồ sơ.

## Bổ sung 02/01/2027

Các quyết định trên giữ nguyên. Mục này thêm cách dùng an toàn.

- **Kho đang tên `X-Data` thì nên giữ nguyên tên.** Đổi tên rồi **Kết nối lại** (điểm 1) tăng thế hệ kho, nên mọi phạm vi nhớ `office` và `projects/<mã>` đã gắn bị khóa. Hiện chưa có lệnh chuyển phạm vi. Chỉ đổi tên khi chưa dùng bộ nhớ dự án hoặc đã lưu nội dung theo [RUNBOOK](../ops/RUNBOOK.md).
- **`git clean -fd` cũng có thể xóa hồ sơ**, không chỉ `-fdx`. `.gitignore` đổi theo commit đang checkout: về commit cũ chưa có dòng che thì hồ sơ thành tệp lạ, `git add -A` đưa vào git và `git clean -fd` xóa mất. Thêm dòng `/x-workspaces/` vào `.git/info/exclude` của clone để che ở mọi commit (`scripts/setup_windows.py` tự thêm). Dòng này không chặn được `git clean -fdx`.
- Lệnh `quy_uoc_mep.py tao` nhận `x-workspaces/projects/<mã>` trong clone khi git bỏ qua thư mục đó.

## Đường lùi

Bản ứng dụng trước chỉ đọc kho tên `X-Data`. Trước khi quay lui, đổi lại tên thư mục và sửa `Path` theo bản sao cấu hình đã lưu. Dữ liệu trong kho không đổi định dạng.
