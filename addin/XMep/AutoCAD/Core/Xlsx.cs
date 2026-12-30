using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace XEnterprise.Mep.AutoCAD.Core
{
    public class XlsxSheet
    {
        public string Name = "";
        public List<object[]> Rows = new List<object[]>();
        /// <summary>Số dòng đầu in đậm (tiêu đề).</summary>
        public int HeaderRows = 1;
    }

    /// <summary>Ghi file .xlsx tối giản (không cần Excel, không cần thư viện ngoài).</summary>
    public static class Xlsx
    {
        const string NsMain = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string NsRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string NsPkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";

        public static void Write(string path, IList<XlsxSheet> sheets)
        {
            var destination = Path.GetFullPath(path);
            var temporary = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());
            // Chỉ dọn tệp do lần xuất này tạo. Đóng ZIP trước khi công bố cùng thư mục.
            var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (stream)
                    WriteWorkbook(stream, sheets);
                File.Move(temporary, destination);
            }
            catch
            {
                File.Delete(temporary);
                throw;
            }
        }

        static void WriteWorkbook(Stream fs, IList<XlsxSheet> sheets)
        {
            var names = UniqueNames(sheets.Select(s => s.Name).ToList());
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: true))
            {
                var ct = new StringBuilder();
                ct.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
                ct.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
                ct.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
                ct.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
                ct.Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
                ct.Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
                for (int i = 0; i < sheets.Count; i++)
                    ct.Append("<Override PartName=\"/xl/worksheets/sheet" + (i + 1) + ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
                ct.Append("</Types>");
                Put(zip, "[Content_Types].xml", ct.ToString());

                Put(zip, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"" + NsPkgRel + "\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");

                var wb = new StringBuilder();
                wb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
                wb.Append("<workbook xmlns=\"" + NsMain + "\" xmlns:r=\"" + NsRel + "\"><sheets>");
                for (int i = 0; i < sheets.Count; i++)
                    wb.Append("<sheet name=\"" + Esc(names[i]) + "\" sheetId=\"" + (i + 1) + "\" r:id=\"rId" + (i + 1) + "\"/>");
                wb.Append("</sheets></workbook>");
                Put(zip, "xl/workbook.xml", wb.ToString());

                var rels = new StringBuilder();
                rels.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"" + NsPkgRel + "\">");
                for (int i = 0; i < sheets.Count; i++)
                    rels.Append("<Relationship Id=\"rId" + (i + 1) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet" + (i + 1) + ".xml\"/>");
                rels.Append("<Relationship Id=\"rId" + (sheets.Count + 1) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
                rels.Append("</Relationships>");
                Put(zip, "xl/_rels/workbook.xml.rels", rels.ToString());

                Put(zip, "xl/styles.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><styleSheet xmlns=\"" + NsMain + "\">" +
                    "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
                    "<fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFDDEBF7\"/><bgColor indexed=\"64\"/></patternFill></fill></fills>" +
                    "<borders count=\"2\"><border><left/><right/><top/><bottom/><diagonal/></border><border><left style=\"thin\"><color auto=\"1\"/></left><right style=\"thin\"><color auto=\"1\"/></right><top style=\"thin\"><color auto=\"1\"/></top><bottom style=\"thin\"><color auto=\"1\"/></bottom><diagonal/></border></borders>" +
                    "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
                    "<cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyBorder=\"1\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\"/></cellXfs>" +
                    "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>");

                for (int i = 0; i < sheets.Count; i++)
                    Put(zip, "xl/worksheets/sheet" + (i + 1) + ".xml", SheetXml(sheets[i]));
            }
        }

        static string SheetXml(XlsxSheet s)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"" + NsMain + "\">");
            int ncol = s.Rows.Count == 0 ? 0 : s.Rows.Max(r => r == null ? 0 : r.Length);
            if (ncol > 0)
            {
                sb.Append("<cols>");
                for (int c = 0; c < ncol; c++)
                {
                    int len = 8;
                    foreach (var r in s.Rows.Skip(1).Take(500))
                        if (r != null && c < r.Length && r[c] != null) len = Math.Max(len, (Convert.ToString(r[c], CultureInfo.InvariantCulture) ?? "").Length + 2);
                    sb.Append("<col min=\"" + (c + 1) + "\" max=\"" + (c + 1) + "\" width=\"" + Math.Min(len, 60) + "\" customWidth=\"1\"/>");
                }
                sb.Append("</cols>");
            }
            sb.Append("<sheetData>");
            for (int i = 0; i < s.Rows.Count; i++)
            {
                var row = s.Rows[i];
                sb.Append("<row r=\"" + (i + 1) + "\">");
                if (row != null)
                {
                    int style = i < s.HeaderRows ? 2 : 1;
                    for (int c = 0; c < row.Length; c++)
                    {
                        var v = row[c];
                        var refc = Col(c) + (i + 1);
                        if (v == null) { sb.Append("<c r=\"" + refc + "\" s=\"" + style + "\"/>"); continue; }
                        if (v is double || v is int || v is long || v is float || v is decimal)
                        {
                            var d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                            sb.Append("<c r=\"" + refc + "\" s=\"" + style + "\"><v>" + d.ToString("R", CultureInfo.InvariantCulture) + "</v></c>");
                        }
                        else
                            sb.Append("<c r=\"" + refc + "\" s=\"" + style + "\" t=\"inlineStr\"><is><t xml:space=\"preserve\">" + Esc(Convert.ToString(v, CultureInfo.InvariantCulture) ?? "") + "</t></is></c>");
                    }
                }
                sb.Append("</row>");
            }
            sb.Append("</sheetData></worksheet>");
            return sb.ToString();
        }

        static void Put(ZipArchive zip, string name, string content)
        {
            var e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(content);
        }

        public static string Col(int i)
        {
            var s = "";
            i++;
            while (i > 0) { int m = (i - 1) % 26; s = (char)('A' + m) + s; i = (i - 1) / 26; }
            return s;
        }

        static string Esc(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s)
            {
                if (ch < 0x20 && ch != '\t' && ch != '\n' && ch != '\r') continue;
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }

        static List<string> UniqueNames(List<string> raw)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var res = new List<string>();
            foreach (var r in raw)
            {
                var n = string.IsNullOrWhiteSpace(r) ? "Sheet" : r;
                foreach (var ch in new[] { '\\', '/', '?', '*', '[', ']', ':' }) n = n.Replace(ch, '_');
                n = n.Trim('\'');
                if (n.Length > 31) n = n.Substring(0, 31);
                var b = n; int k = 2;
                while (used.Contains(n)) { var suf = "(" + k++ + ")"; n = (b.Length + suf.Length > 31 ? b.Substring(0, 31 - suf.Length) : b) + suf; }
                used.Add(n); res.Add(n);
            }
            return res;
        }
    }
}
