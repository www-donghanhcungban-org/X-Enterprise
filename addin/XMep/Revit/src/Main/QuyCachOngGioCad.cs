using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    internal static class QuyCachOngGioCad
    {
        static readonly Regex Ma = new Regex(@"(?<![A-Z0-9])(SAD|RAD|EAD|FAD|PAD|SA|RA|EA|FA|OA|PA)(?=$|[^A-Z])",
            RegexOptions.CultureInvariant);

        internal static string Chuan(string text)
        {
            var khongDau = string.Concat((text ?? "").Normalize(NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
            return khongDau.Replace('Đ', 'D').Replace('đ', 'd').Replace('_', ' ').ToUpperInvariant();
        }

        internal static bool LayerTim(string ten) => Regex.IsMatch(Chuan(ten), @"\b(CENT(?:ER|RE)[ -]?LINE|TIM|CL)\b");

        internal static (double W, double H, bool Tron)? Co(string ten) =>
            TuyenOngGioCad.CoLayer(Ma.Replace(Chuan(ten), "$1 "));

        internal static string MaHe(string ten)
        {
            var s = Chuan(ten);
            var codes = Ma.Matches(s).Cast<Match>().Select(x => MaDayDu(x.Value)).Distinct().ToArray();
            if (codes.Length > 1) return "?";
            if (codes.Length == 1) return codes[0];
            if (Regex.IsMatch(s, @"\b(FRESH AIR|OUTSIDE AIR|GIO TUOI|CAP GIO TUOI)\b")) return "FAD";
            if (Regex.IsMatch(s, @"\b(GIO HOI|RETURN AIR)\b")) return "RAD";
            if (Regex.IsMatch(s, @"\b(HUT GIO THAI|GIO THAI|EXHAUST AIR)\b")) return "EAD";
            if (Regex.IsMatch(s, @"\b(TAO AP|PRESSURI[ZS]ATION)\b")) return "PAD";
            if (Regex.IsMatch(s, @"\b(GIO CAP|GIO CAP LANH|SUPPLY AIR)\b")) return "SAD";
            return null;
        }

        static string MaDayDu(string ma) => ma == "OA" ? "FAD" : ma.Length == 2 ? ma + "D" : ma;

        internal static MechanicalSystemType He(string ma, IReadOnlyList<MechanicalSystemType> ds, MechanicalSystemType macDinh)
        {
            if (ma == null) return macDinh;
            if (ma == "?") return null;
            var xet = ds.Where(x => x.SystemClassification == PhanLoai(ma)).ToArray();
            var maChinhXac = xet.Where(x => Chuan(x.Abbreviation).Trim() == ma).ToArray();
            if (maChinhXac.Length == 1) return maChinhXac[0];
            var dungMa = xet.Where(x => MaHe(x.Abbreviation) == ma).ToArray();
            if (dungMa.Length == 1) return dungMa[0];
            var dungTen = (dungMa.Length > 0 ? dungMa : xet).Where(x => MaHe(x.Name) == ma).ToArray();
            if (dungTen.Length == 1) return dungTen[0];
            return dungTen.Length == 0 && dungMa.Length == 0 && xet.Length == 1 && ma != "FAD" && ma != "PAD" &&
                MaHe(xet[0].Name) == null && MaHe(xet[0].Abbreviation) == null ? xet[0] : null;
        }

        static Autodesk.Revit.DB.MEPSystemClassification PhanLoai(string ma)
        {
            switch (ma)
            {
                case "RAD": return Autodesk.Revit.DB.MEPSystemClassification.ReturnAir;
                case "EAD": return Autodesk.Revit.DB.MEPSystemClassification.ExhaustAir;
                default: return Autodesk.Revit.DB.MEPSystemClassification.SupplyAir;
            }
        }

        internal static DuctType KieuMacDinh(IReadOnlyList<DuctType> types, string ten)
        {
            var coMa = types.Where(x => Regex.IsMatch(Chuan(x.Name), @"(?<![A-Z0-9])" + ten + @"(?![A-Z0-9])")).ToArray();
            var chuan = coMa.FirstOrDefault(x => Chuan(x.Name) == "TAP " + ten + " FLANGED");
            return chuan ?? (coMa.Length == 1 ? coMa[0] : null);
        }
    }

    internal static partial class GanChuOngGioCad
    {
        const double Ft = TuyenOngGioCad.Ft;
        const double PhamVi = 650 / Ft;
        const double PhamViBien = 400 / Ft;
        const double KhoangPhanBiet = 100 / Ft;
        const double SaiSoBeRong = 8 / Ft;
        const double SongSong = 0.99985;

        internal sealed class Doan
        {
            public CadCanTuyen.Net Net;
            public string Ma;
            public string NguonChu;
            public string CanCu;
            public string[] CacNhan;
            public int SoNhanTuCapBien;
            public (double W, double H, bool Tron)? Co;
            public double? Tim;
            public string Loi;
        }

        internal sealed class KetQua
        {
            public readonly List<Doan> DoanOng = new List<Doan>();
            public readonly List<string> NhanCanKiem = new List<string>();
            public readonly Dictionary<string, XYZ> ViTriCanKiem = new Dictionary<string, XYZ>();
            public int SoNhan;

            public void BaoNhan(string dong, XYZ diem)
            {
                NhanCanKiem.Add(dong);
                ViTriCanKiem[dong] = diem;
            }
            public int NhanChuaGan => NhanCanKiem.Count;
            public int NhanTuCapBien;
        }

        sealed class NetPhang
        {
            public CadCanTuyen.Net Net;
            public XYZ A, B, U;
            public double D;
        }

        sealed class UngVien
        {
            public NetPhang Net;
            public Doan Doan;
            public double Khoang;
            public string CanCu;
        }

        sealed class DeXuat
        {
            public UngVien Chon, CapMep;
            public string Ma, Chu;
            public (double W, double H, bool Tron) Co;
            public double? Tim;
            public XYZ ViTriChu;
        }

        static string ViTri(XYZ p) => FormattableString.Invariant($"X {p.X * Ft:0.#}, Y {p.Y * Ft:0.#} mm");

        static XYZ Phang(XYZ p) => new XYZ(p.X, p.Y, 0);

        static NetPhang Chieu(CadCanTuyen.Net net)
        {
            var a = Phang(net.A);
            var b = Phang(net.B);
            var d = (b - a).GetLength();
            return d > 1 / Ft ? new NetPhang { Net = net, A = a, B = b, D = d, U = (b - a) / d } : null;
        }

        internal static KetQua Lap(CadCanTuyen cad, IReadOnlyList<ChuCadRevit.Nhan> chu, bool tinLayerCo)
            => LapTuyen(cad, chu, tinLayerCo, Array.Empty<OngCoSan>());

        internal static KetQua LapMotCaoDo(CadCanTuyen cad, IReadOnlyList<ChuCadRevit.Nhan> chu, bool tinLayerCo)
                    {
            var kq = LapTuyen(cad, chu, tinLayerCo, Array.Empty<OngCoSan>(), dungCaoDoCad: false);
            LanTuyenQuaBienCad(cad, kq);
            return kq;
        }

        static KetQua LapTuyen(CadCanTuyen cad, IReadOnlyList<ChuCadRevit.Nhan> chu, bool tinLayerCo, OngCoSan[] ong,
            bool dungCaoDoCad = true)
        {
            var kq = new KetQua();
            var tim = new List<UngVien>();
            var bien = new List<(string Ma, NetPhang Net)>();
            foreach (var layer in cad.NetThang.GroupBy(n => n.Layer, StringComparer.OrdinalIgnoreCase))
            {
                var co = QuyCachOngGioCad.Co(layer.Key);
                var ma = QuyCachOngGioCad.MaHe(layer.Key);
                bool coTim = QuyCachOngGioCad.LayerTim(layer.Key) || (tinLayerCo && co.HasValue);
                if (!coTim && (co.HasValue || ma == null || ma == "?")) continue;
                var cao = dungCaoDoCad && co.HasValue ? TuyenOngGioCad.CotTimLayer(QuyCachOngGioCad.Chuan(layer.Key), co.Value.H) : null;
                foreach (var net in layer.Select(Chieu).Where(n => n != null))
                {
                    if (!coTim) { bien.Add((ma, net)); continue; }
                    var d = new Doan { Net = net.Net, Co = co, Ma = ma, Tim = cao };
                    tim.Add(new UngVien { Net = net, Doan = d, CanCu = "nét tim CAD" });
                    kq.DoanOng.Add(d);
                }
            }

            bien.AddRange(cad.BienKhep.Select(Chieu).Where(n => n != null)
                .Select(n => (QuyCachOngGioCad.MaHe(n.Net.Layer), n)));
            var bienTheoHe = bien.ToLookup(x => x.Ma, x => x.Net);
            var deXuat = new List<DeXuat>();
            var timDonChuaChot = new List<(DeXuat DeXuat, double Lech)>();
            foreach (var label in chu)
            {
                var dong = label.Chu.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                var ma = QuyCachOngGioCad.MaHe(dong);
                var co = QuyCachOngGioCad.Co(dong);
                if (ma == null || ma == "?" || !co.HasValue) continue;
                kq.SoNhan++;
                var chuCao = dungCaoDoCad ? TuyenOngGioCad.CotTimLayer(QuyCachOngGioCad.Chuan(label.Chu), co.Value.H) : null;
                var diem = MienNhan(label);
                var ganTim = tim.Where(x => TuongThich(x.Doan, ma, co.Value, chuCao))
                    .Select(x => new UngVien { Net = x.Net, Doan = x.Doan, CanCu = x.CanCu, Khoang = Khoang(x.Net, diem) })
                    .Where(x => x.Khoang <= PhamVi).OrderBy(x => x.Khoang).ToArray();
                var capBien = co.Value.Tron ? Array.Empty<UngVien>() : TimCapBien(bienTheoHe[ma], label, co.Value.W, diem);
                var a = Chon(ganTim, out var moHoTim);
                var chinhTim = capBien.Where(x => KiemMuiChu(x.Net, label, diem)).ToArray();
                var b = Chon(chinhTim.Length > 0 ? chinhTim : capBien, out var moHoBien);
                if (b != null && chinhTim.Length > 0 && a?.Doan?.Ma == null &&
                    !XacNhan(ong, a?.Net ?? b.Net, ma, co.Value, chuCao).Any())
                    a = null;
                bool haiTuyen = a != null && b != null && !CungTruc(a.Net, b.Net);
                UngVien chon = haiTuyen ? null : a;
                if (b != null && !haiTuyen)
                {
                    var timKhop = ganTim.FirstOrDefault(x => CungTruc(x.Net, b.Net));
                    chon = timKhop ?? b;
                    chon.CanCu = b.CanCu + (timKhop == null ? "" : $", khớp nét tim {timKhop.Net.Net.Id}");
                }

                if (chon == null && ong.Length > 0)
                {
                    var xacNhan = ganTim.Concat(capBien)
                        .Where(x => XacNhan(ong, x.Net, ma, co.Value, chuCao).Any())
                        .OrderByDescending(x => x.Doan != null).ThenBy(x => x.Khoang).ToArray();
                    var duyNhat = xacNhan.FirstOrDefault();
                    if (duyNhat != null && xacNhan.All(x => CungTruc(duyNhat.Net, x.Net)))
                    {
                        chon = duyNhat;
                        var id = XacNhan(ong, chon.Net, ma, co.Value, chuCao).First().Ong.Id;
                        chon.CanCu += $" · đối chiếu ống Revit {Compat.Id(id)}";
                    }
                }

                if (chon == null)
                {
                    string lyDo = haiTuyen ? "nét tim và cặp mép chỉ sang hai tuyến" :
                        moHoTim || moHoBien ? "nhiều tuyến cùng phù hợp" :
                        "chưa thấy nét tim đúng cỡ hoặc cặp mép cùng hệ đúng bề rộng";
                    string canKiem = $"{dong} · {ViTri(label.ViTri)} · {lyDo}";
                    if (!moHoBien && !ganTim.Any(x => x.Doan.Ma == ma) && capBien.Length == 0 &&
                        TimDonTheoHuongChu(bienTheoHe[ma], label, diem, co.Value.W, out var ungVien, out var lech))
                        timDonChuaChot.Add((new DeXuat
                        {
                            Chon = ungVien, Ma = ma, Chu = dong.Trim(), Co = co.Value, Tim = chuCao, ViTriChu = label.ViTri
                        }, lech));
                    else kq.BaoNhan(canKiem, label.ViTri);
                    continue;
                }
                deXuat.Add(new DeXuat
                {
                    Chon = chon, CapMep = b != null && CungTruc(chon.Net, b.Net, 10 / Ft) ? b : null,
                    Ma = ma, Chu = dong.Trim(), Co = co.Value, Tim = chuCao, ViTriChu = label.ViTri
                });
            }

            // Trên một layer có thể chỉ có tim, với nhãn đặt lệch tim theo cùng quy ước.
            // Đòi hỏi ít nhất hai nét độc lập cùng cỡ và cùng độ lệch trước khi nhận dạng.
            foreach (var x in timDonChuaChot)
            {
                var d = x.DeXuat;
                if (timDonChuaChot.Any(y => y.DeXuat.Ma == d.Ma && y.DeXuat.Co == d.Co &&
                    y.DeXuat.Chon.Net.Net.Id != d.Chon.Net.Net.Id &&
                    string.Equals(y.DeXuat.Chon.Net.Net.Layer, d.Chon.Net.Net.Layer, StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs(y.Lech - x.Lech) <= 2 / Ft))
                    deXuat.Add(d);
                else
                    kq.BaoNhan($"{d.Chu} · {ViTri(d.ViTriChu)} · chưa đủ căn cứ xác nhận nét đơn là tim ống", d.ViTriChu);
            }
            // Nét tim CAD đôi khi đi xuyên côn sang cỡ khác. Khi hai cặp mép độc lập
            // dừng trước và sau côn, dùng phạm vi mép cho cả hai đoạn.
            var timKeoDaiQuaCon = deXuat.Where(x => x.Chon.Doan != null && x.CapMep != null &&
                !x.Chon.Doan.Tim.HasValue && deXuat.Any(y => y != x && y.Ma == x.Ma && y.Co != x.Co &&
                    y.CapMep != null && CungTruc(x.Chon.Net, y.CapMep.Net, 10 / Ft) &&
                    DoanChong(x.CapMep.Net, y.CapMep.Net) <= 2 / Ft)).Select(x => x.Chon.Doan).ToHashSet();
            foreach (var d in timKeoDaiQuaCon)
            {
                var nhanTrenTim = deXuat.Where(x => x.Chon.Doan == d).ToArray();
                if (nhanTrenTim.Any(x => x.CapMep == null) ||
                    nhanTrenTim.Select(x => x.CapMep.Net.Net.Id).Distinct().Count() != 1) continue;
                var capMep = nhanTrenTim[0].CapMep;
                var netTim = tim.Single(x => x.Doan == d);
                netTim.Net = capMep.Net;
                d.Net = capMep.Net.Net;
                foreach (var x in nhanTrenTim)
                    x.Chon = new UngVien { Net = capMep.Net, Doan = d, CanCu = capMep.CanCu + " · giới hạn mép tại đoạn đổi cỡ" };
            }

            // Đối chiếu tất cả nhãn trên cùng nét trước khi gán. Thứ tự đọc chữ không quyết định hệ.
            foreach (var x in deXuat.Where(x => x.Chon.Doan == null))
            {
                var thay = deXuat.Where(y => y != x && y.Chon.Doan != null && y.Co == x.Co && y.Ma == x.Ma &&
                    (!x.Tim.HasValue || !y.Tim.HasValue || Math.Abs(x.Tim.Value - y.Tim.Value) <= 2) &&
                    CungTruc(x.Chon.Net, y.Chon.Net) && DoanChong(x.Chon.Net, y.Chon.Net) >= x.Chon.Net.D - 20 / Ft)
                    .Select(y => y.Chon).GroupBy(y => y.Net.Net.Id).Select(g => g.First()).ToArray();
                if (thay.Length == 1) x.Chon = thay[0];
            }

            // Chỉ hợp nhất phần mép đã xác nhận khi hai đoạn thật sự cùng trục, cùng hệ và cùng tiết diện.
            for (int i = 0; i < deXuat.Count; i++)
            {
                var x = deXuat[i];
                if (x.Chon.Doan != null) continue;
                for (int j = i + 1; j < deXuat.Count; j++)
                {
                    var y = deXuat[j];
                    if (y.Chon.Doan != null || x.Chon == y.Chon || x.Chon.Net.Net.Id == y.Chon.Net.Net.Id || x.Ma != y.Ma || x.Co != y.Co ||
                        (x.Tim.HasValue && y.Tim.HasValue && Math.Abs(x.Tim.Value - y.Tim.Value) > 2) ||
                        !CungTruc(x.Chon.Net, y.Chon.Net, 2 / Ft)) continue;

                    var a = x.Chon.Net;
                    var b = y.Chon.Net;
                    var t0 = (b.A - a.A).DotProduct(a.U);
                    var t1 = (b.B - a.A).DotProduct(a.U);
                    var batDau = a.A + a.U * Math.Min(0, Math.Min(t0, t1));
                    var ketThuc = a.A + a.U * Math.Max(a.D, Math.Max(t0, t1));
                    var id = string.CompareOrdinal(a.Net.Id, b.Net.Id) < 0
                        ? a.Net.Id + "+" + b.Net.Id : b.Net.Id + "+" + a.Net.Id;
                    var gop = new UngVien
                    {
                        Net = Chieu(new CadCanTuyen.Net { A = batDau, B = ketThuc, Id = id, Layer = a.Net.Layer }),
                        CanCu = "cặp mép cùng trục " + id
                    };
                    // Giữ nguyên kiểm tra chồng nét tim và mâu thuẫn quy cách sau khi hợp nhất.
                    foreach (var z in deXuat.Where(z => z.Chon.Net.Net.Id == a.Net.Id || z.Chon.Net.Net.Id == b.Net.Id))
                        if (z.Ma == x.Ma && z.Co == x.Co &&
                            (!z.Tim.HasValue || !x.Tim.HasValue || Math.Abs(z.Tim.Value - x.Tim.Value) <= 2))
                            z.Chon = gop;
                }
            }

            var nhomTheoNet = deXuat.GroupBy(x => x.Chon.Net.Net.Id).ToArray();
            var timDaGan = new HashSet<Doan>(deXuat.Where(x => x.Chon.Doan != null).Select(x => x.Chon.Doan));
            foreach (var group in nhomTheoNet)
            {
                var first = group.First();
                var d = first.Chon.Doan;
                var cao = group.Where(x => x.Tim.HasValue).Select(x => x.Tim.Value).OrderBy(x => x).ToArray();
                if (group.Any(x => x.Ma != first.Ma || x.Co != first.Co) ||
                    (cao.Length > 1 && cao[cao.Length - 1] - cao[0] > 2))
                {
                    if (d != null) d.Loi = "Nhiều nhãn mâu thuẫn trên cùng tuyến";
                    foreach (var x in group) kq.BaoNhan($"{x.Chu} · {ViTri(x.ViTriChu)} · nhiều nhãn mâu thuẫn trên cùng tuyến", x.ViTriChu);
                    continue;
                }

                if (d == null)
                {
                    var trungTim = tim.Where(x => CungTruc(x.Net, first.Chon.Net)).ToArray();
                    var trungTuyenDaGan = nhomTheoNet.Where(g => g.Key != group.Key)
                        .Any(g => CungTruc(g.First().Chon.Net, first.Chon.Net));
                    // Chỉ ưu tiên biên kín khi nét tim nằm trọn bên trong và không có
                    // nhãn, mã hệ, cao độ hoặc ống hiện hữu chứng minh đó là một tuyến khác.
                    var thayTheTim = trungTim.Length > 0 && !trungTuyenDaGan &&
                        first.Chon.Net.Net.VienKhep != null && trungTim.All(x =>
                            !timDaGan.Contains(x.Doan) && x.Doan.Ma == null && !x.Doan.Tim.HasValue &&
                            DoanChong(x.Net, first.Chon.Net) >= x.Net.D - 20 / Ft &&
                            !ong.Any(o => DuBangChung(x.Net, o) && (o.Ma != first.Ma || !CungCo(o, first.Co))));
                    if (trungTuyenDaGan || (trungTim.Length > 0 && !thayTheTim))
                    {
                        var canCuChong = nhomTheoNet.Where(g => g.Key != group.Key && CungTruc(g.First().Chon.Net, first.Chon.Net))
                            .Select(g => $"{g.First().Chu} ({g.First().Chon.CanCu})")
                            .Concat(trungTim.Select(x => "nét tim " + x.Net.Net.Id)).Distinct().Take(4);
                        foreach (var x in group) kq.BaoNhan($"{x.Chu} · {ViTri(x.ViTriChu)} · {x.Chon.CanCu} · chồng tim với {string.Join(", ", canCuChong)}", x.ViTriChu);
                        continue;
                    }
                    d = new Doan { Net = first.Chon.Net.Net };
                    if (thayTheTim)
                        foreach (var net in trungTim)
                            net.Doan.Loi = "Tim không có mã hệ nằm trong biên kín đã ghép chữ";
                    kq.DoanOng.Add(d);
                }

                d.Ma = first.Ma;
                d.Co = first.Co;
                if (cao.Length > 0) d.Tim = cao[0];
                d.NguonChu = first.Chu;
                d.CanCu = first.Chon.CanCu;
                d.CacNhan = group.Select(x => $"{x.Chu} · {ViTri(x.ViTriChu)}").ToArray();
                d.SoNhanTuCapBien = group.Count(x => x.Chon.CanCu.StartsWith("cặp mép", StringComparison.Ordinal));
                kq.NhanTuCapBien += d.SoNhanTuCapBien;
            }

            return kq;
        }



        sealed class OngCoSan
        {
            public Duct Ong;
            public NetPhang Net;
            public string Ma;
            public double W, H, Tim, ChenhZ;
        }

        static OngCoSan[] DocOngCoSan(View view, Level tang)
        {
            var doc = view.Document;
            var dauDau = Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(DungOngGioCad.MaPhanTu);
            return new FilteredElementCollector(doc, view.Id).OfClass(typeof(Duct)).Cast<Duct>()
                .Where(x => dauDau == null || !x.GetEntity(dauDau).IsValid())
                .Where(x => x.ReferenceLevel?.Id == tang.Id && x.DuctType.Shape == ConnectorProfileType.Rectangular)
                .Select(x =>
                {
                    if (!((x.Location as LocationCurve)?.Curve is Line line) || !line.IsBound) return null;
                    var heId = x.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM)?.AsElementId();
                    var he = heId == null ? null : doc.GetElement(heId) as MechanicalSystemType;
                    var ma = QuyCachOngGioCad.MaHe(he?.Abbreviation) ?? QuyCachOngGioCad.MaHe(he?.Name);
                    var a = line.GetEndPoint(0);
                    var b = line.GetEndPoint(1);
                    var net = Chieu(new CadCanTuyen.Net { A = a, B = b });
                    if (net == null || ma == null || ma == "?") return null;
                    return new OngCoSan
                    {
                        Ong = x, Net = net, Ma = ma,
                        Tim = ((a.Z + b.Z) / 2 - tang.ProjectElevation) * Ft,
                        ChenhZ = Math.Abs(a.Z - b.Z) * Ft,
                        W = x.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM)?.AsDouble() * Ft ?? 0,
                        H = x.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM)?.AsDouble() * Ft ?? 0
                    };
                }).Where(x => x != null).ToArray();
        }

        static bool CungCo(OngCoSan o, (double W, double H, bool Tron) co) =>
            !co.Tron && Math.Abs(o.W - co.W) <= 2 && Math.Abs(o.H - co.H) <= 2;

        static bool DuBangChung(NetPhang tim, OngCoSan ong) =>
            CungTruc(tim, ong.Net, 35 / Ft)
            && DoanChong(tim, ong.Net) >= Math.Max(300 / Ft, Math.Min(tim.D, ong.Net.D) * 0.65);

        static IEnumerable<OngCoSan> XacNhan(OngCoSan[] ong, NetPhang tim, string ma,
            (double W, double H, bool Tron) co, double? cao)
            => ong.Where(o => o.Ma == ma && CungCo(o, co) && DuBangChung(tim, o)
                && (!cao.HasValue || Math.Abs(o.Tim - cao.Value) <= 50));

        internal static KetQua LapCoDoiChieu(CadCanTuyen cad, IReadOnlyList<ChuCadRevit.Nhan> chu,
            bool tinLayerCo, View view, Level tang)
        {
            var ong = DocOngCoSan(view, tang);
            var kq = LapTuyen(cad, chu, tinLayerCo, ong);
            KiemVoiOngHienCo(kq, ong);
            return kq;
        }

        static void KiemVoiOngHienCo(KetQua kq, OngCoSan[] ong)
        {
            foreach (var d in kq.DoanOng.Where(d => d.NguonChu != null && d.Co.HasValue && !d.Co.Value.Tron))
            {
                var tim = Chieu(d.Net);
                var khac = ong.Where(o =>
                {
                    if (d.Tim.HasValue && Math.Abs(o.Tim - d.Tim.Value) > 150) return false;
                    if (!CungTruc(tim, o.Net, 50 / Ft)) return false;
                    var chong = DoanChong(tim, o.Net);
                    var daiNgan = Math.Min(tim.D, o.Net.D);
                    return CungCo(o, d.Co.Value)
                        ? o.Ma != d.Ma && chong >= Math.Min(500 / Ft, daiNgan * 0.75)
                        : chong >= Math.Max(500 / Ft, daiNgan * 0.75);
                }).OrderByDescending(o => DoanChong(tim, o.Net)).ThenBy(o => Compat.Id(o.Ong.Id)).FirstOrDefault();
                if (khac != null)
                {
                    d.Loi = $"CAD ghi {d.Ma} {d.Co.Value.W:0.##}×{d.Co.Value.H:0.##} ({d.CanCu}). " +
                        $"Ống Revit {Compat.Id(khac.Ong.Id)} trùng tim đang là {khac.Ma} {khac.W:0.##}×{khac.H:0.##}, " +
                        $"cao độ tim {khac.Tim:+0.##;-0.##;0} mm. Cần xác nhận quy cách và cao độ";
                    kq.NhanTuCapBien -= d.SoNhanTuCapBien;
                    kq.NhanCanKiem.AddRange(d.CacNhan.Select(n => $"{n} · {d.Loi}"));
                    continue;
                }
                if (d.Tim.HasValue) continue;
                var khop = XacNhan(ong, tim, d.Ma, d.Co.Value, null).Where(o => o.ChenhZ <= 2).ToArray();
                if (khop.Length == 0)
                    khop = ong.Where(o => o.Ma == d.Ma && CungCo(o, d.Co.Value) && o.ChenhZ <= 2 &&
                        CungTruc(tim, o.Net, Math.Min(50, d.Co.Value.W * 0.10) / Ft) &&
                        DoanChong(tim, o.Net) >= Math.Max(tim.D * 0.80, 300 / Ft)).ToArray();
                if (khop.Length == 0 || khop.Max(o => o.Tim) - khop.Min(o => o.Tim) > 2) continue;
                var nguon = khop.OrderByDescending(o => DoanChong(tim, o.Net)).First();
                d.Tim = nguon.Tim;
                d.CanCu += $" · cao độ từ ống Revit {Compat.Id(nguon.Ong.Id)}";
            }
            KiemCaoDoTheoChuoi(kq.DoanOng, ong);
        }

        sealed class CapDoiChieu
        {
            public Doan Doan;
            public NetPhang Tim;
            public OngCoSan Ong;
        }

        static void KiemCaoDoTheoChuoi(IEnumerable<Doan> ds, OngCoSan[] ong)
        {
            var cap = new List<CapDoiChieu>();
            foreach (var d in ds.Where(d => d.Loi == null && d.NguonChu != null && d.Co.HasValue && !d.Co.Value.Tron))
            {
                var tim = Chieu(d.Net);
                foreach (var o in ong.Where(o => o.Ma == d.Ma && CungCo(o, d.Co.Value) && o.ChenhZ <= 2 &&
                    (!d.Tim.HasValue || Math.Abs(o.Tim - d.Tim.Value) <= 2) &&
                    CungTruc(tim, o.Net, 450 / Ft) && DoanChong(tim, o.Net) >= Math.Max(tim.D * 0.75, 500 / Ft)))
                    cap.Add(new CapDoiChieu { Doan = d, Tim = tim, Ong = o });
            }
            var khopChuoi = new Dictionary<CapDoiChieu, string>();
            foreach (var cungHe in cap.GroupBy(c => c.Doan.Ma))
            {
                foreach (var a in cungHe)
                {
                    var truoc = cungHe.Where(b => CanhNhau(a, b, true) && NoiQuaPhuKien(a.Ong.Ong, b.Ong.Ong)).ToArray();
                    var sau = cungHe.Where(c => CanhNhau(a, c, false) && NoiQuaPhuKien(a.Ong.Ong, c.Ong.Ong)).ToArray();
                    CapDoiChieu[] chuoi;
                    if (truoc.Length == 1 && sau.Length == 1 && truoc[0].Doan.Co != sau[0].Doan.Co &&
                        Math.Abs(truoc[0].Ong.Tim - sau[0].Ong.Tim) <= 2)
                        chuoi = new[] { truoc[0], a, sau[0] };
                    else
                    {
                        var lienKe = truoc.Concat(sau).ToArray();
                        // Hai đoạn cần thêm căn cứ ở cả hai đầu mỗi đoạn, ngoài kết nối Revit.
                        if (lienKe.Length != 1 || !KiemDauDoan(a) || !KiemDauDoan(lienKe[0])) continue;
                        chuoi = new[] { a, lienKe[0] };
                    }
                    string ids = string.Join("/", chuoi.Select(c => Compat.Id(c.Ong.Ong.Id)));
                    foreach (var c in chuoi) khopChuoi[c] = ids;
                }
            }
            foreach (var group in khopChuoi.Keys.Where(c => !c.Doan.Tim.HasValue).GroupBy(c => c.Doan))
            {
                // Một đoạn phải có đúng một ống đối chiếu được xác nhận qua chuỗi.
                if (group.Count() != 1) continue;
                var c = group.First();
                c.Doan.Tim = c.Ong.Tim;
                c.Doan.CanCu += $" · cao độ từ ống Revit {Compat.Id(c.Ong.Ong.Id)} (chuỗi {khopChuoi[c]})";
            }
        }

        static bool KiemDauDoan(CapDoiChieu c)
        {
            double t0 = (c.Ong.Net.A - c.Tim.A).DotProduct(c.Tim.U);
            double t1 = (c.Ong.Net.B - c.Tim.A).DotProduct(c.Tim.U);
            return c.Tim.D >= 1000 / Ft && Math.Abs(Math.Min(t0, t1)) <= 150 / Ft &&
                Math.Abs(Math.Max(t0, t1) - c.Tim.D) <= 150 / Ft;
        }

        static bool CanhNhau(CapDoiChieu a, CapDoiChieu b, bool truoc)
        {
            if (a.Doan == b.Doan || a.Doan.Co == b.Doan.Co || a.Ong.Ong.Id == b.Ong.Ong.Id ||
                Math.Abs(a.Ong.Tim - b.Ong.Tim) > 2 ||
                Math.Abs(a.Tim.U.DotProduct(b.Tim.U)) < SongSong ||
                Math.Abs((b.Tim.A - a.Tim.A).CrossProduct(a.Tim.U).Z) > 5 / Ft ||
                Math.Abs((b.Tim.B - a.Tim.A).CrossProduct(a.Tim.U).Z) > 5 / Ft) return false;
            double t0 = (b.Tim.A - a.Tim.A).DotProduct(a.Tim.U), t1 = (b.Tim.B - a.Tim.A).DotProduct(a.Tim.U);
            double khe = truoc ? -Math.Max(t0, t1) : Math.Min(t0, t1) - a.Tim.D;
            if (khe < -5 / Ft || khe > 500 / Ft) return false;
            double lechA = (a.Ong.Net.A - a.Tim.A).CrossProduct(a.Tim.U).Z;
            double lechB = (b.Ong.Net.A - b.Tim.A).CrossProduct(a.Tim.U).Z;
            return Math.Abs(lechA - lechB) <= 5 / Ft;
        }

        static bool NoiQuaPhuKien(Duct a, Duct b)
        {
            var noi = DauNoiVatLy(a.ConnectorManager).ToArray();
            return noi.Any(x => x.Id == b.Id || (x is FamilyInstance pk &&
                pk.Category != null && Compat.Id(pk.Category.Id) == (long)BuiltInCategory.OST_DuctFitting &&
                DauNoiVatLy(pk.MEPModel?.ConnectorManager).Any(y => y.Id == b.Id)));
        }

        static IEnumerable<Element> DauNoiVatLy(ConnectorManager manager)
        {
            if (manager == null) yield break;
            foreach (Connector end in manager.Connectors)
                if (end.ConnectorType == ConnectorType.End && end.IsConnected)
                    foreach (Connector other in end.AllRefs)
                        if (other.ConnectorType == ConnectorType.End && other.Owner.Id != end.Owner.Id)
                            yield return other.Owner;
        }

        static double DoanChong(NetPhang a, NetPhang b)
        {
            double t0 = (b.A - a.A).DotProduct(a.U), t1 = (b.B - a.A).DotProduct(a.U);
            return Math.Min(a.D, Math.Max(t0, t1)) - Math.Max(0, Math.Min(t0, t1));
        }


        static bool TuongThich(Doan d, string ma, (double W, double H, bool Tron) co, double? cao)
            => (!d.Co.HasValue || d.Co.Value == co) && (d.Ma == null || d.Ma == ma)
               && (!d.Tim.HasValue || !cao.HasValue || Math.Abs(d.Tim.Value - cao.Value) <= 2);

        static bool TimDonTheoHuongChu(IEnumerable<NetPhang> net, ChuCadRevit.Nhan label, XYZ[] diem,
            double rong, out UngVien ungVien, out double lech)
        {
            ungVien = null;
            lech = 0;
            var huong = Phang(label.Huong ?? XYZ.Zero);
            if (huong.GetLength() < 0.0001) return false;
            var u = huong.Normalize();
            var tatCa = net.ToArray();
            double Lech(NetPhang n) => u.CrossProduct(diem[0] - n.A).Z;
            bool UngVienTim(NetPhang n)
            {
                if (n.Net.VienKhep != null || n.D < Math.Max(500, rong * 1.5) / Ft ||
                    Math.Abs(n.U.DotProduct(u)) < SongSong || Math.Abs(Lech(n)) > 175 / Ft) return false;
                double a = (diem[0] - n.A).DotProduct(n.U);
                return a >= 100 / Ft && a <= n.D - 100 / Ft;
            }
            var cacTim = tatCa.Where(UngVienTim).ToArray();
            if (cacTim.Length != 1) return false;
            var tim = cacTim[0];
            if (tatCa.Any(n => n != tim && Math.Abs(n.U.DotProduct(tim.U)) >= SongSong &&
                Math.Abs((n.A - tim.A).CrossProduct(tim.U).Z) <= (rong + 8) / Ft &&
                DoanChong(tim, n) >= Math.Max(300 / Ft, tim.D / 2))) return false;

            lech = Lech(tim);
            ungVien = new UngVien { Net = tim, Khoang = Math.Abs(lech),
                CanCu = $"nét tim đơn {tim.Net.Id} · cùng quy ước đặt chữ trên layer {tim.Net.Layer}" };
            return true;
        }
        static bool KiemMuiChu(NetPhang tim, ChuCadRevit.Nhan label, XYZ[] diem)
        {
            var huong = Phang(label.Huong ?? XYZ.Zero);
            if (huong.GetLength() < 0.0001 || Math.Abs(tim.U.DotProduct(huong.Normalize())) < 0.995) return false;
            // Hai điểm nửa đầu nhãn cùng nằm trên trục. Chữ đi ngang qua tim khác không đạt.
            var tam = diem[diem.Length / 2];
            var dau = diem[0];
            return Khoang(tim, new[] { dau }) <= 15 / Ft && Khoang(tim, new[] { tam }) <= 15 / Ft;
        }

        static XYZ[] MienNhan(ChuCadRevit.Nhan label)
        {
            var a = Phang(label.ViTri);
            var u = Phang(label.Huong ?? XYZ.Zero);
            var w = Math.Min(label.Rong, 2000 / Ft);
            if (w <= 1 / Ft || u.GetLength() < 0.0001) return new[] { a };
            u = u.Normalize();
            return Enumerable.Range(0, 5).Select(i => a + u * (w * i / 4)).ToArray();
        }

        static double Khoang(NetPhang net, IEnumerable<XYZ> diem) => diem.Min(p =>
        {
            double t = Math.Max(0, Math.Min(net.D, (p - net.A).DotProduct(net.U)));
            return p.DistanceTo(net.A + net.U * t);
        });

        static bool CungTruc(NetPhang a, NetPhang b, double saiSo = 20 / Ft)
        {
            if (Math.Abs(a.U.DotProduct(b.U)) < SongSong ||
                Math.Abs((b.A - a.A).CrossProduct(a.U).Z) > saiSo ||
                Math.Abs((b.B - a.A).CrossProduct(a.U).Z) > saiSo) return false;
            var t0 = (b.A - a.A).DotProduct(a.U);
            var t1 = (b.B - a.A).DotProduct(a.U);
            return Math.Min(t0, t1) < a.D && Math.Max(t0, t1) > 0;
        }

        static UngVien Chon(IReadOnlyList<UngVien> ds, out bool moHo)
        {
            var dau = ds.FirstOrDefault();
            moHo = dau != null && ds.Skip(1).Any(x => x.Khoang - dau.Khoang < KhoangPhanBiet && !CungTruc(dau.Net, x.Net));
            return moHo ? null : dau;
        }

        static UngVien[] TimCapBien(IEnumerable<NetPhang> net, ChuCadRevit.Nhan label, double rongMm, XYZ[] diem)
        {
            var rong = rongMm / Ft;
            var daiToiThieu = Math.Max(500 / Ft, rong * 1.2);
            var bien = net.Where(n => n.D >= daiToiThieu && Khoang(n, diem) <= rong / 2 + PhamViBien + SaiSoBeRong).ToArray();
            var huong = Phang(label.Huong ?? XYZ.Zero);
            var ketQua = new List<UngVien>();

            for (int i = 0; i < bien.Length; i++)
            {
                var a = bien[i];
                for (int j = 0; j < i; j++)
                {
                    var b = bien[j];
                    if (a.Net.VienKhep != b.Net.VienKhep || !string.Equals(a.Net.Layer, b.Net.Layer, StringComparison.OrdinalIgnoreCase) ||
                        Math.Abs(a.U.DotProduct(b.U)) < SongSong) continue;
                    var phap = new XYZ(-a.U.Y, a.U.X, 0);
                    double lech0 = (b.A - a.A).DotProduct(phap), lech1 = (b.B - a.A).DotProduct(phap);
                    if (Math.Abs(Math.Abs(lech0) - rong) > SaiSoBeRong || Math.Abs(Math.Abs(lech1) - rong) > SaiSoBeRong) continue;
                    double t0 = (b.A - a.A).DotProduct(a.U), t1 = (b.B - a.A).DotProduct(a.U);
                    double dau = Math.Max(0, Math.Min(t0, t1)), cuoi = Math.Min(a.D, Math.Max(t0, t1));
                    if (cuoi - dau < daiToiThieu) continue;
                    var giua = a.A + phap * ((lech0 + lech1) / 4);
                    var id = string.CompareOrdinal(a.Net.Id, b.Net.Id) < 0 ? a.Net.Id + "/" + b.Net.Id : b.Net.Id + "/" + a.Net.Id;
                    var tim = Chieu(new CadCanTuyen.Net
                    {
                        Id = "B:" + id, Layer = a.Net.Layer, VienKhep = a.Net.VienKhep,
                        A = giua + a.U * dau, B = giua + a.U * cuoi
                    });
                    var khoang = Khoang(tim, diem);
                    if (khoang > PhamViBien ||
                        (huong.GetLength() > 0.0001 && Math.Abs(huong.Normalize().DotProduct(a.U)) < 0.94 && khoang > 100 / Ft)) continue;
                    ketQua.Add(new UngVien { Net = tim, Khoang = khoang, CanCu = "cặp mép " + id });
                }
            }

            return ketQua.OrderBy(x => x.Khoang).ToArray();
        }
    }

}
