using XEnterprise.Mep.AutoCAD.Core;
using XMEP.Core.KhoiLuong;
using XMEP.Core.Luat;
using XMEP.DimTuyen;

public sealed class XmepGreenTests
{
    static string Thay(string s, string tim, string moi, bool hoa = false) => new TimThay(tim, hoa).Thay(s, moi, out _);

    [Theory]
    [InlineData("%%c100 cao", "c", "X", "%%c100 Xao")]
    [InlineData("%%D25 %%p5 dp", "d", "", "%%D25 %%p5 p")]
    [InlineData("%%uPIPE%%u u", "u", "v", "%%uPIPE%%u v")]
    [InlineData("%%216100", "2", "3", "%%216100")]
    [InlineData("\\U+00D8100 0", "0", "9", "\\U+00D8199 9")]
    [InlineData("50%%%", "%", " phần trăm", "50 phần trăm")]
    [InlineData("50%%%", "50%", "60%", "60%")]
    [InlineData("50%%%", "50%%", "x", "50%%%")]
    [InlineData("a%%c", "a%", "x", "a%%c")]
    public void Khong_cat_ngang_ma_autocad(string s, string tim, string moi, string mong) => Assert.Equal(mong, Thay(s, tim, moi));

    [Theory]
    [InlineData("%%c100", "Ø100", "DN100")]
    [InlineData("%%C100", "%%c100", "DN100")]
    [InlineData("Ø100", "%%c100", "DN100")]
    [InlineData("\\U+2205100", "Ø100", "DN100")]
    public void Ky_hieu_khop_ca_ky_tu_va_ma(string s, string tim, string moi) => Assert.Equal(moi, Thay(s, tim, moi, true));

    [Fact]
    public void Thay_chu_thuong_giu_hanh_vi_cu()
    {
        Assert.Equal("$1 b $1", Thay("a b A", "a", "$1"));
        Assert.Equal("x b A", Thay("a b A", "a", "x", true));
        Assert.Equal("Ống NƯỚC", Thay("ống NƯỚC", "ỐNG", "Ống"));
        Assert.Equal("ba", Thay("aaa", "aa", "b"));
        Assert.Equal("", Thay("", "a", "b"));
        Assert.Equal(3, new TimThay("a", false).Dem("aAa"));
    }

    static Dictionary<int, object>[] Ong(int dn, string he, long handle) =>
        [new() { [1001] = "XE_CTN" }, new() { [1000] = he }, new() { [1071] = dn }, new() { [1040] = 2.0 }, new() { [1005] = handle.ToString("X") }];

    static string DuLieu(int dn, string he, long handle) => TrungDuong.DuLieu(Ong(dn, he, handle).SelectMany(x => x));

    [Fact]
    public void Ong_trung_hinh_khac_dn_hoac_he_la_du_lieu_khac()
    {
        Assert.Equal(DuLieu(100, "CAP", 0x1A), DuLieu(100, "CAP", 0x2B)); // chỉ khác nhãn đang gắn
        Assert.NotEqual(DuLieu(100, "CAP", 1), DuLieu(80, "CAP", 1));
        Assert.NotEqual(DuLieu(100, "CAP", 1), DuLieu(100, "THOAT", 1));
        Assert.NotEqual(DuLieu(100, "CAP", 1), TrungDuong.DuLieu([]));
        Assert.Equal("", TrungDuong.DuLieu([]));
    }

