using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using XEnterprise.Mep.AutoCAD.Core;

namespace XEnterprise.Mep.AutoCAD.Modules
{
    /// <summary>
    /// Menu XE-Điện: chiếu sáng, dây - máng cáp, ký hiệu thiết bị, tính dòng/CB/sụt áp, thống kê.
    /// Ký hiệu đều tự vẽ bằng code (mm giấy, tâm tại gốc), tên block XE_DIEN_*.
    /// </summary>
    public static class Dien
    {
        // ================================================================== tên block ký hiệu

        const string BlkDownlight = "XE_DIEN_DEN_DOWNLIGHT";
        const string BlkTuyp = "XE_DIEN_DEN_TUYP";
        const string BlkPanel = "XE_DIEN_DEN_PANEL";
        const string BlkOpTran = "XE_DIEN_DEN_OPTRAN";
        const string BlkChongNuoc = "XE_DIEN_DEN_CHONGNUOC";
        const string BlkOCamDon = "XE_DIEN_OCAMDON";
        const string BlkOCamDoi = "XE_DIEN_OCAMDOI";
        const string BlkCongTac1 = "XE_DIEN_CONGTAC1";
        const string BlkCongTac2 = "XE_DIEN_CONGTAC2";
        const string BlkCongTac3 = "XE_DIEN_CONGTAC3";
        const string BlkTuDien = "XE_DIEN_TUDIEN";
        const string BlkHopNoi = "XE_DIEN_HOPNOI";
        const string BlkQuatTran = "XE_DIEN_QUATTRAN";

        /// <summary>Tên block -> tên tiếng Việt (thứ tự này cũng là thứ tự trong bảng thống kê).</summary>
        static readonly string[][] Known =
        {
            new[] { BlkDownlight, "Đèn downlight" },
            new[] { BlkTuyp, "Đèn tuýp" },
            new[] { BlkPanel, "Đèn panel" },
            new[] { BlkOpTran, "Đèn ốp trần" },
            new[] { BlkChongNuoc, "Đèn chống nước" },
            new[] { BlkQuatTran, "Quạt trần" },
            new[] { BlkOCamDon, "Ổ cắm đơn" },
            new[] { BlkOCamDoi, "Ổ cắm đôi" },
            new[] { BlkCongTac1, "Công tắc 1 hạt" },
            new[] { BlkCongTac2, "Công tắc 2 hạt" },
            new[] { BlkCongTac3, "Công tắc 3 hạt" },
            new[] { BlkHopNoi, "Hộp nối" },
            new[] { BlkTuDien, "Tủ điện" },
        };

        static string VnName(string blockName)
        {
            foreach (var k in Known) if (string.Equals(k[0], blockName, StringComparison.OrdinalIgnoreCase)) return k[1];
            return blockName;
        }

        static int KnownIndex(string blockName)
        {
            for (int i = 0; i < Known.Length; i++) if (string.Equals(Known[i][0], blockName, StringComparison.OrdinalIgnoreCase)) return i;
            return int.MaxValue;
        }

        // ================================================================== CHIẾU SÁNG (100-199)

        [CommandMethod("XE_RAIDEN", CommandFlags.Modal)]
        [MepMenu(Menus.DIEN, 110, "ChieuSang", "Rải đèn trong vùng",
            Help = "Chọn vùng (bấm 2 góc, hoặc C chọn polyline kín - kể cả vùng lõm), chọn loại đèn và cách rải: SoLuong = số hàng × số cột, "
                 + "KhoangCach = khoảng cách tối đa (m). Đèn chia đều, hàng ngoài cách mép bằng nửa khoảng cách, vị trí rơi ra ngoài vùng lõm thì bỏ. "
                 + "Ký hiệu xoay theo trục X của UCS (đèn tuýp nằm dọc trục X).")]
        public static void RaiDen() => Cad.Run("XE_RAIDEN", () =>
        {
            var region = Ask.Region("Vùng rải đèn");
            var ucs = Cad.Ed.CurrentUserCoordinateSystem;
            double lx, ly;
            UcsSize(region, ucs, out lx, out ly);
            Cad.Msg("Vùng " + F2(Settings.ToMeter(lx)) + " m × " + F2(Settings.ToMeter(ly)) + " m (theo trục UCS).");

            string loai = Kw("Loại đèn", "dien.raiden.loai", "Downlight", "Downlight", "Tuyp", "Panel", "OpTran", "ChongNuoc");
            string cach = Kw("Cách rải", "dien.raiden.cach", "SoLuong", "SoLuong", "KhoangCach");

            List<Point3d> pts;
            int nx, ny;
            if (cach == "SoLuong")
            {
                ny = Ask.Int("Số hàng (dọc trục Y)", 2, 1, 100, remember: "dien.raiden.hang");
                nx = Ask.Int("Số cột (dọc trục X)", 3, 1, 100, remember: "dien.raiden.cot");
                pts = Geo.CountGrid(region, nx, ny, ucs);
            }
            else
            {
                double sx = Ask.Double("Khoảng cách tối đa giữa các đèn theo trục X (m)", 3, remember: "dien.raiden.sx");
                double sy = Ask.Double("Khoảng cách tối đa theo trục Y (m)", sx);
                double mx = Settings.Mm(sx * 1000), my = Settings.Mm(sy * 1000);
                double cx = Math.Max(1, Math.Ceiling(lx / mx - 1e-9)), cy = Math.Max(1, Math.Ceiling(ly / my - 1e-9));
                if (cx * cy > 10000)
                    throw new UserException("Quá nhiều đèn (" + F0(cx) + " × " + F0(cy) + "). Khoảng cách nhập theo MÉT, kiểm tra lại.");
                pts = Geo.EvenGrid(region, mx, my, ucs, out nx, out ny);
            }

            string blk = "XE_DIEN_DEN_" + loai.ToUpperInvariant();
            string ten = VnName(blk);
            int dropped = nx * ny - pts.Count;
            if (pts.Count == 0)
                throw new UserException("Không có vị trí nào nằm trong vùng (vùng lõm/hẹp) - thử đổi số hàng, số cột hoặc khoảng cách.");

            double rot = UcsXAngle();
            Cad.Tx((tr, db, space) =>
            {
                string layer = Layers.DienDen.Ensure(tr, db);
                var id = EnsureSymbol(tr, db, blk);
                foreach (var p in pts) Blocks.Insert(tr, db, space, id, p, Settings.SymbolScale, rot, layer);
            });

            double dx = Settings.ToMeter(lx / nx), dy = Settings.ToMeter(ly / ny);
            Cad.Msg("Đã rải " + pts.Count + " " + ten.ToLowerInvariant() + ": lưới " + nx + " cột × " + ny + " hàng, khoảng cách thực X = "
                    + (nx > 1 ? F2(dx) + " m" : "- (1 cột)") + ", Y = " + (ny > 1 ? F2(dy) + " m" : "- (1 hàng)")
                    + "; cách mép " + F2(dx / 2) + " m (X), " + F2(dy / 2) + " m (Y).");
            if (dropped > 0) Cad.Msg("Bỏ " + dropped + " vị trí nằm ngoài vùng.");
        });

