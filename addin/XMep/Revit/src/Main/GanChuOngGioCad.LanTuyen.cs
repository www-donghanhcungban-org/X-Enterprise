using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace XMEP.Revit.Lenh
{
    internal static partial class GanChuOngGioCad
    {
        const double SaiSoDauBien = 2 / Ft;

        sealed class VienTuyen
        {
            public string Id, Ma, Layer;
            public CadCanTuyen.Net[] Canh;
        }

        static XYZ TamCanh(CadCanTuyen.Net c) => Phang((c.A + c.B) / 2);
        static double RongCanh(CadCanTuyen.Net c) => Phang(c.A).DistanceTo(Phang(c.B));
        static bool TrungCanh(CadCanTuyen.Net a, CadCanTuyen.Net b) =>
            (Phang(a.A).DistanceTo(Phang(b.A)) <= SaiSoDauBien && Phang(a.B).DistanceTo(Phang(b.B)) <= SaiSoDauBien) ||
            (Phang(a.A).DistanceTo(Phang(b.B)) <= SaiSoDauBien && Phang(a.B).DistanceTo(Phang(b.A)) <= SaiSoDauBien);

        static void LanTuyenQuaBienCad(CadCanTuyen cad, KetQua kq)
        {
            var vien = cad.BienKhep.GroupBy(c => c.VienKhep, StringComparer.Ordinal)
                .Select(g => new VienTuyen
                {
                    Id = g.Key, Canh = g.ToArray(), Layer = g.First().Layer, Ma = QuyCachOngGioCad.MaHe(g.First().Layer)
                }).Where(x => x.Ma != null && x.Ma != "?" && x.Canh.Length >= 4).ToArray();
            var theoHe = vien.ToLookup(v => v.Ma);
            var daGan = kq.DoanOng.Where(d => d.Loi == null && d.Co.HasValue && !d.Co.Value.Tron && d.Ma != null && d.Ma != "?")
                .Select(d => (Doan: d, Tim: Chieu(d.Net))).Where(x => x.Tim != null).ToList();
            var cho = new List<(VienTuyen Vien, CadCanTuyen.Net A, CadCanTuyen.Net B, NetPhang Tim, double W)>();
            foreach (var v in vien.Where(v => v.Canh.Length == 4))
            {
                // Đoạn chữ nhật có hai mặt đầu bằng nhau và vuông góc với trục.
                var bo = new[] { (v.Canh[0], v.Canh[2]), (v.Canh[1], v.Canh[3]) }
                    .Select(x => (A: x.Item1, B: x.Item2, W: RongCanh(x.Item1), D: TamCanh(x.Item1).DistanceTo(TamCanh(x.Item2))))
                    .Where(x => x.W >= 100 / Ft && x.D >= 100 / Ft && Math.Abs(x.W - RongCanh(x.B)) <= SaiSoDauBien &&
                        VuongGoc(x.A, TamCanh(x.B) - TamCanh(x.A)) && VuongGoc(x.B, TamCanh(x.B) - TamCanh(x.A))).ToArray();
                foreach (var cap in bo)
                {
                    var tim = Chieu(new CadCanTuyen.Net { Id = "T:" + cap.A.Id, Layer = v.Layer, VienKhep = v.Id,
                        A = TamCanh(cap.A), B = TamCanh(cap.B) });
                    if (tim != null && !daGan.Any(x => CungTruc(tim, x.Tim, SaiSoDauBien) && DoanChong(tim, x.Tim) > SaiSoDauBien))
                        cho.Add((v, cap.A, cap.B, tim, cap.W));
                }
            }

            // Một số tuyến CAD dùng hai nét mép hở. Chỉ lần tiếp nếu cả hai mép
            // bắt đầu trên cùng một mặt đầu của biên có thật trong link.
            var bienMo = cad.NetThang.Where(c => QuyCachOngGioCad.MaHe(c.Layer) is string ma && ma != "?")
                .GroupBy(c => c.Layer).ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
            var maDaGan = daGan.ToLookup(a => a.Doan.Ma, a => a.Doan.Co.Value.W / Ft);
            foreach (var v in vien)
            {
                if (!bienMo.TryGetValue(v.Layer, out var mep)) continue;
                foreach (var a in v.Canh)
                {
                    double w = RongCanh(a);
                    if (!maDaGan[v.Ma].Any(r => Math.Abs(r - w) <= SaiSoDauBien)) continue;
                    XYZ Cuoi(CadCanTuyen.Net c, XYZ p) => Phang(c.A).DistanceTo(Phang(p)) <= SaiSoDauBien ? Phang(c.B) :
                        Phang(c.B).DistanceTo(Phang(p)) <= SaiSoDauBien ? Phang(c.A) : null;
                    var mepA = mep.Select(c => (c, cuoi: Cuoi(c, a.A))).Where(x => x.cuoi != null).ToArray();
                    var mepB = mep.Select(c => (c, cuoi: Cuoi(c, a.B))).Where(x => x.cuoi != null).ToArray();
                    var tam = TamCanh(a);
                    var tamVien = v.Canh.Select(TamCanh).Aggregate(XYZ.Zero, (tong, p) => tong + p) / v.Canh.Length;
                    foreach (var x in mepA)
                    foreach (var y in mepB)
                    {
                        var cuoi = (x.cuoi + y.cuoi) / 2;
                        var huong = cuoi - tam;
                        if (huong.GetLength() < Math.Max(w, 120 / Ft) ||
                            Math.Abs(x.cuoi.DistanceTo(y.cuoi) - w) > SaiSoDauBien ||
                            !VuongGoc(a, huong) || huong.DotProduct(tamVien - tam) >= 0 ||
                            Math.Abs((x.cuoi - Phang(a.A)).Normalize().DotProduct((y.cuoi - Phang(a.B)).Normalize())) < SongSong)
                            continue;
                        var b = new CadCanTuyen.Net { A = x.cuoi, B = y.cuoi };
                        var id = string.CompareOrdinal(x.c.Id, y.c.Id) < 0 ? x.c.Id + "/" + y.c.Id : y.c.Id + "/" + x.c.Id;
                        var tim = Chieu(new CadCanTuyen.Net { Id = "T:" + id, Layer = v.Layer, A = tam, B = cuoi });
                        if (tim != null && !cho.Any(n => n.Tim.Net.Id == tim.Net.Id) &&
                            !daGan.Any(n => CungTruc(tim, n.Tim, SaiSoDauBien) && DoanChong(tim, n.Tim) > SaiSoDauBien))
                            cho.Add((new VienTuyen { Id = id, Ma = v.Ma, Layer = v.Layer }, a, b, tim, w));
                    }
                }
            }
            var phuKien = vien.Where(v => !cho.Any(x => x.Vien == v) &&
                !daGan.Any(x => v.Id == x.Doan.Net.VienKhep || x.Doan.CanCu?.Contains(v.Id + ".") == true)).ToLookup(v => v.Ma);

            bool NoiQuaVien(string ma, CadCanTuyen.Net cap, NetPhang tim, double rong)
            {
                foreach (var v in phuKien[ma])
                {
                    if (!v.Canh.Any(c => TrungCanh(c, cap))) continue;
                    if (v.Canh.Any(c => !TrungCanh(c, cap) && Math.Abs(RongCanh(c) - rong) <= SaiSoDauBien && TaiDauTruc(tim, c)))
                        return true;
                }
                return false;
            }

            var timThieuHe = kq.DoanOng.Where(d => d.Loi == null && d.Ma == null &&
                d.Co.HasValue && !d.Co.Value.Tron && d.NguonChu == null)
                .Select(d => (Doan: d, Tim: Chieu(d.Net))).Where(x => x.Tim != null).ToList();
            // Khi biên chữ nhật chứa một nét tim có layer quy cách phủ trọn hai mặt đầu,
            // lấy chiều cao từ đúng nét đó. Không truyền chiều cao qua đoạn côn đổi cỡ.
            foreach (var x in cho)
            {
                if (x.Tim.D < 500 / Ft || x.Tim.D <= x.W) continue;
                var sizes = timThieuHe.Where(n => Math.Abs(n.Doan.Co.Value.W / Ft - x.W) <= SaiSoDauBien &&
                    CungTruc(x.Tim, n.Tim, SaiSoDauBien) && DoanChong(x.Tim, n.Tim) >= x.Tim.D - SaiSoDauBien)
                    .GroupBy(n => n.Doan.Co.Value).ToArray();
                if (sizes.Length != 1 || daGan.Any(n => CungTruc(x.Tim, n.Tim, SaiSoDauBien) &&
                    DoanChong(x.Tim, n.Tim) > SaiSoDauBien)) continue;
                var duCanCu = sizes[0].First();
                var d = new Doan { Net = x.Tim.Net, Ma = x.Vien.Ma, Co = sizes[0].Key,
                    CanCu = "biên CAD " + x.Vien.Id + " · quy cách từ tim " + duCanCu.Doan.Net.Id + " phủ trọn đoạn" };
                daGan.Add((d, x.Tim));
                kq.DoanOng.Add(d);
            }
            cho.RemoveAll(x => daGan.Any(n => n.Tim.Net.Id == x.Tim.Net.Id));
            var dauMieng = cad.BlockCad.Where(n => n.BanKinh > 0 &&
                DatThietBiGioCad.NhanDang(n.NoiDung) == DatThietBiGioCad.Nhom.Mieng).ToArray();
            bool MocMieng(NetPhang t, CadCanTuyen.Nhan n)
            {
                var p = Phang(n.ViTri);
                if (Math.Abs((p - t.A).CrossProduct(t.U).Z) > SaiSoDauBien) return false;
                double q = (p - t.A).DotProduct(t.U);
                return (q >= t.D - SaiSoDauBien && p.DistanceTo(t.B) <= n.BanKinh) ||
                    (q <= SaiSoDauBien && p.DistanceTo(t.A) <= n.BanKinh);
            }
            while (cho.Count > 0 || timThieuHe.Count > 0)
            {
                var tiep = new List<Doan>();
                foreach (var x in cho)
                {
                    if (daGan.Any(a => CungTruc(x.Tim, a.Tim, SaiSoDauBien) && DoanChong(x.Tim, a.Tim) > SaiSoDauBien)) continue;
                    var co = daGan.Where(a => a.Doan.Ma == x.Vien.Ma && Math.Abs(a.Doan.Co.Value.W / Ft - x.W) <= SaiSoDauBien &&
                        (TaiDauTruc(a.Tim, x.A) || TaiDauTruc(a.Tim, x.B) ||
                         NoiQuaVien(x.Vien.Ma, x.A, a.Tim, x.W) || NoiQuaVien(x.Vien.Ma, x.B, a.Tim, x.W)))
                        .Select(a => a.Doan.Co.Value).Distinct().ToArray();

                    bool theoMieng = false;
                    if (co.Length == 0 && dauMieng.Any(m => DatThietBiGioCad.HeMieng(m.Layer) == x.Vien.Ma && MocMieng(x.Tim, m)))
                    {
                        co = timThieuHe.Where(n => Math.Abs(n.Doan.Co.Value.W / Ft - x.W) <= SaiSoDauBien &&
                            Math.Abs(n.Tim.U.DotProduct(x.Tim.U)) >= SongSong &&
                            (TaiDauTruc(n.Tim, x.A) || TaiDauTruc(n.Tim, x.B) ||
                             CungTruc(n.Tim, x.Tim, SaiSoDauBien)))
                            .Select(n => n.Doan.Co.Value).Distinct().ToArray();
                        theoMieng = co.Length == 1;
                    }
                    if (co.Length != 1) continue;
                    tiep.Add(new Doan { Net = x.Tim.Net, Ma = x.Vien.Ma, Co = co[0],
                        CanCu = "biên CAD " + x.Vien.Id + (theoMieng ? " nối về ký hiệu miệng cùng hệ và tim có kích thước" :
                            " nối liền đoạn cùng hệ và cùng bề rộng") });
                }
                var tiepTim = new List<(Doan Doan, NetPhang Tim, string Ma)>();
                foreach (var x in timThieuHe)
                {
                    double w = x.Doan.Co.Value.W / Ft;
                    if (x.Tim.D < Math.Max(400 / Ft, w) || daGan.Any(a =>
                        CungTruc(x.Tim, a.Tim, SaiSoDauBien) && DoanChong(x.Tim, a.Tim) > SaiSoDauBien)) continue;
                    bool ChungDau(NetPhang n) => new[] { x.Tim.A, x.Tim.B }.Any(p =>
                        Math.Min(p.DistanceTo(n.A), p.DistanceTo(n.B)) <= SaiSoDauBien);
                    var he = daGan.Where(a => a.Doan.Co.Value == x.Doan.Co.Value &&
                        ChungDau(a.Tim) && Math.Abs(a.Tim.U.DotProduct(x.Tim.U)) >= SongSong)
                        .Select(a => a.Doan.Ma).Distinct().ToArray();
                    if (he.Length == 1) tiepTim.Add((x.Doan, x.Tim, he[0]));
                }
                if (tiep.Count == 0 && tiepTim.Count == 0) break;
                foreach (var d in tiep)
                {
                    if (d.Net.VienKhep != null && (tiep.Count(y => y.Net.VienKhep == d.Net.VienKhep) != 1 ||
                        daGan.Any(y => y.Tim.Net.VienKhep == d.Net.VienKhep))) continue;
                    var tim = Chieu(d.Net);
                    if (daGan.Any(x => CungTruc(tim, x.Tim, SaiSoDauBien) && DoanChong(tim, x.Tim) > SaiSoDauBien)) continue;
                    daGan.Add((d, tim));
                    kq.DoanOng.Add(d);
                }
                cho.RemoveAll(v => tiep.Any(d => d.Net.Id == v.Tim.Net.Id));
                foreach (var x in tiepTim)
                {
                    timThieuHe.Remove((x.Doan, x.Tim));
                    if (daGan.Any(a => CungTruc(x.Tim, a.Tim, SaiSoDauBien) && DoanChong(x.Tim, a.Tim) > SaiSoDauBien)) continue;
                    x.Doan.Ma = x.Ma;
                    x.Doan.CanCu = "tim CAD nối thẳng đoạn cùng tiết diện đã xác định hệ";
                    daGan.Add((x.Doan, x.Tim));
                }
            }
        }

        internal sealed class MoiNoiBien
        {
            public string A, B, Vien;
            public XYZ Pa, Pb;
        }

        internal static List<MoiNoiBien> TimMoiNoiBien(CadCanTuyen cad, IReadOnlyList<TuyenOngGioCad.Doan> plan)
        {
            var moi = new List<MoiNoiBien>();
            var tim = plan.Where(d => !d.Tron && d.HeRevit != null)
                .Select(d => (d, t: Chieu(new CadCanTuyen.Net { A = d.A, B = d.B })))
                .Where(x => x.t != null).ToLookup(x =>
                    QuyCachOngGioCad.MaHe(x.d.HeRevit.Abbreviation) ?? QuyCachOngGioCad.MaHe(x.d.HeRevit.Name));
            foreach (var vien in cad.BienKhep.GroupBy(d => d.VienKhep, StringComparer.Ordinal))
            {
                var he = QuyCachOngGioCad.MaHe(vien.First().Layer);
                if (he == null || he == "?") continue;
                var dau = vien.SelectMany(c => tim[he].Where(x => Math.Abs(RongCanh(c) - x.d.W / Ft) <= SaiSoDauBien &&
                    TaiDauTruc(x.t, c)).Select(x => (x.d, p: TamCanh(c), cap: c))).ToArray();
                if (dau.Length != 2 || dau[0].d == dau[1].d || dau[0].d.HeRevit.Id != dau[1].d.HeRevit.Id) continue;
                var a = dau[0];
                var b = dau[1];
                if (a.p.DistanceTo(b.p) <= SaiSoDauBien || a.p.DistanceTo(b.p) > 1600 / Ft) continue;
                // Mặt đầu ở hai phía biên, phần ống phải đi ra ngoài lòng phụ kiện.
                XYZ RaNgoai((TuyenOngGioCad.Doan d, XYZ p, CadCanTuyen.Net cap) x) =>
                    (x.d.A.DistanceTo(x.p) > x.d.B.DistanceTo(x.p) ? x.d.A : x.d.B) - x.p;
                var duong = b.p - a.p;
                if (RaNgoai(a).DotProduct(duong) >= 0 || RaNgoai(b).DotProduct(duong) <= 0) continue;
                moi.Add(new MoiNoiBien { A = a.d.Id, B = b.d.Id, Pa = a.p, Pb = b.p, Vien = vien.Key });
            }
            return moi.Where(m => moi.Count(n => m != n &&
                (TrungDau(m.A, m.Pa, n) || TrungDau(m.B, m.Pb, n))) == 0).ToList();
        }

        internal sealed class DauNhanhBien
        {
            public string Nhanh, Chinh, Vien;
            public XYZ DauNhanh, MatOngChinh;
        }

        internal static List<DauNhanhBien> TimDauNhanhTheoBien(CadCanTuyen cad, IReadOnlyList<TuyenOngGioCad.Doan> plan)
        {
            var vien = cad.BienKhep.GroupBy(c => c.VienKhep, StringComparer.Ordinal)
                .Select(g => (g.Key, Canh: g.ToArray(), Ma: QuyCachOngGioCad.MaHe(g.First().Layer)))
                .Where(x => x.Canh.Length == 4 && x.Ma != null && x.Ma != "?").ToLookup(x => x.Ma);
            var ds = plan.Where(d => !d.Tron && d.HeRevit != null)
                .Select(d => (d, t: Chieu(new CadCanTuyen.Net { A = d.A, B = d.B }))).Where(x => x.t != null).ToArray();
            var ketQua = new List<DauNhanhBien>();
            foreach (var nhanh in ds)
            {
                var ma = QuyCachOngGioCad.MaHe(nhanh.d.HeRevit.Abbreviation) ?? QuyCachOngGioCad.MaHe(nhanh.d.HeRevit.Name);
                var phan = vien[ma].ToArray();
                foreach (var p in new[] { nhanh.t.A, nhanh.t.B })
                {
                    var duong = p.DistanceTo(nhanh.t.A) <= SaiSoDauBien ? -nhanh.t.U : nhanh.t.U;
                    double w = nhanh.d.W / Ft;
                    bool MatDau(CadCanTuyen.Net c) => Math.Abs(RongCanh(c) - w) <= SaiSoDauBien &&
                        VuongGoc(c, duong) && Math.Abs((TamCanh(c) - p).CrossProduct(duong).Z) <= SaiSoDauBien;
                    var options = new List<DauNhanhBien>();
                    foreach (var boot in phan)
                    foreach (var dau in boot.Canh.Where(MatDau))
                    {
                        var delta = (TamCanh(dau) - p).DotProduct(duong);
                        if (delta < -SaiSoDauBien || delta > 80 / Ft) continue;
                        if (delta > SaiSoDauBien && !phan.Any(v => v.Key != boot.Key && v.Canh.Any(c => TrungCanh(c, dau)) &&
                            v.Canh.Any(c => MatDau(c) && TamCanh(c).DistanceTo(p) <= SaiSoDauBien))) continue;

                        foreach (var chan in boot.Canh.Where(c => c != dau && VuongGoc(c, duong) && RongCanh(c) > w + SaiSoDauBien))
                        foreach (var chinh in ds.Where(x => x.d != nhanh.d && x.d.HeRevit.Id == nhanh.d.HeRevit.Id &&
                            x.d.W > nhanh.d.W && Math.Abs(x.t.U.DotProduct(duong)) < 0.005))
                        {
                            var a = Phang(chan.A);
                            var b = Phang(chan.B);
                            var oa = (a - chinh.t.A).CrossProduct(chinh.t.U).Z;
                            var ob = (b - chinh.t.A).CrossProduct(chinh.t.U).Z;
                            if (Math.Abs(Math.Abs(oa) - chinh.d.W / (2 * Ft)) > SaiSoDauBien ||
                                Math.Abs(oa - ob) > SaiSoDauBien ||
                                new[] { a, b }.Any(q => (q - chinh.t.A).DotProduct(chinh.t.U) < -SaiSoDauBien ||
                                    (q - chinh.t.A).DotProduct(chinh.t.U) > chinh.t.D + SaiSoDauBien)) continue;
                            var mat = p + duong * ((a - p).DotProduct(duong));
                            if ((mat - p).DotProduct(duong) <= SaiSoDauBien ||
                                (mat - a).DotProduct(mat - b) > SaiSoDauBien * SaiSoDauBien) continue;
                            options.Add(new DauNhanhBien { Nhanh = nhanh.d.Id, Chinh = chinh.d.Id, Vien = boot.Key,
                                DauNhanh = p, MatOngChinh = mat });
                        }
                    }
                    if (options.Count == 1) ketQua.Add(options[0]);
                }
            }
            return ketQua;
        }
        static bool TrungDau(string id, XYZ p, MoiNoiBien m) =>
            (id == m.A && p.DistanceTo(m.Pa) <= SaiSoDauBien) || (id == m.B && p.DistanceTo(m.Pb) <= SaiSoDauBien);
        static bool VuongGoc(CadCanTuyen.Net c, XYZ u) =>
            Math.Abs((Phang(c.B) - Phang(c.A)).Normalize().DotProduct(u.Normalize())) <= 0.005;

        static bool TaiDauTruc(NetPhang tim, CadCanTuyen.Net c)
        {
            if (!VuongGoc(c, tim.U)) return false;
            var p = TamCanh(c);
            return Math.Min(tim.A.DistanceTo(p), tim.B.DistanceTo(p)) <= SaiSoDauBien;
        }
    }
}
