# X-Enterprise · rà thay đổi ngày 27/12/2026

Mốc `4b970fc` trên nền `1dc6086`. Phạm vi gồm thay đổi từ đợt 26/12, các luồng liên quan trên Desktop và liên kết ngoài trong tài liệu. [Sổ](AUDIT-STATUS.md) có 2 phát hiện cam và 5 xanh mới. Kế hoạch D-046 giữ một PR #162, không thêm phụ thuộc.

1. Giữ MP4 đã hoàn thành. Chỉ hiện dự án sau khi xác thực. Khi dừng, dọn đúng vùng tạm của lượt xuất. Hai lượt rà độc lập thấy mock kết thúc tiến trình ngay sau copy bỏ qua dọn dẹp ở Python.
2. Giữ cảnh báo bên cạnh kết quả, thử lại từ MP4, bảo toàn Hoàn tác và tab hiện tại. Kiểm bằng giao diện hẹp, bàn phím và hai chủ đề.
3. Kiểm CLI trước khi chép. Đích là 0 lần chép khi thiếu công cụ, so với 1 lần ở mốc gốc. Từ chối bảng hình chỉ có chữ ký. Kiểm lại bằng phim thật ngoài Git.

## Đối chiếu nguồn

- [Windows InfoBar](https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/infobar) và [tiến độ](https://learn.microsoft.com/en-us/windows/apps/design/controls/progress-controls) hướng dẫn giữ lỗi có hành động tại chỗ và tránh phần trăm giả. Dùng điều khiển Avalonia sẵn có theo [accessibility](https://docs.avaloniaui.net/docs/app-development/accessibility) và [kiểm thử headless](https://docs.avaloniaui.net/docs/testing/setting-up-the-headless-platform).
- [Bloodshot](https://github.com/anomalyco/bloodshot#install) có bản Linux. [Python tempfile](https://docs.python.org/3/library/tempfile.html) hỗ trợ thư mục tạm theo ngữ cảnh. Khi Windows kết thúc tiến trình, phần dọn phải có chủ ở tiến trình cha.
- [Pillow ImageMath](https://github.com/advisories/GHSA-rr9w-vmjp-9cg9) chưa có bản vá được công bố. Không đổi ngoại lệ. Bốn cảnh báo Torch vẫn ghi 2.8 dù cả hai tệp khóa ghim 2.16.

## Bằng chứng và giới hạn

- `.venv/Scripts/python.exe -m unittest launcher.test_bloodshot launcher.test_tutorial` đạt 35 bài. Thiếu công cụ giảm từ một lần chép xuống 0. PNG chỉ có chữ ký hoặc thiếu byte cuối đều bị từ chối. Chỉ kiểm cấu trúc đầu và cuối, chưa giải mã toàn bộ ảnh.
- Hai lần xuất thật đầu gặp WinError 32 do thư mục còn bị khóa. Giới hạn thử lại đúng lỗi này ở bước đổi tên trong 2 giây. Thử lại với Bloodshot 0.1.1 trên WSL thành công ở 360×640 và 640×360. Mỗi dự án tham chiếu tương đối tới `video.mp4`.
- `python scripts/test_desktop.py --shots .build/ux-046` kiểm dừng tiến trình Python thật khi xuất và khi thử lại, giữ MP4 và dọn bản dở. Kiểm giao diện bằng phím Space, chế độ tối và cửa sổ sáng 600 px. Khi đủ 50 tab, trang và tab hiện tại được giữ.
- Chọn lại thể loại đang vẽ làm số yêu cầu xem trước trong bài kiểm tăng từ 3 lên 4. Sau sửa vẫn là 3. Chuyển bài cùng thể loại và chọn lại sau lỗi vẫn vẽ. Thử xuất lại chỉ gọi lệnh `bloodshot`.
- Kiểm 98 URL duy nhất trên 35 tên miền trong Markdown theo phạm vi `scripts/check_links.py`. 96 trả 200 khi hỏi HEAD. Hai trang NuGet của [Avalonia](https://www.nuget.org/packages/Avalonia) và [BuildServices](https://www.nuget.org/packages/Avalonia.BuildServices) trả 404 cho HEAD, 200 cho GET. Xác minh lại một lần khi HEAD trả 404. Kiểm khả năng truy cập không xác nhận độ chính xác của từng nội dung.
- Desktop đạt 1.027 bài, bỏ qua 22. Chạy riêng `RealWindowTests` với `XE_REAL_WINDOW=1` đạt. Lõi add-in đạt 257 bài, bản Release biên dịch sạch. Kiểm dự án sau khi chuyển thư mục, so sánh từng byte MP4 và kiểm PNG bằng Pillow đều đạt.
- Một lần kiểm chung không thấy tệp báo sẵn sàng tại `tests/test_e2e_http.py:191` trong lúc chạy nhiều bộ kiểm. Chạy riêng `test_two_real_launchers_share_one_lease` đạt 10/10. Chưa xác định nguyên nhân. Giữ nguyên ngưỡng và bài kiểm.

`xt.py audit plan` nhận 621 tệp. Rà thêm Avalonia và SQLite do công cụ nhận diện thiếu. `blueprint-status BLUEPRINT.md` còn 0 MUST mở, 10 mục đạt thiếu lệnh. `ci-check` đạt 8 workflow. `progress-check` đạt. `doctor --json` gọi nhầm Bash của WSL trên Windows, `python scripts/check_project.py --framework doctor` dùng Git Bash đạt với cảnh báo L3. 10 kiểm tra CI ở mốc gốc đạt.

Giữ mốc cũ cho nhóm chưa rà đủ. Chưa kiểm máy CAD, Narrator, toàn bộ lịch sử bí mật hay ký phát hành. Chưa có ngân sách tốc độ trong xt.yaml. Không suy diễn thời gian tăng tốc từ số lần chép.
