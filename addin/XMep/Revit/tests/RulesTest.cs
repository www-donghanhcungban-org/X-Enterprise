using System;
using System.Linq;
using XMEP.Core.HinhHoc;
using XMEP.Core.KhoiLuong;
using XMEP.Core.Luat;

internal static class RulesTest
{
    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        var rods = BangGiaDo.MacDinh();
        Require(rods.LamTronTy(1205) == 1200 && rods.LamTronTy(1005) == 1000 &&
            rods.LamTronTy(1105) == 1100, "Đổi cao độ so với sàn cố định");
        Require(rods.LamTronTy(1199.9) == 1190 && rods.LamTronTy(1200) == 1200, "Bước ty 10 mm");
        Require(DoiKieuOngLuat.GoiYKieuTheoTen("XMEP_V") == "V", "XMEP_V");
        Require(DoiKieuOngLuat.GoiYKieuTheoTen("HT_V") == "V", "Đọc kiểu cũ HT_V");
        Require(DoiKieuOngLuat.GoiYKieuTheoTen("XMEP_ROD") == null, "Không nhận nhầm ống tròn");
        foreach (bool daDat in new[] { false, true })
        {
            var bc = new XMEP.Core.KetQua.BaoCao("Giá đứng");
            var ong = new long[] { 23, 24 };
            bc.DauVao(ong);
            var daNeu = new System.Collections.Generic.HashSet<long>();
            if (daDat)
            {
                bc.Xong("Đặt khung", ong);
                daNeu.UnionWith(ong);
            }
            LuatGiaDoHe.BaoThieuSan(bc, "ống", ong, daNeu, id => id == 23 ? 2 : 0, id => new[] { id });
            Require(bc.SoViecConLai() == 1 && daNeu.Contains(23) && daNeu.Contains(24) == daDat,
                "Missing floor warning, placed=" + daDat);
        }
        var types = BangKieuOng.MacDinh();
        foreach (var row in types.Dong) row.DuctType = "Demo-" + row.Kieu;
        QuyetDinhKieu Choose(double width, double height, bool exists = true) =>
            DoiKieuOngLuat.QuyetDinh(HinhOng.ChuNhat, width, height, "Demo-C", types, _ => exists);
        Require(Choose(599, 300).KetLuan == KetLuanKieu.DaDung, "Keep existing duct type");
        Require(Choose(250, 600).TypeDich == "Demo-TDC" && Choose(2500, 400).TypeDich == "Demo-V",
            "Largest side at type boundary");
        Require(Choose(600, 300, false).KetLuan == KetLuanKieu.DuAnKhongCoType, "Missing type");
        foreach (var invalid in new[] { 0, -1, double.NaN, double.PositiveInfinity })
            Require(Choose(invalid, 300).KetLuan == KetLuanKieu.KichThuocLoi, "Invalid duct size");

        var rule = new LuatChia { LMaxMm = 1110, BeDayMoiNoiMm = 20 };
        Require(ChiaDot.Chia(1120, rule).Cach == CachChia.KhongChia, "Split tolerance");
        var tap = new VungCam(1000, 1250);
        var around = ChiaDot.Chia(3600, rule, new[] { tap });
        Require(around.MoiNoiMm.Any() && around.MoiNoiMm.All(x => !tap.Cham(x, 20)), "Tap interference");
        int cases = 0;
        foreach (var mirror in new[] {false, true})
        foreach (var overall in new[] {false, true})
        for (int length = 300; length <= 12000; length += 13)
        {
            var split = overall ? ChiaDot.ChiaTheoPhuBi(length, rule, null, mirror)
                                : ChiaDot.Chia(length, rule, null, mirror);
            Require(split.DotMm.All(x => x > 0) && split.MoiNoiMm.Count == split.DotMm.Count - 1 &&
                Math.Abs(split.DotMm.Sum() + split.MoiNoiMm.Count * rule.BeDayMoiNoiMm - length) < 1e-6,
                "Lost duct length " + length);
            cases++;
        }

