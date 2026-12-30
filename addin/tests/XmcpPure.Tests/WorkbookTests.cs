using System.Runtime.CompilerServices;
using XMEP.Revit.Lenh;

public sealed class WorkbookTests
{
    [Fact]
    public async Task Concurrent_views_get_distinct_names_and_keep_previous_workbooks()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string report = Path.Combine(folder.FullName, "Điều hòa.xlsx");
            File.WriteAllText(report, "original");
            var jobs = Enumerable.Range(1, 8).Select(id => Task.Run(() =>
            {
                var temp = Path.Combine(folder.FullName, id + ".tmp");
                File.WriteAllText(temp, "row " + id);
                var saved = ExcelAnToan.LuuKhongTrung(temp, report);
                Assert.Equal("row " + id, File.ReadAllText(saved));
                return saved;
            })).ToArray();
            var results = await Task.WhenAll(jobs);
            Assert.Equal(8, results.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Equal(9, folder.GetFiles("*.xlsx").Length);
            for (int i = 0; i < results.Length; i++)
                Assert.Equal("row " + (i + 1), File.ReadAllText(results[i]));
            Assert.Equal("original", File.ReadAllText(report));
            Assert.Empty(folder.GetFiles("*.tmp"));
        }
        finally { folder.Delete(true); }
    }

    [Theory]
    [InlineData("MEP.xlsm")]
    [InlineData("MEP.xlsx.txt")]
    [InlineData("MEP")]
    public void Reject_mislabeled_view_exports(string path)
    {
        Assert.Throws<ArgumentException>(() => ExcelAnToan.YeuCauXlsx(path));
    }

    [Fact]
    public void Late_export_never_replaces_the_winning_workbook()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var slow = Path.Combine(dir.FullName, "slow.tmp");
            var fast = Path.Combine(dir.FullName, "fast.tmp");
            var path = Path.Combine(dir.FullName, "Ống.xlsx");
            File.WriteAllText(slow, "A");
            File.WriteAllText(fast, "B");
            ExcelAnToan.LuuMoi(fast, path);
            Assert.ThrowsAny<IOException>(() => ExcelAnToan.LuuMoi(slow, path));
            Assert.Equal("B", File.ReadAllText(path));
        }
        finally { dir.Delete(true); }
    }

    static string Exporter([CallerFilePath] string source = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(source)!, "../../XMep/Revit/src/Main/XuatExcelKL.cs"));

    [Fact]
    public void Launch_only_macro_free_exports()
    {
        Assert.False(ExcelAnToan.ChoPhepTuMo("personal.XLSM"));
        Assert.False(ExcelAnToan.ChoPhepTuMo("report.xlsb"));
        Assert.True(ExcelAnToan.ChoPhepTuMo("report.XLSX"));
        Assert.Contains("if (!ExcelAnToan.ChoPhepTuMo(kq.Tep)) return;", Exporter());
    }

    [Fact]
    public void Export_never_calls_workbook_macros()
    {
        var source = Exporter();
        Assert.DoesNotContain("\"Run\"", source);
        Assert.Contains("ExcelAnToan.Mo(", source);
    }

    [Fact]
    public void Export_uses_owned_copy()
    {
        Assert.Contains("ExcelAnToan.TaoBanSao(", Exporter());
    }

    sealed class FakeExcel(bool refuse)
    {
        public List<string> Calls { get; } = [];
        int security = 1;
        public int AutomationSecurity
        {
            get { Calls.Add("Get"); return security; }
            set { Calls.Add("Set " + value); if (!refuse) security = value; }
        }
        public object Open() { Calls.Add("Open"); return this; }
        public void Run() => Calls.Add("Run");
    }

    [Fact]
    public void Disable_and_verify_before_open()
    {
        var app = new FakeExcel(false);
        Assert.Same(app, ExcelAnToan.Mo(app, app.Open));
        Assert.Equal(["Set 3", "Get", "Open"], app.Calls);
    }

    [Fact]
    public void Refusal_aborts_before_open()
    {
        var app = new FakeExcel(true);
        Assert.Throws<InvalidOperationException>(() => ExcelAnToan.Mo(app, app.Open));
        Assert.Equal(["Set 3", "Get"], app.Calls);
    }

    [Fact]
    public void Copy_failure_removes_partial_but_never_an_existing_file()
    {
        var folder = Directory.CreateTempSubdirectory();
        var path = Path.Combine(folder.FullName, "Mẫu.xlsm");
        try
        {
            Assert.Throws<IOException>(() => ExcelAnToan.TaoBanSao(path, output =>
            {
                output.WriteByte(1);
                throw new IOException("Hết chỗ");
            }, File.Delete));
            Assert.False(File.Exists(path));
            ExcelAnToan.TaoBanSao(path, output => output.WriteByte(2), File.Delete);
            Assert.ThrowsAny<IOException>(() =>
                ExcelAnToan.TaoBanSao(path, output => output.WriteByte(3), File.Delete));
            Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(path));
        }
        finally { folder.Delete(recursive: true); }
    }
}
