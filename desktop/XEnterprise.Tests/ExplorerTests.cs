using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using SkiaSharp;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

/// <summary>Tìm trong thư mục con, xem trước và kéo thả.</summary>
[Collection("ui")]
public class ExplorerTests
{
    static string Seed()
    {
        string root = Directory.CreateTempSubdirectory("xe-explorer-").FullName;
        Directory.CreateDirectory(Path.Combine(root, "Bản vẽ", "Tầng 6"));
        Directory.CreateDirectory(Path.Combine(root, "Hồ sơ"));
        File.WriteAllText(Path.Combine(root, "ghi chú.txt"), "Kiểm tra bảo ôn tầng 6\n");
        File.WriteAllText(Path.Combine(root, "Bản vẽ", "bảo ôn chung.txt"), "a");
        File.WriteAllText(Path.Combine(root, "Bản vẽ", "Tầng 6", "Bảo ôn ống gió.xlsx"), "abc");
        File.WriteAllText(Path.Combine(root, "Bản vẽ", "Tầng 6", "Tầng 6.dwg"), "abcd");
        using var bitmap = new SKBitmap(60, 40);
        bitmap.Erase(SKColors.Teal);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 90);
        File.WriteAllBytes(Path.Combine(root, "ảnh.png"), png.ToArray());
        return root;
    }

    static Task Run(Func<Host, string, Task> test, double width = 1180) => Host.Run(async host =>
    {
        string root = Seed();
        try
        {
            await host.Model.Files.GoAsync(root);
            await Host.Until(() => !host.Model.Files.Current.IsLoading);
            host.Find<ListBox>("List").Focus();
            await test(host, root);
        }
        finally
        {
            host.Model.Files.Dispose();
            Directory.Delete(root, true);
        }
    }, width: width, page: AppPage.Files);

    static string[] Names(Host host) => [.. host.Model.Files.Current.Items.Select(item => item.Name)];
    static bool Done(Host host) => host.Model.Files.Current is { IsSearching: false, IsLoading: false };
    static FileItem Item(Host host, string name) => host.Model.Files.Current.Items.First(item => item.Name == name);

    static async Task Pick(Host host, params string[] names)
    {
        var list = host.Find<ListBox>("List");
        list.SelectedItems!.Clear();
        foreach (var item in host.Model.Files.Current.Items.Where(item => names.Contains(item.Name))) list.SelectedItems.Add(item);
        await Host.Until(() => host.Model.Files.Current.Selected.Count == names.Length);
    }

    // ---- Tìm trong thư mục con ----

    [Fact]
    public Task Search_reaches_subfolders_without_marks_and_shows_where() => Run(async (host, _) =>
    {
        host.Press(Key.F, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.True(host.Model.Files.Current.Deep);
        host.Type("bao on");
        await Host.Until(() => Done(host) && Names(host).Length == 2);
        Assert.Equal(["bảo ôn chung.txt", "Bảo ôn ống gió.xlsx"], Names(host));
        Assert.Equal("Bản vẽ", Item(host, "bảo ôn chung.txt").Place);
        Assert.Equal(Path.Combine("Bản vẽ", "Tầng 6"), Item(host, "Bảo ôn ống gió.xlsx").Place);
        Assert.Equal("2 kết quả", host.Model.Files.Current.Status);

        // Tắt tìm sâu thì trở lại lọc trong thư mục đang mở.
        host.Press(Key.F, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.False(host.Model.Files.Current.Deep);
        Assert.Empty(Names(host));
        Assert.True(host.Model.Files.Current.CanSearchDeeper);
    });

    [Fact]
    public Task A_result_opens_the_folder_that_holds_it() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        files.Current.Deep = true;
        files.Current.Filter = "ong gio";
        await Host.Until(() => Done(host) && Names(host).Length == 1);
        await files.ShowPlaceAsync(files.Current.Items[0]);
        await Host.Until(() => Done(host) && files.Current.Selected.Count == 1);
        Assert.Equal(Path.Combine(root, "Bản vẽ", "Tầng 6"), files.Current.Path);
        Assert.Equal("Bảo ôn ống gió.xlsx", files.Current.Selected[0].Name);
        Assert.Equal("", files.Current.Filter);
    });

    [Fact]
    public Task A_path_to_a_file_in_the_open_folder_selects_it() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        string folder = Path.Combine(root, "Bản vẽ", "Tầng 6");
        await files.GoAsync(folder);
        string[] names = [.. files.Current.Items.Where(item => !item.IsFolder).Select(item => item.Name)];
        Assert.True(names.Length > 0);
        // Danh sách không đổi, nhưng lựa chọn vẫn phải theo đường dẫn vừa dán.
        foreach (string name in names)
        {
            Assert.True(await files.GoToTextAsync(Path.Combine(folder, name)));
            await Host.Until(() => files.Current.Selected is [var only] && only.Name == name);
            Assert.Null(files.Current.Reveal);
        }
    });

    [Fact]
    public Task A_file_that_is_not_listed_never_steals_the_selection_later() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        string folder = Path.Combine(root, "Bản vẽ", "Tầng 6"), hidden = Path.Combine(folder, ".an.txt");
        File.WriteAllText(hidden, "ẩn");
        // Windows ẩn theo thuộc tính, Linux ẩn theo dấu chấm đầu tên.
        if (OperatingSystem.IsWindows()) File.SetAttributes(hidden, FileAttributes.Hidden);
        Assert.True(await files.GoToTextAsync(hidden));
        await Host.Until(() => files.Current.Items.Count > 0);
        Assert.DoesNotContain(files.Current.Items, item => item.Name == ".an.txt");
        Assert.Null(files.Current.Reveal);
    });

    [Fact]
    public Task Leaving_the_folder_drops_the_search() => Run(async (host, root) =>
    {
        var tab = host.Model.Files.Current;
        tab.Deep = true;
        tab.Filter = "tang";
        await host.Model.Files.GoAsync(Path.Combine(root, "Hồ sơ"));
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Host.Settle();
        Assert.False(tab.IsSearching);
        Assert.Empty(tab.Items);
    });

    [Fact]
    public async Task Search_skips_hidden_files_and_survives_links_back_to_the_top()
    {
        string root = Seed();
        try
        {
            string hidden = Path.Combine(root, "Hồ sơ", ".bảo ôn nháp.txt");
            File.WriteAllText(hidden, "");
            if (OperatingSystem.IsWindows()) File.SetAttributes(hidden, FileAttributes.Hidden);
            // Windows chỉ cho tạo lối tắt thư mục khi bật chế độ nhà phát triển.
            try { Directory.CreateSymbolicLink(Path.Combine(root, "Hồ sơ", "vòng lặp"), root); } catch (IOException) { }
            Assert.Equal(2, (await Found(root, "BẢO ÔN", hidden: false)).Count);
            Assert.Equal(3, (await Found(root, "bao on", hidden: true)).Count);
            await Assert.ThrowsAsync<FileProblem>(() => Found(Path.Combine(root, "không có"), "a", hidden: false));
        }
        finally { Directory.Delete(root, true); }
    }

    static async Task<List<FileItem>> Found(string root, string name, bool hidden)
    {
        var found = new List<FileItem>();
        await foreach (var batch in new LocalFiles().FindAsync(root, name, hidden, TestContext.Current.CancellationToken)) found.AddRange(batch);
        return found;
    }

    // ---- Xem trước ----

    [Fact]
    public Task Preview_follows_the_selection() => Run(async (host, _) =>
    {
        var files = host.Model.Files;
        Assert.Null(files.Card);
        host.Press(Key.P, RawInputModifiers.Alt);
        Assert.True(files.ShowPreview);
        Assert.Contains("Chọn một tệp", files.Card!.Note, StringComparison.Ordinal);

        await Pick(host, "ghi chú.txt");
        await Host.Until(() => files.Card is { IsReady: true, Text: not null });
        Assert.Equal("Kiểm tra bảo ôn tầng 6", files.Card.Text);

        await Pick(host, "ảnh.png");
        await Host.Until(() => files.Card is { IsReady: true, Picture: not null });
        Assert.Contains(new PreviewFact("Khổ ảnh", "60 × 40 px"), files.Card.Facts);
        Assert.Equal(60, files.Card.Picture!.PixelSize.Width);

        await Pick(host, "Bản vẽ");
        await Host.Until(() => files.Card is { IsReady: true, Item.Name: "Bản vẽ" });
        Assert.Contains(new PreviewFact("Bên trong", "3 tệp, 1 thư mục"), files.Card.Facts);
        Assert.Contains(new PreviewFact("Dung lượng", "8 B"), files.Card.Facts);

        await Pick(host, "ghi chú.txt", "ảnh.png");
        await Host.Until(() => files.Card?.Title == "Đã chọn 2 mục");
        host.Press(Key.P, RawInputModifiers.Alt);
        Assert.Null(files.Card);
    });

    [Fact]
    public Task Preview_keeps_the_last_of_many_quick_choices() => Run(async (host, _) =>
    {
        var files = host.Model.Files;
        files.ShowPreview = true;
        await Pick(host, "ảnh.png");
        await Pick(host, "Bản vẽ");
        await Pick(host, "ghi chú.txt");
        await Host.Until(() => files.Card is { IsReady: true, Item: not null });
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Host.Settle();
        Assert.Equal("ghi chú.txt", files.Card!.Title);
        Assert.Null(files.Card.Picture);
    });

    [Fact]
    public Task Preview_gives_way_to_the_list_in_a_narrow_window() => Run((host, _) =>
    {
        host.Model.Files.ShowPreview = true;
        host.Model.IsSidebarOpen = false;
        Host.Settle();
        Assert.Equal(0, host.Find<Grid>("PreviewPane").Bounds.Width);
        Assert.True(host.Find<ListBox>("List").Bounds.Width > 500);
        return Task.CompletedTask;
    }, width: 600);

    [Fact]
    public void Text_is_read_in_the_encodings_found_in_old_project_folders()
    {
        Assert.Equal("Bảo ôn", PreviewText.Read(Encoding.UTF8.GetBytes("Bảo ôn\r\n"), cut: false));
        Assert.Equal("Bảo ôn", PreviewText.Read([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("Bảo ôn")], cut: false));
        Assert.Equal("Bảo ôn", PreviewText.Read([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("Bảo ôn")], cut: false));
        // Windows-1258: ả là a kèm dấu hỏi rời (0xD2).
        Assert.Equal("Bảo ôn", PreviewText.Read([(byte)'B', (byte)'a', 0xD2, (byte)'o', (byte)' ', 0xF4, (byte)'n'], cut: false));
        // Cắt ở 64 KB có thể rơi giữa một chữ có dấu.
        byte[] cut = Encoding.UTF8.GetBytes("bảo");
        Assert.Equal("b", PreviewText.Read(cut.AsSpan(0, 2), cut: true));
        Assert.Null(PreviewText.Read([0x50, 0x4B, 3, 4, 0, 0, 1, 2], cut: false));
        Assert.Equal("", PreviewText.Read([], cut: false));
        string wide = PreviewText.Read(Encoding.UTF8.GetBytes(new string('x', 5000)), cut: false)!;
        Assert.Equal(PreviewText.MostColumns + 1, wide.Length);
        Assert.Equal(PreviewText.MostLines, PreviewText.Read(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("a\n", 9000))), cut: false)!.Split('\n').Length);
    }

    [Fact]
    public void Drawings_lose_the_white_frame_around_them()
    {
        const uint W = 0xFFFFFFFF, D = 0xFF202830;
        uint[] framed = [W, W, W, W, W, D, W, W, W, D, D, W, W, W, W, W];
        Assert.Equal(new PixelRect(1, 1, 2, 2), LocalFiles.Trim(framed, 4, 4));
        Assert.Equal(new PixelRect(0, 0, 4, 4), LocalFiles.Trim([.. Enumerable.Repeat(D, 16)], 4, 4));
        // Bản vẽ trắng tinh vẫn hiện ra thay vì biến mất.
        Assert.Equal(new PixelRect(0, 0, 4, 4), LocalFiles.Trim([.. Enumerable.Repeat(W, 16)], 4, 4));
        // Ảnh phóng từ 256 điểm: hàng pha giữa viền và hình cũng bỏ, cạnh không có viền thì giữ nguyên.
        uint[] scaled = [.. Enumerable.Repeat(W, 512 * 10), .. Enumerable.Repeat(0xFF909498u, 512 * 2), .. Enumerable.Repeat(D, 512 * 500)];
        Assert.Equal(new PixelRect(0, 12, 512, 500), LocalFiles.Trim(scaled, 512, 512));
        // Chỉ có một nét mảnh trên nền trắng thì không cắt mất nét đó.
        uint[] thin = [.. Enumerable.Repeat(W, 512 * 256), .. Enumerable.Repeat(D, 512), .. Enumerable.Repeat(W, 512 * 255)];
        Assert.Equal(new PixelRect(0, 0, 512, 512), LocalFiles.Trim(thin, 512, 512));
        // Kênh trong suốt để trống vẫn là màu trắng.
        Assert.Equal(new PixelRect(0, 1, 4, 3), LocalFiles.Trim([.. Enumerable.Repeat(0x00FFFFFFu, 4), .. Enumerable.Repeat(D, 12)], 4, 4));
    }

    // ---- PDF ----

    /// <summary>PDF nhỏ nhất có thể vẽ: hai trang, góc dưới bên trái màu đỏ.</summary>
    static byte[] Pdf(int width, int height, string content = "1 0 0 rg 0 0 100 100 re f")
    {
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R 5 0 R] /Count 2 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Contents 4 0 R >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream", "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] >>",
        ];
        var file = new StringBuilder("%PDF-1.4\n");
        var places = new List<int>();
        for (int i = 0; i < objects.Length; i++)
        {
            places.Add(file.Length);
            file.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        int table = file.Length;
        file.Append("xref\n0 6\n0000000000 65535 f \n");
        foreach (int place in places) file.Append(place.ToString("D10")).Append(" 00000 n \n");
        file.Append("trailer << /Size 6 /Root 1 0 R >>\nstartxref\n").Append(table).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(file.ToString());
    }

    static uint Dot(Avalonia.Media.Imaging.Bitmap picture, int x, int y)
    {
        nint color = System.Runtime.InteropServices.Marshal.AllocHGlobal(4);
        try
        {
            picture.CopyPixels(new PixelRect(x, y, 1, 1), color, 4, 4);
            return (uint)System.Runtime.InteropServices.Marshal.ReadInt32(color);
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(color); }
    }

    [Fact]
    public Task A_pdf_shows_its_first_page_and_is_never_locked() => Run(async (host, root) =>
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Bộ đọc PDF có sẵn trong Windows");
        string path = Path.Combine(root, "bản vẽ in.pdf");
        File.WriteAllBytes(path, Pdf(2384, 1684));
        var item = new FileItem("bản vẽ in.pdf", path, FileKind.Document, "PDF", 1, null);
        var disk = new LocalFiles();
        // Ứng dụng khác đang mở để ghi thì vẫn xem được.
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            var made = await disk.PreviewAsync(item, TestContext.Current.CancellationToken);
            // Không phụ thuộc độ phóng của màn hình.
            Assert.InRange(made.Picture!.PixelSize.Width, 1597, 1603);
            Assert.InRange(made.Picture.PixelSize.Height, 1127, 1133);
            Assert.Equal([new("Số trang", "2"), new("Khổ giấy", "A1 ngang (841 × 594 mm)")], made.Facts);
            Assert.Equal((0xFFFF0000u, 0xFFFFFFFFu), (Dot(made.Picture, 10, made.Picture.PixelSize.Height - 10), Dot(made.Picture, 800, 100)));
            made.Picture.Dispose();
        }
        // Xem xong là nhả tệp ngay, xoá hay ghi đè được liền.
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        File.Delete(path);
        Assert.Contains("Không còn thấy", (await disk.PreviewAsync(item, TestContext.Current.CancellationToken)).Note, StringComparison.Ordinal);
    });

    /// <summary>Bản vẽ nhiều nét, Windows mất vài giây cho mỗi lần vẽ.</summary>
    static byte[] Dense(int strokes)
    {
        var lines = new StringBuilder("0.1 w\n");
        for (int i = 0; i < strokes; i++) lines.Append(i * 37 % 2384).Append(' ').Append(i * 91 % 1684).Append(" m ").Append(i * 53 % 2384).Append(' ').Append(i * 17 % 1684).Append(" l S\n");
        return Pdf(2384, 1684, lines.ToString());
    }

    [Fact]
    public Task A_cancelled_pdf_keeps_its_place_until_windows_stops() => Run(async (_, root) =>
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Bộ đọc PDF có sẵn trong Windows");
        string path = Path.Combine(root, "nặng.pdf");
        File.WriteAllBytes(path, Dense(60_000));
        var item = new FileItem("nặng.pdf", path, FileKind.Document, "PDF", 1, null);
        bool Held()
        {
            try { using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return false; }
            catch (IOException) { return true; }
        }
        using var stop = new CancellationTokenSource(400);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new LocalFiles().PreviewAsync(item, stop.Token));
        long answered = clock.ElapsedMilliseconds;
        bool early = false;
        while (LocalFiles.Papers.CurrentCount < 2) { early |= !Held(); await Task.Delay(20, TestContext.Current.CancellationToken); }
        TestContext.Current.TestOutputHelper!.WriteLine($"trả lời sau {answered} ms, nhả chỗ sau {clock.ElapsedMilliseconds} ms, nhả tệp sớm hơn chỗ: {early}");
        // Người dùng không phải chờ, còn chỗ thì chỉ nhả khi Windows đã buông tệp.
        Assert.InRange(answered, 0, 1500);
        Assert.False(Held());
    });

    [Fact]
    public Task A_broken_pdf_says_there_is_no_picture() => Run(async (host, root) =>
    {
        foreach (string content in new[] { "", "%PDF-1.4 hỏng", "không phải PDF" })
        {
            string path = Path.Combine(root, "hỏng.pdf");
            File.WriteAllText(path, content);
            var made = await new LocalFiles().PreviewAsync(new FileItem("hỏng.pdf", path, FileKind.Document, "PDF", 1, null), TestContext.Current.CancellationToken);
            Assert.Null(made.Picture);
            Assert.NotNull(made.Note);
        }
    });

    [Theory]
    [InlineData(841.2, 594.1, "A1 ngang (841 × 594 mm)")]
    [InlineData(210, 297, "A4 dọc (210 × 297 mm)")]
    [InlineData(1189, 841, "A0 ngang (1189 × 841 mm)")]
    [InlineData(215.9, 279.4, "216 × 279 mm")]
    public void Paper_sizes_have_their_usual_names(double width, double height, string shown) => Assert.Equal(shown, FileText.Paper(width, height));

    // ---- Excel ----

    static (string Text, string Shown, string[] Sheets) ReadSheet(Stream book) => SheetPreview.Read(book, TestContext.Current.CancellationToken);

    static MemoryStream Book(string sheet, string strings = "", string styles = "", string book = "", string sheets = "", string stringsName = "sharedStrings.xml")
    {
        const string main = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"";
        var made = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(made, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            void Put(string name, string content)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
            Put("xl/workbook.xml", $"<workbook {main} xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">{book}<sheets>" +
                (sheets.Length > 0 ? sheets : "<sheet name=\"Khối lượng\" sheetId=\"1\" r:id=\"rId1\"/>") + "</sheets></workbook>");
            Put("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Target=\"/xl/worksheets/sheet2.xml\"/></Relationships>");
            Put("xl/worksheets/sheet1.xml", $"<worksheet {main}><sheetData>{sheet}</sheetData></worksheet>");
            Put("xl/worksheets/sheet2.xml", $"<worksheet {main}><sheetData><row><c t=\"str\"><v>trang hai</v></c></row></sheetData></worksheet>");
            Put("xl/" + stringsName, $"<sst {main}>{strings}</sst>");
            Put("xl/styles.xml", $"<styleSheet {main}>{styles}</styleSheet>");
        }
        made.Position = 0;
        return made;
    }

    [Fact]
    public void A_sheet_becomes_aligned_text_with_vietnamese_numbers()
    {
        var (text, shown, sheets) = ReadSheet(Book(
            """
            <row r="1"><c r="A1" t="inlineStr"><is><t>Bảng khối lượng ống gió tầng hầm B2 zone 7 tháp A</t></is></c></row>
            <row r="2"><c r="A2" t="s"><v>0</v></c><c r="C2" t="s"><v>1</v></c><c r="D2" t="s"><v>2</v></c></row>
            <row r="3"><c r="A3" t="s"><v>3</v></c><c r="C3"><f>SUM(1,2)</f><v>1234.5678</v></c><c r="D3" s="1"><v>46379</v></c></row>
            <row r="4" hidden="1"><c r="A4"><v>999</v></c></row>
            <row r="5"><c r="A5" t="str"><v>Tổng</v></c><c r="C5" s="2"><v>0.125</v></c><c r="D5" t="b"><v>1</v></c></row>
            <row r="6"/>
            """,
            "<si><t>Ống</t></si><si><r><t xml:space=\"preserve\">Diện </t></r><r><t>tích</t></r><rPh sb=\"0\" eb=\"1\"><t>x</t></rPh></si><si><t>Ngày</t></si><si><t>D21\n×  3</t></si>",
            "<numFmts><numFmt numFmtId=\"164\" formatCode=\"dd/mm/yyyy\"/></numFmts><cellStyleXfs><xf numFmtId=\"9\"/></cellStyleXfs>" +
            "<cellXfs><xf numFmtId=\"0\"/><xf numFmtId=\"164\"/><xf numFmtId=\"10\"/></cellXfs>"));
        Assert.Equal("Khối lượng", shown);
        Assert.Equal(["Khối lượng"], sheets);
        Assert.Equal(
            """
            Bảng khối lượng ống gió tầng hầm B2 zone 7 tháp A
            Ống      Diện tích  Ngày
            D21 × 3  1234,5678  23/12/2026
            Tổng        12,50%  TRUE
            """.ReplaceLineEndings("\n"), text);
    }

    [Fact]
    public void The_sheet_that_excel_would_open_is_shown()
    {
        var (text, shown, sheets) = ReadSheet(Book("<row><c><v>1</v></c></row>", book: "<bookViews><workbookView activeTab=\"2\"/></bookViews>",
            sheets: "<sheet name=\"Một\" r:id=\"rId1\"/><sheet name=\"Ẩn\" state=\"hidden\" r:id=\"rId1\"/><sheet name=\"Hai\" r:id=\"rId2\"/>"));
        Assert.Equal(("trang hai", "Hai"), (text, shown));
        Assert.Equal(["Một", "Hai"], sheets);
    }

    [Theory]
    [InlineData("0", "1234.5", "1235")]
    [InlineData("#,##0.00", "1234.5", "1.234,50")]
    [InlineData("#,##0.0#", "1234.5", "1.234,5")]
    [InlineData("\"ngày\" 0.0", "1234.5", "1234,5")]
    [InlineData("[Red]0.00;[Blue]-0.00", "1234.5", "1234,50")]
    [InlineData("[Magenta]0.0", "1234.5", "1234,5")]
    [InlineData("#,##0,", "1234567", "1.235")]
    [InlineData("0.0000", "0.0045", "0,0045")]
    [InlineData("0.0%", "0.0045", "0,5%")]
    [InlineData("0.00E+00", "0.0045", "0,0045")]
    [InlineData("# ?/?", "0.5", "0,5")]
    [InlineData("General", "0.0045", "0,0045")]
    [InlineData("General", "0.30000000000000004", "0,3")]
    [InlineData("General", "2026", "2026")]
    [InlineData("General", "-0.0000012", "-0,0000012")]
    [InlineData("General", "0", "0")]
    [InlineData("yyyy\\-mm\\-dd", "1234.5", "18/05/1903 12:00")]
    [InlineData("yyyy-mm-dd hh:mm:ss.000", "1234.5", "18/05/1903 12:00")]
    [InlineData("mmmm", "46379", "23/12/2026")]
    [InlineData("[h]:mm", "1234.5", "29628:00")]
    [InlineData("[h]:mm:ss", "1.500011574", "36:00:01")]
    [InlineData("[mm]:ss", "1.5", "2160:00")]
    [InlineData("h:mm AM/PM", "1234.5", "12:00")]
    // Chữ trong ngoặc kép trông giống mã tổng giờ, tổng phút.
    [InlineData("0.00\" [m]\"", "12.5", "12,50")]
    [InlineData("#,##0.0\" [s]\"", "12.5", "12,5")]
    [InlineData("0.0\" [h]\"", "2.5", "2,5")]
    // Không chắc hiện đúng thì hiện số đầy đủ.
    [InlineData("[<1]0.0%;0.0", "12.5", "12,5")]
    [InlineData("[>=1000000]0.0,,\"M\";[>=1000]0.0,\"K\";0", "500", "500")]
    [InlineData("#,##0.0,,\"tr\"", "1234567", "1234567")]
    // Khoảng trắng và ký hiệu tiền không phải chữ đơn vị.
    [InlineData("_-* #,##0,\\ _₫_-", "1234567.891", "1.235")]
    [InlineData("#,##0,\" \"", "1234567.891", "1.235")]
    [InlineData("#,##0,\\k", "1234567", "1234567")]
    [InlineData("0000 000 000", "912345678.5", "912345678,5")]
    [InlineData("# ##0.00", "1234.56", "1.234,56")]
    [InlineData("0000", "7", "0007")]
    [InlineData(";;;", "7", "")]
    [InlineData("[h]:mm", "0.0630208333333333", "1:30")]
    [InlineData("d/m/yyyy", "0", "00/01/1900")]
    [InlineData("d/m/yyyy", "1", "01/01/1900")]
    [InlineData("d/m/yyyy", "59", "28/02/1900")]
    [InlineData("d/m/yyyy", "60", "29/02/1900")]
    [InlineData("d/m/yyyy", "61", "01/03/1900")]
    [InlineData("d/m/yyyy", "2958465", "31/12/9999")]
    [InlineData("d/m/yyyy", "2958466", "2958466")]
    [InlineData("d/m/yyyy", "2958465.999999999", "2958466")]
    [InlineData("h:mm", "2958465.999999999", "2958466")]
    public void Numbers_read_as_excel_shows_them(string code, string value, string shown) => Assert.Equal(shown, ReadSheet(Book($"<row><c s=\"0\"><v>{value}</v></c></row>",
        styles: $"<numFmts><numFmt numFmtId=\"170\" formatCode=\"{System.Security.SecurityElement.Escape(code)}\"/></numFmts><cellXfs><xf numFmtId=\"170\"/></cellXfs>")).Text);

    [Fact]
    public void Only_the_start_of_a_large_sheet_is_read()
    {
        string rows = string.Concat(Enumerable.Range(1, 5000).Select(r => "<row>" + string.Concat(Enumerable.Range(0, 40).Select(c => $"<c t=\"str\"><v>{new string('x', 50)}</v></c>")) + "</row>"));
        string[] lines = ReadSheet(Book(rows)).Text.Split('\n');
        Assert.Equal(SheetPreview.MostRows, lines.Length);
        Assert.All(lines, line => Assert.InRange(line.Length, 1, SheetPreview.MostColumns * (SheetPreview.MostWidth + 2) + 60));
    }

    [Fact]
    public void One_huge_text_shared_by_every_cell_stays_small()
    {
        string rows = string.Concat(Enumerable.Repeat("<row>" + string.Concat(Enumerable.Repeat("<c t=\"s\"><v>0</v></c>", 12)) + "</row>", 60));
        // Biểu tượng nằm ở mọi chỗ có thể cắt, và không bao giờ bị tách đôi.
        using var book = Book(rows, "<si><t>" + string.Concat(Enumerable.Repeat("a 😀", 1_000_000)) + "</t></si>");
        long before = GC.GetAllocatedBytesForCurrentThread();
        string text = ReadSheet(book).Text;
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 30_000_000);
        Assert.InRange(text.Length, 1000, 60 * 500);
        Assert.True(text.IsNormalized());
    }

    [Theory]
    [InlineData("1")]
    [InlineData("")]
    [InlineData("@@")]
    public void A_cell_with_a_broken_address_is_the_next_cell(string place) =>
        Assert.Equal("một  hai", ReadSheet(Book($"<row><c r=\"A1\" t=\"str\"><v>một</v></c><c r=\"{place}\" t=\"str\"><v>hai</v></c></row>")).Text);

    [Fact]
    public void Dates_counted_from_1904_stay_inside_the_calendar()
    {
        const string styles = "<cellXfs><xf numFmtId=\"14\"/></cellXfs>", old = "<workbookPr date1904=\"1\"/>";
        Assert.Equal("02/01/1904", ReadSheet(Book("<row><c><v>1</v></c></row>", styles: styles, book: old)).Text);
        Assert.Equal("2958465", ReadSheet(Book("<row><c><v>2958465</v></c></row>", styles: styles, book: old)).Text);
    }

    [Fact]
    public void Cells_that_repeat_an_address_and_endless_names_stay_small()
    {
        var (text, shown, _) = ReadSheet(Book("<row>" + string.Concat(Enumerable.Repeat("<c r=\"A1\" t=\"s\"><v>0</v></c>", 50_000)) + "</row>",
            "<si><t>" + new string('x', 300) + "</t></si>", sheets: "<sheet name=\"" + new string('n', 500_000) + "\" r:id=\"rId1\"/>"));
        Assert.Equal(120, text.Length);
        Assert.Equal(31, shown.Length);
    }

    [Fact]
    public void Hidden_columns_stay_hidden_and_formulas_without_a_result_are_said_so()
    {
        var (text, _, _) = ReadSheet(Book("<cols><col min=\"2\" max=\"3\" hidden=\"1\"/></cols><row><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\"><v>999</v></c><c r=\"C1\"><v>999</v></c><c r=\"D1\"><f>1+1</f></c><c r=\"E1\" t=\"str\"><f>\"\"</f><v></v></c></row>",
            "<si><t>Tổng</t></si>", stringsName: "SharedStrings.xml"));
        Assert.Equal("Tổng  (chưa tính)", text);
    }

    [Fact]
    public void Hidden_columns_leave_their_place_to_the_ones_after_them()
    {
        const string row = "<row><c r=\"A1\"><v>999</v></c><c r=\"M1\"><v>1</v></c><c r=\"N1\"><v>999</v></c><c r=\"X1\"><v>2</v></c><c r=\"Y1\"><v>3</v></c><c r=\"XFD1\"><v>999</v></c><c r=\"XFE1\"><v>999</v></c></row>";
        // Dải ghi lùi lại không có tác dụng, và hàng nghìn dải trùng nhau không tốn thêm việc.
        string ranges = "<col min=\"1\" max=\"12\" hidden=\"1\"/><col min=\"14\" max=\"14\" hidden=\"1\"/>" + string.Concat(Enumerable.Repeat("<col min=\"1\" max=\"13\" hidden=\"1\"/>", 50_000));
        // M là cột đầu còn thấy, Y là cột thứ mười hai.
        Assert.Equal("1  2  3", ReadSheet(Book($"<cols>{ranges}</cols>{row}")).Text);
    }

    [Fact]
    public void Hostile_sheets_are_refused_before_they_fill_the_memory()
    {
        string deep = string.Concat(Enumerable.Repeat("<a>", 200_000)), many = string.Concat(Enumerable.Range(0, 200_000).Select(i => " a" + i + "=\"\""));
        foreach (var book in new[] { Book(deep), Book("<row><c><v" + many + ">1</v></c></row>"), Book("<row><c><v>1</v></c></row>", styles: "<x" + many + "/>") })
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Throws<InvalidDataException>(() => ReadSheet(book));
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000_000);
        }
    }

    [Fact]
    public void Only_the_styles_in_use_are_read()
    {
        // Mã dài quá mức Excel cho phép thì bỏ qua, và kiểu không ô nào dùng thì không dịch.
        string styles = "<numFmts><numFmt numFmtId=\"170\" formatCode=\"" + new string('0', 100_000) + "\"/><numFmt numFmtId=\"171\" formatCode=\"0.0\"/></numFmts><cellXfs>"
            + string.Concat(Enumerable.Repeat("<xf numFmtId=\"170\"/>", 5000)) + "<xf numFmtId=\"171\"/></cellXfs>";
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal("1,5  1,5", ReadSheet(Book("<row><c s=\"0\"><v>1.5</v></c><c s=\"5000\"><v>1.5</v></c></row>", styles: styles)).Text);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 20_000_000);
    }

    [Fact]
    public Task A_busy_folder_does_not_restart_a_slow_preview() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        files.ShowPreview = true;
        var slow = new TaskCompletionSource();
        int reads = 0;
        host.Files.BeforePreview = () => { reads++; return slow.Task; };
        await Pick(host, "ảnh.png");
        await Host.Until(() => files.Card is { IsReady: false, Item.Name: "ảnh.png" });
        for (int i = 0; i < 4; i++)
        {
            File.WriteAllText(Path.Combine(root, "tải về " + i + ".part"), "x");
            await files.Current.RefreshAsync();
            await Host.Until(() => files.Current.Items.Count == 5 + i && files.Current.Selected is [{ Name: "ảnh.png" }]);
            await Task.Delay(120, TestContext.Current.CancellationToken);
            Host.Settle();
        }
        Assert.Equal(1, reads);
        slow.SetResult();
        await Host.Until(() => files.Card is { IsReady: true, Item.Name: "ảnh.png", Picture: not null });

        // Chính tệp đó đổi thì phải đọc lại.
        File.AppendAllText(Path.Combine(root, "ghi chú.txt"), "a");
        await Pick(host, "ghi chú.txt");
        await Host.Until(() => files.Card is { IsReady: true, Item.Name: "ghi chú.txt" });
        File.AppendAllText(Path.Combine(root, "ghi chú.txt"), "bản mới");
        await files.Current.RefreshAsync();
        await Host.Until(() => files.Card is { IsReady: true, Text: { } text } && text.Contains("bản mới", StringComparison.Ordinal));
    });

    [Fact]
    public void Reading_a_sheet_stops_when_cancelled()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => SheetPreview.Read(Book("<row><c><v>1</v></c></row>"), stop.Token));
    }

    [Fact]
    public Task The_card_never_keeps_the_previous_file() => Run(async (host, _) =>
    {
        var files = host.Model.Files;
        files.ShowPreview = true;
        await Pick(host, "ghi chú.txt");
        await Host.Until(() => files.Card is { IsReady: true, Item.Name: "ghi chú.txt" });

        // Đọc lâu: tên tệp mới hiện trước nội dung.
        var slow = new TaskCompletionSource();
        host.Files.BeforePreview = () => slow.Task;
        await Pick(host, "ảnh.png");
        await Host.Until(() => files.Card is { IsReady: false, Item.Name: "ảnh.png", Note: "Đang đọc tệp…", Text: null });
        slow.SetResult();
        await Host.Until(() => files.Card is { IsReady: true, Item.Name: "ảnh.png", Picture: not null });

        host.Files.BeforePreview = () => throw new IndexOutOfRangeException();
        await Pick(host, "ghi chú.txt");
        await Host.Until(() => files.Card is { Item.Name: "ghi chú.txt", Note: "Chưa xem trước được tệp này. Mở tệp để xem.", Picture: null });
    });

    [Fact]
    public Task A_broken_or_locked_sheet_is_explained() => Run(async (host, _) =>
    {
        await host.Model.Files.GoAsync(Path.Combine(host.Model.Files.Current.Path, "Bản vẽ", "Tầng 6"));
        var made = await new LocalFiles().PreviewAsync(Item(host, "Bảo ôn ống gió.xlsx"), TestContext.Current.CancellationToken);
        Assert.StartsWith("Không đọc được tệp Excel này.", made.Note, StringComparison.Ordinal);
        // Thực thể XML tự nhân bản không được bung ra.
        const string bomb = "<!DOCTYPE x [<!ENTITY a \"aaaa\">]><x>&a;</x>";
        var zip = new MemoryStream();
        using (var file = new System.IO.Compression.ZipArchive(zip, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(file.CreateEntry("xl/workbook.xml").Open())) writer.Write(bomb);
        zip.Position = 0;
        Assert.Throws<InvalidDataException>(() => ReadSheet(zip));
    });

    [Fact]
    public Task Preview_never_locks_the_file() => Run(async (host, _) =>
    {
        var disk = new LocalFiles();
        var item = Item(host, "ảnh.png");
        using (File.Open(item.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            Assert.NotNull((await disk.PreviewAsync(item, TestContext.Current.CancellationToken)).Picture);
        File.Delete(item.Path);
        Assert.Contains("Không còn thấy", (await disk.PreviewAsync(item, TestContext.Current.CancellationToken)).Note, StringComparison.Ordinal);
    });

    // ---- Kéo thả ----

    static readonly string Disk = OperatingSystem.IsWindows() ? @"C:\" : "/";

    [Theory]
    [InlineData("a/tệp.txt", "b", false, false, true)]     // cùng ổ thì chuyển
    [InlineData("a/tệp.txt", "b", true, false, false)]     // Ctrl ép chép
    [InlineData("a/tệp.txt", "a", false, false, null)]     // đã ở đó rồi
    [InlineData("a/tệp.txt", "a", true, false, false)]     // Ctrl trong cùng thư mục: tạo bản sao
    [InlineData("a", "a", false, false, null)]             // vào chính nó
    [InlineData("a", "a/con", true, false, null)]          // vào con của chính nó
    [InlineData("a", "ab", false, false, true)]            // chỉ giống phần đầu tên
    public void Dropping_moves_or_copies_like_windows(string from, string to, bool control, bool shift, bool? moves) =>
        Assert.Equal(moves, FileText.DropMoves([Path.GetFullPath(Path.Combine(Disk, from))], Path.GetFullPath(Path.Combine(Disk, to)), control, shift));

    [Fact]
    public void Dropping_on_another_drive_copies_unless_shift()
    {
        Assert.Null(FileText.DropMoves([Path.Combine(Disk, "a")], FolderTab.Home, false, false));
        if (!OperatingSystem.IsWindows()) return;
        Assert.False(FileText.DropMoves([@"C:\a.txt"], @"D:\b", false, false));
        Assert.True(FileText.DropMoves([@"C:\a.txt"], @"D:\b", false, true));
    }

    static async Task<DataTransfer> Carry(Host host, params string[] paths)
    {
        var data = new DataTransfer();
        foreach (string path in paths)
        {
            IStorageItem? item = Directory.Exists(path)
                ? await host.Window.StorageProvider.TryGetFolderFromPathAsync(path) : await host.Window.StorageProvider.TryGetFileFromPathAsync(path);
            data.Add(DataTransferItem.CreateFile(item!));
        }
        return data;
    }

    static Point Middle(Host host, Visual control) => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host.Window)!.Value;

    static ListBoxItem Row(Host host, string name) => (ListBoxItem)host.Find<ListBox>("List").ContainerFromItem(Item(host, name))!;

    internal static async Task DropOn(Host host, Visual target, RawInputModifiers keys, params string[] paths)
    {
        var at = Middle(host, target);
        const DragDropEffects both = DragDropEffects.Copy | DragDropEffects.Move;
        var data = await Carry(host, paths);
        host.Window.DragDrop(at, RawDragEventType.DragEnter, data, both, keys);
        host.Window.DragDrop(at, RawDragEventType.DragOver, data, both, keys);
        Host.Settle();
        host.Window.DragDrop(at, RawDragEventType.Drop, data, both, keys);
        Host.Settle();
    }

    [Fact]
    public Task Files_drop_into_a_folder_row_a_place_or_a_tab() => Run(async (host, root) =>
    {
        string note = Path.Combine(root, "ghi chú.txt"), papers = Path.Combine(root, "Hồ sơ");
        await DropOn(host, Row(host, "Hồ sơ"), RawInputModifiers.None, note);
        await Host.Until(() => host.Files.Transfers.Count == 1);
        Assert.Equal((papers, true), (host.Files.Transfers[0].Folder, host.Files.Transfers[0].Move));
        Assert.Equal([note], host.Files.Transfers[0].Paths);

        await DropOn(host, Row(host, "Hồ sơ"), RawInputModifiers.Control, note);
        await Host.Until(() => host.Files.Transfers.Count == 2);
        Assert.False(host.Files.Transfers[1].Move);

        // Thả lên một tệp thì vào thư mục đang mở; tệp đang ở sẵn đó nên không có gì để làm.
        await DropOn(host, Row(host, "ảnh.png"), RawInputModifiers.None, note);
        // Thư mục không thả được vào chính nó.
        await DropOn(host, Row(host, "Hồ sơ"), RawInputModifiers.None, papers);
        Assert.Equal(2, host.Files.Transfers.Count);

        host.Model.Files.TogglePin(papers);
        host.Model.Files.OpenTab(Path.Combine(root, "Bản vẽ"), activate: false);
        Host.Settle();
        var place = host.Find<ItemsControl>("PlaceList").GetVisualDescendants().OfType<Button>().Last(button => button.DataContext is Place { Pinned: true });
        await DropOn(host, place, RawInputModifiers.None, note);
        await Host.Until(() => host.Files.Transfers.Count == 3);
        Assert.Equal(papers, host.Files.Transfers[2].Folder);
        Assert.DoesNotContain("drop", place.Classes);

        var tab = host.Window.GetVisualDescendants().OfType<Border>().First(border => border.Classes.Contains("tab") && border.DataContext is FolderTab { IsCurrent: false });
        await DropOn(host, tab, RawInputModifiers.None, note);
        await Host.Until(() => host.Files.Transfers.Count == 4);
        Assert.Equal(Path.Combine(root, "Bản vẽ"), host.Files.Transfers[3].Folder);
    });

    [Fact]
    public Task Dragging_files_to_the_end_of_the_tabs_scrolls_to_hidden_ones() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        for (int i = 0; i < 11; i++) files.OpenTab(root, activate: false);
        Host.Settle();
        var strip = host.Find<ItemsControl>("Tabs");
        double Right() => strip.ContainerFromIndex(11)!.TranslatePoint(new Point(strip.ContainerFromIndex(11)!.Bounds.Width, 0), strip)!.Value.X;
        Assert.True(Right() > strip.Bounds.Width + 100, "Cần có tab bị khuất");
        var data = await Carry(host, Path.Combine(root, "ghi chú.txt"));
        var edge = strip.TranslatePoint(new Point(strip.Bounds.Width - 6, strip.Bounds.Height / 2), host.Window)!.Value;
        host.Window.DragDrop(edge, RawDragEventType.DragEnter, data, DragDropEffects.Move, RawInputModifiers.None);
        for (int i = 0; i < 100; i++)
        {
            host.Window.DragDrop(edge, RawDragEventType.DragOver, data, DragDropEffects.Move, RawInputModifiers.None);
            Host.Settle();
        }
        Assert.Equal(strip.Bounds.Width, Right(), 0.5);
        host.Window.DragDrop(edge, RawDragEventType.DragLeave, data, DragDropEffects.Move, RawInputModifiers.None);
    });

    [Fact]
    public Task Holding_files_over_a_tab_opens_it() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        files.OpenTab(Path.Combine(root, "Bản vẽ"), activate: false);
        Host.Settle();
        var tab = host.Window.GetVisualDescendants().OfType<Border>().First(border => border.Classes.Contains("tab") && border.DataContext is FolderTab { IsCurrent: false });
        var data = await Carry(host, Path.Combine(root, "ghi chú.txt"));
        host.Window.DragDrop(Middle(host, tab), RawDragEventType.DragEnter, data, DragDropEffects.Move, RawInputModifiers.None);
        host.Window.DragDrop(Middle(host, tab), RawDragEventType.DragOver, data, DragDropEffects.Move, RawInputModifiers.None);
        await Host.Until(() => files.Current.Path == Path.Combine(root, "Bản vẽ"));
        host.Window.DragDrop(Middle(host, tab), RawDragEventType.DragLeave, data, DragDropEffects.Move, RawInputModifiers.None);
        Assert.Empty(host.Files.Transfers);
    });

    [Fact]
    public Task A_move_can_be_undone_unless_it_met_a_file_of_the_same_name() => Run(async (host, root) =>
    {
        host.Files.ReallyMoves = true;
        var files = host.Model.Files;
        string note = Path.Combine(root, "ghi chú.txt"), papers = Path.Combine(root, "Hồ sơ"), moved = Path.Combine(papers, "ghi chú.txt");
        Assert.True(await files.TransferAsync([note], papers, move: true));
        Assert.Equal("Hoàn tác", host.Model.ToastAction);
        Assert.False(File.Exists(note));
        host.Model.RunToast();
        await Host.Until(() => File.Exists(note) && !File.Exists(moved));

        host.Files.ReallyMoves = false;
        File.WriteAllText(moved, "bản khác");
        Assert.True(await files.TransferAsync([note], papers, move: true));
        Assert.Null(host.Model.ToastAction);
    });

    [Fact]
    public Task Pressing_one_of_several_chosen_files_keeps_the_group_until_release() => Run(async (host, _) =>
    {
        await Pick(host, "ghi chú.txt", "ảnh.png");
        var at = Middle(host, Row(host, "ảnh.png"));
        host.Window.MouseDown(at, MouseButton.Left);
        Host.Settle();
        Assert.Equal(2, host.Model.Files.Current.Selected.Count);
        host.Window.MouseUp(at, MouseButton.Left);
        Host.Settle();
        Assert.Equal("ảnh.png", Assert.Single(host.Model.Files.Current.Selected).Name);
    });

    static void Press(Host host, string name, RawInputModifiers keys = RawInputModifiers.None)
    {
        host.Window.MouseDown(Middle(host, Row(host, name)), MouseButton.Left, keys);
        Host.Settle();
    }

    static void Lift(Host host, string name, RawInputModifiers keys = RawInputModifiers.None)
    {
        host.Window.MouseUp(Middle(host, Row(host, name)), MouseButton.Left, keys);
        Host.Settle();
    }

    static string Chosen(Host host) => string.Join(" ", host.Model.Files.Current.Selected.Select(item => item.Name).Order(StringComparer.Ordinal));
    static string Cargo(Host host) => string.Join(" ", host.Window.GetVisualDescendants().OfType<FolderPane>().First().Cargo.Select(Path.GetFileName).Order(StringComparer.Ordinal));

    static Task RunLetters(Func<Host, string, Task> test) => Run(async (host, root) =>
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "chữ")).FullName;
        foreach (string name in new[] { "a", "b", "c", "d" }) File.WriteAllText(Path.Combine(folder, name), name);
        await host.Model.Files.GoAsync(folder);
        await Host.Until(() => host.Model.Files.Current.Items.Count == 4);
        await test(host, folder);
    });

    [Theory]
    [InlineData("a b", "b", RawInputModifiers.None, "a b", "b")]
    [InlineData("a b", "b", RawInputModifiers.Control, "a b", "a")]
    [InlineData("a", "a", RawInputModifiers.Control, "a", "")]
    [InlineData("a", "b", RawInputModifiers.Control, "a b", "a b")]
    [InlineData("a b", "c", RawInputModifiers.None, "c", "c")]
    public Task The_file_under_the_pointer_is_always_carried(string chosen, string pressed, RawInputModifiers keys, string carried, string left) => RunLetters(async (host, _) =>
    {
        await Pick(host, chosen.Split(' '));
        Press(host, pressed, keys);
        Assert.Equal(carried, Cargo(host));
        // Nhả chuột tại chỗ là một cú bấm bình thường.
        Lift(host, pressed, keys);
        Assert.Equal(left, Chosen(host));
        Assert.Equal("", Cargo(host));
    });

    [Fact]
    public Task Shift_on_a_chosen_file_still_picks_the_range() => RunLetters((host, _) =>
    {
        Press(host, "a");
        Lift(host, "a");
        Press(host, "d", RawInputModifiers.Shift);
        Lift(host, "d", RawInputModifiers.Shift);
        Assert.Equal("a b c d", Chosen(host));
        Press(host, "b", RawInputModifiers.Shift);
        Assert.Equal("a b c d", Cargo(host));
        Lift(host, "b", RawInputModifiers.Shift);
        Assert.Equal("a b", Chosen(host));
        Press(host, "c", RawInputModifiers.Shift);
        Lift(host, "c", RawInputModifiers.Shift);
        Assert.Equal("a b c", Chosen(host));
        // Bàn phím đi tiếp từ dòng vừa bấm, không phải từ dòng đầu của nhóm.
        Press(host, "b", RawInputModifiers.Shift);
        Lift(host, "b", RawInputModifiers.Shift);
        host.Press(Key.Down, RawInputModifiers.Shift);
        Assert.Equal("a b c", Chosen(host));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Pressing_again_quickly_carries_the_group_and_two_clicks_still_open() => RunLetters((host, _) =>
    {
        Press(host, "a");
        Lift(host, "a");
        Press(host, "b", RawInputModifiers.Control);
        Lift(host, "b", RawInputModifiers.Control);
        // Lần nhấn thứ hai sát lần trước được tính là bấm đúp.
        Press(host, "b");
        Assert.Equal("a b", Cargo(host));
        Lift(host, "b");
        Press(host, "c");
        Lift(host, "c");
        host.Files.Opened.Clear();
        Press(host, "c");
        Lift(host, "c");
        Assert.Equal(["c"], host.Files.Opened);
        return Task.CompletedTask;
    });

    /// <summary>Gói kéo cắt đuôi tên như Windows, nên kéo “a.” sẽ thả nhầm “a” nằm cạnh.</summary>
    [Fact]
    public Task A_name_windows_would_shorten_is_not_dragged() => RunLetters(async (host, folder) =>
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Chỉ Windows cắt đuôi tên");
        string raw = @"\\?\" + Path.Combine(folder, "a.");
        File.WriteAllText(raw, "đang chọn");
        try
        {
            await host.Model.Files.RefreshAsync();
            await Host.Until(() => host.Model.Files.Current.Items.Count == 5);
            var at = Middle(host, Row(host, "a."));
            Press(host, "a.");
            host.Window.MouseMove(at + new Point(30, 0), RawInputModifiers.LeftMouseButton);
            await Host.Until(() => host.Model.HasToast);
            Assert.Contains("dấu chấm hoặc dấu cách", host.Model.Toast, StringComparison.Ordinal);
            host.Window.MouseUp(at, MouseButton.Left);
        }
        finally { File.Delete(raw); }
    });

    [Theory]
    [InlineData(PointerType.Pen)]
    [InlineData(PointerType.Touch)]
    public Task Pens_and_fingers_scroll_instead_of_dragging(PointerType type) => RunLetters(async (host, _) =>
    {
        await Pick(host, "a");
        var row = Row(host, "b");
        row.RaiseEvent(new PointerPressedEventArgs(row, new Pointer(77, type, true), host.Window, Middle(host, row), 1,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        Host.Settle();
        Assert.Equal("", Cargo(host));
    });

    [Fact]
    public Task Search_results_only_drop_onto_a_folder() => Run(async (host, root) =>
    {
        host.Files.ReallyMoves = true;
        var tab = host.Model.Files.Current;
        tab.Deep = true;
        tab.Filter = "bảo ôn";
        await Host.Until(() => Done(host) && tab.Items.Count == 2);
        string[] all = [.. tab.Items.Select(item => item.Path)];
        await DropOn(host, Row(host, "Bảo ôn ống gió.xlsx"), RawInputModifiers.None, Item(host, "Bảo ôn ống gió.xlsx").Path);
        await DropOn(host, Row(host, "bảo ôn chung.txt"), RawInputModifiers.None, all);
        Assert.Empty(host.Files.Transfers);
        Assert.All(all, path => Assert.True(File.Exists(path)));

        tab.Filter = "tầng 6";
        await Host.Until(() => Done(host) && tab.Items.Any(item => item.IsFolder));
        string papers = Path.Combine(root, "Bản vẽ", "Tầng 6"), note = Path.Combine(root, "ghi chú.txt");
        await DropOn(host, Row(host, "Tầng 6"), RawInputModifiers.None, note);
        await Host.Until(() => File.Exists(Path.Combine(papers, "ghi chú.txt")));
    });

    [Theory]
    [InlineData("a b c", "b", "a b c")]
    [InlineData("a", "a", "a")]
    [InlineData("a b", "d", "a b")]
    public Task Files_stay_chosen_when_another_app_writes_to_them(string chosen, string changed, string left) => RunLetters(async (host, folder) =>
    {
        await Pick(host, chosen.Split(' '));
        File.AppendAllText(Path.Combine(folder, changed), "thêm nhiều chữ hơn");
        await host.Model.Files.RefreshAsync();
        Host.Settle();
        Assert.Equal(left, Chosen(host));
        Assert.Equal(left, string.Join(" ", host.Find<ListBox>("List").SelectedItems!.OfType<FileItem>().Select(item => item.Name).Order(StringComparer.Ordinal)));
        Assert.Equal(left.Split(' ').Length, host.Model.Files.Movable().Length);

        // Tệp bị xoá thật thì thôi chọn, và tệp mới trùng tên không tự được chọn.
        string gone = Path.Combine(folder, chosen[..1]);
        File.Delete(gone);
        await host.Model.Files.RefreshAsync();
        Host.Settle();
        Assert.DoesNotContain(chosen[..1], Chosen(host), StringComparison.Ordinal);
        File.WriteAllText(gone, "");
        await host.Model.Files.RefreshAsync();
        Host.Settle();
        Assert.DoesNotContain(chosen[..1], Chosen(host), StringComparison.Ordinal);
    });

    [Fact]
    public Task A_folder_and_a_file_inside_it_travel_together_both_ways() => Run(async (host, root) =>
    {
        host.Files.ReallyMoves = true;
        string floor = Path.Combine(root, "Bản vẽ", "Tầng 6"), drawing = Path.Combine(floor, "Tầng 6.dwg"), papers = Path.Combine(root, "Hồ sơ");
        foreach (string[] picked in new[] { new[] { drawing, floor }, [floor, drawing] })
        {
            Assert.True(await host.Model.Files.TransferAsync(picked, papers, move: true));
            Assert.Equal([floor], host.Files.Transfers[^1].Paths);
            Assert.True(File.Exists(Path.Combine(papers, "Tầng 6", "Tầng 6.dwg")));
            Assert.Equal("Hoàn tác", host.Model.ToastAction);
            host.Model.RunToast();
            await Host.Until(() => File.Exists(drawing) && host.Model.Toast == "Đã trả về chỗ cũ.");
            Assert.Empty(Directory.GetFileSystemEntries(papers));
        }
        Assert.Equal([floor, papers], FileText.Outermost([drawing, floor, papers, floor + " cũ", floor.ToUpperInvariant()]).Except([floor + " cũ"]));
    });

    [Fact]
    public Task Undo_returns_each_file_to_its_own_folder() => Run(async (host, root) =>
    {
        host.Files.ReallyMoves = true;
        string papers = Path.Combine(root, "Hồ sơ");
        string[] before = [Path.Combine(root, "Bản vẽ", "bảo ôn chung.txt"), Path.Combine(root, "Bản vẽ", "Tầng 6", "Tầng 6.dwg"), Path.Combine(root, "ghi chú.txt")];
        Assert.True(await host.Model.Files.TransferAsync(before, papers, move: true));
        Assert.Equal(3, Directory.GetFiles(papers).Length);
        Assert.Equal("Hoàn tác", host.Model.ToastAction);
        host.Model.RunToast();
        await Host.Until(() => before.All(File.Exists) && host.Model.Toast == "Đã trả về chỗ cũ.");
        Assert.Empty(Directory.GetFiles(papers));
    });

    /// <summary>Windows đổi tên tệp thành tên thư mục đã mất mà không báo gì.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_missing_folder_refuses_files_instead_of_renaming_them(bool move)
    {
        string root = Seed();
        try
        {
            string note = Path.Combine(root, "ghi chú.txt"), gone = Path.Combine(root, "đã xoá");
            var problem = await Assert.ThrowsAsync<FileProblem>(() => new LocalFiles().TransferAsync([note], gone, move, 0));
            Assert.Contains("đã xoá", problem.Message, StringComparison.Ordinal);
            Assert.True(File.Exists(note));
            Assert.False(Path.Exists(gone));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public Task A_folder_that_keeps_changing_still_shows_search_results() => Run(async (host, root) =>
    {
        host.Files.BeforeFind = () => Task.Delay(700);
        var tab = host.Model.Files.Current;
        tab.Deep = true;
        tab.Filter = "bảo ôn";
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 4000)
        {
            File.AppendAllText(Path.Combine(root, "đang tải.part"), "x");
            await Task.Delay(50);
            Host.Settle();
        }
        Assert.Equal(2, tab.Items.Count);
        // Mỗi lượt gần một giây và nghỉ bằng chừng đó, nên bốn giây không quá bốn lượt.
        Assert.InRange(host.Files.Finds, 2, 4);
    });

    [Fact]
    public Task Another_folder_does_not_wait_for_the_last_search() => Run(async (host, root) =>
    {
        host.Files.BeforeFind = () => Task.Delay(1500);
        var tab = host.Model.Files.Current;
        tab.Deep = true;
        tab.Filter = "bảo ôn";
        await Host.Until(() => Done(host) && tab.Items.Count == 2);
        // Đổi ở đây bắt đầu quãng nghỉ dài bằng lượt tìm vừa rồi.
        File.WriteAllText(Path.Combine(root, "mới.txt"), "");
        await Task.Delay(150);
        Host.Settle();
        string papers = Path.Combine(root, "Hồ sơ");
        await host.Model.Files.GoAsync(papers);
        File.WriteAllText(Path.Combine(papers, "biên bản.txt"), "");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Host.Until(() => tab.Items.Count == 1);
        Assert.InRange(clock.ElapsedMilliseconds, 0, 1100);
    });

    // ---- Thư mục thật ----

    /// <summary>Đặt XE_REAL_FOLDER để đo tìm kiếm và xem trước trên hồ sơ thật. Chỉ đọc, không chạm vào tệp.</summary>
    [Fact]
    public Task A_real_folder_is_searched_and_previewed_quickly()
    {
        string root = Environment.GetEnvironmentVariable("XE_REAL_FOLDER") ?? "";
        Assert.SkipUnless(root.Length > 0, "Chưa đặt XE_REAL_FOLDER");
        return Host.Run(async host =>
        {
            var output = TestContext.Current.TestOutputHelper!;
            var disk = new LocalFiles();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var size = await disk.MeasureAsync(root, TestContext.Current.CancellationToken);
            output.WriteLine($"đếm {size.Files} tệp, {size.Folders} thư mục, {FileText.Bytes(size.Bytes)}: {clock.ElapsedMilliseconds} ms");
            foreach (string name in new[] { "khong co ten nay", "a" })
            {
                clock.Restart();
                long first = -1;
                int count = 0;
                await foreach (var batch in disk.FindAsync(root, name, true, TestContext.Current.CancellationToken))
                {
                    if (first < 0) first = clock.ElapsedMilliseconds;
                    count += batch.Count;
                }
                output.WriteLine($"tìm “{name}”: {count} kết quả, đầu tiên sau {first} ms, xong sau {clock.ElapsedMilliseconds} ms");
            }
            var files = host.Model.Files;
            files.ShowPreview = true;
            foreach (string kind in (string[])[".dwg", ".pdf", ".xlsx", ".docx", ".mp4", ".rvt"])
            {
                var found = new List<FileItem>();
                await foreach (var batch in disk.FindAsync(root, kind, true, TestContext.Current.CancellationToken)) found.AddRange(batch);
                if (found.Where(i => i.Name.EndsWith(kind, StringComparison.OrdinalIgnoreCase)).MaxBy(i => i.Size) is not { } item) { output.WriteLine(kind + ": không có"); continue; }
                clock.Restart();
                using var made = (await disk.PreviewAsync(item, TestContext.Current.CancellationToken)).Picture;
                output.WriteLine($"{kind} {item.SizeText}: {(made is null ? "không có hình" : made.PixelSize.ToString())} sau {clock.ElapsedMilliseconds} ms");
                await files.ShowPlaceAsync(item);
                await Host.Until(() => files.Card is { IsReady: true, Item: not null } card && card.Item.Path == item.Path);
                host.Shot("that" + kind.Replace('.', '-'));
            }
        }, page: AppPage.Files);
    }

    // ---- Ảnh ----

    [Theory]
    [InlineData(ThemeChoice.Dark)]
    [InlineData(ThemeChoice.Light)]
    public Task Search_and_preview_render(ThemeChoice theme) => Run(async (host, root) =>
    {
        string name = theme.ToString().ToLowerInvariant();
        host.Model.Options.ThemeIndex = (int)theme;
        var files = host.Model.Files;
        File.WriteAllText(Path.Combine(root, "kiểm lưu lượng.py"), """
            def luu_luong(dien_tich: float, van_toc: float) -> float:
                # m³/h, diện tích tính bằng m²
                return round(dien_tich * van_toc * 3600, 1)


            for tang in range(2, 11):
                print(tang, luu_luong(0.35 * 0.25, 6.5))
            """);
        files.ShowPreview = true;
        await files.RefreshAsync();
        await Pick(host, "kiểm lưu lượng.py");
        await Host.Until(() => files.Card is { IsReady: true, Text: not null });
        host.Shot(name + "-20-preview-text");
        await Pick(host, "ảnh.png");
        await Host.Until(() => files.Card is { IsReady: true, Picture: not null });
        host.Shot(name + "-21-preview-picture");
        files.Current.Deep = true;
        files.Current.Filter = "tang 6";
        await Host.Until(() => Done(host) && Names(host).Length == 2);
        await Pick(host, "Tầng 6.dwg");
        await Host.Until(() => files.Card is { IsReady: true, Kind: FileKind.Cad });
        Assert.NotNull(files.Card!.Note);
        host.Shot(name + "-22-search");
    });
}
