using System;
using System.Collections.Generic;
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
    /// Menu XE-Cấp thoát nước: vẽ ống, ghi chú ống, cao độ ống thoát, ký hiệu (ống đứng, van, phễu thu...),
    /// tính chọn đường kính ống cấp, thống kê chiều dài ống và thiết bị.
    /// Ống vẽ bằng XE_ONGCTN mang XData "XE_CTN" (hệ, DN, độ dốc, handle nhãn + mũi tên) để ghi chú / cao độ / thống kê / thay ống dùng lại.
    /// </summary>
    public static class Ctn
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Tên ứng dụng XData gắn lên ống: [hệ (chuỗi), DN (số nguyên), độ dốc % (số thực), handle nhãn/mũi tên (1005)...].</summary>
        const string XApp = "XE_CTN";

        const string BlkOngDung = "XE_CTN_ONGDUNG";

        // ================================================================== dữ liệu hệ ống

        sealed class HeOng
        {
            public string Key, Ten;
            public LayerDef Layer;
            public int DnMacDinh;
            public bool Thoat; // hệ có độ dốc + mũi tên chiều chảy
        }

        static readonly HeOng[] CacHe =
        {
            new HeOng { Key = "CapLanh", Ten = "Cấp nước lạnh", Layer = Layers.CtnCapLanh, DnMacDinh = 25 },
            new HeOng { Key = "CapNong", Ten = "Cấp nước nóng", Layer = Layers.CtnCapNong, DnMacDinh = 25 },
            new HeOng { Key = "ThoatXi", Ten = "Thoát nước xí", Layer = Layers.CtnThoatXi, DnMacDinh = 100, Thoat = true },
            new HeOng { Key = "ThoatRua", Ten = "Thoát nước rửa", Layer = Layers.CtnThoatRua, DnMacDinh = 100, Thoat = true },
            new HeOng { Key = "ThongHoi", Ten = "Thông hơi", Layer = Layers.CtnThongHoi, DnMacDinh = 50 },
            new HeOng { Key = "NuocMua", Ten = "Thoát nước mưa", Layer = Layers.CtnNuocMua, DnMacDinh = 100, Thoat = true },
        };

        /// <summary>Ký hiệu chèn: từ khoá, tên block, tên đọc (dùng cả cho thống kê).</summary>
        static readonly string[][] DsKyHieu =
        {
            new[] { "VanChan", "XE_CTN_VANCHAN", "Van chặn" },
            new[] { "MotChieu", "XE_CTN_MOTCHIEU", "Van một chiều" },
            new[] { "PheuThu", "XE_CTN_PHEUTHU", "Phễu thu sàn" },
            new[] { "DongHo", "XE_CTN_DONGHO", "Đồng hồ nước" },
            new[] { "ThongTac", "XE_CTN_THONGTAC", "Cửa thông tắc" },
            new[] { "VoiNuoc", "XE_CTN_VOINUOC", "Vòi nước" },
        };

        static HeOng TimHe(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            foreach (var h in CacHe) if (string.Equals(h.Key, key, StringComparison.OrdinalIgnoreCase)) return h;
            return null;
        }

        static HeOng HeTheoLayer(string layer)
        {
            if (string.IsNullOrEmpty(layer)) return null;
            foreach (var h in CacHe) if (string.Equals(h.Layer.Name, layer, StringComparison.OrdinalIgnoreCase)) return h;
            return null;
        }

        static int ThuTuHe(string layer)
        {
            for (int i = 0; i < CacHe.Length; i++)
                if (string.Equals(CacHe[i].Layer.Name, layer, StringComparison.OrdinalIgnoreCase)) return i;
            return 100;
        }

        static HeOng HoiHe()
        {
            string def = Settings.Get("nho.ctn.he", "CapLanh");
            if (TimHe(def) == null) def = "CapLanh";
            var k = Ask.Keyword("Hệ ống", def, CacHe.Select(h => h.Key).ToArray());
            var he = TimHe(k) ?? CacHe[0];
            Settings.Set("nho.ctn.he", he.Key);
            return he;
        }

        // ================================================================== tiện ích chung

        static string So(double v, string fmt = "0.##") => v.ToString(fmt, IC);

        /// <summary>Nhãn ống: "DN25" hoặc "DN100 i=2%" (hệ thoát có độ dốc &gt; 0).</summary>
        static string NhanOng(HeOng h, int dn, double doc)
        {
            string s = "DN" + dn.ToString(IC);
            if (h != null && h.Thoat && doc > 0) s += " i=" + So(doc) + "%";
            return s;
        }

        /// <summary>Cao độ dạng +2.950 / -0.450 / ±0.000 (3 số lẻ, dấu chấm).</summary>
        static string FmtCaoDo(double z)
        {
            double r = Math.Round(z, 3, MidpointRounding.AwayFromZero);
            if (Math.Abs(r) < 0.0005) return "±0.000";
            return (r > 0 ? "+" : "-") + Math.Abs(r).ToString("0.000", IC);
        }

        /// <summary>Góc trục X của UCS hiện hành trên mặt phẳng XY của WCS (radian).</summary>
        static double GocUcs()
        {
            var x = Vector3d.XAxis.TransformBy(Cad.Ed.CurrentUserCoordinateSystem);
            if (Math.Abs(x.X) < 1e-12 && Math.Abs(x.Y) < 1e-12) return 0;
            return Math.Atan2(x.Y, x.X);
        }

        static Vector3d Phang(Vector3d v)
        {
            var p = new Vector3d(v.X, v.Y, 0);
            return p.Length < 1e-12 ? Vector3d.XAxis : p.GetNormal();
        }

        /// <summary>Khoá Settings an toàn (không chứa '=' hay xuống dòng).</summary>
        static string KhoaAnToan(string s)
        {
            if (string.IsNullOrEmpty(s)) return "_";
            return s.Replace("=", "_").Replace("\r", "_").Replace("\n", "_");
        }

        /// <summary>
        /// Hỏi độ dốc i (%) trong khoảng 0–100; nhập quá 100 thì báo và hỏi lại. Chỉ nhớ giá trị hợp lệ
        /// (khoá "nho." + nho, null = không nhớ).
        /// </summary>
        static double HoiDoDoc(double def, string nho)
        {
            if (nho != null) def = Settings.GetDouble("nho." + nho, def);
            if (def < 0 || def > 100) def = 2;
            while (true)
            {
                double v = Ask.Double("Độ dốc i (%)", def, allowZero: true);
                if (v <= 100)
                {
                    if (nho != null) Settings.Set("nho." + nho, v);
                    return v;
                }
                Cad.Msg("Độ dốc phải ≤ 100% - nhập lại.");
            }
        }

        // ------------------------------------------------------------------ XData của ống

        static void GhiXData(Transaction tr, Database db, Entity e, string he, int dn, double doc, IList<Handle> lienKet = null)
        {
            var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (!rat.Has(XApp))
            {
                rat.UpgradeOpen();
                var rec = new RegAppTableRecord { Name = XApp };
                rat.Add(rec);
                tr.AddNewlyCreatedDBObject(rec, true);
            }
            var tv = new List<TypedValue>
            {
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, XApp),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, he ?? ""),
                new TypedValue((int)DxfCode.ExtendedDataInteger32, dn),
                new TypedValue((int)DxfCode.ExtendedDataReal, doc),
            };
            if (lienKet != null)
                foreach (var h in lienKet) tv.Add(new TypedValue((int)DxfCode.ExtendedDataHandle, h.ToString()));
            using (var rb = new ResultBuffer(tv.ToArray()))
            {
                e.XData = rb;
            }
        }

        static bool DocXData(Entity e, out string he, out int dn, out double doc)
        {
            he = null; dn = 0; doc = 0;
            if (e == null) return false;
            ResultBuffer rb;
            try { rb = e.GetXDataForApplication(XApp); }
            catch (System.Exception) { return false; }
            if (rb == null) return false;
            using (rb)
            {
                var a = rb.AsArray();
                try
                {
                    if (a.Length > 1) he = Convert.ToString(a[1].Value, IC);
                    if (a.Length > 2) dn = Convert.ToInt32(a[2].Value, IC);
                    if (a.Length > 3) doc = Convert.ToDouble(a[3].Value, IC);
                }
                catch (System.Exception) { return false; }
            }
            return dn > 0;
        }

        /// <summary>Dữ liệu ống trên đối tượng, null nếu không phải ống. Dùng khi lệnh khác nối hoặc thay ống.</summary>
        internal static ThongTinOng DocThongTin(Entity e)
        {
            string he; int dn; double doc;
            return DocXData(e, out he, out dn, out doc) ? new ThongTinOng { He = he, Dn = dn, Doc = doc } : null;
        }

        /// <summary>Ghi dữ liệu ống lên polyline nối từ <paramref name="goc"/>, gộp mọi nhãn DN và mũi tên đang gắn.</summary>
        internal static void GhiThongTin(Transaction tr, Database db, Entity e, ThongTinOng ong, IEnumerable<Entity> goc)
            => GhiXData(tr, db, e, ong.He, ong.Dn, ong.Doc, goc.SelectMany(HandleLienKet).Distinct().Select(h => new Handle(h)).ToList());

        static bool DocHandle(object o, out long v)
        {
            v = 0;
            if (o is Handle) { v = ((Handle)o).Value; return v != 0; }
            var s = Convert.ToString(o, IC);
            return !string.IsNullOrEmpty(s) && long.TryParse(s, NumberStyles.HexNumber, IC, out v) && v != 0;
        }

        /// <summary>Giá trị handle (1005) trong XData XE_CTN của đối tượng (nhãn DN, mũi tên đã gắn với ống).</summary>
        static List<long> HandleLienKet(Entity e)
        {
            var res = new List<long>();
            ResultBuffer rb = null;
            try { rb = e.GetXDataForApplication(XApp); } catch (System.Exception) { }
            if (rb == null) return res;
            using (rb)
            {
                foreach (var tv in rb.AsArray())
                {
                    long v;
                    if (tv.TypeCode == (short)DxfCode.ExtendedDataHandle && DocHandle(tv.Value, out v)) res.Add(v);
                }
            }
            return res;
        }

        /// <summary>Đối tượng (còn, chưa xoá) mà ống gắn qua XData.</summary>
        static List<ObjectId> LienKet(Database db, Entity e)
        {
            var res = new List<ObjectId>();
            foreach (var v in HandleLienKet(e))
            {
                try
                {
                    var id = db.GetObjectId(false, new Handle(v), 0);
                    if (id.IsValid && !id.IsErased) res.Add(id);
                }
                catch (System.Exception) { /* handle không còn */ }
            }
            return res;
        }

        // ------------------------------------------------------------------ hình học đường ống

        /// <summary>Polyline mới (giữ đỉnh + cung) từ đường tạm, layer theo hệ, màu/nét ByLayer, nét đứt liền mạch qua đỉnh.</summary>
        static Polyline OngMoi(Polyline src, Database db, string layer)
        {
            int n = src.NumberOfVertices;
            var pl = new Polyline(n);
            pl.SetDatabaseDefaults(db);
            pl.Normal = src.Normal;
            pl.Elevation = src.Elevation;
            for (int i = 0; i < n; i++) pl.AddVertexAt(i, src.GetPoint2dAt(i), src.GetBulgeAt(i), 0, 0);
            pl.Closed = src.Closed;
            pl.Layer = layer;
            pl.ColorIndex = 256;
            pl.Linetype = "ByLayer";
            pl.LineWeight = LineWeight.ByLayer;
            pl.Plinegen = true;
            return pl;
        }

        /// <summary>Polyline tạm đảo chiều (đỉnh ngược thứ tự, bulge đổi dấu), giữ pháp tuyến + cao độ.</summary>
        static Polyline DaoChieu(Polyline src)
        {
            int n = src.NumberOfVertices;
            var r = new Polyline(n);
            r.Normal = src.Normal;
            r.Elevation = src.Elevation;
            for (int k = 0; k < n; k++)
            {
                int j = n - 1 - k;
                double b = j >= 1 ? -src.GetBulgeAt(j - 1) : 0;
                r.AddVertexAt(k, src.GetPoint2dAt(j), b, 0, 0);
            }
            return r;
        }

        /// <summary>
        /// Đoạn "chính" để đặt mũi tên: đoạn THẲNG dài nhất; nếu đường toàn cung thì lấy cung có dây dài nhất,
        /// điểm đặt = điểm giữa cung, hướng = tiếp tuyến. dir theo chiều vẽ.
        /// </summary>
        static bool DoanChinh(Polyline pl, out Point3d a, out Point3d b, out Point3d at, out Vector3d dir, out bool thang, out int doan)
        {
            a = b = at = Point3d.Origin; dir = Vector3d.XAxis; thang = false; doan = -1;
            int n = pl.NumberOfVertices;
            if (n < 2) return false;
            int segs = pl.Closed ? n : n - 1;
            int best = -1; double bestLen = -1; bool bestStraight = false;
            for (int i = 0; i < segs; i++)
            {
                var p0 = pl.GetPoint3dAt(i);
                var p1 = pl.GetPoint3dAt((i + 1) % n);
                double len = p0.DistanceTo(p1);
                if (len < 1e-9) continue;
                bool st = Math.Abs(pl.GetBulgeAt(i)) < 1e-9;
                if ((st && !bestStraight) || (st == bestStraight && len > bestLen))
                {
                    best = i; bestLen = len; bestStraight = st;
                }
            }
            if (best < 0) return false;
            thang = bestStraight;
            doan = best;
            if (thang)
            {
                a = pl.GetPoint3dAt(best);
                b = pl.GetPoint3dAt((best + 1) % n);
                at = Geo.Mid(a, b);
                dir = Phang(b - a);
            }
            else
            {
                at = pl.GetPointAtParameter(best + 0.5);
                dir = Phang(pl.GetFirstDerivative(best + 0.5));
                a = at - dir;
                b = at + dir;
            }
            return true;
        }

        /// <summary>
        /// Góc chữ đọc được của hướng v; làm sạch sai số (≈0 → 0, ≈90° → 90°) để chữ đứng không bị lật 270°.
        /// </summary>
        static double GocDoc(Vector3d v)
        {
            double a = Math.Atan2(v.Y, v.X);
            if (Math.Abs(a - Math.PI / 2) < 1e-9) a = Math.PI / 2;
            else if (Math.Abs(a + Math.PI / 2) < 1e-9) a = -Math.PI / 2;
            a = Geo.ReadableAngle(a);
            if (Math.Abs(a) < 1e-12) a = 0;
            return a;
        }

        /// <summary>
        /// Độ dời nhãn (XE_GHIONG) so với đường: phía "trên" chữ cách 1 mm giấy; với đoạn cong mà tâm cung nằm phía trên chữ
        /// thì đưa nhãn sang phía lồi (dưới), mép trên chữ cũng cách đường 1 mm giấy.
        /// </summary>
        static double DoiNhan(Vector3d dir, Point3d at, Point3d? tamCung)
        {
            double off = Settings.Paper(1);
            if (!tamCung.HasValue) return off;
            double ang = Geo.ReadableAngle(Geo.AngleXY(at - dir, at + dir));
            var toC = tamCung.Value - at;
            if (-Math.Sin(ang) * toC.X + Math.Cos(ang) * toC.Y > 0) return -(off + (ChuDay + ChuDinh) * Settings.TextHeight);
            return off;
        }

        /// <summary>Mũi tên tam giác đặc (dài 3 mm, rộng 1.6 mm giấy) chỉ chiều nước chảy, ở giữa đoạn chính.</summary>
        static Solid MuiTenDong(Transaction tr, Database db, BlockTableRecord space, Polyline pl, string layer)
        {
            Point3d a, b, at; Vector3d d; bool thang; int doan;
            if (!DoanChinh(pl, out a, out b, out at, out d, out thang, out doan)) return null;
            double dai = Settings.Paper(3), nuaRong = Settings.Paper(0.8);
            var n = new Vector3d(-d.Y, d.X, 0);
            var mui = at + d * (dai / 2);
            var duoi = at - d * (dai / 2);
            var so = new Solid(duoi + n * nuaRong, duoi - n * nuaRong, mui);
            so.SetDatabaseDefaults(db);
            so.Layer = layer;
            Draw.Add(tr, space, so);
            return so;
        }

        // ================================================================== CHỐNG CHỒNG CHỮ (hình học 2D trên mặt XY)
        //
        // Chữ XE_TEXT (Arial) căn đáy (TextBottom) cao h: nét chữ số nằm từ 0.28h đến 1.30h trên điểm căn (đo trong AutoCAD);
        // bề rộng = tổng độ rộng ký tự Arial (1/1000 em) × 1.397h. Khung va chạm của chữ lấy rộng hơn một chút: 0.2h – 1.35h.

        const double ChuDay = 0.28, ChuDinh = 1.30, EmTheoCao = 1.397;

        /// <summary>Độ rộng ký tự Arial (1/1000 em), mã 32 (dấu cách) đến 126 (~).</summary>
        static readonly short[] RongArial =
        {
            278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,             // ' ' .. '/'
            556, 556, 556, 556, 556, 556, 556, 556, 556, 556,                                           // 0 .. 9
            278, 278, 584, 584, 584, 556, 1015,                                                         // : .. @
            667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778, 667, 778, 722,   // A .. R
            667, 611, 722, 667, 944, 667, 667, 611,                                                     // S .. Z
            278, 278, 278, 469, 556, 333,                                                               // [ .. `
            556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333,   // a .. r
            500, 278, 556, 500, 722, 500, 500, 500,                                                     // s .. z
            334, 260, 334, 584,                                                                         // { .. ~
        };

        /// <summary>Bề rộng ước tính (đơn vị bản vẽ) của chữ Arial cao h; chữ có dấu tính theo chữ gốc.</summary>
        static double BeRongChu(string s, double h)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            double sum = 0;
            foreach (char ch in s)
            {
                char c = ch;
                if (c > '~')
                {
                    if (c == '±') { sum += 549; continue; }
                    if (c == 'Đ') { sum += 722; continue; }
                    if (c == 'đ') { sum += 556; continue; }
                    try
                    {
                        var d = c.ToString().Normalize(NormalizationForm.FormD);
                        if (d.Length > 0) c = d[0];
                    }
                    catch (System.Exception) { }
                }
                sum += c >= ' ' && c <= '~' ? RongArial[c - ' '] : 556;
            }
            return sum / 1000.0 * EmTheoCao * h;
        }

        static Point2d P2(Point3d p) => new Point2d(p.X, p.Y);

        /// <summary>Hình chữ nhật trong hệ trục (gốc o, góc ang): u0..u1 dọc trục, v0..v1 vuông góc.</summary>
        static Point2d[] HinhChuNhat(Point3d o, double ang, double u0, double u1, double v0, double v1)
        {
            double c = Math.Cos(ang), s = Math.Sin(ang);
            Func<double, double, Point2d> P = (u, v) => new Point2d(o.X + c * u - s * v, o.Y + s * u + c * v);
            return new[] { P(u0, v0), P(u1, v0), P(u1, v1), P(u0, v1) };
        }

        /// <summary>Khung va chạm của chữ sắp đặt: căn đáy tại pos, góc ang, căn ngang hm; nới thêm m mỗi phía.</summary>
        static Point2d[] KhungChu(Point3d pos, double ang, double W, double h, TextHorizontalMode hm, double m)
        {
            double u0 = hm == TextHorizontalMode.TextLeft ? 0 : hm == TextHorizontalMode.TextRight ? -W : -W / 2;
            return HinhChuNhat(pos, ang, u0 - m, u0 + W + m, 0.2 * h - m, 1.35 * h + m);
        }

        /// <summary>Ký tự có nét thò xuống dưới chân chữ.</summary>
        static readonly char[] KyTuChan = "gjpqyQ,;()[]{}|/_@$".ToCharArray();

        /// <summary>Khung ước tính của chữ 1 dòng có sẵn (Position = đầu đường chân chữ); cao thấp theo nội dung.</summary>
        static Point2d[] KhungChuCoSan(DBText t)
        {
            double h = t.Height > 0 ? t.Height : Settings.TextHeight;
            string s = t.TextString ?? "";
            double W = BeRongChu(s, h) * (t.WidthFactor > 1e-9 ? t.WidthFactor : 1);
            double v0 = s.IndexOfAny(KyTuChan) >= 0 ? -0.3 * h : -0.05 * h;   // nét chân
            double v1 = s.Any(c => c > '~') ? 1.3 * h : 1.08 * h;              // dấu tiếng Việt cao hơn chữ hoa
            return t.IsMirroredInX
                ? HinhChuNhat(t.Position, t.Rotation, -W, 0, v0, v1)
                : HinhChuNhat(t.Position, t.Rotation, 0, W, v0, v1);
        }

        static Point2d[] HinhSolid(Solid so)
        {
            var pts = new List<Point2d>();
            foreach (short k in new short[] { 0, 1, 3, 2 })
            {
                var q = P2(so.GetPointAt(k));
                if (pts.Count == 0 || pts[pts.Count - 1].GetDistanceTo(q) > 1e-9) pts.Add(q);
            }
            if (pts.Count > 1 && pts[0].GetDistanceTo(pts[pts.Count - 1]) < 1e-9) pts.RemoveAt(pts.Count - 1);
            return pts.ToArray();
        }

        static Point2d[] KhungBao(Extents3d ex) => new[]
        {
            new Point2d(ex.MinPoint.X, ex.MinPoint.Y), new Point2d(ex.MaxPoint.X, ex.MinPoint.Y),
            new Point2d(ex.MaxPoint.X, ex.MaxPoint.Y), new Point2d(ex.MinPoint.X, ex.MaxPoint.Y),
        };

        /// <summary>Các đoạn thẳng (WCS, XY) của polyline; đoạn cung chia 16.</summary>
        static List<Point2d[]> DoanOng(Polyline pl)
        {
            var res = new List<Point2d[]>();
            int n = pl.NumberOfVertices;
            int segs = pl.Closed ? n : n - 1;
            for (int i = 0; i < segs; i++)
            {
                int k = Math.Abs(pl.GetBulgeAt(i)) > 1e-9 ? 16 : 1;
                var prev = pl.GetPoint3dAt(i);
                for (int j = 1; j <= k; j++)
                {
                    var q = j == k ? pl.GetPoint3dAt((i + 1) % n) : pl.GetPointAtParameter(i + (double)j / k);
                    res.Add(new[] { P2(prev), P2(q) });
                    prev = q;
                }
            }
            return res;
        }

        static void Aabb(Point2d[] p, out double x0, out double y0, out double x1, out double y1)
        {
            x0 = y0 = double.MaxValue; x1 = y1 = double.MinValue;
            foreach (var q in p)
            {
                if (q.X < x0) x0 = q.X;
                if (q.X > x1) x1 = q.X;
                if (q.Y < y0) y0 = q.Y;
                if (q.Y > y1) y1 = q.Y;
            }
        }

        /// <summary>Hai hình lồi (đa giác / đoạn thẳng) chồng lên nhau quá tol (định lý trục tách). Chạm mép không tính.</summary>
        static bool Cat(Point2d[] a, Point2d[] b, double tol)
        {
            if (a.Length == 0 || b.Length == 0) return false;
            double ax0, ay0, ax1, ay1, bx0, by0, bx1, by1;
            Aabb(a, out ax0, out ay0, out ax1, out ay1);
            Aabb(b, out bx0, out by0, out bx1, out by1);
            if (ax1 <= bx0 + tol || bx1 <= ax0 + tol || ay1 <= by0 + tol || by1 <= ay0 + tol) return false;
            foreach (var poly in new[] { a, b })
            {
                for (int i = 0; i < poly.Length; i++)
                {
                    var e = poly[(i + 1) % poly.Length] - poly[i];
                    if (e.Length < 1e-12) continue;
                    var n = new Vector2d(-e.Y, e.X).GetNormal();
                    double a0 = double.MaxValue, a1 = double.MinValue, b0 = double.MaxValue, b1 = double.MinValue;
                    foreach (var p in a) { double d = p.X * n.X + p.Y * n.Y; if (d < a0) a0 = d; if (d > a1) a1 = d; }
                    foreach (var p in b) { double d = p.X * n.X + p.Y * n.Y; if (d < b0) b0 = d; if (d > b1) b1 = d; }
                    if (a1 <= b0 + tol || b1 <= a0 + tol) return false;
                }
            }
            return true;
        }

        static int SoVa(Point2d[] hinh, List<Point2d[]> vatCan, double tol)
        {
            int c = 0;
            foreach (var o in vatCan) if (Cat(hinh, o, tol)) c++;
            return c;
        }

        /// <summary>Khung bao XY của đường (kể cả cung) nới thêm margin: [x0, y0, x1, y1].</summary>
        static double[] VungQuanh(Polyline pl, double margin)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var s in DoanOng(pl))
            {
                double a, b, c, d;
                Aabb(s, out a, out b, out c, out d);
                x0 = Math.Min(x0, a); y0 = Math.Min(y0, b); x1 = Math.Max(x1, c); y1 = Math.Max(y1, d);
            }
            return new[] { x0 - margin, y0 - margin, x1 + margin, y1 + margin };
        }

        static bool TrongVung(Point2d[] p, double[] v)
        {
            double x0, y0, x1, y1;
            Aabb(p, out x0, out y0, out x1, out y1);
            return !(x1 < v[0] || x0 > v[2] || y1 < v[1] || y0 > v[3]);
        }

        /// <summary>Hình va chạm của 1 đối tượng có sẵn: đoạn thẳng của đường, đa giác solid, khung bao (block, MText...).</summary>
        static void HinhCuaDoiTuong(Entity e, List<Point2d[]> res)
        {
            if (e is Solid so) { res.Add(HinhSolid(so)); return; }
            if (e is Polyline pl) { res.AddRange(DoanOng(pl)); return; }
            if (e is Line l) { res.Add(new[] { P2(l.StartPoint), P2(l.EndPoint) }); return; }
            if (e is Arc a)
            {
                using (var t = Geo.ToPolyline(a)) res.AddRange(DoanOng(t));
                return;
            }
            if (e is Circle c)
            {
                for (int i = 0; i < 24; i++)
                {
                    double a0 = Math.PI * 2 * i / 24, a1 = Math.PI * 2 * (i + 1) / 24;
                    res.Add(new[]
                    {
                        new Point2d(c.Center.X + c.Radius * Math.Cos(a0), c.Center.Y + c.Radius * Math.Sin(a0)),
                        new Point2d(c.Center.X + c.Radius * Math.Cos(a1), c.Center.Y + c.Radius * Math.Sin(a1)),
                    });
                }
                return;
            }
            try { res.Add(KhungBao(e.GeometricExtents)); } catch (System.Exception) { }
        }

        /// <summary>
        /// Vật cản quanh vùng (không gian hiện hành): chữ, mốc, mũi tên, ống, ký hiệu trên các layer XE-CTN-*, trừ boQua.
        /// lienKetKhac (nếu có) nhận mọi handle nhãn/mũi tên mà các ống CTN khác (ngoài boQua) đang gắn qua XData.
        /// </summary>
        static List<Tuple<ObjectId, Point2d[]>> VatCanQuanh(double[] vung, ICollection<ObjectId> boQua, HashSet<long> lienKetKhac)
        {
            var res = new List<Tuple<ObjectId, Point2d[]>>();
            PromptSelectionResult all;
            try { all = Cad.Ed.SelectAll(new SelectionFilter(new[] { new TypedValue((int)DxfCode.LayerName, "XE-CTN-*") })); }
            catch (System.Exception) { return res; }
            if (all.Status != PromptStatus.OK || all.Value == null) return res;
            var db = Cad.Db;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var space = db.CurrentSpaceId;
                foreach (var id in all.Value.GetObjectIds())
                {
                    if (boQua != null && boQua.Contains(id)) continue;
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null || e.OwnerId != space) continue;
                    if (lienKetKhac != null && e is Curve)
                        foreach (var v in HandleLienKet(e)) lienKetKhac.Add(v);
                    if (e is DBText t)
                    {
                        var r = KhungChuCoSan(t);
                        if (TrongVung(r, vung)) res.Add(Tuple.Create(id, r));
                        continue;
                    }
                    Extents3d ex;
                    try { ex = e.GeometricExtents; } catch (System.Exception) { continue; }
                    if (!TrongVung(KhungBao(ex), vung)) continue;
                    var hs = new List<Point2d[]>();
                    HinhCuaDoiTuong(e, hs);
                    foreach (var s in hs) if (TrongVung(s, vung)) res.Add(Tuple.Create(id, s));
                }
                tr.Commit();
            }
            return res;
        }

        static double KhoangCachXY(Curve c, Point3d p)
        {
            try
            {
                var q = c.GetClosestPointTo(new Point3d(p.X, p.Y, c.StartPoint.Z), Vector3d.ZAxis, false);
                return Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y));
            }
            catch (System.Exception) { return double.MaxValue; }
        }

        /// <summary>Đỉnh "góc" của polyline: có đoạn dài khác 0 ở cả hai phía (polyline kín: mọi đỉnh).</summary>
        static bool[] DinhGoc(Polyline pl)
        {
            int n = pl.NumberOfVertices;
            var goc = new bool[n];
            var coTruoc = new bool[n];
            bool truoc = false;
            for (int k = 0; k < n; k++)
            {
                coTruoc[k] = truoc;
                if (k < n - 1 && pl.GetPoint3dAt(k).DistanceTo(pl.GetPoint3dAt(k + 1)) > 1e-9) truoc = true;
            }
            bool sau = false;
            for (int k = n - 1; k >= 0; k--)
            {
                if (k < n - 1 && pl.GetPoint3dAt(k).DistanceTo(pl.GetPoint3dAt(k + 1)) > 1e-9) sau = true;
                goc[k] = pl.Closed || (coTruoc[k] && sau);
            }
            return goc;
        }

        /// <summary>
        /// Nhãn ống DN: thử lần lượt đoạn thẳng dài trước (rồi đến cung), chữ ở giữa đoạn hoặc dồn về 1 đầu, phía trên rồi phía dưới.
        /// Chọn chỗ ít va nhất với chính ống, mũi tên và chữ/ký hiệu CTN có sẵn quanh đó; cùng mức thì ưu tiên chỗ chữ không ló qua
        /// đỉnh góc (để trống chỗ ghi cao độ, phụ kiện), rồi theo thứ tự thử.
        /// </summary>
        static DBText NhanTrenDuong(Transaction tr, Database db, BlockTableRecord space, Polyline pl, string text, string layer, List<Point2d[]> vatCan)
        {
            double h = Settings.TextHeight, off = Settings.Paper(1), m = Settings.Paper(0.3), tol = Settings.Paper(0.02);
            double W = BeRongChu(text, h);
            int n = pl.NumberOfVertices, segs = pl.Closed ? n : n - 1;
            var goc = DinhGoc(pl);
            var ds = new List<Tuple<int, double, bool>>(); // đoạn, dây cung, thẳng
            for (int i = 0; i < segs; i++)
            {
                double len = pl.GetPoint3dAt(i).DistanceTo(pl.GetPoint3dAt((i + 1) % n));
                if (len > 1e-9) ds.Add(Tuple.Create(i, len, Math.Abs(pl.GetBulgeAt(i)) < 1e-9));
            }
            if (ds.Count == 0) return null;

            var cands = new List<Tuple<Point3d, double, int>>(); // điểm căn (giữa-đáy), góc chữ, số đỉnh góc bị chữ ló qua
            foreach (var s in ds.OrderByDescending(x => x.Item3).ThenByDescending(x => x.Item2))
            {
                int i = s.Item1;
                Vector3d d;
                var tam = new List<Tuple<Point3d, int>>();
                if (s.Item3)
                {
                    var a = pl.GetPoint3dAt(i);
                    var b = pl.GetPoint3dAt((i + 1) % n);
                    double L = s.Item2;
                    d = Phang(b - a);
                    // giữa đoạn; chữ bắt đầu từ đầu đoạn (dư thì ló qua cuối); chữ kết thúc ở cuối đoạn (dư thì ló qua đầu)
                    foreach (var sc in new[] { L / 2, W / 2 + m, L - W / 2 - m })
                    {
                        int lo = (sc - W / 2 < -1e-6 && goc[i] ? 1 : 0) + (sc + W / 2 > L + 1e-6 && goc[(i + 1) % n] ? 1 : 0);
                        tam.Add(Tuple.Create(a + d * sc, lo));
                    }
                }
                else
                {
                    d = Phang(pl.GetFirstDerivative(i + 0.5));
                    tam.Add(Tuple.Create(pl.GetPointAtParameter(i + 0.5), 0));
                }
                double ang = GocDoc(d);
                var uy = new Vector3d(-Math.Sin(ang), Math.Cos(ang), 0);
                foreach (var c in tam)
                {
                    cands.Add(Tuple.Create(c.Item1 + uy * off, ang, c.Item2));
                    cands.Add(Tuple.Create(c.Item1 - uy * (off + (ChuDay + ChuDinh) * h), ang, c.Item2));
                }
            }
            int bVa = int.MaxValue, bLo = int.MaxValue;
            var best = cands[0];
            foreach (var c in cands)
            {
                int va = SoVa(KhungChu(c.Item1, c.Item2, W, h, TextHorizontalMode.TextCenter, m), vatCan, tol);
                if (va < bVa || (va == bVa && c.Item3 < bLo)) { bVa = va; bLo = c.Item3; best = c; }
                if (va == 0 && c.Item3 == 0) break;
            }
            var t = Draw.AddText(tr, db, space, text, best.Item1, h, best.Item2, layer, TextHorizontalMode.TextCenter, TextVerticalMode.TextBottom);
            vatCan.Add(KhungChu(best.Item1, best.Item2, W, h, TextHorizontalMode.TextCenter, 0));
            return t;
        }

        // ------------------------------------------------------------------ lấy tuyến ống (bấm điểm hoặc chọn đường có sẵn)

        sealed class TuyenOng
        {
            public Polyline Path;                 // polyline tạm (WCS)
            public ObjectId Goc = ObjectId.Null;  // đường có sẵn đã chọn (Null = bấm điểm)
            public bool GiuGoc;                   // giữ lại đường gốc
            public bool GocCoXData;               // đường gốc là ống vẽ bằng XE_ONGCTN
        }

        /// <summary>
        /// Bấm các điểm tuyến ống (Enter kết thúc, Undo lùi 1 điểm) hoặc gõ Chon để chọn Line/Polyline/Arc có sẵn.
        /// Khác Ask.Path: giữ lại Id + điểm bấm của đường gốc để thay đường gốc và xác định chiều nước chảy.
        /// </summary>
        static TuyenOng LayTuyen(HeOng he)
        {
            var ed = Cad.Ed;
            var o = new PromptPointOptions("\nĐiểm đầu " + (he.Thoat ? "ống (theo chiều nước chảy)" : "ống"));
            o.Keywords.Add("Chon");
            o.AppendKeywordsToMessage = true;
            var r = ed.GetPoint(o);
            if (r.Status == PromptStatus.Keyword) return ChonDuongGoc(he);
            if (r.Status != PromptStatus.OK) throw new CancelException();

            var ucsPts = new List<Point3d> { r.Value };
            while (true)
            {
                var last = ucsPts[ucsPts.Count - 1];
                var po = new PromptPointOptions("\nĐiểm tiếp theo (Enter = xong)") { UseBasePoint = true, BasePoint = last, AllowNone = true };
                if (ucsPts.Count > 1) { po.Keywords.Add("Undo"); po.AppendKeywordsToMessage = true; }
                var pr = ed.GetPoint(po);
                if (pr.Status == PromptStatus.None) break;
                if (pr.Status == PromptStatus.Keyword)
                {
                    if (ucsPts.Count > 1)
                    {
                        ed.DrawVector(ucsPts[ucsPts.Count - 2], last, -1, false); // xoá nét nháp
                        ucsPts.RemoveAt(ucsPts.Count - 1);
                    }
                    continue;
                }
                if (pr.Status != PromptStatus.OK) throw new CancelException();
                if (pr.Value.DistanceTo(last) < 1e-6) continue;
                ed.DrawVector(last, pr.Value, -1, false); // nét nháp, mất khi REDRAW
                ucsPts.Add(pr.Value);
            }
            if (ucsPts.Count < 2) throw new UserException("Cần ít nhất 2 điểm.");
            var wcs = new List<Point3d>();
            foreach (var p in ucsPts) wcs.Add(Ask.ToWcs(p));
            return new TuyenOng { Path = Draw.Pline(wcs) };
        }

        /// <summary>
        /// Chọn đường có sẵn: hệ thoát lấy đầu GẦN CHỖ BẤM làm đầu thượng lưu (đảo đường tạm nếu cần).
        /// Đường gốc là ống CTN (XData XE_CTN hoặc layer ống XE-CTN-*) thì luôn được thay; đường khác thì hỏi có giữ lại không.
        /// </summary>
        static TuyenOng ChonDuongGoc(HeOng he)
        {
            var pk = Ask.EntityWithPoint(he.Thoat ? "Chọn đường có sẵn - bấm GẦN ĐẦU THƯỢNG LƯU (Line/Polyline/Arc)" : "Chọn đường có sẵn (Line/Polyline/Arc)",
                typeof(Line), typeof(Polyline), typeof(Arc));
            var t = new TuyenOng { Goc = pk.Id };
            bool laOng, khoa;
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                var c = (Curve)tr.GetObject(pk.Id, OpenMode.ForRead);
                t.Path = Geo.ToPolyline(c);
                string h; int dn; double doc;
                t.GocCoXData = DocXData(c, out h, out dn, out doc);
                laOng = t.GocCoXData || LaLayerOng(c.Layer);
                var ltr = tr.GetObject(c.LayerId, OpenMode.ForRead) as LayerTableRecord;
                khoa = ltr != null && ltr.IsLocked;
                tr.Commit();
            }
            if (t.Path == null) throw new UserException("Không đọc được đường đã chọn.");
            if (he.Thoat && !t.Path.Closed && t.Path.Length > 1e-9)
            {
                if (!DauGanLaDauDuong(t.Path, pk.Point, t.Path.Length))
                {
                    var dao = DaoChieu(t.Path);
                    t.Path.Dispose();
                    t.Path = dao;
                }
                Cad.Msg("Chiều nước chảy: từ đầu gần chỗ bấm sang đầu kia.");
            }
            if (khoa)
            {
                t.GiuGoc = true;
                Cad.Msg("Đường gốc nằm trên layer đang khoá nên được giữ nguyên (mở khoá layer nếu muốn thay hẳn).");
            }
            else if (!laOng)
            {
                t.GiuGoc = Ask.YesNo("Giữ lại đường gốc", Settings.GetBool("nho.ctn.giugoc", false));
                Settings.Set("nho.ctn.giugoc", t.GiuGoc);
            }
            return t;
        }

        /// <summary>
        /// Nhãn DN + mũi tên đã gắn (XData) với ống cũ và còn nằm sát ống, không trên layer khoá - để xoá khi thay ống.
        /// soLienKet = số đối tượng còn gắn (kể cả cái không xoá được).
        /// </summary>
        static List<ObjectId> NhanCuCuaOng(ObjectId ongId, out int soLienKet)
        {
            soLienKet = 0;
            var res = new List<ObjectId>();
            var db = Cad.Db;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var ong = tr.GetObject(ongId, OpenMode.ForRead) as Curve;
                if (ong != null)
                {
                    var ds = LienKet(db, ong);
                    soLienKet = ds.Count;
                    foreach (var id in ds)
                    {
                        var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (e == null || e.OwnerId != ong.OwnerId) continue;
                        var ltr = tr.GetObject(e.LayerId, OpenMode.ForRead) as LayerTableRecord;
                        if (ltr != null && ltr.IsLocked) continue;
                        Point2d[] r; double nguong;
                        if (e is DBText t)
                        {
                            r = KhungChuCoSan(t);
                            nguong = BeRongChu(t.TextString, t.Height) / 2 + Settings.Paper(1) + 2 * t.Height;
                        }
                        else if (e is Solid so)
                        {
                            r = HinhSolid(so);
                            nguong = Settings.Paper(1);
                        }
                        else continue;
                        double x = 0, y = 0;
                        foreach (var q in r) { x += q.X; y += q.Y; }
                        if (r.Length > 0 && KhoangCachXY(ong, new Point3d(x / r.Length, y / r.Length, 0)) <= nguong) res.Add(id);
                    }
                }
                tr.Commit();
            }
            return res;
        }

        // ================================================================== NHÓM ỐNG

        [CommandMethod("XE_ONGCTN", CommandFlags.Modal)]
        [MepMenu(Menus.CTN, 100, "Ong", "Vẽ ống cấp thoát nước",
            Help = "Chọn hệ ống (cấp lạnh, cấp nóng, thoát xí, thoát rửa, thông hơi, nước mưa), nhập DN (nhớ riêng từng hệ); hệ thoát và nước mưa nhập thêm độ dốc i (%). "
                 + "Bấm các điểm theo tuyến ống (hệ thoát: theo chiều nước chảy) hoặc gõ C để chọn Line/Polyline/Arc có sẵn (hệ thoát: bấm gần đầu thượng lưu); "
                 + "đường chọn được thay bằng ống - chọn lại ống cũ để đổi DN thì nhãn, mũi tên cũ xoá theo; đường thường thì hỏi có giữ lại không. "
                 + "Ống là polyline trên layer của hệ, tự ghi nhãn DN25 / DN100 i=2% (né ống và chữ có sẵn) và mũi tên chiều chảy (hệ thoát).")]
        public static void VeOng() => Cad.Run("XE_ONGCTN", () =>
        {
            var he = HoiHe();
            int dn = Ask.Int("Đường kính DN (" + he.Ten.ToLowerInvariant() + ")", he.DnMacDinh, 6, 3000, "ctn.dn." + he.Key);
            double doc = he.Thoat ? HoiDoDoc(2, "ctn.doc." + he.Key) : 0;
            string nhan = NhanOng(he, dn, doc);
            var tuyen = LayTuyen(he);
            double dai;
            int soXoa = 0, soLienKet = 0;
            bool thayGoc;
            using (tuyen.Path)
            {
                var path = tuyen.Path;
                dai = path.Length;
                if (dai < 1e-9) throw new UserException("Đường ống có chiều dài bằng 0.");
                thayGoc = !tuyen.Goc.IsNull && !tuyen.GiuGoc;

                // nhãn + mũi tên của ống cũ (chọn lại ống XE_ONGCTN để đổi DN/hệ) - trừ cái mà ống khác cũng đang gắn (ống chép)
                var xoaKem = thayGoc && tuyen.GocCoXData ? NhanCuCuaOng(tuyen.Goc, out soLienKet) : new List<ObjectId>();
                var boQua = new HashSet<ObjectId>();
                if (!tuyen.Goc.IsNull) boQua.Add(tuyen.Goc);
                var lkKhac = new HashSet<long>();
                var vc = VatCanQuanh(VungQuanh(path, Settings.Paper(40)), boQua, lkKhac);
                xoaKem = xoaKem.Where(id => !lkKhac.Contains(id.Handle.Value)).ToList();
                var xoaSet = new HashSet<ObjectId>(xoaKem);
                var vatCan = vc.Where(v => !xoaSet.Contains(v.Item1)).Select(v => v.Item2).ToList();

                Cad.Tx((tr, db, space) =>
                {
                    if (thayGoc)
                    {
                        foreach (var id in xoaKem)
                        {
                            var e = tr.GetObject(id, OpenMode.ForWrite, false) as Entity;
                            if (e != null) { e.Erase(); soXoa++; }
                        }
                        tr.GetObject(tuyen.Goc, OpenMode.ForWrite).Erase();
                    }
                    var lay = he.Layer.Ensure(tr, db);
                    var gc = Layers.CtnGhiChu.Ensure(tr, db);
                    var pl = OngMoi(path, db, lay);
                    Draw.Add(tr, space, pl);
                    vatCan.AddRange(DoanOng(pl));
                    var lk = new List<Handle>();
                    if (he.Thoat)
                    {
                        var so = MuiTenDong(tr, db, space, pl, lay);
                        if (so != null) { lk.Add(so.Handle); vatCan.Add(HinhSolid(so)); }
                    }
                    var t = NhanTrenDuong(tr, db, space, pl, nhan, gc, vatCan);
                    if (t != null) lk.Add(t.Handle);
                    GhiXData(tr, db, pl, he.Key, dn, doc, lk);
                });
            }
            if (thayGoc)
            {
                if (!tuyen.GocCoXData) Cad.Msg("Đã thay đường gốc bằng ống.");
                else
                {
                    Cad.Msg("Đã thay ống cũ" + (soXoa > 0 ? " và xoá " + soXoa + " nhãn/mũi tên cũ" : "") + ".");
                    if (soLienKet == 0) Cad.Msg("Lưu ý: ống cũ không lưu liên kết nhãn - nếu còn nhãn DN cũ, hãy xoá tay.");
                    else if (soLienKet > soXoa) Cad.Msg("Lưu ý: còn " + (soLienKet - soXoa) + " nhãn/mũi tên cũ không xoá (đã dời xa ống, ống khác dùng chung hoặc layer khoá).");
                }
            }
            Cad.Msg("Đã vẽ ống " + he.Ten.ToLowerInvariant() + " " + nhan + ", dài " + So(Settings.ToMeter(dai), "0.00") + " m.");
        });

        [CommandMethod("XE_GHIONG", CommandFlags.Modal)]
        [MepMenu(Menus.CTN, 110, "Ong", "Ghi chú ống",
            Help = "Bấm lần lượt vào các đoạn ống (Line/Polyline/Arc), Enter để kết thúc. Nội dung gợi ý lấy từ ống vẽ bằng XE_ONGCTN, "
                 + "hoặc theo layer (thoát/mưa: DN100 i=2%, cấp: DN25), layer khác: nội dung lần trước; gõ để sửa. Chữ đặt song song đoạn ống, layer XE-CTN-GHICHU.")]
        public static void GhiOng() => Cad.Run("XE_GHIONG", () =>
        {
            int dem = 0;
            while (true)
            {
                var s = Ask.SegmentOrEnter("Chọn đoạn ống cần ghi chú");
                if (!s.HasValue) break;
                var seg = s.Value;
                Point3d a, b; string def; Point3d? tam;
                DocDoan(seg, out a, out b, out def, out tam);
                var text = (Ask.Text("Nội dung ghi chú", def) ?? "").Trim();
                if (text.Length == 0) { Cad.Msg("Bỏ qua (không có nội dung)."); continue; }
                Settings.Set("nho.ctn.ghiong", text);
                var at = seg.At;
                Cad.Tx((tr, db, space) =>
                {
                    var gc = Layers.CtnGhiChu.Ensure(tr, db);
                    Draw.LabelAtSegment(tr, db, space, a, b, at, text, DoiNhan(b - a, at, tam), gc);
                });
                dem++;
            }
            if (dem > 0) Cad.Msg("Đã ghi " + dem + " ghi chú ống.");
        });

        /// <summary>
        /// Hướng đoạn tại điểm bấm (đoạn cung của polyline: theo tiếp tuyến thay vì dây cung), tâm cung (nếu là cung)
        /// và nội dung gợi ý.
        /// </summary>
        static void DocDoan(Ask.SegmentPick s, out Point3d a, out Point3d b, out string def, out Point3d? tam)
        {
            a = s.A; b = s.B; def = ""; tam = null;
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                var e = tr.GetObject(s.Id, OpenMode.ForRead) as Entity;
                var pl = e as Polyline;
                var arc = e as Arc;
                if (arc != null) tam = arc.Center;
                if (pl != null)
                {
                    try
                    {
                        Point3d pa, pb;
                        int seg = Geo.NearestSegment(pl, s.At, out pa, out pb);
                        if (Math.Abs(pl.GetBulgeAt(seg)) > 1e-9)
                        {
                            tam = pl.GetArcSegmentAt(seg).Center;
                            var d = pl.GetFirstDerivative(pl.GetParameterAtPoint(s.At));
                            d = new Vector3d(d.X, d.Y, 0);
                            if (d.Length > 1e-12) { d = d.GetNormal(); a = s.At - d; b = s.At + d; }
                        }
                    }
                    catch (System.Exception) { /* giữ hướng dây cung */ }
                }
                def = NoiDungMacDinh(e, s.Layer);
                tr.Commit();
            }
        }

        /// <summary>Gợi ý: XData của ống &gt; theo layer hệ (DN, độ dốc đã nhớ ở XE_ONGCTN) &gt; nội dung lần trước.</summary>
        static string NoiDungMacDinh(Entity e, string layer)
        {
            var hl = HeTheoLayer(layer);
            string he; int dn; double doc;
            if (DocXData(e, out he, out dn, out doc)) return NhanOng(hl ?? TimHe(he), dn, doc);
            if (hl != null)
            {
                int d = Settings.GetInt("nho.ctn.dn." + hl.Key, hl.DnMacDinh);
                double i = hl.Thoat ? Settings.GetDouble("nho.ctn.doc." + hl.Key, 2) : 0;
                return NhanOng(hl, d, i);
            }
            return Settings.Get("nho.ctn.ghiong", "");
        }

        // ================================================================== NHÓM CAO ĐỘ

        [CommandMethod("XE_CAODO", CommandFlags.Modal)]
        [MepMenu(Menus.CTN, 200, "CaoDo", "Ghi cao độ ống thoát theo độ dốc",
            Help = "Chọn ống (Line/Polyline/Arc), bấm GẦN ĐẦU CAO (thượng lưu); nhập cao độ đầu cao (m, có thể âm) và độ dốc i (%). "
                 + "Lệnh ghi cao độ +2.950 / -0.450 kèm mốc ▼ tại mọi đỉnh (gồm đầu và cuối), giảm dần theo chiều dài thật dọc ống (tính cả đoạn cong), "
                 + "chữ tự né ống, nhãn DN và chữ có sẵn; in bảng cao độ ra dòng lệnh. Layer XE-CTN-GHICHU.")]
        public static void CaoDo() => Cad.Run("XE_CAODO", () =>
        {
            var pk = Ask.EntityWithPoint("Chọn ống (bấm GẦN ĐẦU CAO - thượng lưu)", typeof(Line), typeof(Polyline), typeof(Arc));
            Polyline pl;
            double docXData = -1;
            bool ongThoat = false; // ống thoát/mưa vẽ bằng XE_ONGCTN (vẽ theo chiều nước chảy)
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                var c = (Curve)tr.GetObject(pk.Id, OpenMode.ForRead);
                pl = Geo.ToPolyline(c);
                string h; int dn; double doc;
                if (DocXData(c, out h, out dn, out doc))
                {
                    docXData = doc;
                    var he = TimHe(h);
                    ongThoat = he != null && he.Thoat && c is Polyline;
                }
                tr.Commit();
            }
            if (pl == null) throw new UserException("Không đọc được đường đã chọn.");
            using (pl)
            {
                if (pl.Closed) throw new UserException("Polyline kín không xác định được đầu/cuối ống - hãy chọn polyline hở.");
                int n = pl.NumberOfVertices;
                double L = pl.Length;
                if (n < 2 || L < 1e-9) throw new UserException("Đường chọn có chiều dài bằng 0.");
                bool tuDau = DauGanLaDauDuong(pl, pk.Point, L);
                Cad.Msg("Đầu cao = " + (tuDau ? "điểm đầu" : "điểm cuối") + " của đường (gần chỗ bấm); dài " + So(Settings.ToMeter(L), "0.000") + " m.");
                if (ongThoat && !tuDau)
                    Cad.Msg("Lưu ý: ống này vẽ bằng XE_ONGCTN theo chiều nước chảy (mũi tên) - đầu cao thường là ĐIỂM ĐẦU; kiểm tra lại nếu bấm nhầm đầu.");

                double z0 = Ask.Double("Cao độ đầu cao (m)", 0, allowZero: true, allowNegative: true, remember: "ctn.cd.z0");
                double i;
                if (docXData > 0)
                {
                    i = HoiDoDoc(docXData, null);
                    Settings.Set("nho.ctn.cd.doc", i);
                }
                else i = HoiDoDoc(2, "ctn.cd.doc");

                // đỉnh: chỉ số, khoảng cách từ đầu cao (đơn vị bản vẽ), cao độ (m)
                var ds = new List<Tuple<int, double, double>>();
                double prevD = double.NaN;
                for (int k = 0; k < n; k++)
                {
                    double d = pl.GetDistanceAtParameter(k);
                    if (!double.IsNaN(prevD) && Math.Abs(d - prevD) < 1e-9) continue; // đỉnh trùng
                    prevD = d;
                    double s = tuDau ? d : L - d;
                    if (s < 0) s = 0;
                    double z = z0 - i / 100.0 * Settings.ToMeter(s);
                    ds.Add(Tuple.Create(k, s, z));
                }

                // vật cản: chính ống + chữ, mốc, nhãn DN, mũi tên, ống CTN khác quanh đó
                var vatCan = VatCanQuanh(VungQuanh(pl, Settings.Paper(40)), new HashSet<ObjectId> { pk.Id }, null).Select(v => v.Item2).ToList();
                vatCan.AddRange(DoanOng(pl));
                Cad.Tx((tr, db, space) =>
                {
                    var gc = Layers.CtnGhiChu.Ensure(tr, db);
                    foreach (var t in ds)
                    {
                        var huong = HuongMoc(pl, t.Item1);
                        if (huong.Count == 0) continue;
                        MocCaoDo(tr, db, space, pl.GetPoint3dAt(t.Item1), huong, FmtCaoDo(t.Item3), gc, vatCan);
                    }
                });

                var theoDong = ds.OrderBy(t => t.Item2).ToList();
                Cad.Msg("=== CAO ĐỘ ỐNG (i = " + So(i) + "%) ===");
                Cad.Msg("Điểm | Cách đầu cao (m) | Cao độ (m)");
                for (int k = 0; k < theoDong.Count; k++)
                    Cad.Msg((k + 1) + " | " + So(Settings.ToMeter(theoDong[k].Item2), "0.000") + " | " + FmtCaoDo(theoDong[k].Item3));
                double dz = theoDong[0].Item3 - theoDong[theoDong.Count - 1].Item3;
                Cad.Msg("Tổng chiều dài " + So(Settings.ToMeter(L), "0.000") + " m, chênh cao " + So(dz, "0.000") + " m.");
            }
        });

        /// <summary>Đầu gần điểm bấm (đo dọc theo đường) có phải điểm đầu của đường không.</summary>
        static bool DauGanLaDauDuong(Polyline pl, Point3d pick, double L)
        {
            try
            {
                var p0 = pl.GetPoint3dAt(0);
                var cp = pl.GetClosestPointTo(new Point3d(pick.X, pick.Y, p0.Z), false);
                return pl.GetDistAtPoint(cp) <= L / 2;
            }
            catch (System.Exception)
            {
                return pick.DistanceTo(pl.StartPoint) <= pick.DistanceTo(pl.EndPoint);
            }
        }

        /// <summary>
        /// Tiếp tuyến (đơn vị, phẳng XY) của đoạn seg tại đầu (atEnd=false) hoặc cuối đoạn, theo chiều vẽ.
        /// Đoạn cung: dây cung xoay ∓θ/2 (θ = 4·atan(bulge)) - tính đúng tại đỉnh, không lệch góc.
        /// </summary>
        static Vector3d HuongDoan(Polyline pl, int seg, bool atEnd)
        {
            int n = pl.NumberOfVertices;
            var day = Phang(pl.GetPoint3dAt((seg + 1) % n) - pl.GetPoint3dAt(seg));
            double bulge = pl.GetBulgeAt(seg);
            if (Math.Abs(bulge) < 1e-9) return day;
            double nua = 2 * Math.Atan(bulge);       // θ/2
            if (pl.Normal.Z < 0) nua = -nua;          // polyline lật (pháp tuyến -Z)
            return day.RotateBy(atEnd ? nua : -nua, Vector3d.ZAxis);
        }

        /// <summary>
        /// Hướng chữ cao độ thử tại đỉnh k (kèm chiều dài còn trống dọc ống theo hướng đó; ra ngoài = vô hạn), theo thứ tự ưu tiên:
        /// đầu ống - dọc đoạn đầu rồi ra ngoài; cuối ống - ra ngoài theo phần kéo dài của đoạn cuối rồi quay vào;
        /// đỉnh giữa - dọc đoạn đi ra, theo phần kéo dài đoạn đi vào, ngược đoạn đi vào, theo phần kéo dài ngược đoạn đi ra.
        /// </summary>
        static List<Tuple<Vector3d, double>> HuongMoc(Polyline pl, int k)
        {
            int n = pl.NumberOfVertices;
            int ra = -1, vao = -1;
            for (int j = k; j < n - 1; j++)
                if (pl.GetPoint3dAt(j).DistanceTo(pl.GetPoint3dAt(j + 1)) > 1e-9) { ra = j; break; }
            for (int j = Math.Min(k, n - 1) - 1; j >= 0; j--)
                if (pl.GetPoint3dAt(j).DistanceTo(pl.GetPoint3dAt(j + 1)) > 1e-9) { vao = j; break; }
            var ds = new List<Tuple<Vector3d, double>>();
            var tol = new Tolerance(1e-6, 1e-6);
            Action<Vector3d, double> them = (v, cho) =>
            {
                foreach (var x in ds) if (x.Item1.IsEqualTo(v, tol)) return;
                ds.Add(Tuple.Create(v, cho));
            };
            double vo = double.MaxValue;
            double lRa = ra >= 0 ? pl.GetPoint3dAt(ra).DistanceTo(pl.GetPoint3dAt(ra + 1)) : 0;
            double lVao = vao >= 0 ? pl.GetPoint3dAt(vao).DistanceTo(pl.GetPoint3dAt(vao + 1)) : 0;
            if (ra >= 0 && vao < 0) { var o = HuongDoan(pl, ra, false); them(o, lRa); them(-o, vo); }
            else if (ra < 0 && vao >= 0) { var i = HuongDoan(pl, vao, true); them(i, vo); them(-i, lVao); }
            else if (ra >= 0)
            {
                var o = HuongDoan(pl, ra, false);
                var i = HuongDoan(pl, vao, true);
                them(o, lRa); them(i, vo); them(-i, lVao); them(-o, vo);
            }
            return ds;
        }

        /// <summary>
        /// Mốc cao độ: tam giác đặc ▼ (rộng 1.6, cao 1.4 mm giấy) đỉnh chạm ống tại p, chữ cao độ cạnh mốc, song song hướng đã chọn.
        /// Thử các hướng (HuongMoc) × phía (ngược phía nhãn DN trước). Điểm phạt = 4 × số chỗ chữ đè (ống, chữ, mốc, nhãn có sẵn trong vatCan)
        /// + số chỗ mốc đè; cùng điểm thì ưu tiên chữ không chạy quá đỉnh kế tiếp, rồi theo thứ tự thử. Chỉ khi mọi chỗ sát mốc đều làm chữ
        /// bị đè mới thử dời chữ xa mốc thêm 1.5 / 3 / 4.5 mm giấy. Chữ + mốc vừa đặt được thêm vào vatCan.
        /// </summary>
        static void MocCaoDo(Transaction tr, Database db, BlockTableRecord space, Point3d p, List<Tuple<Vector3d, double>> huong, string text, string layer, List<Point2d[]> vatCan)
        {
            double h = Settings.TextHeight;
            double w = Settings.Paper(1.6), hm = Settings.Paper(1.4), g = Settings.Paper(0.5);
            double m = Settings.Paper(0.3), tol = Settings.Paper(0.02), buoc = Settings.Paper(1.5);
            double W = BeRongChu(text, h);
            int bDiem = int.MaxValue, bTran = int.MaxValue, bK = 0;
            Point3d bA = p, bB = p, bPos = p;
            double bAng = 0;
            var bHm = TextHorizontalMode.TextLeft;
            Point2d[] bKhung = null, bTg = null;
            bool xong = false;
            for (int k = 0; k <= 3 && !xong; k++)
            {
                if (k > 0 && bDiem < 4) break; // đã có chỗ chữ không bị đè (chỉ mốc chạm) - giữ chữ sát mốc
                foreach (var hd in huong)
                {
                    var d = hd.Item1;
                    double ang = GocDoc(d);
                    var ux = new Vector3d(Math.Cos(ang), Math.Sin(ang), 0);
                    var uy = new Vector3d(-Math.Sin(ang), Math.Cos(ang), 0);
                    bool phai = d.DotProduct(ux) >= 0; // chữ chạy theo hướng d
                    var hmode = phai ? TextHorizontalMode.TextLeft : TextHorizontalMode.TextRight;
                    double lui = w / 2 + g + k * buoc; // từ đỉnh tới đầu chữ
                    int tran = lui + W > hd.Item2 ? 1 : 0;
                    foreach (int phia in new[] { -1, 1 }) // -1: ngược phía nhãn DN (nhãn mặc định ghi phía "trên")
                    {
                        var len = uy * phia;
                        var a = p + len * hm - ux * (w / 2);
                        var b = p + len * hm + ux * (w / 2);
                        var pos = p + ux * (lui * (phai ? 1 : -1)) + uy * (phia > 0 ? g : -(g + (ChuDay + ChuDinh) * h));
                        var khung = KhungChu(pos, ang, W, h, hmode, m);
                        var tg = new[] { P2(p), P2(a), P2(b) };
                        int diem = 4 * SoVa(khung, vatCan, tol) + SoVa(tg, vatCan, tol);
                        if (diem < bDiem || (diem == bDiem && k == bK && tran < bTran))
                        {
                            bDiem = diem; bTran = tran; bK = k;
                            bA = a; bB = b; bPos = pos; bAng = ang; bHm = hmode; bKhung = khung; bTg = tg;
                        }
                        if (diem == 0 && tran == 0) { xong = true; break; }
                    }
                    if (xong) break;
                }
            }
            if (bKhung == null) return;
            var so = new Solid(p, bA, bB);
            so.SetDatabaseDefaults(db);
            so.Layer = layer;
            Draw.Add(tr, space, so);
            Draw.AddText(tr, db, space, text, bPos, h, bAng, layer, bHm, TextVerticalMode.TextBottom);
            vatCan.Add(bKhung);
            vatCan.Add(bTg);
        }

        // ================================================================== NHÓM KÝ HIỆU

        [CommandMethod("XE_ONGDUNG", CommandFlags.Modal)]
        [MepMenu(Menus.CTN, 300, "KyHieu", "Ký hiệu ống đứng",
            Help = "Nhập tiền tố (ÔĐ-C, ÔĐ-T...), số bắt đầu và DN, rồi bấm lần lượt vị trí các ống đứng; Enter để kết thúc. "
                 + "Mỗi ống đứng gồm vòng tròn Ø3 mm giấy (block XE_CTN_ONGDUNG, layer XE-CTN-THIETBI) và chữ ÔĐ-C1 DN100 có đường dẫn, xuôi theo UCS hiện hành; "
                 + "số tự tăng và được nhớ riêng theo từng tiền tố cho lần sau.")]
        public static void OngDung() => Cad.Run("XE_ONGDUNG", () =>
        {
            var tien = (Ask.Text("Tiền tố ký hiệu", "ÔĐ-C", "ctn.od.tiento") ?? "").Trim();
            if (tien.Length == 0) tien = "ÔĐ-C";
            string khoaSo = "ctn.od.so." + KhoaAnToan(tien);
            int so = Ask.Int("Số thứ tự bắt đầu", 1, 0, 999999, khoaSo);
            int dn = Ask.Int("Đường kính DN", 100, 6, 3000, "ctn.od.dn");
            // chữ xuôi theo trục X của UCS (đọc được khi xem PLAN theo UCS) - cùng hướng mặc định với XE_KYHIEUCTN
            double ang = GocUcs();
            var ux = new Vector3d(Math.Cos(ang), Math.Sin(ang), 0);
            var uy = new Vector3d(-Math.Sin(ang), Math.Cos(ang), 0);
            var cheo = (ux + uy).GetNormal();
            int dem = 0;
            while (true)
            {
                string ten = tien + so.ToString(IC);
                var p = Ask.PointOrEnter("Vị trí ống đứng " + ten + " (Enter = xong)");
                if (!p.HasValue) break;
                var pos = p.Value;
                string chu = ten + " DN" + dn.ToString(IC);
                Cad.Tx((tr, db, space) =>
                {
                    var tb = Layers.CtnThietBi.Ensure(tr, db);
                    var gc = Layers.CtnGhiChu.Ensure(tr, db);
                    var bid = Blocks.Ensure(tr, db, BlkOngDung, (btr, t) =>
                    {
                        PutKhoi(t, db, btr, CI(0, 0, 1.5));
                        PutThuocTinhAn(t, db, btr, "SOHIEU", "Số hiệu ống đứng", new Point3d(0, 0, 0), 2.5);
                        PutThuocTinhAn(t, db, btr, "DN", "Đường kính DN", new Point3d(0, -3, 0), 2.5);
                    });
                    Blocks.Insert(tr, db, space, bid, pos, Settings.SymbolScale, ang, tb,
                        new Dictionary<string, string> { { "SOHIEU", ten }, { "DN", dn.ToString(IC) } });
                    var mep = pos + cheo * Settings.Paper(1.5);
                    var gay = pos + cheo * Settings.Paper(3.5);
                    Draw.AddLine(tr, db, space, mep, gay, gc);
                    Draw.AddText(tr, db, space, chu, gay + ux * Settings.Paper(0.5), Settings.TextHeight, ang, gc,
                        TextHorizontalMode.TextLeft, TextVerticalMode.TextVerticalMid);
                });
                dem++;
                so++;
                Settings.Set("nho." + khoaSo, so);
            }
            if (dem > 0) Cad.Msg("Đã đặt " + dem + " ống đứng; số tiếp theo: " + tien + so.ToString(IC) + ".");
        });

        [CommandMethod("XE_KYHIEUCTN", CommandFlags.Modal)]
        [MepMenu(Menus.CTN, 310, "KyHieu", "Chèn ký hiệu CTN",
            Help = "Chọn loại: van chặn, van một chiều, phễu thu sàn, đồng hồ nước, cửa thông tắc, vòi nước. Bấm điểm chèn rồi bấm điểm thứ 2 để định hướng "
                 + "(Enter = 0°, theo trục X của UCS; phễu thu sàn không hỏi hướng); lặp đến khi Enter. Ký hiệu là block XE_CTN_* trên layer XE-CTN-THIETBI.")]
        public static void KyHieu() => Cad.Run("XE_KYHIEUCTN", () =>
        {
            string def = Settings.Get("nho.ctn.kyhieu", "VanChan");
            if (!DsKyHieu.Any(k => k[0] == def)) def = "VanChan";
            var key = Ask.Keyword("Loại ký hiệu", def, DsKyHieu.Select(k => k[0]).ToArray());
            var kh = DsKyHieu.FirstOrDefault(k => k[0] == key) ?? DsKyHieu[0];
            Settings.Set("nho.ctn.kyhieu", kh[0]);
            bool hoiHuong = kh[0] != "PheuThu";
            string tenThuong = kh[2].ToLowerInvariant();
            int dem = 0;
            while (true)
            {
                var p = Ask.PointOrEnter("Điểm chèn " + tenThuong + " (Enter = xong)");
                if (!p.HasValue) break;
                var pos = p.Value;
                double rot = GocUcs();
                if (hoiHuong)
                {
                    var q = Ask.PointOrEnter("Hướng: bấm điểm thứ 2 (Enter = 0°)", pos);
                    if (q.HasValue && new Vector3d(q.Value.X - pos.X, q.Value.Y - pos.Y, 0).Length > 1e-9) rot = Geo.AngleXY(pos, q.Value);
                }
                Cad.Tx((tr, db, space) =>
                {
                    var tb = Layers.CtnThietBi.Ensure(tr, db);
                    var bid = KhoiKyHieu(tr, db, kh[0], kh[1]);
                    Blocks.Insert(tr, db, space, bid, pos, Settings.SymbolScale, rot, tb);
                });
                dem++;
            }
            if (dem > 0) Cad.Msg("Đã chèn " + dem + " " + tenThuong + ".");
        });

        // ------------------------------------------------------------------ dựng block (thay Blocks.Put / PutAttribute:
        // bản Core hiện tại gán LinetypeId = ObjectId.Null -> lỗi eNullObjectId)

        /// <summary>Thêm hình vào định nghĩa block: layer 0, màu/nét/độ dày ByBlock.</summary>
        static void PutKhoi(Transaction tr, Database db, BlockTableRecord btr, Entity e)
        {
            e.SetDatabaseDefaults(db);
            e.Layer = "0";
            e.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByBlock, 0);
            try { e.Linetype = "ByBlock"; } catch (System.Exception) { }
            e.LineWeight = LineWeight.ByBlock;
            btr.AppendEntity(e);
            tr.AddNewlyCreatedDBObject(e, true);
        }

        /// <summary>Thuộc tính ẩn (lưu dữ liệu cho thống kê), chữ căn giữa tại pos (mm giấy).</summary>
        static void PutThuocTinhAn(Transaction tr, Database db, BlockTableRecord btr, string tag, string prompt, Point3d pos, double h)
        {
            var ad = new AttributeDefinition();
            ad.SetDatabaseDefaults(db);
            ad.Tag = tag;
            ad.Prompt = prompt;
            ad.TextString = "";
            ad.TextStyleId = Draw.EnsureTextStyle(tr, db);
            ad.Height = h;
            ad.Position = pos;
            ad.Invisible = true;
            ad.HorizontalMode = TextHorizontalMode.TextCenter;
            ad.VerticalMode = TextVerticalMode.TextVerticalMid;
            ad.AlignmentPoint = pos;
            PutKhoi(tr, db, btr, ad);
            ad.AdjustAlignment(db);
        }

        static Polyline PL(bool closed, params double[] xy)
        {
            var pl = new Polyline(xy.Length / 2);
            for (int i = 0; i + 1 < xy.Length; i += 2) pl.AddVertexAt(i / 2, new Point2d(xy[i], xy[i + 1]), 0, 0, 0);
            pl.Closed = closed;
            return pl;
        }

        static Line LN(double x1, double y1, double x2, double y2) => new Line(new Point3d(x1, y1, 0), new Point3d(x2, y2, 0));

        static Circle CI(double x, double y, double r) => new Circle(new Point3d(x, y, 0), Vector3d.ZAxis, r);

        static Solid SO(double x1, double y1, double x2, double y2, double x3, double y3) =>
            new Solid(new Point3d(x1, y1, 0), new Point3d(x2, y2, 0), new Point3d(x3, y3, 0));

        /// <summary>Định nghĩa block ký hiệu (mm giấy, tâm (0,0), ống chạy theo trục X).</summary>
        static ObjectId KhoiKyHieu(Transaction tr, Database db, string key, string name)
        {
            return Blocks.Ensure(tr, db, name, (btr, t) =>
            {
                Action<Entity> put = e => PutKhoi(t, db, btr, e);
                switch (key)
                {
                    case "VanChan": // 2 tam giác đối đỉnh 4 × 2.4 mm
                        put(PL(true, -2, 1.2, -2, -1.2, 2, 1.2, 2, -1.2));
                        break;
                    case "MotChieu": // như van chặn, nửa phía thượng lưu tô đặc (mũi đặc chỉ chiều cho phép chảy +X)
                        put(PL(true, -2, 1.2, -2, -1.2, 2, 1.2, 2, -1.2));
                        put(SO(-2, 1.2, -2, -1.2, 0, 0));
                        break;
                    case "PheuThu": // vòng tròn Ø4 + lưới #
                    {
                        put(CI(0, 0, 2));
                        double c = Math.Sqrt(4 - 0.7 * 0.7);
                        put(LN(-0.7, -c, -0.7, c));
                        put(LN(0.7, -c, 0.7, c));
                        put(LN(-c, -0.7, c, -0.7));
                        put(LN(-c, 0.7, c, 0.7));
                        break;
                    }
                    case "DongHo": // vòng tròn Ø4 + kim chéo có mũi tên
                        put(CI(0, 0, 2));
                        put(LN(-1.2, -1.2, 0.714, 0.714));
                        put(SO(1.35, 1.35, 0.467, 0.961, 0.961, 0.467));
                        break;
                    case "ThongTac": // vòng tròn Ø3.6 + chữ T (nút bịt)
                        put(CI(0, 0, 1.8));
                        put(LN(-1.0, 0.7, 1.0, 0.7));
                        put(LN(0, 0.7, 0, -1.1));
                        break;
                    case "VoiNuoc": // thân tròn tại điểm nối, tay vặn phía trên, vòi cong xuống theo hướng +X
                        put(CI(0, 0, 0.8));
                        put(LN(0, 0.8, 0, 1.8));
                        put(LN(-0.9, 1.8, 0.9, 1.8));
                        put(PL(false, 0.8, 0, 2.4, 0, 2.4, -1.0));
                        break;
                    default:
                        put(CI(0, 0, 1.5));
                        break;
                }
            });
        }

        // ================================================================== NHÓM TÍNH TOÁN

        sealed class CoOng
        {
            public string Ten;  // DN25 / D32
            public double Dn;   // đường kính ngoài (mm)
            public double Dt;   // đường kính trong (mm)
        }

        static CoOng Thep(int dn, double od, double t) => new CoOng { Ten = "DN" + dn, Dn = od, Dt = Math.Round(od - 2 * t, 2) };
        static CoOng Nhua(int od, double t) => new CoOng { Ten = "D" + od, Dn = od, Dt = Math.Round(od - 2 * t, 2) };

        /// <summary>Ống thép mạ kẽm BS 1387 hạng trung (DN15–150), DN200–300 theo ASTM A53 Sch.STD.</summary>
        static readonly CoOng[] BangThep =
        {
            Thep(15, 21.3, 2.6), Thep(20, 26.9, 2.6), Thep(25, 33.7, 3.2), Thep(32, 42.4, 3.2), Thep(40, 48.3, 3.2),
            Thep(50, 60.3, 3.6), Thep(65, 76.1, 3.6), Thep(80, 88.9, 4.0), Thep(100, 114.3, 4.5), Thep(125, 139.7, 5.0),
            Thep(150, 165.1, 5.0), Thep(200, 219.1, 8.18), Thep(250, 273.0, 9.27), Thep(300, 323.8, 9.53),
        };

        /// <summary>Ống PPR PN10 (SDR11, DIN 8077).</summary>
        static readonly CoOng[] BangPpr =
        {
            Nhua(20, 1.9), Nhua(25, 2.3), Nhua(32, 2.9), Nhua(40, 3.7), Nhua(50, 4.6), Nhua(63, 5.8),
            Nhua(75, 6.8), Nhua(90, 8.2), Nhua(110, 10.0), Nhua(125, 11.4), Nhua(160, 14.6),
        };

        /// <summary>Ống HDPE PE100 PN10 (SDR17, ISO 4427); D20–D32 lấy thành tối thiểu 2.0 mm.</summary>
        static readonly CoOng[] BangHdpe =
        {
            Nhua(20, 2.0), Nhua(25, 2.0), Nhua(32, 2.0), Nhua(40, 2.4), Nhua(50, 3.0), Nhua(63, 3.8), Nhua(75, 4.5),
            Nhua(90, 5.4), Nhua(110, 6.6), Nhua(125, 7.4), Nhua(140, 8.3), Nhua(160, 9.5), Nhua(200, 11.9),
            Nhua(250, 14.8), Nhua(315, 18.7),
        };

        /// <summary>Vận tốc (m/s): q (L/s), dt (mm).</summary>
        static double VanToc(double q, double dt)
        {
            double d = dt / 1000.0;
            return q / 1000.0 / (Math.PI * d * d / 4);
        }

        /// <summary>Tổn thất Hazen–Williams (m cột nước / 100 m): i = 10.67·Q^1.852 / (C^1.852·D^4.87), Q m³/s, D m.</summary>
        static double TonThat100(double q, double dt, double c)
        {
            double Q = q / 1000.0, d = dt / 1000.0;
            return 100.0 * 10.67 * Math.Pow(Q, 1.852) / (Math.Pow(c, 1.852) * Math.Pow(d, 4.87));
        }

        [CommandMethod("XE_CHONONG", CommandFlags.Modal)]
        [MepMenu(Menus.CTN, 400, "TinhToan", "Tính chọn đường kính ống cấp",
            Help = "Nhập lưu lượng q (L/s), vận tốc tối đa (m/s, mặc định 1.5) và vật liệu. Lệnh chọn cỡ nhỏ nhất có v ≤ vmax, in bảng các cỡ lân cận: "
                 + "D trong (mm), v (m/s), tổn thất i theo Hazen–Williams (m cột nước/100 m). Giả định: thép mạ kẽm BS 1387 hạng trung (DN200–300: ASTM A53 Sch.STD), C=120; "
                 + "PPR PN10 (SDR11), C=150; HDPE PE100 PN10 (SDR17), C=150; ống nhựa ghi theo đường kính ngoài D.")]
        public static void ChonOng() => Cad.Run("XE_CHONONG", () =>
        {
            double q = Ask.Double("Lưu lượng tính toán q (L/s)", 1, remember: "ctn.q");
            double vmax = Ask.Double("Vận tốc tối đa (m/s)", 1.5, remember: "ctn.vmax");
            string def = Settings.Get("nho.ctn.vatlieu", "Thep");
            if (def != "Thep" && def != "PPR" && def != "HDPE") def = "Thep";
            var vl = Ask.Keyword("Vật liệu ống", def, "Thep", "PPR", "HDPE");
            Settings.Set("nho.ctn.vatlieu", vl);

            CoOng[] bang; double c; string tenVl;
            if (vl == "PPR") { bang = BangPpr; c = 150; tenVl = "Ống PPR PN10 (SDR11)"; }
            else if (vl == "HDPE") { bang = BangHdpe; c = 150; tenVl = "Ống HDPE PE100 PN10 (SDR17)"; }
            else { bang = BangThep; c = 120; tenVl = "Ống thép mạ kẽm (BS 1387 hạng trung; DN200-300 Sch.STD)"; }

            int chon = -1;
            for (int k = 0; k < bang.Length; k++)
                if (VanToc(q, bang[k].Dt) <= vmax + 1e-12) { chon = k; break; }
            bool vuot = chon < 0;
            if (vuot) chon = bang.Length - 1;

            Cad.Msg("=== CHỌN ĐƯỜNG KÍNH ỐNG CẤP ===");
            Cad.Msg(tenVl + ", Hazen-Williams C = " + So(c) + "; q = " + So(q, "0.###") + " L/s, vmax = " + So(vmax) + " m/s");
            Cad.Msg("Cỡ ống | D ngoài (mm) | D trong (mm) | v (m/s) | i (m/100 m)");
            int tu = Math.Max(0, chon - 2), den = Math.Min(bang.Length - 1, chon + 2);
            for (int k = tu; k <= den; k++)
            {
                var co = bang[k];
                Cad.Msg(co.Ten + " | " + So(co.Dn, "0.0") + " | " + So(co.Dt, "0.0#") + " | " + So(VanToc(q, co.Dt), "0.00") + " | "
                        + So(TonThat100(q, co.Dt, c), "0.00") + (k == chon ? (vuot ? "   <= lớn nhất, CHƯA ĐẠT" : "   <= CHỌN") : ""));
            }
            var cc = bang[chon];
            double v = VanToc(q, cc.Dt), i100 = TonThat100(q, cc.Dt, c);
            if (vuot)
                Cad.Msg("VƯỢT BẢNG: cỡ lớn nhất " + cc.Ten + " vẫn có v = " + So(v, "0.00") + " m/s > " + So(vmax) + " m/s - cần chia nhiều ống hoặc dùng ống lớn hơn.");
            else
                Cad.Msg("KẾT QUẢ: chọn " + cc.Ten + " (D trong " + So(cc.Dt, "0.0#") + " mm) - v = " + So(v, "0.00") + " m/s ≤ " + So(vmax)
                        + " m/s, tổn thất i = " + So(i100, "0.00") + " m/100 m.");
        });

        // ================================================================== NHÓM THỐNG KÊ

        static bool LaLayerOng(string layer)
        {
            if (string.IsNullOrEmpty(layer) || !layer.StartsWith("XE-CTN-", StringComparison.OrdinalIgnoreCase)) return false;
            return !layer.Equals(Layers.CtnGhiChu.Name, StringComparison.OrdinalIgnoreCase)
                && !layer.Equals(Layers.CtnThietBi.Name, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Chọn ống để thống kê, có từ khoá TatCa (mọi layer). Enter không chọn gì = tất cả trong không gian hiện hành.</summary>
        static ObjectId[] ChonOngThongKe(out bool tatCa)
        {
            bool tc = false;
            var filter = Ask.TypeFilter("LINE,LWPOLYLINE,POLYLINE,ARC");
            var o = new PromptSelectionOptions();
            o.Keywords.Add("TatCa");
            o.MessageForAdding = "\nChọn ống cần thống kê (Enter = tất cả) [TatCa = lấy mọi layer]";
            o.KeywordInput += (s, e) => { tc = true; Cad.Msg("Lấy ống trên MỌI layer."); };
            var r = Cad.Ed.GetSelection(o, filter);
            tatCa = tc;
            if (r.Status == PromptStatus.Cancel) throw new CancelException();
            if (r.Status == PromptStatus.OK && r.Value != null && r.Value.Count > 0) return r.Value.GetObjectIds();

            var list = new List<TypedValue>(filter.GetFilter());
            string tab = "Model";
            try { tab = Convert.ToString(Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("CTAB"), IC); } catch { }
            list.Add(new TypedValue(410, tab));
            var all = Cad.Ed.SelectAll(new SelectionFilter(list.ToArray()));
            if (all.Status != PromptStatus.OK || all.Value == null) return new ObjectId[0];
            Cad.Msg("Đã lấy tất cả: " + all.Value.Count + " đối tượng.");
            return all.Value.GetObjectIds();
        }

        sealed class NhomOng
        {
            public string Layer;
            public int Dn;
            public int SoDoan;
            public double Dai; // đơn vị bản vẽ
        }

        [CommandMethod("XE_TKONGCTN", CommandFlags.Modal)]
        [MepMenu(Menus.CTN, 500, "ThongKe", "Thống kê chiều dài ống CTN",
            Help = "Chọn ống (Enter = tất cả). Mặc định chỉ lấy Line/Polyline/Arc trên layer XE-CTN-* (trừ GHICHU, THIETBI); gõ TatCa để lấy mọi layer. "
                 + "Kết quả nhóm theo hệ/layer và DN (DN có với ống vẽ bằng XE_ONGCTN), số đoạn = số đối tượng; xuất bảng AutoCAD hoặc Excel.")]
        public static void ThongKeOng() => Cad.Run("XE_TKONGCTN", () =>
        {
            bool tatCa;
            var ids = ChonOngThongKe(out tatCa);
            var nhom = new Dictionary<string, NhomOng>(StringComparer.OrdinalIgnoreCase);
            int boQua = 0;
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var id in ids)
                {
                    var c = tr.GetObject(id, OpenMode.ForRead) as Curve;
                    if (c == null) continue;
                    if (!tatCa && !LaLayerOng(c.Layer)) { boQua++; continue; }
                    double len;
                    try { len = Math.Abs(c.GetDistanceAtParameter(c.EndParam) - c.GetDistanceAtParameter(c.StartParam)); }
                    catch (System.Exception) { continue; }
                    string he; int dn; double doc;
                    if (!DocXData(c, out he, out dn, out doc)) dn = 0;
                    string key = c.Layer + "|" + dn.ToString(IC);
                    NhomOng g;
                    if (!nhom.TryGetValue(key, out g)) { g = new NhomOng { Layer = c.Layer, Dn = dn }; nhom[key] = g; }
                    g.SoDoan++;
                    g.Dai += len;
                }
                tr.Commit();
            }
            if (boQua > 0) Cad.Msg("Bỏ qua " + boQua + " đối tượng không thuộc layer ống CTN (gõ TatCa để lấy mọi layer).");
            if (nhom.Count == 0) { Cad.Msg("Không có ống cấp thoát nước nào để thống kê."); return; }

            var ds = nhom.Values
                .OrderBy(g => ThuTuHe(g.Layer))
                .ThenBy(g => g.Layer, StringComparer.OrdinalIgnoreCase)
                .ThenBy(g => g.Dn > 0 ? g.Dn : int.MaxValue)
                .ToList();
            var rows = new List<object[]>();
            int stt = 0, tongDoan = 0;
            double tongDai = 0;
            foreach (var g in ds)
            {
                var h = HeTheoLayer(g.Layer);
                double m = Math.Round(Settings.ToMeter(g.Dai), 2);
                rows.Add(new object[] { ++stt, h != null ? h.Ten : g.Layer, g.Dn > 0 ? "DN" + g.Dn.ToString(IC) : "", g.SoDoan, m });
                tongDoan += g.SoDoan;
                tongDai += m;
            }
            rows.Add(new object[] { "", "TỔNG", "", tongDoan, Math.Round(tongDai, 2) });
            Report.Show("THỐNG KÊ CHIỀU DÀI ỐNG CẤP THOÁT NƯỚC", new[] { "STT", "Hệ/Layer", "Đường kính", "Số đoạn", "Chiều dài (m)" }, rows, "ThongKeOngCTN");
        });

        [CommandMethod("XE_TKTBCTN", CommandFlags.Modal)]
        [MepMenu(Menus.CTN, 510, "ThongKe", "Thống kê thiết bị CTN",
            Help = "Chọn thiết bị (Enter = tất cả). Đếm block XE_CTN_* và mọi block nằm trên layer XE-CTN-*, nhóm theo tên dễ đọc "
                 + "(ống đứng tách theo tiền tố số hiệu và DN, VD Ống đứng ÔĐ-C DN100); xuất bảng AutoCAD hoặc Excel.")]
        public static void ThongKeThietBi() => Cad.Run("XE_TKTBCTN", () =>
        {
            var ids = Ask.SelectOrAll("Chọn thiết bị cần thống kê", Ask.TypeFilter("INSERT"));
            var dem = new Dictionary<string, int>(StringComparer.Ordinal);
            var khoaSx = new Dictionary<string, Tuple<int, string, int>>(StringComparer.Ordinal);
            int boQua = 0;
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var id in ids)
                {
                    var br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null) continue;
                    string name;
                    try { name = Blocks.EffectiveName(tr, br); } catch (System.Exception) { continue; }
                    bool la = name.StartsWith("XE_CTN_", StringComparison.OrdinalIgnoreCase)
                           || (br.Layer ?? "").StartsWith("XE-CTN-", StringComparison.OrdinalIgnoreCase);
                    if (!la) { boQua++; continue; }
                    int thuTu, dnSx; string nhomSx;
                    string ten = TenThietBi(tr, br, name, out thuTu, out nhomSx, out dnSx);
                    int n;
                    dem[ten] = (dem.TryGetValue(ten, out n) ? n : 0) + Blocks.SoLuong(br);
                    khoaSx[ten] = Tuple.Create(thuTu, nhomSx, dnSx);
                }
                tr.Commit();
            }
            if (boQua > 0) Cad.Msg("Bỏ qua " + boQua + " block không thuộc hệ CTN.");
            if (dem.Count == 0) { Cad.Msg("Không có thiết bị cấp thoát nước nào để thống kê."); return; }
            var rows = new List<object[]>();
            int stt = 0;
            foreach (var ten in dem.Keys
                         .OrderBy(t => khoaSx[t].Item1)
                         .ThenBy(t => khoaSx[t].Item2, StringComparer.CurrentCulture)
                         .ThenBy(t => khoaSx[t].Item3)
                         .ThenBy(t => t, StringComparer.CurrentCulture))
                rows.Add(new object[] { ++stt, ten, dem[ten] });
            Report.Show("THỐNG KÊ THIẾT BỊ CẤP THOÁT NƯỚC", new[] { "STT", "Thiết bị", "Số lượng" }, rows, "ThongKeTBCTN");
        });

        /// <summary>Tiền tố số hiệu ống đứng: bỏ số thứ tự ở cuối ("ÔĐ-C12" → "ÔĐ-C", "ÔĐ-T-01" → "ÔĐ-T").</summary>
        static string TienToSoHieu(string s)
        {
            s = Regex.Replace((s ?? "").Trim(), @"\d+$", "");
            return s.TrimEnd(' ', '-', '_', '.', '/');
        }

        /// <summary>Tên dễ đọc của thiết bị + khoá sắp xếp (thứ tự loại, nhóm - tiền tố ống đứng, DN).</summary>
        static string TenThietBi(Transaction tr, BlockReference br, string name, out int thuTu, out string nhom, out int dn)
        {
            dn = 0; nhom = "";
            if (string.Equals(name, BlkOngDung, StringComparison.OrdinalIgnoreCase))
            {
                thuTu = 0;
                string v;
                var at = Blocks.ReadAttributes(tr, br);
                if (at.TryGetValue("SOHIEU", out v)) nhom = TienToSoHieu(v);
                if (!(at.TryGetValue("DN", out v) && int.TryParse((v ?? "").Trim(), NumberStyles.Integer, IC, out dn) && dn > 0)) dn = 0;
                return "Ống đứng" + (nhom.Length > 0 ? " " + nhom : "") + (dn > 0 ? " DN" + dn.ToString(IC) : "");
            }
            for (int k = 0; k < DsKyHieu.Length; k++)
            {
                if (string.Equals(name, DsKyHieu[k][1], StringComparison.OrdinalIgnoreCase))
                {
                    thuTu = k + 1;
                    return DsKyHieu[k][2];
                }
            }
            thuTu = 100;
            return name;
        }
    }
}
