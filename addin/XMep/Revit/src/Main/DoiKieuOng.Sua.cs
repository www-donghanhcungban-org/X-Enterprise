using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using XMEP.Core.KetQua;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    /// <summary>
    /// SỬA TỪ BẢNG KẾT QUẢ + CHẨN ĐOÁN cho lệnh Đổi kiểu ống gió (anh 21/11: "Chọn → tool đưa tới vị trí → nút thành Sửa, tôi bấm thì tool tự sửa").
    /// Nút "Sửa" chỉ cho lỗi tool sửa ĐƯỢC THẬT (đo trên TẦNG 6 file thử 21/11):
    ///  - tap đang giữ nguyên → đổi type từng tap, kiểm còn dính ống (34/38);
    ///  - Duct Type thiếu luật cho loại phụ kiện (vd không có tê) → thêm family đúng kiểu vào cuối Routing Preferences rồi đổi.
    /// Côn / cút / mặt bích làm tap rời ống, phụ kiện rời kết nối: dời tap / kéo ống tự động sửa được 0/12 (nguyên nhân là côn lệch tâm khác family cũ,
    /// ống còn quá ngắn, nhánh bị kéo theo — cần người dựng hình quyết định) → KHÔNG có nút Sửa; cuối lệnh tự THỬ LẠI riêng từng cái (được thì xong),
    /// không được thì đổi NHÁP để đo và ghi lý do NGẮN, không Id (anh 21/11: "chỉ ghi vài chữ đúng trọng tâm lỗi").
    /// </summary>
    public sealed partial class DoiKieuOng
    {
        /// <summary>Tap đang giữ nguyên → đổi type từng tap theo bảng, kiểm tap còn dính ống.</summary>
        internal const string SUA_TAP = "DoiKieuOng.DoiTap";
        /// <summary>Duct Type kiểu đúng thiếu luật cho loại phụ kiện (vd không có tê) → thêm family đúng kiểu vào Routing Preferences rồi đổi.</summary>
        internal const string SUA_THEM_LUAT = "DoiKieuOng.ThemLuat";

        /// <summary>Phụ kiện đổi type làm rời kết nối (lượt chính) — cuối lệnh thử lại riêng + chẩn đoán thay câu này.</summary>
        internal const string ROI_KET_NOI = "Đổi type làm rời kết nối";
        /// <summary>Tiêu đề dòng Xong: phụ kiện thử lại riêng cuối lệnh thì Revit chịu.</summary>
        internal const string XONG_THU_LAI = "Đổi được khi thử lại riêng";
        const double MmFt = 1 / 304.8;   // 1 mm theo feet
        const int ChanDoanToiDa = 60;    // quá số này thì giữ lý do chung (mỗi cái tốn 2–3 giao dịch thử)

        /// <summary>Gắn mã sửa (cuối lệnh, mọi đường ra) — dòng có mã + cách sửa đăng ký thì bảng kết quả hiện nút "Sửa". Tap gắn lúc ghi dòng.</summary>
        static void GanMaSua(BaoCao bc, Document doc)
        {
            foreach (var d in bc.Dongs.ToList())
            {
                if (d.Muc == Muc.Xong || d.MaSua != null || d.Ids.Count == 0) continue;
                if (!PhuKienTheoKieu.LaThieuLuat(d.LyDo)) continue;
                // chỉ phụ kiện; phần tử Revit đã thay mất giữa lệnh không chặn nút — lúc sửa báo riêng
                var cac = d.Ids.Select(i => doc.GetElement(Compat.Id(i))).ToList();
                if (cac.Any(e => e is FamilyInstance) && !cac.Any(e => e != null && !(e is FamilyInstance))) bc.DatMaSua(d, SUA_THEM_LUAT);
            }
        }

        /// <summary>Cuối lệnh: cùng lý do → một dòng, tiêu đề là phần tử gì (không Id). Cảnh báo Revit (chỉ đúng khi giữ thay đổi) để riêng.</summary>
        static void GopGon(BaoCao bc, Document doc)
            => bc.GopDong(d => d.Muc != Muc.Xong && !d.ChiKhiGiuThayDoi, ids => TieuDe(doc, ids));

        /// <summary>Tiêu đề dòng theo phần tử (anh 21/11, không Id): 1 → "Côn" / "Ống 400x250"; nhiều → "3 côn, 2 cút".</summary>
        internal static string TieuDe(Document doc, IReadOnlyList<long> ids)
        {
            if (ids == null || ids.Count == 0) return null;
            if (ids.Count == 1) return MoTaMot(doc.GetElement(Compat.Id(ids[0])));
            var dem = ids.Select(i => LoaiGon(doc.GetElement(Compat.Id(i)))).GroupBy(t => t).OrderByDescending(g => g.Count()).ToList();
            var s = string.Join(", ", dem.Take(3).Select(g => g.Count() + " " + g.Key));
            return dem.Count > 3 ? s + ", …" : s;
        }

        /// <summary>Tên MỘT phần tử, không Id: "Côn", "Tap", "Ống 400x250", "Ống tròn".</summary>
        static string MoTaMot(Element e)
        {
            var l = LoaiGon(e);
            if (l == "ống") l += " " + KichThuoc(e);
            return VietHoa(l);
        }

        static string LoaiGon(Element e)
        {
            if (e == null) return "phần tử";
            if (e is Duct)
            {
                var h = Hinh(e, e.Document);
                return h == ConnectorProfileType.Round ? "ống tròn" : h == ConnectorProfileType.Oval ? "ống oval" : "ống";
            }
            if (e is FamilyInstance fi && PhuKienTheoKieu.Loai(fi) is PartType pt) return PhuKienTheoKieu.TenLoai(pt);
            return e.Category?.Name ?? "phần tử";
        }

        static string VietHoa(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0]) + s.Substring(1);

        /// <summary>Gọi trong App.OnStartup: đăng ký các cách sửa cho bảng kết quả.</summary>
        internal static void DangKySua()
        {
            SuaTuKetQua.DangKy(new CachSua
            {
                Ma = SUA_TAP, TenViec = "Sửa: đổi type tap theo bảng", Lam = SuaTap, TieuDe = DoiKieuOng.TieuDe,
                MoTa = "Đổi type từng tap theo bảng, kiểm tap còn dính ống (rời thì giữ nguyên). Một bước Undo.",
            });
            SuaTuKetQua.DangKy(new CachSua
            {
                Ma = SUA_THEM_LUAT, TenViec = "Sửa: thêm luật Routing Preferences + đổi phụ kiện", Lam = SuaThemLuat, TieuDe = DoiKieuOng.TieuDe,
                MoTa = "Thêm family đúng kiểu vào cuối Routing Preferences của Duct Type rồi đổi phụ kiện. Ctrl+Z hoàn tác được.",
            });
        }

        // ================= dùng chung =================

        sealed class BangDuAn
        {
            public BangKieuOng Bang;
            public readonly Dictionary<string, DuctType> Type = new Dictionary<string, DuctType>(StringComparer.Ordinal);
            public Dictionary<string, FamilySymbol> PhuKien;
        }

        /// <summary>Bảng kiểu nối CỦA DỰ ÁN dùng được thì trả về; không thì ghi Không làm được cho mọi phần tử, trả null.</summary>
        static BangDuAn DocBangDeSua(NguCanh nc, IList<ElementId> ids)
        {
            var doc = nc.Doc;
            var nguon = NguonBangKieuOng.Doc(doc);
            var chan = nguon.Bang?.LoiChan() ?? new List<string>();
            if (nguon.Hong != null || !nguon.LaDuAn || chan.Count > 0)
            {
                nc.BaoCao.KhongLam(ids.Count + " phần tử", "Bảng kiểu nối " + (nguon.Hong != null ? "hỏng" : !nguon.LaDuAn ? "chưa lưu cho dự án" : "có lỗi chặn")
                                   + " — chạy lại lệnh", ids.Select(i => Compat.Id(i)));
                return null;
            }
            var b = new BangDuAn { Bang = nguon.Bang, PhuKien = PhuKienTheoKieu.TheoTen(doc) };
            foreach (var t in new FilteredElementCollector(doc).OfClass(typeof(DuctType)).Cast<DuctType>().Where(t => t.Shape == ConnectorProfileType.Rectangular))
                if (!b.Type.ContainsKey(t.Name)) b.Type[t.Name] = t;
            return b;
        }

        /// <summary>Dòng bảng + Duct Type cho phụ kiện theo cạnh lớn của chính nó; null + lý do nếu không xác định.</summary>
        static DongKieuOng DongCho(BangDuAn b, FamilyInstance fi, out PartType loai, out DuctType dt, out string lyDo)
        {
            loai = PartType.Undefined;
            dt = null;
            lyDo = null;
            var l = PhuKienTheoKieu.Loai(fi);
            if (l == null) { lyDo = "Không rõ loại phụ kiện"; return null; }
            loai = l.Value;
            var canh = PhuKienTheoKieu.CanhLonMm(fi, out lyDo);
            if (canh == null) return null;
            var dong = b.Bang.DongCho(canh.Value);
            if (dong == null) { lyDo = "Cạnh lớn " + Math.Round(canh.Value) + " mm ngoài bảng kiểu nối"; return null; }
            b.Type.TryGetValue(dong.DuctType ?? "", out dt);
            return dong;
        }

        /// <summary>Type đích cho từng phụ kiện; phần tử đã đúng → dòng Xong, không xác định được → Không làm được (có lý do).</summary>
        static Dictionary<ElementId, ElementId> DichPhuKien(NguCanh nc, BangDuAn b, IList<ElementId> ids, bool choTap)
        {
            var doc = nc.Doc;
            var dich = new Dictionary<ElementId, ElementId>();
            var daDung = new List<long>();
            foreach (var id in ids)
            {
                var fi = doc.GetElement(id) as FamilyInstance;
                if (fi == null) { nc.BaoCao.KhongLam("Phần tử", MAT_KHOI_MO_HINH, new[] { Compat.Id(id) }); continue; }
                var dong = DongCho(b, fi, out var loai, out var dt, out var lyDo);
                ElementId t = dong == null ? null : PhuKienTheoKieu.TypeDung(doc, fi, loai, dong, dt, b.PhuKien, out lyDo, choTap);
                if (t == null) { nc.BaoCao.KhongLam(MoTaMot(fi), lyDo ?? "Không rõ type đúng", new[] { Compat.Id(id) }); continue; }
                if (fi.GetTypeId().Equals(t)) { daDung.Add(Compat.Id(id)); continue; }
                dich[id] = t;
            }
            if (daDung.Count > 0) nc.BaoCao.Xong("Đã đúng kiểu — không cần đổi (" + daDung.Count + ")", daDung);
            return dich;
        }

        static string TenSau(FamilyInstance fi)
            => PhuKienTheoKieu.TenLoai(PhuKienTheoKieu.Loai(fi) ?? PartType.Undefined) + " → " + fi.Symbol.FamilyName + " : " + fi.Symbol.Name;

        static void GanBatLoi(Transaction t, IFailuresPreprocessor bat)
        {
            var opt = t.GetFailureHandlingOptions();
            opt.SetFailuresPreprocessor(bat);
            opt.SetClearAfterRollback(true);
            t.SetFailureHandlingOptions(opt);
        }

        static void GhiCanhBaoSua(NguCanh nc, BatLoiRevit bat)
        {
            foreach (var g in bat.CanhBao.GroupBy(c => CauRevit.Ngan(c.NoiDung)))
                nc.BaoCao.CanKiem("Revit cảnh báo", g.Key, null, g.SelectMany(c => c.Ids).Distinct(), chiKhiGiuThayDoi: true);
        }

        /// <summary>Đổi type riêng một phụ kiện + kiểm còn đủ chỗ nối + lưu (Revit báo tap rời = lỗi → hoàn tác). true = đã lưu.</summary>
        static bool ThuDoiThang(Document doc, FamilyInstance fi, ElementId typeDich, int noiTruoc, BatLoiRevit bat)
        {
            var ports=ConPorts(fi);var links=DoiTac(fi); var id=fi.Id;
            using(var verify=new TransactionGroup(doc,"X-MEP kiểm tra kết nối"))
            {
                if(verify.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Không mở được nhóm kiểm tra.");
                using(var t=new Transaction(doc,"X-MEP đổi phụ kiện"))
                {
                    t.Start();GanBatLoi(t,bat);fi.ChangeTypeId(typeDich);doc.Regenerate();
                    if(!fi.IsValidObject || PhuKienTheoKieu.SoNoiTatCa(fi)<noiTruoc){t.RollBack();verify.RollBack();return false;}
                    if(t.Commit()!=TransactionStatus.Committed){verify.RollBack();return false;}
                }
                var after=doc.GetElement(id);
                if(!CungDau(ports,after)||links==null || after==null || after.GetTypeId()!=typeDich || DoiTac(after)!=links){verify.RollBack();return false;}
                return verify.Assimilate()==TransactionStatus.Committed;
            }
        }
        static double CoOng(Duct o, BuiltInParameter p)
        {
            var pr = o.get_Parameter(p);
            return pr != null && pr.HasValue ? pr.AsDouble() : 0;
        }

        static string TenPhanTu(Element e)
            => e == null ? "phần tử" : e is Duct ? "ống" : e is FamilyInstance fi ? PhuKienTheoKieu.TenLoai(PhuKienTheoKieu.Loai(fi) ?? PartType.Undefined) : e.Category?.Name ?? "phần tử";

        /// <summary>Trục của phần tử bên cạnh (ống → trục ống; phụ kiện thẳng 2 đầu → trục 2 đầu) để tách lệch dọc / lệch ngang; null = phụ kiện nhiều nhánh.</summary>
        static XYZ TrucDoc(Element e, XYZ dauNay)
        {
            if (e is Duct o && o.Location is LocationCurve lc && lc.Curve is Line ln) return ln.Direction.Normalize();
            if (!(e is FamilyInstance p) || p.MEPModel?.ConnectorManager == null) return null;
            var dau = new List<Connector>();
            foreach (Connector k in p.MEPModel.ConnectorManager.Connectors) if (k.ConnectorType == ConnectorType.End) dau.Add(k);
            if (dau.Count != 2) return null;
            var nay = dau.OrderBy(k => k.Origin.DistanceTo(dauNay)).First();
            var kia = dau.First(k => !ReferenceEquals(k, nay));
            var v = kia.Origin - nay.Origin;
            return v.GetLength() > 1 * MmFt ? v.Normalize() : nay.CoordinateSystem.BasisZ;
        }

        /// <summary>Nửa bề rộng cổ lấy gió DỌC trục ống chính (feet) — theo hướng đầu nối nhánh.</summary>
        static double NuaRongTapDoc(FamilyInstance tap, XYZ u)
        {
            double m = 0;
            var cm = tap.MEPModel?.ConnectorManager;
            if (cm == null) return 100 * MmFt;
            foreach (Connector k in cm.Connectors)
            {
                if (k.ConnectorType != ConnectorType.End) continue;
                try
                {
                    if (k.Shape == ConnectorProfileType.Round) m = Math.Max(m, k.Radius);
                    else
                    {
                        var cs = k.CoordinateSystem;
                        m = Math.Max(m, Math.Abs(cs.BasisX.DotProduct(u)) * k.Width / 2 + Math.Abs(cs.BasisY.DotProduct(u)) * k.Height / 2);
                    }
                }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException) { }
            }
            return m > 0 ? m : 100 * MmFt;
        }

        // ================= cuối lệnh: thử lại riêng + chẩn đoán =================

        /// <summary>Lý do chung của lượt chính (Revit báo tap rời / phụ kiện rời kết nối) — cuối lệnh thử lại + chẩn đoán thay bằng lý do cụ thể.</summary>
        internal static bool LaLyDoChung(string lyDo)
            => lyDo == ROI_KET_NOI
               || (lyDo != null && lyDo.StartsWith(CauRevit.Dau, StringComparison.Ordinal) && lyDo.IndexOf(CauRevit.TapRoi, StringComparison.Ordinal) >= 0);

        /// <summary>
        /// Phụ kiện Revit không cho đổi trong lượt chính (tap rời ống / rời kết nối): THỬ LẠI riêng từng cái — ống, phụ kiện bên cạnh giờ đã đúng kiểu,
        /// có khi Revit chịu (được thì thành Xong); vẫn không được thì đổi NHÁP để đo và thay câu chung của Revit bằng lý do CỤ THỂ, ngắn.
        /// Không dời / kéo gì trong mô hình.
        /// </summary>
        static void ThuLaiVaChanDoan(NguCanh nc, Dictionary<ElementId, ElementId> pkDoi, Dictionary<ElementId,BatLoiRevit> cache)
        {
            var bc = nc.BaoCao;
            var doc = nc.Doc;
            var dongs = bc.Dongs.Where(d => d.Muc == Muc.KhongLam && d.Ids.Count > 0 && LaLyDoChung(d.LyDo)).ToList();
            int tong = Math.Min(ChanDoanToiDa, dongs.Sum(d => d.Ids.Count)), k = 0;
            foreach (var d in dongs)
            {
                var daDoi = new List<long>();
                var lyDo = new Dictionary<long, string>();
                foreach (var id in d.Ids)
                {
                    if (k >= tong) break;
                    // tổng = 0: vòng tiến trình GIỮ tỉ lệ đang có (bước thêm sau các chặng lưu — không được tụt về 0), chữ nói đang làm gì
                    nc.TienDo("Thử lại phụ kiện Revit không cho đổi (" + (++k) + "/" + tong + ")", 0, 0);
                    var eid = Compat.Id(id);
                    if (!(doc.GetElement(eid) is FamilyInstance fi)) { lyDo[id] = MAT_KHOI_MO_HINH; continue; }   // Revit đã thay mất giữa lệnh
                    if (!pkDoi.TryGetValue(eid, out var dich)) continue;
                    cache.TryGetValue(eid,out var prev); if (ThuLaiHoacDo(nc, fi, dich, out var ly,prev)) { daDoi.Add(id); cache.Clear(); }
                    else if (ly != null) lyDo[id] = ly;
                }
                if (daDoi.Count > 0 || lyDo.Count > 0)
                    bc.ApKetQuaSua(d, daDoi, XONG_THU_LAI + " (" + daDoi.Count + ")", lyDo, "", ids => TieuDe(doc, ids));
            }
        }

        /// <summary>
        /// Gom nguyên nhân chẩn đoán (anh 21/11: "vài chữ đúng trọng tâm", không Id): chỉ nêu MỘT nguyên nhân gốc rễ nhất; cùng loại thì mm lấy
        /// lớn nhất / nhỏ nhất. Câu không đếm số tap → phụ kiện cùng nguyên nhân có CÙNG lý do, gộp được một dòng.
        /// </summary>
        sealed class GomNguyenNhan
        {
            sealed class NguyenNhan
            {
                public string Mau, Ten;
                public double Mm;
            }

            readonly SortedDictionary<int, NguyenNhan> _ds = new SortedDictionary<int, NguyenNhan>();

            /// <param name="uuTien">Nhỏ = gốc rễ hơn, được nêu.</param>
            /// <param name="mau">Câu mẫu: {mm}, {ten} = phần tử bên cạnh.</param>
            /// <param name="ft">Khoảng cách (feet), đổi ra mm.</param>
            public void Them(int uuTien, string mau, double ft = 0, string ten = null, bool layNho = false)
            {
                double mm = Math.Round(Math.Abs(ft) / MmFt);
                if (_ds.TryGetValue(uuTien, out var c)) { c.Mm = layNho ? Math.Min(c.Mm, mm) : Math.Max(c.Mm, mm); return; }
                _ds[uuTien] = new NguyenNhan { Mau = mau, Ten = ten, Mm = mm };
            }

            public bool Rong => _ds.Count == 0;

            public override string ToString()
            {
                var c = _ds.Values.First();
                return c.Mau.Replace("{mm}", ((long)c.Mm).ToString()).Replace("{ten}", c.Ten ?? "phần tử");
            }
        }

        /// <summary>Thử đổi riêng; không được thì đo nháp → lý do NGẮN (ống bị đẩy lệch / ống còn ngắn / đổi cỡ / tap bị kéo / sát đầu ống / tap lỗi sẵn / đầu nối lệch).</summary>
        static bool ThuLaiHoacDo(NguCanh nc, FamilyInstance fi, ElementId dich, out string lyDo, BatLoiRevit prev=null)
        {
            var doc = nc.Doc;
            lyDo = null;
            int noiTruoc = PhuKienTheoKieu.SoNoiTatCa(fi);
            var bat = prev ?? new BatLoiRevit(CanhBaoLaLoi);
            if (prev==null && ThuDoiThang(doc, fi, dich, noiTruoc, bat)) { GhiCanhBaoSua(nc, bat); return true; }
            var thongBao = bat.Loi.Select(l => l.NoiDung).ToList();

            // ghi TRƯỚC khi đổi nháp: chỗ nối của phụ kiện + cổ lấy gió Revit chỉ ra là rời (ống CHÍNH mang nó = ống nối qua đầu nối mặt ống)
            var noi = new List<Tuple<ElementId, XYZ>>();
            foreach (Connector c in fi.MEPModel.ConnectorManager.Connectors)
            {
                if (!c.IsConnected) continue;
                foreach (Connector r in c.AllRefs)
                    if (r.Owner != null && !r.Owner.Id.Equals(fi.Id) && r.ConnectorType != ConnectorType.Logical && !(r.Owner is InsulationLiningBase))
                        noi.Add(Tuple.Create(r.Owner.Id, r.Origin));   // lớp lót / bảo ôn không phải chỗ nối
            }
            var taps = new List<Tuple<FamilyInstance, Duct, XYZ, XYZ>>();   // tap, ống chính, điểm gắn, vị trí tap
            foreach (var tap in bat.Loi.SelectMany(l => l.Ids).Distinct().Select(i => doc.GetElement(Compat.Id(i)) as FamilyInstance)
                                    .Where(t => t != null && PhuKienTheoKieu.Loai(t) is PartType pt && PhuKienTheoKieu.LaTap(pt)))
            {
                Tuple<Duct, XYZ> chinh = null, phu = null;
                foreach (Connector c in tap.MEPModel.ConnectorManager.Connectors)
                {
                    if (!c.IsConnected) continue;
                    foreach (Connector r in c.AllRefs)
                    {
                        if (!(r.Owner is Duct o)) continue;
                        if (r.ConnectorType == ConnectorType.Curve) chinh = chinh ?? Tuple.Create(o, c.Origin);
                        else phu = phu ?? Tuple.Create(o, c.Origin);
                    }
                }
                var mang = chinh ?? phu;
                if (mang != null) taps.Add(Tuple.Create(tap, mang.Item1, mang.Item2, (tap.Location as LocationPoint)?.Point));
            }
            var truocOng = new Dictionary<ElementId, Tuple<XYZ, XYZ, double, double>>();
            foreach (var x in taps)
                if (!truocOng.ContainsKey(x.Item2.Id) && x.Item2.Location is LocationCurve lc)
                    truocOng[x.Item2.Id] = Tuple.Create(lc.Curve.GetEndPoint(0), lc.Curve.GetEndPoint(1), CoOng(x.Item2, BuiltInParameter.RBS_CURVE_WIDTH_PARAM), CoOng(x.Item2, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM));

            // đổi NHÁP để đo (hoàn tác ngay — mô hình không đổi)
            var sauOng = new Dictionary<ElementId, Tuple<XYZ, XYZ, double, double>>();
            var sauTap = new Dictionary<ElementId, XYZ>();
            var dauMoi = new List<XYZ>();
            var conNoi = new HashSet<long>();
            using (var t = new Transaction(doc, "XMEP - đổi nháp để đo"))
            {
                t.Start();
                GanBatLoi(t, new BatLoiRevit());
                fi.ChangeTypeId(dich);
                doc.Regenerate();
                foreach (var oid in truocOng.Keys)
                    if (doc.GetElement(oid) is Duct o && o.Location is LocationCurve lc)
                        sauOng[oid] = Tuple.Create(lc.Curve.GetEndPoint(0), lc.Curve.GetEndPoint(1), CoOng(o, BuiltInParameter.RBS_CURVE_WIDTH_PARAM), CoOng(o, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM));
                foreach (var x in taps)
                    if (doc.GetElement(x.Item1.Id) is FamilyInstance tp && tp.Location is LocationPoint lp) sauTap[x.Item1.Id] = lp.Point;
                if (fi.IsValidObject)
                    foreach (Connector c in fi.MEPModel.ConnectorManager.Connectors)
                    {
                        if (c.ConnectorType == ConnectorType.End) dauMoi.Add(c.Origin);
                        if (c.IsConnected) foreach (Connector r in c.AllRefs) if (r.Owner != null) conNoi.Add(Compat.Id(r.Owner.Id));
                    }
                t.RollBack();
            }

            var gom = new GomNguyenNhan();
            // a) cổ lấy gió Revit chỉ ra là rời — mỗi tap một nguyên nhân (gốc rễ nhất trước)
            foreach (var x in taps)
            {
                var tap = x.Item1;
                var o = x.Item2;
                if (!truocOng.TryGetValue(o.Id, out var s0)) continue;
                if (!sauOng.TryGetValue(o.Id, out var s1)) { gom.Them(8, "Revit thay mất ống mang tap"); continue; }
                if (Math.Abs(s0.Item3 - s1.Item3) > 0.5 * MmFt || Math.Abs(s0.Item4 - s1.Item4) > 0.5 * MmFt) { gom.Them(4, "Ống bị đổi cỡ — tap không vừa"); continue; }
                if (x.Item4 != null && sauTap.TryGetValue(tap.Id, out var pSau) && pSau.DistanceTo(x.Item4) > 1 * MmFt)
                { gom.Them(5, "Tap trên nhánh bị kéo {mm} mm", pSau.DistanceTo(x.Item4)); continue; }
                var d1 = s1.Item2 - s1.Item1;
                double dai1 = d1.GetLength();
                if (dai1 < 1e-9) { gom.Them(3, "Ống còn {mm} mm — không đủ chỗ cho tap", 0, layNho: true); continue; }
                var u1 = d1 / dai1;
                var u0 = (s0.Item2 - s0.Item1).Normalize();
                var v1 = x.Item3 - s1.Item1;
                var v0 = x.Item3 - s0.Item1;
                double ngang1 = (v1 - u1.Multiply(v1.DotProduct(u1))).GetLength(), ngang0 = (v0 - u0.Multiply(v0.DotProduct(u0))).GetLength();
                if (Math.Abs(ngang1 - ngang0) > 1 * MmFt) { gom.Them(1, "Lệch tâm khác family cũ — ống bị đẩy {mm} mm", ngang1 - ngang0); continue; }
                double s = v1.DotProduct(u1), le = NuaRongTapDoc(tap, u1) + 25 * MmFt;
                if (dai1 < 2 * le) { gom.Them(3, "Ống còn {mm} mm — không đủ chỗ cho tap", dai1, layNho: true); continue; }
                if (s < le || s > dai1 - le) { gom.Them(6, "Tap sát đầu ống — dời vào {mm} mm", s < le ? le - s : s - (dai1 - le)); continue; }
                // không bị dời, đổi cỡ hay lệch, vẫn giữa ống mà Revit vẫn báo rời: đổi family phụ kiện thì Revit kiểm lại cả nhánh → tap lỗi từ trước
                gom.Them(9, "Tap đang lỗi sẵn — kiểm lại tap");
            }
            // b) chỗ nối bị rời
            foreach (var x in noi)
            {
                if (conNoi.Contains(Compat.Id(x.Item1)) || dauMoi.Count == 0) continue;
                var e = doc.GetElement(x.Item1);
                var v = dauMoi.OrderBy(p => p.DistanceTo(x.Item2)).First() - x.Item2;
                var truc = TrucDoc(e, x.Item2);
                double ngang = truc == null ? v.GetLength() : (v - truc.Multiply(v.DotProduct(truc))).GetLength();
                if (ngang > 1 * MmFt) gom.Them(2, "Đầu nối lệch ngang {mm} mm với {ten} bên cạnh", ngang, TenPhanTu(e));
                else gom.Them(7, "Đầu nối lệch dọc {mm} mm với {ten} bên cạnh", v.GetLength(), TenPhanTu(e));
            }
            lyDo = !gom.Rong ? gom.ToString() : "Revit vẫn không cho đổi" + (thongBao.Count > 0 ? " (" + CauRevit.Ngan(thongBao) + ")" : "");
            return false;
        }

        // ================= Sửa 1: tap đang giữ nguyên → đổi type tap =================

        static void SuaTap(NguCanh nc, IList<ElementId> ids)
        {
            var doc = nc.Doc;
            var bc = nc.BaoCao;
            bc.DauVao(ids.Select(i => Compat.Id(i)));
            var b = DocBangDeSua(nc, ids);
            if (b == null) return;
            var dich = DichPhuKien(nc, b, ids, true);
            if (dich.Count == 0) return;
            var sua = KhoaChung.LocSuaDuoc(nc, dich.Keys.ToList(), i => MoTaMot(doc.GetElement(i))).ToList();
            if (sua.Count == 0) return;
            nc.BatDauSua();
            nc.KeHoachTienDo(sua.Count);
            var noiTruoc = new Dictionary<ElementId, int>();
            var xong = GiaoDich.TheoLo(nc, "Đổi type tap", sua,
                lamLo: lo =>
                {
                    var con = lo.Where(i => doc.GetElement(i) is FamilyInstance).ToList();
                    foreach (var i in con) noiTruoc[i] = PhuKienTheoKieu.SoNoiTatCa((FamilyInstance)doc.GetElement(i));
                    foreach (var g in con.GroupBy(i => dich[i]))
                    {
                        nc.KiemHuy();
                        Element.ChangeTypeId(doc, g.ToList(), g.Key);
                    }
                },
                moTa: i => MoTaMot(doc.GetElement(i)),
                sauDungLai: i =>
                {
                    var fi = doc.GetElement(i) as FamilyInstance;
                    if (fi == null || !noiTruoc.ContainsKey(i)) throw new InvalidOperationException(MAT_KHOI_MO_HINH);
                    if (PhuKienTheoKieu.SoNoiTatCa(fi) < noiTruoc[i]) throw new InvalidOperationException("tap rời ống khi đổi");
                },
                canhBaoLaLoi: CanhBaoLaLoi);
            foreach (var g in xong.GroupBy(i => TenSau((FamilyInstance)doc.GetElement(i))))
                bc.Xong("Đổi " + g.Key, g.Select(i => Compat.Id(i)));
        }

        // ================= Sửa 2: Duct Type thiếu luật cho loại phụ kiện → thêm luật rồi đổi =================

        static void SuaThemLuat(NguCanh nc, IList<ElementId> ids)
        {
            var doc = nc.Doc;
            var bc = nc.BaoCao;
            bc.DauVao(ids.Select(i => Compat.Id(i)));
            var b = DocBangDeSua(nc, ids);
            if (b == null) return;
            var symDuctFitting = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_DuctFitting).Cast<FamilySymbol>().ToList();
            // kế hoạch: phụ kiện → (Duct Type, nhóm luật, family đích)
            var keHoach = new List<Tuple<ElementId, DuctType, RoutingPreferenceRuleGroupType, FamilySymbol>>();
            foreach (var id in ids)
            {
                var fi = doc.GetElement(id) as FamilyInstance;
                if (fi == null) { bc.KhongLam("Phần tử", MAT_KHOI_MO_HINH, new[] { Compat.Id(id) }); continue; }
                var dong = DongCho(b, fi, out var loai, out var dt, out var lyDo);
                var nhom = PhuKienTheoKieu.Nhom(loai);
                if (dong == null || dt == null || nhom == null) { bc.KhongLam(MoTaMot(fi), lyDo ?? "Chưa có Duct Type / loại chưa hỗ trợ", new[] { Compat.Id(id) }); continue; }
                var hop = symDuctFitting.Where(s => PhuKienTheoKieu.LoaiCuaType(s) == loai && DoiKieuOngLuat.GoiYKieuTheoTen(s.FamilyName + " " + s.Name) == dong.Kieu)
                                        .GroupBy(s => Compat.Id(s.Id)).Select(g => g.First()).ToList();
                if (hop.Count == 0)
                {
                    bc.KhongLam(MoTaMot(fi), "Dự án chưa có " + PhuKienTheoKieu.TenLoai(loai) + " kiểu " + dong.Kieu + " — nạp family", new[] { Compat.Id(id) });
                    continue;
                }
                if (hop.Count > 1)
                {
                    bc.KhongLam(MoTaMot(fi), "Có " + hop.Count + " family " + PhuKienTheoKieu.TenLoai(loai) + " kiểu " + dong.Kieu + " — thêm tay vào Routing Preferences",
                                new[] { Compat.Id(id) });
                    continue;
                }
                keHoach.Add(Tuple.Create(id, dt, nhom.Value, hop[0]));
            }
            if (keHoach.Count == 0) return;
            // central: phụ kiện + Duct Type (luật routing nằm trong type)
            var canMuon = keHoach.Select(k => k.Item1).Concat(keHoach.Select(k => k.Item2.Id)).Distinct().ToList();
            var duoc = new HashSet<ElementId>(KhoaChung.LocSuaDuoc(nc, canMuon, i => doc.GetElement(i) is DuctType d ? "Duct Type \"" + d.Name + "\"" : MoTaMot(doc.GetElement(i))));
            nc.BatDauSua();
            for (int n = 0; n < keHoach.Count; n++)
            {
                var k = keHoach[n];
                nc.TienDo("Thêm luật + đổi phụ kiện (" + (n + 1) + "/" + keHoach.Count + ")", n, keHoach.Count);
                if (!duoc.Contains(k.Item1) || !duoc.Contains(k.Item2.Id))
                {
                    if (duoc.Contains(k.Item1)) bc.KhongLam(MoTaMot(doc.GetElement(k.Item1)), "Duct Type \"" + k.Item2.Name + "\" đang bị người khác giữ", new[] { Compat.Id(k.Item1) });
                    continue;   // phụ kiện người khác giữ: KhoaChung đã ghi
                }
                var fi = (FamilyInstance)doc.GetElement(k.Item1);
                int noiTruoc = PhuKienTheoKieu.SoNoiTatCa(fi);
                var bat = new BatLoiRevit(CanhBaoLaLoi);
                bool themLuat = false;
                string lyDo = null;
                using (var t = new Transaction(doc, "XMEP - thêm luật + đổi phụ kiện"))
                {
                    t.Start();
                    GanBatLoi(t, bat);
                    var rpm = k.Item2.RoutingPreferenceManager;
                    bool daCo = false;
                    for (int i = 0; i < rpm.GetNumberOfRules(k.Item3); i++) if (rpm.GetRule(k.Item3, i).MEPPartId.Equals(k.Item4.Id)) { daCo = true; break; }
                    if (!daCo)
                    {
                        rpm.AddRule(k.Item3, new RoutingPreferenceRule(k.Item4.Id, "X-MEP: thêm " + PhuKienTheoKieu.TenLoai(PhuKienTheoKieu.LoaiCuaType(k.Item4) ?? PartType.Undefined)), rpm.GetNumberOfRules(k.Item3));
                        themLuat = true;
                    }
                    if (!k.Item4.IsActive) k.Item4.Activate();
                    fi.ChangeTypeId(k.Item4.Id);
                    doc.Regenerate();
                    if (!fi.IsValidObject || PhuKienTheoKieu.SoNoiTatCa(fi) < noiTruoc) lyDo = "rời kết nối khi đổi — chưa thêm luật";
                    if (lyDo != null) t.RollBack();
                    else if (t.Commit() != TransactionStatus.Committed) lyDo = CauRevit.Dau + CauRevit.Ngan(bat.Loi.Select(l => l.NoiDung)) + " — chưa thêm luật";
                }
                if (lyDo != null) { bc.KhongLam(MoTaMot(doc.GetElement(k.Item1)), lyDo, new[] { Compat.Id(k.Item1) }); continue; }
                GhiCanhBaoSua(nc, bat);
                bc.Xong("Đổi " + TenSau(fi) + (themLuat ? " · đã thêm vào Routing Preferences của \"" + k.Item2.Name + "\"" : ""), new[] { Compat.Id(k.Item1) });
            }
        }
    }
}
