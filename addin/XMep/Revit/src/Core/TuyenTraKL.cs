using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace XMEP.Core.KhoiLuong
{
    /// <summary>Thông tin tra cứu một mục KL từ tên, cỡ ống hoặc phần tử Revit.</summary>
    public sealed class TuyenTraKL
    {
        readonly string _vietTat, _he, _co;
        readonly string _duLieuTra;
        public MucKL Muc { get; }
        public HashSet<long> PhanTu { get; }
        public string TieuDe => string.IsNullOrEmpty(_vietTat) || (Muc.Ten ?? "").IndexOf(_vietTat, StringComparison.OrdinalIgnoreCase) >= 0
            ? Muc.Ten : _vietTat + " · " + Muc.Ten;
        public string ChiTiet => string.Join(" · ", new[]
        {
            _he != Muc.Ten ? _he : null,
            _co,
            Muc.Dong.Count + " dòng",
        }.Where(s => !string.IsNullOrWhiteSpace(s)));

        TuyenTraKL(MucKL muc, IReadOnlyDictionary<long, NutKL> nut)
        {
            Muc = muc;
            PhanTu = new HashSet<long>(muc.IdTuyen.Concat(muc.Dong.SelectMany(d => d.Ids)));
            var thuocTuyen = PhanTu.Where(nut.ContainsKey).Select(id => nut[id]).ToList();
            var ong = thuocTuyen.Where(n => n.Loai == LoaiNutKL.Ong)
                .OrderByDescending(n => n.HinhOng == HinhCong.Tron ? Math.PI * n.DuongKinhMm * n.DuongKinhMm / 4 : n.RongMm * n.CaoMm)
                .ThenBy(n => n.Id).ToList();
            _vietTat = ong.Select(n => string.IsNullOrWhiteSpace(n.VietTatHe) ? n.VietTatLoaiHe : n.VietTatHe).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
            _he = ong.Select(n => n.TenHe).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
            _co = ong.Select(CoOng).FirstOrDefault(s => s != null);
            var diemDung = thuocTuyen.SelectMany(n => n.Cong).Select(c => c.Doi?.Chu)
                .Where(n => n != null && n.LaDung).Distinct().ToList();
            PhanTu.UnionWith(diemDung.Select(n => n.Id));
            _duLieuTra = ChuanHoa(string.Join(" ", ong.SelectMany(n => new[] { n.VietTatHe, n.VietTatLoaiHe, n.TenHe, CoOng(n) })
                .Concat(diemDung.Select(n => n.TenThietBi)).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct()));
        }

        public static List<TuyenTraKL> Lap(IEnumerable<MucKL> muc, IEnumerable<NutKL> nut)
        {
            var theoId = nut.ToDictionary(n => n.Id);
            return muc.Select(m => new TuyenTraKL(m, theoId)).ToList();
        }

        public bool Khop(string tuKhoa)
        {
            string duLieu = ChuanHoa(Muc.Ten) + " " + _duLieuTra;
            return ChuanHoa(tuKhoa).Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
                .All(t => duLieu.IndexOf(t, StringComparison.Ordinal) >= 0);
        }

        static string CoOng(NutKL n)
        {
            if (n.HinhOng == HinhCong.Tron) return n.DuongKinhMm > 0 ? "Ø" + MoTaKL.So(n.DuongKinhMm) : null;
            return n.RongMm > 0 && n.CaoMm > 0 ? MoTaKL.So(n.RongMm) + "×" + MoTaKL.So(n.CaoMm) : null;
        }

        static string ChuanHoa(string s)
        {
            var kq = new StringBuilder();
            foreach (char c in (s ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                kq.Append(c == 'đ' ? 'd' : c == '×' ? 'x' : c == 'ø' ? 'd' : c);
            }
            return kq.ToString();
        }
    }
}
