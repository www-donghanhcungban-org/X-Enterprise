using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>
    /// Mô tả nội dung một định nghĩa block thành danh sách chuỗi để so hai bản vẽ với nhau. Chỉ đọc hết những loại đối tượng ghi ở
    /// <see cref="Hinh"/>. Loại khác, block động, từ điển mở rộng được đánh dấu <see cref="BlockCon.KhongRo"/> để người dùng quyết định.
    /// </summary>
    public static class DauBlock
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>true = giống hệt, false = khác, null = có phần không đọc hết được.</summary>
        public static bool? Giong(Database a, ObjectId dinhNghiaA, Database b, ObjectId dinhNghiaB)
            => BlockCon.Giong(Doc(a, dinhNghiaA), Doc(b, dinhNghiaB));

        static List<string> Doc(Database db, ObjectId id)
        {
            var dau = new List<string>();
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var b = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
                bool ro = !b.IsDynamicBlock && !b.IsFromExternalReference && !b.IsFromOverlayReference && b.ExtensionDictionary.IsNull;
                dau.Add(Danh(ro, Noi(P(b.Origin), b.Units, b.Explodable, b.BlockScaling, b.Annotative, XData(b, ref ro))));
                foreach (ObjectId con in b)
                {
                    var e = (Entity)tr.GetObject(con, OpenMode.ForRead);
                    bool roCon = e.ExtensionDictionary.IsNull;
                    string chung = Chung(e), hinh = Hinh(tr, e, ref roCon), them = XData(e, ref roCon);
                    dau.Add(Danh(roCon, Noi(chung, hinh, them)));
                }
                tr.Commit();
            }
            return dau;
        }

        static string Danh(bool ro, string s) => ro ? s : BlockCon.KhongRo + s;

        static string Chung(Entity e)
        {
            var t = e.Transparency;
            return Noi(e.GetRXClass().DxfName, Ten(e.Layer), e.Color, Ten(e.Linetype), N(e.LinetypeScale), e.LineWeight, e.Visible,
                t.IsByAlpha ? t.Alpha.ToString(IC) : t.IsByBlock ? "ByBlock" : "ByLayer");
        }

        /// <summary>Hình và chữ của đối tượng. So đúng kiểu, không nhận kiểu con: bảng, MINSERT cũng là BlockReference.</summary>
        static string Hinh(Transaction tr, Entity e, ref bool ro)
        {
            var kieu = e.GetType();
            if (kieu == typeof(Line)) { var x = (Line)e; return Noi(P(x.StartPoint), P(x.EndPoint), V(x.Normal), N(x.Thickness)); }
            if (kieu == typeof(Circle)) { var x = (Circle)e; return Noi(P(x.Center), N(x.Radius), V(x.Normal), N(x.Thickness)); }
            if (kieu == typeof(Arc)) { var x = (Arc)e; return Noi(P(x.Center), N(x.Radius), N(x.StartAngle), N(x.EndAngle), V(x.Normal), N(x.Thickness)); }
            if (kieu == typeof(Ellipse)) { var x = (Ellipse)e; return Noi(P(x.Center), V(x.MajorAxis), N(x.RadiusRatio), N(x.StartAngle), N(x.EndAngle), V(x.Normal)); }
            if (kieu == typeof(DBPoint)) { var x = (DBPoint)e; return Noi(P(x.Position), V(x.Normal), N(x.Thickness)); }
            if (kieu == typeof(Solid))
            {
                var x = (Solid)e;
                return Noi(Noi(Enumerable.Range(0, 4).Select(i => (object)P(x.GetPointAt((short)i))).ToArray()), V(x.Normal), N(x.Thickness));
            }
            if (kieu == typeof(Polyline))
            {
                var x = (Polyline)e;
                return Noi(x.Closed, x.Plinegen, N(x.Elevation), V(x.Normal), N(x.Thickness), Noi(Enumerable.Range(0, x.NumberOfVertices)
                    .Select(i => (object)Noi(P(x.GetPoint3dAt(i)), N(x.GetBulgeAt(i)), N(x.GetStartWidthAt(i)), N(x.GetEndWidthAt(i)))).ToArray()));
            }
            if (kieu == typeof(DBText)) return Chu((DBText)e);
            if (kieu == typeof(AttributeDefinition))
            {
                var x = (AttributeDefinition)e;
                if (x.IsMTextAttributeDefinition) ro = false;
                return Noi(Chu(x), x.Tag, x.Prompt, x.Constant, x.Invisible, x.Verifiable, x.Preset, x.LockPositionInBlock);
            }
            if (kieu == typeof(MText))
            {
                var x = (MText)e;
                if (x.BackgroundFill || x.ColumnType != ColumnType.NoColumns) ro = false;
                return Noi(P(x.Location), V(x.Direction), V(x.Normal), N(x.TextHeight), N(x.Width), x.Attachment, Ten(x.TextStyleName),
                    N(x.LineSpacingFactor), x.LineSpacingStyle, x.ShowBorders ? "khung " + N(x.BackgroundScaleFactor) : "", x.Contents);
            }
            if (kieu == typeof(BlockReference))
            {
                var x = (BlockReference)e;
                // Block ẩn danh mang số khác nhau ở mỗi bản vẽ nên không so được theo tên.
                bool an = x.Name.StartsWith("*", StringComparison.Ordinal);
                if (an) ro = false;
                var chu = new List<object>();
                foreach (ObjectId id in x.AttributeCollection)
                {
                    var t = (AttributeReference)tr.GetObject(id, OpenMode.ForRead);
                    if (t.IsMTextAttribute || !t.ExtensionDictionary.IsNull) ro = false;
                    chu.Add(Noi(Chung(t), Chu(t), t.Tag, t.Invisible));
                }
                return Noi(an ? "*" : Ten(x.Name), Noi(x.BlockTransform.ToArray().Select(v => (object)N(v)).ToArray()), Noi(chu.ToArray()));
            }
            ro = false;
            return "";
        }

        static string Chu(DBText t) => Noi(t.TextString, Ten(t.TextStyleName), N(t.Height), N(t.WidthFactor), N(t.Oblique), N(t.Rotation), V(t.Normal),
            N(t.Thickness), t.Justify, t.IsMirroredInX, t.IsMirroredInY, P(t.Justify == AttachmentPoint.BaseLeft ? t.Position : t.AlignmentPoint));

        static string XData(DBObject o, ref bool ro)
        {
            using (var rb = o.XData)
            {
                if (rb == null) return "";
                var s = new List<object>();
                foreach (TypedValue v in rb)
                {
                    // Handle và dữ liệu nhị phân có thể trỏ tới đối tượng riêng của từng bản vẽ.
                    if (v.TypeCode == (int)DxfCode.ExtendedDataHandle || v.Value is byte[]) ro = false;
                    else if (v.Value is string ten && v.TypeCode is (int)DxfCode.ExtendedDataRegAppName or (int)DxfCode.ExtendedDataLayerName) s.Add(v.TypeCode + "=" + Ten(ten));
                    else s.Add(v.TypeCode + "=" + (v.Value is double d ? N(d) : v.Value is Point3d p ? P(p) : v.Value));
                }
                return Noi(s.ToArray());
            }
        }

        /// <summary>Tên trong bảng ký hiệu (layer, linetype, kiểu chữ, block) không phân biệt hoa thường, như cách AutoCAD tra tên.</summary>
        static string Ten(string s) => s.ToUpperInvariant();

        static string Noi(params object[] s) => "(" + string.Join("|", s.Select(x => Convert.ToString(x, IC))) + ")";
        static string N(double v) => (Math.Round(v, 6) + 0.0).ToString("0.######", IC);
        static string P(Point3d p) => N(p.X) + "," + N(p.Y) + "," + N(p.Z);
        static string V(Vector3d v) => N(v.X) + "," + N(v.Y) + "," + N(v.Z);
    }
}
