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
    const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string StrictMain = "http://purl.oclc.org/ooxml/spreadsheetml/main";

    // Tệp lạ: không tải gì từ ngoài, không bung thực thể, và dừng khi XML dài bất thường.
    static readonly XmlReaderSettings Safe = new()
    {
        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true,
        MaxCharactersInDocument = 50_000_000, CloseInput = true,
    };

    sealed record Cell(int Column, string Kind, string Value, int Style);

    /// <summary>Trang tính mà Excel sẽ hiện khi mở tệp, và tên mọi trang.</summary>
    /// <exception cref="InvalidDataException">Tệp hỏng, quá lớn, hoặc có mật khẩu nên không phải gói zip.</exception>
    public static (string Text, string Shown, string[] Sheets) Read(Stream file, CancellationToken cancel = default)
    {
        try
        {
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            var (sheets, active, from1904) = Book(zip);
            if (sheets.Count == 0) throw new InvalidDataException("Không có trang tính.");
            var (name, id) = sheets[active];
            var rows = Rows(zip, Targets(zip).GetValueOrDefault(id) ?? throw new InvalidDataException("Thiếu trang tính."), cancel);
            var strings = Strings(zip, rows.SelectMany(row => row).Where(cell => cell.Kind == "s"), cancel);
            var formats = Formats(zip);
            var table = rows.ConvertAll(row => row.ConvertAll(cell => (cell.Column, Text: Show(cell, strings, formats, from1904), Number: IsNumber(cell))));
            return (Lay(table), name, [.. sheets.Select(sheet => sheet.Name)]);
        }
        catch (Exception ex) when (ex is XmlException or FormatException or OverflowException) { throw new InvalidDataException(ex.Message, ex); }
    }

    // ---- Đọc gói ----

    static XmlReader? Open(ZipArchive zip, string path) =>
        zip.GetEntry(path) is { } entry ? XmlReader.Create(entry.Open(), Safe) : null;

    static bool Next(XmlReader? xml, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        return xml?.Read() == true;
    }

    static bool Starts(XmlReader xml, string name) =>
        xml.NodeType == XmlNodeType.Element && xml.LocalName == name && xml.NamespaceURI is Main or StrictMain;

    static int Whole(string? text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;

    static (List<(string Name, string Id)> Sheets, int Active, bool From1904) Book(ZipArchive zip)
    {
        using var xml = Open(zip, "xl/workbook.xml") ?? throw new InvalidDataException("Không phải tệp Excel.");
        List<(string, string)> sheets = [];
        List<int> places = [];
        int place = 0, active = 0;
        bool from1904 = false;
        while (xml.Read())
        {
            if (Starts(xml, "workbookPr")) from1904 = xml.GetAttribute("date1904") is "1" or "true";
            else if (Starts(xml, "workbookView")) active = Whole(xml.GetAttribute("activeTab"));
            else if (Starts(xml, "sheet"))
            {
                // Trang ẩn không hiện trong Excel, nên cũng không hiện ở đây.
                if (xml.GetAttribute("state") is null or "visible")
                {
                    string id = "";
                    while (xml.MoveToNextAttribute())
                        if (xml.LocalName == "id" && xml.NamespaceURI.Contains("relationships", StringComparison.Ordinal)) id = xml.Value;
                    xml.MoveToElement();
                    sheets.Add((xml.GetAttribute("name") ?? "", id));
                    places.Add(place);
                }
                place++;
            }
        }
        return (sheets, Math.Max(0, places.IndexOf(active)), from1904);
    }

    static Dictionary<string, string> Targets(ZipArchive zip)
    {
        var found = new Dictionary<string, string>();
        using var xml = Open(zip, "xl/_rels/workbook.xml.rels");
        while (xml?.Read() == true)
            if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "Relationship" && xml.GetAttribute("Id") is { } id && xml.GetAttribute("Target") is { } target)
                found[id] = target.StartsWith('/') ? target[1..] : "xl/" + target;
        return found;
    }

    static List<List<Cell>> Rows(ZipArchive zip, string path, CancellationToken cancel)
    {
        using var xml = Open(zip, path) ?? throw new InvalidDataException("Thiếu trang tính.");
        List<List<Cell>> rows = [];
        while (rows.Count < MostRows && Next(xml, cancel))
        {
            if (!Starts(xml, "row") || xml.GetAttribute("hidden") is "1" or "true") continue;
            var row = new List<Cell>();
            using var inside = xml.ReadSubtree();
            int column = 0;
            while (Next(inside, cancel))
            {
                if (!Starts(inside, "c")) continue;
                // Địa chỉ ô hỏng thì coi như ô kế tiếp.
                if (inside.GetAttribute("r") is { } place && Column(place) is >= 0 and var at) column = at;
                if (column < MostColumns)
                {
                    var (kind, style) = (inside.GetAttribute("t") ?? "n", Whole(inside.GetAttribute("s")));
                    using var cell = inside.ReadSubtree();
                    // Chữ nằm thẳng trong ô có thể chia nhiều đoạn định dạng; công thức <f> thì bỏ qua, chỉ lấy kết quả.
                    string value = Collect(cell, kind == "inlineStr" ? "t" : "v", cancel);
                    if (value.Length > 0) row.Add(new Cell(column, kind, value, style));
                }
                column++;
            }
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>Ghép chữ trong mọi thẻ cùng tên. Chú âm tiếng Nhật nằm trong rPh, không phải nội dung ô.</summary>
    static string Collect(XmlReader xml, string name, CancellationToken cancel)
    {
        var text = new StringBuilder();
        var part = new char[MostText];
        bool taking = false;
        int phonetic = -1;
        while (Next(xml, cancel))
        {
            if (Starts(xml, "rPh") && !xml.IsEmptyElement && phonetic < 0) phonetic = xml.Depth;
            else if (xml.NodeType == XmlNodeType.EndElement && xml.Depth == phonetic) phonetic = -1;
            else if (Starts(xml, name)) taking = !xml.IsEmptyElement;
            else if (xml.NodeType == XmlNodeType.EndElement && xml.LocalName == name) taking = false;
            else if (taking && phonetic < 0 && xml.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace)
                // Đọc từng khúc để chữ dài không nằm trọn trong bộ nhớ.
                while (text.Length < MostText && xml.ReadValueChunk(part, 0, MostText - text.Length) is > 0 and var read) text.Append(part, 0, read);
        }
        return Cut(text.ToString(), MostText);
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
    static Dictionary<int, string> Strings(ZipArchive zip, IEnumerable<Cell> cells, CancellationToken cancel)
    {
        var wanted = cells.Select(cell => Whole(cell.Value)).ToHashSet();
        var found = new Dictionary<int, string>();
        if (wanted.Count == 0) return found;
        int last = wanted.Max(), index = 0;
        using var xml = Open(zip, "xl/sharedStrings.xml");
        while (index <= last && Next(xml, cancel))
        {
            if (!Starts(xml!, "si")) continue;
            if (wanted.Contains(index))
            {
                using var one = xml!.ReadSubtree();
                found[index] = Collect(one, "t", cancel);
            }
            index++;
        }
        return found;
    }

    // ---- Định dạng ô ----

    enum Kind { General, Number, Date, Time, Hours, Minutes, Seconds }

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

    static List<Format> Formats(ZipArchive zip)
    {
        var codes = new Dictionary<int, string>();
        List<Format> found = [];
        using var xml = Open(zip, "xl/styles.xml");
        bool cells = false;
        while (xml?.Read() == true)
        {
            if (Starts(xml, "numFmt")) codes[Whole(xml.GetAttribute("numFmtId"))] = xml.GetAttribute("formatCode") ?? "";
            else if (Starts(xml, "cellXfs")) cells = !xml.IsEmptyElement;
            else if (xml.NodeType == XmlNodeType.EndElement && xml.LocalName == "cellXfs") break;
            else if (cells && Starts(xml, "xf"))
            {
                int id = Whole(xml.GetAttribute("numFmtId"));
                found.Add(Meaning(codes.GetValueOrDefault(id) ?? BuiltIn.GetValueOrDefault(id) ?? ""));
            }
        }
        return found;
    }

    /// <summary>Đoán ý nghĩa của mã định dạng riêng. Chữ trong ngoặc kép, ngoặc vuông hoặc sau dấu gạch chéo là chữ thường.</summary>
    static Format Meaning(string code)
    {
        // [h]:mm là tổng số giờ, có thể quá 24. [mm]:ss là tổng số phút.
        if (Elapsed().Match(code) is { Success: true } total)
            return new Format(char.ToLowerInvariant(total.Value[1]) switch { 'h' => Kind.Hours, 'm' => Kind.Minutes, _ => Kind.Seconds }, Clock: code.Contains('s', StringComparison.OrdinalIgnoreCase));
        var plain = new StringBuilder();
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] is '\\' or '_' or '*') i++;
            else if (code[i] == '"' && code.IndexOf('"', i + 1) is var quote) i = quote < 0 ? code.Length : quote;
            else if (code[i] == '[' && code.IndexOf(']', i) is var bracket) i = bracket < 0 ? code.Length : bracket;
            else plain.Append(char.ToLowerInvariant(code[i]));
        }
        // Phần sau dấu chấm phẩy dành cho số âm, số 0 và chữ.
        string left = plain.ToString().Replace("general", "", StringComparison.Ordinal).Split(';')[0];
        var span = left.AsSpan();
        if (!span.ContainsAny('#', '?'))
        {
            if (span.ContainsAny('d', 'y') || span.Contains('m') && !span.ContainsAny('h', 's', '0')) return new Format(Kind.Date);
            if (span.ContainsAny('h', 's')) return new Format(Kind.Time);
        }
        // Phân số và dạng lũy thừa hiện như số thường.
        if (!span.ContainsAny('0', '#', '?') || span.ContainsAny('/', 'e')) return default;
        var parts = Digits().Match(left);
        string whole = parts.Groups[1].Value, places = parts.Groups[2].Value;
        int fixedPlaces = Math.Min(places.LastIndexOf('0') + 1, 15), most = Math.Min(places.Length, 15);
        // Mỗi dấu phẩy ở cuối là chia một nghìn.
        int thousands = whole.Length - whole.TrimEnd(',').Length + parts.Groups[3].Length;
        bool percent = left.Contains('%');
        return new Format(Kind.Number, (whole.TrimEnd(',').Contains(',') ? "#,##0" : "0") + (most > 0 ? "." + new string('0', fixedPlaces) + new string('#', most - fixedPlaces) : ""),
            (percent ? 100 : 1) * Math.Pow(0.001, thousands), percent);
    }

    [GeneratedRegex(@"\[(h+|m+|s+)\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Elapsed();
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

    static bool IsNumber(Cell cell) => cell.Kind is "n" or "";

    static string Show(Cell cell, Dictionary<int, string> strings, List<Format> formats, bool from1904)
    {
        switch (cell.Kind)
        {
            case "s": return strings.GetValueOrDefault(Whole(cell.Value), "");
            case "b": return cell.Value == "1" ? "TRUE" : "FALSE";
            case "n" or "": break;
            default: return cell.Value;
        }
        if (!double.TryParse(cell.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return cell.Value;
        var format = cell.Style >= 0 && cell.Style < formats.Count ? formats[cell.Style] : default;
        if (format.Kind == Kind.Number) return (number * format.Scale).ToString(format.Pattern, Vietnamese.Culture) + (format.Percent ? "%" : "");
        if (format.Kind is Kind.Hours or Kind.Minutes or Kind.Seconds && Math.Abs(number) < 2_900_000)
        {
            long seconds = (long)Math.Round(Math.Abs(number) * 86400), minutes = format.Clock ? seconds / 60 : (long)Math.Round(Math.Abs(number) * 1440);
            string Two(long part) => (part % 60).ToString("00", CultureInfo.InvariantCulture);
            return (number < 0 ? "-" : "") + (format.Kind == Kind.Seconds ? seconds.ToString(CultureInfo.InvariantCulture)
                : (format.Kind == Kind.Minutes ? minutes.ToString(CultureInfo.InvariantCulture) : minutes / 60 + ":" + Two(minutes)) + (format.Clock ? ":" + Two(seconds) : ""));
        }
        if (format.Kind is Kind.Date or Kind.Time && number is >= 0 and < 2_900_000)
        {
            var when = DateTime.FromOADate(number + (from1904 ? 1462 : 0));
            bool clock = Math.Abs(number - Math.Round(number)) > 1e-6;
            return format.Kind == Kind.Time ? when.ToString(when.Second == 0 ? "HH:mm" : "HH:mm:ss", CultureInfo.InvariantCulture)
                : when.ToString(clock ? "dd/MM/yyyy HH:mm" : "dd/MM/yyyy", CultureInfo.InvariantCulture);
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
