using System.Runtime.CompilerServices;
using System.Text;
using System.Xml.Linq;
using XMEP.Core.Luat;
using XMEP.Issue;

public sealed class XmepTepTests : IDisposable
{
    readonly string _goc = Directory.CreateTempSubdirectory("xmep-tep-").FullName;

    public void Dispose() => Directory.Delete(_goc, true);

    static XDocument Xml(params string[] uid) => new(new XElement("QuyCach", new XAttribute("version", 1),
        uid.Select(u => new XElement("PhuKien", new XAttribute("uid", u), u))));

    static string[] Uid(XDocument? x) => x!.Root!.Elements().Select(e => (string)e.Attribute("uid")!).ToArray();

    string Tep => Path.Combine(_goc, "QuyCach", "a.xml");

    [Fact]
    public void Luu_thay_tep_cu_va_khong_de_lai_tep_phu()
    {
        Assert.Null(KhoXml.Doc(Tep));
        KhoXml.Luu(Xml("1"), Tep);
        KhoXml.Luu(Xml("1", "2"), Tep);
        Assert.Equal(["1", "2"], Uid(KhoXml.Doc(Tep)));
        Assert.Equal([Tep], Directory.GetFiles(Path.GetDirectoryName(Tep)!));
    }

    [Fact]
    public void Replace_loi_sau_khi_doi_ten_tep_chinh_van_con_ban_cu()
    {
        KhoXml.Luu(Xml("1"), Tep);
        // ERROR_UNABLE_TO_MOVE_REPLACEMENT_2: tệp chính đã thành .cu, tệp tạm chưa vào chỗ
        Assert.Throws<IOException>(() => KhoXml.Luu(Xml("1", "2"), Tep, (_, chinh, cu) =>
        {
            File.Move(chinh, cu);
            throw new IOException("1177");
        }));
        Assert.Equal(["1"], Uid(KhoXml.Doc(Tep)));
        Assert.True(File.Exists(Tep));
    }

    [Fact]
    public void Mat_dien_giua_luc_thay_thi_doc_ban_cu()
    {
        KhoXml.Luu(Xml("1"), Tep);
        File.Move(Tep, KhoXml.BanCu(Tep));
        Assert.Equal(["1"], Uid(KhoXml.Doc(Tep)));
        KhoXml.Luu(Xml("1", "2"), Tep);
        Assert.Equal(["1", "2"], Uid(KhoXml.Doc(Tep)));
        Assert.False(File.Exists(KhoXml.BanCu(Tep)));
    }

    [Fact]
    public void Gop_khoa_cu_giu_ban_moi_khi_trung()
    {
        var moi = Xml("1");
        moi.Root!.Elements().Single().Value = "mới";
        Assert.Equal(1, KhoXml.Gop(moi.Root, Xml("1", "2").Root));
        Assert.Equal(["1", "2"], Uid(moi));
        Assert.Equal("mới", moi.Root.Elements().First().Value);
        Assert.Equal(0, KhoXml.Gop(moi.Root, Xml("2").Root));
    }

    [Fact]
    public void Han_cho_tinh_tu_lan_co_tien_do_gan_nhat()
    {
        var han = new HanTienDo(TimeSpan.FromMinutes(8));
        Assert.False(han.QuaHan(0, TimeSpan.Zero));
        Assert.False(han.QuaHan(1, TimeSpan.FromMinutes(7)));
        Assert.False(han.QuaHan(1, TimeSpan.FromMinutes(14))); // tổng 14 phút nhưng mới đứng yên 7 phút
        Assert.True(han.QuaHan(1, TimeSpan.FromMinutes(15.1)));
        Assert.False(han.QuaHan(2, TimeSpan.FromMinutes(16)));
    }

