using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;

namespace XMEP.Revit.Lenh
{
    internal sealed class TuyenOngGioCad
    {
        internal const double Ft = 304.8;
        const double BatDiem = 2 / Ft;
        enum Moc { Tim, Day, Dinh }
        readonly struct CaoDo : IEquatable<CaoDo>
        {
            public readonly Moc MocDo;
            public readonly double Mm;
            public CaoDo(Moc moc, double mm) { MocDo = moc; Mm = mm; }
            public bool Equals(CaoDo other) => MocDo == other.MocDo && Math.Abs(Mm - other.Mm) < 0.01;
            public override bool Equals(object other) => other is CaoDo value && Equals(value);
            public override int GetHashCode() => (int)MocDo;
        }

        internal sealed class Doan
        {
            public string Id, Layer, LyDo, He;
            public XYZ A, B;
            public MechanicalSystemType HeRevit;
            public DuctType KieuRevit;
            public double W, H, TimMm;
            public double? TimCuoiMm;
            public bool CoCotCad, Tron;
            public double CotCuoiMm => TimCuoiMm ?? TimMm;
            public double DoDai => TimCuoiMm.HasValue ? Math.Abs(TimCuoiMm.Value - TimMm) / Ft : A.DistanceTo(B);
            public string HienCaoDo => TimCuoiMm.HasValue
                ? $"Ống đứng · tim {TimMm:+0.##;-0.##;0} → {CotCuoiMm:+0.##;-0.##;0} mm"
                : $"tim {TimMm:+0.##;-0.##;0} mm";
        }

        sealed class GanNhan
        {
            public int ChiSo;
            public (double W, double H, bool Tron)? Co;
            public CaoDo? Cot;
            public string He;
        }

