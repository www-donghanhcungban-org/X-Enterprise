using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    internal enum TrangThaiKhungQuet { DaChon, BamBang, KhungQuaNho }

    internal sealed class KhungQuetKL
    {
        const double Le = 0.00001;
        internal static Func<UIDocument, ISelectionFilter, (KhungQuetKL Khung, IList<Element> Chon, TrangThaiKhungQuet TrangThai)> ChonThu { get; set; }
        readonly ElementId _viewId;
        readonly XYZ _phai, _len;
        readonly bool _catQua;
        readonly double _trai, _phaiNhat, _duoi, _tren;

        internal KhungQuetKL(View view, XYZ a, XYZ b) : this(view, a, b, false) { }

        KhungQuetKL(View view, XYZ a, XYZ b, bool catQua)
        {
            _viewId = view.Id;
            _catQua = catQua;
            _phai = view.RightDirection;
            _len = view.UpDirection;
            double x1 = a.DotProduct(_phai), x2 = b.DotProduct(_phai);
            double y1 = a.DotProduct(_len), y2 = b.DotProduct(_len);
            _trai = Math.Min(x1, x2);
            _phaiNhat = Math.Max(x1, x2);
            _duoi = Math.Min(y1, y2);
            _tren = Math.Max(y1, y2);
        }

        static (KhungQuetKL Khung, IList<Element> Chon, TrangThaiKhungQuet TrangThai) Chon(
            UIDocument ui, ISelectionFilter loc, IntPtr bang)
        {
            var view = ui.ActiveView;
            if (view is View3D v && v.IsPerspective)
                throw new InvalidOperationException("Quét vùng trên mặt bằng, mặt cắt hoặc view 3D song song.");
            var uiView = ui.GetOpenUIViews().FirstOrDefault(x => x.ViewId.Equals(view.Id));
            if (uiView == null) throw new InvalidOperationException("Không tìm thấy khung nhìn Revit đang mở.");
            var manHinh = uiView.GetWindowRectangle();
            IList<Element> chon;
            (int X1, int Y1, int X2, int Y2) toaDo;
            using (var keo = new KeoKhungRevit(manHinh, bang))
            {
                try
                {
                    chon = ui.Selection.PickElementsByRectangle(loc,
                        "Kéo vùng cần bốc. Bấm vào bảng KL hoặc bấm Esc để kết thúc.");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) when (keo.BamBang)
                {
                    return (null, null, TrangThaiKhungQuet.BamBang);
                }

                if (keo.BamBang) return (null, null, TrangThaiKhungQuet.BamBang);
                if (!keo.LayKhung(out toaDo)) return (null, null, TrangThaiKhungQuet.KhungQuaNho);
            }

            var vung = TaoTuManHinh(view, uiView.GetWindowRectangle(), uiView.GetZoomCorners(), toaDo);
            return (vung, chon, TrangThaiKhungQuet.DaChon);
        }

        static KhungQuetKL TaoTuManHinh(View view, Rectangle manHinh, IList<XYZ> goc,
            (int X1, int Y1, int X2, int Y2) toaDo)
        {
            if (manHinh.Right <= manHinh.Left || manHinh.Bottom <= manHinh.Top || goc.Count != 2)
                throw new InvalidOperationException("Không đọc được tọa độ khung nhìn Revit.");
            var phai = view.RightDirection;
            var len = view.UpDirection;
            double trai = Math.Min(goc[0].DotProduct(phai), goc[1].DotProduct(phai));
            double rong = Math.Abs((goc[1] - goc[0]).DotProduct(phai));
            double tren = Math.Max(goc[0].DotProduct(len), goc[1].DotProduct(len));
            double cao = Math.Abs((goc[1] - goc[0]).DotProduct(len));

            XYZ Chieu(int x, int y)
            {
                double tx = (Math.Max(manHinh.Left, Math.Min(manHinh.Right, x)) - manHinh.Left) /
                    (double)(manHinh.Right - manHinh.Left);
                double ty = (Math.Max(manHinh.Top, Math.Min(manHinh.Bottom, y)) - manHinh.Top) /
                    (double)(manHinh.Bottom - manHinh.Top);
                return phai.Multiply(trai + tx * rong) + len.Multiply(tren - ty * cao);
            }

            return new KhungQuetKL(view, Chieu(toaDo.X1, toaDo.Y1), Chieu(toaDo.X2, toaDo.Y2), toaDo.X2 < toaDo.X1);
        }

        internal static List<Element> ChonThem(UIDocument ui, List<KhungQuetKL> khung,
            ISelectionFilter loc, IReadOnlyList<long> daQuet, IntPtr bang, out TrangThaiKhungQuet trangThai)
        {
            var (vung, daChon, ketQua) = ChonThu?.Invoke(ui, loc) ?? Chon(ui, loc, bang);
            trangThai = ketQua;
            if (trangThai != TrangThaiKhungQuet.DaChon) return null;
            if (vung.KhungQuaNho)
            {
                trangThai = TrangThaiKhungQuet.KhungQuaNho;
                return null;
            }
            // Một lần bốc theo vùng chỉ cộng dồn các khung của một view.
            if (khung.RemoveAll(k => !k._viewId.Equals(vung._viewId)) > 0) daQuet = null;
            var view = ui.Document.GetElement(vung._viewId) as View;
            var tang = PhamViTangKL.Tao(view);
            var cu = (daQuet ?? Array.Empty<long>()).Select(id => ui.Document.GetElement(Compat.Id(id)));
            vung.ThemVao(khung);
            return cu.Concat(daChon).Where(e => e != null && loc.AllowElement(e) && tang?.Chua(e) != false)
                .GroupBy(e => Compat.Id(e.Id)).OrderBy(g => g.Key).Select(g => g.First()).ToList();
        }

        bool KhungQuaNho => _phaiNhat - _trai <= Le || _tren - _duoi <= Le;

        internal void ThemVao(List<KhungQuetKL> khung)
        {
            if (KhungQuaNho)
                throw new InvalidOperationException("Khung quét quá nhỏ.");
            if (!khung.Any(k => k._viewId.Equals(_viewId) && k._catQua == _catQua && k._phai.IsAlmostEqualTo(_phai) &&
                k._len.IsAlmostEqualTo(_len) && Math.Abs(k._trai - _trai) <= Le &&
                Math.Abs(k._phaiNhat - _phaiNhat) <= Le && Math.Abs(k._duoi - _duoi) <= Le &&
                Math.Abs(k._tren - _tren) <= Le))
                khung.Add(this);
        }

        internal ElementId ViewId => _viewId;

        static readonly TemporaryViewMode[] CacCheDoTam = (TemporaryViewMode[])Enum.GetValues(typeof(TemporaryViewMode));

        internal static bool KhongCoCheDoXemTam(Document doc, IEnumerable<KhungQuetKL> khung)
        {
            foreach (var id in khung.Select(k => k._viewId).Distinct())
            {
                if (!(doc.GetElement(id) is View view)) return false;
                var mode = view.TemporaryViewModes;
                if (mode != null && CacCheDoTam.Any(x => mode.IsModeAvailable(x) && mode.IsModeActive(x))) return false;
            }
            return true;
        }

        internal static List<Element> Doc(Document doc, IEnumerable<KhungQuetKL> khung,
            IList<BuiltInCategory> loai, Func<Element, bool> loc = null, ICollection<ElementId> chiDoc = null,
            IReadOnlyDictionary<long, int> thuTuCu = null, Dictionary<long, int> thuTuMoi = null)
        {
            var ketQua = new Dictionary<long, Element>();
            if (chiDoc?.Count == 0) return new List<Element>();
            var luot = khung.Select((k, i) => (Khung: k, So: i + 1)).ToDictionary(x => x.Khung, x => x.So);
            foreach (var nhom in luot.Keys.GroupBy(k => k._viewId))
            {
                if (!(doc.GetElement(nhom.Key) is View view) || !Compat.DocDuocTrongView(doc, view))
                    throw new InvalidOperationException("Một view đã quét không còn khả dụng.");
                var khungView = nhom.ToArray();
                var tang = PhamViTangKL.Tao(view);
                var cacHuong = khungView.GroupBy(k => (k._phai.X, k._phai.Y, k._phai.Z, k._len.X, k._len.Y, k._len.Z))
                    .Select(g => g.ToArray()).ToArray();
                using (var collector = new FilteredElementCollector(doc, nhom.Key))
                {
                    collector.WhereElementIsNotElementType().WherePasses(new ElementMulticategoryFilter(loai));
                    if (chiDoc != null) collector.WherePasses(new ElementIdSetFilter(chiDoc));
                    bool matBang = view is ViewPlan;
                    // Xét hộp theo view cả khi phần tử không có hộp cấp mô hình.
                    foreach (var e in collector)
                    {
                        long id = Compat.Id(e.Id);
                        if ((thuTuMoi == null && ketQua.ContainsKey(id)) || loc?.Invoke(e) == false || e.IsHidden(view)) continue;
                        // Collector theo view quyết định phần tử nào đủ điều kiện hiển thị.
                        // Trên mặt bằng, chiếu kích thước mô hình để tránh dựng lại hình học cho từng phần tử.
                        var hop = (matBang ? e.get_BoundingBox(null) : null) ?? e.get_BoundingBox(view);
                        if (hop == null || tang?.Chua(e, hop) == false) continue;
                        if (thuTuMoi == null)
                        {
                            if (cacHuong.Any(cacKhung => ChuaTrongKhung(hop, cacKhung))) ketQua.Add(id, e);
                            continue;
                        }

                        int cu = thuTuCu != null && thuTuCu.TryGetValue(id, out int daGhi) ? daGhi : 0;
                        thuTuMoi.TryGetValue(id, out int tot);
                        if (tot > 0 && tot == cu) continue;
                        foreach (var huong in cacHuong)
                        {
                            foreach (var k in CacKhungChua(hop, huong))
                            {
                                int so = luot[k];
                                if (so == cu || tot == 0 || so < tot) tot = so;
                                if (tot == cu) break;
                            }
                            if (tot > 0 && tot == cu) break;
                        }
                        if (tot > 0)
                        {
                            ketQua[id] = e;
                            thuTuMoi[id] = tot;
                        }
                    }
                }
            }
            return ketQua.OrderBy(c => c.Key).Select(c => c.Value).ToList();
        }

        static bool ChuaTrongKhung(BoundingBoxXYZ hop, KhungQuetKL[] khung)
            => CacKhungChua(hop, khung).Any();

        static IEnumerable<KhungQuetKL> CacKhungChua(BoundingBoxXYZ hop, KhungQuetKL[] khung)
        {
            var bien = hop.Transform;
            var tam = bien.OfPoint((hop.Min + hop.Max).Multiply(0.5));
            var nua = (hop.Max - hop.Min).Multiply(0.5);
            var mau = khung[0];
            double NuaCo(XYZ truc) =>
                Math.Abs(bien.BasisX.DotProduct(truc)) * nua.X +
                Math.Abs(bien.BasisY.DotProduct(truc)) * nua.Y +
                Math.Abs(bien.BasisZ.DotProduct(truc)) * nua.Z;
            var x = tam.DotProduct(mau._phai);
            var y = tam.DotProduct(mau._len);
            var ngang = NuaCo(mau._phai);
            var cao = NuaCo(mau._len);
            return khung.Where(k => k.Chua(x - ngang, x + ngang, y - cao, y + cao));
        }

        bool Chua(double trai, double phai, double duoi, double tren)
            => _catQua
                ? trai <= _phaiNhat + Le && phai >= _trai - Le && duoi <= _tren + Le && tren >= _duoi - Le
                : trai >= _trai - Le && phai <= _phaiNhat + Le && duoi >= _duoi - Le && tren <= _tren + Le;

        internal static Dictionary<long, string> DauVet(IEnumerable<Element> phanTu)
        {
            var kq = new Dictionary<long, string>();
            foreach (var e in phanTu)
            {
                string diem(XYZ p) => FormattableString.Invariant(
                    $"{Math.Round(p.X * 304.8)}/{Math.Round(p.Y * 304.8)}/{Math.Round(p.Z * 304.8)}");
                string viTri = null;
                if ((e.Location as LocationCurve)?.Curve is Line line && line.IsBound)
                {
                    var haiDau = new[] { diem(line.GetEndPoint(0)), diem(line.GetEndPoint(1)) };
                    Array.Sort(haiDau, StringComparer.Ordinal);
                    viTri = string.Join(";", haiDau);
                }
                else if (e.get_BoundingBox(null) is BoundingBoxXYZ hop)
                {
                    viTri = diem(hop.Transform.OfPoint(hop.Min)) + ";" + diem(hop.Transform.OfPoint(hop.Max));
                }
                if (viTri != null) kq[Compat.Id(e.Id)] = Compat.Id(e.Category.Id) + "|" + viTri;
            }
            return kq;
        }

        internal static Dictionary<long, long> TimPhanTuThay(Document doc,
            IReadOnlyDictionary<long, string> cu, IReadOnlyDictionary<long, string> moi)
        {
            var kq = new Dictionary<long, long>();
            var nhomCu = cu.GroupBy(c => c.Value).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().Key);
            foreach (var nhom in moi.GroupBy(c => c.Value).Where(g => g.Count() == 1))
            {
                long idMoi = nhom.First().Key;
                if (!cu.ContainsKey(idMoi) && nhomCu.TryGetValue(nhom.Key, out long idCu) &&
                    doc.GetElement(Compat.Id(idCu)) == null)
                    kq.Add(idCu, idMoi);
            }
            return kq;
        }

        internal static string DoiId(string ds, IReadOnlyDictionary<long, long> thayThe)
        {
            var tach = ds.Split(',');
            var ids = new List<long>();
            foreach (var s in tach)
            {
                if (!long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long id)) return ds;
                ids.Add(thayThe.TryGetValue(id, out long idMoi) ? idMoi : id);
            }
            return string.Join(",", ids.OrderBy(id => id));
        }
    }
}
