using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using XMEP.Core;
using XMEP.Core.HinhHoc;

namespace XMEP.Revit.Khung
{
    /// <summary>Một đoạn tường trong chỉ mục (toạ độ dự án đang mở, mm).</summary>
    public sealed class DoanTuong
    {
        /// <summary>Id tường (trong tài liệu chứa nó — dự án hoặc tệp link).</summary>
        public long Id;
        /// <summary>Id RevitLinkInstance chứa tường; 0 = tường của dự án đang mở.</summary>
        public long LinkId;
        public double ZDuoiMm, ZTrenMm, DayMm;

        public bool PhuZ(double zMm, double dungSai = 1) => zMm >= ZDuoiMm - dungSai && zMm <= ZTrenMm + dungSai;
    }

    /// <summary>
    /// Hình học mô hình dựng MỘT lần rồi dùng lại (thay việc XMep v1 tạo view 3D + bắn tia mỗi lần chạy: ~5 s + ~8,5 s).
    /// Tường của dự án + mọi link đã nạp → <see cref="LuoiDoan{T}"/> (mm). Tự đánh dấu cũ khi tường / link đổi (DocumentChanged).
    /// Như view 3D mặc định của v1 (bắn tia không thấy): BỎ tường đã phá dỡ và tường ở phương án thiết kế phụ — cả dự án lẫn link, có đếm.
    /// </summary>
    public static class HinhHocMoHinh
    {
        sealed class Muc
        {
            public Document Doc;
            public LuoiDoan<DoanTuong> Tuong;
            public int SoTuong;
            /// <summary>
            /// Id tường CỦA DỰ ÁN đã vào chỉ mục + Id RevitLinkInstance / RevitLinkType đã đọc. Chỉ xoá một trong các Id này mới làm chỉ mục cũ
            /// (phần tử đã xoá không đọc được loại nên phải so với tập Id).
            /// </summary>
            public HashSet<long> IdDaLap = new HashSet<long>();
            /// <summary>Số tường bị bỏ theo lý do — ghi lại vào đo giờ cả khi dùng lại chỉ mục.</summary>
            public DemBo Bo = new DemBo();
            public bool Cu;
        }

        /// <summary>Tường bị bỏ / đọc thiếu khi dựng chỉ mục, theo lý do (không bỏ im lặng — QUY_UOC).</summary>
        sealed class DemBo
        {
            public int PhaDo, PhuongAnPhu, KhongDuongDinhVi, KhongHopBao, KhongDay;

            public void Ghi(DoGio dg)
            {
                if (dg == null) return;
                if (PhaDo > 0) dg.Ghi("tường đã phá dỡ (bỏ)", PhaDo);
                if (PhuongAnPhu > 0) dg.Ghi("tường ở phương án thiết kế phụ (bỏ)", PhuongAnPhu);
                if (KhongDuongDinhVi > 0) dg.Ghi("tường không có đường định vị (bỏ)", KhongDuongDinhVi);
                if (KhongHopBao > 0) dg.Ghi("tường không có hộp bao (bỏ)", KhongHopBao);
                if (KhongDay > 0) dg.Ghi("tường không đọc được bề dày (tính 0)", KhongDay);
            }
        }

        static readonly List<Muc> _cache = new List<Muc>();
        static readonly object Khoa = new object();
        const double OLuoiMm = 2000;

