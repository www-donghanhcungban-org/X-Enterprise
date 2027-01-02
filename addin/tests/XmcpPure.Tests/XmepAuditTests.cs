using System.Collections.Concurrent;
using XEnterprise.Mep.AutoCAD.Core;
using XMEP.Core.Luat;
using XMEP.DoiLevel;

public sealed class XmepAuditTests
{
    static Dinh[] V(params double[] xyz) =>
        Enumerable.Range(0, xyz.Length / 3).Select(i => new Dinh(xyz[3 * i], xyz[3 * i + 1], xyz[3 * i + 2])).ToArray();

    static bool Trung(Dinh[] a, Dinh[] b, bool kin = false) =>
        TrungDuong.Trung(a, new double[a.Length], kin, b, new double[b.Length], kin, 1);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Duong_khac_cao_do_khong_phai_ban_trung(bool kin)
    {
        var a = V(0, 0, 3000, 5000, 0, 3000, 5000, 2000, 3000);
        Assert.True(Trung(a, V(5000, 2000, 3000.5, 5000, 0, 3000.5, 0, 0, 3000.5), kin));
        Assert.False(Trung(a, V(0, 0, 3400, 5000, 0, 3400, 5000, 2000, 3400), kin));
        Assert.False(Trung(a, V(5000, 2000, 3400, 5000, 0, 3400, 0, 0, 3400), kin));
    }

    [Fact]
    public void Line_doc_chi_trung_khi_ca_hai_dau_cung_cao_do()
    {
        var a = V(0, 0, 3000, 5000, 0, 2900);
        Assert.True(Trung(a, V(5000, 0, 2900, 0, 0, 3000)));
        Assert.False(Trung(a, V(0, 0, 3000, 5000, 0, 3000)));
        Assert.False(Trung(a, V(0, 0, 2900, 5000, 0, 3000)));
        Assert.False(Trung(V(0, 0, 0, 0, 0, 3000), V(0, 0, 3000, 0, 0, 6000)));
    }

    [Fact]
    public void Line_chong_mot_phan_phai_cung_cao_do()
    {
        var a = V(0, 0, 3000, 5000, 0, 3000);
        bool Chong(Dinh[] b, out double tu, out double den) => TrungDuong.ChongDoan(a[0], a[1], b[0], b[1], 1, out tu, out den);
        Assert.True(Chong(V(6000, 0, 3000, 1000, 0, 3000), out var tu, out var den));
        Assert.Equal((1000, 5000), (tu, den));
        Assert.False(Chong(V(1000, 0, 3400, 6000, 0, 3400), out _, out _));
        // cắt nhau trên mặt đứng, chỉ gặp cao độ tại một điểm
        Assert.False(Chong(V(0, 0, 2900, 5000, 0, 3100), out _, out _));
    }

