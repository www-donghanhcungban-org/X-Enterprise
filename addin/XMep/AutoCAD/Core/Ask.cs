using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>
    /// Hỏi người dùng trên dòng lệnh. QUY ƯỚC:
    ///  - Mọi điểm trả về đều ở toạ độ WCS (đã đổi từ UCS).
    ///  - Esc -> ném CancelException (Cad.Run sẽ in "*Huỷ*").
    ///  - remember: khoá để nhớ giá trị lần trước làm mặc định lần sau.
    ///  - Từ khoá (keyword) viết không dấu, không cách: "Co", "Khong", "Chon"...
    /// </summary>
    public static class Ask
    {
        static Editor Ed => Cad.Ed;
        static Matrix3d Ucs => Ed.CurrentUserCoordinateSystem;

        public static Point3d ToWcs(Point3d ucsPt) => ucsPt.TransformBy(Ucs);
        public static Point3d ToUcs(Point3d wcsPt) => wcsPt.TransformBy(Ucs.Inverse());

        static void Check(PromptResult r)
        {
            if (r.Status == PromptStatus.Cancel || r.Status == PromptStatus.Error) throw new CancelException();
        }

        // ------------------------------------------------------------------ số, chữ

        public static double Double(string msg, double def, bool allowZero = false, bool allowNegative = false, string remember = null)
        {
            if (remember != null) def = Settings.GetDouble("nho." + remember, def);
            var o = new PromptDoubleOptions("\n" + msg)
            {
                DefaultValue = def,
                UseDefaultValue = true,
                AllowZero = allowZero,
                AllowNegative = allowNegative,
                AllowNone = true,
            };
            var r = Ed.GetDouble(o);
            double v;
            if (r.Status == PromptStatus.None) v = def;
            else { Check(r); v = r.Value; }
            if (remember != null) Settings.Set("nho." + remember, v);
            return v;
        }

        public static int Int(string msg, int def, int min = int.MinValue, int max = int.MaxValue, string remember = null)
        {
            if (remember != null) def = Settings.GetInt("nho." + remember, def);
            if (def < min) def = min;
            if (def > max) def = max;
            var o = new PromptIntegerOptions("\n" + msg)
            {
                DefaultValue = def,
                UseDefaultValue = true,
                AllowNone = true,
                AllowZero = min <= 0 && max >= 0,
                AllowNegative = min < 0,
            };
            if (min != int.MinValue) o.LowerLimit = min;
            if (max != int.MaxValue) o.UpperLimit = max;
            var r = Ed.GetInteger(o);
            int v;
            if (r.Status == PromptStatus.None) v = def;
            else { Check(r); v = r.Value; }
            if (remember != null) Settings.Set("nho." + remember, v);
            return v;
        }

        /// <summary>Nhập chuỗi (cho phép dấu cách). Enter = giữ mặc định.</summary>
        public static string Text(string msg, string def = "", string remember = null)
        {
            if (remember != null) def = Settings.Get("nho." + remember, def);
            var o = new PromptStringOptions("\n" + msg + (string.IsNullOrEmpty(def) ? "" : " <" + def + ">") + ": ") { AllowSpaces = true };
            var r = Ed.GetString(o);
            Check(r);
            // chỉ gõ dấu cách rồi Enter cũng coi như Enter (giữ mặc định)
            var v = string.IsNullOrWhiteSpace(r.StringResult) ? def : r.StringResult;
            if (remember != null) Settings.Set("nho." + remember, v);
            return v;
        }

        /// <summary>Chọn 1 từ khoá. Enter = def. Trả về đúng chuỗi từ khoá.</summary>
        public static string Keyword(string msg, string def, params string[] keywords)
        {
            var o = new PromptKeywordOptions("\n" + msg) { AllowNone = true, AppendKeywordsToMessage = true };
            foreach (var k in keywords) o.Keywords.Add(k);
            if (!string.IsNullOrEmpty(def)) o.Keywords.Default = def;
            var r = Ed.GetKeywords(o);
            if (r.Status == PromptStatus.None) return def;
            Check(r);
            return string.IsNullOrEmpty(r.StringResult) ? def : r.StringResult;
        }

        /// <summary>Hỏi Có/Không (từ khoá Co/Khong).</summary>
        public static bool YesNo(string msg, bool def) => Keyword(msg, def ? "Co" : "Khong", "Co", "Khong") == "Co";

        // ------------------------------------------------------------------ điểm

        public static Point3d Point(string msg)
        {
            var r = Ed.GetPoint(new PromptPointOptions("\n" + msg));
            Check(r);
            return ToWcs(r.Value);
        }

        /// <summary>Lấy điểm có dây chun từ basePt (WCS).</summary>
        public static Point3d Point(string msg, Point3d basePt)
        {
            var o = new PromptPointOptions("\n" + msg) { UseBasePoint = true, BasePoint = ToUcs(basePt), UseDashedLine = true };
            var r = Ed.GetPoint(o);
            Check(r);
            return ToWcs(r.Value);
        }

        /// <summary>Lấy điểm; Enter -> null.</summary>
        public static Point3d? PointOrEnter(string msg, Point3d? basePt = null)
        {
            var o = new PromptPointOptions("\n" + msg) { AllowNone = true };
            if (basePt.HasValue) { o.UseBasePoint = true; o.BasePoint = ToUcs(basePt.Value); o.UseDashedLine = true; }
            var r = Ed.GetPoint(o);
            if (r.Status == PromptStatus.None) return null;
            Check(r);
            return ToWcs(r.Value);
        }

        /// <summary>Góc đối diện của hình chữ nhật (khung chun) từ basePt (WCS).</summary>
        public static Point3d Corner(string msg, Point3d basePt)
        {
            var r = Ed.GetCorner(new PromptCornerOptions("\n" + msg, ToUcs(basePt)));
            Check(r);
            return ToWcs(r.Value);
        }

        /// <summary>Nhập góc theo ĐỘ, trả về ĐỘ (đổi sang radian: * Math.PI / 180).</summary>
        public static double AngleDeg(string msg, double defDeg)
        {
            var o = new PromptDoubleOptions("\n" + msg + " (độ)") { DefaultValue = defDeg, UseDefaultValue = true, AllowNone = true, AllowNegative = true, AllowZero = true };
            var r = Ed.GetDouble(o);
            if (r.Status == PromptStatus.None) return defDeg;
            Check(r);
            return r.Value;
        }

        // ------------------------------------------------------------------ đối tượng

        /// <summary>Chọn 1 đối tượng, giới hạn kiểu (nếu có).</summary>
        public static ObjectId Entity(string msg, params Type[] allowed)
        {
            return EntityWithPoint(msg, allowed).Id;
        }

        public struct Picked
        {
            public ObjectId Id;
            public Point3d Point; // WCS
        }

        public static Picked EntityWithPoint(string msg, params Type[] allowed)
        {
            var o = new PromptEntityOptions("\n" + msg);
            if (allowed != null && allowed.Length > 0)
            {
                o.SetRejectMessage("\nĐối tượng không hợp lệ, chọn lại.");
                foreach (var t in allowed) o.AddAllowedClass(t, false);
            }
            var r = Ed.GetEntity(o);
            Check(r);
            return new Picked { Id = r.ObjectId, Point = ToWcs(r.PickedPoint) };
        }

        /// <summary>Chọn nhiều đối tượng. Không chọn gì -> mảng rỗng.</summary>
        public static ObjectId[] Select(string msg, SelectionFilter filter = null)
        {
            var o = new PromptSelectionOptions { MessageForAdding = "\n" + msg };
            var r = filter == null ? Ed.GetSelection(o) : Ed.GetSelection(o, filter);
            if (r.Status == PromptStatus.Cancel) throw new CancelException();
            if (r.Status != PromptStatus.OK || r.Value == null) return new ObjectId[0];
            return r.Value.GetObjectIds();
        }

        /// <summary>
        /// Chọn nhiều đối tượng; nếu bấm Enter không chọn gì -> lấy TẤT CẢ đối tượng (khớp filter) trong không gian hiện hành.
        /// </summary>
        public static ObjectId[] SelectOrAll(string msg, SelectionFilter filter = null)
        {
            var o = new PromptSelectionOptions { MessageForAdding = "\n" + msg + " (Enter = chọn tất cả)" };
            var r = filter == null ? Ed.GetSelection(o) : Ed.GetSelection(o, filter);
            if (r.Status == PromptStatus.Cancel) throw new CancelException();
            if (r.Status == PromptStatus.OK && r.Value != null && r.Value.Count > 0) return r.Value.GetObjectIds();

            var list = new List<TypedValue>();
            if (filter != null) list.AddRange(filter.GetFilter());
            string tab = "Model";
            try
            {
                // đang vẽ trong Model qua khung nhìn của layout thì vẫn là Model (CTAB lúc đó là tên layout)
                var db = Cad.Db;
                if (db.CurrentSpaceId != SymbolUtilityServices.GetBlockModelSpaceId(db))
                    tab = Convert.ToString(Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("CTAB"));
            }
            catch { }
            list.Add(new TypedValue(410, tab));
            var all = Ed.SelectAll(new SelectionFilter(list.ToArray()));
            if (all.Status != PromptStatus.OK || all.Value == null) return new ObjectId[0];
            Cad.Msg("Đã lấy tất cả: " + all.Value.Count + " đối tượng.");
            return all.Value.GetObjectIds();
        }

        /// <summary>Kết quả chọn 1 đoạn của Line/Polyline/Arc (WCS).</summary>
        public struct SegmentPick
        {
            public ObjectId Id;
            /// <summary>Hai đầu đoạn (với cung: hai đầu cung).</summary>
            public Point3d A, B;
            /// <summary>Điểm trên đoạn gần chỗ bấm nhất.</summary>
            public Point3d At;
            public string Layer;
        }

        /// <summary>
        /// Chọn 1 đoạn của Line/Polyline/Arc. Enter -> null (để kết thúc vòng lặp). Esc -> CancelException.
        /// </summary>
        public static SegmentPick? SegmentOrEnter(string msg)
        {
            var o = new PromptEntityOptions("\n" + msg + " (Enter = xong)") { AllowNone = true };
            o.SetRejectMessage("\nChỉ chọn Line / Polyline / Arc.");
            o.AddAllowedClass(typeof(Line), false);
            o.AddAllowedClass(typeof(Polyline), false);
            o.AddAllowedClass(typeof(Arc), false);
            var r = Ed.GetEntity(o);
            if (r.Status == PromptStatus.None) return null;
            Check(r);
            var pick = ToWcs(r.PickedPoint);
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                var c = (Curve)tr.GetObject(r.ObjectId, OpenMode.ForRead);
                var res = new SegmentPick { Id = r.ObjectId, Layer = c.Layer };
                var cp = c.GetClosestPointTo(new Point3d(pick.X, pick.Y, c.StartPoint.Z), false);
                res.At = cp;
                if (c is Line l) { res.A = l.StartPoint; res.B = l.EndPoint; }
                else if (c is Polyline pl)
                {
                    Point3d a, b;
                    int seg = Geo.NearestSegment(pl, cp, out a, out b);
                    if (Math.Abs(pl.GetBulgeAt(seg)) > 1e-9)
                    {
                        // đoạn cung: dùng hướng tiếp tuyến tại điểm bấm (không dùng dây cung)
                        var d = pl.GetFirstDerivative(cp).GetNormal();
                        a = cp - d; b = cp + d;
                    }
                    res.A = a; res.B = b;
                }
                else if (c is Arc arc)
                {
                    // hướng tiếp tuyến tại điểm bấm
                    var d = arc.GetFirstDerivative(arc.GetParameterAtPoint(cp)).GetNormal();
                    res.A = cp - d; res.B = cp + d;
                }
                tr.Commit();
                return res;
            }
        }

        /// <summary>Bộ lọc theo kiểu DXF, VD "LINE,LWPOLYLINE,ARC" hoặc "INSERT".</summary>
        public static SelectionFilter TypeFilter(string dxfTypes)
        {
            return new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, dxfTypes) });
        }

        // ------------------------------------------------------------------ đường đi, vùng

        /// <summary>
        /// Lấy đường đi: bấm liên tiếp các điểm (Enter kết thúc, U lùi 1 điểm),
        /// hoặc gõ C (Chon) để chọn Line/Polyline/Arc có sẵn.
        /// Trả về Polyline TẠM (chưa thêm vào bản vẽ), toạ độ WCS.
        /// </summary>
        public static Polyline Path(string what = "đường đi", bool allowSelect = true)
        {
            var o = new PromptPointOptions("\nĐiểm đầu " + what);
            if (allowSelect) { o.Keywords.Add("Chon"); o.AppendKeywordsToMessage = true; }
            var r = Ed.GetPoint(o);
            if (r.Status == PromptStatus.Keyword)
            {
                var id = Entity("Chọn đường có sẵn (Line/Polyline/Arc)", typeof(Line), typeof(Polyline), typeof(Arc));
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    var c = (Curve)tr.GetObject(id, OpenMode.ForRead);
                    var pl = Geo.ToPolyline(c);
                    tr.Commit();
                    if (pl == null) throw new UserException("Không đọc được đường đã chọn.");
                    return pl;
                }
            }
            Check(r);

            var ucsPts = new List<Point3d> { r.Value };
            while (true)
            {
                var last = ucsPts[ucsPts.Count - 1];
                var po = new PromptPointOptions("\nĐiểm tiếp theo (Enter = xong)") { UseBasePoint = true, BasePoint = last, AllowNone = true };
                if (ucsPts.Count > 1) { po.Keywords.Add("Undo"); po.AppendKeywordsToMessage = true; }
                var pr = Ed.GetPoint(po);
                if (pr.Status == PromptStatus.None) break;
                if (pr.Status == PromptStatus.Keyword)
                {
                    if (ucsPts.Count > 1)
                    {
                        var a = ucsPts[ucsPts.Count - 2];
                        Ed.DrawVector(a, last, -1, false); // xoá nét nháp (vẽ màu nền)
                        ucsPts.RemoveAt(ucsPts.Count - 1);
                    }
                    continue;
                }
                Check(pr);
                if (pr.Value.DistanceTo(last) < 1e-6) continue;
                Ed.DrawVector(last, pr.Value, -1, false); // nét nháp (XOR), mất khi REDRAW
                ucsPts.Add(pr.Value);
            }
            if (ucsPts.Count < 2) throw new UserException("Cần ít nhất 2 điểm.");
            var wcs = new List<Point3d>();
            foreach (var p in ucsPts) wcs.Add(ToWcs(p));
            return Draw.Pline(wcs);
        }

        /// <summary>
        /// Lấy vùng: bấm 2 góc hình chữ nhật (theo UCS), hoặc gõ C (Chon) để chọn polyline kín.
        /// Trả về đa giác (WCS). Cung tròn của polyline được chia nhỏ.
        /// </summary>
        public static List<Point3d> Region(string msg = "Vùng bố trí")
        {
            var o = new PromptPointOptions("\n" + msg + ": góc thứ nhất");
            o.Keywords.Add("Chon");
            o.AppendKeywordsToMessage = true;
            var r = Ed.GetPoint(o);
            if (r.Status == PromptStatus.Keyword)
            {
                var id = Entity("Chọn polyline kín", typeof(Polyline));
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    var pl = (Polyline)tr.GetObject(id, OpenMode.ForRead);
                    var pts = Geo.Densify(pl, 16);
                    bool open = !pl.Closed && pl.NumberOfVertices > 1 && pl.GetPoint3dAt(0).DistanceTo(pl.GetPoint3dAt(pl.NumberOfVertices - 1)) > 1e-6;
                    tr.Commit();
                    if (pts.Count < 3) throw new UserException("Polyline phải có ít nhất 3 đỉnh.");
                    if (open) Cad.Msg("Polyline đang hở - tự khép kín từ điểm cuối về điểm đầu.");
                    return pts;
                }
            }
            Check(r);
            var c = Ed.GetCorner(new PromptCornerOptions("\nGóc đối diện", r.Value));
            Check(c);
            Point3d a = r.Value, b = c.Value;
            var res = new List<Point3d>
            {
                ToWcs(new Point3d(a.X, a.Y, a.Z)),
                ToWcs(new Point3d(b.X, a.Y, a.Z)),
                ToWcs(new Point3d(b.X, b.Y, a.Z)),
                ToWcs(new Point3d(a.X, b.Y, a.Z)),
            };
            if (Math.Abs(a.X - b.X) < 1e-9 || Math.Abs(a.Y - b.Y) < 1e-9) throw new UserException("Vùng chọn có diện tích bằng 0.");
            return res;
        }
    }
}
