using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using XEnterprise.Mep.AutoCAD.Core;

namespace XEnterprise.Mep.AutoCAD.Modules
{
    /// <summary>
    /// Lệnh dùng chung cho mọi hệ (panel X-MEP): thống kê (block, chiều dài, diện tích, xuất chữ),
    /// xử lý chữ (đánh số, cộng số, thay chữ) và tiện ích layer.
    /// </summary>
    public static class Chung
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Gõ ký tự này ở câu hỏi chuỗi để lấy chuỗi rỗng (Enter = giữ giá trị cũ).</summary>
        const string BlankMark = "~";

        /// <summary>Giới hạn số của XE_DANHSO (±).</summary>
        const int SoMax = 999999999;

        // ================================================================== THỐNG KÊ (100-199)

        [CommandMethod("XE_DEMBLOCK", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 130, "BocKL", "Thống kê block theo tên",
            Help = "Chọn các block (Enter = cả bản vẽ), rồi chọn TheoTen, TheoLayer (tách theo tên + layer) hoặc TheoThuocTinh "
                 + "(tách theo tên + giá trị thuộc tính: nhập các TAG cần xét cách nhau dấu phẩy, Enter = mọi thuộc tính). "
                 + "Block động gộp theo tên gốc, MINSERT tính đủ hàng × cột, mảng ARRAY liên kết (block vô danh) được tách đếm từng block bên trong, xref bỏ qua. "
                 + "Kết quả ra bảng AutoCAD hoặc Excel.")]
        public static void DemBlock() => Cad.Run("XE_DEMBLOCK", () =>
        {
            var ids = Ask.SelectOrAll("Chọn block cần thống kê", Ask.TypeFilter("INSERT"));
            if (ids.Length == 0) { Cad.Msg("Không có block nào."); return; }
            // từ khoá cũ giữ nguyên thứ tự + mặc định; TheoThuocTinh thêm ở cuối
            string kieu = Kw("Thống kê", "chung.dem.kieu", "TheoTen", "TheoTen", "TheoLayer", "TheoThuocTinh");
            bool byLayer = kieu == "TheoLayer", byAttr = kieu == "TheoThuocTinh";
            string[] tags = null; // null = mọi thuộc tính
            if (byAttr)
            {
                var s = Ask.Text("TAG thuộc tính cần xét, cách nhau dấu phẩy (Enter = mọi thuộc tính)", "");
                var list0 = s.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                             .Select(x => x.Trim().ToUpperInvariant()).Where(x => x.Length > 0).Distinct().ToArray();
                tags = list0.Length > 0 ? list0 : null;
                Cad.Msg(tags == null ? "Xét mọi thuộc tính." : "Xét thuộc tính: " + string.Join(", ", tags) + ".");
            }
            Func<Transaction, BlockReference, string> attrKey = null;
            if (byAttr) attrKey = (t, b) => AttrKey(t, b, tags);

            var groups = new Dictionary<string, Acc>(StringComparer.OrdinalIgnoreCase);
            var cache = new Dictionary<ObjectId, List<SubCount>>();
            int xref = 0, split = 0;
            using (var tr = Cad.Db.TransactionManager.StartTransaction())
            {
                foreach (var id in ids)
                {
                    var br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null || br is Table) continue;
                    var btr = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                    if (btr.IsFromExternalReference || btr.IsFromOverlayReference) { xref++; continue; }
                    int n = InsertFactor(br);
                    if (IsAnonContainer(br, btr))
                    {
                        // mảng ARRAY liên kết / block vô danh: đếm các block bên trong (layer 0 ăn theo layer của mảng)
                        var subs = ExpandAnon(tr, btr.ObjectId, cache, 1, attrKey);
                        if (subs.Count > 0)
                        {
                            split++;
                            foreach (var s in subs) AddBlockCount(groups, s.Name, s.Layer ?? br.Layer, s.Attr, s.Count * n, byLayer);
                            continue;
                        }
                        // không chứa block nào (VD mảng đường nét) -> giữ như 1 block thường
                    }
                    AddBlockCount(groups, Blocks.EffectiveName(tr, br), br.Layer, attrKey == null ? null : attrKey(tr, br), n, byLayer);
                }
                tr.Commit();
            }
            if (split > 0) Cad.Msg("Đã tách " + split + " mảng ARRAY / block vô danh để đếm từng block bên trong.");
            if (xref > 0) Cad.Msg("Bỏ qua " + xref + " xref.");
            if (groups.Count == 0) { Cad.Msg("Không có block nào để thống kê."); return; }

            var list = groups.Values.OrderBy(g => g.Name, Natural.Instance).ThenBy(g => byAttr ? g.Attr : g.Layer, Natural.Instance).ToList();
            var rows = new List<object[]>();
            int stt = 0, total = 0;
            if (byAttr)
            {
                // TAG chỉ định: mỗi TAG 1 cột; mọi thuộc tính: 1 cột "TAG=giá trị; ..."
                int nv = tags == null ? 1 : tags.Length;
                foreach (var g in list)
                {
                    stt++;
                    total += g.Count;
                    var r = new object[nv + 3];
                    r[0] = stt;
                    r[1] = g.Name;
                    var vals = tags == null ? new[] { g.Attr ?? "" } : (g.Attr ?? "").Split(AttrSep);
                    for (int i = 0; i < nv; i++) r[2 + i] = i < vals.Length ? vals[i] : "";
                    r[nv + 2] = g.Count;
                    rows.Add(r);
                }
                var tot = new object[nv + 3];
                tot[0] = ""; tot[1] = "TỔNG";
                for (int i = 0; i < nv; i++) tot[2 + i] = "";
                tot[nv + 2] = total;
                rows.Add(tot);
                var hs = new List<string> { "STT", "Tên block" };
                if (tags == null) hs.Add("Thuộc tính"); else hs.AddRange(tags);
                hs.Add("Số lượng");
                Report.Show("THỐNG KÊ BLOCK THEO THUỘC TÍNH", hs.ToArray(), rows, "ThongKeBlock");
                return;
            }
            foreach (var g in list)
            {
                stt++;
                total += g.Count;
                rows.Add(byLayer ? new object[] { stt, g.Name, g.Layer, g.Count } : new object[] { stt, g.Name, g.Count });
            }
            rows.Add(byLayer ? new object[] { "", "TỔNG", "", total } : new object[] { "", "TỔNG", total });
            var headers = byLayer ? new[] { "STT", "Tên block", "Layer", "Số lượng" } : new[] { "STT", "Tên block", "Số lượng" };
            Report.Show("THỐNG KÊ BLOCK", headers, rows, "ThongKeBlock");
        });

        [CommandMethod("XE_TONGDAI", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 210, "DoDai", "Tổng chiều dài theo layer",
            Help = "Chọn Line, Polyline, Arc, Circle, Spline, Ellipse (Enter = cả bản vẽ); cộng chiều dài thật (kể cả đoạn cong) theo từng layer, "
                 + "đổi ra mét theo đơn vị bản vẽ đặt ở XE_CAIDAT. Kết quả ra bảng AutoCAD hoặc Excel.")]
        public static void TongDai() => Cad.Run("XE_TONGDAI", () =>
        {
            var ids = Ask.SelectOrAll("Chọn đường cần tính chiều dài", Ask.TypeFilter("LINE,LWPOLYLINE,POLYLINE,ARC,CIRCLE,SPLINE,ELLIPSE"));
            if (ids.Length == 0) { Cad.Msg("Không có đường nào."); return; }

            var groups = new Dictionary<string, Acc>(StringComparer.OrdinalIgnoreCase);
            int bad = 0;
            using (var tr = Cad.Db.TransactionManager.StartTransaction())
            {
                foreach (var id in ids)
                {
                    var c = tr.GetObject(id, OpenMode.ForRead) as Curve;
                    double len;
                    if (c == null || !TryLength(c, out len)) { bad++; continue; }
                    Acc a;
                    if (!groups.TryGetValue(c.Layer, out a)) groups[c.Layer] = a = new Acc { Layer = c.Layer };
                    a.Count++;
                    a.Sum += len;
                }
                tr.Commit();
            }
            if (bad > 0) Cad.Msg("Bỏ qua " + bad + " đối tượng không tính được chiều dài (lưới 3D...).");
            if (groups.Count == 0) { Cad.Msg("Không có đường nào để tính."); return; }

            var rows = new List<object[]>();
            int stt = 0, totalN = 0;
            double totalLen = 0;
            foreach (var g in groups.Values.OrderBy(x => x.Layer, Natural.Instance))
            {
                stt++;
                totalN += g.Count;
                totalLen += g.Sum;
                rows.Add(new object[] { stt, g.Layer, g.Count, Math.Round(Settings.ToMeter(g.Sum), 3) });
            }
            rows.Add(new object[] { "", "TỔNG", totalN, Math.Round(Settings.ToMeter(totalLen), 3) });
            Report.Show("TỔNG CHIỀU DÀI THEO LAYER", new[] { "STT", "Layer", "Số đối tượng", "Chiều dài (m)" }, rows, "ChieuDai");
        });

        [CommandMethod("XE_TONGDT", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 220, "DoDai", "Tổng diện tích theo layer",
            Help = "Chọn polyline kín, circle, hatch, region, ellipse/spline kín (Enter = cả bản vẽ); cộng diện tích theo layer, đổi ra m² theo đơn vị bản vẽ. "
                 + "Đường hở bị bỏ qua và báo số lượng. Hatch liên kết được chọn cùng đường bao thì chỉ tính hatch (đã trừ lỗ), "
                 + "hatch không liên kết thì đường bao vẫn bị cộng riêng - nên chọn theo layer.")]
        public static void TongDienTich() => Cad.Run("XE_TONGDT", () =>
        {
            var ids = Ask.SelectOrAll("Chọn vùng cần tính diện tích", Ask.TypeFilter("LWPOLYLINE,POLYLINE,CIRCLE,HATCH,REGION,ELLIPSE,SPLINE"));
            if (ids.Length == 0) { Cad.Msg("Không có đối tượng nào."); return; }

            var groups = new Dictionary<string, Acc>(StringComparer.OrdinalIgnoreCase);
            int open = 0, bad = 0, bnd = 0;
            using (var tr = Cad.Db.TransactionManager.StartTransaction())
            {
                // đường bao (kể cả biên đảo) của hatch liên kết có trong vùng chọn: diện tích đã nằm trong hatch -> không cộng lại
                var boundary = new HashSet<ObjectId>();
                foreach (var id in ids)
                {
                    var h = tr.GetObject(id, OpenMode.ForRead) as Hatch;
                    if (h != null) boundary.UnionWith(DuongBaoHatch(h));
                }
                foreach (var id in ids)
                {
                    if (boundary.Contains(id)) { bnd++; continue; }
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null) continue;
                    double area;
                    int st = TryArea(e, out area);
                    if (st == 1) { open++; continue; }
                    if (st == 2) { bad++; continue; }
                    Acc a;
                    if (!groups.TryGetValue(e.Layer, out a)) groups[e.Layer] = a = new Acc { Layer = e.Layer };
                    a.Count++;
                    a.Sum += area;
                }
                tr.Commit();
            }
            if (bnd > 0) Cad.Msg("Không cộng " + bnd + " đường bao của hatch liên kết (diện tích đã tính qua hatch, có trừ lỗ).");
            if (open > 0) Cad.Msg("Bỏ qua " + open + " đối tượng hở (polyline/ellipse/spline không kín).");
            if (bad > 0) Cad.Msg("Bỏ qua " + bad + " đối tượng không tính được diện tích.");
            if (groups.Count == 0) { Cad.Msg("Không có vùng kín nào để tính."); return; }

            double k = Settings.ToMeter(1.0);
            var rows = new List<object[]>();
            int stt = 0, totalN = 0;
            double totalA = 0;
            foreach (var g in groups.Values.OrderBy(x => x.Layer, Natural.Instance))
            {
                stt++;
                totalN += g.Count;
                totalA += g.Sum;
                rows.Add(new object[] { stt, g.Layer, g.Count, Math.Round(g.Sum * k * k, 3) });
            }
            rows.Add(new object[] { "", "TỔNG", totalN, Math.Round(totalA * k * k, 3) });
            Report.Show("TỔNG DIỆN TÍCH THEO LAYER", new[] { "STT", "Layer", "Số đối tượng", "Diện tích (m²)" }, rows, "DienTich");
        });

        [CommandMethod("XE_XUATTEXT", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 510, "Chu", "Xuất chữ ra Excel",
            Help = "Chọn Text/MText (Enter = cả bản vẽ), tuỳ chọn lấy thêm thuộc tính block; xuất Excel gồm STT, nội dung (MText đã bỏ mã định dạng), layer, X, Y (WCS) và loại. "
                 + "Sắp xếp từ trên xuống, trái sang phải; file lưu cạnh bản vẽ (bản vẽ chưa lưu thì vào Documents\\X-MEP).")]
        public static void XuatText() => Cad.Run("XE_XUATTEXT", () =>
        {
            bool att = Kw("Lấy cả thuộc tính block", "chung.xt.att", "Khong", "Co", "Khong") == "Co";
            var ids = Ask.SelectOrAll("Chọn chữ cần xuất", Ask.TypeFilter(att ? "TEXT,MTEXT,INSERT" : "TEXT,MTEXT"));
            if (ids.Length == 0) { Cad.Msg("Không có chữ nào."); return; }

            var items = ReadTexts(ids, att);
            if (items.Count == 0) { Cad.Msg("Không có chữ nào (bỏ qua chữ rỗng)."); return; }
            items = items.OrderByDescending(t => Math.Round(t.Pos.Y, 6)).ThenBy(t => Math.Round(t.Pos.X, 6)).ToList();

            var sheet = new XlsxSheet { Name = "Chu", HeaderRows = 1 };
            sheet.Rows.Add(new object[] { "STT", "Nội dung", "Layer", "X", "Y", "Loại" });
            int stt = 0;
            foreach (var t in items)
                sheet.Rows.Add(new object[] { ++stt, OneLine(t.Text), t.Layer, Math.Round(t.Pos.X, 3), Math.Round(t.Pos.Y, 3), t.Kind });
            var path = UniquePath(Cad.OutputPath("XuatChu", ".xlsx"));
            Xlsx.Write(path, new List<XlsxSheet> { sheet });
            Cad.Msg("Đã xuất " + items.Count + " chữ ra Excel: " + path);
            if (!Env.IsConsole)
            {
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
            }
        });

        // ================================================================== CHỮ (200-299)

        [CommandMethod("XE_DANHSO", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 520, "Chu", "Đánh số tự tăng",
            Help = "Nhập tiền tố, số bắt đầu, bước, số chữ số (đệm 0, VD 2 → 01), hậu tố, kiểu khung (KhongKhung/Tron/Vuong), rồi bấm lần lượt các điểm đặt (Enter = xong). "
                 + "Chữ căn giữa tại điểm bấm, cao theo XE_CAIDAT, layer XE-GHICHU; lần sau tự nhớ số tiếp theo (kể cả số âm khi đếm lùi qua 0). Gõ ~ để bỏ trống tiền tố/hậu tố.")]
        public static void DanhSo() => Cad.Run("XE_DANHSO", () =>
        {
            string pre = AskOpt("Tiền tố", "chung.ds.tien");
            int start = Ask.Int("Số bắt đầu", 1, -SoMax, SoMax, "chung.ds.so");
            int step = Ask.Int("Bước tăng (âm = đếm lùi)", 1, -100000, 100000, "chung.ds.buoc");
            while (step == 0)
            {
                Cad.Msg("Bước tăng phải khác 0.");
                step = Ask.Int("Bước tăng (âm = đếm lùi)", 1, -100000, 100000);
                Settings.Set("nho.chung.ds.buoc", step);
            }
            int digits = Ask.Int("Số chữ số (đệm 0, VD 2 → 01)", 1, 1, 9, "chung.ds.chuso");
            string suf = AskOpt("Hậu tố", "chung.ds.hau");
            string frame = Kw("Khung", "chung.ds.khung", "KhongKhung", "KhongKhung", "Tron", "Vuong");

            double h = Settings.TextHeight;
            double rot = Geo.ReadableAngle(UcsAngle());
            long cur = start;
            int placed = 0;
            while (true)
            {
                string label = pre + FormatNum(cur, digits) + suf;
                var p = Ask.PointOrEnter("Điểm đặt \"" + label + "\" (Enter = xong)");
                if (!p.HasValue) break;
                PlaceLabel(label, p.Value, frame, h, rot);
                placed++;
                cur += step;
                Settings.Set("nho.chung.ds.so", (int)Math.Max(-SoMax, Math.Min(SoMax, cur))); // nhớ cả số âm (đếm lùi qua 0)
            }
            Cad.Msg("Đã đặt " + placed + " số. Số tiếp theo: " + pre + FormatNum(cur, digits) + suf);
        });

        [CommandMethod("XE_CONGSO", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 530, "Chu", "Cộng số trong chữ",
            Help = "Chọn Text/MText (tuỳ chọn cả thuộc tính block); lấy số đầu tiên trong mỗi chữ, báo số lượng, tổng, trung bình, nhỏ nhất, lớn nhất và có thể đặt chữ kết quả lên bản vẽ. "
                 + "Dấu: có cả '.' và ',' thì dấu đứng sau cùng là thập phân (1.234,5 = 1,234.5 = 1234.5); chỉ có ',' hoặc '.' một lần là thập phân (1,5 = 1.5); "
                 + "lặp lại theo nhóm 3 chữ số là dấu nghìn (1.234.567); .5 = 0.5. Dấu '-' ngay sau chữ cái không tính là số âm (A-12 → 12, L=-3 → -3). "
                 + "Chữ kết quả làm tròn 5 lên (1.125 → 1.13).")]
        public static void CongSo() => Cad.Run("XE_CONGSO", () =>
        {
            bool att = Kw("Lấy cả số trong thuộc tính block", "chung.cs.att", "Khong", "Co", "Khong") == "Co";
            var ids = Ask.Select("Chọn chữ chứa số", Ask.TypeFilter(att ? "TEXT,MTEXT,INSERT" : "TEXT,MTEXT"));
            if (ids.Length == 0) { Cad.Msg("Không chọn đối tượng nào."); return; }

            var items = ReadTexts(ids, att).OrderByDescending(t => Math.Round(t.Pos.Y, 6)).ThenBy(t => Math.Round(t.Pos.X, 6)).ToList();
            var vals = new List<double>();
            var detail = new List<string>();
            int none = 0, maxDec = 0;
            foreach (var t in items)
            {
                double v; int dec;
                if (TryFirstNumber(t.Text, out v, out dec))
                {
                    vals.Add(v);
                    if (dec > maxDec) maxDec = dec;
                    detail.Add("  \"" + OneLine(t.Text) + "\" → " + Num(v));
                }
                else none++;
            }
            if (vals.Count == 0) { Cad.Msg("Không tìm thấy số nào trong " + items.Count + " chữ đã chọn."); return; }
            if (detail.Count <= 20) foreach (var d in detail) Cad.Msg(d);

            double sum = vals.Sum(), avg = sum / vals.Count, min = vals.Min(), max = vals.Max();
            maxDec = Math.Min(maxDec, 6);
            Cad.Msg("Số đối tượng có số: " + vals.Count + (none > 0 ? "  (không có số: " + none + ")" : ""));
            Cad.Msg("Tổng       = " + Num(sum));
            Cad.Msg("Trung bình = " + Num(avg));
            Cad.Msg("Nhỏ nhất   = " + Num(min));
            Cad.Msg("Lớn nhất   = " + Num(max));

            var k = Kw("Đặt chữ kết quả lên bản vẽ", "chung.cs.dat", "Khong", "Khong", "Tong", "TrungBinh", "NhoNhat", "LonNhat");
            if (k == "Khong") return;
            double val = k == "Tong" ? sum : k == "TrungBinh" ? avg : k == "NhoNhat" ? min : max;
            int nd = k == "TrungBinh" ? Math.Max(maxDec, 2) : maxDec;
            string text = RoundHalfUp(val, nd).ToString(nd > 0 ? "0." + new string('#', nd) : "0", IC);
            var p = Ask.Point("Điểm đặt chữ kết quả");
            double rot = Geo.ReadableAngle(UcsAngle());
            Cad.Tx((tr, db, space) =>
            {
                Draw.AddText(tr, db, space, text, p, Settings.TextHeight, rot, Layers.GhiChu.Ensure(tr, db), TextHorizontalMode.TextLeft, TextVerticalMode.TextBase);
            });
            Cad.Msg("Đã đặt chữ: " + text);
        });

        [CommandMethod("XE_THAYCHU", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 540, "Chu", "Thay chữ hàng loạt",
            Help = "Nhập chuỗi cần tìm, chuỗi thay thế (gõ ~ = chuỗi rỗng, tức xoá) và chọn phân biệt hoa/thường; thay trong Text, MText và thuộc tính block của vùng chọn (Enter = cả bản vẽ). "
                 + "Tìm Ø ° ± thì khớp cả mã %%c %%d %%p; MText giữ nguyên mã định dạng (màu, cỡ chữ...); đối tượng trên layer khoá được bỏ qua. "
                 + "Text/MText bị thay hết chữ (rỗng) sẽ được xoá khỏi bản vẽ, thuộc tính block thì để trống.")]
        public static void ThayChu() => Cad.Run("XE_THAYCHU", () =>
        {
            string oldS = Ask.Text("Chuỗi cần tìm", "", "chung.tc.cu");
            if (string.IsNullOrEmpty(oldS)) throw new UserException("Chưa nhập chuỗi cần tìm.");
            string newS = AskOpt("Thay bằng", "chung.tc.moi");
            bool cs = Kw("Phân biệt chữ hoa/thường", "chung.tc.hoa", "Khong", "Co", "Khong") == "Co";
            if (cs && oldS == newS) { Cad.Msg("Chuỗi cũ và mới giống nhau - không có gì để thay."); return; }
            var finder = new Finder(oldS, cs);
            var ids = Ask.SelectOrAll("Chọn chữ cần thay", Ask.TypeFilter("TEXT,MTEXT,INSERT"));
            if (ids.Length == 0) { Cad.Msg("Không có chữ nào."); return; }

            bool rawMText = oldS.IndexOf('\\') >= 0 || oldS.IndexOf('{') >= 0 || oldS.IndexOf('}') >= 0;
            int nText = 0, nMText = 0, nAtt = 0, nRep = 0, locked = 0, broken = 0, erased = 0;
            Cad.Tx((tr, db, space) =>
            {
                var lockedLayers = LockedLayers(tr, db);
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null) continue;
                    int c;
                    if (e is MText m)
                    {
                        string nc = rawMText ? finder.Replace(m.Contents, newS, out c) : ReplaceMText(m.Contents, finder, newS, out c);
                        if (!rawMText && c < finder.Count(m.Text)) broken++;
                        if (c == 0) continue;
                        if (lockedLayers.Contains(m.Layer)) { locked++; continue; }
                        m.UpgradeOpen();
                        m.Contents = nc;
                        if (string.IsNullOrWhiteSpace(m.Text)) { m.Erase(); erased++; } // không còn chữ -> xoá, không để MText rỗng
                        nMText++; nRep += c;
                    }
                    else if (e is DBText t)
                    {
                        string nt = finder.Replace(t.TextString, newS, out c);
                        if (c == 0) continue;
                        if (lockedLayers.Contains(t.Layer)) { locked++; continue; }
                        t.UpgradeOpen();
                        if (string.IsNullOrWhiteSpace(CleanDbText(nt))) { t.Erase(); erased++; } // không để TEXT rỗng vô hình
                        else
                        {
                            t.TextString = nt;
                            Realign(t, db);
                        }
                        nText++; nRep += c;
                    }
                    else if (e is BlockReference br)
                    {
                        foreach (ObjectId aid in br.AttributeCollection)
                        {
                            var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                            if (ar == null) continue;
                            string nt = finder.Replace(ar.TextString, newS, out c);
                            if (c == 0) continue;
                            if (lockedLayers.Contains(ar.Layer) || lockedLayers.Contains(br.Layer)) { locked++; continue; }
                            ar.UpgradeOpen();
                            ar.TextString = nt;
                            Realign(ar, db);
                            nAtt++; nRep += c;
                        }
                    }
                }
            });
            Cad.Msg("Đã thay " + nRep + " chỗ trong " + (nText + nMText + nAtt) + " đối tượng (Text: " + nText + ", MText: " + nMText + ", thuộc tính: " + nAtt + ").");
            if (erased > 0) Cad.Msg("Đã xoá " + erased + " Text/MText không còn chữ sau khi thay.");
            if (locked > 0) Cad.Msg("Bỏ qua " + locked + " đối tượng trên layer khoá.");
            if (broken > 0) Cad.Msg("Có " + broken + " MText chứa chuỗi bị ngắt bởi mã định dạng (đổi màu/cỡ chữ giữa chuỗi) - chỗ đó chưa thay, cần sửa tay.");
        });

        // ================================================================== TIỆN ÍCH (300-399)

        [CommandMethod("XE_CHUYENLAYER", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 620, "TienIch", "Chuyển sang layer chuẩn XE",
            Help = "Chọn đối tượng, chọn hệ (DHKK/CTN/PCCC/DIEN/Chung) rồi chọn layer chuẩn XE của hệ đó (danh sách in trên dòng lệnh). "
                 + "Layer chưa có sẽ được tạo đúng màu, kiểu nét; đối tượng trên layer khoá được bỏ qua.")]
        public static void ChuyenLayer() => Cad.Run("XE_CHUYENLAYER", () =>
        {
            var ids = Ask.Select("Chọn đối tượng cần chuyển layer");
            if (ids.Length == 0) { Cad.Msg("Không chọn đối tượng nào."); return; }
            string he = Kw("Hệ", "chung.cl.he", "DHKK", "DHKK", "CTN", "PCCC", "DIEN", "Chung");
            var defs = LayersOfSystem(he);
            if (defs.Count == 0) throw new UserException("Hệ " + he + " chưa có layer chuẩn nào.");
            string prefix = he == "Chung" ? "XE-" : "XE-" + he + "-";
            var kws = MakeKeywords(defs.Select(d => d.Name.Substring(prefix.Length)).ToList());
            for (int i = 0; i < defs.Count; i++)
                Cad.Msg("  " + kws[i].PadRight(12) + defs[i].Name + (string.IsNullOrEmpty(defs[i].Description) ? "" : "  - " + defs[i].Description));

            // nhớ theo TÊN layer (từ khoá có thể đổi khi bộ layer thay đổi)
            string key = "nho.chung.cl.layer." + he;
            int di = IndexOfIgnoreCase(defs.Select(d => d.Name).ToList(), Settings.Get(key, ""));
            string k = Ask.Keyword("Layer đích", kws[di >= 0 ? di : 0], kws.ToArray());
            int ki = IndexOfIgnoreCase(kws, k);
            if (ki < 0) throw new UserException("Layer không hợp lệ: " + k);
            var target = defs[ki];
            Settings.Set(key, target.Name);

            int changed = 0, same = 0, locked = 0;
            Cad.Tx((tr, db, space) =>
            {
                string name = target.Ensure(tr, db);
                var lockedLayers = LockedLayers(tr, db);
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null) continue;
                    if (string.Equals(e.Layer, name, StringComparison.OrdinalIgnoreCase)) { same++; continue; }
                    if (lockedLayers.Contains(e.Layer)) { locked++; continue; }
                    e.UpgradeOpen();
                    e.Layer = name;
                    changed++;
                }
            });
            Cad.Msg("Đã chuyển " + changed + " đối tượng sang layer " + target.Name + "."
                    + (same > 0 ? " (" + same + " đối tượng đã ở sẵn layer này)" : ""));
            if (locked > 0) Cad.Msg("Bỏ qua " + locked + " đối tượng trên layer khoá.");
        });

        // ================================================================== HÀM PHỤ

        sealed class Acc
        {
            public string Name, Layer;
            /// <summary>XE_DEMBLOCK TheoThuocTinh: khoá giá trị thuộc tính (null ở các chế độ khác).</summary>
            public string Attr;
            public int Count;
            public double Sum;
        }

        sealed class TextItem
        {
            public string Text, Layer, Kind;
            public Point3d Pos;
        }

        // ------------------------------------------------------------------ đếm block

        /// <summary>Độ sâu tối đa khi tách block vô danh lồng nhau.</summary>
        const int MaxNest = 16;

        /// <summary>1 loại block tìm được trong block vô danh. Layer = null: nằm trên layer 0 (ăn theo layer của tham chiếu ngoài).</summary>
        sealed class SubCount
        {
            public string Name, Layer, Attr;
            public int Count;
        }

        /// <summary>attr != null: tách nhóm theo giá trị thuộc tính (XE_DEMBLOCK TheoThuocTinh).</summary>
        static void AddBlockCount(Dictionary<string, Acc> groups, string name, string layer, string attr, int n, bool byLayer)
        {
            string key = name + (byLayer ? "\u0001" + layer : "") + (attr != null ? "\u0003" + attr : "");
            Acc a;
            if (!groups.TryGetValue(key, out a)) groups[key] = a = new Acc { Name = name, Layer = layer, Attr = attr };
            // giá trị chỉ khác hoa/thường được gộp; hiện dạng có chữ HOA (không phụ thuộc thứ tự chọn)
            else if (attr != null && a.Attr != null && string.CompareOrdinal(attr, a.Attr) < 0) a.Attr = attr;
            a.Count += n;
        }

        /// <summary>Ngăn cách giá trị các TAG trong khoá thuộc tính.</summary>
        const char AttrSep = '\u0001';

        /// <summary>
        /// Khoá thuộc tính của 1 block: tags = null -> "TAG=giá trị; ..." (mọi thuộc tính, xếp theo TAG);
        /// có tags -> giá trị từng TAG theo thứ tự đã nhập (thiếu TAG = rỗng), nối bằng AttrSep.
        /// </summary>
        static string AttrKey(Transaction tr, BlockReference br, string[] tags)
        {
            var d = Blocks.ReadAttributes(tr, br);
            if (tags == null)
                return string.Join("; ", d.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => kv.Key.ToUpperInvariant() + "=" + OneLine(kv.Value).Trim()));
            var vals = new string[tags.Length];
            for (int i = 0; i < tags.Length; i++)
            {
                string v;
                vals[i] = d.TryGetValue(tags[i], out v) ? OneLine(v).Trim() : "";
            }
            return string.Join(AttrSep.ToString(), vals);
        }

        /// <summary>Số block 1 tham chiếu đại diện: MINSERT = hàng × cột, còn lại 1.</summary>
        static int InsertFactor(BlockReference br)
        {
            var mi = br as MInsertBlock;
            return mi == null ? 1 : Math.Max(1, (int)mi.Rows) * Math.Max(1, (int)mi.Columns);
        }

        /// <summary>Block vô danh không phải block động (mảng ARRAY liên kết *U...) -> cần tách đếm các block bên trong.</summary>
        static bool IsAnonContainer(BlockReference br, BlockTableRecord btr)
            => btr.IsAnonymous && !br.IsDynamicBlock && !btr.IsLayout && !btr.IsFromExternalReference && !btr.IsFromOverlayReference;

        /// <summary>
        /// Đếm các block nằm trong định nghĩa block vô danh (đệ quy với block vô danh lồng nhau, tối đa MaxNest cấp),
        /// gộp theo tên gốc + layer. Kết quả lưu cache theo định nghĩa block (mảng có nhiều phần tử dùng chung 1 định nghĩa).
        /// </summary>
        static List<SubCount> ExpandAnon(Transaction tr, ObjectId btrId, Dictionary<ObjectId, List<SubCount>> cache, int depth,
            Func<Transaction, BlockReference, string> attrKey = null)
        {
            List<SubCount> res;
            if (cache.TryGetValue(btrId, out res)) return res;
            res = new List<SubCount>();
            cache[btrId] = res; // chặn vòng lặp (định nghĩa hỏng tự chứa chính nó)
            if (depth > MaxNest) return res;
            var map = new Dictionary<string, SubCount>(StringComparer.OrdinalIgnoreCase);
            var btr = (BlockTableRecord)tr.GetObject(btrId, OpenMode.ForRead);
            foreach (ObjectId eid in btr)
            {
                var br = tr.GetObject(eid, OpenMode.ForRead) as BlockReference;
                if (br == null || br is Table) continue;
                var cb = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                if (cb.IsFromExternalReference || cb.IsFromOverlayReference) continue;
                int n = InsertFactor(br);
                string lay = string.Equals(br.Layer, "0", StringComparison.OrdinalIgnoreCase) ? null : br.Layer;
                if (IsAnonContainer(br, cb))
                {
                    foreach (var s in ExpandAnon(tr, cb.ObjectId, cache, depth + 1, attrKey))
                        AddSub(map, s.Name, s.Layer ?? lay, s.Attr, s.Count * n);
                }
                else AddSub(map, Blocks.EffectiveName(tr, br), lay, attrKey == null ? null : attrKey(tr, br), n);
            }
            res.AddRange(map.Values);
            return res;
        }

        static void AddSub(Dictionary<string, SubCount> map, string name, string layer, string attr, int n)
        {
            string key = name + "\u0001" + (layer ?? "\u0002") + "\u0001" + (attr ?? "\u0002");
            SubCount s;
            if (!map.TryGetValue(key, out s)) map[key] = s = new SubCount { Name = name, Layer = layer, Attr = attr };
            s.Count += n;
        }

        /// <summary>Hỏi từ khoá có nhớ lần trước (lưu trong Settings "nho." + key).</summary>
        static string Kw(string msg, string key, string def, params string[] kws)
        {
            var d = Settings.Get("nho." + key, def);
            int i = IndexOfIgnoreCase(kws, d);
            d = i >= 0 ? kws[i] : def;
            var v = Ask.Keyword(msg, d, kws);
            Settings.Set("nho." + key, v);
            return v;
        }

        /// <summary>Hỏi chuỗi có thể rỗng: Enter = giữ giá trị lần trước, gõ ~ = chuỗi rỗng.</summary>
        static string AskOpt(string msg, string key)
        {
            var def = Settings.Get("nho." + key, "");
            var v = Ask.Text(msg + " (" + BlankMark + " = bỏ trống)", def);
            if (v == BlankMark) v = "";
            Settings.Set("nho." + key, v);
            return v;
        }

        static int IndexOfIgnoreCase(IList<string> list, string s)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], s, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>Góc trục X của UCS hiện hành trên mặt phẳng XY (radian).</summary>
        static double UcsAngle()
        {
            var x = Vector3d.XAxis.TransformBy(Cad.Ed.CurrentUserCoordinateSystem);
            return Math.Atan2(x.Y, x.X);
        }

        static HashSet<string> LockedLayers(Transaction tr, Database db)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            foreach (ObjectId id in lt)
            {
                var l = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (l.IsLocked) set.Add(l.Name);
            }
            return set;
        }

        static string Num(double v) => Math.Round(v, 9).ToString("0.######", IC);

        /// <summary>Làm tròn kiểu kỹ thuật: 5 lên (1.125 -> 1.13), qua decimal để tránh sai số nhị phân (2.675 -> 2.68).</summary>
        static double RoundHalfUp(double v, int digits)
        {
            if (Math.Abs(v) < 1e15)
            {
                try { return (double)Math.Round((decimal)v, digits, MidpointRounding.AwayFromZero); }
                catch (OverflowException) { }
            }
            return Math.Round(v, digits, MidpointRounding.AwayFromZero);
        }

        /// <summary>Cad.OutputPath đặt tên theo giây: chạy 2 lần trong cùng 1 giây sẽ trùng tên -> thêm _2, _3...</summary>
        static string UniquePath(string path)
        {
            if (!System.IO.File.Exists(path)) return path;
            string dir = System.IO.Path.GetDirectoryName(path), name = System.IO.Path.GetFileNameWithoutExtension(path), ext = System.IO.Path.GetExtension(path);
            for (int k = 2; k < 1000; k++)
            {
                string p = System.IO.Path.Combine(dir, name + "_" + k + ext);
                if (!System.IO.File.Exists(p)) return p;
            }
            return path;
        }

        // ------------------------------------------------------------------ chiều dài, diện tích

        static bool TryLength(Curve c, out double len)
        {
            len = 0;
            try
            {
                if (c is Line l) len = l.Length;
                else if (c is Arc a) len = a.Length;
                else if (c is Circle ci) len = ci.Circumference;
                else if (c is Polyline p) len = p.Length;
                else len = Math.Abs(c.GetDistanceAtParameter(c.EndParam) - c.GetDistanceAtParameter(c.StartParam));
                return !double.IsNaN(len) && !double.IsInfinity(len);
            }
            catch { return false; }
        }

        /// <summary>Đường bao (kể cả biên đảo) của hatch liên kết; rỗng khi hatch không liên kết hoặc AutoCAD không trả được.</summary>
        internal static List<ObjectId> DuongBaoHatch(Hatch h)
        {
            var res = new List<ObjectId>();
            if (!h.Associative) return res;
            try { foreach (ObjectId b in h.GetAssociatedObjectIds()) res.Add(b); }
            catch { }
            return res;
        }

        /// <summary>0 = có diện tích; 1 = đường hở (bỏ qua); 2 = không tính được.</summary>
        static int TryArea(Entity e, out double area)
        {
            area = 0;
            try
            {
                if (e is Hatch h) area = h.Area;
                else if (e is Region r) area = r.Area;
                else if (e is Circle ci) area = ci.Area;
                else if (e is Polyline pl)
                {
                    int n = pl.NumberOfVertices;
                    bool closed = pl.Closed || (n > 2 && pl.GetPoint2dAt(0).GetDistanceTo(pl.GetPoint2dAt(n - 1)) < 1e-6);
                    if (!closed) return 1;
                    area = pl.Area;
                }
                else if (e is Curve c)
                {
                    // Polyline2d/3d, Ellipse, Spline
                    bool closed = c.Closed || c.StartPoint.DistanceTo(c.EndPoint) < 1e-6;
                    if (!closed) return 1;
                    area = c.Area;
                }
                else return 2;
                return double.IsNaN(area) || double.IsInfinity(area) ? 2 : 0;
            }
            catch { return 2; }
        }

        // ------------------------------------------------------------------ đọc chữ

        static List<TextItem> ReadTexts(ObjectId[] ids, bool withAttributes)
        {
            var res = new List<TextItem>();
            using (var tr = Cad.Db.TransactionManager.StartTransaction())
            {
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e is MText m) Add(res, m.Text, m.Layer, m.Location, "MTEXT");
                    else if (e is DBText t) Add(res, CleanDbText(t.TextString), t.Layer, TextPoint(t), "TEXT");
                    else if (withAttributes && e is BlockReference br && !(e is Table))
                    {
                        string bname = Blocks.EffectiveName(tr, br);
                        foreach (ObjectId aid in br.AttributeCollection)
                        {
                            var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                            if (ar == null) continue;
                            Add(res, AttributeText(ar), ar.Layer, TextPoint(ar), "Thuộc tính " + bname + "." + ar.Tag);
                        }
                    }
                }
                tr.Commit();
            }
            return res;
        }

        static void Add(List<TextItem> res, string text, string layer, Point3d pos, string kind)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            res.Add(new TextItem { Text = text, Layer = layer, Pos = pos, Kind = kind });
        }

        static string AttributeText(AttributeReference ar)
        {
            if (ar.IsMTextAttribute)
            {
                try
                {
                    using (var m = ar.MTextAttribute) return m.Text;
                }
                catch { }
            }
            return CleanDbText(ar.TextString);
        }

        /// <summary>Điểm chèn chữ người dùng thấy: căn trái-chân dùng Position, các kiểu căn khác dùng AlignmentPoint.</summary>
        static Point3d TextPoint(DBText t)
        {
            bool basic = t.HorizontalMode == TextHorizontalMode.TextLeft && t.VerticalMode == TextVerticalMode.TextBase;
            if (basic || t.HorizontalMode == TextHorizontalMode.TextAlign || t.HorizontalMode == TextHorizontalMode.TextFit) return t.Position;
            return t.AlignmentPoint;
        }

        static void Realign(DBText t, Database db)
        {
            if (t.HorizontalMode == TextHorizontalMode.TextLeft && t.VerticalMode == TextVerticalMode.TextBase) return;
            try { t.AdjustAlignment(db); } catch { }
        }

        static readonly Regex PctRx = new Regex("%%(\\d{3}|[cCdDpPuUoOkK%])");

        /// <summary>Đổi mã %%c %%d %%p %%nnn của Text thành ký tự; bỏ mã gạch chân/gạch trên.</summary>
        static string CleanDbText(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf("%%", StringComparison.Ordinal) < 0) return s ?? "";
            return PctRx.Replace(s, mm =>
            {
                string g = mm.Groups[1].Value;
                switch (char.ToLowerInvariant(g[0]))
                {
                    case 'c': return "Ø";
                    case 'd': return "°";
                    case 'p': return "±";
                    case '%': return "%";
                    case 'u':
                    case 'o':
                    case 'k': return "";
                }
                int code;
                return int.TryParse(g, NumberStyles.Integer, IC, out code) && code > 0 && code < 65536 ? ((char)code).ToString() : mm.Value;
            });
        }

        /// <summary>Gộp các dòng thành 1 dòng (cho Excel / dòng lệnh).</summary>
        static string OneLine(string s)
        {
            if (s == null) return "";
            var parts = s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            return string.Join(" ", parts.Select(x => x.Trim()).Where(x => x.Length > 0));
        }

        // ------------------------------------------------------------------ số trong chữ

        // Dấu +/- chỉ tính khi KHÔNG đứng ngay sau chữ cái/chữ số (A-12 -> 12; L=-3 -> -3).
        // Số thiếu 0 đầu (.5 / ,5 = 0.5) chỉ nhận khi dấu không đứng ngay sau chữ cái/chữ số (A,300 -> 300).
        static readonly Regex NumRx = new Regex(@"(?<sign>(?<![\p{L}\p{Nd}_])[-+])?(?<num>\d+(?:[.,]\d+)*|(?<![\p{L}\p{Nd}_.,])[.,]\d+)");

        /// <summary>Số đầu tiên trong chuỗi theo quy tắc dấu thập phân của lệnh XE_CONGSO. decimals = số chữ số thập phân.</summary>
        static bool TryFirstNumber(string s, out double value, out int decimals)
        {
            value = 0; decimals = 0;
            if (string.IsNullOrEmpty(s)) return false;
            var m = NumRx.Match(s.Replace('−', '-'));
            if (!m.Success) return false;
            string norm = NormalizeNumber(m.Groups["num"].Value);
            int dot = norm.IndexOf('.');
            decimals = dot < 0 ? 0 : norm.Length - dot - 1;
            if (!double.TryParse(norm, NumberStyles.Float, IC, out value)) return false;
            if (m.Groups["sign"].Value == "-") value = -value;
            return true;
        }

        /// <summary>Chuỗi số có '.' / ',' -> dạng invariant (dấu chấm thập phân, không dấu nghìn).</summary>
        static string NormalizeNumber(string num)
        {
            if (num.Length > 0 && (num[0] == '.' || num[0] == ',')) num = "0" + num; // .5 -> 0.5
            int dots = num.Count(ch => ch == '.'), commas = num.Count(ch => ch == ',');
            if (dots == 0 && commas == 0) return num;
            if (dots > 0 && commas > 0)
            {
                // có cả hai: dấu xuất hiện sau cùng là thập phân, dấu kia là dấu nghìn
                char dec = num.LastIndexOf('.') > num.LastIndexOf(',') ? '.' : ',';
                char thou = dec == '.' ? ',' : '.';
                var parts = num.Replace(thou.ToString(), "").Split(dec);
                return parts.Length > 1 ? parts[0] + "." + parts[1] : parts[0];
            }
            char sep = dots > 0 ? '.' : ',';
            var g = num.Split(sep);
            if (g.Length == 2) return g[0] + "." + g[1]; // 1 dấu duy nhất -> thập phân (1,5 = 1.5)
            bool thousands = g[0].Length <= 3;
            for (int i = 1; i < g.Length && thousands; i++) if (g[i].Length != 3) thousands = false;
            if (thousands) return string.Concat(g); // 1.234.567
            return g[0] + "." + g[1];               // không đúng nhóm nghìn (1.5.2) -> lấy 1.5
        }

        // ------------------------------------------------------------------ thay chữ

        static string ReplaceAll(string s, string oldS, string newS, StringComparison cmp, out int count)
        {
            count = 0;
            if (string.IsNullOrEmpty(s) || string.IsNullOrEmpty(oldS)) return s ?? "";
            int idx = s.IndexOf(oldS, 0, cmp);
            if (idx < 0) return s;
            var sb = new StringBuilder(s.Length + 16);
            int start = 0;
            while (idx >= 0)
            {
                sb.Append(s, start, idx - start).Append(newS);
                count++;
                start = idx + oldS.Length;
                idx = start < s.Length ? s.IndexOf(oldS, start, cmp) : -1;
            }
            sb.Append(s, start, s.Length - start);
            return sb.ToString();
        }

        static int CountOcc(string s, string oldS, StringComparison cmp)
        {
            int c;
            ReplaceAll(s, oldS, "", cmp, out c);
            return c;
        }

        /// <summary>
        /// Bộ tìm chuỗi của XE_THAYCHU. Chuỗi thường: so khớp thẳng (Ordinal / OrdinalIgnoreCase).
        /// Chuỗi có ký hiệu Ø ° ±: mỗi ký hiệu khớp cả ký tự Unicode lẫn mã AutoCAD (%%c %%d %%p, %%nnn, \U+XXXX)
        /// để nhất quán với XE_XUATTEXT / XE_CONGSO (hai lệnh này hiện mã thành ký hiệu).
        /// </summary>
        sealed class Finder
        {
            readonly string _old;
            readonly StringComparison _cmp;
            readonly Regex _rx;

            public Finder(string oldS, bool caseSensitive)
            {
                _old = oldS;
                _cmp = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                var sb = new StringBuilder();
                bool sym = false;
                foreach (char ch in oldS)
                {
                    string alt = SymbolPattern(ch);
                    if (alt != null) { sym = true; sb.Append(alt); }
                    else sb.Append(Regex.Escape(ch.ToString()));
                }
                if (sym) _rx = new Regex(sb.ToString(), RegexOptions.CultureInvariant | (caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase));
            }

            public string Replace(string s, string newS, out int count)
            {
                if (_rx == null) return ReplaceAll(s, _old, newS, _cmp, out count);
                count = 0;
                if (string.IsNullOrEmpty(s)) return s ?? "";
                int c = 0;
                string r = _rx.Replace(s, mm => { c++; return newS; });
                count = c;
                return r;
            }

            public int Count(string s)
            {
                if (_rx == null) return CountOcc(s, _old, _cmp);
                return string.IsNullOrEmpty(s) ? 0 : _rx.Matches(s).Count;
            }
        }

        /// <summary>Mẫu regex cho ký hiệu Ø/°/± (khớp ký tự + mã AutoCAD, mã không phân biệt hoa thường); ký tự khác -> null.</summary>
        static string SymbolPattern(char ch)
        {
            switch (ch)
            {
                case 'Ø': // Ø
                case 'ø': // ø
                case '∅': // ∅
                case '⌀': // ⌀
                    return "(?:[Øø∅⌀]|(?i:%%c|%%216|\\\\U\\+(?:00D8|00F8|2205|2300)))";
                case '°': // °
                    return "(?:°|(?i:%%d|%%176|\\\\U\\+00B0))";
                case '±': // ±
                    return "(?:±|(?i:%%p|%%177|\\\\U\\+00B1))";
            }
            return null;
        }

        sealed class MtPart
        {
            public bool IsText;
            public readonly StringBuilder Raw = new StringBuilder();
            public readonly StringBuilder Plain = new StringBuilder();
        }

        /// <summary>
        /// Tách nội dung MText thành các đoạn chữ thường và mã định dạng (\H2.5x; \C1; \P { } ...).
        /// \\ \{ \} và \U+XXXX được giải thành ký tự trong đoạn chữ.
        /// </summary>
        static List<MtPart> SplitMText(string s)
        {
            var parts = new List<MtPart>();
            MtPart text = null;
            int i = 0, n = s.Length;
            while (i < n)
            {
                char ch = s[i];
                if (ch == '\\' && i + 1 < n)
                {
                    char c2 = s[i + 1];
                    if (c2 == '\\' || c2 == '{' || c2 == '}')
                    {
                        if (text == null) parts.Add(text = new MtPart { IsText = true });
                        text.Raw.Append(ch).Append(c2);
                        text.Plain.Append(c2);
                        i += 2;
                        continue;
                    }
                    if ((c2 == 'U' || c2 == 'u') && i + 6 < n && s[i + 2] == '+' && IsHex(s, i + 3, 4))
                    {
                        if (text == null) parts.Add(text = new MtPart { IsText = true });
                        text.Raw.Append(s, i, 7);
                        text.Plain.Append((char)int.Parse(s.Substring(i + 3, 4), NumberStyles.HexNumber, IC));
                        i += 7;
                        continue;
                    }
                    int len;
                    if ("ACcFfHQTWpS".IndexOf(c2) >= 0)
                    {
                        int end = s.IndexOf(';', i + 2);
                        len = (end < 0 ? n : end + 1) - i;
                    }
                    else if (c2 == 'M' || c2 == 'm') len = Math.Min(8, n - i);
                    else len = 2; // \P \L \l \O \o \K \k \N \X \~ ...
                    var code = new MtPart();
                    code.Raw.Append(s, i, len);
                    parts.Add(code);
                    text = null;
                    i += len;
                    continue;
                }
                if (ch == '{' || ch == '}')
                {
                    var code = new MtPart();
                    code.Raw.Append(ch);
                    parts.Add(code);
                    text = null;
                    i++;
                    continue;
                }
                if (text == null) parts.Add(text = new MtPart { IsText = true });
                text.Raw.Append(ch);
                text.Plain.Append(ch);
                i++;
            }
            return parts;
        }

        static bool IsHex(string s, int at, int len)
        {
            if (at + len > s.Length) return false;
            for (int k = at; k < at + len; k++)
            {
                char c = s[k];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) return false;
            }
            return true;
        }

        /// <summary>Thay chuỗi chỉ trong các đoạn chữ của MText, giữ nguyên mã định dạng.</summary>
        static string ReplaceMText(string contents, Finder finder, string newS, out int count)
        {
            count = 0;
            if (string.IsNullOrEmpty(contents)) return contents ?? "";
            var sb = new StringBuilder(contents.Length + 16);
            foreach (var p in SplitMText(contents))
            {
                if (!p.IsText) { sb.Append(p.Raw); continue; }
                int c;
                var rep = finder.Replace(p.Plain.ToString(), newS, out c);
                if (c == 0) { sb.Append(p.Raw); continue; }
                count += c;
                sb.Append(rep.Replace("\\", "\\\\").Replace("{", "\\{").Replace("}", "\\}"));
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ đánh số

        static string FormatNum(long v, int digits)
        {
            string fmt = new string('0', Math.Max(1, digits));
            return v < 0 ? "-" + Math.Abs(v).ToString(fmt, IC) : v.ToString(fmt, IC);
        }

        /// <summary>Đặt 1 số (chữ căn giữa tại p) + khung, mỗi lần 1 transaction.</summary>
        static void PlaceLabel(string label, Point3d p, string frame, double h, double rot)
        {
            Cad.Tx((tr, db, space) =>
            {
                string layer = Layers.GhiChu.Ensure(tr, db);
                var t = Draw.AddText(tr, db, space, label, p, h, 0, layer, TextHorizontalMode.TextCenter, TextVerticalMode.TextVerticalMid);
                var ents = new List<Entity> { t };
                if (frame == "Tron" || frame == "Vuong")
                {
                    double w = MeasureWidth(t, db, label, h);
                    if (frame == "Tron")
                    {
                        double r = Math.Max(h, Math.Sqrt(w * w / 4 + h * h / 4) + 0.3 * h);
                        ents.Add(Draw.AddCircle(tr, db, space, p, r, layer));
                    }
                    else
                    {
                        double hw = Math.Max(h, w / 2 + 0.5 * h), hh = h;
                        var pts = new List<Point3d>
                        {
                            p + new Vector3d(-hw, -hh, 0), p + new Vector3d(hw, -hh, 0),
                            p + new Vector3d(hw, hh, 0), p + new Vector3d(-hw, hh, 0),
                        };
                        ents.Add(Draw.AddPline(tr, db, space, pts, layer, true));
                    }
                }
                if (Math.Abs(rot) > 1e-12)
                {
                    var mx = Matrix3d.Rotation(rot, Vector3d.ZAxis, p);
                    foreach (var e in ents) e.TransformBy(mx);
                }
            });
        }

        /// <summary>Bề rộng chữ (đo theo mẫu: mọi chữ số thay bằng 0 để khung các số cùng độ dài bằng nhau).</summary>
        static double MeasureWidth(DBText t, Database db, string label, double h)
        {
            string tpl = Regex.Replace(label, "[0-9]", "0");
            string orig = t.TextString;
            double w = 0;
            try
            {
                if (tpl != orig) t.TextString = tpl;
                var ext = t.GeometricExtents;
                w = ext.MaxPoint.X - ext.MinPoint.X;
            }
            catch { w = 0; }
            finally
            {
                try
                {
                    if (t.TextString != orig) t.TextString = orig;
                    t.AdjustAlignment(db);
                }
                catch { }
            }
            return w > 1e-9 ? w : Math.Max(1, label.Length) * h * 0.75;
        }

        // ------------------------------------------------------------------ layer chuẩn

        static readonly string[] Systems = { "DHKK", "CTN", "PCCC", "DIEN" };

        static List<LayerDef> LayersOfSystem(string he)
        {
            var all = LayerDef.All();
            if (he == "Chung")
                return all.Where(d => d.Name.StartsWith("XE-", StringComparison.OrdinalIgnoreCase) && d.Name.Length > 3
                                      && !Systems.Any(s => d.Name.StartsWith("XE-" + s + "-", StringComparison.OrdinalIgnoreCase))).ToList();
            string pre = "XE-" + he + "-";
            return all.Where(d => d.Name.StartsWith(pre, StringComparison.OrdinalIgnoreCase) && d.Name.Length > pre.Length).ToList();
        }

        /// <summary>
        /// Từ khoá từ phần tên layer (bỏ '-', chữ HOA). Bảo đảm không trùng và không từ khoá nào là tiền tố của từ khoá khác
        /// (VD ONG và ONGNHANH -> ONG0 và ONGNHANH).
        /// </summary>
        static List<string> MakeKeywords(IList<string> raw)
        {
            var res = new List<string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in raw)
            {
                var sb = new StringBuilder();
                foreach (var ch in r)
                    if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9')) sb.Append(char.ToUpperInvariant(ch));
                string k = sb.Length == 0 || char.IsDigit(sb[0]) ? "L" + sb : sb.ToString();
                string b = k;
                int n = 2;
                while (used.Contains(k)) k = b + n++;
                used.Add(k);
                res.Add(k);
            }
            for (int guard = 0; guard < 100; guard++)
            {
                bool changed = false;
                for (int i = 0; i < res.Count; i++)
                {
                    for (int j = 0; j < res.Count; j++)
                    {
                        if (i == j || res[j].Length <= res[i].Length || !res[j].StartsWith(res[i], StringComparison.OrdinalIgnoreCase)) continue;
                        string cand = res[i] + "0";
                        while (used.Contains(cand)) cand += "0";
                        used.Remove(res[i]);
                        used.Add(cand);
                        res[i] = cand;
                        changed = true;
                    }
                }
                if (!changed) break;
            }
            return res;
        }

        /// <summary>So sánh tự nhiên: BLK2 &lt; BLK10, không phân biệt hoa thường.</summary>
        sealed class Natural : IComparer<string>
        {
            public static readonly Natural Instance = new Natural();

            static bool Dg(char c) => c >= '0' && c <= '9';

            public int Compare(string a, string b)
            {
                if (a == null) return b == null ? 0 : -1;
                if (b == null) return 1;
                int i = 0, j = 0;
                while (i < a.Length && j < b.Length)
                {
                    if (Dg(a[i]) && Dg(b[j]))
                    {
                        int si = i, sj = j;
                        while (i < a.Length && Dg(a[i])) i++;
                        while (j < b.Length && Dg(b[j])) j++;
                        string da = a.Substring(si, i - si).TrimStart('0'), dbs = b.Substring(sj, j - sj).TrimStart('0');
                        if (da.Length != dbs.Length) return da.Length.CompareTo(dbs.Length);
                        int c = string.CompareOrdinal(da, dbs);
                        if (c != 0) return c;
                    }
                    else
                    {
                        int c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                        if (c != 0) return c;
                        i++; j++;
                    }
                }
                int r = (a.Length - i).CompareTo(b.Length - j);
                return r != 0 ? r : string.CompareOrdinal(a, b);
            }
        }
    }
}