        // ================================================================== DÂY CÁP (200-299)

        [CommandMethod("XE_DIDAY", CommandFlags.Modal)]
        [MepMenu(Menus.DIEN, 210, "DayCap", "Đi dây nối thiết bị",
            Help = "Chọn kiểu dây (Cung/Thang) rồi chọn lần lượt các thiết bị (block) theo thứ tự nối, Enter để kết thúc (ít nhất 2 thiết bị). "
                 + "Mỗi đoạn là 1 polyline riêng trên layer XE-DIEN-DAY, vẽ ngay khi chọn, dừng cách mép ký hiệu và chữ (tên tủ) khoảng 1 mm giấy; "
                 + "kiểu Cung: các cung cùng lệch về bên trái hướng đi. Chiều dài báo và thống kê tính từ tâm thiết bị (đoạn hở 2 đầu lưu trong XData).")]
        public static void DiDay() => Cad.Run("XE_DIDAY", () =>
        {
            string kieu = Kw("Kiểu dây", "dien.diday.kieu", "Cung", "Cung", "Thang");
            double bulge = kieu == "Cung" ? -WireBulge : 0;

            var first = PickBlock("Chọn thiết bị đầu tiên");
            if (first == null) { Cad.Msg("Chưa chọn thiết bị nào."); return; }
            ObjectId prev = first.Value;
            int segs = 0, skipped = 0;
            double total = 0;
            while (true)
            {
                var next = PickBlock("Chọn thiết bị tiếp theo");
                if (next == null) break;
                if (next.Value == prev) { Cad.Msg("Trùng thiết bị vừa chọn - chọn thiết bị khác."); continue; }
                ObjectId a = prev, b = next.Value;
                double len = Cad.Tx((tr, db, space) => DrawWire(tr, db, space, a, b, bulge, Layers.DienDay.Ensure(tr, db)));
                if (len < 0) skipped++;
                else { segs++; total += len; }
                prev = b;
            }
            if (segs == 0 && skipped == 0) { Cad.Msg("Cần chọn ít nhất 2 thiết bị - chưa vẽ dây nào."); return; }
            Cad.Msg("Đã vẽ " + segs + " đoạn dây, tổng dài " + F2(Settings.ToMeter(total)) + " m (tính từ tâm thiết bị)"
                    + (skipped > 0 ? "; bỏ " + skipped + " đoạn quá ngắn." : "."));
        });

        /// <summary>Tên ứng dụng XData gắn lên dây: ["DAY", đoạn hở 2 đầu (1041 - co giãn theo SCALE)].</summary>
        const string XApp = "XE_DIEN";

        static void SetWireGap(Transaction tr, Database db, Entity e, double gap)
        {
            var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (!rat.Has(XApp))
            {
                rat.UpgradeOpen();
                var rec = new RegAppTableRecord { Name = XApp };
                rat.Add(rec);
                tr.AddNewlyCreatedDBObject(rec, true);
            }
            using (var rb = new ResultBuffer(
                       new TypedValue((int)DxfCode.ExtendedDataRegAppName, XApp),
                       new TypedValue((int)DxfCode.ExtendedDataAsciiString, "DAY"),
                       new TypedValue((int)DxfCode.ExtendedDataDist, gap)))
            {
                e.XData = rb;
            }
        }

        /// <summary>Đoạn hở 2 đầu dây đã lưu bởi XE_DIDAY (đơn vị bản vẽ); không có -> 0.</summary>
        static double WireGap(Entity e)
        {
            ResultBuffer rb;
            try { rb = e.GetXDataForApplication(XApp); }
            catch (System.Exception) { return 0; }
            if (rb == null) return 0;
            using (rb)
            {
                foreach (var tv in rb.AsArray())
                {
                    if (tv.TypeCode != (int)DxfCode.ExtendedDataDist) continue;
                    double g;
                    try { g = Convert.ToDouble(tv.Value, CultureInfo.InvariantCulture); }
                    catch (System.Exception) { return 0; }
                    return g > 0 && !double.IsNaN(g) && !double.IsInfinity(g) ? g : 0;
                }
            }
            return 0;
        }

        /// <summary>Độ phồng cung dây (bulge = tan(góc ở tâm / 4)); 0.25 ≈ cung 56°.</summary>
        const double WireBulge = 0.25;

        /// <summary>Chọn 1 block (Enter -> null). Chọn trượt thì cho chọn lại.</summary>
        static ObjectId? PickBlock(string msg)
        {
            int miss = 0;
            while (true)
            {
                var o = new PromptEntityOptions("\n" + msg + " (Enter = xong)") { AllowNone = true };
                o.SetRejectMessage("\nChỉ chọn block thiết bị.");
                o.AddAllowedClass(typeof(BlockReference), false);
                var r = Cad.Ed.GetEntity(o);
                if (r.Status == PromptStatus.None) return null;
                if (r.Status == PromptStatus.Error)
                {
                    if (++miss > 20) throw new CancelException();
                    Cad.Msg("Chưa chọn được block - chọn lại.");
                    continue;
                }
                if (r.Status != PromptStatus.OK) throw new CancelException();
                bool isTable;
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    isTable = tr.GetObject(r.ObjectId, OpenMode.ForRead) is Table;
                    tr.Commit();
                }
                if (isTable) { Cad.Msg("Đó là bảng, không phải thiết bị - chọn lại."); continue; }
                return r.ObjectId;
            }
        }

        /// <summary>
        /// Vẽ 1 đoạn dây giữa 2 block (nét rút ngắn 2 đầu, đoạn hở ghi vào XData).
        /// Trả về chiều dài tính khối lượng = từ tâm tới tâm theo đúng dạng dây (đơn vị bản vẽ), -1 nếu bỏ qua.
        /// </summary>
        static double DrawWire(Transaction tr, Database db, BlockTableRecord space, ObjectId idA, ObjectId idB, double bulge, string layer)
        {
            var ba = (BlockReference)tr.GetObject(idA, OpenMode.ForRead);
            var bb = (BlockReference)tr.GetObject(idB, OpenMode.ForRead);
            Point3d p = ba.Position;
            Point3d q = new Point3d(bb.Position.X, bb.Position.Y, p.Z);
            if (p.DistanceTo(q) < 1e-6) { Cad.Msg("Hai thiết bị trùng vị trí - bỏ qua đoạn này."); return -1; }

            using (var full = new Polyline(2))
            {
                full.AddVertexAt(0, new Point2d(p.X, p.Y), bulge, 0, 0);
                full.AddVertexAt(1, new Point2d(q.X, q.Y), 0, 0, 0);
                full.Elevation = p.Z;
                double len = full.Length;
                var tanA = full.GetFirstDerivative(full.StartParam).GetNormal();
                var tanB = full.GetFirstDerivative(full.EndParam).GetNormal().Negate();
                double ta = TrimAt(tr, ba, p, tanA, len / 2), tb = TrimAt(tr, bb, q, tanB, len / 2);
                if (ta + tb > len * 0.9) { Cad.Msg("Hai thiết bị quá gần nhau - bỏ qua đoạn này."); return -1; }

                var s = full.GetPointAtDist(ta);
                var e = full.GetPointAtDist(len - tb);
                double keep = len - ta - tb;
                double nb = Math.Abs(bulge) < 1e-12 ? 0 : Math.Tan(4 * Math.Atan(bulge) * keep / len / 4);
                var pl = new Polyline(2);
                pl.SetDatabaseDefaults(db);
                pl.AddVertexAt(0, new Point2d(s.X, s.Y), nb, 0, 0);
                pl.AddVertexAt(1, new Point2d(e.X, e.Y), 0, 0, 0);
                pl.Elevation = p.Z;
                pl.Layer = layer;
                Draw.Add(tr, space, pl);
                SetWireGap(tr, db, pl, Math.Max(0.0, len - pl.Length));
                return len;
            }
        }

