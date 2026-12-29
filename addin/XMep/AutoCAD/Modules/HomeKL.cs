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
    /// Bóc khối lượng nhanh (panel X-MEP): chiều dài theo nhãn kích thước, khối lượng theo phòng / khu,
    /// ghi chiều dài lên đoạn. Tìm gần dùng lưới băm không gian (không so từng cặp).
    /// </summary>
    public static class HomeKL
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Gõ ký tự này ở câu hỏi chuỗi để lấy chuỗi rỗng (Enter = giữ giá trị cũ).</summary>
        const string BlankMark = "~";

        const double TwoPi = Math.PI * 2;

        /// <summary>Dung sai nối đầu mút (mm trên giấy) khi suy nhãn theo mạng nối.</summary>
        const double TolPaper = 0.25;

        /// <summary>Hệ số phạt chữ không song song với đoạn: khoảng cách hiệu dụng = d × (1 + k·sin(lệch góc)).</summary>
        const double AnglePenalty = 1.5;

        const string UnknownSize = "Chưa rõ nhãn";

        const string CurveTypes = "LINE,LWPOLYLINE,POLYLINE,ARC,CIRCLE,SPLINE,ELLIPSE";

        // ================================================================== XE_KLNHAN (110)

        [CommandMethod("XE_KLNHAN", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 110, "BocKL", "Bóc chiều dài theo nhãn kích thước",
            Help = "Chọn vùng có đường ống (Line/Polyline/Arc) và chữ nhãn (Enter = cả bản vẽ). Nhãn đọc được: 500x300, Ø250 / %%c250 / D250 / phi250, DN50, MC 200x100 / TC 300x100, Ø6.35/Ø12.7. "
                 + "Mỗi đoạn (polyline tách từng đoạn) lấy nhãn gần nhất trong khoảng tìm (mm giấy, ưu tiên chữ song song); đoạn không có nhãn lấy nhãn của đoạn có nhãn gần nhất theo mạng nối cùng layer (đầu mút chạm nhau, kể cả nối chữ T). "
                 + "MotNet: ống vẽ 1 nét; HaiNet: ống vẽ 2 nét song song -> chiều dài cộng được chia đôi. Layer không có nhãn nào bị bỏ qua; đoạn không suy được nhãn có thể khoanh trên layer XE-DANHDAU.")]
        public static void KlNhan() => Cad.Run("XE_KLNHAN", () =>
        {
            var ids = Ask.SelectOrAll("Chọn đường ống (Line/Polyline/Arc) và chữ nhãn kích thước", Ask.TypeFilter("LINE,LWPOLYLINE,POLYLINE,ARC,TEXT,MTEXT"));
            if (ids.Length == 0) { Cad.Msg("Không có đối tượng nào."); return; }
            bool haiNet = Kw("Kiểu vẽ ống", "home.klnhan.kieu", "MotNet", "MotNet", "HaiNet") == "HaiNet";
            double timMm = Ask.Double("Khoảng tìm nhãn quanh đoạn (mm trên giấy)", 10, remember: "home.klnhan.tim");
            bool mark = Kw("Khoanh đoạn không suy được nhãn", "home.klnhan.khoanh", "Co", "Co", "Khong") == "Co";

            var sw = Stopwatch.StartNew();
            double rad = Settings.Paper(timMm);
            double tol = Math.Max(Settings.Paper(TolPaper), Settings.Mm(5));
            var segs = new List<Seg>();
            var lbls = new List<Lbl>();
            int nText = 0;
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null) continue;
                    if (e is DBText || e is MText)
                    {
                        nText++;
                        var l = ReadLabel(e);
                        if (l != null) lbls.Add(l);
                    }
                    else if (e is Curve c) AddSegs(c, id, segs);
                }
                tr.Commit();
            }
            if (segs.Count == 0) { Cad.Msg("Không có đoạn Line/Polyline/Arc nào trong vùng chọn."); return; }
            if (lbls.Count == 0)
            {
                Cad.Msg("Không đọc được nhãn kích thước nào trong " + nText + " chữ đã chọn (dạng 500x300, Ø250, DN50, MC 200x100, Ø6.35/Ø12.7).");
                return;
            }

            AssignLabels(segs, lbls, rad);
            int direct = segs.Count(s => s.Label >= 0);
            var adj = BuildAdjacency(segs, tol, rad);
            int inferred = Propagate(segs, adj);

            // layer không có nhãn trực tiếp nào -> không phải layer ống, bỏ qua
            var layered = new Dictionary<string, Dictionary<string, Acc>>(StringComparer.OrdinalIgnoreCase);
            var withLabel = new HashSet<string>(segs.Where(s => s.Direct).Select(s => s.Layer), StringComparer.OrdinalIgnoreCase);
            var skipped = new SortedSet<string>(segs.Where(s => !withLabel.Contains(s.Layer)).Select(s => s.Layer), StringComparer.OrdinalIgnoreCase);
            var unknown = new List<Seg>();
            foreach (var s in segs)
            {
                if (!withLabel.Contains(s.Layer)) continue;
                string size = s.Label >= 0 ? lbls[s.Label].Size : UnknownSize;
                if (s.Label < 0) unknown.Add(s);
                Dictionary<string, Acc> bySize;
                if (!layered.TryGetValue(s.Layer, out bySize)) layered[s.Layer] = bySize = new Dictionary<string, Acc>(StringComparer.OrdinalIgnoreCase);
                Acc a;
                if (!bySize.TryGetValue(size, out a)) bySize[size] = a = new Acc { Name = size };
                a.Count++;
                a.Sum += s.Len;
            }
            sw.Stop();

            Cad.Msg("Đọc " + segs.Count + " đoạn, " + lbls.Count + " nhãn: " + direct + " đoạn có nhãn gần, " + inferred + " đoạn suy theo mạng nối, "
                    + unknown.Count + " đoạn chưa rõ nhãn (" + (sw.ElapsedMilliseconds / 1000.0).ToString("0.00", IC) + " s).");
            if (skipped.Count > 0)
                Cad.Msg("Bỏ qua " + skipped.Count + " layer không có nhãn nào: " + string.Join(", ", skipped.Take(12)) + (skipped.Count > 12 ? ", ..." : "") + ".");
            if (haiNet) Cad.Msg("Kiểu HaiNet: chiều dài đã chia đôi (ống vẽ 2 nét).");
            if (mark && unknown.Count > 0)
            {
                double r = Settings.Paper(2);
                Cad.Tx((tr, db, space) =>
                {
                    string layer = Layers.DanhDau.Ensure(tr, db);
                    foreach (var s in unknown)
                    {
                        Vector3d dir;
                        Draw.AddCircle(tr, db, space, s.Mid(out dir), r, layer);
                    }
                });
                Cad.Msg("Đã khoanh " + unknown.Count + " đoạn chưa rõ nhãn trên layer " + Layers.DanhDau.Name + ".");
            }
            if (layered.Count == 0) { Cad.Msg("Không có đoạn nào gắn được nhãn (tăng khoảng tìm?)."); return; }

            double k = haiNet ? 0.5 : 1.0;
            var rows = new List<object[]>();
            int stt = 0, totalN = 0;
            double totalLen = 0;
            foreach (var layer in layered.Keys.OrderBy(x => x, Natural.Instance))
            {
                int nL = 0;
                double lenL = 0;
                var sizes = layered[layer].Values.OrderBy(a => a.Name == UnknownSize ? 1 : 0).ThenBy(a => a.Name, Natural.Instance);
                foreach (var a in sizes)
                {
                    stt++;
                    nL += a.Count;
                    lenL += a.Sum;
                    rows.Add(new object[] { stt, layer, a.Name, a.Count, M3(a.Sum * k) });
                }
                if (layered.Count > 1) rows.Add(new object[] { "", "Tổng " + layer, "", nL, M3(lenL * k) });
                totalN += nL;
                totalLen += lenL;
            }
            rows.Add(new object[] { "", "TỔNG", "", totalN, M3(totalLen * k) });
            Report.Show("CHIỀU DÀI THEO NHÃN KÍCH THƯỚC" + (haiNet ? " (ống 2 nét, đã chia đôi)" : ""),
                new[] { "STT", "Layer", "Kích thước", "Số đoạn", "Chiều dài (m)" }, rows, "ChieuDaiTheoNhan");
        });

        /// <summary>Mỗi đoạn lấy nhãn có khoảng cách hiệu dụng nhỏ nhất trong bán kính rad.</summary>
        static void AssignLabels(List<Seg> segs, List<Lbl> lbls, double rad)
        {
            double total = 0;
            foreach (var s in segs) total += s.Len;
            var grid = new PtGrid(Math.Max(2 * rad, total / 400000.0));
            for (int i = 0; i < lbls.Count; i++) grid.Add(i, lbls[i].X, lbls[i].Y);
            var cells = new HashSet<long>();
            var buf = new List<int>();
            foreach (var s in segs)
            {
                grid.Collect(s, cells, buf);
                int best = -1;
                double bestScore = double.MaxValue;
                foreach (int i in buf)
                {
                    var l = lbls[i];
                    double tx, ty;
                    double d = s.Dist(l.X, l.Y, out tx, out ty);
                    if (d > rad) continue;
                    double score = d * (1 + AnglePenalty * Math.Sin(AngleDiff(l.Ang, Math.Atan2(ty, tx))));
                    if (score < bestScore - 1e-9 || (Math.Abs(score - bestScore) <= 1e-9 && i < best))
                    {
                        bestScore = score;
                        best = i;
                    }
                }
                if (best >= 0) { s.Label = best; s.Direct = true; }
            }
        }

        /// <summary>Đồ thị nối: 2 đoạn CÙNG layer kề nhau khi đầu mút đoạn này cách đoạn kia ≤ tol (đầu chạm đầu hoặc chữ T).</summary>
        static List<int>[] BuildAdjacency(List<Seg> segs, double tol, double rad)
        {
            int n = segs.Count;
            var adj = new List<int>[n];
            for (int i = 0; i < n; i++) adj[i] = new List<int>(2);
            double total = 0;
            foreach (var s in segs) total += s.Len;
            var grid = new PtGrid(Math.Max(Math.Max(2 * tol, rad), total / 400000.0));
            for (int i = 0; i < n; i++)
            {
                grid.Add(2 * i, segs[i].A.X, segs[i].A.Y);
                grid.Add(2 * i + 1, segs[i].B.X, segs[i].B.Y);
            }
            var cells = new HashSet<long>();
            var buf = new List<int>();
            var edges = new HashSet<long>();
            for (int i = 0; i < n; i++)
            {
                var s = segs[i];
                grid.Collect(s, cells, buf);
                foreach (int e in buf)
                {
                    int j = e / 2;
                    if (j == i) continue;
                    var t = segs[j];
                    if (!string.Equals(s.Layer, t.Layer, StringComparison.OrdinalIgnoreCase)) continue;
                    var p = (e & 1) == 0 ? t.A : t.B;
                    double tx, ty;
                    if (s.Dist(p.X, p.Y, out tx, out ty) > tol) continue;
                    long key = (long)Math.Min(i, j) * n + Math.Max(i, j);
                    if (!edges.Add(key)) continue;
                    adj[i].Add(j);
                    adj[j].Add(i);
                }
            }
            return adj;
        }

        /// <summary>BFS nhiều nguồn: đoạn chưa có nhãn lấy nhãn của đoạn có nhãn gần nhất theo số bước. Trả về số đoạn được suy.</summary>
        static int Propagate(List<Seg> segs, List<int>[] adj)
        {
            var q = new Queue<int>();
            for (int i = 0; i < segs.Count; i++) if (segs[i].Label >= 0) q.Enqueue(i);
            int n = 0;
            while (q.Count > 0)
            {
                int i = q.Dequeue();
                foreach (int j in adj[i])
                {
                    if (segs[j].Label >= 0) continue;
                    segs[j].Label = segs[i].Label;
                    n++;
                    q.Enqueue(j);
                }
            }
            return n;
        }

        // ================================================================== XE_KLVUNG (120)

        [CommandMethod("XE_KLVUNG", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 120, "BocKL", "Khối lượng theo phòng / khu",
            Help = "Chọn các polyline KÍN làm vùng (tên vùng = chữ to nhất nằm trong vùng, không có thì Vùng 1, 2...), chọn đo Block / ChieuDai / CaHai rồi chọn đối tượng (Enter = cả bản vẽ). "
                 + "Block đếm theo tên thật khi điểm chèn nằm trong vùng; đường được cắt đúng tại biên vùng, cộng chiều dài theo layer. "
                 + "Vùng lồng nhau / chồng nhau: phần chung tính cho vùng NHỎ nhất. Kết quả: bảng hạng mục × vùng (+ Ngoài vùng, Tổng), xuất bảng hoặc Excel.")]
        public static void KlVung() => Cad.Run("XE_KLVUNG", () =>
        {
            var zoneIds = Ask.Select("Chọn các polyline KÍN làm vùng (phòng / khu)", Ask.TypeFilter("LWPOLYLINE,POLYLINE"));
            if (zoneIds.Length == 0) throw new UserException("Chưa chọn vùng nào.");
            // kiểm tra ngay (trước các câu hỏi sau) để chọn nhầm đường hở thì báo luôn
            int nClosed = 0;
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var id in zoneIds)
                {
                    var c = tr.GetObject(id, OpenMode.ForRead) as Curve;
                    if (c != null && IsClosedZone(c)) nClosed++;
                }
                tr.Commit();
            }
            if (nClosed == 0) throw new UserException("Không có polyline kín nào trong các đối tượng đã chọn.");
            string mode = Kw("Đo gì", "home.klvung.do", "CaHai", "Block", "ChieuDai", "CaHai");
            bool doBlk = mode != "ChieuDai", doLen = mode != "Block";
            string filter = mode == "Block" ? "INSERT" : mode == "ChieuDai" ? CurveTypes : "INSERT," + CurveTypes;
            string what = mode == "Block" ? "block cần đếm" : mode == "ChieuDai" ? "đường cần đo chiều dài" : "block và đường cần đo";
            var objIds = Ask.SelectOrAll("Chọn " + what, Ask.TypeFilter(filter));

            var zones = new List<Zone>();
            var items = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
            int open = 0, xref = 0, bad = 0, nBlk = 0, nCur = 0;
            using (var tr = Cad.Db.TransactionManager.StartTransaction())
            {
                foreach (var id in zoneIds)
                {
                    var c = tr.GetObject(id, OpenMode.ForRead) as Curve;
                    var z = c == null ? null : MakeZone(c, id);
                    if (z == null) { open++; continue; }
                    zones.Add(z);
                }
                if (zones.Count == 0) throw new UserException("Không có polyline kín nào trong các đối tượng đã chọn.");
                NameZones(tr, zones);
                int nz = zones.Count;

                var zoneSet = new HashSet<ObjectId>(zones.Select(z => z.Id));
                var hits = new List<BlkHit>();
                var plane = new Plane(Point3d.Origin, Vector3d.ZAxis);
                var pts = new Point3dCollection();
                foreach (var id in objIds)
                {
                    if (zoneSet.Contains(id)) continue;
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null) continue;
                    if (e is BlockReference br)
                    {
                        if (!doBlk || e is Table) continue;
                        nBlk++;
                        hits.Clear();
                        CollectBlocks(tr, br, Matrix3d.Identity, 0, hits, ref xref);
                        foreach (var h in hits)
                            AddItem(items, "B", h.Name, nz).V[ZoneCol(zones, h.Pos.X, h.Pos.Y)] += h.Count;
                    }
                    else if (e is Curve c)
                    {
                        if (!doLen) continue;
                        nCur++;
                        if (!SplitByZones(c, zones, plane, pts, AddItem(items, "L", c.Layer, nz))) bad++;
                    }
                }
                tr.Commit();
            }

            Cad.Msg(zones.Count + " vùng: " + string.Join(", ", zones.Select(z => z.Name)) + ".");
            if (open > 0) Cad.Msg("Bỏ qua " + open + " polyline hở (không làm vùng được).");
            if (xref > 0) Cad.Msg("Bỏ qua " + xref + " xref.");
            if (bad > 0) Cad.Msg("Bỏ qua " + bad + " đường không tính được chiều dài.");
            if (items.Count == 0) { Cad.Msg("Không có " + what + " nào."); return; }

            int nCol = zones.Count + 1;
            var headers = new List<string> { "STT", "Hạng mục", "Đơn vị" };
            headers.AddRange(zones.Select(z => z.Name));
            headers.Add("Ngoài vùng");
            headers.Add("Tổng");
            var rows = new List<object[]>();
            int stt = 0;
            foreach (var it in items.Values.OrderBy(x => x.Kind == "B" ? 0 : 1).ThenBy(x => x.Name, Natural.Instance))
            {
                bool blk = it.Kind == "B";
                double sum = it.V.Sum();
                if (!blk && sum < 1e-12) continue; // chỉ có đường dài 0
                var r = new object[nCol + 4];
                r[0] = ++stt;
                r[1] = (blk ? "Block: " : "Dài: ") + it.Name;
                r[2] = blk ? "cái" : "m";
                for (int c = 0; c < nCol; c++) r[3 + c] = Cell(it.V[c], blk, false);
                r[3 + nCol] = Cell(sum, blk, true);
                rows.Add(r);
            }
            Report.Show("KHỐI LƯỢNG THEO VÙNG", headers.ToArray(), rows, "KhoiLuongTheoVung");
        });

        /// <summary>Ô số của bảng ma trận: block = số nguyên, chiều dài = m (3 số lẻ); 0 để trống (trừ cột Tổng).</summary>
        static object Cell(double v, bool blk, bool always)
        {
            if (blk)
            {
                int n = (int)Math.Round(v);
                return n == 0 && !always ? (object)"" : n;
            }
            double m = M3(v);
            return Math.Abs(m) < 1e-12 && !always ? (object)"" : m;
        }

        static Item AddItem(Dictionary<string, Item> items, string kind, string name, int nz)
        {
            string key = kind + "\u0001" + name;
            Item it;
            if (!items.TryGetValue(key, out it)) items[key] = it = new Item { Kind = kind, Name = name, V = new double[nz + 1] };
            return it;
        }

        /// <summary>Polyline kín, hoặc hở nhưng điểm đầu trùng điểm cuối.</summary>
        static bool IsClosedZone(Curve c)
        {
            if (c is Polyline pl)
            {
                int n = pl.NumberOfVertices;
                if (n < 2) return false;
                return pl.Closed ? n >= 2 : n >= 3 && pl.GetPoint2dAt(0).GetDistanceTo(pl.GetPoint2dAt(n - 1)) <= 1e-6;
            }
            if (c is Polyline2d || c is Polyline3d)
            {
                try { return c.Closed || c.StartPoint.DistanceTo(c.EndPoint) <= 1e-6; }
                catch (System.Exception) { return false; }
            }
            return false;
        }

        /// <summary>Đa giác vùng từ polyline kín (hoặc hở nhưng điểm đầu trùng điểm cuối). Hở / suy biến -> null.</summary>
        static Zone MakeZone(Curve c, ObjectId id)
        {
            if (!IsClosedZone(c)) return null;
            List<Point2d> poly;
            if (c is Polyline pl)
            {
                poly = Geo.To2d(Geo.Densify(pl, 64));
            }
            else if (c is Polyline2d || c is Polyline3d)
            {
                poly = new List<Point2d>();
                var col = new DBObjectCollection();
                try { c.Explode(col); } catch (System.Exception) { }
                foreach (DBObject o in col)
                {
                    if (o is Line l) poly.Add(new Point2d(l.StartPoint.X, l.StartPoint.Y));
                    else if (o is Arc a)
                    {
                        for (int k = 0; k < 64; k++)
                        {
                            var p = a.GetPointAtParameter(a.StartParam + (a.EndParam - a.StartParam) * k / 64.0);
                            poly.Add(new Point2d(p.X, p.Y));
                        }
                    }
                    o.Dispose();
                }
                if (poly.Count > 2 && poly[0].GetDistanceTo(poly[poly.Count - 1]) < 1e-6) poly.RemoveAt(poly.Count - 1);
            }
            else return null;
            if (poly.Count < 3) return null;
            var z = new Zone { Id = id, Curve = c, Poly = poly, MinX = double.MaxValue, MinY = double.MaxValue, MaxX = double.MinValue, MaxY = double.MinValue };
            double area = 0;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                var p = poly[i];
                z.MinX = Math.Min(z.MinX, p.X); z.MaxX = Math.Max(z.MaxX, p.X);
                z.MinY = Math.Min(z.MinY, p.Y); z.MaxY = Math.Max(z.MaxY, p.Y);
                area += poly[j].X * p.Y - p.X * poly[j].Y;
            }
            z.Area = Math.Abs(area) / 2;
            if (z.Area < 1e-9) return null;
            return z;
        }

        /// <summary>
        /// Đặt tên vùng: chữ (Text/MText trong không gian hiện hành) to nhất nằm trong vùng — mỗi chữ thuộc vùng NHỎ nhất chứa nó;
        /// cùng cỡ lấy chữ cao nhất. Vùng không có chữ: "Vùng 1, 2..." (trên xuống, trái sang). Trùng tên thêm (2), (3). Sắp cột theo tên.
        /// </summary>
        static void NameZones(Transaction tr, List<Zone> zones)
        {
            var space = (BlockTableRecord)tr.GetObject(Cad.Db.CurrentSpaceId, OpenMode.ForRead);
            double x0 = zones.Min(z => z.MinX), y0 = zones.Min(z => z.MinY), x1 = zones.Max(z => z.MaxX), y1 = zones.Max(z => z.MaxY);
            foreach (ObjectId id in space)
            {
                string dxf = id.ObjectClass.DxfName;
                if (dxf != "TEXT" && dxf != "MTEXT") continue;
                var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                string text; double h; Point3d at;
                if (e is MText m) { text = FirstLine(m.Text); h = m.TextHeight; at = m.Location; }
                else if (e is DBText t) { text = FirstLine(CleanText(t.TextString)); h = t.Height; at = t.Position; }
                else continue;
                if (text.Length == 0) continue;
                // lọc nhanh chữ ở xa mọi vùng (trước khi tính tâm chữ)
                double mg = h * (text.Length + 2) + 1e-6;
                if (at.X < x0 - mg || at.X > x1 + mg || at.Y < y0 - mg || at.Y > y1 + mg) continue;
                double x, y;
                TextCenter(e, out x, out y);
                int zi = ZoneIndex(zones, x, y);
                if (zi < 0) continue;
                var z = zones[zi];
                if (h > z.NameH + 1e-9 || (Math.Abs(h - z.NameH) <= 1e-9 && y > z.NameY))
                {
                    z.NameH = h;
                    z.NameY = y;
                    z.Name = text.Length > 40 ? text.Substring(0, 40) : text;
                }
            }
            int k = 0;
            foreach (var z in zones.Where(z => z.Name == null).OrderByDescending(z => (z.MinY + z.MaxY) / 2).ThenBy(z => (z.MinX + z.MaxX) / 2).ToList())
                z.Name = "Vùng " + (++k);
            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var z in zones)
            {
                int c;
                seen.TryGetValue(z.Name, out c);
                seen[z.Name] = ++c;
                if (c > 1) z.Name = z.Name + " (" + c + ")";
            }
            zones.Sort((a, b) => Natural.Instance.Compare(a.Name, b.Name));
        }

        /// <summary>Vùng nhỏ nhất chứa điểm (chỉ số trong danh sách), không có -> -1.</summary>
        static int ZoneIndex(List<Zone> zones, double x, double y)
        {
            int best = -1;
            for (int i = 0; i < zones.Count; i++)
            {
                var z = zones[i];
                if (!z.Contains(x, y)) continue;
                if (best < 0 || z.Area < zones[best].Area) best = i;
            }
            return best;
        }

        /// <summary>Cột của điểm: chỉ số vùng, hoặc cột "Ngoài vùng" (= số vùng).</summary>
        static int ZoneCol(List<Zone> zones, double x, double y)
        {
            int i = ZoneIndex(zones, x, y);
            return i < 0 ? zones.Count : i;
        }

        /// <summary>
        /// Cắt đường tại giao điểm với biên các vùng (IntersectWith chiếu lên mặt XY + GetSplitCurves), mỗi mảnh xét điểm giữa
        /// để cộng vào vùng nhỏ nhất chứa nó. Không tính được chiều dài -> false.
        /// </summary>
        static bool SplitByZones(Curve c, List<Zone> zones, Plane plane, Point3dCollection pts, Item it)
        {
            double len;
            if (!TryLength(c, out len)) return false;
            if (len < 1e-12) return true;
            int nz = zones.Count;
            Extents3d ex;
            try { ex = c.GeometricExtents; }
            catch (System.Exception) { return false; }
            var cands = new List<Zone>();
            foreach (var z in zones)
                if (ex.MinPoint.X <= z.MaxX && ex.MaxPoint.X >= z.MinX && ex.MinPoint.Y <= z.MaxY && ex.MaxPoint.Y >= z.MinY) cands.Add(z);
            if (cands.Count == 0) { it.V[nz] += len; return true; }

            // tham số các giao điểm, bỏ trùng và bỏ 2 đầu (đường hở)
            var prms = new List<double>();
            foreach (var z in cands)
            {
                pts.Clear();
                try { c.IntersectWith(z.Curve, Intersect.OnBothOperands, plane, pts, IntPtr.Zero, IntPtr.Zero); }
                catch (System.Exception) { continue; }
                foreach (Point3d p in pts)
                {
                    try { prms.Add(c.GetParameterAtPoint(c.GetClosestPointTo(p, Vector3d.ZAxis, false))); }
                    catch (System.Exception) { }
                }
            }
            prms.Sort();
            var cut = new List<double>();
            double lastD = double.NegativeInfinity;
            double tolD = Math.Max(1e-6, len * 1e-9);
            foreach (var prm in prms)
            {
                double d;
                try { d = c.GetDistanceAtParameter(prm) - c.GetDistanceAtParameter(c.StartParam); }
                catch (System.Exception) { continue; }
                if (!c.Closed && (d < tolD || d > len - tolD)) continue;
                if (d - lastD < tolD) continue;
                cut.Add(prm);
                lastD = d;
            }
            if (cut.Count == 0 || (c.Closed && cut.Count < 2))
            {
                var mid = c.GetPointAtDist(len / 2);
                it.V[ZoneCol(zones, mid.X, mid.Y)] += len;
                return true;
            }
            DBObjectCollection pieces;
            try { pieces = c.GetSplitCurves(new DoubleCollection(cut.ToArray())); }
            catch (System.Exception)
            {
                var mid = c.GetPointAtDist(len / 2);
                it.V[ZoneCol(zones, mid.X, mid.Y)] += len;
                return true;
            }
            double got = 0;
            foreach (DBObject o in pieces)
            {
                var pc = o as Curve;
                double pl;
                if (pc != null && TryLength(pc, out pl) && pl > 1e-12)
                {
                    var mid = pc.GetPointAtDist(pl / 2);
                    it.V[ZoneCol(zones, mid.X, mid.Y)] += pl;
                    got += pl;
                }
                o.Dispose();
            }
            // phòng khi GetSplitCurves bỏ sót mảnh: phần thiếu cộng vào "Ngoài vùng" để tổng luôn đúng chiều dài thật
            if (len - got > tolD * 10) it.V[nz] += len - got;
            return true;
        }

        /// <summary>Block (kể cả phần tử MINSERT, block trong mảng ARRAY / block vô danh) + vị trí chèn WCS.</summary>
        static void CollectBlocks(Transaction tr, BlockReference br, Matrix3d xf, int depth, List<BlkHit> res, ref int xref)
        {
            var btr = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
            if (btr.IsFromExternalReference || btr.IsFromOverlayReference) { xref++; return; }
            if (btr.IsAnonymous && !br.IsDynamicBlock && !btr.IsLayout && depth < 16)
            {
                var inner = xf * br.BlockTransform;
                int before = res.Count;
                foreach (ObjectId eid in btr)
                {
                    if (eid.ObjectClass.DxfName != "INSERT") continue;
                    var sub = tr.GetObject(eid, OpenMode.ForRead) as BlockReference;
                    if (sub == null || sub is Table) continue;
                    CollectBlocks(tr, sub, inner, depth + 1, res, ref xref);
                }
                if (res.Count > before) return;
                // không chứa block nào -> đếm như 1 block thường
            }
            string name = Blocks.EffectiveName(tr, br);
            var mi = br as MInsertBlock;
            if (mi != null && (mi.Rows > 1 || mi.Columns > 1))
            {
                double cs = Math.Cos(br.Rotation), sn = Math.Sin(br.Rotation);
                for (int r = 0; r < Math.Max(1, (int)mi.Rows); r++)
                    for (int c = 0; c < Math.Max(1, (int)mi.Columns); c++)
                    {
                        double ox = c * mi.ColumnSpacing, oy = r * mi.RowSpacing;
                        var p = br.Position + new Vector3d(ox * cs - oy * sn, ox * sn + oy * cs, 0);
                        res.Add(new BlkHit { Name = name, Pos = p.TransformBy(xf), Count = 1 });
                    }
                return;
            }
            res.Add(new BlkHit { Name = name, Pos = br.Position.TransformBy(xf), Count = 1 });
        }

        // ================================================================== XE_GHIDAI (230)

        [CommandMethod("XE_GHIDAI", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 230, "DoDai", "Ghi chiều dài lên đoạn",
            Help = "Chọn Line / Polyline / Arc, chọn TungDoan (ghi từng đoạn của polyline) hoặc CaDoi (tổng mỗi đối tượng, ghi ở đoạn thẳng dài nhất), nhập số chữ số thập phân và tiền tố (mặc định L=, gõ ~ để bỏ). "
                 + "Chữ dạng L=12.35m nằm song song đoạn, cách 1 mm giấy (đoạn cung: theo tiếp tuyến tại giữa cung), layer XE-GHICHU; cuối lệnh in tổng chiều dài.")]
        public static void GhiDai() => Cad.Run("XE_GHIDAI", () =>
        {
            var ids = Ask.Select("Chọn Line / Polyline / Arc cần ghi chiều dài", Ask.TypeFilter("LINE,LWPOLYLINE,POLYLINE,ARC"));
            if (ids.Length == 0) { Cad.Msg("Không chọn đường nào."); return; }
            bool tung = Kw("Ghi theo", "home.ghidai.kieu", "TungDoan", "TungDoan", "CaDoi") == "TungDoan";
            int dec = Ask.Int("Số chữ số thập phân", 2, 0, 4, remember: "home.ghidai.sole");
            string prefix = AskOpt("Tiền tố trước số", "home.ghidai.tiento", "L=");

            var perEnt = new List<List<Seg>>();
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var id in ids)
                {
                    var c = tr.GetObject(id, OpenMode.ForRead) as Curve;
                    if (c == null) continue;
                    var list = new List<Seg>();
                    AddSegs(c, id, list);
                    if (list.Count > 0) perEnt.Add(list);
                }
                tr.Commit();
            }
            if (perEnt.Count == 0) { Cad.Msg("Các đường đã chọn đều dài bằng 0."); return; }

            string fmt = "F" + dec;
            double off = Settings.Paper(1);
            double total = 0;
            int nLbl = 0;
            Cad.Tx((tr, db, space) =>
            {
                string layer = Layers.GhiChu.Ensure(tr, db);
                foreach (var list in perEnt)
                {
                    double sum = 0;
                    foreach (var s in list) sum += s.Len;
                    total += sum;
                    if (tung)
                    {
                        foreach (var s in list)
                        {
                            PutLabel(tr, db, space, s, prefix + Settings.ToMeter(s.Len).ToString(fmt, IC) + "m", off, layer);
                            nLbl++;
                        }
                    }
                    else
                    {
                        // đoạn thẳng dài nhất (không có thì cung dài nhất)
                        Seg best = null;
                        foreach (var s in list)
                            if (best == null || (!s.IsArc && best.IsArc) || (s.IsArc == best.IsArc && s.Len > best.Len)) best = s;
                        PutLabel(tr, db, space, best, prefix + Settings.ToMeter(sum).ToString(fmt, IC) + "m", off, layer);
                        nLbl++;
                    }
                }
            });
            Cad.Msg("Đã ghi " + nLbl + " nhãn trên " + perEnt.Count + " đối tượng. Tổng chiều dài: " + Settings.ToMeter(total).ToString(fmt, IC) + " m.");
        });

        static void PutLabel(Transaction tr, Database db, BlockTableRecord space, Seg s, string text, double off, string layer)
        {
            Vector3d dir;
            var mid = s.Mid(out dir);
            Draw.LabelAtSegment(tr, db, space, mid - dir, mid + dir, mid, text, off, layer);
        }

        // ================================================================== ĐOẠN (Line / cung) TRÊN MẶT XY

        sealed class Seg
        {
            public ObjectId Id;
            public string Layer;
            /// <summary>Hai đầu (WCS).</summary>
            public Point3d A, B;
            public bool IsArc;
            /// <summary>Cung: tâm XY, bán kính, góc đầu, góc quét có dấu (+ ngược chiều kim đồng hồ nhìn từ +Z).</summary>
            public double Cx, Cy, R, A0, Sw;
            public double Len;
            /// <summary>Chỉ số nhãn (-1 = chưa có). Direct: nhãn tìm thấy gần đoạn (không phải suy).</summary>
            public int Label = -1;
            public bool Direct;

            /// <summary>Điểm tại tỷ lệ t (0..1) dọc đoạn (XY).</summary>
            public void PointAt(double t, out double x, out double y)
            {
                if (!IsArc) { x = A.X + (B.X - A.X) * t; y = A.Y + (B.Y - A.Y) * t; return; }
                double a = A0 + Sw * t;
                x = Cx + R * Math.Cos(a);
                y = Cy + R * Math.Sin(a);
            }

            /// <summary>Khoảng cách XY từ điểm tới đoạn; (tx, ty) = hướng đoạn tại điểm gần nhất.</summary>
            public double Dist(double px, double py, out double tx, out double ty)
            {
                if (!IsArc)
                {
                    double ax = A.X, ay = A.Y, dx = B.X - ax, dy = B.Y - ay, l2 = dx * dx + dy * dy;
                    double t = l2 < 1e-18 ? 0 : ((px - ax) * dx + (py - ay) * dy) / l2;
                    if (t < 0) t = 0; else if (t > 1) t = 1;
                    tx = dx; ty = dy;
                    double qx = ax + t * dx - px, qy = ay + t * dy - py;
                    return Math.Sqrt(qx * qx + qy * qy);
                }
                double vx = px - Cx, vy = py - Cy, r = Math.Sqrt(vx * vx + vy * vy);
                if (r > 1e-12)
                {
                    double phi = Math.Atan2(vy, vx);
                    if (AngleIn(phi, A0, Sw)) { tx = -Math.Sin(phi); ty = Math.Cos(phi); return Math.Abs(r - R); }
                }
                double da = Math.Sqrt((px - A.X) * (px - A.X) + (py - A.Y) * (py - A.Y));
                double db = Math.Sqrt((px - B.X) * (px - B.X) + (py - B.Y) * (py - B.Y));
                double pe = da <= db ? A0 : A0 + Sw;
                tx = -Math.Sin(pe); ty = Math.Cos(pe);
                return Math.Min(da, db);
            }

            /// <summary>Điểm giữa đoạn (WCS, giữa cung với đoạn cung) + hướng tiếp tuyến tại đó (vector đơn vị).</summary>
            public Point3d Mid(out Vector3d dir)
            {
                if (!IsArc)
                {
                    var d = B - A;
                    dir = d.Length > 1e-12 ? d.GetNormal() : Vector3d.XAxis;
                    return Geo.Mid(A, B);
                }
                double a = A0 + Sw / 2;
                dir = new Vector3d(-Math.Sin(a), Math.Cos(a), 0);
                return new Point3d(Cx + R * Math.Cos(a), Cy + R * Math.Sin(a), A.Z);
            }
        }

        /// <summary>Tách Line / Arc / Polyline (từng đoạn) / Polyline2d-3d (qua Explode) thành các đoạn; bỏ đoạn dài 0.</summary>
        static void AddSegs(Curve c, ObjectId id, List<Seg> segs)
        {
            string layer = c.Layer;
            if (c is Line l) { AddLine(segs, id, layer, l.StartPoint, l.EndPoint); return; }
            if (c is Arc a) { AddArc(segs, id, layer, a); return; }
            if (c is Polyline pl)
            {
                int n = pl.NumberOfVertices;
                int ns = pl.Closed ? n : n - 1;
                double sg = pl.Normal.Z < 0 ? -1 : 1; // bulge tính theo OCS: pháp tuyến -Z thì chiều cung đảo khi nhìn từ +Z
                for (int i = 0; i < ns; i++)
                {
                    var p = pl.GetPoint3dAt(i);
                    var q = pl.GetPoint3dAt((i + 1) % n);
                    double b = pl.GetBulgeAt(i);
                    if (Math.Abs(b) < 1e-9) AddLine(segs, id, layer, p, q);
                    else AddBulge(segs, id, layer, p, q, b * sg);
                }
                return;
            }
            if (c is Polyline2d || c is Polyline3d)
            {
                var col = new DBObjectCollection();
                try { c.Explode(col); } catch (System.Exception) { }
                foreach (DBObject o in col)
                {
                    if (o is Line l2) AddLine(segs, id, layer, l2.StartPoint, l2.EndPoint);
                    else if (o is Arc a2) AddArc(segs, id, layer, a2);
                    o.Dispose();
                }
            }
        }

        static void AddLine(List<Seg> segs, ObjectId id, string layer, Point3d a, Point3d b)
        {
            double len = a.DistanceTo(b);
            if (len < 1e-9) return;
            segs.Add(new Seg { Id = id, Layer = layer, A = a, B = b, Len = len });
        }

        static void AddArc(List<Seg> segs, ObjectId id, string layer, Arc a)
        {
            var cen = a.Center;
            double sw = a.TotalAngle * (a.Normal.Z < 0 ? -1 : 1);
            var sp = a.StartPoint;
            MakeArc(segs, id, layer, sp, a.EndPoint, cen.X, cen.Y, a.Radius, Math.Atan2(sp.Y - cen.Y, sp.X - cen.X), sw);
        }

        /// <summary>Cung từ p tới q theo bulge (đã đổi dấu theo pháp tuyến): tâm nằm bên trái p→q khi bulge > 0.</summary>
        static void AddBulge(List<Seg> segs, ObjectId id, string layer, Point3d p, Point3d q, double b)
        {
            double dx = q.X - p.X, dy = q.Y - p.Y, chord = Math.Sqrt(dx * dx + dy * dy);
            if (chord < 1e-9) return;
            double k = (1 - b * b) / (4 * b);
            double cx = (p.X + q.X) / 2 - dy * k, cy = (p.Y + q.Y) / 2 + dx * k;
            double r = chord * (1 + b * b) / (4 * Math.Abs(b));
            MakeArc(segs, id, layer, p, q, cx, cy, r, Math.Atan2(p.Y - cy, p.X - cx), 4 * Math.Atan(b));
        }

        static void MakeArc(List<Seg> segs, ObjectId id, string layer, Point3d a, Point3d b, double cx, double cy, double r, double a0, double sw)
        {
            double len = r * Math.Abs(sw);
            if (len < 1e-9) return;
            segs.Add(new Seg { Id = id, Layer = layer, A = a, B = b, IsArc = true, Cx = cx, Cy = cy, R = r, A0 = a0, Sw = sw, Len = len });
        }

        /// <summary>Góc phi có nằm trong cung (a0, quét sw có dấu) không.</summary>
        static bool AngleIn(double phi, double a0, double sw)
        {
            double d = sw >= 0 ? phi - a0 : a0 - phi;
            d %= TwoPi;
            if (d < 0) d += TwoPi;
            return d <= Math.Abs(sw) + 1e-12;
        }

        /// <summary>Độ lệch giữa 2 hướng (không kể chiều), trong [0, π/2].</summary>
        static double AngleDiff(double a, double b)
        {
            double d = Math.Abs(a - b) % Math.PI;
            return Math.Min(d, Math.PI - d);
        }

        /// <summary>
        /// Lưới băm điểm (ô vuông cạnh cs). Collect(đoạn) trả về mọi điểm có thể cách đoạn ≤ cs/2:
        /// lấy mẫu dọc đoạn mỗi cs/2 và gom 3×3 ô quanh mỗi mẫu (điểm cách đoạn ≤ cs/2 thì cách 1 mẫu ≤ 3cs/4 &lt; cs).
        /// </summary>
        sealed class PtGrid
        {
            readonly double _cs;
            readonly Dictionary<long, List<int>> _map = new Dictionary<long, List<int>>();

            public PtGrid(double cs) { _cs = cs > 1e-9 && !double.IsInfinity(cs) && !double.IsNaN(cs) ? cs : 1.0; }

            long Ix(double v) => (long)Math.Floor(v / _cs);

            // trùng khoá (hiếm) chỉ gộp 2 ô thành 1 danh sách -> vẫn đúng, chỉ chậm hơn chút
            static long Key(long ix, long iy) => unchecked(ix * 0x100000001B3L + iy);

            public void Add(int idx, double x, double y)
            {
                long k = Key(Ix(x), Ix(y));
                List<int> l;
                if (!_map.TryGetValue(k, out l)) _map[k] = l = new List<int>(2);
                l.Add(idx);
            }

            public void Collect(Seg s, HashSet<long> cells, List<int> buf)
            {
                buf.Clear();
                cells.Clear();
                double step = _cs / 2;
                int n = (int)Math.Min(2000000, Math.Max(1, Math.Ceiling(s.Len / step)));
                for (int k = 0; k <= n; k++)
                {
                    double x, y;
                    s.PointAt((double)k / n, out x, out y);
                    long ix = Ix(x), iy = Ix(y);
                    for (long dx = -1; dx <= 1; dx++)
                        for (long dy = -1; dy <= 1; dy++)
                        {
                            long key = Key(ix + dx, iy + dy);
                            if (!cells.Add(key)) continue;
                            List<int> l;
                            if (_map.TryGetValue(key, out l)) buf.AddRange(l);
                        }
                }
            }
        }

        // ================================================================== NHÃN KÍCH THƯỚC

        sealed class Lbl
        {
            /// <summary>Tâm chữ (XY), góc chữ (radian), kích thước đã chuẩn hoá.</summary>
            public double X, Y, Ang;
            public string Size;
        }

        static Lbl ReadLabel(Entity e)
        {
            string raw; double ang;
            if (e is MText m) { raw = m.Text; ang = Math.Atan2(m.Direction.Y, m.Direction.X); }
            else { var t = (DBText)e; raw = t.TextString; ang = t.Rotation; }
            var size = ParseSize(raw);
            if (size == null) return null;
            double x, y;
            TextCenter(e, out x, out y);
            return new Lbl { X = x, Y = y, Ang = ang, Size = size };
        }

        /// <summary>Tâm hình của chữ (WCS XY). MText tính theo kiểu căn + bề rộng/cao thực; Text theo khung bao.</summary>
        static void TextCenter(Entity e, out double x, out double y)
        {
            if (e is MText m)
            {
                double w = 0, h = 0;
                try { w = m.ActualWidth; h = m.ActualHeight; } catch (System.Exception) { }
                double cx, cy;
                switch (m.Attachment)
                {
                    case AttachmentPoint.TopLeft: cx = w / 2; cy = -h / 2; break;
                    case AttachmentPoint.TopCenter: cx = 0; cy = -h / 2; break;
                    case AttachmentPoint.TopRight: cx = -w / 2; cy = -h / 2; break;
                    case AttachmentPoint.MiddleLeft: cx = w / 2; cy = 0; break;
                    case AttachmentPoint.MiddleCenter: cx = 0; cy = 0; break;
                    case AttachmentPoint.MiddleRight: cx = -w / 2; cy = 0; break;
                    case AttachmentPoint.BottomLeft: cx = w / 2; cy = h / 2; break;
                    case AttachmentPoint.BottomCenter: cx = 0; cy = h / 2; break;
                    case AttachmentPoint.BottomRight: cx = -w / 2; cy = h / 2; break;
                    default: cx = 0; cy = 0; break;
                }
                var d = m.Direction;
                double dl = Math.Sqrt(d.X * d.X + d.Y * d.Y);
                double ux = dl > 1e-12 ? d.X / dl : 1, uy = dl > 1e-12 ? d.Y / dl : 0;
                x = m.Location.X + ux * cx - uy * cy;
                y = m.Location.Y + uy * cx + ux * cy;
                return;
            }
            var t = e as DBText;
            if (t != null)
            {
                try
                {
                    var ex = t.GeometricExtents; // khung bao trục của chữ xoay: tâm khung = tâm chữ
                    x = (ex.MinPoint.X + ex.MaxPoint.X) / 2;
                    y = (ex.MinPoint.Y + ex.MaxPoint.Y) / 2;
                    return;
                }
                catch (System.Exception) { }
                bool basic = t.HorizontalMode == TextHorizontalMode.TextLeft && t.VerticalMode == TextVerticalMode.TextBase;
                var p = basic ? t.Position : t.AlignmentPoint;
                x = p.X; y = p.Y;
                return;
            }
            x = 0; y = 0;
        }

        const string Num = @"(\d+(?:[.,]\d+)?)";
        static readonly Regex RxPair = new Regex("\u00D8\\s*" + Num + "\\s*/\\s*\u00D8?\\s*" + Num);
        static readonly Regex RxTray = new Regex("(?<![A-Za-z])(MC|TC)\\s*-?\\s*" + Num + "\\s*[xX*]\\s*" + Num, RegexOptions.IgnoreCase);
        static readonly Regex RxRect = new Regex("(?<![\\d.,])" + Num + "\\s*[xX*]\\s*" + Num + "(?!\\d)");
        static readonly Regex RxDn = new Regex("(?<![A-Za-z])DN\\s*" + Num, RegexOptions.IgnoreCase);
        static readonly Regex RxRound = new Regex("\u00D8\\s*" + Num);
        // D250 / D 110 / D110mm (chữ D đứng riêng, số ≥ 15 để tránh mã cửa D1, D2...)
        static readonly Regex RxD = new Regex("(?<![A-Za-z0-9_])D\\s?" + Num + "(?=(?:mm)?(?![A-Za-z0-9]))");
        static readonly Regex RxUni = new Regex(@"\\[Uu]\+([0-9A-Fa-f]{4})");
        static readonly Regex RxPct = new Regex("%%(\\d{3}|[cCdDpP])");
        static readonly Regex RxPhi = new Regex(@"(?i)phi(?=\s*\d)");

        /// <summary>
        /// Đọc kích thước trong chữ và chuẩn hoá: 500X300 / 500×300 / 500*300 -> 500x300; %%c250 / ø250 / phi250 / D250 -> Ø250;
        /// DN 50 -> DN50; mc 200x100 -> MC 200x100; Ø6.35/12.7 -> Ø6.35/Ø12.7. Không có -> null.
        /// </summary>
        static string ParseSize(string raw)
        {
            var s = CleanText(raw);
            if (s.Length == 0) return null;
            Match m;
            if ((m = RxPair.Match(s)).Success) return "\u00D8" + NumOf(m.Groups[1].Value) + "/\u00D8" + NumOf(m.Groups[2].Value);
            if ((m = RxTray.Match(s)).Success) return m.Groups[1].Value.ToUpperInvariant() + " " + NumOf(m.Groups[2].Value) + "x" + NumOf(m.Groups[3].Value);
            if ((m = RxRect.Match(s)).Success) return NumOf(m.Groups[1].Value) + "x" + NumOf(m.Groups[2].Value);
            if ((m = RxDn.Match(s)).Success) return "DN" + NumOf(m.Groups[1].Value);
            if ((m = RxRound.Match(s)).Success) return "\u00D8" + NumOf(m.Groups[1].Value);
            m = RxD.Match(s);
            while (m.Success)
            {
                double v;
                if (double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, IC, out v) && v >= 15) return "\u00D8" + NumOf(m.Groups[1].Value);
                m = m.NextMatch();
            }
            return null;
        }

        /// <summary>Chuẩn số: dấu phẩy thập phân -> chấm, bỏ 0 thừa (12.70 -> 12.7, 0500 -> 500).</summary>
        static string NumOf(string s)
        {
            double v;
            return double.TryParse(s.Replace(',', '.'), NumberStyles.Float, IC, out v) ? v.ToString("0.###", IC) : s;
        }

        /// <summary>Giải mã \U+XXXX, %%c %%d %%p %%nnn; đổi ø ∅ ⌀ Φ φ phi -> Ø, × -> x.</summary>
        static string CleanText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.IndexOf('\\') >= 0) s = RxUni.Replace(s, mm => ((char)int.Parse(mm.Groups[1].Value, NumberStyles.HexNumber, IC)).ToString());
            if (s.IndexOf("%%", StringComparison.Ordinal) >= 0)
                s = RxPct.Replace(s, mm =>
                {
                    string g = mm.Groups[1].Value;
                    switch (char.ToLowerInvariant(g[0]))
                    {
                        case 'c': return "\u00D8";
                        case 'd': return "\u00B0";
                        case 'p': return "\u00B1";
                    }
                    int code;
                    return int.TryParse(g, NumberStyles.Integer, IC, out code) && code > 0 && code < 65536 ? ((char)code).ToString() : mm.Value;
                });
            s = RxPhi.Replace(s, "\u00D8");
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '\u00F8': // ø
                    case '\u2205': // ∅
                    case '\u2300': // ⌀
                    case '\u03A6': // Φ
                    case '\u03C6': // φ
                        sb.Append('\u00D8');
                        break;
                    case '\u00D7': // ×
                        sb.Append('x');
                        break;
                    default:
                        sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }

        static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            foreach (var line in s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                var t = Regex.Replace(line, @"\s+", " ").Trim();
                if (t.Length > 0) return t;
            }
            return "";
        }

        // ================================================================== HÀM PHỤ

        sealed class Acc
        {
            public string Name;
            public int Count;
            public double Sum;
        }

        sealed class Item
        {
            /// <summary>"B" = block (cái), "L" = chiều dài theo layer (đơn vị bản vẽ, đổi m khi xuất).</summary>
            public string Kind, Name;
            /// <summary>Giá trị theo cột: [0..số vùng-1] = vùng, [số vùng] = ngoài vùng.</summary>
            public double[] V;
        }

        sealed class Zone
        {
            public ObjectId Id;
            public Curve Curve;
            public List<Point2d> Poly;
            public double MinX, MinY, MaxX, MaxY, Area;
            public string Name;
            public double NameH = -1, NameY;

            public bool Contains(double x, double y)
                => x >= MinX && x <= MaxX && y >= MinY && y <= MaxY && Geo.Inside(new Point2d(x, y), Poly);
        }

        sealed class BlkHit
        {
            public string Name;
            public Point3d Pos;
            public int Count;
        }

        /// <summary>Chiều dài bản vẽ -> m, làm tròn 3 số lẻ.</summary>
        static double M3(double len) => Math.Round(Settings.ToMeter(len), 3);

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
            catch (System.Exception) { return false; }
        }

        /// <summary>Hỏi từ khoá có nhớ lần trước (Settings "nho." + key).</summary>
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
        static string AskOpt(string msg, string key, string def)
        {
            var d = Settings.Get("nho." + key, def);
            var v = Ask.Text(msg + " (" + BlankMark + " = bỏ trống)", d);
            if (v.Trim() == BlankMark) v = "";
            Settings.Set("nho." + key, v);
            return v;
        }

        static int IndexOfIgnoreCase(IList<string> list, string s)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], s, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>So sánh tự nhiên: Ø100 &lt; Ø250, BLK2 &lt; BLK10, không phân biệt hoa thường.</summary>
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
