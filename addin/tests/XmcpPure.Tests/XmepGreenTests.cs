using XEnterprise.Mep.AutoCAD.Core;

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
}