    [Fact]
    public void Dau_tao_menu_chi_tinh_khi_phien_ghi_no_da_chet()
    {
        var gio = new DateTime(2027, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var dau = DauTaoMenu.NoiDung(42, gio);
        Assert.False(DauTaoMenu.BiDungNgang(dau, pid => pid == 42 ? gio : null)); // phiên khác đang tạo menu
        Assert.True(DauTaoMenu.BiDungNgang(dau, _ => null));
        Assert.True(DauTaoMenu.BiDungNgang(dau, _ => gio.AddSeconds(9))); // pid cấp lại
        Assert.True(DauTaoMenu.BiDungNgang("2026-12-30T10:00:00", _ => gio)); // dấu bản cũ
        Assert.True(DauTaoMenu.BiDungNgang("", _ => gio));
        Assert.NotEqual(DauTaoMenu.TenTep(1), DauTaoMenu.TenTep(2));
    }

    static DongOngBo<string> D(string khoa, bool noi, params long[] ids) => new() { Khoa = khoa, LaNoi = noi, Ids = ids };

    // ống 1 và 2, chia mỗi ống hai đoạn, một mối nối trong ống và một mối nối giữa hai ống
    static readonly DongOngBo<string>[] Nguyen = [D("1", false, 1), D("2", false, 2), D("CO", false, 3)];
    static readonly DongOngBo<string>[] Chia3 =
        [D("1a", false, 1), D("1n", true, 1), D("1b", false, 1), D("2a", false, 2), D("2n", true, 2), D("2b", false, 2), D("12", true, 1, 2), D("CO", false, 3)];

    [Fact]
    public void Ong_da_loai_khong_quay_lai_khi_tich_hoac_bo_tich_chia()
    {
        var bo = new HashSet<string> { "1", "CO" };
        Assert.Equal(0, GiuDongBo.Chuyen(Nguyen, Chia3, bo));
        Assert.Equal(["1a", "1b", "1n", "CO"], bo.Order());
        Assert.Equal(0, GiuDongBo.Chuyen(Chia3, Nguyen, bo));
        Assert.Equal(["1", "CO"], bo.Order());
    }

    [Fact]
    public void Moi_noi_giua_hai_ong_theo_hai_ong_da_loai()
    {
        var bo = new HashSet<string> { "1", "2" };
        GiuDongBo.Chuyen(Nguyen, Chia3, bo);
        Assert.Contains("12", bo);
        GiuDongBo.Chuyen(Chia3, Nguyen, bo);
        Assert.Equal(["1", "2"], bo.Order());
        bo.Remove("2"); // người dùng lấy lại ống 2 rồi chia tiếp: mối nối phải được tính
        GiuDongBo.Chuyen(Nguyen, Chia3, bo);
        Assert.Equal(["1a", "1b", "1n"], bo.Order());
    }

    [Fact]
    public void Ong_loai_mot_phan_duoc_bao_va_nho_lai_khi_chia_nhu_cu()
    {
        var bo = new HashSet<string> { "1a", "12" };
        Assert.Equal(1, GiuDongBo.Chuyen(Chia3, Nguyen, bo));
        Assert.DoesNotContain("1", bo);
        Assert.Equal(0, GiuDongBo.Chuyen(Nguyen, Chia3, bo));
        Assert.Equal(["12", "1a"], bo.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Chi_loai_moi_noi_thi_ong_khong_bi_loai()
    {
        var bo = new HashSet<string> { "1n" };
        Assert.Equal(0, GiuDongBo.Chuyen(Chia3, Nguyen, bo));
        Assert.DoesNotContain("1", bo);
        Assert.Equal(0, GiuDongBo.Chuyen(Nguyen, [], bo));
        Assert.Equal(0, GiuDongBo.Chuyen([], Nguyen, bo));
    }

    [Fact]
    public void Phu_kien_thu_dau_ong_doc_tim_la_giu_tim()
    {
        // cút ở (0,0): đầu gần lùi 57, đầu kia đã bị cút trước thu từ 3000 còn 2943
        Assert.True(TimSauNoi.Giu((0, 0, 0), (2943, 0, 0), (57, 0, 0), (2943, 0, 0)));
        Assert.True(TimSauNoi.Giu((0, 0, 0), (2943, 0, 0), (0, 0, 0), (2943, 0, 0)));
        Assert.False(TimSauNoi.Giu((0, 0, 0), (2943, 0, 0), (57, 1, 0), (2943, 0, 0))); // lệch ngang
        Assert.False(TimSauNoi.Giu((0, 0, 0), (2943, 0, 0), (57, 0, 0), (2950, 0, 0))); // đầu kia dịch
        Assert.False(TimSauNoi.Giu((0, 0, 0), (2943, 0, 0), (-5, 0, 0), (2943, 0, 0))); // kéo quá nút
        Assert.False(TimSauNoi.Giu((0, 0, 0), (40, 0, 0), (57, 0, 0), (40, 0, 0))); // ống bị đảo chiều
        Assert.False(TimSauNoi.Giu((0, 0, 0), (0, 0, 0), (0, 0, 0), (0, 0, 0)));
    }

    [Fact]
    public void Nut_la_giao_cua_hai_tim_du_ong_dat_cheo()
    {
        Assert.True(TimSauNoi.GiaoTaiNut((0, 0, 0), (60, 60, 0), (900, 900, 0), (-60, 60, 0), (-900, 900, 0)));
        Assert.False(TimSauNoi.GiaoTaiNut((0, 0, 0), (60, 0, 0), (900, 0, 0), (-60, 0, 0), (-900, 0, 0))); // thẳng hàng: không xác định nút
        Assert.False(TimSauNoi.GiaoTaiNut((0, 0, 0), (60, 60, 0), (900, 900, 0), (-60, 70, 0), (-900, 910, 0)));
        Assert.False(TimSauNoi.GiaoTaiNut((0, 0, 0), (0, 0, 0), (0, 0, 0), (-60, 60, 0), (-900, 900, 0)));
    }

    [Fact]
    public void Dim_cu_trung_mot_doan_thi_chi_dien_khoang_con_thieu()
    {
        string[] chuoi = ["m0", "u12", "u23", "u34", "m4"];
        Assert.Equal(1, PhuDoan.ViTri(chuoi, ["u34", "u23", "u12"]));
        Assert.Equal(0, PhuDoan.ViTri(chuoi, chuoi));
        Assert.Equal([(0, 1), (3, 1)], PhuDoan.Trong([false, true, true, false]));
        Assert.Empty(PhuDoan.Trong([true, true]));
        Assert.Equal([(0, 2)], PhuDoan.Trong([false, false]));
    }

    [Fact]
    public void Noi_them_dot_lam_moc_cuoi_cu_bien_mat_thi_bao_chong()
    {
        // tuyến 3 đốt có mốc cuối m3. Nối đốt 4: m3 thành tâm bích u34
        string[] chuoi = ["m0", "u12", "u23", "u34", "m4"];
        Assert.Equal(-1, PhuDoan.ViTri(chuoi, ["m0", "u12", "u23", "m3"]));
        Assert.Equal(-1, PhuDoan.ViTri(chuoi, ["m0", "u23"])); // bỏ cách mốc
        Assert.Equal(-1, PhuDoan.ViTri(chuoi, ["m0"]));
        Assert.True(PhuDoan.Chong(0, 4440, 3330, 0, 1));
        Assert.False(PhuDoan.Chong(0, 4440, 4440, 5550, 1)); // nối đuôi, chung mốc
        Assert.False(PhuDoan.Chong(0, 4440, 5000, 5550, 1));
    }
}
