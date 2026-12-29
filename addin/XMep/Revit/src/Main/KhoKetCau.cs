using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using XMEP.Core.HinhHoc;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// Mặt DƯỚI của kết cấu (sàn, mái, dầm) trong dự án + mọi file link đang nạp (cả link lồng) — để đo ty treo: "mặt dưới gần nhất PHÍA TRÊN điểm p".
    /// Thay View3D tạm + ReferenceIntersector của v1 (5–10 s mỗi lần chạy, QUY_UOC §3): đọc hình học MỘT lần (mặt hướng xuống → tam giác, đã đổi
    /// sang toạ độ dự án), chỉ mục lưới XY 1 m kẹp trong hộp vùng làm việc, mỗi lần hỏi vài µs. Mặt hướng LÊN cũng giữ để biết điểm ty nằm TRONG dầm / sàn.
    /// </summary>
    /// <remarks>
    /// Mọi đối tượng API (GeometryElement, Solid, Face, Mesh, collector…) Dispose ngay sau khi đọc. Đo 22/11: đọc kết cấu chỉ ~0,1–0,3 s; lệnh "có đọc"
    /// chậm hơn "không đọc" KHÔNG phải vì đọc link mà vì ty đo thật lẻ từng mm → mỗi giá một bộ số đo → Revit dựng hình riêng từng giá
    /// (xem BangGiaDo.TyLamTronMm + family gọn ở ThuFamilyGiaDo.LamGon).
    /// </remarks>
    internal sealed class KhoKetCau
    {
        const double O = 1.0 / 0.3048;   // ô lưới 1 m (feet)

        struct TamGiac
        {
            public XYZ A, B, C;
            public double MinX, MaxX, MinY, MaxY;
            /// <summary>Mặt của KẾT CẤU chịu lực (sàn đánh dấu Structural, dầm) — khác lớp hoàn thiện / sàn kiến trúc (anh 23/11: "bám theo kết cấu").</summary>
            public bool KetCau;
        }

        sealed class ChiMuc
        {
            public readonly List<TamGiac> Tg = new List<TamGiac>();
            public readonly Dictionary<long, List<int>> O = new Dictionary<long, List<int>>();
        }

        readonly ChiMuc _duoi = new ChiMuc();   // mặt hướng xuống (đáy sàn / dầm / mái)
        readonly ChiMuc _len = new ChiMuc();    // mặt hướng lên (dò điểm nằm trong kết cấu)
        int _ix0, _ix1, _iy0, _iy1;

        public int SoPhanTu { get; private set; }
        public int SoLink { get; private set; }
        /// <summary>Link (cả link lồng) có trong dự án nhưng chưa nạp — lệnh nói rõ "link chưa nạp" thay vì "không thấy sàn".</summary>
        public int SoLinkChuaNap { get; private set; }
        /// <summary>Phần tử chỉ có mesh (DirectShape từ IFC…): tam giác mesh vẫn được dùng như mặt dưới.</summary>
        public int SoMesh { get; private set; }
        /// <summary>Phần tử / link đọc không được (lý do ngắn) — lệnh ghi Cần kiểm chung, không im lặng.</summary>
        public List<string> CanhBao { get; } = new List<string>();
        public int SoTamGiac => _duoi.Tg.Count + _len.Tg.Count;
        /// <summary>Có mặt hướng lên của kết cấu chịu lực (sàn Structural / dầm) — dò khung ống đứng ưu tiên mặt này hơn lớp hoàn thiện.</summary>
        public bool CoMatKetCau { get; private set; }

        /// <summary>Phần tử đang đọc là kết cấu chịu lực (đặt trước khi đọc hình của nó).</summary>
        bool _dangKetCau;
        /// <summary>Thời gian thu dọn bộ nhớ sau khi đọc (ms) — để đo.</summary>
        public long MsDon { get; private set; }

        /// <summary>Gom rác .NET sau khi đọc — mặc định tắt (không cần); giữ cửa để bộ thử đo.</summary>
        internal static bool GomRacSauDoc { get; set; }

        /// <summary>Bộ thử (chẩn đoán): ghi từng phần tử đã đọc — Id, link, số tam giác mặt dưới / mặt lên thêm vào, lỗi. null = tắt.</summary>
        internal static Action<string> NhatKyThu { get; set; }

        static readonly BuiltInCategory[] LoaiSan = { BuiltInCategory.OST_Floors, BuiltInCategory.OST_Roofs };
        static readonly BuiltInCategory[] LoaiDam = { BuiltInCategory.OST_StructuralFraming };

        static long Khoa(int ix, int iy) => ((long)ix << 32) ^ (uint)iy;

        /// <summary>Chỉ đọc sàn / mái (khung ống đứng tì mặt sàn — không cần dầm: đọc dầm Fine cả chiều cao nhiều tầng là phần nặng nhất).</summary>
        bool _chiSan;

        /// <summary>Dựng kho cho vùng <paramref name="min"/>–<paramref name="max"/> (toạ độ dự án, feet). <paramref name="chiSan"/>: bỏ dầm.</summary>
        public static KhoKetCau Dung(Document doc, XYZ min, XYZ max, bool chiSan = false)
        {
            var kho = new KhoKetCau
            {
                _ix0 = (int)Math.Floor(min.X / O), _ix1 = (int)Math.Floor(max.X / O),
                _iy0 = (int)Math.Floor(min.Y / O), _iy1 = (int)Math.Floor(max.Y / O),
                _chiSan = chiSan,
            };
            kho.DocTaiLieu(doc, Transform.Identity, min, max, null);
            kho.DocLink(doc, Transform.Identity, min, max, 0);
            if (GomRacSauDoc)
            {
                var dh = System.Diagnostics.Stopwatch.StartNew();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                kho.MsDon = dh.ElapsedMilliseconds;
            }
            return kho;
        }

        void DocLink(Document d, Transform T, XYZ min, XYZ max, int cap)
        {
            using (var col = new FilteredElementCollector(d).OfClass(typeof(RevitLinkInstance)))
                foreach (var e in col)
                {
                    var li = (RevitLinkInstance)e;
                    // link lồng (Attachment) đọc qua link cha (đúng phép đổi toạ độ); ở dự án chỉ đọc link cấp 1
                    if (cap == 0 && (d.GetElement(li.GetTypeId()) as RevitLinkType)?.IsNestedLink == true) continue;
                    var ld = li.GetLinkDocument();
                    if (ld == null)
                    {
                        CanhBao.Add("Link \"" + li.Name + "\" chưa nạp — không đo ty theo link này");
                        SoLinkChuaNap++;
                        continue;
                    }
                    if (cap == 0) SoLink++;
                    var T2 = T.Multiply(li.GetTotalTransform());
                    DocTaiLieu(ld, T2, min, max, li.Name);
                    if (cap < 2) DocLink(ld, T2, min, max, cap + 1);
                }
        }

        void DocTaiLieu(Document d, Transform T, XYZ min, XYZ max, string tenLink)
        {
            // hộp vùng (toạ độ dự án) → hộp theo trục của tài liệu này (8 góc qua phép đổi ngược; link xoay vẫn đúng)
            var nguoc = T.Inverse;
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            foreach (var x in new[] { min.X, max.X })
                foreach (var y in new[] { min.Y, max.Y })
                    foreach (var z in new[] { min.Z, max.Z })
                    {
                        var q = nguoc.OfPoint(new XYZ(x, y, z));
                        x0 = Math.Min(x0, q.X); y0 = Math.Min(y0, q.Y); z0 = Math.Min(z0, q.Z);
                        x1 = Math.Max(x1, q.X); y1 = Math.Max(y1, q.Y); z1 = Math.Max(z1, q.Z);
                    }
            var vung = new Outline(new XYZ(x0, y0, z0), new XYZ(x1, y1, z1));
            // sàn / mái đọc Coarse (đáy như nhau, ít mặt); DẦM đọc Fine: Coarse chỉ ra nét que với dầm thép / gỗ (v1 CmdHanger.cs:516, soát 22/11)
            DocNhom(d, T, vung, LoaiSan, ViewDetailLevel.Coarse, tenLink);
            if (!_chiSan) DocNhom(d, T, vung, LoaiDam, ViewDetailLevel.Fine, tenLink);
        }

        void DocNhom(Document d, Transform T, Outline vung, BuiltInCategory[] loai, ViewDetailLevel muc, string tenLink)
        {
            var opt = new Options { DetailLevel = muc, ComputeReferences = false, IncludeNonVisibleObjects = false };
            using (var col = new FilteredElementCollector(d).WherePasses(new ElementMulticategoryFilter(loai.ToList()))
                       .WherePasses(new BoundingBoxIntersectsFilter(vung)).WhereElementIsNotElementType())
                foreach (var e in col.ToElements())   // lấy hết danh sách TRƯỚC rồi mới Dispose từng phần tử (soát thật 23/11)
                    using (e)
                    {
                        if (BoQua(e)) { NhatKyThu?.Invoke(e.Id + " " + tenLink + " bỏ (phá dỡ / phương án)"); continue; }
                        int d0 = _duoi.Tg.Count, l0 = _len.Tg.Count;
                        // mặt KẾT CẤU (ưu tiên khi tì khung ống đứng): chỉ SÀN có tham số Structural bật. Dầm KHÔNG tính: sàn kiến trúc (không
                        // Structural) nối hình với dầm thì Revit cắt dầm → mặt trên dầm nằm ở ĐÁY sàn; ưu tiên dầm thì khung chui vào trong bản sàn
                        _dangKetCau = e.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.AsInteger() == 1;
                        try
                        {
                            using (var g = e.get_Geometry(opt))
                            {
                                if (g == null) { NhatKyThu?.Invoke(e.Id + " " + tenLink + " không có hình"); continue; }
                                SoPhanTu++;
                                if (DocHinh(g, T)) SoMesh++;
                            }
                            if (NhatKyThu != null)
                            {
                                string tg = "";
                                for (int i = d0; i < _duoi.Tg.Count; i++)
                                {
                                    var t = _duoi.Tg[i];
                                    tg += " [x " + Math.Round(t.MinX * 304.8) + "…" + Math.Round(t.MaxX * 304.8) + ", y " + Math.Round(t.MinY * 304.8) + "…" + Math.Round(t.MaxY * 304.8)
                                          + ", z " + Math.Round(t.A.Z * 304.8) + "/" + Math.Round(t.B.Z * 304.8) + "/" + Math.Round(t.C.Z * 304.8) + "]";
                                }
                                NhatKyThu(e.Id + " " + tenLink + " " + e.Category?.Name + " · dưới +" + (_duoi.Tg.Count - d0) + " · lên +" + (_len.Tg.Count - l0) + tg);
                            }
                        }
                        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
                        {
                            // một phần tử đọc không được: ghi lại, không làm rơi cả link
                            if (CanhBao.Count < 20) CanhBao.Add((tenLink == null ? "" : tenLink + ": ") + e.Category?.Name + " " + e.Id + " — " + ex.Message);
                            NhatKyThu?.Invoke(e.Id + " " + tenLink + " LỖI " + ex.GetType().Name + ": " + ex.Message);
                        }
                    }
        }

        /// <summary>Phá dỡ (phase) hoặc thuộc phương án thiết kế phụ → không phải kết cấu đang có (soát 22/11). Dùng chung với KhoTuong.</summary>
        internal static bool BoQua(Element e)
        {
            var pd = e.get_Parameter(BuiltInParameter.PHASE_DEMOLISHED);
            if (pd != null && pd.StorageType == StorageType.ElementId && pd.AsElementId() != ElementId.InvalidElementId) return true;
            var dop = e.DesignOption;
            return dop != null && !dop.IsPrimary;
        }

        /// <returns>true nếu gặp mesh.</returns>
        bool DocHinh(GeometryElement g, Transform T)
        {
            bool coMesh = false;
            foreach (var o in g.ToList())
                using (o)
                {
                    if (o is Solid s) { if (s.Faces.Size > 0) DocKhoi(s, T); }
                    else if (o is GeometryInstance gi)
                    {
                        // dầm (family): hình đã theo vị trí instance trong tài liệu của nó → chỉ đổi thêm T
                        using (var g2 = gi.GetInstanceGeometry()) coMesh |= DocHinh(g2, T);
                    }
                    else if (o is Mesh me) { DocMesh(me, T); coMesh = true; }
                }
            return coMesh;
        }

        void DocKhoi(Solid s, Transform T)
        {
            using (var mat = s.Faces)
                foreach (var f in mat.Cast<Face>().ToList())   // Dispose mặt GIỮA vòng duyệt FaceArray làm nhảy cóc bỏ mặt (đáy dầm chia 2 mặt mất 1 → ty dài qua dầm, soát thật 23/11)
                    using (f)
                    {
                        if (f is PlanarFace pf)
                        {
                            double nz = T.OfVector(pf.FaceNormal).Z;
                            if (Math.Abs(nz) < 0.3) continue;   // mặt đứng
                            using (var m = f.Triangulate())
                            {
                                if (m == null) continue;
                                for (int i = 0; i < m.NumTriangles; i++)
                                {
                                    var t = m.get_Triangle(i);
                                    Them(nz < 0 ? _duoi : _len, T.OfPoint(t.get_Vertex(0)), T.OfPoint(t.get_Vertex(1)), T.OfPoint(t.get_Vertex(2)));
                                }
                            }
                        }
                        else
                        {
                            // mặt cong (mái cong, dầm cong): pháp tuyến THẬT tại trọng tâm từng tam giác (soát 22/11: trước đây bỏ cả mặt)
                            using (var m = f.Triangulate())
                            {
                                if (m == null) continue;
                                for (int i = 0; i < m.NumTriangles; i++)
                                {
                                    var t = m.get_Triangle(i);
                                    XYZ a = t.get_Vertex(0), b = t.get_Vertex(1), c = t.get_Vertex(2);
                                    var tam = (a + b + c) / 3;
                                    using (var r = f.Project(tam))
                                    {
                                        if (r == null) continue;
                                        double nz = T.OfVector(f.ComputeNormal(r.UVPoint)).Z;
                                        if (Math.Abs(nz) < 0.3) continue;
                                        Them(nz < 0 ? _duoi : _len, T.OfPoint(a), T.OfPoint(b), T.OfPoint(c));
                                    }
                                }
                            }
                        }
                    }
        }

        /// <summary>Mesh (DirectShape từ link IFC): chiều tam giác không tin được → tam giác không đứng đều làm "mặt dưới" (đủ cho hỏi mặt thấp nhất phía trên).</summary>
        void DocMesh(Mesh me, Transform T)
        {
            for (int i = 0; i < me.NumTriangles; i++)
                {
                    var t = me.get_Triangle(i);
                    XYZ a = T.OfPoint(t.get_Vertex(0)), b = T.OfPoint(t.get_Vertex(1)), c = T.OfPoint(t.get_Vertex(2));
                    var n = (b - a).CrossProduct(c - a);
                    double dl = n.GetLength();
                    if (dl < 1e-12 || Math.Abs(n.Z) / dl < 0.3) continue;
                    Them(_duoi, a, b, c);
                }
        }

        void Them(ChiMuc cm, XYZ a, XYZ b, XYZ c)
        {
            var tg = new TamGiac { A = a, B = b, C = c, KetCau = _dangKetCau };
            if (_dangKetCau && ReferenceEquals(cm, _len)) CoMatKetCau = true;
            tg.MinX = Math.Min(a.X, Math.Min(b.X, c.X)); tg.MaxX = Math.Max(a.X, Math.Max(b.X, c.X));
            tg.MinY = Math.Min(a.Y, Math.Min(b.Y, c.Y)); tg.MaxY = Math.Max(a.Y, Math.Max(b.Y, c.Y));
            if (tg.MaxX - tg.MinX < 1e-9 && tg.MaxY - tg.MinY < 1e-9) return;
            // kẹp trong hộp vùng: tam giác dài mảnh của sàn lớn không phủ hàng nghìn ô ngoài vùng hỏi (soát 22/11)
            int ix0 = Math.Max(_ix0, (int)Math.Floor(tg.MinX / O)), ix1 = Math.Min(_ix1, (int)Math.Floor(tg.MaxX / O));
            int iy0 = Math.Max(_iy0, (int)Math.Floor(tg.MinY / O)), iy1 = Math.Min(_iy1, (int)Math.Floor(tg.MaxY / O));
            if (ix0 > ix1 || iy0 > iy1) return;
            int so = cm.Tg.Count;
            cm.Tg.Add(tg);
            for (int ix = ix0; ix <= ix1; ix++)
                for (int iy = iy0; iy <= iy1; iy++)
                {
                    var k = Khoa(ix, iy);
                    if (!cm.O.TryGetValue(k, out var ds)) cm.O[k] = ds = new List<int>();
                    ds.Add(so);
                }
        }

        static double? Thap(ChiMuc cm, XYZ p, double toiDaFt)
        {
            if (!cm.O.TryGetValue(Khoa((int)Math.Floor(p.X / O), (int)Math.Floor(p.Y / O)), out var ds)) return null;
            double? tot = null;
            foreach (var i in ds)
            {
                var t = cm.Tg[i];
                if (p.X < t.MinX - 1e-9 || p.X > t.MaxX + 1e-9 || p.Y < t.MinY - 1e-9 || p.Y > t.MaxY + 1e-9) continue;
                // toạ độ trọng tâm (2D) → nội suy z
                double d = (t.B.Y - t.C.Y) * (t.A.X - t.C.X) + (t.C.X - t.B.X) * (t.A.Y - t.C.Y);
                if (Math.Abs(d) < 1e-12) continue;
                double l1 = ((t.B.Y - t.C.Y) * (p.X - t.C.X) + (t.C.X - t.B.X) * (p.Y - t.C.Y)) / d;
                double l2 = ((t.C.Y - t.A.Y) * (p.X - t.C.X) + (t.A.X - t.C.X) * (p.Y - t.C.Y)) / d;
                double l3 = 1 - l1 - l2;
                if (l1 < -1e-7 || l2 < -1e-7 || l3 < -1e-7) continue;
                double z = l1 * t.A.Z + l2 * t.B.Z + l3 * t.C.Z;
                if (z <= p.Z + 1e-4 || z > p.Z + toiDaFt) continue;
                if (tot == null || z < tot.Value) tot = z;
            }
            return tot;
        }

        /// <summary>
        /// Cao độ (feet) MỌI mặt trên kết cấu (mặt sàn / mái hướng lên) tại (<paramref name="x"/>, <paramref name="y"/>) trong [<paramref name="zMin"/>,
        /// <paramref name="zMax"/>], từ cao xuống thấp (trùng &lt; 1 mm gộp). Rỗng = không có sàn (lỗ sàn, thông tầng). Dùng cho khung ống đứng tì mặt
        /// sàn: dò dọc cả ống đứng ở 2 đầu thanh (ngoài lỗ xuyên sàn) — sàn THẬT, không phụ thuộc level (như v1 CmdRiser: khung tại sàn thật).
        /// </summary>
        public List<double> CacMatLen(double x, double y, double zMin, double zMax) => CacMatLen(x, y, zMin, zMax, false);

        /// <summary>
        /// Mặt hướng lên tại (<paramref name="x"/>, <paramref name="y"/>) trong [<paramref name="zMin"/>, <paramref name="zMax"/>], cao → thấp, ƯU TIÊN KẾT
        /// CẤU (anh 23/11: "level là cốt hoàn thiện, cốt thật âm xuống — tool bám theo kết cấu"): các mặt cách nhau ≤ <paramref name="gomFt"/> là một cụm
        /// (sàn kết cấu + lớp hoàn thiện / sàn kiến trúc vẽ chồng); cụm có mặt của kết cấu chịu lực (sàn Structural / dầm) thì bỏ mặt không phải kết
        /// cấu. Cụm không có mặt kết cấu (dự án không đánh dấu Structural) giữ nguyên như <see cref="CacMatLen(double, double, double, double)"/>.
        /// </summary>
        public List<double> CacMatLenKetCau(double x, double y, double zMin, double zMax, double gomFt)
        {
            var ds = new List<KeyValuePair<double, bool>>();
            if (!_len.O.TryGetValue(Khoa((int)Math.Floor(x / O), (int)Math.Floor(y / O)), out var idx)) return new List<double>();
            foreach (var i in idx)
            {
                var t = _len.Tg[i];
                if (!ZTai(t, x, y, out double z) || z < zMin - 1e-6 || z > zMax + 1e-6) continue;
                ds.Add(new KeyValuePair<double, bool>(z, t.KetCau));
            }
            ds.Sort((a, b) => b.Key.CompareTo(a.Key));
            var kq = new List<double>();
            int k = 0;
            while (k < ds.Count)
            {
                // cụm: từ mặt cao nhất còn lại xuống tới (đỉnh − gom)
                double dinh = ds[k].Key;
                int cuoi = k;
                while (cuoi + 1 < ds.Count && dinh - ds[cuoi + 1].Key <= gomFt + 1e-9) cuoi++;
                bool coKc = false;
                for (int j = k; j <= cuoi; j++) coKc |= ds[j].Value;
                for (int j = k; j <= cuoi; j++)
                    if ((!coKc || ds[j].Value) && (kq.Count == 0 || kq[kq.Count - 1] - ds[j].Key >= 1 / 304.8)) kq.Add(ds[j].Key);
                k = cuoi + 1;
            }
            return kq;
        }

        /// <summary>Cao độ mặt tam giác <paramref name="t"/> tại (x, y) (nội suy trọng tâm 2D); false = điểm ngoài tam giác / tam giác đứng.</summary>
        static bool ZTai(TamGiac t, double x, double y, out double z)
        {
            z = 0;
            if (x < t.MinX - 1e-9 || x > t.MaxX + 1e-9 || y < t.MinY - 1e-9 || y > t.MaxY + 1e-9) return false;
            double d = (t.B.Y - t.C.Y) * (t.A.X - t.C.X) + (t.C.X - t.B.X) * (t.A.Y - t.C.Y);
            if (Math.Abs(d) < 1e-12) return false;
            double l1 = ((t.B.Y - t.C.Y) * (x - t.C.X) + (t.C.X - t.B.X) * (y - t.C.Y)) / d;
            double l2 = ((t.C.Y - t.A.Y) * (x - t.C.X) + (t.A.X - t.C.X) * (y - t.C.Y)) / d;
            double l3 = 1 - l1 - l2;
            if (l1 < -1e-7 || l2 < -1e-7 || l3 < -1e-7) return false;
            z = l1 * t.A.Z + l2 * t.B.Z + l3 * t.C.Z;
            return true;
        }

        /// <summary>
        /// Như <see cref="CacMatLen(double, double, double, double)"/>; <paramref name="chiKetCau"/> = chỉ mặt của KẾT CẤU chịu lực (sàn Structural / dầm),
        /// bỏ lớp hoàn thiện / sàn kiến trúc (anh 23/11: level là cốt hoàn thiện, kết cấu thật thấp hơn — khung bám kết cấu).
        /// </summary>
        public List<double> CacMatLen(double x, double y, double zMin, double zMax, bool chiKetCau)
        {
            var kq = new List<double>();
            if (!_len.O.TryGetValue(Khoa((int)Math.Floor(x / O), (int)Math.Floor(y / O)), out var ds)) return kq;
            foreach (var i in ds)
            {
                var t = _len.Tg[i];
                if (chiKetCau && !t.KetCau) continue;
                if (x < t.MinX - 1e-9 || x > t.MaxX + 1e-9 || y < t.MinY - 1e-9 || y > t.MaxY + 1e-9) continue;
                double d = (t.B.Y - t.C.Y) * (t.A.X - t.C.X) + (t.C.X - t.B.X) * (t.A.Y - t.C.Y);
                if (Math.Abs(d) < 1e-12) continue;
                double l1 = ((t.B.Y - t.C.Y) * (x - t.C.X) + (t.C.X - t.B.X) * (y - t.C.Y)) / d;
                double l2 = ((t.C.Y - t.A.Y) * (x - t.C.X) + (t.A.X - t.C.X) * (y - t.C.Y)) / d;
                double l3 = 1 - l1 - l2;
                if (l1 < -1e-7 || l2 < -1e-7 || l3 < -1e-7) continue;
                double z = l1 * t.A.Z + l2 * t.B.Z + l3 * t.C.Z;
                if (z < zMin - 1e-6 || z > zMax + 1e-6) continue;
                kq.Add(z);
            }
            kq.Sort((a, b) => b.CompareTo(a));
            for (int i = kq.Count - 1; i > 0; i--)
                if (kq[i - 1] - kq[i] < 1 / 304.8) kq.RemoveAt(i);
            return kq;
        }

        /// <summary>
        /// Mặt dưới kết cấu THẤP NHẤT phía trên <paramref name="p"/> trong bán kính mặt bằng <paramref name="banKinhFt"/> (feet; null = không có) — dò ty SÁT
        /// MÉP dầm (soát thật 23/11: ty đặt đúng mép dầm 500x700, ngay tại p không có đáy dầm nên ty đo lên sàn — thực tế ty cọ cạnh dầm). Cao độ mỗi
        /// tam giác = MẶT PHẲNG của nó tại (p.X, p.Y) (Core <see cref="TamGiac3.ZGan"/>), không phải đỉnh thấp nhất: dưới mái dốc / dầm kèo xiên,
        /// đỉnh phía máng xối thấp hơn mặt tại ty → mọi giá báo nhầm "sát mép", che câu đúng "2 ty lệch" (soát 23/11 #8).
        /// </summary>
        public double? MatTrenGan(XYZ p, double banKinhFt, double toiDaFt)
        {
            double? tot = null;
            var daXet = new HashSet<int>();
            var p3 = D3(p);
            for (int ix = (int)Math.Floor((p.X - banKinhFt) / O); ix <= (int)Math.Floor((p.X + banKinhFt) / O); ix++)
                for (int iy = (int)Math.Floor((p.Y - banKinhFt) / O); iy <= (int)Math.Floor((p.Y + banKinhFt) / O); iy++)
                {
                    if (!_duoi.O.TryGetValue(Khoa(ix, iy), out var ds)) continue;
                    foreach (var i in ds)
                    {
                        if (!daXet.Add(i)) continue;
                        var t = _duoi.Tg[i];
                        if (p.X < t.MinX - banKinhFt || p.X > t.MaxX + banKinhFt || p.Y < t.MinY - banKinhFt || p.Y > t.MaxY + banKinhFt) continue;
                        var z = TamGiac3.ZGan(D3(t.A), D3(t.B), D3(t.C), p3, banKinhFt, toiDaFt, 1e-4);
                        if (z != null && (tot == null || z.Value < tot.Value)) tot = z;
                    }
                }
            return tot;
        }

        static Diem3 D3(XYZ v) => new Diem3(v.X, v.Y, v.Z);

        /// <summary>
        /// Cao độ (feet) mặt dưới kết cấu gần nhất PHÍA TRÊN <paramref name="p"/>, trong khoảng <paramref name="toiDaFt"/>; null = không thấy.
        /// <paramref name="trongKetCau"/> = p nằm TRONG dầm / sàn (gặp mặt trên của nó trước mặt dưới kế tiếp): ty xuyên kết cấu, ống chạm dầm.
        /// </summary>
        public double? MatTren(XYZ p, double toiDaFt, out bool trongKetCau)
        {
            var duoi = Thap(_duoi, p, toiDaFt);
            var len = Thap(_len, p, toiDaFt);
            trongKetCau = len != null && (duoi == null || len.Value < duoi.Value - 1e-4);
            return duoi;
        }
    }
}
