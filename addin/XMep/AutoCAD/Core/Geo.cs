using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>Hàm hình học thuần (không cần bản vẽ).</summary>
    public static class Geo
    {
        public const double Eps = 1e-9;

        public static Point3d Mid(Point3d a, Point3d b) => new Point3d((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2);

        /// <summary>Đưa góc chữ về khoảng (-90°, 90°] để chữ luôn đọc được (không lộn ngược).</summary>
        public static double ReadableAngle(double a)
        {
            double twoPi = Math.PI * 2;
            a %= twoPi;
            if (a < 0) a += twoPi;
            if (a > Math.PI / 2 + 1e-9 && a <= Math.PI * 1.5 + 1e-9) a -= Math.PI;
            else if (a > Math.PI * 1.5 + 1e-9) a -= twoPi;
            return a;
        }

        /// <summary>Góc của vector trên mặt phẳng XY (radian).</summary>
        public static double AngleXY(Point3d a, Point3d b) => Math.Atan2(b.Y - a.Y, b.X - a.X);

        /// <summary>Đổi Line/Polyline/Arc thành Polyline tạm (WCS). Không hỗ trợ -> null.</summary>
        public static Polyline ToPolyline(Curve c)
        {
            if (c is Polyline p) return (Polyline)p.Clone();
            if (c is Line l)
            {
                var pl = Draw.Pline(new[] { l.StartPoint, l.EndPoint });
                return pl;
            }
            if (c is Arc a)
            {
                double sweep = a.EndAngle - a.StartAngle;
                if (sweep < 0) sweep += Math.PI * 2;
                double bulge = Math.Tan(sweep / 4) * (a.Normal.Z < 0 ? -1 : 1);
                var pl = new Polyline(2);
                pl.AddVertexAt(0, new Point2d(a.StartPoint.X, a.StartPoint.Y), bulge, 0, 0);
                pl.AddVertexAt(1, new Point2d(a.EndPoint.X, a.EndPoint.Y), 0, 0, 0);
                pl.Elevation = a.StartPoint.Z;
                return pl;
            }
            return null;
        }

        /// <summary>Đỉnh polyline (WCS), cung được chia thành arcSegments đoạn.</summary>
        public static List<Point3d> Densify(Polyline pl, int arcSegments = 16)
        {
            var res = new List<Point3d>();
            int n = pl.NumberOfVertices;
            int segs = pl.Closed ? n : n - 1;
            for (int i = 0; i < n; i++)
            {
                res.Add(pl.GetPoint3dAt(i));
                if (i < segs && Math.Abs(pl.GetBulgeAt(i)) > 1e-9)
                {
                    for (int k = 1; k < arcSegments; k++)
                        res.Add(pl.GetPointAtParameter(i + (double)k / arcSegments));
                }
            }
            // bỏ điểm cuối trùng điểm đầu
            if (res.Count > 2 && res[0].DistanceTo(res[res.Count - 1]) < 1e-6) res.RemoveAt(res.Count - 1);
            return res;
        }

        /// <summary>Điểm nằm trong đa giác (mặt phẳng XY) - thuật toán tia.</summary>
        public static bool Inside(Point2d p, IList<Point2d> poly)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                var a = poly[i]; var b = poly[j];
                if (((a.Y > p.Y) != (b.Y > p.Y)) && (p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X))
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>Khoảng cách từ điểm tới cạnh gần nhất của đa giác.</summary>
        public static double DistanceToEdges(Point2d p, IList<Point2d> poly)
        {
            // tính thuần số (không tạo đối tượng hình học AutoCAD -> nhanh khi gọi cho hàng chục nghìn điểm)
            double best = double.MaxValue;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                double ax = poly[j].X, ay = poly[j].Y, bx = poly[i].X, by = poly[i].Y;
                double dx = bx - ax, dy = by - ay, len2 = dx * dx + dy * dy;
                double t = len2 < 1e-18 ? 0 : ((p.X - ax) * dx + (p.Y - ay) * dy) / len2;
                if (t < 0) t = 0; else if (t > 1) t = 1;
                double qx = ax + t * dx - p.X, qy = ay + t * dy - p.Y;
                best = Math.Min(best, Math.Sqrt(qx * qx + qy * qy));
            }
            return best;
        }

        public static List<Point2d> To2d(IList<Point3d> pts)
        {
            var r = new List<Point2d>(pts.Count);
            foreach (var p in pts) r.Add(new Point2d(p.X, p.Y));
            return r;
        }

        /// <summary>
        /// Lưới đều trong đa giác (WCS), dàn theo hệ trục ucs (ma trận UCS→WCS).
        /// Khoảng cách thực ≤ maxSx/maxSy, chia đều sao cho hàng ngoài cùng cách mép = nửa khoảng cách.
        /// Trả về các điểm nằm trong đa giác.
        /// </summary>
        public static List<Point3d> EvenGrid(IList<Point3d> polygonWcs, double maxSx, double maxSy, Matrix3d ucs, out int nx, out int ny)
        {
            if (maxSx <= 0 || maxSy <= 0) throw new UserException("Khoảng cách lưới phải > 0.");
            var toUcs = ucs.Inverse();
            var loc = new List<Point2d>();
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, z = 0;
            foreach (var p in polygonWcs)
            {
                var q = p.TransformBy(toUcs);
                z = q.Z;
                loc.Add(new Point2d(q.X, q.Y));
                minX = Math.Min(minX, q.X); maxX = Math.Max(maxX, q.X);
                minY = Math.Min(minY, q.Y); maxY = Math.Max(maxY, q.Y);
            }
            double lx = maxX - minX, ly = maxY - minY;
            nx = Math.Max(1, (int)Math.Ceiling(lx / maxSx - 1e-9));
            ny = Math.Max(1, (int)Math.Ceiling(ly / maxSy - 1e-9));
            return GridByCount(loc, minX, minY, lx, ly, nx, ny, z, ucs);
        }

        /// <summary>Lưới nx × ny chia đều trong khung bao của đa giác (theo UCS), giữ điểm nằm trong đa giác.</summary>
        public static List<Point3d> CountGrid(IList<Point3d> polygonWcs, int nx, int ny, Matrix3d ucs)
        {
            if (nx < 1 || ny < 1) throw new UserException("Số hàng/cột phải ≥ 1.");
            var toUcs = ucs.Inverse();
            var loc = new List<Point2d>();
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, z = 0;
            foreach (var p in polygonWcs)
            {
                var q = p.TransformBy(toUcs);
                z = q.Z;
                loc.Add(new Point2d(q.X, q.Y));
                minX = Math.Min(minX, q.X); maxX = Math.Max(maxX, q.X);
                minY = Math.Min(minY, q.Y); maxY = Math.Max(maxY, q.Y);
            }
            return GridByCount(loc, minX, minY, maxX - minX, maxY - minY, nx, ny, z, ucs);
        }

        static List<Point3d> GridByCount(List<Point2d> loc, double minX, double minY, double lx, double ly, int nx, int ny, double z, Matrix3d ucs)
        {
            var res = new List<Point3d>();
            double dx = lx / nx, dy = ly / ny;
            for (int j = 0; j < ny; j++)
            {
                for (int i = 0; i < nx; i++)
                {
                    var p = new Point2d(minX + dx * (i + 0.5), minY + dy * (j + 0.5));
                    if (Inside(p, loc)) res.Add(new Point3d(p.X, p.Y, z).TransformBy(ucs));
                }
            }
            return res;
        }

        /// <summary>Đoạn của polyline gần điểm pick nhất: trả về chỉ số đoạn, điểm đầu, điểm cuối (WCS).</summary>
        public static int NearestSegment(Polyline pl, Point3d pick, out Point3d a, out Point3d b)
        {
            var cp = pl.GetClosestPointTo(pick, false);
            double prm = pl.GetParameterAtPoint(cp);
            int seg = (int)Math.Floor(prm);
            int segs = pl.Closed ? pl.NumberOfVertices : pl.NumberOfVertices - 1;
            if (seg >= segs) seg = segs - 1;
            if (seg < 0) seg = 0;
            a = pl.GetPoint3dAt(seg);
            b = pl.GetPoint3dAt((seg + 1) % pl.NumberOfVertices);
            return seg;
        }

        /// <summary>Làm tròn lên bội số step (VD 50 mm).</summary>
        public static double RoundUp(double v, double step) => step <= 0 ? v : Math.Ceiling(v / step - 1e-9) * step;

        /// <summary>Làm tròn gần nhất bội số step.</summary>
        public static double RoundTo(double v, double step) => step <= 0 ? v : Math.Round(v / step) * step;
    }
}
