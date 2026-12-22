using System;
using System.Collections.Generic;
using System.Linq;

namespace XTyping
{
    // Runs when a word is finished. Only a syllable that cannot exist in Vietnamese
    // is touched; a well formed syllable is never replaced, however rare it is.
    internal sealed partial class Bilingual
    {
        // Frequent syllables, most frequent first. The order ranks competing
        // candidates, so a gap here can only mean "no correction".
        static readonly string[] Frequent = @"
            và của là có không được cho một người các những trong đã với này để
            đến khi về như ra cũng nhiều làm tôi từ đó lại vào sẽ phải bị hơn
            năm nhà theo trên còn việc nhưng mà đang rất chỉ con sau ngày thì
            nên đi hai lên biết thể mình nước nếu công do cùng chúng bạn anh em
            chị ông bà họ nó ta gì nào đâu đây kia ấy thế vậy rồi chưa đều vẫn
            cả chính mới cũ lớn nhỏ cao thấp dài ngắn tốt xấu đẹp đúng sai nhanh
            chậm xa gần trước giữa ngoài dưới bên cạnh qua lúc giờ phút giây
            tuần tháng sáng trưa chiều tối đêm hôm mai nay xưa đầu cuối đời sống
            chết sinh học hành dạy hỏi nói nghe nhìn thấy xem đọc viết gửi nhận
            mua bán trả lời gọi tìm kiếm gặp chờ đợi muốn cần thích yêu ghét
            nhớ quên hiểu nghĩ tin mong giúp đỡ cảm ơn xin chào lỗi vui buồn
            giận sợ lo lắng khóc cười ăn uống ngủ nghỉ chơi chạy đứng ngồi nằm
            mở đóng bật tắt lấy đưa đặt để giữ bỏ thêm bớt tăng giảm thay đổi
            chuyển dùng tạo xóa sửa chữa lưu chọn kiểm tra thử bắt kết thúc
            tiếp tục dừng hoàn thành đạt thiện phát triển xây dựng thiết kế
            quản lý điều khiển thực hiện áp chế độ kiểu dạng loại nhóm phần
            đoạn câu chữ tiếng ngữ văn bản sách báo thư bài tập trường lớp
            thầy cô giáo viên sĩ kỹ sư bác y bệnh viện thuốc khỏe đau mệt
            tiền bạc giá đồng triệu tỷ trăm nghìn ngàn mười chín tám bảy sáu
            bốn ba nhất mỗi mọi vài mấy bao nhiêu lần lượt cái chiếc bộ tờ
            quyển cuốn đôi cặp thứ sự cuộc nỗi niềm nền ngành nghề vụ án dự
            trình quá kế hoạch chương mục tiêu nội dung thông liệu dữ máy
            tính điện thoại mạng phím gõ hình ảnh âm thanh màu sắc đỏ xanh
            vàng trắng đen tím hồng nâu xám trời đất núi sông biển rừng cây
            hoa lá quả hạt cơm gạo thịt cá rau canh trà phê sữa đường muối
            gió mưa nắng bão lũ lửa khói bụi đá cát sắt thép gỗ giấy vải
            phố đường làng xã huyện tỉnh thành quận phường khu vực miền bắc
            nam đông tây trung quốc gia dân tộc việt thế giới xã hội kinh tế
            chính trị văn hóa giáo khoa thuật nghệ lịch địa lý toán vật hóa
            pháp luật quyền lợi ích nghĩa trách nhiệm vấn đề câu đáp án giải
            quyết định đồng ý chắc chắn có lẽ thật giả đủ thiếu thừa ít đông
            vắng đầy trống rỗng nặng nhẹ cứng mềm nóng lạnh ấm mát khô ướt
            sạch bẩn mạnh yếu già trẻ giàu nghèo khó dễ đơn giản phức tạp
            quan trọng cần thiết đặc biệt bình thường khác giống nhau riêng
            chung toàn bộ tổng cộng hết luôn ngay liền vừa mãi từng bỗng
            chợt dần càng cứ hãy đừng chớ nhé nhỉ ạ à ơi ừ vâng dạ ôi chao
            hay hoặc vì nên tuy dù mặc song bởi tại nhờ giúp bằng rằng thà
            vợ chồng cha mẹ bố má cháu chú bác cậu mợ dì dượng thím anh
            trai gái đàn phụ nữ trẻ bé nhi niên thanh tuổi tên tuyến họp
            hẹn lịch trễ sớm muộn kịp xong rồi ổn tạm biệt khỏe chúc mừng
            thân mến kính trân quý khách hàng dịch sản phẩm chất lượng số
            khối bản vẽ hệ thống ống quạt thang cấp thoát tầng hầm trình
            cài đặt nhật trạng thái công cụ mềm trợ ngoại nhận diện bảng mã
            đắk lắk búk
            ".Normalize().Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();

        // Built on first use: Common lives in another partial file, so its
        // initializer is not guaranteed to have run when ours does.
        static Dictionary<string, int> ranks;
        static Dictionary<string, int> Rank => ranks ?? (ranks = MakeRank());
        static Dictionary<string, int> MakeRank()
        {
            var rank = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string word in Frequent.Concat(Common))
                if (!rank.ContainsKey(word)) rank[word] = rank.Count;
            return rank;
        }