        static readonly Regex CoOng = new Regex(@"(?<![\w.,])(?<w>\d+(?:[.,]\d+)?)\s*[x×*]\s*(?<h>\d+(?:[.,]\d+)?)(?![\d.,])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex CoTron = new Regex(@"(?<![\w])(?:DN|D|[Ø⌀])\s*(?<d>\d+(?:[.,]\d+)?)(?![\w.,])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex HeOng = new Regex(@"\b(SAD|RAD|EAD|FAD|PAD)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex CotOng = new Regex(@"\b(?<moc>BOD|TOP|TOD|TOS|CL|C/L|TIM|TÂM|ĐÁY|DAY|ĐỈNH|DINH)\s*[:=]?\s*(?:FFL\s*)?(?<v>[+-]?\s*\d+(?:[.,]\d+)?)\s*(?<u>mm|cm|m)?\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static double So(string s) => double.Parse(s.Replace(" ", "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture);
        static XYZ MatBang(XYZ p) => new XYZ(p.X, p.Y, 0);
        static string Text(string raw) => raw.Replace(@"\P", " ").Replace("{", "").Replace("}", "").Trim();

        static CaoDo? Cot(Match m)
        {
            if (!m.Success) return null;
            var v = So(m.Groups["v"].Value);
            var unit = m.Groups["u"].Value.ToLowerInvariant();
            if (unit == "m") v *= 1000;
            if (unit == "cm") v *= 10;
            var code = m.Groups["moc"].Value.ToUpperInvariant();
            var moc = code == "BOD" || code == "DAY" || code == "ĐÁY" ? Moc.Day
                : code == "TOP" || code == "TOD" || code == "TOS" || code == "DINH" || code == "ĐỈNH" ? Moc.Dinh : Moc.Tim;
            return new CaoDo(moc, v);
        }

        internal static Func<XYZ, XYZ> TheoLink(CadCanTuyen cad, ImportInstance link)
        {
            var transforms = new List<Transform> { link.GetTotalTransform(), link.GetTransform() };
            var cadSize = new Dictionary<int, double> { [1] = 1.0 / 12, [2] = 1, [4] = 1 / Ft, [5] = 10 / Ft, [6] = 1000 / Ft };
            var units = new[] { cadSize.TryGetValue(cad.DonVi, out var declared) ? declared : 1 / Ft, 1 / Ft, 10 / Ft, 1000 / Ft, 1.0 / 12, 1.0 }.Distinct();
            var mat = new HashSet<(long, long)>();
            (long, long) O(XYZ p) => ((long)Math.Floor(p.X / BatDiem), (long)Math.Floor(p.Y / BatDiem));
            void Nap(GeometryElement ge)
            {
                foreach (var g in ge)
                {
                    if (g is GeometryInstance gi) Nap(gi.GetInstanceGeometry());
                    else if (g is PolyLine line) foreach (var x in line.GetCoordinates()) mat.Add(O(x));
                    else if (g is Line l && l.IsBound)
                    {
                        mat.Add(O(l.GetEndPoint(0)));
                        mat.Add(O(l.GetEndPoint(1)));
                    }
                }
            }
            var ge0 = link.get_Geometry(new Options { IncludeNonVisibleObjects = true });
            if (ge0 != null)
            {
                transforms.AddRange(ge0.OfType<GeometryInstance>().Select(g => g.Transform));
                Nap(ge0);
            }

            bool Trung(XYZ p)
            {
                var (x, y) = O(p);
                for (int i = -1; i <= 1; i++)
                    for (int j = -1; j <= 1; j++)
                        if (mat.Contains((x + i, y + j))) return true;
                return false;
            }
            var sample = cad.NetThang.Where(x => x.A.DistanceTo(x.B) > 0.01).Take(50).ToArray();
            var candidates = transforms.SelectMany(t => units.Select(scale => (t, scale)))
                .GroupBy(x => (O(x.t.OfPoint(XYZ.Zero)), O(x.t.OfPoint(XYZ.BasisX * (x.scale * 1000))), O(x.t.OfPoint(XYZ.BasisY * (x.scale * 1000)))))
                .Select(g => g.First());
            var scores = candidates.Select(x => (x.t, x.scale, match: sample.Count(n =>
                Trung(x.t.OfPoint(n.A * x.scale)) && Trung(x.t.OfPoint(n.B * x.scale)))))
                .OrderByDescending(x => x.match).ToArray();
            if (sample.Length == 0 || scores[0].match < Math.Min(2, sample.Length) || (scores.Length > 1 && scores[0].match == scores[1].match))
                throw new InvalidOperationException("Chưa khớp tọa độ và đơn vị của DWG với hình học CAD link. Kiểm tra DWG gốc, Reload link và đơn vị nhập.");
            return p => scores[0].t.OfPoint(p * scores[0].scale);
        }

        internal static double? CotTimLayer(string ten, double caoOng)
        {
            var cot = CotOng.Matches(ten).Cast<Match>().Select(Cot).Where(x => x.HasValue).Select(x => x.Value).Distinct().ToArray();
            if (cot.Length != 1 || double.IsInfinity(cot[0].Mm)) return null;
            return cot[0].Mm + (cot[0].MocDo == Moc.Day ? caoOng / 2 : cot[0].MocDo == Moc.Dinh ? -caoOng / 2 : 0);
        }

        internal static (double W, double H, bool Tron)? CoLayer(string ten)
        {
            var rect = CoOng.Matches(ten);
            var tron = CoTron.Matches(ten);
            if (rect.Count == 1 && tron.Count == 0)
            {
                var w = So(rect[0].Groups["w"].Value);
                var h = So(rect[0].Groups["h"].Value);
                if (w > 0 && h > 0 && !double.IsInfinity(w) && !double.IsInfinity(h)) return (w, h, false);
            }
            if (tron.Count == 1 && rect.Count == 0)
            {
                var d = So(tron[0].Groups["d"].Value);
                if (d > 0 && !double.IsInfinity(d)) return (d, d, true);
            }
            return null;
        }

        internal static List<Doan> Lap(CadCanTuyen cad, Func<XYZ, XYZ> map, double? caoMacDinh, double khoangNhanMm)
            => LapTuyen(cad, map, caoMacDinh, khoangNhanMm, null);

        internal static List<Doan> LapTuyen(CadCanTuyen cad, Func<XYZ, XYZ> map, double? caoMacDinh, double khoangNhanMm,
            (double W, double H, bool Tron)? coMacDinh)
        {
            var ds = cad.NetThang.Select(n => new Doan { Id = n.Id, Layer = n.Layer, A = MatBang(map(n.A)), B = MatBang(map(n.B)) })
                .Where(n => n.A.DistanceTo(n.B) > 1 / Ft).ToList();
            var nhan = new List<GanNhan>();
            var canKiem = new HashSet<int>();
            double banKinh = khoangNhanMm / Ft;
            // Ghép từ điểm chèn text, chỉ nhận ứng viên có hình chiếu nằm trên đoạn tim.
            for (int k = 0; k < cad.NhanCad.Count; k++)
            {
                var txt = Text(cad.NhanCad[k].NoiDung);
                if (LaKyHieuDung(txt)) continue;
                var sizes = CoOng.Matches(txt).Cast<Match>().Select(m => (W: So(m.Groups["w"].Value), H: So(m.Groups["h"].Value), Tron: false))
                    .Concat(CoTron.Matches(txt).Cast<Match>().Select(m =>
                    {
                        var d = So(m.Groups["d"].Value);
                        return (W: d, H: d, Tron: true);
                    })).Distinct().ToArray();
                var heights = CotOng.Matches(txt).Cast<Match>().Select(Cot).Where(v => v.HasValue).Select(v => v.Value).Distinct().ToArray();
                var systems = HeOng.Matches(txt).Cast<Match>().Select(m => m.Value.ToUpperInvariant()).Distinct().ToArray();
                if (sizes.Length + heights.Length + systems.Length == 0) continue;
                var p = MatBang(map(cad.NhanCad[k].ViTri));
                var gan = ds.Select((n, id) =>
                {
                    var d = n.B - n.A;
                    double t = (p - n.A).DotProduct(d) / d.DotProduct(d);
                    return (id, d: t < 0 || t > 1 ? double.PositiveInfinity : p.DistanceTo(n.A + d * t));
                }).Where(x => x.d <= banKinh).OrderBy(x => x.d).Take(2).ToArray();

                if (gan.Length == 0) continue;
                if (gan.Length > 1 && gan[1].d - gan[0].d <= 25 / Ft)
                {
                    foreach (var g in gan) canKiem.Add(g.id);
                    continue;
                }
                if (sizes.Length > 1 || heights.Length > 1 || systems.Length > 1) { canKiem.Add(gan[0].id); continue; }
                nhan.Add(new GanNhan { ChiSo = gan[0].id, Co = sizes.Length == 1 ? sizes[0] : ((double, double, bool)?)null,
                    Cot = heights.Length == 1 ? heights[0] : (CaoDo?)null, He = systems.FirstOrDefault() });
            }

            var theo = nhan.ToLookup(n => n.ChiSo);
            for (int i = 0; i < ds.Count; i++)
            {
                var d = ds[i];
                var chu = theo[i].ToArray();
                var co = chu.Where(x => x.Co.HasValue).Select(x => x.Co.Value).Distinct().ToArray();
                if (co.Length == 0 && coMacDinh.HasValue) co = new[] { coMacDinh.Value };
                var cot = chu.Where(x => x.Cot.HasValue).Select(x => x.Cot.Value).Distinct().ToArray();
                var he = chu.Where(x => x.He != null).Select(x => x.He).Distinct().ToArray();
                if (canKiem.Contains(i) || co.Length > 1 || cot.Length > 1 || he.Length > 1)
                    d.LyDo = "Nhãn gần nhiều đoạn hoặc có ghi chú mâu thuẫn";
                else if (co.Length == 0 || co[0].W <= 0 || co[0].H <= 0)
                    d.LyDo = "Thiếu kích thước ống trên đoạn";
                else if (cot.Length == 0 && !caoMacDinh.HasValue)
                    d.LyDo = "Thiếu cao độ";
                else
                {
                    d.Tron = co[0].Tron;
                    d.W = co[0].W;
                    d.H = co[0].H;
                    d.He = he.FirstOrDefault();
                    d.CoCotCad = cot.Length == 1;
                    var c = cot.Length == 1 ? cot[0] : new CaoDo(Moc.Tim, caoMacDinh.Value);
                    d.TimMm = c.Mm + (c.MocDo == Moc.Day ? d.H / 2 : c.MocDo == Moc.Dinh ? -d.H / 2 : 0);
                }
            }

            // Nét trùng đầu mút là dữ liệu CAD chồng lên nhau. Chỉ giữ một đoạn nếu quy cách cũng trùng.
            for (int i = 0; i < ds.Count; i++)
            {
                var a = ds[i];
                if (a.LyDo != null) continue;
                for (int j = 0; j < i; j++)
                {
                    var b = ds[j];
                    if (b.LyDo == null && ((a.A.DistanceTo(b.A) <= BatDiem && a.B.DistanceTo(b.B) <= BatDiem) ||
                        (a.A.DistanceTo(b.B) <= BatDiem && a.B.DistanceTo(b.A) <= BatDiem)) && Math.Abs(a.TimMm - b.TimMm) <= 2)
                    {
                        a.LyDo = "Nét CAD trùng một đoạn khác";
                        if (a.W != b.W || a.H != b.H || a.Tron != b.Tron) b.LyDo = "Nét trùng có kích thước khác nhau";
                        break;
                    }
                }
            }
            ThemOngDung(cad, map, ds);
            return ds;
        }

        static bool LaKyHieuDung(string text)
        {
            var s = string.Concat(text.Normalize(NormalizationForm.FormD).Where(
                c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
                .Replace('Đ', 'D').Replace('đ', 'd').Replace('_', ' ');
            return Regex.IsMatch(s, @"\b(ONG[\s-]+DUNG|RISER)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        static void ThemOngDung(CadCanTuyen cad, Func<XYZ, XYZ> map, List<Doan> ds)
        {
            const double banKinhKyHieu = 250 / Ft;
            var ngang = ds.Where(d => d.LyDo == null).ToArray();
            var daNoi = new HashSet<(Doan, Doan)>();
            foreach (var k in cad.BlockCad.Concat(cad.NhanCad).Where(n => LaKyHieuDung(Text(n.NoiDung))))
            {
                var p = MatBang(map(k.ViTri));
                var diem = ngang.SelectMany(d => new[] { (D: d, P: d.A), (D: d, P: d.B) })
                    .Where(e => e.P.DistanceTo(p) <= banKinhKyHieu)
                    .OrderBy(e => e.P.DistanceTo(p)).ToArray();
                var mau = new Doan { Id = k.Id, Layer = k.Layer, A = p, B = p };
                if (diem.Length == 0)
                {
                    mau.LyDo = "Ký hiệu ống đứng chưa khớp đầu tuyến";
                    ds.Add(mau);
                    continue;
                }

                var neo = diem[0].P;
                var gan = diem.Where(e => e.P.DistanceTo(neo) <= BatDiem).Select(e => e.D).ToArray();
                if ((diem.Length > gan.Length && diem[gan.Length].P.DistanceTo(p) - neo.DistanceTo(p) <= 25 / Ft) ||
                    gan.Length != 2)
                    mau.LyDo = "Cần đúng hai đầu tuyến cùng vị trí mặt bằng gần ký hiệu ống đứng";
                else
                {
                    var day = gan.OrderBy(d => d.TimMm).First();
                    var dinh = gan.OrderBy(d => d.TimMm).Last();
                    if (!day.CoCotCad || !dinh.CoCotCad || dinh.TimMm - day.TimMm <= 2)
                        mau.LyDo = "Cần hai cao độ CAD khác nhau ở hai đầu ống đứng";
                    else if (day.Layer != dinh.Layer || (day.He != null && dinh.He != null && day.He != dinh.He))
                        mau.LyDo = "Hai đầu ký hiệu chưa xác định thuộc cùng tuyến";
                    else if (day.Tron != dinh.Tron || Math.Abs(day.W - dinh.W) > 0.01 || Math.Abs(day.H - dinh.H) > 0.01)
                        mau.LyDo = "Hai đầu ống đứng khác kích thước. Cần xác định vị trí côn";
                    else if (Math.Abs(day.W - day.H) > 0.01 &&
                        Math.Abs((day.B - day.A).Normalize().DotProduct((dinh.B - dinh.A).Normalize())) < 0.9999)
                        mau.LyDo = "Hai đầu ống chữ nhật khác hướng mặt bằng. Cần xác định hướng xoay tiết diện";
                    else if (!daNoi.Add((day, dinh)))
                        continue;
                    else
                    {
                        mau.Layer = day.Layer;
                        mau.He = day.He ?? dinh.He;
                        mau.A = mau.B = neo;
                        mau.Tron = day.Tron;
                        mau.W = day.W;
                        mau.H = day.H;
                        mau.TimMm = day.TimMm;
                        mau.TimCuoiMm = dinh.TimMm;
                    }
                }
                ds.Add(mau);
            }
        }
    }
}
