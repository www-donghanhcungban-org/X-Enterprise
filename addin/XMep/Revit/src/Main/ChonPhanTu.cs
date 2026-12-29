using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace XMEP.Revit.Khung
{
    /// <summary>Chọn + zoom phần tử từ cửa sổ kết quả: phải chạy trong ngữ cảnh API nên đi qua ExternalEvent.</summary>
    internal sealed class ChonPhanTu : IExternalEventHandler
    {
        static readonly ChonPhanTu Mot = new ChonPhanTu();
        static ExternalEvent _suKien;
        Document _doc;
        List<long> _ids;
        Action<string> _bao;
        /// <summary>Vùng màn hình (điểm ảnh, trái / trên / phải / dưới) cửa sổ gọi đang che — null = không xét.</summary>
        int[] _che;

        /// <summary>Gọi trong OnStartup (ExternalEvent phải tạo trong ngữ cảnh API).</summary>
        public static void TaoSuKien()
        {
            if (_suKien == null) _suKien = ExternalEvent.Create(Mot);
        }

        /// <summary>Đã tạo ExternalEvent (App.OnStartup chạy đúng) — bộ thử kiểm.</summary>
        internal static bool CoSuKien => _suKien != null;

        public static ExternalEventRequest? Yeu(Document doc, List<long> ids, Action<string> bao) => Yeu(doc, ids, bao, null);

        /// <param name="che">
        /// Vùng màn hình (điểm ảnh: trái, trên, phải, dưới) cửa sổ gọi đang che — zoom đặt phần tử vào phần ô nhìn KHÔNG bị che (anh 23/11 với cửa sổ
        /// Bốc KL: "bấm tích thì bị che hết"). null = zoom giữa ô nhìn như cũ.
        /// </param>
        public static ExternalEventRequest? Yeu(Document doc, List<long> ids, Action<string> bao, int[] che)
        {
            Mot._doc = doc; Mot._ids = ids; Mot._bao = bao; Mot._che = che;
            if (_suKien == null) { bao("Không chọn được: X-MEP chưa khởi động đầy đủ (xem loi.txt)."); return null; }
            var kq = _suKien.Raise();   // Pending = yêu cầu trước chưa chạy: lần chạy đó sẽ dùng danh sách mới nhất → coi như nhận
            if (kq == ExternalEventRequest.Denied || kq == ExternalEventRequest.TimedOut)
                bao("Revit chưa nhận yêu cầu (" + kq + ") — bấm lại khi Revit rảnh.");
            return kq;
        }

        public void Execute(UIApplication app) => _bao?.Invoke(ChonVaZoom(app.ActiveUIDocument, _doc, _ids, _che));

        /// <summary>Chọn + zoom ngay (đang trong ngữ cảnh API — bộ thử gọi thẳng). Trả câu báo cho thanh trạng thái.</summary>
        internal static string ChonVaZoom(UIDocument uidoc, Document doc, List<long> ids0, int[] che, XYZ dau = null, XYZ cuoi = null)
        {
            if (!Compat.CungTaiLieu(uidoc?.Document, doc))
                return "Dự án của kết quả này không còn là dự án đang mở — chuyển về đúng dự án rồi bấm lại.";
            var ids = ids0.Select(Compat.Id).Where(i => doc.GetElement(i) != null).ToList();
            if (ids.Count == 0) return "Các phần tử này không còn trong mô hình (đã xoá hoặc đã hoàn tác).";
            uidoc.Selection.SetElementIds(ids);
            string mat = ids.Count < ids0.Count ? " " + (ids0.Count - ids.Count) + " phần tử không còn trong mô hình." : "";
            var v = uidoc.ActiveView;
            var thay = HienTrongView(uidoc, ids);
            // KHÔNG dùng ShowElements: phần tử bị vùng cắt che vẫn lọt bộ lọc view (RevitAPI: collector theo view có thể trả phần tử
            // ngoài crop) → Revit bật "There is no open view... Continue?" / "No good view could be found" và đứng chờ.
            // Zoom thẳng ô nhìn đang mở theo hộp bao (UIView.ZoomAndCenterRectangle) không bao giờ bật hộp thoại.
            if (thay.Count == 0 || !HopBaoTrongKhung(doc, v, thay, out var min, out var max, out int ngoaiKhung))
                return "Đã chọn " + ids.Count + " phần tử nhưng không phần tử nào nằm trong khung nhìn của view đang mở"
                       + " — mở view có chúng (hoặc nới vùng cắt) rồi bấm lại." + mat;
            var uiv = uidoc.GetOpenUIViews().FirstOrDefault(u => u.ViewId == v.Id);
            if (uiv == null) return "Đã chọn " + ids.Count + " phần tử nhưng không tìm thấy ô nhìn của view đang mở để zoom." + mat;
            try
            {
                if (dau != null && cuoi != null)
                {
                    const double le = 1.2;
                    var box = new XYZ(le, le, le);
                    min = new XYZ(Math.Min(dau.X,cuoi.X), Math.Min(dau.Y,cuoi.Y), Math.Min(dau.Z,cuoi.Z)) - box;
                    max = new XYZ(Math.Max(dau.X,cuoi.X), Math.Max(dau.Y,cuoi.Y), Math.Max(dau.Z,cuoi.Z)) + box;
                }
                bool tranhChe = che != null && DoiChoKhongChe(uiv, v, ref min, ref max, che);
                uiv.ZoomAndCenterRectangle(min, max);
                int vao = thay.Count - ngoaiKhung;
                return "Đã chọn " + ids.Count + " phần tử, zoom tới " + vao + " phần tử trong khung nhìn"
                       + (tranhChe ? " (đặt ở phần màn không bị danh sách che)" : "")
                       + (ngoaiKhung > 0 ? " (" + ngoaiKhung + " phần tử nằm ngoài vùng cắt / section box)" : "")
                       + (thay.Count < ids.Count ? " (" + (ids.Count - thay.Count) + " phần tử không hiện trong view này)" : "")
                       + "." + mat;
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ArgumentException || ex is Autodesk.Revit.Exceptions.InvalidOperationException)
            {
                return "Đã chọn " + ids.Count + " phần tử nhưng không zoom được trong view này (" + ex.Message + ")." + mat;
            }
        }

        /// <summary>
        /// Hộp bao (toạ độ mô hình, có lề) của các phần tử nằm trong khung nhìn: bỏ phần tử ra ngoài vùng cắt (crop) của view,
        /// hoặc ngoài section box của view 3D — so bằng hộp bao (gần đúng với vùng cắt không chữ nhật). False = không còn phần tử nào.
        /// </summary>
        static bool HopBaoTrongKhung(Document doc, View v, IList<ElementId> thay, out XYZ min, out XYZ max, out int ngoaiKhung)
        {
            min = max = null;
            ngoaiKhung = 0;
            BoundingBoxXYZ khung = null;
            bool caZ = false;
            if (v is View3D v3) { if (v3.IsSectionBoxActive) { khung = v3.GetSectionBox(); caZ = true; } }
            else if (v.CropBoxActive) khung = v.CropBox;   // mặt bằng / mặt cắt: so trên mặt phẳng view (X, Y của hộp cắt)
            var nguoc = khung?.Transform.Inverse;
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            foreach (var id in thay)
            {
                var e = doc.GetElement(id);
                var b = e?.get_BoundingBox(v) ?? e?.get_BoundingBox(null);
                if (b == null) { ngoaiKhung++; continue; }
                var goc = GocHop(b);
                if (khung != null && !CatKhung(goc, khung, nguoc, caZ)) { ngoaiKhung++; continue; }
                foreach (var p in goc)
                {
                    x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z);
                    x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z);
                }
            }
            if (x0 > x1) return false;
            // lề 10 % (tối thiểu ~1 m) để phần tử không dính mép màn hình
            double le = Math.Max(3.28, 0.1 * Math.Max(x1 - x0, Math.Max(y1 - y0, z1 - z0)));
            min = new XYZ(x0 - le, y0 - le, z0 - le);
            max = new XYZ(x1 + le, y1 + le, z1 + le);
            return true;
        }

        /// <summary>
        /// Đổi hộp zoom (toạ độ mô hình) để hộp bao phần tử (<paramref name="min"/> – <paramref name="max"/>, đã có lề) nằm GIỮA dải ô nhìn KHÔNG bị
        /// cửa sổ che (trên / dưới / trái / phải — dải lớn nhất). Ô nhìn không bị che, hoặc dải còn lại quá nhỏ (&lt; 12 % ô nhìn) → giữ nguyên (false).
        /// Hộp zoom cùng tỉ lệ ô nhìn, tâm lệch đúng bằng độ lệch tâm dải so với tâm ô nhìn (đổi điểm ảnh → mô hình theo hướng Phải / Lên của view).
        /// </summary>
        internal static bool DoiChoKhongChe(UIView uiv, View v, ref XYZ min, ref XYZ max, int[] che)
        {
            if (che == null || che.Length != 4) return false;
            Rectangle r;
            try { r = uiv.GetWindowRectangle(); }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { return false; }
            int vw = r.Right - r.Left, vh = r.Bottom - r.Top;
            if (vw < 50 || vh < 50) return false;
            int cl = Math.Max(r.Left, che[0]), ct = Math.Max(r.Top, che[1]), cr = Math.Min(r.Right, che[2]), cb = Math.Min(r.Bottom, che[3]);
            if (cr <= cl || cb <= ct) return false;   // cửa sổ không che ô nhìn
            var dai = new[]
            {
                new[] { r.Left, r.Top, r.Right, ct },       // trên
                new[] { r.Left, cb, r.Right, r.Bottom },    // dưới
                new[] { r.Left, r.Top, cl, r.Bottom },      // trái
                new[] { cr, r.Top, r.Right, r.Bottom },     // phải
            };
            var tot = dai.OrderByDescending(d => (double)Math.Max(0, d[2] - d[0]) * Math.Max(0, d[3] - d[1])).First();
            double rw = tot[2] - tot[0], rh = tot[3] - tot[1];
            if (rw <= 0 || rh <= 0 || rw * rh < 0.12 * vw * vh) return false;
            XYZ phai = v.RightDirection, len = v.UpDirection, huong = v.ViewDirection;
            double u0 = double.MaxValue, u1 = double.MinValue, w0 = double.MaxValue, w1 = double.MinValue;
            foreach (var x in new[] { min.X, max.X })
                foreach (var y in new[] { min.Y, max.Y })
                    foreach (var z in new[] { min.Z, max.Z })
                    {
                        var p = new XYZ(x, y, z);
                        double a = p.DotProduct(phai), b = p.DotProduct(len);
                        u0 = Math.Min(u0, a); u1 = Math.Max(u1, a); w0 = Math.Min(w0, b); w1 = Math.Max(w1, b);
                    }
            double ew = u1 - u0, eh = w1 - w0;
            if (ew < 1e-6 || eh < 1e-6) return false;
            double k = Math.Min(rw / ew, rh / eh);                   // điểm ảnh / đơn vị mô hình: hộp phần tử vừa khít dải
            double zw = vw / k, zh = vh / k;
            double dx = (tot[0] + tot[2]) / 2.0 - (r.Left + r.Right) / 2.0, dy = (tot[1] + tot[3]) / 2.0 - (r.Top + r.Bottom) / 2.0;
            double cu = (u0 + u1) / 2 - dx / k, cw = (w0 + w1) / 2 + dy / k;   // y màn hình hướng xuống = ngược hướng Lên
            double sd = ((min + max) / 2).DotProduct(huong);
            var tam = phai * cu + len * cw + huong * sd;             // (Phải, Lên, Hướng nhìn) trực chuẩn
            min = tam - phai * (zw / 2) - len * (zh / 2);
            max = tam + phai * (zw / 2) + len * (zh / 2);
            return true;
        }

        static List<XYZ> GocHop(BoundingBoxXYZ b)
        {
            var t = b.Transform ?? Transform.Identity;
            var ds = new List<XYZ>(8);
            foreach (var x in new[] { b.Min.X, b.Max.X })
                foreach (var y in new[] { b.Min.Y, b.Max.Y })
                    foreach (var z in new[] { b.Min.Z, b.Max.Z })
                        ds.Add(t.OfPoint(new XYZ(x, y, z)));
            return ds;
        }

        /// <summary>Hộp bao phần tử (8 góc, toạ độ mô hình) có chạm hộp cắt không — so trong hệ toạ độ của hộp cắt.</summary>
        static bool CatKhung(List<XYZ> goc, BoundingBoxXYZ khung, Transform nguoc, bool caZ)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            foreach (var p in goc)
            {
                var q = nguoc.OfPoint(p);
                x0 = Math.Min(x0, q.X); y0 = Math.Min(y0, q.Y); z0 = Math.Min(z0, q.Z);
                x1 = Math.Max(x1, q.X); y1 = Math.Max(y1, q.Y); z1 = Math.Max(z1, q.Z);
            }
            const double sai = 1e-6;
            bool xy = x1 >= khung.Min.X - sai && x0 <= khung.Max.X + sai && y1 >= khung.Min.Y - sai && y0 <= khung.Max.Y + sai;
            return xy && (!caZ || (z1 >= khung.Min.Z - sai && z0 <= khung.Max.Z + sai));
        }

        /// <summary>Phần tử hiện trong view đang mở theo bộ lọc của Revit (bỏ phần tử ẩn / không thuộc view); vùng cắt xét riêng ở <see cref="HopBaoTrongKhung"/>.</summary>
        static List<ElementId> HienTrongView(UIDocument uidoc, ICollection<ElementId> ids)
        {
            var v = uidoc.ActiveView;
            if (!Compat.DocDuocTrongView(uidoc.Document, v)) return new List<ElementId>();
            try
            {
                return new FilteredElementCollector(uidoc.Document, v.Id).WherePasses(new ElementIdSetFilter(ids)).ToElementIds().ToList();
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException) { return new List<ElementId>(); }   // view không chứa phần tử mô hình
        }

        public string GetName() => "X-MEP – chọn phần tử từ bảng kết quả";
    }
}
