using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>Xuất kết quả thống kê: dòng lệnh, bảng AutoCAD (Table), file Excel.</summary>
    public static class Report
    {
        /// <summary>Định dạng số: tối đa 3 chữ số thập phân, dấu chấm.</summary>
        public static string Fmt(object v)
        {
            if (v == null) return "";
            if (v is double d) return d.ToString("0.###", CultureInfo.InvariantCulture);
            if (v is float f) return ((double)f).ToString("0.###", CultureInfo.InvariantCulture);
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// In bảng ra dòng lệnh rồi hỏi: [Bang/Excel/CaHai/Khong].
        /// rows: mỗi dòng là object[] (số để dạng double/int để Excel hiểu là số).
        /// fileTag: tên ngắn cho file Excel (VD "ThongKeBlock").
        /// </summary>
        public static void Show(string title, string[] headers, IList<object[]> rows, string fileTag) => Show(title, headers, rows, fileTag, null);

        /// <summary>
        /// Như trên, kèm rowObjects[i] = các đối tượng của dòng i (cùng số dòng với rows; dòng TỔNG để null/rỗng).
        /// Bảng đặt vào bản vẽ sẽ nhớ liên kết này -> lệnh XE_ZOOMBANG bấm vào ô là chọn + zoom tới đúng đối tượng.
        /// </summary>
        public static void Show(string title, string[] headers, IList<object[]> rows, string fileTag, IList<ObjectId[]> rowObjects)
        {
            Cad.Msg("=== " + title + " ===");
            Cad.Msg(string.Join(" | ", headers));
            int shown = 0;
            foreach (var r in rows)
            {
                if (shown++ >= 200) { Cad.Msg("... (" + rows.Count + " dòng, xem đủ trong bảng/Excel)"); break; }
                Cad.Msg(string.Join(" | ", r.Select(Fmt)));
            }
            if (rows.Count == 0) return;

            var choice = Ask.Keyword("Xuất kết quả", "Bang", "Bang", "Excel", "CaHai", "Khong");
            if (choice == "Bang" || choice == "CaHai")
            {
                var p = Ask.Point("Điểm đặt bảng (góc trên trái)");
                Cad.Tx((tr, db, space) =>
                {
                    var tb = AddTable(tr, db, space, p, title, headers, rows);
                    if (rowObjects != null) SaveRowObjects(tr, tb, rowObjects);
                });
            }
            if (choice == "Excel" || choice == "CaHai")
            {
                var path = Cad.OutputPath(fileTag, ".xlsx");
                var sheet = new XlsxSheet { Name = fileTag, HeaderRows = 2 };
                sheet.Rows.Add(new object[] { title });
                sheet.Rows.Add(headers.Cast<object>().ToArray());
                foreach (var r in rows) sheet.Rows.Add(r);
                Xlsx.Write(path, new List<XlsxSheet> { sheet });
                Cad.Msg("Đã xuất Excel: " + path);
                if (!Env.IsConsole)
                {
                    try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
                }
            }
        }

        /// <summary>Tạo bảng AutoCAD (Table) tại pos (WCS, góc trên trái). Dòng 0 = tiêu đề, dòng 1 = đầu cột.</summary>
        public static Table AddTable(Transaction tr, Database db, BlockTableRecord space, Point3d pos, string title, string[] headers, IList<object[]> rows)
        {
            double h = Settings.TextHeight;
            var styleId = Draw.EnsureTextStyle(tr, db);
            var layer = Layers.Bang.Ensure(tr, db);
            int nCols = Math.Max(1, headers.Length);
            int nRows = rows.Count + 2;

            var tb = new Table();
            tb.SetDatabaseDefaults(db);
            tb.TableStyle = db.Tablestyle;
            tb.Position = pos;
            tb.Layer = layer;
            tb.SetSize(nRows, nCols);

            var widths = new double[nCols];
            for (int c = 0; c < nCols; c++) widths[c] = Math.Max(4, (c < headers.Length ? headers[c].Length : 4));
            foreach (var r in rows)
                for (int c = 0; c < nCols && c < r.Length; c++)
                    widths[c] = Math.Max(widths[c], Fmt(r[c]).Length);

            for (int c = 0; c < nCols; c++) tb.Columns[c].Width = widths[c] * h * 0.8 + h * 2;
            for (int r = 0; r < nRows; r++) tb.Rows[r].Height = h * 2.0;

            try { tb.MergeCells(CellRange.Create(tb, 0, 0, 0, nCols - 1)); } catch { /* kiểu bảng đã tự gộp dòng tiêu đề */ }

            SetCell(tb, 0, 0, title, h * 1.2, styleId);
            for (int c = 0; c < nCols; c++) SetCell(tb, 1, c, c < headers.Length ? headers[c] : "", h, styleId);
            for (int r = 0; r < rows.Count; r++)
                for (int c = 0; c < nCols; c++)
                    SetCell(tb, r + 2, c, c < rows[r].Length ? Fmt(rows[r][c]) : "", h, styleId);

            tb.GenerateLayout();
            Draw.Add(tr, space, tb);
            return tb;
        }

        /// <summary>Khoá Xrecord (trong từ điển mở rộng của Table) lưu liên kết dòng bảng -> đối tượng.</summary>
        public const string RowLinkKey = "XMEP_ROWS";

        /// <summary>
        /// Lưu liên kết: dòng dữ liệu i (dòng bảng i+2) -> danh sách đối tượng. Dùng con trỏ mềm (330) nên
        /// tự đúng sau khi lưu/mở lại bản vẽ. Dòng không có đối tượng thì bỏ qua.
        /// </summary>
        public static void SaveRowObjects(Transaction tr, Table tb, IList<ObjectId[]> rowObjects)
        {
            var vals = new List<TypedValue>();
            for (int i = 0; i < rowObjects.Count; i++)
            {
                var ids = rowObjects[i];
                if (ids == null || ids.Length == 0) continue;
                vals.Add(new TypedValue((int)DxfCode.Int32, i + 2));
                foreach (var id in ids)
                    if (!id.IsNull && !id.IsErased) vals.Add(new TypedValue((int)DxfCode.SoftPointerId, id));
            }
            if (vals.Count == 0) return;
            if (tb.ExtensionDictionary.IsNull) tb.CreateExtensionDictionary();
            var dict = (DBDictionary)tr.GetObject(tb.ExtensionDictionary, OpenMode.ForWrite);
            var xr = new Xrecord { Data = new ResultBuffer(vals.ToArray()) };
            dict.SetAt(RowLinkKey, xr);
            tr.AddNewlyCreatedDBObject(xr, true);
        }

        /// <summary>Đọc liên kết dòng -> đối tượng của 1 bảng (dòng bảng -> các ObjectId còn tồn tại). Bảng không có liên kết -> rỗng.</summary>
        public static Dictionary<int, List<ObjectId>> ReadRowObjects(Transaction tr, Table tb)
        {
            var res = new Dictionary<int, List<ObjectId>>();
            if (tb.ExtensionDictionary.IsNull) return res;
            var dict = (DBDictionary)tr.GetObject(tb.ExtensionDictionary, OpenMode.ForRead);
            if (!dict.Contains(RowLinkKey)) return res;
            var xr = tr.GetObject(dict.GetAt(RowLinkKey), OpenMode.ForRead) as Xrecord;
            if (xr == null || xr.Data == null) return res;
            List<ObjectId> cur = null;
            foreach (TypedValue tv in xr.Data)
            {
                if (tv.TypeCode == (int)DxfCode.Int32) { cur = new List<ObjectId>(); res[Convert.ToInt32(tv.Value)] = cur; }
                else if (tv.TypeCode == (int)DxfCode.SoftPointerId && cur != null)
                {
                    var id = (ObjectId)tv.Value;
                    if (!id.IsNull && !id.IsErased) cur.Add(id);
                }
            }
            return res;
        }

        static void SetCell(Table tb, int r, int c, string text, double h, ObjectId styleId)
        {
            var cell = tb.Cells[r, c];
            cell.TextStyleId = styleId;
            cell.TextHeight = h;
            cell.Alignment = CellAlignment.MiddleCenter;
            cell.TextString = text ?? "";
        }
    }
}