    static void TrongThuMuc(Action<string, string> thu)
    {
        var d = Path.Combine(Path.GetTempPath(), "xmcp-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        try { thu(d, Path.Combine(d, "settings.txt")); }
        finally { Directory.Delete(d, true); }
    }

    [Fact]
    public void Nhieu_phien_ghi_cung_luc_khong_mat_khoa() => TrongThuMuc((d, p) =>
    {
        File.WriteAllText(p, "DonVi=m\n");
        var loi = new ConcurrentQueue<Exception>();
        var luong = Enumerable.Range(0, 8).Select(t => new Thread(() =>
        {
            try { for (int i = 0; i < 12; i++) KhoCaiDat.Sua(p, $"k{t}.{i}", "=ống " + i); }
            catch (Exception ex) { loi.Enqueue(ex); }
        })).ToList();
        luong.ForEach(t => t.Start());
        luong.ForEach(t => t.Join());
        Assert.Empty(loi);
        var map = KhoCaiDat.Doc(p);
        Assert.Equal("m", map["donvi"]);
        Assert.Equal(97, map.Count);
        Assert.Equal("=ống 11", map["k7.11"]);
        Assert.Single(Directory.GetFiles(d));
    });

    [Fact]
    public void Doc_loi_thi_bao_loi_va_khong_ghi_de() => TrongThuMuc((d, p) =>
    {
        File.WriteAllText(p, "DonVi=m\nTyLe=50\n");
        using (File.Open(p, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => KhoCaiDat.Doc(p));
            Assert.ThrowsAny<IOException>(() => KhoCaiDat.Sua(p, "CaoChu", "3"));
        }
        Assert.Equal("DonVi=m\nTyLe=50\n", File.ReadAllText(p));
        Assert.Single(Directory.GetFiles(d));
        Assert.Equal(3, KhoCaiDat.Sua(p, "CaoChu", "3").Count);
    });

    [Fact]
    public void Ghi_loi_thi_giu_tep_cu_va_don_tep_tam() => TrongThuMuc((d, p) =>
    {
        File.WriteAllText(p, "DonVi=m\n");
        // Windows: tệp đang mở chỉ cho đọc thì bước thay tệp lỗi. Linux (CI) không khoá được bước thay, chỉ khoá được
        // bước đọc bằng FileShare.None. Cả hai đều phải ném IOException và giữ nguyên tệp cũ.
        var chiaSe = OperatingSystem.IsWindows() ? FileShare.Read : FileShare.None;
        using (File.Open(p, FileMode.Open, FileAccess.Read, chiaSe))
            Assert.ThrowsAny<IOException>(() => KhoCaiDat.Sua(p, "TyLe", "50"));
        Assert.Equal("DonVi=m\n", File.ReadAllText(p));
        Assert.Single(Directory.GetFiles(d));
    });

    [Fact]
    public void Tep_chua_co_thi_tao_moi() => TrongThuMuc((d, p) =>
    {
        Assert.Empty(KhoCaiDat.Doc(p));
        KhoCaiDat.Sua(p, "TyLe", "50");
        Assert.Equal("50", KhoCaiDat.Doc(p)["TyLe"]);
    });

    static ThongTinOng Ong(string he, int dn, double doc = 0) => new() { He = he, Dn = dn, Doc = doc };

    [Fact]
    public void Noi_ong_cung_he_va_dn_thi_giu_du_lieu()
    {
        Assert.Equal(CachGop.CungOng, GopOng.Xet([Ong("TN", 100, 1), Ong("TN", 100, 1)], out var kq));
        Assert.Equal(("TN", 100, 1.0), (kq.He, kq.Dn, kq.Doc));
        Assert.Equal(CachGop.CungOng, GopOng.Xet([Ong("TN", 100, 1), Ong("TN", 100, 2)], out kq));
        Assert.Equal(0, kq.Doc);
    }

    [Fact]
    public void Khong_noi_ong_khac_he_khac_dn_hoac_lan_duong_thuong()
    {
        Assert.Equal(CachGop.DuongThuong, GopOng.Xet([null!, null!], out var kq));
        Assert.Null(kq);
        Assert.Equal(CachGop.DuongThuong, GopOng.Xet([], out _));
        Assert.Equal(CachGop.KhacOng, GopOng.Xet([Ong("TN", 100), Ong("TN", 80)], out _));
        Assert.Equal(CachGop.KhacOng, GopOng.Xet([Ong("TN", 100), Ong("CN", 100)], out _));
        Assert.Equal(CachGop.KhacOng, GopOng.Xet([null!, Ong("TN", 100)], out _));
    }

    [Fact]
    public void Doi_level_khong_ghi_xong_khi_khong_doi_duoc()
    {
        var kq = KetQuaDoiLevel.Lap(0, 0, [12L, 15L], ["GIỮ 12 | phần tử ghim", "Thử lại tự động: lô 15 (1)"]);
        Assert.DoesNotContain("Xong", kq.Cau);
        Assert.Contains("giữ nguyên 2", kq.Cau);
        Assert.Contains("12: phần tử ghim", kq.ChiTiet);
        Assert.Contains("15: ", kq.ChiTiet);
        Assert.False(kq.TronVen);
        var san = KetQuaDoiLevel.Lap(0, 3, [], []);
        Assert.DoesNotContain("Xong", san.Cau);
        Assert.Contains("3", san.Cau);
        Assert.Null(san.ChiTiet);
    }

    [Fact]
    public void Doi_level_neu_so_doi_va_so_giu()
    {
        var kq = KetQuaDoiLevel.Lap(5, 1, [7L], ["GIỮ 7 | lệch lần một", "GIỮ 7 | mất kết nối | 2 mm"]);
        Assert.Equal("Xong · đổi 5, giữ nguyên 1, đã đúng tầng 1", kq.Cau);
        Assert.Equal("7: mất kết nối | 2 mm", kq.ChiTiet);
        Assert.False(kq.TronVen);
        Assert.True(KetQuaDoiLevel.Lap(5, 0, [], []).TronVen);
    }

    [Fact]
    public void Gia_cua_tuyen_lech_cao_do_thi_bao_khong_dat_chong()
    {
        Assert.Equal(KetQuaKhopGia.DaCo, KhopGiaCu.Ngang(59.9, 100, true, 100, 15));
        // ống chồng hoặc đi cạnh vẫn có giá riêng
        Assert.Equal(KetQuaKhopGia.Khong, KhopGiaCu.Ngang(150, 0, false, 100, 100));
        Assert.Equal(KetQuaKhopGia.Khong, KhopGiaCu.Ngang(0, 40, false, 100, 15));
        Assert.Equal(KetQuaKhopGia.Khong, KhopGiaCu.Ngang(150, 101, true, 100, 15));
        // ống 300 đổi thành 600: đáy ống hạ 150 mm, giá cũ vẫn ở cao độ cũ
        Assert.Equal(KetQuaKhopGia.LechCao, KhopGiaCu.Ngang(150, 0, true, 100, 100));
        Assert.Equal(KetQuaKhopGia.LechCao, KhopGiaCu.Ngang(-60, 100, true, 100, 15));
    }

    [Theory]
    [InlineData(3600)]
    [InlineData(-3600)]
    [InlineData(500.1)]
    [InlineData(-500.1)]
    public void Gia_chep_sang_tang_khac_khong_chan_dat_gia_moi(double lechCao)
    {
        // chép cả tầng giữ nguyên XMEP_Ong: cùng ống, cùng vị trí mặt bằng, khác cao độ tầng
        Assert.Equal(KetQuaKhopGia.Khong, KhopGiaCu.Ngang(lechCao, 0, true, 100, 15));
    }

    [Theory]
    [InlineData(500)]
    [InlineData(-500)]
    [InlineData(60)]
    public void Gia_cu_trong_tran_lech_cao_van_bao_can_kiem(double lechCao) =>
        Assert.Equal(KetQuaKhopGia.LechCao, KhopGiaCu.Ngang(lechCao, 0, true, 100, 15));

    static VungKin<int> Vung(int ma, string loai, double? dienTich, params int[] duongBao) =>
        new() { Ma = ma, Layer = "0", Loai = loai, DienTich = dienTich, DuongBao = duongBao };

    [Fact]
    public void Duong_bao_cua_hatch_lien_ket_khong_cong_doi()
    {
        // polyline ngoài 1, lỗ 2, hatch 3 liên kết cả hai; polyline 4 đứng riêng. Đường bao nằm trước hoặc sau hatch đều bỏ.
        var giu = CongVung.Loc([Vung(1, "Polyline kín", 100), Vung(3, "Hatch", 75, 1, 2), Vung(2, "Polyline kín", 25), Vung(4, "Polyline kín", 9)],
            out int soDuongBao, out int soHong);
        Assert.Equal([3, 4], giu.Select(v => v.Ma));
        Assert.Equal(84, giu.Sum(v => v.DienTich));
        Assert.Equal((2, 0), (soDuongBao, soHong));
    }

    [Fact]
    public void Vung_khong_co_hatch_lien_ket_giu_nguyen()
    {
        // hatch không liên kết; hatch liên kết có đường bao ngoài vùng chọn
        var kin = Vung(4, "Polyline kín", 0);
        kin.DuongBao = null;
        var giu = CongVung.Loc([Vung(1, "Polyline kín", 100), Vung(2, "Hatch", 100), Vung(3, "Hatch", 50, 99), kin], out int soDuongBao, out int soHong);
        Assert.Equal([1, 2, 3, 4], giu.Select(v => v.Ma));
        Assert.Equal((0, 0), (soDuongBao, soHong));
        Assert.Empty(CongVung.Loc(new List<VungKin<int>>(), out _, out _));
    }

    [Fact]
    public void Hatch_khong_tinh_duoc_thi_dem_de_bao()
    {
        var giu = CongVung.Loc([Vung(1, "Polyline kín", 100), Vung(2, "Hatch", null, 1)], out int soDuongBao, out int soHong);
        Assert.Empty(giu);
        Assert.Equal((1, 1), (soDuongBao, soHong));
    }

    [Fact]
    public void Nhap_block_neu_ten_block_con_trung()
    {
        var banVe = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "VAN", "Tay", "*U1", "Đế" };
        Assert.Equal(["Tay", "VAN", "Đế"], BlockCon.TrungTen(["VAN", "van", "*U1", "Moi", "Tay", "Đế"], banVe.Contains));
        Assert.Empty(BlockCon.TrungTen([], banVe.Contains));
        Assert.Empty(BlockCon.TrungTen(["*U1", "Moi"], banVe.Contains));
    }