        /// <summary>Khoảng rút ngắn ở đầu dây: tới mép ký hiệu/chữ (theo hướng dây) + 1 mm giấy; không tìm thấy mép -> 1.5 mm giấy.</summary>
        static double TrimAt(Transaction tr, BlockReference br, Point3d from, Vector3d dir, double maxLen)
        {
            double edge = EdgeDistance(tr, br, from, dir, maxLen);
            return edge >= 0 ? edge + Settings.Paper(1.0) : Settings.Paper(1.5);
        }

        /// <summary>
        /// Giao xa nhất của tia (from, dir) dài maxLen với block: hình vẽ, chữ trong block (theo khung chữ)
        /// và thuộc tính đang hiện (giá trị thật trong AttributeReference). Không giao -> -1.
        /// </summary>
        static double EdgeDistance(Transaction tr, BlockReference br, Point3d from, Vector3d dir, double maxLen)
        {
            double best = -1;
            using (var ray = new Line(from, from + dir * maxLen))
            {
                void Hit(Entity ent)
                {
                    var pts = new Point3dCollection();
                    ent.IntersectWith(ray, Intersect.OnBothOperands, pts, IntPtr.Zero, IntPtr.Zero);
                    foreach (Point3d x in pts)
                    {
                        double t = (x - from).DotProduct(dir);
                        if (t > best && t <= maxLen + 1e-6) best = t;
                    }
                }

                void HitText(Entity txt)
                {
                    using (var box = TextBox(txt, from.Z))
                        if (box != null) Hit(box);
                }

                var parts = new DBObjectCollection();
                try { br.Explode(parts); }
                catch (Autodesk.AutoCAD.Runtime.Exception) { parts = new DBObjectCollection(); }
                foreach (DBObject o in parts)
                {
                    try
                    {
                        var e = o as Entity;
                        if (e == null) continue;
                        if (e is AttributeDefinition ad)
                        {
                            // thuộc tính thường: chữ thật nằm ở AttributeReference (xét bên dưới); chỉ thuộc tính hằng mới hiện từ định nghĩa
                            if (ad.Constant && !ad.Invisible) HitText(ad);
                        }
                        else if (e is DBText || e is MText) HitText(e);
                        else Hit(e);
                    }
                    catch (Autodesk.AutoCAD.Runtime.Exception) { }
                    finally { o.Dispose(); }
                }

                foreach (ObjectId aid in br.AttributeCollection)
                {
                    try
                    {
                        var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                        if (ar == null || ar.Invisible || string.IsNullOrWhiteSpace(ar.TextString)) continue;
                        HitText(ar);
                    }
                    catch (Autodesk.AutoCAD.Runtime.Exception) { }
                }
            }
            return best;
        }

        /// <summary>
        /// Khung chữ nhật kín bao chữ (DBText/MText/thuộc tính), xoay theo hướng chữ, đặt ở cao độ z (WCS).
        /// Chữ không nằm trên mặt bằng hoặc không đo được theo hướng chữ -> khung bao theo trục WCS. Lỗi -> null.
        /// </summary>
        static Polyline TextBox(Entity t, double z)
        {
            double rot;
            Point3d bp;
            Vector3d nrm;
            if (t is DBText d) { rot = d.Rotation; bp = d.Position; nrm = d.Normal; }
            else if (t is MText m) { rot = m.Rotation; bp = m.Location; nrm = m.Normal; }
            else return null;

            var ext = new Extents3d();
            bool ok = false;
            if (Math.Abs(rot) > 1e-9 && nrm.Z > 0.999)
            {
                try
                {
                    using (var c = (Entity)t.Clone())
                    {
                        c.TransformBy(Matrix3d.Rotation(-rot, Vector3d.ZAxis, bp));
                        ext = c.GeometricExtents;
                        ok = true;
                    }
                }
                catch (Autodesk.AutoCAD.Runtime.Exception) { }
            }
            if (!ok)
            {
                rot = 0;
                try { ext = t.GeometricExtents; }
                catch (Autodesk.AutoCAD.Runtime.Exception) { return null; }
            }
            Point3d a = ext.MinPoint, b = ext.MaxPoint;
            if (b.X - a.X < 1e-9 || b.Y - a.Y < 1e-9) return null;

            var back = Matrix3d.Rotation(rot, Vector3d.ZAxis, bp);
            var corners = new[] { new Point3d(a.X, a.Y, 0), new Point3d(b.X, a.Y, 0), new Point3d(b.X, b.Y, 0), new Point3d(a.X, b.Y, 0) };
            var pl = new Polyline(4);
            for (int i = 0; i < 4; i++)
            {
                var w = corners[i].TransformBy(back);
                pl.AddVertexAt(i, new Point2d(w.X, w.Y), 0, 0, 0);
            }
            pl.Closed = true;
            pl.Elevation = z;
            return pl;
        }

        [CommandMethod("XE_GHIMACH", CommandFlags.Modal)]
        [MepMenu(Menus.DIEN, 220, "DayCap", "Ghi ký hiệu mạch",
            Help = "Nhập tiền tố (mặc định L), số bắt đầu, hậu tố (gõ . để bỏ trống), rồi chọn lần lượt các đoạn dây: mỗi lần ghi 1 ký hiệu "
                 + "(L1, L2...) song song với dây, số tự tăng. Enter để kết thúc; lần sau tự tiếp số.")]
        public static void GhiMach() => Cad.Run("XE_GHIMACH", () =>
        {
            string tien = TextClearable("Tiền tố", "dien.ghimach.tiento", "L");
            int so = Ask.Int("Số bắt đầu", 1, 0, 999999, remember: "dien.ghimach.so");
            string hau = TextClearable("Hậu tố", "dien.ghimach.hauto", "");
            int n = 0;
            while (true)
            {
                string text = tien + so.ToString(CultureInfo.InvariantCulture) + hau;
                var seg = Ask.SegmentOrEnter("Chọn dây để ghi \"" + text + "\"");
                if (seg == null) break;
                var sp = seg.Value;
                Cad.Tx((tr, db, space) =>
                {
                    string layer = Layers.DienGhiChu.Ensure(tr, db);
                    var d = TangentAt(tr, sp);
                    Draw.LabelAtSegment(tr, db, space, sp.At - d, sp.At + d, sp.At, text, Settings.Paper(1), layer);
                });
                so++;
                n++;
                Settings.Set("nho.dien.ghimach.so", so);
            }
            Cad.Msg(n == 0 ? "Chưa ghi ký hiệu nào." : "Đã ghi " + n + " ký hiệu mạch; số tiếp theo: " + tien + so.ToString(CultureInfo.InvariantCulture) + hau + ".");
        });

