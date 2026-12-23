using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace XEnterprise.Services;

/// <summary>Mấy chục dòng đầu của tệp Excel. Đọc thẳng gói zip nên không cần cài Excel và không khoá tệp.</summary>
public static partial class SheetPreview
{
    public const int MostRows = 60, MostColumns = 12, MostWidth = 28;
    // Ô cuối dòng hiện tối đa 120 ký tự, phần dư là để trừ khoảng trắng thừa. Một chữ dài vài triệu ký tự
    // dùng chung cho mọi ô sẽ chiếm hàng GB nếu đọc hết.
    const int MostText = 400;
    /// <summary>Số trang tính, quan hệ và mã định dạng tối đa được nhớ.</summary>
    const int MostParts = 20_000;
    /// <summary>Ngày sau 31/12/9999, ngày cuối mà Excel và .NET biết.</summary>
    const double LastDay = 2_958_466;
    /// <summary>Số cột của một trang tính Excel.</summary>
    const int SheetColumns = 16_384;
    const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string StrictMain = "http://purl.oclc.org/ooxml/spreadsheetml/main";

    // Tệp lạ: không tải gì từ ngoài, không bung thực thể, và dừng khi XML dài bất thường.
    static readonly XmlReaderSettings Safe = new()
    {
        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true,
        MaxCharactersInDocument = 50_000_000, CloseInput = true,
    };

    sealed record Cell(int Column, string Kind, string Value, int Style);

    /// <summary>
    /// Trần cho tệp cố ý phá. XmlReader nạp trọn một thẻ cùng các thuộc tính và nhớ mọi thẻ cha, nên phải chặn cả hai.
    /// Excel cho một ô tối đa 32.767 ký tự, xa dưới mức này.
    /// </summary>
    sealed class Guard(CancellationToken cancel)
    {
        const int MostNode = 1 << 20, MostDepth = 64;
        int left = MostNode;

        public void Renew()
        {
            cancel.ThrowIfCancellationRequested();
            left = MostNode;
        }

        public bool Next(XmlReader? xml)
        {
            Renew();
            if (xml?.Read() != true) return false;
            return xml.Depth <= MostDepth ? true : throw new InvalidDataException("Thẻ lồng quá sâu.");
        }

        public void Spend(int bytes)
        {
            cancel.ThrowIfCancellationRequested();
            if ((left -= bytes) < 0) throw new InvalidDataException("Một thẻ quá lớn.");
        }
    }

    /// <summary>Luồng đọc báo cho <see cref="Guard"/> biết đã đọc bao nhiêu.</summary>
    sealed class Metered(Stream inner, Guard guard) : Stream
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = inner.Read(buffer, offset, count);
            guard.Spend(read);
            return read;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>Trang tính mà Excel sẽ hiện khi mở tệp, và tên mọi trang.</summary>
    /// <exception cref="InvalidDataException">Tệp hỏng, quá lớn, hoặc có mật khẩu nên không phải gói zip.</exception>
    public static (string Text, string Shown, string[] Sheets) Read(Stream file, CancellationToken cancel = default)
    {
        var guard = new Guard(cancel);
        try
        {
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            var (sheets, active, from1904) = Book(zip, guard);
            if (sheets.Count == 0) throw new InvalidDataException("Không có trang tính.");
            var (name, id) = sheets[active];
            var rows = Rows(zip, Targets(zip, guard).GetValueOrDefault(id) ?? throw new InvalidDataException("Thiếu trang tính."), guard);
            var strings = Strings(zip, rows.SelectMany(row => row).Where(cell => cell.Kind == "s"), guard);
            var formats = Formats(zip, rows.SelectMany(row => row).Where(IsNumber).Select(cell => cell.Style).ToHashSet(), guard);
            var table = rows.ConvertAll(row => row.ConvertAll(cell => (cell.Column, Text: Show(cell, strings, formats, from1904), Number: IsNumber(cell))));
            return (Lay(table), name, [.. sheets.Select(sheet => sheet.Name)]);
        }
        catch (Exception ex) when (ex is XmlException or FormatException or OverflowException) { throw new InvalidDataException(ex.Message, ex); }
    }