        static readonly string[] Keyboard = { "qwertyuiop", "asdfghjkl", "zxcvbnm" };
        static bool Adjacent(char a, char b)
        {
            for (int row = 0; row < Keyboard.Length; row++)
            {
                int x = Keyboard[row].IndexOf(a);
                if (x < 0) continue;
                for (int other = 0; other < Keyboard.Length; other++)
                {
                    int y = Keyboard[other].IndexOf(b);
                    if (y < 0) continue;
                    // Each row sits about half a key to the right of the one above.
                    double gap = Math.Abs(x + row * 0.5 - (y + other * 0.5));
                    return Math.Abs(row - other) <= 1 && gap <= 1 && a != b;
                }
            }
            return false;
        }

        // Doubling a mark key is how Telex users cancel it on purpose.
        internal static bool Escaped(string low) =>
            new[] { "ss", "ff", "rr", "xx", "jj", "ww", "aaa", "eee", "ooo", "ddd" }.Any(low.Contains);

        // One slip of the fingers, ordered by how likely it is.
        static IEnumerable<Tuple<int, string>> Slips(string low)
        {
            // A key held or bounced: khoonggg. Telex pairs stay pairs.
            var squeezed = new System.Text.StringBuilder();
            foreach (char c in low)
            {
                int keep = "aeod".IndexOf(c) >= 0 ? 2 : 1;
                if (squeezed.Length < keep || squeezed[squeezed.Length - 1] != c ||
                    (keep == 2 && squeezed[squeezed.Length - 2] != c)) squeezed.Append(c);
            }
            if (squeezed.Length != low.Length) yield return Tuple.Create(1, squeezed.ToString());
            for (int i = 0; i < low.Length; i++)
            {
                bool doubled = (i > 0 && low[i - 1] == low[i]) || (i + 1 < low.Length && low[i + 1] == low[i]);
                yield return Tuple.Create(doubled ? 1 : 3, low.Remove(i, 1));
                if (i + 1 < low.Length && low[i] != low[i + 1])
                    yield return Tuple.Create(2, low.Substring(0, i) + low[i + 1] + low[i] + low.Substring(i + 2));
                for (char c = 'a'; c <= 'z'; c++)
                    if (Adjacent(low[i], c))
                        yield return Tuple.Create(4, low.Substring(0, i) + c + low.Substring(i + 1));
            }
        }

        // Returns the text that should replace a finished word, or null to keep it.
        public string Correct(string raw)
        {
            if (!AutoCorrect || raw.Length < 3 || raw.Length > 24 || !Ascii.IsMatch(raw) ||
                custom.ContainsKey(raw) || Foreign.Contains(raw))
                return null;
            // Acronyms and camelCase identifiers are deliberate.
            for (int i = 1; i < raw.Length; i++)
                if (char.IsUpper(raw[i])) return null;
            // Typed without marks (duong), to be marked later: leave it alone.
            if (Unmarked.Contains(raw)) return null;
            return Repaired(raw) ?? Restored(raw);
        }

        // Known words with every mark removed.
        static HashSet<string> unmarked;
        static HashSet<string> Unmarked => unmarked ??
            (unmarked = new HashSet<string>(Rank.Keys.Select(Fold), StringComparer.OrdinalIgnoreCase));

        // A tone or a horn on something that is not a syllable means the word
        // was never meant as Vietnamese: give the keys back.
        string Restored(string raw)
        {
            string low = raw.ToLowerInvariant();
            string composed = Telex.Compose(low, Modern);
            if (composed == low || Escaped(low) || Telex.Valid(composed) || Rank.ContainsKey(composed))
                return null;
            // Clearly Vietnamese keys with a slip, or chat spelling (zậy, kưng).
            if (low.StartsWith("dd", StringComparison.Ordinal) || low.Contains("uow")) return null;
            if ((low[0] == 'z' && Telex.Valid(Telex.Compose("v" + low.Substring(1), Modern))) ||
                (low[0] == 'k' && Telex.Valid(Telex.Compose("c" + low.Substring(1), Modern)))) return null;
            bool toned = Telex.Forms.Any(forms => composed.Any(c => forms.IndexOf(c) > 0));
            bool horned = low.IndexOf('w') >= 0 && composed.IndexOfAny("ăơư".ToCharArray()) >= 0;
            return toned || horned ? raw : null;
        }

        // The most likely single slip of the fingers.
        string Repaired(string raw)
        {
            string low = raw.ToLowerInvariant();
            string composed = Telex.Compose(low, Modern);
            if (Telex.Valid(composed) || Rank.ContainsKey(composed) || Escaped(low)) return null;
            // Without a candidate, a word (loanwords such as balô) keeps what was composed.
            if (low.IndexOfAny("aeiouy".ToCharArray()) < 0) return null;
            // f, j and z never start a Vietnamese word: treat it as a name or foreign.
            if ("fjz".IndexOf(low[0]) >= 0) return null;
            string best = null;
            int bestCost = int.MaxValue, bestRank = int.MaxValue;
            foreach (var slip in Slips(low))
            {
                if (slip.Item1 > bestCost || (slip.Item1 == 4 && low.Length < 4)) continue;
                string word = Telex.Compose(slip.Item2, Modern);
                int rank;
                if (!Telex.Valid(word) || !Rank.TryGetValue(Classic(word), out rank)) continue;
                if (slip.Item1 == bestCost && rank >= bestRank) continue;
                best = word;
                bestCost = slip.Item1;
                bestRank = rank;
            }
            return best == null ? null : MatchCase(raw, best);
        }

        // The word lists mix both tone placements; compare using either.
        string Classic(string word)
        {
            if (Rank.ContainsKey(word) || !Modern) return word;
            string plain = Untone(word);
            foreach (char mark in "sfrxj")
                if (Telex.Accent(plain, mark, true) == word) return Telex.Accent(plain, mark, false);
            return word;
        }
    }
}
