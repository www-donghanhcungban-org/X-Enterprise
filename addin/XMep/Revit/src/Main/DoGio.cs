using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// Đo thời gian từng bước + số đếm của một lần chạy lệnh. Ghi chung vào dòng nhật ký của lệnh, để biết bước nào chậm
    /// (nhờ kiểu đo này mới tìm ra v1 mất 5 s tạo view 3D mỗi lần chạy giá trục đứng).
    /// </summary>
    public sealed class DoGio
    {
        readonly Stopwatch _tong = Stopwatch.StartNew();
        readonly Stopwatch _buoc = Stopwatch.StartNew();
        readonly List<KeyValuePair<string, string>> _ds = new List<KeyValuePair<string, string>>();
        string _tenBuoc;

        /// <summary>Kết thúc bước đang đo (nếu có) và bắt đầu bước mới.</summary>
        public void Buoc(string ten)
        {
            KetThucBuoc();
            _tenBuoc = ten;
            _buoc.Restart();
        }

        /// <summary>Ghi một số đếm / giá trị (vd "số lần lưu" = 1).</summary>
        public void Ghi(string ten, object giaTri) => _ds.Add(new KeyValuePair<string, string>(ten, System.Convert.ToString(giaTri, CultureInfo.InvariantCulture)));

        public long TongMs => _tong.ElapsedMilliseconds;

        readonly Dictionary<string, System.TimeSpan> _cong = new Dictionary<string, System.TimeSpan>();
        readonly List<string> _thuTuCong = new List<string>();

        /// <summary>Cộng dồn thời gian một việc lặp nhiều lần (vd "lưu" mỗi lô) — ghi một số tổng ở cuối nhật ký.</summary>
        public void Cong(string ten, System.TimeSpan t)
        {
            if (!_cong.ContainsKey(ten)) { _cong[ten] = System.TimeSpan.Zero; _thuTuCong.Add(ten); }
            _cong[ten] += t;
        }

        public string TomTat()
        {
            KetThucBuoc();
            var cong = _thuTuCong.Select(k => new KeyValuePair<string, string>("Σ " + k, (long)_cong[k].TotalMilliseconds + " ms"));
            return string.Join(", ", _ds.Concat(cong).Select(kv => kv.Key + "=" + kv.Value));
        }

        void KetThucBuoc()
        {
            if (_tenBuoc == null) return;
            _ds.Add(new KeyValuePair<string, string>(_tenBuoc, _buoc.ElapsedMilliseconds + " ms"));
            _tenBuoc = null;
        }
    }
}
