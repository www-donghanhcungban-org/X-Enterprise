# X-Enterprise · rà thay đổi ngày 27/12/2026

Mốc `4b970fc`. Phạm vi gồm thay đổi từ đợt 26/12 và các luồng liên quan trên Desktop. [Sổ](AUDIT-STATUS.md) có 2 phát hiện cam và 3 xanh mới. Kế hoạch D-046 giữ một PR #162, không thêm phụ thuộc.

1. Giữ MP4 đã hoàn thành. Chỉ hiện dự án sau khi xác thực. Khi dừng, dọn đúng vùng tạm của lượt xuất. Hai lượt rà độc lập thấy mock kết thúc tiến trình ngay sau copy bỏ qua dọn dẹp ở Python.
2. Giữ cảnh báo bên cạnh kết quả, thử lại từ MP4, bảo toàn Hoàn tác và tab hiện tại. Kiểm bằng giao diện hẹp, bàn phím và hai chủ đề.
3. Kiểm CLI trước khi chép. Đích là 0 lần chép khi thiếu công cụ, so với 1 lần ở mốc gốc. Từ chối bảng hình chỉ có chữ ký. Kiểm lại bằng phim thật ngoài Git.

## Đối chiếu nguồn

- [Windows InfoBar](https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/infobar) và [tiến độ](https://learn.microsoft.com/en-us/windows/apps/design/controls/progress-controls) hướng dẫn giữ lỗi có hành động tại chỗ và tránh phần trăm giả. Dùng điều khiển Avalonia sẵn có theo [accessibility](https://docs.avaloniaui.net/docs/app-development/accessibility) và [kiểm thử headless](https://docs.avaloniaui.net/docs/testing/setting-up-the-headless-platform).
- [Bloodshot](https://github.com/anomalyco/bloodshot#install) có bản Linux. [Python tempfile](https://docs.python.org/3/library/tempfile.html) hỗ trợ thư mục tạm theo ngữ cảnh. Khi Windows kết thúc tiến trình, phần dọn phải có chủ ở tiến trình cha.
- [Pillow ImageMath](https://github.com/advisories/GHSA-rr9w-vmjp-9cg9) chưa có bản vá được công bố. Không đổi ngoại lệ. Bốn cảnh báo Torch vẫn ghi 2.8 dù cả hai tệp khóa ghim 2.16.

## Bằng chứng và giới hạn

`xt.py audit plan` nhận 621 tệp. Rà thêm Avalonia và SQLite do công cụ nhận diện thiếu. `blueprint-status BLUEPRINT.md` còn 0 MUST mở, 10 mục đạt thiếu lệnh. `ci-check` đạt 8 workflow. `progress-check` đạt. `doctor --json` gọi nhầm Bash của WSL trên Windows, `python scripts/check_project.py --framework doctor` dùng Git Bash đạt với cảnh báo L3. 10 kiểm tra CI ở mốc gốc đạt.

Giữ mốc cũ cho nhóm chưa rà đủ. Chưa kiểm máy CAD, Narrator, toàn bộ lịch sử bí mật hay ký phát hành. Chưa có ngân sách tốc độ trong xt.yaml. Không suy diễn thời gian tăng tốc từ số lần chép.