        var supports = new LuatRaiGiaDo();
        Require(!RaiGiaDo.Rai(399, supports).ViTriMm.Any(), "Too short");
        Require(RaiGiaDo.Rai(1000, supports).ViTriMm.Single() == 500, "One support");
        var exclusion = new VungCam(2050, 2350);
        var points = RaiGiaDo.Rai(6500, supports, new[] { exclusion }).ViTriMm;
        Require(points.First() == 500 && points.Last() == 6000 && points.All(p => !exclusion.Cham(p, 0)),
            "Support clearance");
        Require(points.Zip(points.Skip(1), (a,b) => b-a).All(d => d >= 300 && d <= 1700), "Support spacing");
        Require(NhomHe.TheoPhanLoai("Sanitary") == LoaiGiaDo.OngThoatNuoc &&
                NhomHe.TheoPhanLoai("FireProtectWet") == LoaiGiaDo.OngPCCC &&
                NhomHe.TheoPhanLoai("DomesticColdWater") == LoaiGiaDo.OngCapNuoc &&
                NhomHe.TheoPhanLoai("SupplyHydronic") == LoaiGiaDo.OngChiller &&
                NhomHe.TheoPhanLoai(null) == LoaiGiaDo.OngNuocKhac, "Pipe systems");

        var section = new MucKL { Ten = "DEMO" };
        for (int i = 0; i < 396; i++) section.Dong.Add(new DongKL { Ma = "T", D = 200 + i });
        Require(ChiaSheetKL.Chia(new[] { section }).Count == 1, "396 groups");
        section.Dong.Add(new DongKL { Ma = "T", D = 700 });
        var sheets = ChiaSheetKL.Chia(new[] { section });
        Require(sheets.Count == 2 && sheets.All(sheet => sheet[0].LaTieuDe) &&
            sheets.SelectMany(sheet => sheet).Where(r => !r.LaTieuDe).Select(r => r.Dong)
                .SequenceEqual(section.Dong), "397 groups lost or duplicated rows");
        var pipe = new NutKL { Id = 1, UniqueId = "a", TenHe = "SAD", Loai = LoaiNutKL.Ong, RongMm = 500, CaoMm = 300 };
        foreach (var x in new[] { 0, 1000 })
            pipe.Them(new CongKL { Goc = new Diem3(x, 0, 0), Huong = new Diem3(x == 0 ? -1 : 1, 0, 0), TrucRong = new Diem3(0, 1, 0), RongMm = 500, CaoMm = 300 });
        NutKL Loose(long id, LoaiNutKL kind, bool outside = false) =>
            new NutKL { Id = id, UniqueId = "u" + id, TenHe = "SAD", Loai = kind, Ho = "VCD", Kieu = "500x300", NgoaiPhamViVatTu = outside };
        var loose = XepKL.Chay(new[] { pipe, Loose(2, LoaiNutKL.PhuKienOng), Loose(3, LoaiNutKL.Cut), Loose(4, LoaiNutKL.Bich),
            Loose(5, LoaiNutKL.PhuKienOng, true), Loose(6, LoaiNutKL.ThietBi) });
        Require(loose.Muc.Count == 2 && loose.Muc[0].Dong.Single().Ids.Single() == 1 && loose.Muc[0].Dong[0].CanKiem == null,
            "Loose fitting changed the duct section");
        Require(loose.Muc[1].Dong.SelectMany(d => d.Ids).SequenceEqual(new long[] { 2, 3 }) && loose.Muc[1].Dong.All(d => d.CanKiem != null && d.Ma == "?"),
            "Accessory without connector dropped");
        Require(XepKL.Chay(new[] { Loose(2, LoaiNutKL.PhuKienOng) }).SoCanKiem == 1, "Only a loose accessory");
        Console.WriteLine("PASS duct types, " + cases + " length cases, supports, systems and 396/397 groups");
    }
}
