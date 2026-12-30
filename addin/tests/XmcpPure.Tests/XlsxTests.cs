using System.IO.Compression;
using System.Xml.Linq;
using XEnterprise.Mep.AutoCAD.Core;

public sealed class XlsxTests : IDisposable
{
    readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    string Report => Path.Combine(folder.FullName, "Ống.xlsx");
    public void Dispose() => folder.Delete(recursive: true);

    void Write(object value) =>
        Xlsx.Write(Report, [new XlsxSheet { Name = "Tổng", Rows = { new object[] { value } } }]);

    sealed class Cell(Func<string> render)
    {
        public override string ToString() => render();
    }

    [Fact]
    public void Existing_report_survives_collision()
    {
        File.WriteAllText(Report, "gốc");
        Assert.ThrowsAny<IOException>(() => Write(0));
        Assert.Equal("gốc", File.ReadAllText(Report));
        Assert.Single(folder.GetFiles());
    }

    [Fact]
    public void Failed_or_cancelled_export_leaves_no_partial_file()
    {
        Assert.Throws<IOException>(() => Write(new Cell(() => throw new IOException())));
        Assert.Empty(folder.GetFiles());
        Assert.Throws<OperationCanceledException>(() => Write(new Cell(() => throw new OperationCanceledException())));
        Assert.Empty(folder.GetFiles());
    }

    [Fact]
    public async Task Only_first_completed_writer_publishes()
    {
        using var started = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        var first = Task.Run(() => Write(new Cell(() =>
        {
            started.Set();
            if (!resume.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException();
            return "chậm";
        })));
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(15)));
            Assert.False(File.Exists(Report));
            Write("nhanh");
        }
        finally
        {
            resume.Set();
            await Assert.ThrowsAnyAsync<IOException>(() => first);
        }
        Assert.Single(folder.GetFiles());
        using var archive = ZipFile.OpenRead(Report);
        using var sheet = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        Assert.Equal("nhanh", XDocument.Load(sheet).Root!.Value);
    }
}
