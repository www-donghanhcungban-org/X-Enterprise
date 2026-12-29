using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using XEnterprise.Mep.AutoCAD.Core;

namespace XEnterprise.Mep.AutoCAD.Modules
{
    /// <summary>
    /// Panel X-MEP - nhóm TRUY TÌM: tìm chữ, tìm block, chọn lọc nhanh, tìm đầu ống hở, tìm trùng/chồng, xoá dấu kiểm.
    /// Dấu kiểm (vòng khoanh) vẽ trên layer tạm XE-DANHDAU; XE_XOADAU xoá hết.
    /// </summary>
    public static class HomeTim
    {
        const string G = "TruyTim";
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Số dòng kết quả in tối đa trên dòng lệnh (phần còn lại xem bằng Tiep/Truoc).</summary>
        const int MaxPrint = 200;

        // ================================================================== XE_TIMCHU

        [CommandMethod("XE_TIMCHU", CommandFlags.Modal | CommandFlags.Redraw)]
        [MepMenu(Menus.CHUNG, 410, G, "Tìm chữ",
            Help = "Nhập chữ cần tìm (* = nhiều ký tự, ? = 1 ký tự; không có * ? thì tìm chuỗi con, không phân biệt hoa thường), chọn CoDau/KhongDau "
                 + "(KhongDau: gõ \"ong gio\" ra \"Ống gió\"), chọn vùng (Enter = cả bản vẽ). Tìm trong Text, MText, thuộc tính block, chữ ghi đè của Dim, MLeader; "
                 + "in danh sách rồi Tiep/Truoc để zoom từng kết quả, ChonHet để chọn sẵn (thuộc tính → chọn block), DanhDau để khoanh tròn.")]
        public static void TimChu() => Cad.Run("XE_TIMCHU", () =>
        {
            string pat = Ask.Text("Chữ cần tìm (* = nhiều ký tự, ? = 1 ký tự; không có * ? = tìm chuỗi con)", "", "home.timchu.mau").Trim();
            if (pat.Length == 0) throw new UserException("Chưa nhập chữ cần tìm.");
            bool noAccent = Kw("So dấu tiếng Việt (KhongDau: \"ong gio\" tìm ra \"Ống gió\")", "home.timchu.dau", "KhongDau", "CoDau", "KhongDau") == "KhongDau";
            var rx = Wild(pat, true, false, noAccent);
            PreparePickfirst();
            var ids = Ask.SelectOrAll("Chọn vùng tìm (Text, MText, block có thuộc tính, Dim, MLeader)",
                Ask.TypeFilter("TEXT,MTEXT,INSERT,*DIMENSION,MULTILEADER"));
            if (ids.Length == 0) { Cad.Msg("Không có chữ nào trong vùng chọn."); return; }

            var hits = new List<Hit>();
            using (var tr = Cad.Db.TransactionManager.StartTransaction())
            {
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null) continue;
                    if (e is MText m)
                        TextHit(hits, rx, noAccent, m.Text, "MTEXT", m.Layer, m.Location, m, id, m.TextHeight);
                    else if (e is DBText t)
                        TextHit(hits, rx, noAccent, CleanDbText(t.TextString), "TEXT", t.Layer, TextPoint(t), t, id, t.Height);
                    else if (e is Dimension d)
                    {
                        string s = DimOverride(d);
                        if (s != null) TextHit(hits, rx, noAccent, s, "DIM (chữ ghi đè)", d.Layer, SafeTextPos(d), d, id, SafeDimTextH(d));
                    }
                    else if (e is MLeader ml)
                    {
                        try
                        {
                            if (ml.ContentType == ContentType.MTextContent)
                            {
                                using (var mt = ml.MText)
                                {
                                    if (mt != null) TextHit(hits, rx, noAccent, mt.Text, "MLEADER", ml.Layer, mt.Location, ml, id, mt.TextHeight);
                                }
                            }
                        }
                        catch { /* MLeader hỏng nội dung - bỏ qua */ }
                    }
                    else if (e is BlockReference br && !(e is Table))
                    {
                        if (br.AttributeCollection.Count == 0) continue;
                        string bname = Blocks.EffectiveName(tr, br);
                        foreach (ObjectId aid in br.AttributeCollection)
                        {
                            var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                            if (ar == null) continue;
                            TextHit(hits, rx, noAccent, AttributeText(ar), "Thuộc tính " + bname + "." + ar.Tag + (ar.Invisible ? " (ẩn)" : ""),
                                ar.Layer, TextPoint(ar), ar, id, ar.Height);
                        }
                    }
                }
                tr.Commit();
            }
            if (hits.Count == 0) { Cad.Msg("Không tìm thấy chữ nào khớp \"" + pat + "\" (" + (noAccent ? "không dấu" : "có dấu") + ")."); return; }