        /// <summary>Tiếp tuyến đơn vị của đường tại điểm đã chọn (đúng cả với cung của polyline).</summary>
        static Vector3d TangentAt(Transaction tr, Ask.SegmentPick sp)
        {
            try
            {
                var c = (Curve)tr.GetObject(sp.Id, OpenMode.ForRead);
                var p = c.GetClosestPointTo(sp.At, false);
                var d = c.GetFirstDerivative(c.GetParameterAtPoint(p));
                if (d.Length > 1e-12) return d.GetNormal();
            }
            catch (Autodesk.AutoCAD.Runtime.Exception) { }
            var v = sp.B - sp.A;
            return v.Length > 1e-12 ? v.GetNormal() : Vector3d.XAxis;
        }

        [CommandMethod("XE_MANGCAP", CommandFlags.Modal)]
        [MepMenu(Menus.DIEN, 230, "DayCap", "Vẽ máng / thang cáp",
            Help = "Chọn MangCap hoặc ThangCap, nhập rộng × cao (mm; nhớ riêng cho máng và thang), bấm các điểm đường tâm (hoặc C chọn Line/Polyline/Arc). "
                 + "Vẽ 2 nét ±W/2, bịt 2 đầu; thang cáp có thanh ngang cách đều khoảng 300 mm trên các đoạn thẳng. Nhãn MC/TC W×H ghi ngoài máng (layer XE-DIEN-GHICHU).")]
        public static void MangCap() => Cad.Run("XE_MANGCAP", () =>
        {
            string loai = Kw("Loại", "dien.mangcap.loai", "MangCap", "MangCap", "ThangCap");
            bool thang = loai == "ThangCap";
            string key = thang ? "dien.thangcap" : "dien.mangcap";
            double w = Ask.Double("Chiều rộng W (mm)", thang ? 300 : 200, remember: key + ".w");
            double h = Ask.Double("Chiều cao H (mm)", 100, remember: key + ".h");
            string text = (thang ? "TC " : "MC ") + F(w) + "x" + F(h);
            using (var path = Ask.Path(thang ? "đường tâm thang cáp" : "đường tâm máng cáp"))
            {
                CloseIfLooped(path);
                double half = Settings.Mm(w) / 2;
                int rungs = 0;
                Cad.Tx((tr, db, space) =>
                {
                    string layer = Layers.DienMangCap.Ensure(tr, db);
                    var sideA = OffsetSide(path, half);
                    var sideB = OffsetSide(path, -half);
                    if (sideA.Count == 0 || sideB.Count == 0)
                    {
                        foreach (var c in sideA) c.Dispose();
                        foreach (var c in sideB) c.Dispose();
                        throw new UserException("Không vẽ được 2 nét máng: bán kính cung của đường tâm nhỏ hơn W/2 hoặc đường quá ngắn.");
                    }
                    foreach (var c in sideA) AddCurve(tr, db, space, c, layer);
                    foreach (var c in sideB) AddCurve(tr, db, space, c, layer);
                    if (!path.Closed && !sideA[0].Closed && !sideB[0].Closed)
                    {
                        Draw.AddLine(tr, db, space, sideA[0].StartPoint, sideB[0].StartPoint, layer);
                        Draw.AddLine(tr, db, space, sideA[sideA.Count - 1].EndPoint, sideB[sideB.Count - 1].EndPoint, layer);
                    }
                    if (thang) rungs = AddRungs(tr, db, space, path, half, Settings.Mm(RungStepMm), layer);
                    LabelTray(tr, db, space, path, text, half + Settings.Paper(1), Layers.DienGhiChu.Ensure(tr, db));
                });
                Cad.Msg("Đã vẽ " + (thang ? "thang cáp " : "máng cáp ") + text + ", dài " + F2(Settings.ToMeter(path.Length)) + " m"
                        + (thang ? ", " + rungs + " thanh ngang." : "."));
            }
        });

        /// <summary>Bước thanh ngang thang cáp (mm thật).</summary>
        const double RungStepMm = 300;

        /// <summary>
        /// Đường tâm khép kín về hình học nhưng chưa bật cờ Closed (điểm cuối trùng điểm đầu) -> bỏ đỉnh cuối, bật Closed
        /// để không vẽ nắp bịt chéo góc. path là polyline tạm của Ask.Path nên sửa được.
        /// </summary>
        static void CloseIfLooped(Polyline path)
        {
            int n = path.NumberOfVertices;
            if (path.Closed || n < 3) return;
            if (path.StartPoint.DistanceTo(path.EndPoint) > 1e-6 * Math.Max(1.0, path.Length)) return;
            // còn lại ít nhất 3 đỉnh, hoặc 2 đỉnh có cung (2 cung khép thành vòng)
            bool curved = Math.Abs(path.GetBulgeAt(0)) > 1e-9 || Math.Abs(path.GetBulgeAt(1)) > 1e-9;
            if (n == 3 && !curved) return;
            path.RemoveVertexAt(n - 1);
            path.Closed = true;
        }

        static List<Curve> OffsetSide(Curve c, double d)
        {
            var res = new List<Curve>();
            DBObjectCollection col;
            try { col = c.GetOffsetCurves(d); }
            catch (Autodesk.AutoCAD.Runtime.Exception) { return res; }
            foreach (DBObject o in col)
            {
                if (o is Curve cv && cv.GetDistanceAtParameter(cv.EndParam) > 1e-9) res.Add(cv);
                else o.Dispose();
            }
            return res;
        }

        static void AddCurve(Transaction tr, Database db, BlockTableRecord space, Curve c, string layer)
        {
            c.SetDatabaseDefaults(db);
            c.Layer = layer;
            Draw.Add(tr, space, c);
        }

