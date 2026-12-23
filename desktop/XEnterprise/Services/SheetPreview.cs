using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace XEnterprise.Services;

/// <summary>Mấy chục dòng đầu của tệp Excel. Đọc thẳng gói zip nên không cần cài Excel và không khoá tệp.</summary>
public static class SheetPreview
{
    public const int MostRows = 60, MostColumns = 12, MostWidth = 28;
    const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string StrictMain = "http://purl.oclc.org/ooxml/spreadsheetml/main";

    // Tệp lạ: không tải gì từ ngoài, không bung thực thể, và dừng khi XML dài bất thường.
    static readonly XmlReaderSettings Safe = new()
    {
        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true,
        MaxCharactersInDocument = 200_000_000, CloseInput = true,
    };

    sealed record Cell(int Column, string Kind, string Value, int Style);

    /// <summary>Trang tính mà Excel sẽ hiện khi mở tệp, và tên mọi trang.</summary>
    /// <exception cref="InvalidDataException">Tệp hỏng, hoặc có mật khẩu nên không phải gói zip.</exception>
    public static (string Text, string Shown, string[] Sheets) Read(Stream file)
    {
        try
        {
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            var (sheets, active, from1904) = Book(zip);
            if (sheets.Count == 0) throw new InvalidDataException("Không có trang tính.");
            var (name, id) = sheets[active];
            var rows = Rows(zip, Targets(zip).GetValueOrDefault(id) ?? throw new InvalidDataException("Thiếu trang tính."));
            var strings = Strings(zip, rows.SelectMany(row => row).Where(cell => cell.Kind == "s"));
            var formats = Formats(zip);
            var table = rows.ConvertAll(row => row.ConvertAll(cell => (cell.Column, Text: Show(cell, strings, formats, from1904), Number: IsNumber(cell))));
            return (Lay(table), name, [.. sheets.Select(sheet => sheet.Name)]);
        }
        catch (Exception ex) when (ex is XmlException or FormatException or OverflowException) { throw new InvalidDataException(ex.Message, ex); }
    }

    // ---- Đọc gói ----

    static XmlReader? Open(ZipArchive zip, string path) =>
        zip.GetEntry(path) is { } entry ? XmlReader.Create(entry.Open(), Safe) : null;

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