    [Fact]
    public void Block_con_trung_ten_chi_khac_khi_noi_dung_khac()
    {
        string la = BlockCon.KhongRo + "Hatch";
        Assert.True(BlockCon.Giong(["Line;0,0", "Circle;5"], ["Line;0,0", "Circle;5"]));
        Assert.True(BlockCon.Giong([], []));
        Assert.False(BlockCon.Giong(["Line;0,0"], ["Line;0,1"]));
        Assert.False(BlockCon.Giong(["Line;0,0"], ["Line;0,0", "Circle;5"]));
        Assert.Null(BlockCon.Giong(["Line;0,0", la], ["Line;0,0", la])); // có phần không đọc hết: không dám nói giống
        Assert.Null(BlockCon.Giong(["Line;0,0"], [BlockCon.KhongRo + "Line;0,0"])); // một bên có thêm từ điển mở rộng
        Assert.False(BlockCon.Giong([la, "Line;0,0"], [la, "Line;0,1"]));
    }

    [Fact]
    public void Ong_dung_khong_nhan_gia_cua_ong_ben_canh()
    {
        Assert.True(KhopGiaCu.Dung(80, 0, true, 34));
        Assert.True(KhopGiaCu.Dung(5, 5, false, 34));
        Assert.False(KhopGiaCu.Dung(101, 0, true, 34));
        // ống không đọc được cỡ vẫn nhận giá đặt đúng tim
        Assert.True(KhopGiaCu.Dung(0, 0, false, 0));
        // hai ống DN25 ngoài 34 mm, tim cách 80 mm
        Assert.False(KhopGiaCu.Dung(80, 0, false, 34));
        Assert.False(KhopGiaCu.Dung(0, -80, false, 34));
    }