        /// <summary>Chỉ mục tường (dự án + link đã nạp). Dựng lần đầu / khi đã cũ; ghi thời gian + số tường (+ số tường bỏ theo lý do) vào <paramref name="dg"/>.</summary>
        public static LuoiDoan<DoanTuong> Tuong(Document doc, DoGio dg)
        {
            lock (Khoa)
            {
                _cache.RemoveAll(m => !m.Doc.IsValidObject);
                var muc = _cache.FirstOrDefault(m => m.Doc.Equals(doc));
                if (muc != null && !muc.Cu)
                {
                    dg?.Ghi("tường (dùng lại chỉ mục)", muc.SoTuong);
                    muc.Bo.Ghi(dg);
                    return muc.Tuong;
                }
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var luoi = new LuoiDoan<DoanTuong>(OLuoiMm);
                var bo = new DemBo();
                var idDaLap = new HashSet<long>();
                int linkChuaNap = 0;
                int n = ThemTuong(doc, Transform.Identity, 0, luoi, bo, idDaLap);
                foreach (var li in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
                {
                    var ld = li.GetLinkDocument();
                    if (ld == null) { linkChuaNap++; continue; }
                    idDaLap.Add(Compat.Id(li.Id));
                    idDaLap.Add(Compat.Id(li.GetTypeId()));
                    // Id tường trong link thuộc tài liệu link (có thể trùng số với Id của dự án) → không đưa vào tập Id; xoá / nạp lại link
                    // bắt bằng Id RevitLinkInstance / RevitLinkType ở trên
                    n += ThemTuong(ld, li.GetTotalTransform(), Compat.Id(li.Id), luoi, bo, null);
                }
                if (muc == null) { muc = new Muc { Doc = doc }; _cache.Add(muc); }
                muc.Tuong = luoi; muc.SoTuong = n; muc.IdDaLap = idDaLap; muc.Bo = bo; muc.Cu = false;
                dg?.Ghi("dựng chỉ mục tường", n + " tường / " + sw.ElapsedMilliseconds + " ms");
                bo.Ghi(dg);
                if (linkChuaNap > 0) dg?.Ghi("link chưa nạp (bỏ qua)", linkChuaNap);
                return luoi;
            }
        }

        /// <param name="idDaLap">Tập Id tường đã vào chỉ mục (chỉ cho tường của dự án đang mở; null với tài liệu link).</param>
        static int ThemTuong(Document d, Transform tf, long linkId, LuoiDoan<DoanTuong> luoi, DemBo bo, HashSet<long> idDaLap)
        {
            int n = 0;
            foreach (var w in new FilteredElementCollector(d).OfClass(typeof(Wall)).Cast<Wall>())
            {
                // giống view 3D mặc định của v1 (bắn tia không thấy): tường đã PHÁ DỠ, tường ở phương án thiết kế PHỤ → bỏ, có đếm
                // (vd giá đỡ không được bắt vào tường đã đập; hinh_hoc.md:303, 409)
                if (w.DemolishedPhaseId != ElementId.InvalidElementId) { bo.PhaDo++; continue; }
                var phuongAn = w.DesignOption;
                if (phuongAn != null && !phuongAn.IsPrimary) { bo.PhuongAnPhu++; continue; }
                if (!(w.Location is LocationCurve lc) || lc.Curve == null) { bo.KhongDuongDinhVi++; continue; }
                var bb = w.get_BoundingBox(null);
                if (bb == null) { bo.KhongHopBao++; continue; }
                double day;
                try { day = w.Width; }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException) { day = 0; bo.KhongDay++; }   // vd một số tường kính
                var tt = new DoanTuong
                {
                    Id = Compat.Id(w.Id),
                    LinkId = linkId,
                    DayMm = DonVi.FtSangMm(day),
                    ZDuoiMm = DonVi.FtSangMm(tf.OfPoint(bb.Min).Z),
                    ZTrenMm = DonVi.FtSangMm(tf.OfPoint(bb.Max).Z),
                };
                if (tt.ZTrenMm < tt.ZDuoiMm) { var t = tt.ZTrenMm; tt.ZTrenMm = tt.ZDuoiMm; tt.ZDuoiMm = t; }
                // cung (tường cong) → chuỗi đoạn thẳng
                var diem = lc.Curve is Line ? new List<XYZ> { lc.Curve.GetEndPoint(0), lc.Curve.GetEndPoint(1) } : lc.Curve.Tessellate().ToList();
                for (int i = 1; i < diem.Count; i++)
                {
                    var a = tf.OfPoint(diem[i - 1]); var b = tf.OfPoint(diem[i]);
                    luoi.Them(new Doan2(new Diem2(DonVi.FtSangMm(a.X), DonVi.FtSangMm(a.Y)), new Diem2(DonVi.FtSangMm(b.X), DonVi.FtSangMm(b.Y))), tt, tt.DayMm / 2);
                }
                idDaLap?.Add(tt.Id);
                n++;
            }
            return n;
        }

        /// <summary>Buộc dựng lại chỉ mục lần hỏi sau (lệnh vừa tạo / sửa tường, hoặc bộ thử không có App theo dõi DocumentChanged).</summary>
        internal static void DanhDauCu(Document doc)
        {
            lock (Khoa) foreach (var m in _cache.Where(m => m.Doc.IsValidObject && m.Doc.Equals(doc))) m.Cu = true;
        }

        /// <summary>Gắn vào Application.DocumentChanged (trong App.OnStartup). Rẻ: chỉ làm việc khi dự án đó đã có chỉ mục.</summary>
        internal static void KhiDoiMoHinh(object sender, DocumentChangedEventArgs e)
        {
            Document doc;
            HashSet<long> daLap;
            lock (Khoa)
            {
                if (_cache.Count == 0) return;
                doc = e.GetDocument();
                var muc = _cache.FirstOrDefault(m => !m.Cu && m.Doc.IsValidObject && m.Doc.Equals(doc));
                if (muc == null) return;
                daLap = muc.IdDaLap;
            }
            // XOÁ: chỉ làm cũ khi Id bị xoá là tường / link ĐÃ LẬP CHỈ MỤC. Trước đây xoá BẤT KỲ phần tử nào (tag, dim, text, Undo một
            // thao tác tạo…) cũng dựng lại cả dự án + mọi link → chỉ mục "dựng một lần dùng lại" hiếm khi được dùng lại (rà soát 21/11).
            // THÊM / SỬA: giữ cách kiểm theo loại (rẻ) — gồm cả đổi phase phá dỡ / phương án của tường, và đổi phương án chính.
            bool cu = e.GetDeletedElementIds().Any(id => daLap.Contains(Compat.Id(id)))
                      || e.GetAddedElementIds().Concat(e.GetModifiedElementIds()).Any(id => LaTuongHoacLink(doc.GetElement(id)));
            if (!cu) return;
            lock (Khoa) foreach (var m in _cache.Where(m => m.Doc.IsValidObject && m.Doc.Equals(doc))) m.Cu = true;
        }

        /// <summary>Phần tử thêm / sửa làm đổi tập tường của chỉ mục: tường, link, phương án thiết kế (đổi phương án chính đổi tường được lấy).</summary>
        static bool LaTuongHoacLink(Element e)
            => e is Wall || e is RevitLinkInstance || e is RevitLinkType || e is DesignOption;
    }
}
