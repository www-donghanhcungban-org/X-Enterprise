#nullable disable
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace XMEP.Issue
{
    /// <summary>Hạn chờ tính từ lần có tiến độ gần nhất, không tính từ lúc bắt đầu.</summary>
    public sealed class HanTienDo
    {
        readonly TimeSpan _han;
        long _tienDo = long.MinValue;
        TimeSpan _luc;

        public HanTienDo(TimeSpan han) { _han = han; }

        /// <summary>Ghi nhận mức tiến độ tại thời điểm <paramref name="luc"/>. Trả true khi mức này đứng yên quá hạn.</summary>
        public bool QuaHan(long tienDo, TimeSpan luc)
        {
            if (tienDo == _tienDo) return luc - _luc > _han;
            _tienDo = tienDo;
            _luc = luc;
            return false;
        }
    }

    /// <summary>
    /// Tiến trình AutoCAD nền chờ Revit đưa Sheet kế tiếp. Revit có thể xuất một PDF lớn lâu hơn mọi hạn cố định,
    /// nên chỉ thôi chờ khi Revit đã thoát. Bản gọi cũ không gửi số tiến trình thì giữ hạn tám phút.
    /// </summary>
    public sealed class ChoRevit : IDisposable
    {
        public const string Bien = "XMEP_REVIT_PID";
        static readonly TimeSpan HanCu = TimeSpan.FromMinutes(8);
        readonly Process _chu;
        readonly bool _daThoat;
        readonly bool _biet;

        public ChoRevit(string pid)
        {
            _biet = int.TryParse(pid, NumberStyles.None, CultureInfo.InvariantCulture, out var so);
            if (!_biet) return;
            try { _chu = Process.GetProcessById(so); }
            catch (ArgumentException) { _daThoat = true; }
        }

        public bool Thoi(TimeSpan daCho)
        {
            if (!_biet) return daCho > HanCu;
            if (_daThoat) return true;
            try { return _chu.HasExited; }
            catch (Win32Exception) { return daCho > HanCu; }
        }

        public void Dispose() => _chu?.Dispose();
    }

    /// <summary>Dọn thư mục trung gian QA_* của các lượt xuất cũ. Chỉ xóa thư mục đúng mẫu tên do X-MEP tạo.</summary>
    public static class DonQA
    {
        public const int SoNgayGiu = 14;
        static readonly Regex Mau = new Regex(@"^QA_(\d{8}_\d{6}_\d{3})_[0-9a-f]{5}$", RegexOptions.CultureInvariant);

        /// <summary>Trả số thư mục đã xóa. Thư mục đang bị giữ thì để lại cho lượt sau.</summary>
        public static int Chay(string goc, DateTime luc)
        {
            int xoa = 0;
            if (!Directory.Exists(goc)) return 0;
            foreach (var dir in Directory.GetDirectories(goc, "QA_*"))
            {
                var m = Mau.Match(Path.GetFileName(dir));
                if (!m.Success || !DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMdd_HHmmss_fff",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var tao)) continue;
                try
                {
                    // Người dùng mở lại hồ sơ rồi ghi thêm tệp thì tính theo lần ghi đó.
                    var ghi = Directory.GetLastWriteTime(dir);
                    if ((luc - (ghi > tao ? ghi : tao)).TotalDays <= SoNgayGiu) continue;
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
                    Directory.Delete(dir, true);
                    xoa++;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return xoa;
        }
    }
}