        /// <summary>Thanh ngang thang cáp trên các đoạn thẳng, chừa góc gấp để không thò ra ngoài nét trong.</summary>
        static int AddRungs(Transaction tr, Database db, BlockTableRecord space, Polyline path, double half, double step, string layer)
        {
            int n = path.NumberOfVertices;
            bool closed = path.Closed;
            int segs = closed ? n : n - 1;
            int count = 0;
            for (int i = 0; i < segs; i++)
            {
                if (Math.Abs(path.GetBulgeAt(i)) > 1e-9) continue;
                var a = path.GetPoint3dAt(i);
                var b = path.GetPoint3dAt((i + 1) % n);
                double len = a.DistanceTo(b);
                if (len < 1e-9) continue;
                var u = (b - a) / len;
                var nv = new Vector3d(-u.Y, u.X, 0);
                double c0 = (closed || i > 0) ? Clearance(path, i, half) : 0;
                double c1 = (closed || i + 1 < n - 1) ? Clearance(path, (i + 1) % n, half) : 0;
                double usable = len - c0 - c1;
                if (usable <= 1e-9) continue;
                int k = Math.Max(1, (int)Math.Round(usable / step));
                double s = usable / k;
                for (int j = 1; j < k; j++)
                {
                    var c = a + u * (c0 + s * j);
                    Draw.AddLine(tr, db, space, c + nv * half, c - nv * half, layer);
                    count++;
                }
            }
            return count;
        }

        /// <summary>Khoảng chừa tại đỉnh v: (W/2)·tan(φ/2), φ = góc gấp giữa đoạn vào và đoạn ra.</summary>
        static double Clearance(Polyline pl, int v, double half)
        {
            int n = pl.NumberOfVertices;
            var tin = SegTangent(pl, (v - 1 + n) % n, false);
            var tout = SegTangent(pl, v, true);
            if (tin.Length < 1e-12 || tout.Length < 1e-12) return 0;
            double cos = Math.Max(-1.0, Math.Min(1.0, tin.DotProduct(tout)));
            double phi = Math.Acos(cos);
            if (phi > Math.PI * 0.99) return 1e300;
            return half * Math.Tan(phi / 2);
        }

        /// <summary>Tiếp tuyến đơn vị của đoạn seg tại đầu (atStart) hoặc cuối đoạn.</summary>
        static Vector3d SegTangent(Polyline pl, int seg, bool atStart)
        {
            int n = pl.NumberOfVertices;
            var a = pl.GetPoint3dAt(seg);
            var b = pl.GetPoint3dAt((seg + 1) % n);
            var ch = b - a;
            if (ch.Length < 1e-9) return new Vector3d();
            double th = 4 * Math.Atan(pl.GetBulgeAt(seg));
            return ch.GetNormal().RotateBy(atStart ? -th / 2 : th / 2, Vector3d.ZAxis);
        }

        /// <summary>Nhãn ở giữa đoạn thẳng dài nhất; đường chỉ có cung thì ở giữa cung dài nhất, theo tiếp tuyến.</summary>
        static void LabelTray(Transaction tr, Database db, BlockTableRecord space, Polyline path, string text, double offset, string layer)
        {
            int n = path.NumberOfVertices;
            int segs = path.Closed ? n : n - 1;
            int best = -1;
            double bestLen = 0;
            for (int i = 0; i < segs; i++)
            {
                if (Math.Abs(path.GetBulgeAt(i)) > 1e-9) continue;
                double len = path.GetPoint3dAt(i).DistanceTo(path.GetPoint3dAt((i + 1) % n));
                if (len > bestLen + 1e-9) { best = i; bestLen = len; }
            }
            if (best >= 0)
            {
                var a = path.GetPoint3dAt(best);
                var b = path.GetPoint3dAt((best + 1) % n);
                Draw.LabelAtSegment(tr, db, space, a, b, Geo.Mid(a, b), text, offset, layer);
                return;
            }
            for (int i = 0; i < segs; i++)
            {
                double len = path.GetDistanceAtParameter(i + 1) - path.GetDistanceAtParameter(i);
                if (len > bestLen + 1e-9) { best = i; bestLen = len; }
            }
            if (best < 0) return;
            var m = path.GetPointAtParameter(best + 0.5);
            var d = path.GetFirstDerivative(best + 0.5);
            if (d.Length < 1e-12) return;
            d = d.GetNormal();
            // phía ngoài cung (từ tâm cung ra): chữ thẳng đặt phía trong sẽ cắt nét trong -> luôn ghi phía ngoài
            var outward = new Vector3d();
            try
            {
                var o = m - path.GetArcSegmentAt(best).Center;
                o = new Vector3d(o.X, o.Y, 0);
                if (o.Length > 1e-9) outward = o.GetNormal();
            }
            catch (Autodesk.AutoCAD.Runtime.Exception) { }
            double ang = Geo.ReadableAngle(Math.Atan2(d.Y, d.X));
            var up = new Vector3d(-Math.Sin(ang), Math.Cos(ang), 0);
            if (outward.Length < 1e-9 || up.DotProduct(outward) >= 0)
                Draw.LabelAtSegment(tr, db, space, m - d, m + d, m, text, offset, layer);
            else // "trên" của chữ hướng vào tâm -> treo chữ dưới điểm ngoài cung (căn giữa-đỉnh)
                Draw.AddText(tr, db, space, text, m + outward * offset, Settings.TextHeight, ang, layer,
                    TextHorizontalMode.TextCenter, TextVerticalMode.TextTop);
        }

        // ================================================================== THIẾT BỊ (300-399)

        [CommandMethod("XE_KYHIEUDIEN", CommandFlags.Modal)]
        [MepMenu(Menus.DIEN, 310, "ThietBi", "Chèn ký hiệu điện",
            Help = "Chọn loại: ổ cắm đơn/đôi, công tắc 1-2-3 hạt, tủ điện, hộp nối, quạt trần; nhập góc xoay (độ, theo trục X của UCS) rồi bấm liên tiếp các điểm đặt, "
                 + "Enter để kết thúc. Tủ điện có thuộc tính TEN, tên tự tăng số cuối (DB-1, DB-2...); tên không có số cuối thì tủ sau thêm -2, -3...")]
        public static void KyHieuDien() => Cad.Run("XE_KYHIEUDIEN", () =>
        {
            string loai = Kw("Loại ký hiệu", "dien.kyhieu.loai", "OCamDon",
                "OCamDon", "OCamDoi", "CongTac1", "CongTac2", "CongTac3", "TuDien", "HopNoi", "QuatTran");
            string blk = "XE_DIEN_" + loai.ToUpperInvariant();
            string ten = VnName(blk);
            double gocDef = Settings.GetDouble("nho.dien.kyhieu.goc", 0);
            double goc = Ask.AngleDeg("Góc xoay ký hiệu", gocDef);
            Settings.Set("nho.dien.kyhieu.goc", goc);
            string tenTu = null;
            if (blk == BlkTuDien)
            {
                // tự xử lý nhớ: câu trả lời chỉ có dấu cách (Ask.Text cho phép dấu cách) = Enter = giữ tên đang nhớ
                string tenNho = Settings.Get("nho.dien.kyhieu.tentu", "DB-1").Trim();
                if (tenNho.Length == 0) tenNho = "DB-1";
                tenTu = (Ask.Text("Tên tủ điện", tenNho) ?? "").Trim();
                if (tenTu.Length == 0) tenTu = tenNho;
                Settings.Set("nho.dien.kyhieu.tentu", tenTu);
                if (!EndsWithDigit(tenTu)) Cad.Msg("Tên không có số cuối: các tủ sau sẽ thêm -2, -3...");
            }
            double rot = UcsXAngle() + goc * Math.PI / 180.0;
            int n = 0;
            while (true)
            {
                var p = Ask.PointOrEnter("Điểm đặt " + ten.ToLowerInvariant() + (tenTu != null ? " " + tenTu : "") + " (Enter = xong)");
                if (p == null) break;
                var pos = p.Value;
                string tenNow = tenTu;
                Cad.Tx((tr, db, space) =>
                {
                    string layer = LayerOf(blk).Ensure(tr, db);
                    var id = EnsureSymbol(tr, db, blk);
                    Dictionary<string, string> attrs = null;
                    if (tenNow != null) attrs = new Dictionary<string, string> { { "TEN", tenNow } };
                    var br = Blocks.Insert(tr, db, space, id, pos, Settings.SymbolScale, rot, layer, attrs);
                    KeepAttributesReadable(tr, db, br);
                });
                n++;
                if (tenTu != null)
                {
                    tenTu = NextName(tenTu);
                    Settings.Set("nho.dien.kyhieu.tentu", tenTu);
                }
            }
            Cad.Msg("Đã đặt " + n + " " + ten.ToLowerInvariant() + ".");
        });

