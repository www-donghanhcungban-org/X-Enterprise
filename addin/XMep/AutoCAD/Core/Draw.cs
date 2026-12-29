using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using FontDescriptor = Autodesk.AutoCAD.GraphicsInterface.FontDescriptor;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>Hàm vẽ cơ bản. Mọi hàm Add* thêm đối tượng vào space và AddNewlyCreatedDBObject.</summary>
    public static class Draw
    {
        public const string TextStyleName = "XE_TEXT";

        // ------------------------------------------------------------------ bảng ký hiệu

        public static string EnsureLayer(Transaction tr, Database db, string name, short color, string linetype = null, string description = null)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(name)) return name;
            lt.UpgradeOpen();
            var rec = new LayerTableRecord
            {
                Name = name,
                Color = Color.FromColorIndex(ColorMethod.ByAci, color),
            };
            if (!string.IsNullOrEmpty(linetype)) rec.LinetypeObjectId = EnsureLinetype(tr, db, linetype);
            lt.Add(rec);
            tr.AddNewlyCreatedDBObject(rec, true);
            if (!string.IsNullOrEmpty(description))
            {
                try { rec.Description = description; } catch { }
            }
            return name;
        }

        /// <summary>Nạp linetype từ acadiso.lin / acad.lin nếu chưa có. Lỗi -> Continuous.</summary>
        public static ObjectId EnsureLinetype(Transaction tr, Database db, string name)
        {
            var ltt = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
            if (ltt.Has(name)) return ltt[name];
            foreach (var file in new[] { db.Measurement == MeasurementValue.Metric ? "acadiso.lin" : "acad.lin", "acadiso.lin", "acad.lin" })
            {
                try
                {
                    db.LoadLineTypeFile(name, file);
                    ltt = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
                    if (ltt.Has(name)) return ltt[name];
                }
                catch { }
            }
            return db.ContinuousLinetype;
        }

        /// <summary>Kiểu chữ XE_TEXT (Arial, gõ tiếng Việt Unicode không lỗi font).</summary>
        public static ObjectId EnsureTextStyle(Transaction tr, Database db)
        {
            var tst = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
            if (tst.Has(TextStyleName)) return tst[TextStyleName];
            tst.UpgradeOpen();
            var rec = new TextStyleTableRecord { Name = TextStyleName };
            rec.Font = new FontDescriptor("Arial", false, false, 0, 0);
            rec.FileName = "arial.ttf";
            rec.XScale = 1.0;
            rec.TextSize = 0;
            var id = tst.Add(rec);
            tr.AddNewlyCreatedDBObject(rec, true);
            return id;
        }

        // ------------------------------------------------------------------ thêm đối tượng

        public static ObjectId Add(Transaction tr, BlockTableRecord space, Entity ent)
        {
            var id = space.AppendEntity(ent);
            tr.AddNewlyCreatedDBObject(ent, true);
            return id;
        }

        /// <summary>Polyline tạm (chưa thêm vào bản vẽ) từ các điểm WCS, nằm trên mặt phẳng XY với cao độ = Z điểm đầu.</summary>
        public static Polyline Pline(IList<Point3d> pts, bool closed = false)
        {
            var pl = new Polyline(pts.Count);
            for (int i = 0; i < pts.Count; i++) pl.AddVertexAt(i, new Point2d(pts[i].X, pts[i].Y), 0, 0, 0);
            if (pts.Count > 0) pl.Elevation = pts[0].Z;
            pl.Closed = closed;
            return pl;
        }

        public static Polyline AddPline(Transaction tr, Database db, BlockTableRecord space, IList<Point3d> pts, string layer, bool closed = false)
        {
            var pl = Pline(pts, closed);
            pl.SetDatabaseDefaults(db);
            pl.Layer = layer;
            Add(tr, space, pl);
            return pl;
        }

        public static Line AddLine(Transaction tr, Database db, BlockTableRecord space, Point3d a, Point3d b, string layer)
        {
            var l = new Line(a, b);
            l.SetDatabaseDefaults(db);
            l.Layer = layer;
            Add(tr, space, l);
            return l;
        }

        public static Circle AddCircle(Transaction tr, Database db, BlockTableRecord space, Point3d center, double radius, string layer)
        {
            var c = new Circle(center, Vector3d.ZAxis, radius);
            c.SetDatabaseDefaults(db);
            c.Layer = layer;
            Add(tr, space, c);
            return c;
        }

        /// <summary>
        /// Chữ 1 dòng kiểu XE_TEXT. pos = điểm căn (theo hm/vm). rot (radian).
        /// Mặc định căn giữa-dưới (nằm phía trên điểm pos).
        /// </summary>
        public static DBText AddText(Transaction tr, Database db, BlockTableRecord space, string text, Point3d pos, double height, double rot, string layer,
            TextHorizontalMode hm = TextHorizontalMode.TextCenter, TextVerticalMode vm = TextVerticalMode.TextBottom)
        {
            var t = new DBText();
            t.SetDatabaseDefaults(db);
            t.TextStyleId = EnsureTextStyle(tr, db);
            t.TextString = text ?? "";
            t.Height = height;
            t.Rotation = rot;
            t.Layer = layer;
            t.Position = pos;
            if (hm != TextHorizontalMode.TextLeft || vm != TextVerticalMode.TextBase)
            {
                t.HorizontalMode = hm;
                t.VerticalMode = vm;
                t.AlignmentPoint = pos;
            }
            Add(tr, space, t);
            t.AdjustAlignment(db);
            return t;
        }

        /// <summary>Chữ nhiều dòng (MText) kiểu XE_TEXT. width = 0: không giới hạn bề rộng.</summary>
        public static MText AddMText(Transaction tr, Database db, BlockTableRecord space, string text, Point3d pos, double height, double rot, string layer,
            AttachmentPoint attach = AttachmentPoint.MiddleCenter, double width = 0)
        {
            var m = new MText();
            m.SetDatabaseDefaults(db);
            m.TextStyleId = EnsureTextStyle(tr, db);
            m.Contents = text ?? "";
            m.TextHeight = height;
            m.Rotation = rot;
            m.Location = pos;
            m.Attachment = attach;
            m.Width = width;
            m.Layer = layer;
            Add(tr, space, m);
            return m;
        }

        /// <summary>
        /// Ghi chữ dọc theo đoạn a-b (WCS): chữ căn giữa-dưới, đặt tại điểm 'at' (trên đoạn), dời vuông góc 'offset'
        /// (đơn vị bản vẽ) về phía "trên" của chữ; góc chữ luôn đọc được. height &lt;= 0 -> Settings.TextHeight.
        /// </summary>
        public static DBText LabelAtSegment(Transaction tr, Database db, BlockTableRecord space, Point3d a, Point3d b, Point3d at, string text, double offset, string layer, double height = 0)
        {
            double ang = Geo.ReadableAngle(Geo.AngleXY(a, b));
            var up = new Vector3d(-Math.Sin(ang), Math.Cos(ang), 0);
            var pos = at + up * offset;
            return AddText(tr, db, space, text, pos, height > 0 ? height : Settings.TextHeight, ang, layer, TextHorizontalMode.TextCenter, TextVerticalMode.TextBottom);
        }

        /// <summary>
        /// Ghi chữ ở giữa đoạn THẲNG dài nhất của đường (polyline tạm hoặc trong bản vẽ), dời vuông góc 'offset'.
        /// Dùng cho nhãn kích thước ống/máng sau khi vẽ. Trả về null nếu đường không có đoạn nào.
        /// </summary>
        public static DBText LabelOnPath(Transaction tr, Database db, BlockTableRecord space, Polyline path, string text, double offset, string layer, double height = 0)
        {
            int n = path.NumberOfVertices;
            int segs = path.Closed ? n : n - 1;
            int best = -1; double bestLen = -1; bool bestStraight = false;
            for (int i = 0; i < segs; i++)
            {
                var a = path.GetPoint3dAt(i);
                var b = path.GetPoint3dAt((i + 1) % n);
                bool straight = Math.Abs(path.GetBulgeAt(i)) < 1e-9;
                double len = a.DistanceTo(b);
                // ưu tiên đoạn thẳng
                if ((straight && !bestStraight) || (straight == bestStraight && len > bestLen))
                {
                    best = i; bestLen = len; bestStraight = straight;
                }
            }
            if (best < 0 || bestLen < 1e-9) return null;
            var p0 = path.GetPoint3dAt(best);
            var p1 = path.GetPoint3dAt((best + 1) % n);
            if (!bestStraight)
            {
                // đường toàn cung: đặt ở giữa CUNG, theo tiếp tuyến (không đặt ở giữa dây cung - sẽ lệch khỏi ống)
                var mid = path.GetPointAtParameter(best + 0.5);
                var d = path.GetFirstDerivative(best + 0.5).GetNormal();
                return LabelAtSegment(tr, db, space, mid - d, mid + d, mid, text, offset, layer, height);
            }
            return LabelAtSegment(tr, db, space, p0, p1, Geo.Mid(p0, p1), text, offset, layer, height);
        }

        /// <summary>Tạo các đường song song cách đường tâm ±offset (vẽ ống 2 nét, máng cáp...). Trả về các polyline đã thêm.</summary>
        public static List<Entity> AddOffsets(Transaction tr, Database db, BlockTableRecord space, Curve center, double offset, string layer)
        {
            var res = new List<Entity>();
            foreach (var d in new[] { offset, -offset })
            {
                DBObjectCollection col;
                try { col = center.GetOffsetCurves(d); }
                catch (Autodesk.AutoCAD.Runtime.Exception) { continue; }
                foreach (DBObject o in col)
                {
                    if (o is Entity e)
                    {
                        e.SetDatabaseDefaults(db);
                        e.Layer = layer;
                        Add(tr, space, e);
                        res.Add(e);
                    }
                    else o.Dispose();
                }
            }
            return res;
        }
    }
}