    static (double, double, double) P(double x, double y, double z) => (x, y, z);

    [Fact]
    public void Ong_cung_tim_cung_cao_do_bi_phat_hien()
    {
        var (a, b) = (P(0, 0, 3000), P(5000, 0, 3000));
        Assert.Equal(5000, TimOngTrung.Chong(a, b, P(6000, 1, 3001), P(-100, 1, 3001)), 3);
        Assert.Equal(0, TimOngTrung.Chong(a, b, P(0, 0, 3100), P(5000, 0, 3100)));
        // CAD ghi cốt đáy: đổi cỡ làm tim dời nửa chiều cao, hai thân ống vẫn đâm nhau
        Assert.Equal(5000, TimOngTrung.Chong(a, b, P(0, 0, 3100), P(5000, 0, 3100), 450), 3);
        Assert.Equal(0, TimOngTrung.Chong(a, b, P(0, 50, 3000), P(5000, 50, 3000), 450));
        // nối đuôi, vuông góc
        Assert.Equal(0, TimOngTrung.Chong(a, b, b, P(9000, 0, 3000)));
        Assert.Equal(0, TimOngTrung.Chong(a, b, P(2000, 0, 3000), P(2000, 900, 3000)));
        // ống đứng
        Assert.Equal(1000, TimOngTrung.Chong(P(0, 0, 0), P(0, 0, 3000), P(1, 0, 5000), P(1, 0, 2000)), 3);
        Assert.Equal(0, TimOngTrung.Chong(P(0, 0, 0), P(0, 0, 3000), P(-500, 0, 1000), P(500, 0, 1000)));
    }

    [Fact]
    public void Ong_mang_khoa_da_doi_bi_phat_hien()
    {
        var (a, b) = (P(0, 0, 3000), P(5000, 0, 3000));
        Assert.True(TimOngTrung.ConTrenTim(a, b, P(150, 0, 3000), P(4800, 0, 3000)));
        Assert.True(TimOngTrung.ConTrenTim(a, b, P(3000, 0, 3000), a));
        Assert.False(TimOngTrung.ConTrenTim(a, b, P(0, 300, 3000), P(5000, 300, 3000)));
        Assert.False(TimOngTrung.ConTrenTim(a, b, P(0, 0, 3300), P(5000, 0, 3300)));
        Assert.False(TimOngTrung.ConTrenTim(a, b, P(4000, 0, 3000), P(9000, 0, 3000)));
        // đầu ống bị kéo nghiêng
        Assert.False(TimOngTrung.ConTrenTim(a, b, a, P(5000, 0, 3100)));
    }
}