        static LayerDef LayerOf(string blk)
        {
            if (blk == BlkTuDien || blk == BlkHopNoi) return Layers.DienTu;
            if (blk == BlkQuatTran || blk.StartsWith("XE_DIEN_DEN_", StringComparison.Ordinal)) return Layers.DienDen;
            return Layers.DienOCam;
        }

        /// <summary>Xoay thuộc tính về góc đọc được (không lộn ngược) khi block xoay > 90°.</summary>
        static void KeepAttributesReadable(Transaction tr, Database db, BlockReference br)
        {
            foreach (ObjectId id in br.AttributeCollection)
            {
                var ar = tr.GetObject(id, OpenMode.ForWrite) as AttributeReference;
                if (ar == null) continue;
                double r = Geo.ReadableAngle(ar.Rotation);
                if (Math.Abs(r - ar.Rotation) < 1e-9) continue;
                ar.Rotation = r;
                try { ar.AdjustAlignment(db); } catch (Autodesk.AutoCAD.Runtime.Exception) { }
            }
        }

        static bool IsAsciiDigit(char c) => c >= '0' && c <= '9';

        static bool EndsWithDigit(string s) => !string.IsNullOrEmpty(s) && IsAsciiDigit(s[s.Length - 1]);

        /// <summary>
        /// Tăng số cuối của tên: DB-1 -> DB-2, MSB-09 -> MSB-10.
        /// Không có số cuối -> thêm số 2: DB-A -> DB-A-2 (lần sau DB-A-3), TĐ- -> TĐ-2.
        /// </summary>
        static string NextName(string s)
        {
            int end = s.Length, start = end;
            while (start > 0 && IsAsciiDigit(s[start - 1])) start--;
            long v;
            if (start == end || !long.TryParse(s.Substring(start), NumberStyles.None, CultureInfo.InvariantCulture, out v) || v == long.MaxValue)
            {
                char last = s.Length > 0 ? s[s.Length - 1] : '-';
                return s + (last == '-' || last == '_' || last == '.' || last == ' ' ? "2" : "-2");
            }
            string digits = s.Substring(start);
            string next = (v + 1).ToString(CultureInfo.InvariantCulture);
            if (next.Length < digits.Length) next = next.PadLeft(digits.Length, '0');
            return s.Substring(0, start) + next;
        }

        // ================================================================== TÍNH TOÁN (400-499)

        /// <summary>Điện trở suất đồng (Ω·mm²/m).</summary>
        const double RhoCu = 0.0225;

        static readonly int[] CbRatings = { 6, 10, 16, 20, 25, 32, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800, 1000, 1250, 1600 };
        static readonly double[] CableSizes = { 1.5, 2.5, 4, 6, 10, 16, 25, 35, 50, 70, 95, 120, 150, 185, 240, 300, 400, 500, 630 };

        [CommandMethod("XE_TINHDONG", CommandFlags.Modal)]
        [MepMenu(Menus.DIEN, 410, "TinhToan", "Tính dòng điện và chọn CB",
            Help = "Tính sơ bộ: nhập P (kW), hệ MotPha/BaPha, U (mặc định 220/380 V), cosφ -> dòng I = P/(U·cosφ) hoặc P/(√3·U·cosφ) và CB gợi ý "
                 + "(định mức chuẩn nhỏ nhất ≥ 1,25·I). Tuỳ chọn tính sụt áp dây lõi đồng (ρ = 0,0225 Ω·mm²/m) theo L (m), S (mm²), bỏ qua cảm kháng: "
                 + "ΔU = 2·ρ·L·I/S (1 pha) hoặc √3·ρ·L·I·cosφ/S (3 pha); cảnh báo nếu ΔU > 5 % và gợi ý tiết diện. Chỉ là tính sơ bộ, cần kiểm tra lại theo tiêu chuẩn.")]
        public static void TinhDong() => Cad.Run("XE_TINHDONG", () =>
        {
            double p = Ask.Double("Công suất P (kW)", 10, remember: "dien.tinhdong.p");
            string he = Kw("Hệ điện", "dien.tinhdong.he", "MotPha", "MotPha", "BaPha");
            bool ba = he == "BaPha";
            double u = Ask.Double("Điện áp U (V)" + (ba ? " - điện áp dây" : " - điện áp pha"), ba ? 380 : 220,
                remember: ba ? "dien.tinhdong.u3" : "dien.tinhdong.u1");
            double cosDef = Settings.GetDouble("nho.dien.tinhdong.cos", 0.85);
            if (cosDef <= 0 || cosDef > 1) cosDef = 0.85;
            double cos = Ask.Double("Hệ số công suất cosφ", cosDef);
            if (cos > 1) throw new UserException("cosφ phải trong khoảng (0; 1].");
            Settings.Set("nho.dien.tinhdong.cos", cos);

            double i = ba ? p * 1000 / (Math.Sqrt(3) * u * cos) : p * 1000 / (u * cos);
            double iMin = 1.25 * i;
            int cb = -1;
            foreach (var r in CbRatings) if (r >= iMin - 1e-9) { cb = r; break; }

            Cad.Msg("=== TÍNH DÒNG ĐIỆN (sơ bộ) ===");
            Cad.Msg("P = " + F(p) + " kW, " + (ba ? "3 pha" : "1 pha") + ", U = " + F(u) + " V, cosφ = " + F(cos));
            Cad.Msg("I = " + (ba ? "P/(√3·U·cosφ)" : "P/(U·cosφ)") + " = " + F2(i) + " A");
            Cad.Msg("1,25·I = " + F2(iMin) + " A  ->  " + (cb > 0 ? "CB gợi ý: " + cb + " A" : "vượt 1600 A: cần tính riêng (ACB / chia nhiều lộ)"));

            if (Kw("Tính sụt áp", "dien.tinhdong.sutap", "Khong", "Co", "Khong") != "Co") return;
            double len = Ask.Double("Chiều dài dây L (m)", 30, remember: "dien.tinhdong.l");
            double s = Ask.Double("Tiết diện lõi đồng S (mm²)", 4, remember: "dien.tinhdong.s");
            // 1 pha (đi + về): ΔU = 2·ρ·L·I/S ; 3 pha: ΔU = √3·ρ·L·I·cosφ/S - bỏ qua cảm kháng (theo đặc tả, 1 pha tính bảo thủ không nhân cosφ)
            double du = ba ? Math.Sqrt(3) * RhoCu * len * i * cos / s : 2 * RhoCu * len * i / s;
            double pct = du / u * 100;
            Cad.Msg("ΔU = " + (ba ? "√3·ρ·L·I·cosφ/S" : "2·ρ·L·I/S") + " = " + F2(du) + " V = " + F2(pct) + " % (L = " + F(len) + " m, S = " + F(s) + " mm², đồng)");
            if (pct > 5 + 1e-9)
            {
                double sNeed = s * pct / 5;
                double sStd = -1;
                foreach (var c in CableSizes) if (c >= sNeed - 1e-9) { sStd = c; break; }
                Cad.Msg("CẢNH BÁO: sụt áp vượt 5 %. Tiết diện tối thiểu để ΔU ≤ 5 %: " + F2(sNeed) + " mm²"
                        + (sStd > 0 ? " -> chọn " + F(sStd) + " mm²." : " (vượt dãy chuẩn, chia nhiều sợi song song)."));
            }
            else Cad.Msg("Sụt áp ≤ 5 %: đạt.");
        });