    // ---- Đọc gói ----

    static XmlReader? Open(ZipArchive zip, string path, Guard guard)
    {
        // Vài phần mềm ghi tên khác hoa thường, chẳng hạn SharedStrings.xml.
        var entry = zip.GetEntry(path) ?? zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, path, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return null;
        guard.Renew();
        return XmlReader.Create(new Metered(entry.Open(), guard), Safe);
    }

    static bool Starts(XmlReader xml, string name) =>
        xml.NodeType == XmlNodeType.Element && xml.LocalName == name && xml.NamespaceURI is Main or StrictMain;

    static int Whole(string? text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;

    static (List<(string Name, string Id)> Sheets, int Active, bool From1904) Book(ZipArchive zip, Guard guard)
    {
        using var xml = Open(zip, "xl/workbook.xml", guard) ?? throw new InvalidDataException("Không phải tệp Excel.");
        List<(string, string)> sheets = [];
        List<int> places = [];
        int place = 0, active = 0;
        bool from1904 = false;
        while (guard.Next(xml))
        {
            if (Starts(xml, "workbookPr")) from1904 = xml.GetAttribute("date1904") is "1" or "true";
            else if (Starts(xml, "workbookView")) active = Whole(xml.GetAttribute("activeTab"));
            else if (Starts(xml, "sheet"))
            {
                if (place > MostParts) throw new InvalidDataException("Quá nhiều trang tính.");
                // Trang ẩn không hiện trong Excel, nên cũng không hiện ở đây.
                if (xml.GetAttribute("state") is null or "visible")
                {
                    string id = "";
                    while (xml.MoveToNextAttribute())
                        if (xml.LocalName == "id" && xml.NamespaceURI.Contains("relationships", StringComparison.Ordinal)) id = xml.Value;
                    xml.MoveToElement();
                    // Excel cho tên trang tối đa 31 ký tự.
                    sheets.Add((Cut(xml.GetAttribute("name") ?? "", 31), id));
                    places.Add(place);
                }
                place++;
            }
        }
        return (sheets, Math.Max(0, places.IndexOf(active)), from1904);
    }

    static Dictionary<string, string> Targets(ZipArchive zip, Guard guard)
    {
        var found = new Dictionary<string, string>();
        using var xml = Open(zip, "xl/_rels/workbook.xml.rels", guard);
        while (found.Count < MostParts && guard.Next(xml))
            if (xml!.NodeType == XmlNodeType.Element && xml.LocalName == "Relationship" && xml.GetAttribute("Id") is { } id && xml.GetAttribute("Target") is { } target)
                found[id] = target.StartsWith('/') ? target[1..] : "xl/" + target;
        return found;
    }

    static List<List<Cell>> Rows(ZipArchive zip, string path, Guard guard)
    {
        using var xml = Open(zip, path, guard) ?? throw new InvalidDataException("Thiếu trang tính.");
        List<List<Cell>> rows = [];
        // Chỗ của từng cột trong bảng, không kể cột ẩn. -1 là cột ẩn.
        var seats = new int[SheetColumns];
        int seated = 0, seat = 0;
        void Seat(int until, bool hidden)
        {
            for (; seated < Math.Min(until, SheetColumns); seated++) seats[seated] = hidden ? -1 : seat++;
        }
        while (rows.Count < MostRows && guard.Next(xml))
        {
            // Các dải cột xếp tăng dần, nên dải nào lùi lại thì không có tác dụng.
            if (Starts(xml, "col") && xml.GetAttribute("hidden") is "1" or "true")
            {
                Seat(Whole(xml.GetAttribute("min")) - 1, hidden: false);
                Seat(Whole(xml.GetAttribute("max")), hidden: true);
            }
            if (!Starts(xml, "row") || xml.GetAttribute("hidden") is "1" or "true") continue;
            Seat(SheetColumns, hidden: false);
            var row = new List<Cell>();
            using var inside = xml.ReadSubtree();
            int column = 0, taken = -1;
            while (guard.Next(inside))
            {
                if (!Starts(inside, "c")) continue;
                // Địa chỉ ô hỏng thì coi như ô kế tiếp.
                if (inside.GetAttribute("r") is { } place && Column(place) is >= 0 and var at) column = at;
                // Địa chỉ phải tăng dần. Hàng nghìn ô cùng ghi A1 sẽ dồn hết vào một dòng nếu nhận tất.
                if (column < SheetColumns && column > taken && seats[column] is >= 0 and < MostColumns and var shown)
                {
                    taken = column;
                    var (kind, style) = (inside.GetAttribute("t") ?? "n", Whole(inside.GetAttribute("s")));
                    using var cell = inside.ReadSubtree();
                    // Chữ nằm thẳng trong ô có thể chia nhiều đoạn định dạng; công thức <f> thì bỏ qua, chỉ lấy kết quả.
                    var (value, formula) = Collect(cell, kind == "inlineStr" ? "t" : "v", guard);
                    if (value.Length > 0) row.Add(new Cell(shown, kind, value, style));
                    // Tệp do chương trình tạo ra có thể chỉ ghi công thức. Để trống thì người xem tưởng ô không có gì.
                    else if (formula && kind == "n") row.Add(new Cell(shown, "str", "(chưa tính)", style));
                }
                column++;
            }
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>Ghép chữ trong mọi thẻ cùng tên. Chú âm tiếng Nhật nằm trong rPh, không phải nội dung ô.</summary>
    static (string Text, bool Formula) Collect(XmlReader xml, string name, Guard guard)
    {
        var text = new StringBuilder();
        var part = new char[MostText];
        bool taking = false, formula = false;
        int phonetic = -1;
        while (guard.Next(xml))
        {
            if (Starts(xml, "f")) formula = true;
            if (Starts(xml, "rPh") && !xml.IsEmptyElement && phonetic < 0) phonetic = xml.Depth;
            else if (xml.NodeType == XmlNodeType.EndElement && xml.Depth == phonetic) phonetic = -1;
            else if (Starts(xml, name)) taking = !xml.IsEmptyElement;
            else if (xml.NodeType == XmlNodeType.EndElement && xml.LocalName == name) taking = false;
            else if (taking && phonetic < 0 && xml.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace)
                // Đọc từng khúc để chữ dài không nằm trọn trong bộ nhớ, và đọc cho hết để phần dư không tính vào thẻ sau.
                while (xml.ReadValueChunk(part, 0, part.Length) is > 0 and var read)
                {
                    guard.Renew();
                    text.Append(part, 0, Math.Min(read, MostText - text.Length));
                }
        }
        return (Cut(text.ToString(), MostText), formula);
    }

    /// <summary>Cắt chữ mà không tách đôi một ký tự ngoài bảng mã cơ bản (biểu tượng cảm xúc, chữ Hán hiếm).</summary>
    static string Cut(string text, int most)
    {
        if (text.Length > most) text = text[..most];
        return text.Length > 0 && char.IsHighSurrogate(text[^1]) ? text[..^1] : text;
    }

    internal static int Column(string place)
    {
        int column = 0;
        foreach (char letter in place.TakeWhile(char.IsAsciiLetter)) column = checked(column * 26 + (letter & 31));
        return column - 1;
    }

    /// <summary>Kho chữ dùng chung có thể rất lớn, nên chỉ đọc tới chữ cuối cùng cần tới.</summary>
    static Dictionary<int, string> Strings(ZipArchive zip, IEnumerable<Cell> cells, Guard guard)
    {
        var wanted = cells.Select(cell => Whole(cell.Value)).ToHashSet();
        var found = new Dictionary<int, string>();
        if (wanted.Count == 0) return found;
        int last = wanted.Max(), index = 0;
        using var xml = Open(zip, "xl/sharedStrings.xml", guard);
        while (index <= last && guard.Next(xml))
        {
            if (!Starts(xml!, "si")) continue;
            if (wanted.Contains(index))
            {
                using var one = xml!.ReadSubtree();
                found[index] = Collect(one, "t", guard).Text;
            }
            index++;
        }
        return found;
    }

    // ---- Định dạng ô ----

    enum Kind { General, Number, Date, Time, Hours, Minutes, Seconds, Hidden }

    /// <param name="Pattern">Mẫu số của .NET, đúng số chữ số thập phân mà Excel hiện.</param>
    /// <param name="Scale">100 cho phần trăm, 0,001 cho định dạng tính bằng nghìn.</param>
    readonly record struct Format(Kind Kind, string Pattern = "", double Scale = 1, bool Percent = false, bool Clock = false);

    // Các định dạng có số hiệu sẵn, không ghi mã trong tệp.
    static readonly Dictionary<int, string> BuiltIn = new()
    {
        [1] = "0", [2] = "0.00", [3] = "#,##0", [4] = "#,##0.00", [9] = "0%", [10] = "0.00%", [14] = "d/m/yyyy", [15] = "d-mmm-yy", [16] = "d-mmm", [17] = "mmm-yy",
        [18] = "h:mm", [19] = "h:mm:ss", [20] = "h:mm", [21] = "h:mm:ss", [22] = "d/m/yyyy h:mm", [37] = "#,##0", [38] = "#,##0", [39] = "#,##0.00", [40] = "#,##0.00",
        [41] = "#,##0", [42] = "#,##0", [43] = "#,##0.00", [44] = "#,##0.00", [45] = "h:mm:ss", [46] = "[h]:mm:ss", [47] = "h:mm:ss",
    };

    /// <summary>Định dạng của những kiểu ô thật sự dùng tới. Tệp lâu năm có thể mang hàng chục nghìn kiểu thừa.</summary>
    static Dictionary<int, Format> Formats(ZipArchive zip, HashSet<int> wanted, Guard guard)
    {
        Dictionary<int, string> codes = [];
        Dictionary<int, Format> known = [], found = [];
        if (wanted.Count == 0) return found;
        int last = wanted.Max(), index = 0;
        bool cells = false;
        using var xml = Open(zip, "xl/styles.xml", guard);
        while (index <= last && guard.Next(xml))
        {
            if (Starts(xml!, "cellXfs")) cells = !xml!.IsEmptyElement;
            else if (xml!.NodeType == XmlNodeType.EndElement && xml.LocalName == "cellXfs") break;
            // Excel cho mã định dạng tối đa 255 ký tự.
            else if (Starts(xml, "numFmt") && codes.Count < MostParts && xml.GetAttribute("formatCode") is { Length: <= 255 } code) codes[Whole(xml.GetAttribute("numFmtId"))] = code;
            else if (cells && Starts(xml, "xf"))
            {
                if (wanted.Contains(index))
                {
                    int id = Whole(xml.GetAttribute("numFmtId"));
                    if (!known.TryGetValue(id, out var format)) known[id] = format = Meaning(codes.GetValueOrDefault(id) ?? BuiltIn.GetValueOrDefault(id) ?? "");
                    found[index] = format;
                }
                index++;
            }
        }
        return found;
    }

    /// <summary>
    /// Ý nghĩa của mã định dạng. Chỉ xét phần đầu, các phần sau dấu chấm phẩy dành cho số âm, số 0 và chữ.
    /// Dạng nào không chắc hiện đúng thì hiện số như thường, vì một con số sai mà trông hợp lý thì tệ hơn.
    /// </summary>
    static Format Meaning(string code)
    {
        if (code.Trim() == ";;;") return new Format(Kind.Hidden);
        var plain = new StringBuilder();
        var total = Kind.General;
        bool words = false;
        for (int i = 0; i < code.Length && code[i] != ';'; i++)
        {
            char letter = code[i];
            if (letter is '\\' or '_' or '*') { words |= letter == '\\' && i + 1 < code.Length && char.IsLetter(code[i + 1]); i++; }
            else if (letter == '"')
            {
                int end = code.IndexOf('"', i + 1);
                words |= code.AsSpan(i, (end < 0 ? code.Length : end) - i).ToString().Any(char.IsLetter);
                i = end < 0 ? code.Length : end;
            }
            else if (letter == '[')
            {
                int end = code.IndexOf(']', i);
                string inside = end < 0 ? "" : code[(i + 1)..end].ToLowerInvariant();
                // [<1]0%;0 chọn cách hiện theo độ lớn của số.
                if (inside.Length > 0 && inside[0] is '<' or '>' or '=') return default;
                // [h]:mm là tổng số giờ, có thể quá 24. [mm]:ss là tổng số phút.
                if (inside.Length > 0 && inside.All(l => l == inside[0]) && inside[0] is 'h' or 'm' or 's')
                    total = inside[0] switch { 'h' => Kind.Hours, 'm' => Kind.Minutes, _ => Kind.Seconds };
                i = end < 0 ? code.Length : end;
            }
            else plain.Append(char.ToLowerInvariant(letter));
        }
        string left = plain.ToString().Replace("general", "", StringComparison.Ordinal);
        if (total != Kind.General) return new Format(total, Clock: left.Contains('s'));
        var span = left.AsSpan();
        if (!span.ContainsAny('#', '?'))
        {
            if (span.ContainsAny('d', 'y') || span.Contains('m') && !span.ContainsAny('h', 's', '0')) return new Format(Kind.Date);
            if (span.ContainsAny('h', 's')) return new Format(Kind.Time);
        }
        // Phân số và dạng lũy thừa hiện như số thường.
        if (!span.ContainsAny('0', '#', '?') || span.ContainsAny('/', 'e')) return default;
        // “# ##0,00” ngăn hàng nghìn bằng dấu cách.
        left = left.Replace("# #", "#,#", StringComparison.Ordinal);
        var parts = Digits().Match(left);
        // Còn chỗ cho chữ số nằm rời, như số điện thoại “0000 000 000”.
        if (left.AsSpan(parts.Index + parts.Length).ContainsAny('0', '#', '?')) return default;
        string whole = parts.Groups[1].Value, places = parts.Groups[2].Value;
        int fixedPlaces = Math.Min(places.LastIndexOf('0') + 1, 15), most = Math.Min(places.Length, 15);
        // Mỗi dấu phẩy ở cuối là chia một nghìn. Kèm chữ đơn vị như “tr” thì bỏ chữ là sai giá trị, nên hiện số đầy đủ.
        int thousands = whole.Length - whole.TrimEnd(',').Length + parts.Groups[3].Length;
        if (thousands > 0 && (words || left.Any(char.IsLetter))) return default;
        whole = whole.TrimEnd(',');
        bool percent = left.Contains('%');
        return new Format(Kind.Number, (whole.Contains(',') ? "#,##0" : new string('0', Math.Clamp(whole.Count(l => l == '0'), 1, 15)))
            + (most > 0 ? "." + new string('0', fixedPlaces) + new string('#', most - fixedPlaces) : ""), (percent ? 100 : 1) * Math.Pow(0.001, thousands), percent);
    }

    [GeneratedRegex(@"([0#?][0#?,]*)(?:\.([0#?]*))?(,*)")]
    private static partial Regex Digits();

    /// <summary>Số không có định dạng: đủ chữ số có nghĩa để không hiểu nhầm, bỏ phần đuôi do máy tính làm tròn.</summary>
    static string General(double number)
    {
        double size = Math.Abs(number);
        if (size is >= 1e15 or (> 0 and < 1e-9)) return number.ToString("0.#####E+0", Vietnamese.Culture);
        int places = size == 0 ? 0 : Math.Clamp(9 - (int)Math.Floor(Math.Log10(size)), 0, 18);
        return number.ToString("0." + new string('#', places), Vietnamese.Culture);
    }

    /// <summary>Ngày đầu năm 1900 theo cách đếm của Excel: có ngày 0, và có ngày 29/2 vốn không tồn tại.</summary>
    static string Day(double number, DateTime when) => number switch
    {
        < 1 => "00/01/1900",
        >= 60 and < 61 => "29/02/1900",
        _ => when.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
    };

    static bool IsNumber(Cell cell) => cell.Kind is "n" or "";

    static string Show(Cell cell, Dictionary<int, string> strings, Dictionary<int, Format> formats, bool from1904)
    {
        switch (cell.Kind)
        {
            case "s": return strings.GetValueOrDefault(Whole(cell.Value), "");
            case "b": return cell.Value == "1" ? "TRUE" : "FALSE";
            case "n" or "": break;
            default: return cell.Value;
        }
        if (!double.TryParse(cell.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return cell.Value;
        var format = formats.GetValueOrDefault(cell.Style);
        if (format.Kind == Kind.Hidden) return "";
        if (format.Kind == Kind.Number) return (number * format.Scale).ToString(format.Pattern, Vietnamese.Culture) + (format.Percent ? "%" : "");
        if (format.Kind is Kind.Hours or Kind.Minutes or Kind.Seconds && Math.Abs(number) < LastDay)
        {
            // Excel bỏ phần lẻ chứ không làm tròn lên: 1 giờ 30 phút 45 giây hiện 1:30.
            long seconds = (long)Math.Round(Math.Abs(number) * 86400), minutes = seconds / 60;
            string Two(long part) => (part % 60).ToString("00", CultureInfo.InvariantCulture);
            return (number < 0 ? "-" : "") + (format.Kind == Kind.Seconds ? seconds.ToString(CultureInfo.InvariantCulture)
                : (format.Kind == Kind.Minutes ? minutes.ToString(CultureInfo.InvariantCulture) : minutes / 60 + ":" + Two(minutes)) + (format.Clock ? ":" + Two(seconds) : ""));
        }
        double shift = from1904 ? 1462 : number < 60 ? 1 : 0;
        if (format.Kind is Kind.Date or Kind.Time && number >= 0 && number + shift < LastDay - 1e-8)
        {
            var when = DateTime.FromOADate(number + shift);
            bool clock = Math.Abs(number - Math.Round(number)) > 1e-6;
            return format.Kind == Kind.Time ? when.ToString(when.Second == 0 ? "HH:mm" : "HH:mm:ss", CultureInfo.InvariantCulture)
                : Day(number + (from1904 ? 1462 : 0), when) + (clock ? when.ToString(" HH:mm", CultureInfo.InvariantCulture) : "");
        }
        return General(number);
    }

    // ---- Xếp thành bảng chữ ----

    static string Lay(List<List<(int Column, string Text, bool Number)>> rows)
    {
        // Dấu tiếng Việt rời chiếm chỗ khi đếm ký tự nhưng không chiếm chỗ trên màn hình.
        rows = rows.ConvertAll(row => row.ConvertAll(cell => (cell.Column, string.Join(' ',
            cell.Text.Normalize(NormalizationForm.FormC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), cell.Number)));
        rows = rows.ConvertAll(row => row.FindAll(cell => cell.Item2.Length > 0));
        while (rows.Count > 0 && rows[^1].Count == 0) rows.RemoveAt(rows.Count - 1);
        var widths = new int[MostColumns];
        // Dòng chỉ có một ô thường là tiêu đề tràn sang phải, không quyết định bề rộng cột.
        foreach (var row in rows.Where(row => row.Count > 1))
            foreach (var (column, text, _) in row) widths[column] = Math.Max(widths[column], Math.Min(text.Length, MostWidth));

        var lines = new StringBuilder();
        foreach (var row in rows)
        {
            var line = new StringBuilder();
            foreach (var (column, text, number) in row)
            {
                int start = widths.Take(column).Sum(width => width == 0 ? 0 : width + 2);
                // Ô cuối dòng được tràn như trong Excel; ô ở giữa thì cắt cho khỏi đè ô kế.
                bool last = column == row[^1].Column;
                string shown = !last && text.Length > MostWidth ? Cut(text, MostWidth - 1) + "…" : text.Length > 120 ? Cut(text, 119) + "…" : text;
                if (number) start += Math.Max(0, widths[column] - shown.Length);
                line.Append(' ', Math.Max(line.Length > 0 ? 1 : 0, start - line.Length)).Append(shown);
            }
            lines.Append(line).Append('\n');
        }
        return lines.ToString().TrimEnd('\n');
    }
}