    [Theory]
    [InlineData(true, 2, 5, false, true)]
    [InlineData(true, 2, 5, true, false)] // Revit đã dừng: AutoCAD treo thì hạn tám phút phải chạy lại
    [InlineData(true, 5, 5, false, false)]
    [InlineData(false, 0, 5, false, false)]
    public void Chi_ngung_tinh_han_khi_Revit_con_dua_Sheet(bool noiTiep, int daCo, int tong, bool daDung, bool cho) =>
        Assert.Equal(cho, HanTienDo.ChoSheet(noiTiep, daCo, tong, daDung));

    [Fact]
    public void Cho_Revit_con_song_thi_khong_co_han()
    {
        using var song = new ChoRevit(Environment.ProcessId.ToString());
        Assert.False(song.Thoi(TimeSpan.FromHours(3)));
        using var chet = new ChoRevit(int.MaxValue.ToString());
        Assert.True(chet.Thoi(TimeSpan.Zero));
        foreach (var la in new[] { null, "", "abc", "-1" })
        {
            using var khongRo = new ChoRevit(la);
            Assert.False(khongRo.Thoi(TimeSpan.FromMinutes(7)));
            Assert.True(khongRo.Thoi(TimeSpan.FromMinutes(9)));
        }
    }

    [Fact]
    public void Don_QA_chi_xoa_dung_mau_ten_va_qua_han()
    {
        var luc = new DateTime(2027, 1, 20, 8, 0, 0);
        string Tao(string ten, int ngayGhi, int? ngayTep = null, int? ngayCon = null)
        {
            var con = Directory.CreateDirectory(Path.Combine(_goc, ten, "Run1")).FullName;
            var d = Path.GetDirectoryName(con)!;
            File.WriteAllText(Path.Combine(con, "001.dwg"), "x");
            File.SetLastWriteTime(Path.Combine(con, "001.dwg"), luc.AddDays(-(ngayTep ?? ngayGhi)));
            Directory.SetLastWriteTime(con, luc.AddDays(-(ngayCon ?? ngayGhi)));
            Directory.SetLastWriteTime(d, luc.AddDays(-ngayGhi));
            return d;
        }
        var cu = Tao("QA_20261230_170636_686_cabe6", 20);
        string[] giu =
        [
            Tao("QA_20261230_190127_965_0fcfb", 3), // mới ghi lại
            Tao("QA_20270119_190127_965_0fcfb", 30), // tên mới hơn mốc ghi
            Tao("QA_20261230_190127_965_0fcfc", 20, ngayTep: 2), // sửa tệp bên trong, thư mục ngoài không đổi giờ
            Tao("QA_20261230_190127_965_0fcfd", 20, ngayCon: 2), // chép tệp có giờ cũ vào thư mục con
            Tao("QA_du_an", 400), Tao("QA_20261230_170636_686_cabe6_giu", 400), Tao("Ho_so", 400), Tao("QA_20269930_170636_686_cabe6", 400)
        ];
        Assert.Equal(1, DonQA.Chay(_goc, luc));
        Assert.False(Directory.Exists(cu));
        Assert.All(giu, d => Assert.True(File.Exists(Path.Combine(d, "Run1", "001.dwg"))));
        Assert.Equal(0, DonQA.Chay(Path.Combine(_goc, "khong-co"), luc));
    }

    [Fact]
    public void Anh_trong_add_in_khong_mang_duong_dan_may()
    {
        var goc = Path.GetFullPath(Path.Combine(ThuMucNay(), "..", "..", "XMep"));
        var anh = Directory.GetFiles(goc, "*.png", SearchOption.AllDirectories)
            .Where(p => !p.Split(Path.DirectorySeparatorChar).Intersect(["bin", "obj"]).Any()).ToArray();
        Assert.NotEmpty(anh);
        Assert.DoesNotContain(anh, p => Encoding.Latin1.GetString(File.ReadAllBytes(p)).Contains(@":\Users\", StringComparison.OrdinalIgnoreCase));
    }

    static string ThuMucNay([CallerFilePath] string tep = "") => Path.GetDirectoryName(tep)!;
}