        // ================================================================== THỐNG KÊ (500-599)

        [CommandMethod("XE_TKDIEN", CommandFlags.Modal)]
        [MepMenu(Menus.DIEN, 510, "ThongKe", "Thống kê thiết bị điện",
            Help = "Chọn vùng (Enter = cả bản vẽ): đếm block XE_DIEN_* và block nằm trên layer XE-DIEN-*, nhóm theo tên; cộng tổng chiều dài dây "
                 + "trên layer XE-DIEN-DAY (m) - dây vẽ bằng XE_DIDAY tính tới tâm thiết bị (cộng đoạn hở 2 đầu). Kết quả in dòng lệnh, xuất bảng AutoCAD và/hoặc Excel.")]
        public static void ThongKe() => Cad.Run("XE_TKDIEN", () =>
        {
            var ids = Ask.SelectOrAll("Chọn vùng thống kê", Ask.TypeFilter("INSERT,LWPOLYLINE,POLYLINE,LINE,ARC"));
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            double wire = 0;
            Cad.Tx((tr, db, space) =>
            {
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null || e is Table) continue;
                    if (e is BlockReference br)
                    {
                        string name = Blocks.EffectiveName(tr, br);
                        bool ht = name.StartsWith("XE_DIEN_", StringComparison.OrdinalIgnoreCase);
                        bool onLayer = br.Layer.StartsWith("XE-DIEN-", StringComparison.OrdinalIgnoreCase);
                        if (!ht && !onLayer) continue;
                        int c;
                        counts.TryGetValue(name, out c);
                        counts[name] = c + Blocks.SoLuong(br);
                    }
                    else if (e is Curve cv && string.Equals(cv.Layer, Layers.DienDay.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        try { wire += cv.GetDistanceAtParameter(cv.EndParam) - cv.GetDistanceAtParameter(cv.StartParam) + WireGap(cv); }
                        catch (Autodesk.AutoCAD.Runtime.Exception) { }
                    }
                }
            });
            if (counts.Count == 0 && wire <= 0)
            {
                Cad.Msg("Không có thiết bị điện (block XE_DIEN_* hoặc trên layer XE-DIEN-*) hay dây dẫn nào trong vùng chọn.");
                return;
            }

            var names = new List<string>(counts.Keys);
            names.Sort((a, b) =>
            {
                int c = KnownIndex(a).CompareTo(KnownIndex(b));
                return c != 0 ? c : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
            var rows = new List<object[]>();
            int total = 0, stt = 0;
            foreach (var nm in names)
            {
                rows.Add(new object[] { ++stt, VnName(nm), "cái", counts[nm] });
                total += counts[nm];
            }
            rows.Add(new object[] { "", "TỔNG THIẾT BỊ", "cái", total });
            rows.Add(new object[] { "", "Dây dẫn (layer " + Layers.DienDay.Name + ", tính tới tâm thiết bị)", "m", Math.Round(Settings.ToMeter(wire), 2) });
            Report.Show("THỐNG KÊ THIẾT BỊ ĐIỆN", new[] { "STT", "Thiết bị", "Đơn vị", "Số lượng" }, rows, "ThongKeDien");
        });

        // ================================================================== KÝ HIỆU (mm giấy, tâm tại gốc)

        static ObjectId EnsureSymbol(Transaction tr, Database db, string name)
        {
            return Blocks.Ensure(tr, db, name, (btr, t) =>
            {
                Action<Entity> put = e => PutInBlock(t, db, btr, e);
                switch (name)
                {
                    case BlkDownlight: // tròn Ø4 + chữ X (đèn chung)
                    {
                        put(Cir(2.0));
                        double k = 2.0 * Math.Sqrt(0.5);
                        put(Ln(-k, -k, k, k));
                        put(Ln(-k, k, k, -k));
                        break;
                    }
                    case BlkTuyp: // bóng dài 8 × 1.5 dọc trục X
                        put(Rect(-4, -0.75, 4, 0.75));
                        put(Ln(-3.2, 0, 3.2, 0));
                        break;
                    case BlkPanel: // khung đôi 6 × 6
                        put(Rect(-3, -3, 3, 3));
                        put(Rect(-2.3, -2.3, 2.3, 2.3));
                        break;
                    case BlkOpTran: // 2 vòng tròn đồng tâm Ø5 / Ø2.4
                        put(Cir(2.5));
                        put(Cir(1.2));
                        break;
                    case BlkChongNuoc: // hộp bo tròn 8 × 2.4 + bóng
                        put(PlBulge(true, -2.8, -1.2, 0, 2.8, -1.2, 1, 2.8, 1.2, 0, -2.8, 1.2, 1));
                        put(Ln(-2.8, 0, 2.8, 0));
                        break;
                    case BlkOCamDon:
                    case BlkOCamDoi: // vòm bán nguyệt R2 + chân; 1 hoặc 2 vạch
                    {
                        put(new Arc(Point3d.Origin, Vector3d.ZAxis, 2.0, 0, Math.PI));
                        put(Ln(-2, 0, 2, 0));
                        if (name == BlkOCamDon) put(Ln(0, 2, 0, 3.2));
                        else
                        {
                            double y = Math.Sqrt(4 - 0.7 * 0.7);
                            put(Ln(-0.7, y, -0.7, 3.2));
                            put(Ln(0.7, y, 0.7, 3.2));
                        }
                        break;
                    }
                    case BlkCongTac1:
                    case BlkCongTac2:
                    case BlkCongTac3: // tròn Ø1.6 + cần gạt 45° + số vạch = số hạt
                    {
                        int gang = name == BlkCongTac1 ? 1 : name == BlkCongTac2 ? 2 : 3;
                        put(Cir(0.8));
                        double c = Math.Sqrt(0.5);
                        put(Ln(0.8 * c, 0.8 * c, 4.0 * c, 4.0 * c));
                        for (int i = 0; i < gang; i++)
                        {
                            double r = 4.0 - 0.7 * i;
                            put(Ln(r * c, r * c, r * c + c, r * c - c));
                        }
                        break;
                    }
                    case BlkTuDien: // chữ nhật 6 × 3, tô nửa tam giác + thuộc tính TEN
                    {
                        put(Rect(-3, -1.5, 3, 1.5));
                        put(Ln(-3, -1.5, 3, 1.5));
                        put(new Solid(new Point3d(-3, -1.5, 0), new Point3d(3, -1.5, 0), new Point3d(3, 1.5, 0)));
                        double h = Settings.TextPaperHeight;
                        PutAttributeInBlock(t, db, btr, "TEN", "Tên tủ điện", "DB-1", new Point3d(0, 1.5 + 0.8 + h / 2, 0), h);
                        break;
                    }
                    case BlkHopNoi: // ô vuông 3 × 3 + chữ X
                        put(Rect(-1.5, -1.5, 1.5, 1.5));
                        put(Ln(-1.5, -1.5, 1.5, 1.5));
                        put(Ln(-1.5, 1.5, 1.5, -1.5));
                        break;
                    case BlkQuatTran: // bầu Ø2 + 3 cánh hình lá
                        put(Cir(1.0));
                        foreach (var deg in new[] { 90.0, 210.0, 330.0 })
                        {
                            double a = deg * Math.PI / 180;
                            double cx = Math.Cos(a), cy = Math.Sin(a);
                            put(PlBulge(true, 1.0 * cx, 1.0 * cy, 0.35, 3.8 * cx, 3.8 * cy, 0.35));
                        }
                        break;
                    default:
                        put(Cir(2.0));
                        break;
                }
            });
        }

        /// <summary>
        /// Thêm hình vào định nghĩa block: layer 0, màu/nét/độ dày ByBlock.
        /// (Thay cho Blocks.Put của Core: Core gán LinetypeId = ObjectId.Null -> lỗi eNullObjectId.)
        /// </summary>
        static void PutInBlock(Transaction tr, Database db, BlockTableRecord btr, Entity e)
        {
            e.SetDatabaseDefaults(db);
            e.Layer = "0";
            e.Color = Color.FromColorIndex(ColorMethod.ByBlock, 0);
            e.LinetypeId = db.ByBlockLinetype;
            e.LineWeight = LineWeight.ByBlock;
            btr.AppendEntity(e);
            tr.AddNewlyCreatedDBObject(e, true);
        }

        /// <summary>Thuộc tính căn giữa (MiddleCenter) trong định nghĩa block, kiểu chữ XE_TEXT.</summary>
        static void PutAttributeInBlock(Transaction tr, Database db, BlockTableRecord btr, string tag, string prompt, string defValue, Point3d pos, double height)
        {
            var ad = new AttributeDefinition();
            ad.SetDatabaseDefaults(db);
            ad.Tag = tag;
            ad.Prompt = prompt;
            ad.TextString = defValue ?? "";
            ad.TextStyleId = Draw.EnsureTextStyle(tr, db);
            ad.Height = height;
            ad.Position = pos;
            ad.HorizontalMode = TextHorizontalMode.TextCenter;
            ad.VerticalMode = TextVerticalMode.TextVerticalMid;
            ad.AlignmentPoint = pos;
            PutInBlock(tr, db, btr, ad);
            ad.AdjustAlignment(db);
        }

        static Circle Cir(double r) => new Circle(Point3d.Origin, Vector3d.ZAxis, r);

        static Line Ln(double x0, double y0, double x1, double y1) => new Line(new Point3d(x0, y0, 0), new Point3d(x1, y1, 0));

        static Polyline Rect(double x0, double y0, double x1, double y1) => PlBulge(true, x0, y0, 0, x1, y0, 0, x1, y1, 0, x0, y1, 0);

        /// <summary>Polyline từ bộ ba (x, y, bulge).</summary>
        static Polyline PlBulge(bool closed, params double[] xyb)
        {
            var pl = new Polyline(xyb.Length / 3);
            for (int i = 0; i + 2 < xyb.Length; i += 3) pl.AddVertexAt(i / 3, new Point2d(xyb[i], xyb[i + 1]), xyb[i + 2], 0, 0);
            pl.Closed = closed;
            return pl;
        }

        // ================================================================== tiện ích

        static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        static string F2(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);

        static string F0(double v) => v.ToString("0", CultureInfo.InvariantCulture);

        /// <summary>Góc trục X của UCS hiện hành (trên mặt phẳng XY của WCS).</summary>
        static double UcsXAngle()
        {
            var x = Cad.Ed.CurrentUserCoordinateSystem.CoordinateSystem3d.Xaxis;
            return Math.Atan2(x.Y, x.X);
        }

        /// <summary>Kích thước khung bao của đa giác theo trục UCS.</summary>
        static void UcsSize(IList<Point3d> poly, Matrix3d ucs, out double lx, out double ly)
        {
            var inv = ucs.Inverse();
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var p in poly)
            {
                var q = p.TransformBy(inv);
                x0 = Math.Min(x0, q.X); x1 = Math.Max(x1, q.X);
                y0 = Math.Min(y0, q.Y); y1 = Math.Max(y1, q.Y);
            }
            lx = x1 - x0;
            ly = y1 - y0;
        }

        /// <summary>Hỏi từ khoá, nhớ lựa chọn lần trước làm mặc định.</summary>
        static string Kw(string msg, string key, string def, params string[] keywords)
        {
            string d = Settings.Get("nho." + key, def);
            if (Array.IndexOf(keywords, d) < 0) d = def;
            string v = Ask.Keyword(msg, d, keywords);
            if (Array.IndexOf(keywords, v) < 0) v = d;
            Settings.Set("nho." + key, v);
            return v;
        }

        /// <summary>
        /// Hỏi chuỗi có nhớ; Enter (hoặc chỉ gõ dấu cách) = giữ giá trị cũ, gõ "." = để trống (quy ước "." của AutoCAD).
        /// </summary>
        static string TextClearable(string msg, string key, string def)
        {
            string cur = Settings.Get("nho." + key, def).Trim();
            string v = (Ask.Text(msg + " (. = để trống)", cur) ?? "").Trim();
            if (v.Length == 0) v = cur;
            else if (v == ".") v = "";
            Settings.Set("nho." + key, v);
            return v;
        }
    }
}