    static List<List<Cell>> Rows(ZipArchive zip, string path)
    {
        using var xml = Open(zip, path) ?? throw new InvalidDataException("Thiếu trang tính.");
        List<List<Cell>> rows = [];
        while (rows.Count < MostRows && xml.Read())
        {
            if (!Starts(xml, "row") || xml.GetAttribute("hidden") is "1" or "true") continue;
            var row = new List<Cell>();
            using var inside = xml.ReadSubtree();
            int column = 0;
            while (inside.Read())
            {
                if (!Starts(inside, "c")) continue;
                if (inside.GetAttribute("r") is { } place) column = Column(place);
                if (column < MostColumns)
                {
                    var (kind, style) = (inside.GetAttribute("t") ?? "n", Whole(inside.GetAttribute("s")));
                    using var cell = inside.ReadSubtree();
                    // Chữ nằm thẳng trong ô có thể chia nhiều đoạn định dạng; công thức <f> thì bỏ qua, chỉ lấy kết quả.
                    string value = Collect(cell, kind == "inlineStr" ? "t" : "v");
                    if (value.Length > 0) row.Add(new Cell(column, kind, value, style));
                }
                column++;
            }
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>Ghép chữ trong mọi thẻ cùng tên. Chú âm tiếng Nhật nằm trong rPh, không phải nội dung ô.</summary>
    static string Collect(XmlReader xml, string name)
    {
        var text = new StringBuilder();
        bool taking = false;
        int phonetic = -1;
        while (xml.Read())
        {
            if (Starts(xml, "rPh") && !xml.IsEmptyElement && phonetic < 0) phonetic = xml.Depth;
            else if (xml.NodeType == XmlNodeType.EndElement && xml.Depth == phonetic) phonetic = -1;
            else if (Starts(xml, name)) taking = !xml.IsEmptyElement;
            else if (xml.NodeType == XmlNodeType.EndElement && xml.LocalName == name) taking = false;
            else if (taking && phonetic < 0 && xml.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace)
                text.Append(xml.Value);
        }
        return text.ToString();
    }

    internal static int Column(string place)
    {
        int column = 0;
        foreach (char letter in place.TakeWhile(char.IsAsciiLetter)) column = checked(column * 26 + (letter & 31));
        return column - 1;
    }

    /// <summary>Kho chữ dùng chung có thể rất lớn, nên chỉ đọc tới chữ cuối cùng cần tới.</summary>
    static Dictionary<int, string> Strings(ZipArchive zip, IEnumerable<Cell> cells)
    {
        var wanted = cells.Select(cell => Whole(cell.Value)).ToHashSet();
        var found = new Dictionary<int, string>();
        if (wanted.Count == 0) return found;
        int last = wanted.Max(), index = 0;
        using var xml = Open(zip, "xl/sharedStrings.xml");
        while (index <= last && xml?.Read() == true)
        {
            if (!Starts(xml, "si")) continue;
            if (wanted.Contains(index))
            {
                using var one = xml.ReadSubtree();
                found[index] = Collect(one, "t");
            }
            index++;
        }
        return found;
    }

    // ---- Định dạng ô ----

    enum Format { Plain, Date, Time, Elapsed, Percent }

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
                found.Add(id switch
                {
                    9 or 10 => Format.Percent,
                    (>= 14 and <= 17) or 22 => Format.Date,
                    (>= 18 and <= 21) or 45 or 47 => Format.Time,
                    46 => Format.Elapsed,
                    _ => codes.TryGetValue(id, out string? code) ? Meaning(code) : Format.Plain,
                });
            }
        }
        return found;
    }

    /// <summary>Đoán ý nghĩa của mã định dạng riêng. Chữ trong ngoặc kép, ngoặc vuông hoặc sau dấu gạch chéo là chữ thường.</summary>
    static Format Meaning(string code)
    {
        // [h]:mm là tổng số giờ, có thể quá 24.
        if (code.Contains("[h", StringComparison.OrdinalIgnoreCase)) return Format.Elapsed;
        var plain = new StringBuilder();
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] is '\\' or '_' or '*') i++;
            else if (code[i] == '"' && code.IndexOf('"', i + 1) is var quote) i = quote < 0 ? code.Length : quote;
            else if (code[i] == '[' && code.IndexOf(']', i) is var bracket) i = bracket < 0 ? code.Length : bracket;
            else plain.Append(char.ToLowerInvariant(code[i]));
        }
        string left = plain.ToString().Replace("general", "", StringComparison.Ordinal);
        return left.Contains('%') ? Format.Percent : left.AsSpan().ContainsAny('d', 'y') ? Format.Date
            : left.AsSpan().ContainsAny('h', 's') ? Format.Time : Format.Plain;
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
        var format = cell.Style >= 0 && cell.Style < formats.Count ? formats[cell.Style] : Format.Plain;
        if (format == Format.Percent) return (number * 100).ToString("#,##0.##", Vietnamese.Culture) + "%";
        if (format == Format.Elapsed)
        {
            long minutes = (long)Math.Round(Math.Abs(number) * 1440);
            return (number < 0 ? "-" : "") + minutes / 60 + ":" + (minutes % 60).ToString("00", CultureInfo.InvariantCulture);
        }
        if (format is Format.Date or Format.Time && number is >= 0 and < 2_900_000)
        {
            var when = DateTime.FromOADate(number + (from1904 ? 1462 : 0));
            bool clock = Math.Abs(number - Math.Round(number)) > 1e-6;
            return format == Format.Time ? when.ToString(when.Second == 0 ? "HH:mm" : "HH:mm:ss", CultureInfo.InvariantCulture)
                : when.ToString(clock ? "dd/MM/yyyy HH:mm" : "dd/MM/yyyy", CultureInfo.InvariantCulture);
        }
        return number.ToString(Math.Abs(number) is >= 1e15 or (> 0 and < 0.001) ? "0.###E+0" : "#,##0.###", Vietnamese.Culture);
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
                string shown = !last && text.Length > MostWidth ? text[..(MostWidth - 1)] + "…" : text.Length > 120 ? text[..119] + "…" : text;
                if (number) start += Math.Max(0, widths[column] - shown.Length);
                line.Append(' ', Math.Max(line.Length > 0 ? 1 : 0, start - line.Length)).Append(shown);
            }
            lines.Append(line).Append('\n');
        }
        return lines.ToString().TrimEnd('\n');
    }
}
