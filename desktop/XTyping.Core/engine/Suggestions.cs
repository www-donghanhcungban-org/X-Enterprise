using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace XTyping
{
    internal sealed class Choices
    {
        public readonly List<string> Vi = new List<string>();
    }
    internal sealed partial class Bilingual
    {
        // Prefer attested readings to generated tones. For unknown names keep
        // the original spelling available, without learning a history.
        static readonly string[] Common = (@"tôi tới tối tội tỏi tồi toi tơi
            bạn bàn bán bản ban bận bắn bền bến bên bèn bẻ bể bế bè bé be
            ma má mà mả mã mạ mắt mặt mất mát mật mây máy may mấy mai mãi mái
            tôi tư từ tự tử tứ từ tủ tờ tơ tớ tự do đỏ đó đỗ độ đồ đô đò dò đổ
            tiếng tiện tiên tiền tiến tiễn tên tin tính tình tỉnh tĩnh tinh tịnh
            việt viết việc việt vết vệt về vẻ vẽ vé ve vì vị ví vi với vội vào
            gõ gỗ go gò gỡ gó gộ gạo gái gặp gửi giữ giờ gió giới giỏi giữa giá
            người nước được đường đương đúng dùng dừng dựng đứng đừng dương dưỡng
            yêu yếu yêu cầu cần cần cân cẩn căn cắn cận của cửa cứ cũ chữ chứ
            làm lắm lâm lầm lạm lạ là lá lả lại lai lái loại lời lối lỗi lợi
            ăn ấn an ẩn án anh ảnh ánh anh ạnh âm ấm ầm an em êm ép ít nó
            xin xịn xinh xưa xứ xong xuống sửa sữa sự sử sẽ sau sáu sao sáo
            chào cháo chảo chao trao trả trà chọn cho chó chỗ chờ chơi chưa
            có cô cỏ cơ cỡ cờ còn con cơn cám cảm cấm cam cao cả cái các cách
            không khổ khó khóa khoá kho khô khi khác khách khối không khí
            được đầu đâu dấu đấu đau dầu đậu đặt đất đắt đặt đi điện điểm để đề
            đang đáng đăng đắng dạng dẫn dân dần dài dạy đây đầy đấy đêm
            một mỗi mời mới mọi môi mở mẫu mềm mình mạnh muốn mua mùa màu
            nay này nãy ngày ngay ngoài ngồi người nguyễn nguyện ngữ nghe
            nhà nhận nhất nhiều nhìn như nhờ những nào nơi nữa nên nếu năm nam
            học họ học hỏi hội hơi hồi họa hòa hoà hoa hóa hoá hoàn hoàng
            hệ hỗ hai hay hãy hay hơn hiệu hiện hiểu hạnh hẹn hàng hành
            trên trong trường trước theo thì thiết thật thế thể thời thầy
            thư thử thứ thường thương thượng thông tháng thấy thêm thành
            phần phải phòng phố phẩm phím phần phép pháp phát phương
            bộ bỏ bờ bố bò bốn biết bình bằng bảo bài báo bao bao buổi buồn
            và vẫn vấn văn vào vậy vận về vui vậy vâng vô vợ vùng
            ra rất rồi rằng rồi sao sáng số sổ sở sinh sống sau sản
            tại tay tạo tải tăng tất tại tìm tiếp tục tôi tiếng tình tốt
            toàn toán toàn tuần tuấn tuyến luyện luyện liền liên liệu lựa
            luôn lâu lên lúc lý lý lại lớn lịch lực làm lệnh lượng lưu
            ứng dụng dịch dự án dữ liệu xây dựng tạo xóa xoá chỉnh chuyển
            quy quý quỹ quát quá quả quà quận quốc quản quan quanh quyết quyền
            điều chỉnh chế độ nhận diện kiểu gõ bảng mã đổi dạng dùng thử
            hai từ tự tựa tủ tươi tưới tư tưởng tương thường chứa chuyển
            phòng cháy ống gió quạt thang cấp thoát nước tầng hầm khối lượng
            bản vẽ tính tổng hợp chứng kiểm tra chi tiết thiết bị công trình
            thiết kế dự án cài đặt cài đặt hình ảnh trạng thái công nghệ
            không gian máy tính phần mềm hỗ trợ ngoại tuyến đọc in gửi nhận
            sẵn sàng hoàn thiện kiếm tìm ngôn ngữ đánh dấu chính tả bằng
            tiền giờ phút chiều tối sáng xin chào cảm ơn hẹn gặp lại Việt Nam")
            .ToLowerInvariant().Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct().ToArray();
        static readonly ILookup<string,string> Folded = Common.ToLookup(Fold);
        static string Fold(string word)
        {
            var result = new StringBuilder();
            foreach (char c in word.ToLowerInvariant().Normalize(NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                    result.Append(c == 'đ' ? 'd' : c);
            return result.ToString();
        }
        static string Untone(string word)
        {
            var result = new StringBuilder();
            foreach (char c in word)
            {
                string row = Telex.Forms.FirstOrDefault(r => r.IndexOf(c) >= 0);
                result.Append(row == null ? c : row[0]);
            }
            return result.ToString();
        }
        static bool Near(string a, string b)
        {
            if (Math.Abs(a.Length - b.Length) > 1 || a.Length < 2 || b.Length < 2) return false;
            if (a.Length < b.Length) return Near(b,a);
            int i = 0;
            while (i < b.Length && a[i] == b[i]) ++i;
            if (i == b.Length) return a.Length != b.Length;
            if (a.Length != b.Length) return a.Substring(i + 1) == b.Substring(i);
            return a.Substring(i + 1) == b.Substring(i + 1) ||
                (i + 1 < a.Length && a[i] == b[i + 1] && a[i + 1] == b[i] && a.Substring(i + 2) == b.Substring(i + 2));
        }

        public Choices Suggest(string word, Choices supplemental = null)
        {
            var choices = new Choices();
            if (string.IsNullOrWhiteSpace(word) || word.Length > 32) return choices;
            string original = word.Normalize(), low = original.ToLowerInvariant();
            string folded = Fold(low);
            if (!Ascii.IsMatch(folded)) return choices;
            void Add(List<string> target, string value)
            {
                if (string.IsNullOrEmpty(value) || target.Count >= 6) return;
                string item = MatchCase(original,value);
                if (!item.Equals(original, StringComparison.OrdinalIgnoreCase) && !target.Contains(item)) target.Add(item);
            }
            void Vi(string value) => Add(choices.Vi,value);
            string parsed = Ascii.IsMatch(low) ? Telex.Compose(low,Modern) : low;
            if (custom.TryGetValue(low, out string customWord)) Vi(customWord);
            if (Telex.Valid(parsed)) Vi(parsed);
            if (supplemental != null)
                foreach (var suggestion in supplemental.Vi) Vi(suggestion);
            string root = Telex.Valid(parsed) ? Fold(parsed) : folded;
            foreach (string item in Folded[root]) Vi(item);
            if (root != folded) foreach (string item in Folded[folded]) Vi(item);
            if (Telex.Valid(parsed))
            {
                string plain = Untone(parsed);
                Vi(plain);
                foreach (char mark in "sfrxj")
                {
                    string formed = Telex.Accent(plain, mark, Modern);
                    if (Telex.Valid(formed)) Vi(formed);
                }
            }
            if (choices.Vi.Count < 3)
                foreach (string item in Common.Where(w => Near(root,Fold(w))).Take(6)) Vi(item);
            return choices;
        }
    }
}