            SortHits(hits);
            PrintHits(hits, "Tìm thấy " + hits.Count + " chữ khớp \"" + pat + "\":");
            Navigate(hits, true);
        });

        // ================================================================== XE_TIMBLOCK

        [CommandMethod("XE_TIMBLOCK", CommandFlags.Modal | CommandFlags.Redraw)]
        [MepMenu(Menus.CHUNG, 420, G, "Tìm block",
            Help = "Nhập mẫu tên block (* ? đại diện, nhiều mẫu cách nhau dấu phẩy; block động theo tên gốc), lọc thuộc tính TAG=mẫu nếu cần (Enter = bỏ qua), "
                 + "chọn vùng (Enter = cả bản vẽ). In danh sách + số lượng theo tên rồi Tiep/Truoc zoom từng block, ChonHet chọn sẵn, DanhDau khoanh tròn. Xref bỏ qua.")]
        public static void TimBlock() => Cad.Run("XE_TIMBLOCK", () =>
        {
            string pat = Ask.Text("Tên block (* ? đại diện, nhiều mẫu cách nhau dấu phẩy)", "*", "home.timblock.ten").Trim();
            if (pat.Length == 0) pat = "*";
            var nameRx = Wild(pat, false, true, false);
            string af = Ask.Text("Lọc thuộc tính TAG=giá trị (* ? đại diện; Enter = bỏ qua)", "").Trim();
            Regex tagRx = null, valRx = null;
            if (af.Length > 0)
            {
                int eq = af.IndexOf('=');
                string tag = eq >= 0 ? af.Substring(0, eq).Trim() : "*";
                string val = eq >= 0 ? af.Substring(eq + 1).Trim() : af;
                tagRx = Wild(tag.Length == 0 ? "*" : tag, false, true, false);
                valRx = Wild(val, false, false, false, true);
            }
            PreparePickfirst();
            var ids = Ask.SelectOrAll("Chọn vùng tìm block", Ask.TypeFilter("INSERT"));
            if (ids.Length == 0) { Cad.Msg("Không có block nào trong vùng chọn."); return; }

            var hits = new List<Hit>();
            var count = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int xref = 0;
            using (var tr = Cad.Db.TransactionManager.StartTransaction())
            {
                foreach (var id in ids)
                {
                    var br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null || br is Table) continue;
                    var btr = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                    if (btr.IsFromExternalReference || btr.IsFromOverlayReference) { xref++; continue; }
                    string name = Blocks.EffectiveName(tr, br);
                    if (!nameRx.IsMatch(Norm(name, false))) continue;
                    string matched = null;
                    if (tagRx != null)
                    {
                        foreach (ObjectId aid in br.AttributeCollection)
                        {
                            var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                            if (ar == null || !tagRx.IsMatch(ar.Tag)) continue;
                            string v = AttributeText(ar);
                            if (valRx.IsMatch(Norm(v, false))) { matched = ar.Tag + "=" + OneLine(v); break; }
                        }
                        if (matched == null) continue;
                    }
                    var h = new Hit { Text = name + (matched != null ? " [" + matched + "]" : ""), Kind = "Block", Layer = br.Layer, Pos = br.Position, SelId = id };
                    SetExt(h, br, br.Position, Settings.TextHeight);
                    hits.Add(h);
                    int c;
                    count.TryGetValue(name, out c);
                    count[name] = c + 1;
                }
                tr.Commit();
            }
            if (xref > 0) Cad.Msg("Bỏ qua " + xref + " xref.");
            if (hits.Count == 0) { Cad.Msg("Không tìm thấy block nào khớp \"" + pat + "\"" + (af.Length > 0 ? " có thuộc tính " + af : "") + "."); return; }

            SortHits(hits);
            PrintHits(hits, "Tìm thấy " + hits.Count + " block:");
            Cad.Msg("Số lượng theo tên:");
            foreach (var kv in count.OrderBy(k => k.Key, Natural.Instance)) Cad.Msg("  " + kv.Key + ": " + kv.Value);
            Navigate(hits, true);
        });

        // ================================================================== XE_CHONLOC

        [CommandMethod("XE_CHONLOC", CommandFlags.Modal | CommandFlags.Redraw)]
        [MepMenu(Menus.CHUNG, 430, G, "Chọn lọc nhanh",
            Help = "Lần lượt chọn loại (TatCa/Duong/Chu/Block/Hatch), mẫu layer, màu (số ACI / BYLAYER / BYBLOCK), khoảng chiều dài m (đường), mẫu chữ (chữ), "
                 + "mẫu tên block (block) - Enter = bỏ qua điều kiện; rồi chọn vùng (Enter = cả bản vẽ). Kết quả để sẵn làm tập chọn cho lệnh sau (Move, Erase...) "
                 + "và báo số lượng theo loại/layer.")]
        public static void ChonLoc() => Cad.Run("XE_CHONLOC", () =>
        {
            string loai = Kw("Loại đối tượng", "home.chonloc.loai", "TatCa", "TatCa", "Duong", "Chu", "Block", "Hatch");
            string lay = Ask.Text("Mẫu layer (* ? đại diện, nhiều mẫu cách nhau dấu phẩy; Enter = mọi layer)", "").Trim();
            var layRx = lay.Length > 0 ? Wild(lay, false, true, false) : null;
            int color = AskColor();
            double lmin = 0, lmax = 0;
            Regex txtRx = null, bnRx = null;
            if (loai == "Duong")
            {
                lmin = Ask.Double("Chiều dài nhỏ nhất (m; 0 = không giới hạn)", 0, true);
                lmax = Ask.Double("Chiều dài lớn nhất (m; 0 = không giới hạn)", 0, true);
                if (lmax > 0 && lmin > lmax)
                {
                    double t = lmin; lmin = lmax; lmax = t;
                    Cad.Msg("Đã đổi chỗ: dài từ " + Num(lmin) + " đến " + Num(lmax) + " m.");
                }
            }
            else if (loai == "Chu")
            {
                string s = Ask.Text("Chữ chứa (* ? đại diện; Enter = mọi chữ)", "").Trim();
                if (s.Length > 0) txtRx = Wild(s, true, false, false);
            }
            else if (loai == "Block")
            {
                string s = Ask.Text("Tên block (* ? đại diện, nhiều mẫu cách nhau dấu phẩy; Enter = mọi block)", "").Trim();
                if (s.Length > 0) bnRx = Wild(s, false, true, false);
            }

            string dxf = loai == "Duong" ? "LINE,LWPOLYLINE,POLYLINE,ARC,CIRCLE,SPLINE,ELLIPSE"
                       : loai == "Chu" ? "TEXT,MTEXT"
                       : loai == "Block" ? "INSERT"
                       : loai == "Hatch" ? "HATCH" : null;
            PreparePickfirst();
            var ids = Ask.SelectOrAll("Chọn vùng lọc", dxf == null ? null : Ask.TypeFilter(dxf));
            if (ids.Length == 0) { Cad.Msg("Không có đối tượng nào trong vùng chọn."); return; }

            var keep = new List<ObjectId>();
            var groups = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            using (var tr = Cad.Db.TransactionManager.StartTransaction())
            {
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null || (loai == "Block" && e is Table)) continue;
                    if (layRx != null && !layRx.IsMatch(e.Layer)) continue;
                    if (color != -2 && ColorCode(e) != color) continue;
                    if (loai == "Duong" && (lmin > 0 || lmax > 0))
                    {
                        double len;
                        if (!(e is Curve c) || !TryLength(c, out len)) continue;
                        double m = Settings.ToMeter(len);
                        if (lmin > 0 && m < lmin - 1e-9) continue;
                        if (lmax > 0 && m > lmax + 1e-9) continue;
                    }
                    if (txtRx != null)
                    {
                        string t = e is MText mt ? mt.Text : e is DBText dt ? CleanDbText(dt.TextString) : null;
                        if (t == null || !txtRx.IsMatch(Norm(t, false))) continue;
                    }
                    if (bnRx != null)
                    {
                        var br = e as BlockReference;
                        if (br == null || !bnRx.IsMatch(Norm(Blocks.EffectiveName(tr, br), false))) continue;
                    }
                    keep.Add(id);
                    string key = e.GetRXClass().DxfName + "\u0001" + e.Layer;
                    int n;
                    groups.TryGetValue(key, out n);
                    groups[key] = n + 1;
                }
                tr.Commit();
            }
            if (keep.Count == 0) { Cad.Msg("Không có đối tượng nào thoả điều kiện (đã xét " + ids.Length + ")."); return; }

            Cad.Msg("Loại | Layer | Số lượng");
            int shown = 0;
            foreach (var kv in groups.OrderBy(k => k.Key, Natural.Instance))
            {
                if (shown++ >= MaxPrint) { Cad.Msg("... (" + groups.Count + " nhóm)"); break; }
                var p = kv.Key.Split('\u0001');
                Cad.Msg(p[0] + " | " + p[1] + " | " + kv.Value);
            }
            Cad.Msg("Lọc được " + keep.Count + " / " + ids.Length + " đối tượng.");
            SelectIds(keep);
        });

        // ================================================================== XE_DAUHO

        [CommandMethod("XE_DAUHO", CommandFlags.Modal | CommandFlags.UsePickSet)]
        [MepMenu(Menus.CHUNG, 440, G, "Tìm đầu ống hở",
            Help = "Chọn đường (Line, Polyline, Arc; Enter = cả bản vẽ), nhập dung sai (mm thật), chọn CungLayer/MoiLayer và có coi đầu chạm block (thiết bị) là nối không. "
                 + "Đầu mút không trùng đầu khác và không nằm trên thân đường khác (nối chữ T) được khoanh tròn trên layer XE-DANHDAU, báo số đầu hở theo layer, "
                 + "rồi Tiep/Truoc để zoom từng chỗ. Block quá lớn (khung tên > 200 mm giấy) và xref không tính.")]
        public static void DauHo() => Cad.Run("XE_DAUHO", () =>
        {
            var ids = Ask.SelectOrAll("Chọn đường cần kiểm đầu hở (Line, Polyline, Arc)", Ask.TypeFilter("LINE,LWPOLYLINE,POLYLINE,ARC"));
            if (ids.Length == 0) { Cad.Msg("Không có đường nào."); return; }
            double tolMm = Ask.Double("Dung sai nối (mm thật)", 5, false, false, "home.dauho.dungsai");
            bool sameLayer = Kw("Chỉ coi là nối khi", "home.dauho.layer", "CungLayer", "CungLayer", "MoiLayer") == "CungLayer";
            bool useBlocks = Kw("Coi đầu chạm block (thiết bị) là nối", "home.dauho.block", "Co", "Co", "Khong") == "Co";
            double tol = Settings.Mm(tolMm);
            var sw = Stopwatch.StartNew();

            var curves = new List<CInfo>();
            var prims = new List<Prim>();
            var layerIdx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var blocks = new List<BInfo>();
            int skipped = 0, bigBlocks = 0;
            using (var tr = Cad.Db.TransactionManager.StartTransaction())
            {
                foreach (var id in ids)
                {
                    var c = tr.GetObject(id, OpenMode.ForRead) as Curve;
                    if (c == null) { skipped++; continue; }
                    if (IsMarkLayer(c.Layer)) continue;
                    var tmp = new List<Prim>();
                    double total;
                    if (!BuildPrims(c, curves.Count, tmp, out total)) { skipped++; continue; }
                    var ci = new CInfo { Id = id, Layer = c.Layer, Dxf = c.GetRXClass().DxfName, Total = total };
                    int li;
                    if (!layerIdx.TryGetValue(c.Layer, out li)) layerIdx[c.Layer] = li = layerIdx.Count;
                    ci.L = li;
                    ci.S = c.StartPoint;
                    ci.E = c.EndPoint;
                    bool closed = false;
                    try { closed = c.Closed; } catch { }
                    ci.HasEnds = !closed && total > tol && Dist2d(ci.S, ci.E) > tol;
                    curves.Add(ci);
                    prims.AddRange(tmp);
                }
                if (useBlocks) blocks = ReadBlocks(tr, Cad.Db.CurrentSpaceId, tol, out bigBlocks);
                tr.Commit();
            }
            if (curves.Count == 0) { Cad.Msg("Không có đường hợp lệ nào."); return; }

            // lưới băm không gian cho thân đường
            double cell = ChooseCell(prims, tol);
            var grid = new Grid(cell);
            for (int i = 0; i < prims.Count; i++) grid.AddPrim(i, prims[i], tol);

            // lưới cho block (khung bao thế giới)
            Grid bgrid = null;
            var bAlways = new List<int>();
            if (blocks.Count > 0)
            {
                var sides = blocks.Select(b => Math.Max(b.WMax.X - b.WMin.X, b.WMax.Y - b.WMin.Y)).OrderBy(x => x).ToList();
                bgrid = new Grid(Math.Max(cell, sides[sides.Count / 2]));
                for (int i = 0; i < blocks.Count; i++)
                {
                    var b = blocks[i];
                    if (!bgrid.AddBox(i, b.WMin.X - tol, b.WMin.Y - tol, b.WMax.X + tol, b.WMax.Y + tol)) bAlways.Add(i);
                }
            }

            var open = new List<Hit>();
            int nEnds = 0;
            for (int ci = 0; ci < curves.Count; ci++)
            {
                var cv = curves[ci];
                if (!cv.HasEnds) continue;
                for (int k = 0; k < 2; k++)
                {
                    bool isStart = k == 0;
                    var P = isStart ? cv.S : cv.E;
                    nEnds++;
                    if (EndConnected(P, ci, isStart, cv, curves, prims, grid, tol, sameLayer)) continue;
                    if (useBlocks && TouchBlock(P, blocks, bgrid, bAlways, tol)) continue;
                    var d = Settings.Paper(2);
                    open.Add(new Hit
                    {
                        Text = "Đầu hở (" + (isStart ? "đầu" : "cuối") + ")",
                        Kind = cv.Dxf,
                        Layer = cv.Layer,
                        Pos = P,
                        Min = P - new Vector3d(d, d, 0),
                        Max = P + new Vector3d(d, d, 0),
                        SelId = cv.Id,
                    });
                }
            }
            sw.Stop();
            Cad.Msg("Đã kiểm " + curves.Count + " đường, " + nEnds + " đầu mút, dung sai " + Num(tolMm) + " mm"
                    + (sameLayer ? ", chỉ nối cùng layer" : ", nối mọi layer")
                    + (useBlocks ? ", " + blocks.Count + " block tính là nối" : "") + " (" + sw.ElapsedMilliseconds + " ms).");
            if (skipped > 0) Cad.Msg("Bỏ qua " + skipped + " đối tượng không đọc được hình học.");
            if (bigBlocks > 0) Cad.Msg("Không tính " + bigBlocks + " block quá lớn (cạnh > 200 mm giấy, VD khung tên).");
            if (open.Count == 0) { Cad.Msg("Không có đầu hở nào."); return; }

            double r = Settings.Paper(2);
            Cad.Tx((tr, db, space) =>
            {
                string layer = Layers.DanhDau.Ensure(tr, db);
                foreach (var h in open) Draw.AddCircle(tr, db, space, h.Pos, r, layer);
            });

            SortHits(open, true);
            Cad.Msg("Có " + open.Count + " đầu hở (đã khoanh trên layer " + Layers.DanhDau.Name + "; xoá bằng XE_XOADAU). Theo layer:");
            foreach (var g in open.GroupBy(h => h.Layer, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, Natural.Instance))
                Cad.Msg("  " + g.Key + ": " + g.Count());
            Navigate(open, false);
        });

        // ================================================================== XE_TRUNG

        [CommandMethod("XE_TRUNG", CommandFlags.Modal | CommandFlags.UsePickSet)]
        [MepMenu(Menus.CHUNG, 450, G, "Tìm trùng / chồng",
            Help = "Chọn đối tượng (Enter = cả bản vẽ), nhập dung sai (mm thật). Tìm đường trùng hình (Line/Polyline cùng đỉnh kể cả đảo chiều, Circle, Arc), "
                 + "Line thẳng hàng chồng một phần, block trùng (tên + vị trí + góc + tỷ lệ + thuộc tính), chữ trùng (nội dung + vị trí + cỡ + góc) - đều phải cùng layer. "
                 + "DanhDau = khoanh tròn; XoaTrung = chỉ xoá bản trùng HOÀN TOÀN (giữ bản cũ nhất), phần chồng một phần chỉ khoanh.")]
        public static void Trung() => Cad.Run("XE_TRUNG", () =>
        {
            var ids = Ask.SelectOrAll("Chọn đối tượng cần kiểm trùng", Ask.TypeFilter("LINE,LWPOLYLINE,ARC,CIRCLE,INSERT,TEXT,MTEXT"));
            if (ids.Length == 0) { Cad.Msg("Không có đối tượng nào."); return; }
            double tolMm = Ask.Double("Dung sai trùng (mm thật)", 1, false, false, "home.trung.dungsai");
            double tol = Settings.Mm(tolMm);

            var items = new List<DupItem>();
            using (var tr = Cad.Db.TransactionManager.StartTransaction())
            {
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null || IsMarkLayer(e.Layer)) continue;
                    var it = ReadDup(tr, e);
                    if (it == null) continue;
                    it.Id = id;
                    it.Handle = e.Handle.Value;
                    it.Layer = e.Layer;
                    try
                    {
                        var ex = e.GeometricExtents;
                        it.Min = ex.MinPoint; it.Max = ex.MaxPoint;
                    }
                    catch
                    {
                        it.Min = new Point3d(it.Kx, it.Ky, 0); it.Max = it.Min;
                    }
                    items.Add(it);
                }
                tr.Commit();
            }
            if (items.Count == 0) { Cad.Msg("Không có đối tượng nào để kiểm."); return; }

            // ---- trùng hoàn toàn: chia ô theo (loại, layer) + điểm đại diện, so 3×3 ô lân cận
            var uf = new int[items.Count];
            for (int i = 0; i < uf.Length; i++) uf[i] = i;
            double dcell = Math.Max(4 * tol, 1e-9);
            var buckets = new Dictionary<string, Dictionary<long, List<int>>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                string gk = CatGroup(it.Cat) + "\u0001" + it.Layer;
                Dictionary<long, List<int>> map;
                if (!buckets.TryGetValue(gk, out map)) buckets[gk] = map = new Dictionary<long, List<int>>();
                long k = CellKey(CellIndex(it.Kx, dcell), CellIndex(it.Ky, dcell));
                List<int> l;
                if (!map.TryGetValue(k, out l)) map[k] = l = new List<int>();
                l.Add(i);
            }
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var map = buckets[CatGroup(it.Cat) + "\u0001" + it.Layer];
                int ix = CellIndex(it.Kx, dcell), iy = CellIndex(it.Ky, dcell);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        List<int> l;
                        if (!map.TryGetValue(CellKey(ix + dx, iy + dy), out l)) continue;
                        foreach (int j in l)
                            if (j > i && Find(uf, i) != Find(uf, j) && SameItem(it, items[j], tol)) Union(uf, i, j);
                    }
            }
            var groups = new Dictionary<int, List<int>>();
            for (int i = 0; i < items.Count; i++)
            {
                int r = Find(uf, i);
                List<int> l;
                if (!groups.TryGetValue(r, out l)) groups[r] = l = new List<int>();
                l.Add(i);
            }
            var dupGroups = groups.Values.Where(g => g.Count > 1).ToList();
            var keepIdx = new HashSet<int>();   // bản giữ lại của mỗi nhóm trùng
            var extra = new List<int>();        // bản thừa
            int[] nGroups = new int[3], nExtra = new int[3];
            foreach (var g in dupGroups)
            {
                int k = g.OrderBy(i => items[i].Handle).First(); // giữ bản cũ nhất (handle nhỏ nhất)
                keepIdx.Add(k);
                int cg = CatIndex(items[k].Cat);
                nGroups[cg]++;
                foreach (int i in g) if (i != k) { extra.Add(i); nExtra[cg]++; }
            }
            var extraSet = new HashSet<int>(extra);

            // ---- Line thẳng hàng chồng một phần (cùng layer), bỏ các bản thừa
            var overlaps = FindOverlaps(items, extraSet, tol);

            Cad.Msg("Kết quả kiểm trùng (dung sai " + Num(tolMm) + " mm, " + items.Count + " đối tượng):");
            Cad.Msg("  Đường trùng hoàn toàn (Line/Polyline/Circle/Arc): " + nExtra[0] + " bản thừa trong " + nGroups[0] + " nhóm");
            Cad.Msg("  Block trùng hoàn toàn: " + nExtra[1] + " bản thừa trong " + nGroups[1] + " nhóm");
            Cad.Msg("  Chữ trùng hoàn toàn: " + nExtra[2] + " bản thừa trong " + nGroups[2] + " nhóm");
            Cad.Msg("  Line thẳng hàng chồng một phần: " + overlaps.Count + " cặp");
            if (extra.Count == 0 && overlaps.Count == 0) { Cad.Msg("Không có đối tượng trùng / chồng."); return; }

            // không nhớ lựa chọn xoá: mặc định luôn là DanhDau cho an toàn
            string act = Ask.Keyword("Xử lý", "DanhDau", "DanhDau", "XoaTrung");
            int marks = 0, erased = 0, locked = 0;
            double minR = Settings.Paper(2);
            Cad.Tx((tr, db, space) =>
            {
                string layer = Layers.DanhDau.Ensure(tr, db);
                if (act == "XoaTrung")
                {
                    var lockedLayers = LockedLayers(tr, db);
                    foreach (int i in extra)
                    {
                        var it = items[i];
                        if (lockedLayers.Contains(it.Layer)) { locked++; continue; }
                        var e = tr.GetObject(it.Id, OpenMode.ForWrite) as Entity;
                        if (e == null || e.IsErased) continue;
                        e.Erase();
                        erased++;
                    }
                }
                else
                {
                    foreach (int k in keepIdx)
                    {
                        var it = items[k];
                        var c = Geo.Mid(it.Min, it.Max);
                        double r = Math.Max(Dist2d(it.Min, it.Max) / 2 * 1.15, minR);
                        Draw.AddCircle(tr, db, space, c, r, layer);
                        marks++;
                    }
                }
                foreach (var o in overlaps)
                {
                    Draw.AddCircle(tr, db, space, o.Mid, Math.Max(o.Len / 2 * 1.1, minR), layer);
                    marks++;
                }
            });
            if (erased > 0) Cad.Msg("Đã xoá " + erased + " bản trùng hoàn toàn (giữ lại 1 bản mỗi nhóm).");
            if (locked > 0) Cad.Msg("Không xoá " + locked + " bản trùng trên layer khoá.");
            if (marks > 0) Cad.Msg("Đã khoanh " + marks + " chỗ trên layer " + Layers.DanhDau.Name + " (xoá dấu bằng XE_XOADAU).");
        });

        // ================================================================== XE_XOADAU

        [CommandMethod("XE_XOADAU", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 460, G, "Xoá dấu kiểm",
            Help = "Xoá mọi đối tượng trên layer XE-DANHDAU (vòng khoanh của XE_TIMCHU, XE_TIMBLOCK, XE_DAUHO, XE_TRUNG) trong không gian hiện hành và Model, "
                 + "kể cả khi layer đang khoá.")]
        public static void XoaDau() => Cad.Run("XE_XOADAU", () =>
        {
            int n = Cad.Tx((tr, db, space) =>
            {
                int c = EraseMarks(tr, space);
                var ms = SymbolUtilityServices.GetBlockModelSpaceId(db);
                if (space.ObjectId != ms) c += EraseMarks(tr, (BlockTableRecord)tr.GetObject(ms, OpenMode.ForRead));
                return c;
            });
            Cad.Msg(n > 0 ? "Đã xoá " + n + " dấu kiểm (layer " + Layers.DanhDau.Name + ")." : "Không có dấu kiểm nào (layer " + Layers.DanhDau.Name + ").");
        });

        // ================================================================== KẾT QUẢ + ĐIỀU HƯỚNG

        sealed class Hit
        {
            public string Text, Kind, Layer;
            public Point3d Pos;        // WCS
            public Point3d Min, Max;   // khung bao WCS (để zoom, khoanh)
            public ObjectId SelId;     // đối tượng để chọn / tô sáng (thuộc tính -> block chứa nó)
            public double Ux, Uy;      // toạ độ UCS để sắp xếp
        }

        static void TextHit(List<Hit> hits, Regex rx, bool noAccent, string text, string kind, string layer, Point3d pos, Entity extEnt, ObjectId selId, double h)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            if (!rx.IsMatch(Norm(text, noAccent))) return;
            var hit = new Hit { Text = OneLine(text), Kind = kind, Layer = layer, Pos = pos, SelId = selId };
            SetExt(hit, extEnt, pos, h);
            hits.Add(hit);
        }

        static void SetExt(Hit hit, Entity e, Point3d pos, double h)
        {
            try
            {
                var ex = e.GeometricExtents;
                hit.Min = ex.MinPoint;
                hit.Max = ex.MaxPoint;
                return;
            }
            catch { /* thuộc tính ẩn, chữ rỗng... không có khung bao */ }
            if (!(h > 0)) h = Settings.TextHeight;
            hit.Min = pos - new Vector3d(h, h, 0);
            hit.Max = pos + new Vector3d(h, h, 0);
        }

        /// <summary>Sắp xếp theo UCS: từ trên xuống, trái sang phải (byLayer: gom theo layer trước).</summary>
        static void SortHits(List<Hit> hits, bool byLayer = false)
        {
            var toUcs = Cad.Ed.CurrentUserCoordinateSystem.Inverse();
            foreach (var h in hits)
            {
                var u = h.Pos.TransformBy(toUcs);
                h.Ux = Math.Round(u.X, 6);
                h.Uy = Math.Round(u.Y, 6);
            }
            var sorted = byLayer
                ? hits.OrderBy(h => h.Layer, Natural.Instance).ThenByDescending(h => h.Uy).ThenBy(h => h.Ux).ToList()
                : hits.OrderByDescending(h => h.Uy).ThenBy(h => h.Ux).ToList();
            hits.Clear();
            hits.AddRange(sorted);
        }

        static string Describe(Hit h)
            => "\"" + Cut(h.Text, 80) + "\" | " + h.Kind + " | " + h.Layer + " | X=" + Num(h.Pos.X) + " Y=" + Num(h.Pos.Y);

        static void PrintHits(List<Hit> hits, string title)
        {
            Cad.Msg(title);
            Cad.Msg("STT | Nội dung | Loại | Layer | Toạ độ (WCS)");
            for (int i = 0; i < hits.Count; i++)
            {
                if (i >= MaxPrint) { Cad.Msg("... còn " + (hits.Count - MaxPrint) + " kết quả (xem bằng Tiep/Truoc)."); break; }
                Cad.Msg((i + 1) + " | " + Describe(hits[i]));
            }
        }

        /// <summary>
        /// Vòng điều hướng: Tiep/Truoc zoom tới từng kết quả (vòng lại khi hết), ChonHet để sẵn tập chọn rồi kết thúc,
        /// DanhDau khoanh tròn mọi kết quả, Xong / Esc kết thúc.
        /// </summary>
        static void Navigate(List<Hit> hits, bool full)
        {
            if (hits.Count == 0) return;
            var kws = full ? new[] { "Tiep", "Truoc", "ChonHet", "DanhDau", "Xong" } : new[] { "Tiep", "Truoc", "Xong" };
            int cur = -1;
            bool marked = false;
            ObjectId lit = ObjectId.Null;
            _zoomWarned = false;
            try
            {
                while (true)
                {
                    string k;
                    try { k = Ask.Keyword("Xem kết quả (" + hits.Count + ")", "Tiep", kws); }
                    catch (CancelException) { break; }
                    if (k == "Xong") break;
                    if (k == "Tiep" || k == "Truoc")
                    {
                        bool wrap;
                        if (k == "Tiep") { wrap = cur + 1 >= hits.Count && cur >= 0; cur = cur + 1 >= hits.Count ? 0 : cur + 1; }
                        else { wrap = cur - 1 < 0 && cur >= 0; cur = cur - 1 < 0 ? hits.Count - 1 : cur - 1; }
                        var h = hits[cur];
                        ZoomTo(h.Min, h.Max);
                        Highlight(ref lit, h.SelId);
                        Cad.Msg("[" + (cur + 1) + "/" + hits.Count + "] " + Describe(h) + (wrap ? "  (vòng lại)" : ""));
                    }
                    else if (k == "DanhDau")
                    {
                        if (marked) { Cad.Msg("Đã khoanh rồi."); continue; }
                        MarkHits(hits);
                        marked = true;
                    }
                    else if (k == "ChonHet")
                    {
                        Highlight(ref lit, ObjectId.Null);
                        SelectIds(hits.Select(h => h.SelId));
                        break;
                    }
                }
            }
            finally
            {
                Highlight(ref lit, ObjectId.Null);
            }
        }

        static void MarkHits(List<Hit> hits)
        {
            double minR = Settings.Paper(2);
            Cad.Tx((tr, db, space) =>
            {
                string layer = Layers.DanhDau.Ensure(tr, db);
                foreach (var h in hits)
                {
                    var c = Geo.Mid(h.Min, h.Max);
                    double r = Math.Max(Dist2d(h.Min, h.Max) / 2 * 1.15, minR);
                    Draw.AddCircle(tr, db, space, c, r, layer);
                }
            });
            Cad.Msg("Đã khoanh " + hits.Count + " kết quả trên layer " + Layers.DanhDau.Name + " (xoá bằng XE_XOADAU).");
        }

        /// <summary>Tập chọn X-MEP để sẵn lần trước (để lần chạy lệnh tìm sau không vô tình chỉ tìm trong tập đó).</summary>
        static HashSet<ObjectId> _ownPickfirst;

        /// <summary>
        /// Gọi trước Ask.SelectOrAll ở lệnh có CommandFlags.Redraw (lệnh đó giữ tập chọn sẵn và GetSelection dùng luôn):
        /// tập chọn sẵn do chính lệnh tìm để lại -> bỏ (Enter = cả bản vẽ như thường);
        /// tập người dùng tự chọn trước -> giữ và báo là chỉ xét trong tập đó.
        /// </summary>
        static void PreparePickfirst()
        {
            try
            {
                var r = Cad.Ed.SelectImplied();
                if (r.Status != PromptStatus.OK || r.Value == null || r.Value.Count == 0) { _ownPickfirst = null; return; }
                var cur = r.Value.GetObjectIds();
                if (_ownPickfirst != null && cur.Length == _ownPickfirst.Count && cur.All(_ownPickfirst.Contains))
                {
                    Cad.Ed.SetImpliedSelection(new ObjectId[0]);
                    _ownPickfirst = null;
                    return;
                }
                Cad.Msg("Đang có " + cur.Length + " đối tượng chọn sẵn - lệnh chỉ xét trong tập này (bỏ chọn bằng Esc rồi chạy lại để xét cả bản vẽ).");
            }
            catch { }
        }

        /// <summary>Để sẵn tập chọn sau khi lệnh kết thúc (lệnh cần CommandFlags.Redraw).</summary>
        static void SelectIds(IEnumerable<ObjectId> ids)
        {
            var arr = ids.Where(i => !i.IsNull && !i.IsErased).Distinct().ToArray();
            if (arr.Length == 0) { Cad.Msg("Không có đối tượng để chọn."); return; }
            try
            {
                Cad.Ed.SetImpliedSelection(arr);
                _ownPickfirst = new HashSet<ObjectId>(arr);
                Cad.Msg("Đã chọn sẵn " + arr.Length + " đối tượng - gõ lệnh tiếp theo (Move, Copy, Erase, Properties...) để dùng ngay.");
            }
            catch (System.Exception ex)
            {
                Cad.Msg("Không để sẵn được tập chọn: " + ex.Message);
            }
        }

        static bool _zoomWarned;

        /// <summary>
        /// Zoom khung nhìn hiện hành tới khung bao (WCS): tâm = tâm khung bao, chiều cao = max(3 × cỡ khung bao, 60 mm giấy).
        /// Dùng Editor.GetCurrentView/SetCurrentView (không COM) - chạy được cả accoreconsole.
        /// </summary>
        static void ZoomTo(Point3d min, Point3d max)
        {
            try
            {
                var ed = Cad.Ed;
                using (var v = ed.GetCurrentView())
                {
                    var dcsToWcs = Matrix3d.Rotation(-v.ViewTwist, v.ViewDirection, v.Target)
                                   * Matrix3d.Displacement(v.Target - Point3d.Origin)
                                   * Matrix3d.PlaneToWorld(v.ViewDirection);
                    var toDcs = dcsToWcs.Inverse();
                    double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
                    for (int i = 0; i < 8; i++)
                    {
                        var p = new Point3d((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z).TransformBy(toDcs);
                        x0 = Math.Min(x0, p.X); x1 = Math.Max(x1, p.X);
                        y0 = Math.Min(y0, p.Y); y1 = Math.Max(y1, p.Y);
                    }
                    double w = x1 - x0, h = y1 - y0;
                    double aspect = v.Height > 1e-12 && v.Width > 1e-12 ? v.Width / v.Height : 1.6;
                    double H = Math.Max(Math.Max(3 * h, 3 * w / aspect), Settings.Paper(60));
                    v.CenterPoint = new Point2d((x0 + x1) / 2, (y0 + y1) / 2);
                    v.Height = H;
                    v.Width = H * aspect;
                    ed.SetCurrentView(v);
                }
            }
            catch (System.Exception ex)
            {
                if (!_zoomWarned) { _zoomWarned = true; Cad.Msg("(Không zoom được: " + ex.Message + ")"); }
            }
        }

        /// <summary>Tô sáng đối tượng đang xem (bỏ tô cái trước). Không làm gì trong accoreconsole.</summary>
        static void Highlight(ref ObjectId lit, ObjectId id)
        {
            if (Env.IsConsole) { lit = id; return; }
            if (lit == id) return;
            SetLit(lit, false);
            lit = id;
            SetLit(lit, true);
        }

        static void SetLit(ObjectId id, bool on)
        {
            if (id.IsNull || id.IsErased) return;
            try
            {
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e != null) { if (on) e.Highlight(); else e.Unhighlight(); }
                    tr.Commit();
                }
            }
            catch { }
        }

        // ================================================================== SO KHỚP CHỮ

        /// <summary>
        /// Mẫu đại diện * ? -> Regex khớp TOÀN chuỗi, không phân biệt hoa thường.
        /// containsIfPlain: mẫu không có * ? thì tìm chuỗi con. list: nhiều mẫu cách nhau dấu phẩy.
        /// keepSpaces: không cắt khoảng trắng 2 đầu mẫu.
        /// </summary>
        static Regex Wild(string pat, bool containsIfPlain, bool list, bool noAccent, bool keepSpaces = false)
        {
            var alts = list ? pat.Split(',') : new[] { pat };
            var parts = new List<string>();
            foreach (var a0 in alts)
            {
                var a = Norm(keepSpaces ? a0 : a0.Trim(), noAccent);
                if (a.Length == 0) continue;
                if (containsIfPlain && a.IndexOf('*') < 0 && a.IndexOf('?') < 0) a = "*" + a + "*";
                var sb = new StringBuilder();
                char prev = '\0';
                foreach (char ch in a)
                {
                    if (ch == '*') { if (prev != '*') sb.Append("[\\s\\S]*"); }
                    else if (ch == '?') sb.Append("[\\s\\S]");
                    else sb.Append(Regex.Escape(ch.ToString()));
                    prev = ch;
                }
                parts.Add(sb.ToString());
            }
            if (parts.Count == 0) parts.Add("[\\s\\S]*");
            return new Regex("^(?:" + string.Join("|", parts) + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        /// <summary>Chuẩn hoá chữ để so: xuống dòng/tab -> dấu cách, dựng sẵn dấu (NFC); noAccent: bỏ dấu tiếng Việt, Đ -> D.</summary>
        static string Norm(string s, bool noAccent)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ');
            try { s = s.Normalize(NormalizationForm.FormC); } catch { }
            return noAccent ? BoDau(s) : s;
        }

        static string BoDau(string s)
        {
            string d;
            try { d = s.Normalize(NormalizationForm.FormD); } catch { d = s; }
            var sb = new StringBuilder(d.Length);
            foreach (char ch in d)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
                if (ch == 'đ') sb.Append('d');
                else if (ch == 'Đ') sb.Append('D');
                else sb.Append(ch);
            }
            try { return sb.ToString().Normalize(NormalizationForm.FormC); } catch { return sb.ToString(); }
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

        /// <summary>Chữ ghi đè của Dim (thay &lt;&gt; bằng số đo, bỏ mã định dạng). Không ghi đè -> null.</summary>
        static string DimOverride(Dimension d)
        {
            string o;
            try { o = d.DimensionText; } catch { return null; }
            if (string.IsNullOrWhiteSpace(o) || o.Trim() == "<>") return null;
            string s = o;
            if (s.IndexOf("<>", StringComparison.Ordinal) >= 0)
            {
                string meas = "";
                try
                {
                    int dec = Math.Max(0, Math.Min(8, d.Dimdec));
                    meas = Math.Round(d.Measurement, dec).ToString("0.########", IC);
                }
                catch { }
                s = s.Replace("<>", meas);
            }
            return StripMText(s);
        }

        static string StripMText(string s)
        {
            if (s.IndexOf('\\') < 0 && s.IndexOf('{') < 0) return s;
            try
            {
                using (var m = new MText())
                {
                    m.Contents = s;
                    return m.Text;
                }
            }
            catch { return s; }
        }

        static Point3d SafeTextPos(Dimension d)
        {
            try { return d.TextPosition; } catch { return Point3d.Origin; }
        }

        static double SafeDimTextH(Dimension d)
        {
            try { return d.Dimtxt * (d.Dimscale > 0 ? d.Dimscale : 1); } catch { return Settings.TextHeight; }
        }

        /// <summary>Điểm chèn chữ người dùng thấy: căn trái-chân dùng Position, kiểu căn khác dùng AlignmentPoint.</summary>
        static Point3d TextPoint(DBText t)
        {
            bool basic = t.HorizontalMode == TextHorizontalMode.TextLeft && t.VerticalMode == TextVerticalMode.TextBase;
            if (basic || t.HorizontalMode == TextHorizontalMode.TextAlign || t.HorizontalMode == TextHorizontalMode.TextFit) return t.Position;
            return t.AlignmentPoint;
        }

        static string OneLine(string s)
        {
            if (s == null) return "";
            var parts = s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            return string.Join(" ", parts.Select(x => x.Trim()).Where(x => x.Length > 0));
        }

        static string Cut(string s, int n) => s == null ? "" : s.Length <= n ? s : s.Substring(0, n - 3) + "...";

        static string Num(double v) => Math.Round(v, 3).ToString("0.###", IC);

        // ================================================================== HỎI

        /// <summary>Hỏi từ khoá có nhớ lần trước (Settings "nho." + key).</summary>
        static string Kw(string msg, string key, string def, params string[] kws)
        {
            var d = Settings.Get("nho." + key, def);
            int i = Array.FindIndex(kws, k => string.Equals(k, d, StringComparison.OrdinalIgnoreCase));
            d = i >= 0 ? kws[i] : def;
            var v = Ask.Keyword(msg, d, kws);
            Settings.Set("nho." + key, v);
            return v;
        }

        /// <summary>Màu: -2 = mọi màu; 0 = ByBlock; 256 = ByLayer; 1-255 = ACI.</summary>
        static int AskColor()
        {
            while (true)
            {
                var s = Ask.Text("Màu: số ACI 1-255 / BYLAYER / BYBLOCK (Enter = mọi màu)", "").Trim();
                if (s.Length == 0) return -2;
                var u = s.ToUpperInvariant();
                if (u == "BYLAYER" || u == "BL" || u == "256") return 256;
                if (u == "BYBLOCK" || u == "BB" || u == "0") return 0;
                int v;
                if (int.TryParse(s, NumberStyles.Integer, IC, out v) && v >= 1 && v <= 255) return v;
                Cad.Msg("Màu không hợp lệ: " + s + " (gõ số 1-255, BYLAYER hoặc BYBLOCK).");
            }
        }

        static int ColorCode(Entity e)
        {
            var c = e.Color;
            if (c.IsByLayer) return 256;
            if (c.IsByBlock) return 0;
            if (c.IsByAci) return c.ColorIndex;
            return -1; // màu thật (RGB) / màu sách
        }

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

        static bool IsMarkLayer(string layer) => string.Equals(layer, Layers.DanhDau.Name, StringComparison.OrdinalIgnoreCase);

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

        static int EraseMarks(Transaction tr, BlockTableRecord btr)
        {
            var list = new List<ObjectId>();
            foreach (ObjectId id in btr)
            {
                var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (e != null && IsMarkLayer(e.Layer)) list.Add(id);
            }
            foreach (var id in list)
            {
                // forceOpenOnLockedLayer: xoá được cả khi layer dấu kiểm đang khoá
                var e = (Entity)tr.GetObject(id, OpenMode.ForWrite, false, true);
                e.Erase();
            }
            return list.Count;
        }

        // ================================================================== HÌNH HỌC CHUNG

        static double Dist2d(Point3d a, Point3d b)
        {
            double dx = a.X - b.X, dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        static double Hyp(double x, double y) => Math.Sqrt(x * x + y * y);

        static double Norm2Pi(double a)
        {
            const double T = Math.PI * 2;
            a %= T;
            if (a < 0) a += T;
            return a;
        }

        static double SegDist(double px, double py, double ax, double ay, double bx, double by)
        {
            double dx = bx - ax, dy = by - ay, l2 = dx * dx + dy * dy;
            double t = l2 < 1e-24 ? 0 : ((px - ax) * dx + (py - ay) * dy) / l2;
            if (t < 0) t = 0; else if (t > 1) t = 1;
            double qx = ax + t * dx - px, qy = ay + t * dy - py;
            return Math.Sqrt(qx * qx + qy * qy);
        }

        static int CellIndex(double v, double cell)
        {
            double f = Math.Floor(v / cell);
            if (f > 2e9) f = 2e9;
            if (f < -2e9) f = -2e9;
            return (int)f;
        }

        static long CellKey(int ix, int iy) => ((long)ix << 32) | (uint)iy;

        /// <summary>Đoạn thẳng hoặc cung (mặt phẳng XY, WCS) - phần tử thân đường để đo khoảng cách.</summary>
        sealed class Prim
        {
            public int Owner;
            public bool IsArc;
            public double Ax, Ay, Bx, By;        // 2 đầu
            public double Cx, Cy, R, A0, Sw;     // cung: tâm, bán kính, góc đầu, góc quét ngược chiều kim đồng hồ (> 0)
            public double D0, D1;                // vị trí dọc đường (tính từ đầu đường)

            public double Length => IsArc ? R * Sw : Hyp(Bx - Ax, By - Ay);

            public void At(double t, out double x, out double y)
            {
                if (IsArc)
                {
                    double a = A0 + Sw * t;
                    x = Cx + R * Math.Cos(a);
                    y = Cy + R * Math.Sin(a);
                }
                else
                {
                    x = Ax + (Bx - Ax) * t;
                    y = Ay + (By - Ay) * t;
                }
            }

            public double Dist(double px, double py)
            {
                if (!IsArc) return SegDist(px, py, Ax, Ay, Bx, By);
                double dx = px - Cx, dy = py - Cy;
                if (Norm2Pi(Math.Atan2(dy, dx) - A0) <= Sw + 1e-12) return Math.Abs(Hyp(dx, dy) - R);
                return Math.Min(Hyp(px - Ax, py - Ay), Hyp(px - Bx, py - By));
            }
        }

        /// <summary>Cung qua 3 điểm a, m, b (XY). Thẳng hàng -> null.</summary>
        static Prim ArcFrom3(Point3d a, Point3d m, Point3d b)
        {
            double bx = m.X - a.X, by = m.Y - a.Y, cx = b.X - a.X, cy = b.Y - a.Y;
            double chord = Hyp(cx, cy);
            if (chord < 1e-12) return null;
            double cross = bx * cy - by * cx;
            if (Math.Abs(cross) / chord <= 1e-9 * Math.Max(1.0, chord)) return null;
            double d = 2 * cross, b2 = bx * bx + by * by, c2 = cx * cx + cy * cy;
            double ux = (cy * b2 - by * c2) / d, uy = (bx * c2 - cx * b2) / d;
            var p = new Prim { IsArc = true, Ax = a.X, Ay = a.Y, Bx = b.X, By = b.Y, Cx = a.X + ux, Cy = a.Y + uy, R = Hyp(ux, uy) };
            double a0 = Math.Atan2(a.Y - p.Cy, a.X - p.Cx), a1 = Math.Atan2(b.Y - p.Cy, b.X - p.Cx), am = Math.Atan2(m.Y - p.Cy, m.X - p.Cx);
            double s01 = Norm2Pi(a1 - a0), sm = Norm2Pi(am - a0);
            if (sm <= s01) { p.A0 = a0; p.Sw = s01; }
            else { p.A0 = a1; p.Sw = Math.PI * 2 - s01; }
            return p;
        }

        static void Piece(List<Prim> list, int owner, Point3d a, Point3d b, Point3d? mid, ref double cum)
        {
            Prim p = mid.HasValue ? ArcFrom3(a, mid.Value, b) : null;
            if (p == null) p = new Prim { Ax = a.X, Ay = a.Y, Bx = b.X, By = b.Y };
            p.Owner = owner;
            double len = p.Length;
            p.D0 = cum;
            cum += len;
            p.D1 = cum;
            if (len > 1e-12) list.Add(p);
        }

        /// <summary>Tách đường thành các đoạn thẳng/cung (WCS, chiếu XY). total = tổng chiều dài.</summary>
        static bool BuildPrims(Curve c, int owner, List<Prim> list, out double total)
        {
            total = 0;
            double cum = 0;
            try
            {
                if (c is Line l) Piece(list, owner, l.StartPoint, l.EndPoint, null, ref cum);
                else if (c is Polyline pl)
                {
                    int n = pl.NumberOfVertices;
                    if (n < 2) return false;
                    int segs = pl.Closed ? n : n - 1;
                    for (int i = 0; i < segs; i++)
                    {
                        var a = pl.GetPoint3dAt(i);
                        var b = pl.GetPoint3dAt((i + 1) % n);
                        Point3d? m = null;
                        if (Math.Abs(pl.GetBulgeAt(i)) > 1e-9 && a.DistanceTo(b) > 1e-12) m = pl.GetPointAtParameter(i + 0.5);
                        Piece(list, owner, a, b, m, ref cum);
                    }
                }
                else if (c is Arc arc)
                    Piece(list, owner, arc.StartPoint, arc.EndPoint, arc.GetPointAtParameter((arc.StartParam + arc.EndParam) / 2), ref cum);
                else
                {
                    // Polyline2d / Polyline3d: theo tham số (mỗi đỉnh 1 đơn vị), đoạn cong nhận ra qua điểm giữa
                    double sp = c.StartParam, ep = c.EndParam;
                    if (!(ep > sp)) return false;
                    int i0 = (int)Math.Floor(sp), i1 = (int)Math.Ceiling(ep);
                    if (i1 - i0 > 200000) return false;
                    for (int i = i0; i < i1; i++)
                    {
                        double t0 = Math.Max(i, sp), t1 = Math.Min(i + 1, ep);
                        if (t1 - t0 < 1e-12) continue;
                        Piece(list, owner, c.GetPointAtParameter(t0), c.GetPointAtParameter(t1), c.GetPointAtParameter((t0 + t1) / 2), ref cum);
                    }
                }
            }
            catch { return false; }
            total = cum;
            return list.Count > 0;
        }

        /// <summary>Lưới băm không gian: ô vuông cạnh Cell -> danh sách chỉ số phần tử.</summary>
        sealed class Grid
        {
            public readonly double Cell;
            readonly Dictionary<long, List<int>> _map = new Dictionary<long, List<int>>();
            static readonly List<int> Empty = new List<int>();

            public Grid(double cell) { Cell = cell > 0 ? cell : 1.0; }

            public IEnumerable<List<int>> Lists => _map.Values;

            /// <summary>Thêm idx vào mọi ô chạm hộp. Hộp quá lớn (&gt; 1 triệu ô) -> false, không thêm.</summary>
            public bool AddBox(int idx, double x0, double y0, double x1, double y1)
            {
                int ix0 = CellIndex(x0, Cell), ix1 = CellIndex(x1, Cell), iy0 = CellIndex(y0, Cell), iy1 = CellIndex(y1, Cell);
                if ((long)(ix1 - ix0 + 1) * (iy1 - iy0 + 1) > 1000000) return false;
                for (int ix = ix0; ix <= ix1; ix++)
                    for (int iy = iy0; iy <= iy1; iy++)
                    {
                        long k = CellKey(ix, iy);
                        List<int> l;
                        if (!_map.TryGetValue(k, out l)) _map[k] = l = new List<int>(4);
                        // phần tử thêm theo thứ tự chỉ số tăng dần -> chỉ cần so phần tử cuối để khỏi trùng
                        if (l.Count == 0 || l[l.Count - 1] != idx) l.Add(idx);
                    }
                return true;
            }

            /// <summary>
            /// Thêm phần tử thân đường: lấy mẫu dọc đường bước Cell/2, mỗi mẫu phủ hộp ±(tol + bước/2)
            /// -> mọi điểm cách đường ≤ tol chắc chắn nằm trong 1 ô có chứa đường.
            /// </summary>
            public void AddPrim(int idx, Prim p, double tol)
            {
                double step = Cell / 2;
                int n = Math.Max(1, (int)Math.Ceiling(p.Length / step));
                double e = tol + step / 2 + Cell * 1e-9;
                for (int k = 0; k <= n; k++)
                {
                    double x, y;
                    p.At((double)k / n, out x, out y);
                    AddBox(idx, x - e, y - e, x + e, y + e);
                }
            }

            public List<int> At(double x, double y)
            {
                List<int> l;
                return _map.TryGetValue(CellKey(CellIndex(x, Cell), CellIndex(y, Cell)), out l) ? l : Empty;
            }
        }

        /// <summary>Cạnh ô lưới: trung vị chiều dài phần tử (≥ 4 dung sai), nới ra nếu số mẫu quá nhiều.</summary>
        static double ChooseCell(List<Prim> prims, double tol)
        {
            if (prims.Count == 0) return Math.Max(4 * tol, 1.0);
            var lens = prims.Select(p => p.Length).OrderBy(x => x).ToList();
            double c = Math.Max(lens[lens.Count / 2], 4 * tol);
            double maxAbs = 0;
            foreach (var p in prims)
                maxAbs = Math.Max(maxAbs, Math.Max(Math.Max(Math.Abs(p.Ax), Math.Abs(p.Ay)), Math.Max(Math.Abs(p.Bx), Math.Abs(p.By))) + (p.IsArc ? 2 * p.R : 0));
            c = Math.Max(c, maxAbs / 1e9);
            if (!(c > 0)) c = 1.0;
            double est = 0;
            foreach (var p in prims) est += p.Length / (c / 2) + 1;
            if (est > 3e6) c *= est / 3e6;
            return c;
        }

        // ================================================================== ĐẦU HỞ

        sealed class CInfo
        {
            public ObjectId Id;
            public string Layer, Dxf;
            public int L;
            public Point3d S, E;
            public double Total;
            public bool HasEnds;
        }

        sealed class BInfo
        {
            public Point3d WMin, WMax;     // khung bao WCS
            public Point3d LMin, LMax;     // khung bao trong hệ toạ độ của block
            public Matrix3d Inv;           // WCS -> block
            public double TolL, Z;
        }

        static bool EndConnected(Point3d P, int ci, bool isStart, CInfo cv, List<CInfo> curves, List<Prim> prims, Grid grid, double tol, bool sameLayer)
        {
            foreach (int pi in grid.At(P.X, P.Y))
            {
                var p = prims[pi];
                if (p.Owner == ci)
                {
                    // chính đường đó: bỏ phần kề đầu mút đang xét (trong 2 dung sai dọc đường)
                    if (isStart ? p.D0 <= 2 * tol : p.D1 >= cv.Total - 2 * tol) continue;
                }
                else if (sameLayer && curves[p.Owner].L != cv.L) continue;
                if (p.Dist(P.X, P.Y) <= tol) return true;
            }
            return false;
        }

        static bool TouchBlock(Point3d P, List<BInfo> blocks, Grid bgrid, List<int> always, double tol)
        {
            if (blocks.Count == 0) return false;
            foreach (int bi in bgrid.At(P.X, P.Y)) if (InBlock(P, blocks[bi], tol)) return true;
            foreach (int bi in always) if (InBlock(P, blocks[bi], tol)) return true;
            return false;
        }

        static bool InBlock(Point3d P, BInfo b, double tol)
        {
            if (P.X < b.WMin.X - tol || P.X > b.WMax.X + tol || P.Y < b.WMin.Y - tol || P.Y > b.WMax.Y + tol) return false;
            var q = new Point3d(P.X, P.Y, b.Z).TransformBy(b.Inv);
            return q.X >= b.LMin.X - b.TolL && q.X <= b.LMax.X + b.TolL && q.Y >= b.LMin.Y - b.TolL && q.Y <= b.LMax.Y + b.TolL;
        }

        /// <summary>Block trong không gian hiện hành (bỏ xref, bảng, block nghiêng 3D, block quá lớn như khung tên).</summary>
        static List<BInfo> ReadBlocks(Transaction tr, ObjectId spaceId, double tol, out int big)
        {
            big = 0;
            var res = new List<BInfo>();
            var space = (BlockTableRecord)tr.GetObject(spaceId, OpenMode.ForRead);
            var brClass = RXObject.GetClass(typeof(BlockReference));
            var cache = new Dictionary<ObjectId, Extents3d?>();
            double maxSide = Settings.Paper(200);
            foreach (ObjectId id in space)
            {
                if (!id.ObjectClass.IsDerivedFrom(brClass)) continue;
                var br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                if (br == null || br is Table || IsMarkLayer(br.Layer)) continue;
                if (!br.Normal.IsParallelTo(Vector3d.ZAxis)) continue;
                var btr = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                if (btr.IsFromExternalReference || btr.IsFromOverlayReference || btr.IsLayout) continue;
                Extents3d wext;
                try { wext = br.GeometricExtents; } catch { continue; }
                if (Math.Max(wext.MaxPoint.X - wext.MinPoint.X, wext.MaxPoint.Y - wext.MinPoint.Y) > maxSide) { big++; continue; }
                var lext = LocalExtents(tr, btr, cache);
                if (!lext.HasValue) continue;
                Matrix3d inv;
                try { inv = br.BlockTransform.Inverse(); } catch { continue; }
                var sc = br.ScaleFactors;
                double s = Math.Min(Math.Abs(sc.X), Math.Abs(sc.Y));
                if (s < 1e-12) continue;
                res.Add(new BInfo { WMin = wext.MinPoint, WMax = wext.MaxPoint, LMin = lext.Value.MinPoint, LMax = lext.Value.MaxPoint, Inv = inv, TolL = tol / s, Z = br.Position.Z });
            }
            return res;
        }

        static Extents3d? LocalExtents(Transaction tr, BlockTableRecord btr, Dictionary<ObjectId, Extents3d?> cache)
        {
            Extents3d? r;
            if (cache.TryGetValue(btr.ObjectId, out r)) return r;
            Extents3d acc = new Extents3d();
            bool any = false;
            foreach (ObjectId id in btr)
            {
                var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (e == null || e is AttributeDefinition || !e.Visible) continue;
                try
                {
                    var ex = e.GeometricExtents;
                    if (!any) { acc = ex; any = true; } else acc.AddExtents(ex);
                }
                catch { }
            }
            r = any ? acc : (Extents3d?)null;
            cache[btr.ObjectId] = r;
            return r;
        }

        // ================================================================== TRÙNG / CHỒNG

        /// <summary>Loại: 0 Line/LWPolyline, 1 Circle, 2 Arc, 3 Block, 4 Text, 5 MText.</summary>
        sealed class DupItem
        {
            public ObjectId Id;
            public long Handle;
            public int Cat;
            public string Layer;
            public double Kx, Ky;              // điểm đại diện để chia ô
            public Point3d Min, Max;
            public Point2d[] V;
            public double[] B;
            public bool Closed, IsLine;
            public Point3d C, S, E, M;
            public double R, Rot, H;
            public Scale3d Sc;
            public string Name, Extra;
        }

        sealed class Overlap
        {
            public Point3d Mid;
            public double Len;
        }

        static string CatGroup(int cat) => cat <= 2 ? "C" + cat : cat == 3 ? "B" : "T" + cat;

        static int CatIndex(int cat) => cat <= 2 ? 0 : cat == 3 ? 1 : 2;

        static DupItem ReadDup(Transaction tr, Entity e)
        {
            try
            {
                if (e is Line l)
                {
                    var it = new DupItem { Cat = 0, IsLine = true, S = l.StartPoint, E = l.EndPoint };
                    it.V = new[] { new Point2d(l.StartPoint.X, l.StartPoint.Y), new Point2d(l.EndPoint.X, l.EndPoint.Y) };
                    it.B = new double[2];
                    Centroid(it);
                    return it;
                }
                if (e is Polyline pl)
                {
                    int n = pl.NumberOfVertices;
                    if (n < 2) return null;
                    double sgn = pl.Normal.Z < 0 ? -1 : 1; // bulge nhìn từ trên xuống (WCS)
                    var it = new DupItem { Cat = 0, Closed = pl.Closed, V = new Point2d[n], B = new double[n] };
                    for (int i = 0; i < n; i++)
                    {
                        var p = pl.GetPoint3dAt(i);
                        it.V[i] = new Point2d(p.X, p.Y);
                        it.B[i] = pl.GetBulgeAt(i) * sgn;
                    }
                    Centroid(it);
                    return it;
                }
                if (e is Circle c)
                    return new DupItem { Cat = 1, C = c.Center, R = c.Radius, Kx = c.Center.X, Ky = c.Center.Y };
                if (e is Arc a)
                {
                    var m = a.GetPointAtParameter((a.StartParam + a.EndParam) / 2);
                    return new DupItem { Cat = 2, C = a.Center, R = a.Radius, S = a.StartPoint, E = a.EndPoint, M = m, Kx = m.X, Ky = m.Y };
                }
                if (e is BlockReference br && !(e is Table))
                {
                    var sb = new StringBuilder();
                    foreach (var kv in Blocks.ReadAttributes(tr, br).OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                        sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\u0001');
                    if (br.IsDynamicBlock)
                    {
                        sb.Append('|');
                        try
                        {
                            foreach (DynamicBlockReferenceProperty p in br.DynamicBlockReferencePropertyCollection)
                            {
                                if (p.PropertyName == "Origin") continue;
                                sb.Append(p.PropertyName).Append('=').Append(Convert.ToString(p.Value, IC)).Append('\u0001');
                            }
                        }
                        catch { }
                    }
                    return new DupItem
                    {
                        Cat = 3, Name = Blocks.EffectiveName(tr, br), S = br.Position, Rot = br.Rotation, Sc = br.ScaleFactors,
                        Extra = sb.ToString(), Kx = br.Position.X, Ky = br.Position.Y,
                    };
                }
                if (e is DBText t)
                {
                    var p = TextPoint(t);
                    return new DupItem { Cat = 4, Extra = t.TextString, S = p, H = t.Height, Rot = t.Rotation, Kx = p.X, Ky = p.Y };
                }
                if (e is MText mt)
                    return new DupItem { Cat = 5, Extra = mt.Contents, S = mt.Location, H = mt.TextHeight, Rot = mt.Rotation, Kx = mt.Location.X, Ky = mt.Location.Y };
            }
            catch { }
            return null;
        }

        static void Centroid(DupItem it)
        {
            double x = 0, y = 0;
            foreach (var p in it.V) { x += p.X; y += p.Y; }
            it.Kx = x / it.V.Length;
            it.Ky = y / it.V.Length;
        }

        static bool Near(Point2d a, Point2d b, double tol) => Math.Abs(a.X - b.X) <= tol && Math.Abs(a.Y - b.Y) <= tol && a.GetDistanceTo(b) <= tol;

        static bool Near(Point3d a, Point3d b, double tol) => Dist2d(a, b) <= tol && Math.Abs(a.Z - b.Z) <= tol;

        static bool SameAngle(double a, double b)
        {
            double d = Norm2Pi(a - b);
            return d < 1e-5 || Math.PI * 2 - d < 1e-5;
        }

        static bool SameItem(DupItem a, DupItem b, double tol)
        {
            if (a.Cat != b.Cat) return false;
            switch (a.Cat)
            {
                case 0: return SameCurve(a, b, tol);
                case 1: return Near(a.C, b.C, tol) && Math.Abs(a.R - b.R) <= tol;
                case 2:
                    return Near(a.C, b.C, tol) && Math.Abs(a.R - b.R) <= tol && Near(a.M, b.M, tol)
                           && ((Near(a.S, b.S, tol) && Near(a.E, b.E, tol)) || (Near(a.S, b.E, tol) && Near(a.E, b.S, tol)));
                case 3:
                    return string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase) && Near(a.S, b.S, tol) && SameAngle(a.Rot, b.Rot)
                           && SameScale(a.Sc.X, b.Sc.X) && SameScale(a.Sc.Y, b.Sc.Y) && SameScale(a.Sc.Z, b.Sc.Z)
                           && string.Equals(a.Extra, b.Extra, StringComparison.Ordinal);
                default:
                    return string.Equals(a.Extra, b.Extra, StringComparison.Ordinal) && Near(a.S, b.S, tol)
                           && Math.Abs(a.H - b.H) <= Math.Max(tol, 1e-9) && SameAngle(a.Rot, b.Rot);
            }
        }

        static bool SameScale(double a, double b) => Math.Abs(a - b) <= 1e-6 * Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)));

        /// <summary>Line/LWPolyline cùng đỉnh (trong dung sai) theo thứ tự xuôi hoặc ngược; polyline kín so cả điểm bắt đầu khác.</summary>
        static bool SameCurve(DupItem a, DupItem b, double tol)
        {
            int n = a.V.Length;
            if (n != b.V.Length || a.Closed != b.Closed) return false;
            const double bt = 1e-4;
            if (!a.Closed)
            {
                bool f = true;
                for (int i = 0; i < n && f; i++)
                    if (!Near(a.V[i], b.V[i], tol) || (i < n - 1 && Math.Abs(a.B[i] - b.B[i]) > bt)) f = false;
                if (f) return true;
                for (int i = 0; i < n; i++)
                    if (!Near(a.V[i], b.V[n - 1 - i], tol) || (i < n - 1 && Math.Abs(a.B[i] + b.B[n - 2 - i]) > bt)) return false;
                return true;
            }
            for (int k = 0; k < n; k++)
            {
                if (!Near(a.V[0], b.V[k], tol)) continue;
                bool f = true;
                for (int i = 0; i < n && f; i++)
                {
                    int j = (k + i) % n;
                    if (!Near(a.V[i], b.V[j], tol) || Math.Abs(a.B[i] - b.B[j]) > bt) f = false;
                }
                if (f) return true;
                f = true;
                for (int i = 0; i < n && f; i++)
                {
                    int j = (k - i + n) % n, jb = (k - i - 1 + 2 * n) % n;
                    if (!Near(a.V[i], b.V[j], tol) || Math.Abs(a.B[i] + b.B[jb]) > bt) f = false;
                }
                if (f) return true;
            }
            return false;
        }

        static int Find(int[] uf, int i)
        {
            while (uf[i] != i) { uf[i] = uf[uf[i]]; i = uf[i]; }
            return i;
        }

        static void Union(int[] uf, int a, int b)
        {
            a = Find(uf, a); b = Find(uf, b);
            if (a != b) uf[Math.Max(a, b)] = Math.Min(a, b);
        }

        /// <summary>Cặp Line cùng layer thẳng hàng, chồng nhau một đoạn dài hơn dung sai (không tính bản thừa của nhóm trùng).</summary>
        static List<Overlap> FindOverlaps(List<DupItem> items, HashSet<int> skip, double tol)
        {
            var res = new List<Overlap>();
            var byLayer = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (!it.IsLine || skip.Contains(i) || it.S.DistanceTo(it.E) <= tol) continue;
                List<int> l;
                if (!byLayer.TryGetValue(it.Layer, out l)) byLayer[it.Layer] = l = new List<int>();
                l.Add(i);
            }
            foreach (var lines in byLayer.Values)
            {
                if (lines.Count < 2) continue;
                var prims = lines.Select(i => new Prim { Ax = items[i].S.X, Ay = items[i].S.Y, Bx = items[i].E.X, By = items[i].E.Y }).ToList();
                var grid = new Grid(ChooseCell(prims, tol));
                for (int k = 0; k < prims.Count; k++) grid.AddPrim(k, prims[k], tol);
                var seen = new HashSet<long>();
                foreach (var cellList in grid.Lists)
                {
                    for (int x = 0; x < cellList.Count; x++)
                        for (int y = x + 1; y < cellList.Count; y++)
                        {
                            int a = cellList[x], b = cellList[y];
                            if (!seen.Add((long)a * prims.Count + b)) continue;
                            Overlap o;
                            var A = items[lines[a]];
                            var B = items[lines[b]];
                            if (LineOverlap(A, B, tol, out o) && !SameCurve(A, B, tol)) res.Add(o);
                        }
                }
            }
            return res;
        }

        static bool LineOverlap(DupItem A, DupItem B, double tol, out Overlap o)
        {
            o = null;
            double ax = A.S.X, ay = A.S.Y, la = Dist2d(A.S, A.E);
            if (la <= tol || Dist2d(B.S, B.E) <= tol) return false;
            double ux = (A.E.X - ax) / la, uy = (A.E.Y - ay) / la;
            // 4 đầu mút đều nằm trên đường thẳng kia trong dung sai
            if (Math.Abs((B.S.X - ax) * uy - (B.S.Y - ay) * ux) > tol || Math.Abs((B.E.X - ax) * uy - (B.E.Y - ay) * ux) > tol) return false;
            double lb = Dist2d(B.S, B.E), vx = (B.E.X - B.S.X) / lb, vy = (B.E.Y - B.S.Y) / lb;
            if (Math.Abs((A.S.X - B.S.X) * vy - (A.S.Y - B.S.Y) * vx) > tol || Math.Abs((A.E.X - B.S.X) * vy - (A.E.Y - B.S.Y) * vx) > tol) return false;
            double t0 = (B.S.X - ax) * ux + (B.S.Y - ay) * uy, t1 = (B.E.X - ax) * ux + (B.E.Y - ay) * uy;
            double lo = Math.Max(0, Math.Min(t0, t1)), hi = Math.Min(la, Math.Max(t0, t1));
            if (hi - lo <= tol) return false;
            double tm = (lo + hi) / 2;
            o = new Overlap { Mid = new Point3d(ax + ux * tm, ay + uy * tm, A.S.Z), Len = hi - lo };
            return true;
        }

        // ================================================================== SO SÁNH TỰ NHIÊN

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
