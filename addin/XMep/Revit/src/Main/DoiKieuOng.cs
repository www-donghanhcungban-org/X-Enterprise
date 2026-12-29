using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using XMEP.Core;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    /// <summary>
    /// LỆNH MẪU của khung v2 — Đổi kiểu ống gió chữ nhật theo bảng kiểu ống (C / TDC / V theo cạnh lớn).
    /// So với v1 (ChangeDuctKind):
    ///  - mọi ống giữ nguyên đều có lý do riêng (không khớp bảng / bảng chưa chọn type / dự án không có type / đã đúng);
    ///  - phần tử đang chọn nhưng không thuộc lệnh (ống tròn, cút, miệng gió…) cũng được báo, không biến mất;
    ///  - ống do người khác giữ trên central được bỏ qua + báo tên người giữ, phần còn lại vẫn đổi (v1: hỏng cả lệnh);
    ///  - một lần dựng lại mô hình cho cả lô (v1: dựng lại sau TỪNG ống);
    ///  - bảng lấy theo một chỗ duy nhất (NguonBangKieuOng); bảng HỎNG thì dừng, không rơi sang bảng khác;
    ///  - bảng có lỗi CHẶN (chồng lấn, Từ ≥ Đến, kiểu lạ…) thì dừng cả lệnh, không đoán dòng nào thắng (v1: dòng đầu thắng, im lặng);
    ///  - chỉ có bảng XMep v1 (dùng chung mọi dự án) thì KHÔNG đổi type — cột Duct Type chỉ có hiệu lực khi bảng lưu cho dự án;
    ///  - vùng chọn sẵn không có ống gió chữ nhật nào thì báo vùng chọn có gì rồi dừng (v1: bỏ vùng chọn, mở quét chọn, không nói vì sao);
    ///  - đổi type làm lệch đường tim / rời phụ kiện → giữ nguyên ống đó + báo (v1 tự kéo lại đường tim, có thể làm rời phụ kiện);
    ///  - không tự nạp family / tự tạo Duct Type (v1 tự tạo "HT_V" không hỏi).
    /// </summary>
    // Revit đọc Transaction attribute ở ĐÚNG lớp lệnh (không kế thừa từ LenhHT) — thiếu là bấm nút báo "No Transaction Attribute" (anh gặp 21/11)
    [Autodesk.Revit.Attributes.Transaction(Autodesk.Revit.Attributes.TransactionMode.Manual)]
    public sealed partial class DoiKieuOng : LenhHT
    {
        public const string KhoaBang = "BangKieuOng";

        /// <summary>Phần tử biến mất giữa chừng (Revit gộp / thay khi dựng lại phụ kiện bên cạnh) — thấy thật 21/11 khi chạy cả view trên file dự án.</summary>
        /// <summary>Cảnh báo Revit phải coi là LỖI khi đổi ống / phụ kiện: tap rời ống (ống bị cút mới làm ngắn lại) — thấy thật 21/11 trên file dự án.</summary>
        static bool CanhBaoLaLoi(string noiDung) => noiDung.IndexOf("Tap must be attached", StringComparison.OrdinalIgnoreCase) >= 0;

        const string MAT_KHOI_MO_HINH = "Revit đã thay khi dựng lại — kiểm vị trí";

        public override string Ten => "Đổi kiểu ống gió";

        static ConnectorProfileType? Hinh(Element e, Document doc)
            => e is Duct d ? (doc.GetElement(d.GetTypeId()) as DuctType)?.Shape : null;

        static bool LaOngGioChuNhat(Element e, Document doc) => Hinh(e, doc) == ConnectorProfileType.Rectangular;

        /// <summary>Bộ thử đặt chế độ (không hiện cửa sổ chạy). null + chạy không giao diện = tự chọn, chỉ đổi ống (giữ nguyên các ca thử cũ).</summary>
        internal static TuyChonDoiKieu TuyChonThu { get; set; }

        private const int PhimEnter = 0x0D;
        private const int BitDangNhan = 0x8000;

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern short GetKeyState(int virtualKey);

        public override Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
            => ChayTuRibbon(data, ref message, elements, GetKeyState(PhimEnter));

        internal Result ChayTuRibbon(ExternalCommandData data, ref string message, ElementSet elements, short trangThaiEnter)
        {
            // Revit có thể lặp lệnh trên chính thông điệp Enter. Dừng trước khi Runner mở hộp thoại.
            if ((trangThaiEnter & BitDangNhan) != 0) return Result.Cancelled;
            return base.Execute(data, ref message, elements);
        }

        protected override void Chay(NguCanh nc)
        {
            // 0) hộp thoại MỘT nút, 2 vùng ở đỉnh (anh 21/11): Đổi kiểu | Chia đốt; cả view đang mở / tự chọn
            var tc = TuyChonThu ?? (Runner.HienKetQua ? nc.ChoAnh(() => CuaSoChayDoiKieu.Hoi(nc.UiApp)) : new TuyChonDoiKieu { CaView = false, DoiPhuKien = false });
            if (tc == null) throw new HuyLenhException("Anh bấm Huỷ ở cửa sổ chạy lệnh.", lucChon: true);
            if (tc.Viec == ViecOngGio.ChiaMEP)
            {
                nc.DoiTenLenh(ChiaDoanMEP.TenLenh);
                ChiaDoanMEP.Chay(nc, tc);
                return;
            }
            if (tc.Viec == ViecOngGio.ChiaDot)
            {
                nc.DoiTenLenh(TenChia);   // bước Undo, tiến trình, bảng kết quả mang tên "Chia đốt ống gió"
                ChiaDotChinh(nc, tc);
            }
            else
            {
                ChayChinh(nc, tc);
                // anh 21/11: đổi kiểu xong, bấm "Xong" trên bảng kết quả → trở lại hộp thoại ở vùng Chia đốt để làm bước tiếp
                nc.TiepTheo = new BuocTiep
                {
                    Ten = "Chia đốt",
                    Chay = app => { CuaSoChayDoiKieu.VungLanSau = ViecOngGio.ChiaDot; new DoiKieuOng().ChayTu(app); },
                };
            }
            // MỌI đường ra (kể cả thoát sớm khi không có gì phải đổi): dòng có cách sửa tự động → nút "Sửa" trên bảng kết quả (DoiKieuOng.Sua.cs)
            GanMaSua(nc.BaoCao, nc.Doc);
            // anh 21/11: "không cần ghi ID, chỉ vài chữ đúng trọng tâm" → cùng lý do một dòng, tiêu đề là phần tử gì ("3 côn, 2 cút")
            GopGon(nc.BaoCao, nc.Doc);
        }

        /// <summary>Vùng Đổi kiểu: gom phạm vi → bảng của dự án → đổi ống (+ phụ kiện).</summary>
        static void ChayChinh(NguCanh nc, TuyChonDoiKieu tc)
        {
            var pv = GomPhamVi(nc, tc, tc.DoiPhuKien, tc.DoiPhuKien ? " · có phụ kiện" : " · chỉ ống");
            if (pv == null) return;
            var bd = DocBangLenh(nc, pv);
            if (bd == null) return;
            DoiKieuPhanTu(nc, tc.DoiPhuKien, pv, bd, null);
            nc.DoGio.Buoc("báo cáo");
        }

        sealed class PhamViLenh
        {
            public List<Element> Ong, PhuKien;
            public List<long> IdTatCa;
            public string DemTen;
        }

        sealed class BangLenh
        {
            public BangKieuOng Bang;
            public Dictionary<string, ElementId> TypeTheoTen;
        }

        /// <summary>Bước 1: gom ống (+ phụ kiện) theo phạm vi, đăng ký đầu vào. null = không có gì để làm (đã ghi lý do).</summary>
        /// <param name="boQuaPhuKienIm">Chia đốt: phụ kiện / ống mềm / miệng gió lẫn trong vùng chọn thì bỏ qua im lặng (không báo "không phải ống").</param>
        static PhamViLenh GomPhamVi(NguCanh nc, TuyChonDoiKieu tc, bool layPhuKien, string phamViPhu, bool boQuaPhuKienIm = false)
        {
            var doc = nc.Doc;
            var bc = nc.BaoCao;
            var view = nc.UiDoc.ActiveView;
            // phạm vi hiện ngắn ngay dưới tên lệnh trên bảng kết quả (anh 21/11: bỏ dòng thông tin kỹ thuật)
            bc.PhamVi = (tc.CaView ? "Cả view \"" + view?.Name + "\"" : "Tự chọn") + phamViPhu;

            nc.DoGio.Buoc("chọn");
            List<Element> ongs, phuKien;
            var ngoai = new List<Element>();
            if (tc.CaView)
            {
                if (view == null || view.IsTemplate || view is ViewSheet || view is ViewSchedule)
                {
                    bc.KhongCoGiDeLam("View này không phải mặt bằng / mặt cắt / 3D");
                    return null;
                }
                ongs = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Duct)).Where(e => LaOngGioChuNhat(e, doc)).ToList();
                phuKien = layPhuKien
                    ? new FilteredElementCollector(doc, view.Id).OfCategory(BuiltInCategory.OST_DuctFitting).WhereElementIsNotElementType().Where(PhuKienTheoKieu.LaPhuKienOngGio).ToList()
                    : new List<Element>();
            }
            else
            {
                var chon = nc.DangChonHoacQuet(e => LaOngGioChuNhat(e, doc) || (layPhuKien && PhuKienTheoKieu.LaPhuKienOngGio(e)) || (boQuaPhuKienIm && LaPhanTuMangGio(e)),
                    layPhuKien ? "Chọn ống gió chữ nhật / phụ kiện" : "Chọn ống gió chữ nhật", out ngoai);
                ongs = chon.Where(e => e is Duct).ToList();
                phuKien = layPhuKien ? chon.Where(e => !(e is Duct)).ToList() : new List<Element>();
                if (layPhuKien)
                {
                    // tự chọn ống thì cút / tê / côn / mặt bích đang nối với ống đó cũng được sửa (chúng mới là chỗ sai khi quên đổi type)
                    var da = new HashSet<long>(phuKien.Select(e => Compat.Id(e.Id)));
                    foreach (var fi in PhuKienTheoKieu.NoiVoi(ongs)) if (da.Add(Compat.Id(fi.Id))) phuKien.Add(fi);
                }
            }
            nc.DoGio.Ghi("ống", ongs.Count);
            nc.DoGio.Ghi("phụ kiện", phuKien.Count);
            bc.DauVao(ongs.Concat(phuKien).Select(e => Compat.Id(e.Id)));
            BaoNgoaiPhamVi(nc, ngoai);
            if (ongs.Count == 0 && phuKien.Count == 0)
            {
                // Khung KHÔNG mở quét chọn khi vùng chọn sẵn không có phần tử hợp lệ: trả rỗng + ngoai (đã đăng ký đầu vào + dòng theo loại ở trên).
                if (ngoai.Count > 0)
                    bc.KhongLam("Không có ống gió chữ nhật trong vùng chọn",
                        DoiKieuOngLuat.LyDoVungChonKhongCoOngChuNhat(ngoai.Select(e => LyDoNgoai(e, doc).Item1)),
                        ngoai.Select(e => Compat.Id(e.Id)));
                else bc.KhongCoGiDeLam(tc.CaView ? "View \"" + view?.Name + "\" không có ống gió chữ nhật nào đang hiện." : "Không chọn được ống gió chữ nhật nào.");
                return null;
            }
            return new PhamViLenh
            {
                Ong = ongs, PhuKien = phuKien,
                IdTatCa = ongs.Concat(phuKien).Select(e => Compat.Id(e.Id)).ToList(),
                DemTen = ongs.Count + " ống gió" + (phuKien.Count > 0 ? " + " + phuKien.Count + " phụ kiện" : ""),
            };
        }

        /// <summary>Bước 2: bảng kiểu nối của DỰ ÁN (hỏng / chưa lưu cho dự án / lỗi chặn → null, mô hình không đổi) + Duct Type theo tên.</summary>
        static BangLenh DocBangLenh(NguCanh nc, PhamViLenh pv)
        {
            var doc = nc.Doc;
            var bc = nc.BaoCao;
            var idTatCa = pv.IdTatCa;
            var demTen = pv.DemTen;
            nc.DoGio.Buoc("đọc bảng + type");
            var nguon = NguonBangKieuOng.Doc(doc);
            bc.GhiChiNhatKy("Bảng kiểu nối: " + nguon.Nguon);   // tên tệp bảng chỉ để dò lỗi — vào nhật ký, không hiện
            nc.DoGio.Ghi("bảng", nguon.Nguon);
            if (nguon.Hong != null)
            {
                bc.KhongLam(demTen, "Bảng kiểu nối hỏng (" + nguon.Hong + ") — chạy lại lệnh để lưu lại bảng", idTatCa);
                return null;
            }
            if (!nguon.LaDuAn)
            {
                // Duct Type CHỈ có hiệu lực từ bảng CỦA DỰ ÁN NÀY (00_soat_cho_thieu.md:13; rà soát 21/11 luat#2) — bảng người dùng / v1 dùng chung
                // mọi dự án, đổi theo nó ở dự án khác là đổi chéo hệ. Cửa sổ "Bảng kiểu ống" mở sẵn đúng bảng đó để anh kiểm rồi Lưu cho dự án này.
                if (nguon.LoiV1 != null) bc.CanKiem("Bảng kiểu nối XMep v1", "Có bảng XMep v1 nhưng không đọc được: " + nguon.LoiV1);
                bc.KhongLam(demTen, "Bảng kiểu nối chưa lưu cho dự án này — chạy lại lệnh, kiểm Duct Type rồi bấm chạy", idTatCa);
                return null;
            }
            var bang = nguon.Bang;
            var vanDe = bang.KiemTraDayDu();
            var chan = vanDe.Where(v => v.Chan).Select(v => v.MoTa).ToList();
            if (chan.Count > 0)
            {
                // Bảng chồng lấn / Từ ≥ Đến / kiểu lạ: KHÔNG đoán dòng nào thắng (đặc tả doi_kieu_ong.md:205, ca C23) — dừng, không mở giao dịch
                bc.KhongLam(demTen, "Bảng kiểu nối lỗi: " + string.Join(" ", chan) + " — sửa ô đỏ trong hộp thoại", idTatCa);
                return null;
            }
            if (nguon.LoiV1 != null) bc.CanKiem("Bảng kiểu nối XMep v1", "Có bảng XMep v1 nhưng không đọc được: " + nguon.LoiV1);
            // hở / thiếu dòng: không chặn; dài đốt chỉ cho việc chia ống — vùng Đổi kiểu không báo
            foreach (var vd in vanDe.Where(v => !v.Chan && !v.ChiChiaOng)) bc.CanKiem("Bảng kiểu nối có vấn đề", vd.MoTa);

            var typeTheoTen = new Dictionary<string, ElementId>(StringComparer.Ordinal);
            foreach (var t in new FilteredElementCollector(doc).OfClass(typeof(DuctType)).Cast<DuctType>().Where(t => t.Shape == ConnectorProfileType.Rectangular))
                if (!typeTheoTen.ContainsKey(t.Name)) typeTheoTen[t.Name] = t.Id;
            return new BangLenh { Bang = bang, TypeTheoTen = typeTheoTen };
        }

        /// <summary>
        /// Bước 3–7: quyết định + mượn central + đổi ống, phụ kiện. <paramref name="khoaThem"/> = phần tử lệnh Chia đốt sẽ sửa SAU — mượn
        /// chung MỘT lần trên central với phần tử đổi kiểu (mượn không làm được giữa giao dịch). Trả tập khoaThem được sửa (null nếu không có).
        /// </summary>
        /// <param name="donViSau">Đơn vị tiến trình của chặng chạy SAU (chia đốt) — giữ chỗ trên vòng để đổi kiểu không đẩy vòng lên 95 %.</param>
        /// <param name="baoPhuKienNoi">Chỉ đổi ống: báo cút / tê / côn còn family cũ. Chia đốt tắt (anh 21/11: chia chỉ tính ống thẳng, không báo phụ kiện).</param>
        static HashSet<ElementId> DoiKieuPhanTu(NguCanh nc, bool doiPhuKien, PhamViLenh pv, BangLenh bd, IList<ElementId> khoaThem, int donViSau = 0, bool baoPhuKienNoi = true)
        {
            var doc = nc.Doc;
            var bc = nc.BaoCao;
            var ongs = pv.Ong;
            var phuKien = pv.PhuKien;
            var bang = bd.Bang;
            var typeTheoTen = bd.TypeTheoTen;

            // 3) quyết định ống
            nc.DoGio.Buoc("quyết định");
            var canDoi = new Dictionary<ElementId, QuyetDinhKieu>();
            var nhomGiu = new Dictionary<string, List<long>>();   // lý do → ống (gộp dòng cho gọn)
            var daDung = new List<long>();
            var goiYTheoKieu = new Dictionary<string, string>(StringComparer.Ordinal);   // câu gợi ý type tính một lần cho mỗi kiểu
            foreach (var e in ongs)
            {
                var q = DoiKieuOngLuat.QuyetDinh(HinhOng.ChuNhat, Mm(e, BuiltInParameter.RBS_CURVE_WIDTH_PARAM), Mm(e, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM),
                    doc.GetElement(e.GetTypeId())?.Name, bang, typeTheoTen.ContainsKey);
                switch (q.KetLuan)
                {
                    case KetLuanKieu.Doi: canDoi[e.Id] = q; break;
                    case KetLuanKieu.DaDung: daDung.Add(Compat.Id(e.Id)); break;
                    default:
                        var lyDo = q.LyDo + GoiY(q, typeTheoTen.Keys, goiYTheoKieu);
                        if (!nhomGiu.TryGetValue(lyDo, out var ds)) nhomGiu[lyDo] = ds = new List<long>();
                        ds.Add(Compat.Id(e.Id));
                        break;
                }
            }
            if (daDung.Count > 0) bc.Xong("Đã đúng kiểu — giữ nguyên " + daDung.Count + " ống", daDung);
            foreach (var kv in nhomGiu) bc.KhongLam(kv.Value.Count + " ống", kv.Key, kv.Value);

            // 4) quyết định phụ kiện: theo cạnh lớn của CHÍNH phụ kiện → dòng bảng → Duct Type → routing preference (mặt bích: cột Mặt bích)
            var pkDoi = new Dictionary<ElementId, ElementId>();
            if (doiPhuKien && phuKien.Count > 0)
            {
                var pkTheoTen = PhuKienTheoKieu.TheoTen(doc);
                var pkDung = new List<long>();
                var pkGiu = new Dictionary<string, List<long>>();
                foreach (var fi in phuKien.OfType<FamilyInstance>())
                {
                    string lyDo = null;
                    var loai = PhuKienTheoKieu.Loai(fi);
                    var canh = loai == null ? null : PhuKienTheoKieu.CanhLonMm(fi, out lyDo);
                    DongKieuOng dong = null;
                    if (loai == null) lyDo = "Không rõ loại phụ kiện";
                    else if (canh != null)
                    {
                        dong = bang.DongCho(canh.Value);
                        if (dong == null) lyDo = "Cạnh lớn " + Math.Round(canh.Value) + " mm ngoài bảng kiểu nối";
                    }
                    if (dong != null)
                    {
                        var dt = !string.IsNullOrWhiteSpace(dong.DuctType) && typeTheoTen.TryGetValue(dong.DuctType, out var dtId) ? doc.GetElement(dtId) as DuctType : null;
                        if (dt == null && !string.IsNullOrWhiteSpace(dong.DuctType) && !(loai == PartType.Union && !string.IsNullOrWhiteSpace(dong.MoiNoi)))
                            lyDo = "Dự án không có Duct Type \"" + dong.DuctType + "\"";
                        else
                        {
                            var dich = PhuKienTheoKieu.TypeDung(doc, fi, loai.Value, dong, dt, pkTheoTen, out lyDo);
                            if (dich != null)
                            {
                                if (fi.GetTypeId().Equals(dich)) { pkDung.Add(Compat.Id(fi.Id)); continue; }
                                pkDoi[fi.Id] = dich;
                                continue;
                            }
                        }
                    }
                    var khoa = lyDo ?? "Không rõ phụ kiện đúng";
                    if (!pkGiu.TryGetValue(khoa, out var l)) pkGiu[khoa] = l = new List<long>();
                    l.Add(Compat.Id(fi.Id));
                }
                if (pkDung.Count > 0) bc.Xong("Phụ kiện đã đúng kiểu — giữ nguyên " + pkDung.Count, pkDung);
                foreach (var kv in pkGiu)
                {
                    if (kv.Key == PhuKienTheoKieu.KHONG_DOI_TAP)   // bỏ qua đúng luật; anh bấm "Sửa" thì đổi từng tap có kiểm
                        bc.DatMaSua(bc.CanKiem(kv.Value.Count + " tap", kv.Key, kv.Value), SUA_TAP);
                    else bc.KhongLam(kv.Value.Count + " phụ kiện", kv.Key, kv.Value);
                }
            }
            var them = khoaThem ?? new ElementId[0];
            if (canDoi.Count == 0 && pkDoi.Count == 0 && them.Count == 0) return khoaThem == null ? null : new HashSet<ElementId>();

            // 5) central: mượn ống + phụ kiện (+ phần tử chia đốt) MỘT lần, TRƯỚC khi sửa (mượn không làm được giữa giao dịch)
            nc.DoGio.Buoc("kiểm central");
            string MoTa(ElementId id) => MoTaMot(doc.GetElement(id));   // tiêu đề không Id (anh 21/11): "Côn", "Ống 400x250"
            var duocSua = new HashSet<ElementId>(KhoaChung.LocSuaDuoc(nc, canDoi.Keys.Concat(pkDoi.Keys).Concat(them).Distinct().ToList(), MoTa));
            var khoaDuoc = khoaThem == null ? null : new HashSet<ElementId>(them.Where(duocSua.Contains));
            var ongSua = canDoi.Keys.Where(duocSua.Contains).ToList();
            var pkSua = pkDoi.Keys.Where(duocSua.Contains).ToList();
            if (ongSua.Count == 0 && pkSua.Count == 0) return khoaDuoc;

            // 6) đổi ống
            nc.BatDauSua();
            // tiến trình chạy MỘT mạch ống → phụ kiện (không về 0 giữa chặng); GiaoDich báo theo phần tử đã có kết cục + "Revit đang lưu…"
            nc.KeHoachTienDo(ongSua.Count + pkSua.Count, donViSau);
            var xong = new List<ElementId>();
            if (ongSua.Count > 0)
            {
                nc.DoGio.Buoc("đổi type ống");
                var peers = new Dictionary<ElementId,TrangThaiOng>();
                Connector Peer(ElementId owner,int port) =>
                    ((doc.GetElement(owner) as Duct)?.ConnectorManager ?? ((FamilyInstance)doc.GetElement(owner)).MEPModel.ConnectorManager).Lookup(port);
                // A directly connected equipment port may have a different size in an existing model.
                // Revit can insert a transition at commit, after the normal regeneration check.
                var dauMay = new List<(ElementId ong, int dau, ElementId may, int cong, XYZ a, XYZ b, double w, double h)>();
                foreach (var id in ongSua)
                {
                    if (!(doc.GetElement(id) is Duct duct)) continue;
                    foreach (Connector c in duct.ConnectorManager.Connectors)
                    {
                        if (c.ConnectorType != ConnectorType.End || c.Shape != ConnectorProfileType.Rectangular || !c.IsConnected) continue;
                        foreach (Connector p in c.AllRefs)
                        {
                            // Retain existing direct connections only. Never synthesize a new mismatched pair.
                            if (p.Owner is Duct other && other.Id != id && p.ConnectorType == ConnectorType.End &&
                                p.Shape == ConnectorProfileType.Rectangular && c.IsConnectedTo(p) &&
                                Math.Abs((c.Origin-p.Origin).DotProduct(c.CoordinateSystem.BasisZ)) < 1e-7 &&
                                c.Origin.DistanceTo(p.Origin) <= Math.Min(DonVi.MmSangFt(2),Math.Min(Math.Min(c.Width,c.Height),Math.Min(p.Width,p.Height))*.05) && c.CoordinateSystem.BasisZ.DotProduct(p.CoordinateSystem.BasisZ)<-0.999999 &&
                                (Math.Abs(c.Width-p.Width)>DonVi.MmSangFt(.1)||Math.Abs(c.Height-p.Height)>DonVi.MmSangFt(.1)))
                            {
                                if (other.Pinned || other.GroupId!=ElementId.InvalidElementId ||
                                    dauMay.Any(x=>x.ong==other.Id&&x.dau==p.Id&&x.may==id&&x.cong==c.Id)) continue;
                                peers[other.Id]=TrangThaiOng.Doc(other);
                                dauMay.Add((id,c.Id,other.Id,p.Id,c.Origin,p.Origin,p.Width,p.Height));
                                continue;
                            }
                            if (p.ConnectorType != ConnectorType.End || !(p.Owner is FamilyInstance fi) ||
                                fi.Category?.Id != new ElementId(BuiltInCategory.OST_MechanicalEquipment) ||
                                p.Shape != ConnectorProfileType.Rectangular || !c.IsConnectedTo(p)) continue;
                            double tol = DonVi.MmSangFt(0.1);
                            if (Math.Abs(c.Width-p.Width)<=tol && Math.Abs(c.Height-p.Height)<=tol) continue;
                            dauMay.Add((id,c.Id,fi.Id,p.Id,c.Origin,p.Origin,p.Width,p.Height));
                        }
                    }
                }
                void NoiMay(bool noi)
                {
                    if (dauMay.Count == 0) return;
                    using (var tx = new Transaction(doc, noi ? "Nối lại đầu máy" : "Tách tạm đầu máy"))
                    {
                        tx.Start();
                        var opt = tx.GetFailureHandlingOptions();
                        opt.SetClearAfterRollback(true);
                        opt.SetFailuresPreprocessor(new BatLoiRevit(CanhBaoLaLoi));
                        tx.SetFailureHandlingOptions(opt);
                        foreach (var pair in dauMay)
                        {
                            var c = ((Duct)doc.GetElement(pair.ong)).ConnectorManager.Lookup(pair.dau);
                            var p = Peer(pair.may,pair.cong);
                            if (noi) c.ConnectTo(p);
                            else c.DisconnectFrom(p);
                        }
                        if (tx.Commit()!=TransactionStatus.Committed) throw new InvalidOperationException("Không giữ được đầu nối thiết bị.");
                    }
                }
                var banDau = ongSua.ToDictionary(id => id, id => TrangThaiOng.Doc(doc.GetElement(id)));
                NoiMay(false);
                var truoc = new Dictionary<ElementId, TrangThaiOng>();
                // đổi CẢ NHÓM một lần (Element.ChangeTypeId theo type đích): Revit dựng lại mô hình 1 lần / nhóm thay vì 1 lần / ống
                xong = GiaoDich.TheoLo(nc, "Đổi type ống", ongSua,
                    lamLo: lo =>
                    {
                        // ống bị Revit gộp / thay khi dựng lại phụ kiện ở lô trước: không đưa vào lệnh nhóm (ném "not found" cả lô) — KiemSau báo riêng
                        var con = lo.Where(id => doc.GetElement(id) != null).ToList();
                        foreach (var id in con) truoc[id] = TrangThaiOng.Doc(doc.GetElement(id));
                        foreach (var g in con.GroupBy(id => canDoi[id].TypeDich))
                        {
                            nc.KiemHuy();
                            Element.ChangeTypeId(doc, g.ToList(), typeTheoTen[g.Key]);
                        }
                    },
                    moTa: MoTa,
                    sauDungLai: id => { if (!truoc.TryGetValue(id, out var tt)) throw new InvalidOperationException(MAT_KHOI_MO_HINH); tt.KiemSau(doc.GetElement(id)); },
                    canhBaoLaLoi: CanhBaoLaLoi,
                    kiemSauLuu: id => truoc[id].SaiLech(doc.GetElement(id)));
                NoiMay(true);
                foreach(var peer in peers)
                {
                    var check = peer.Value.SaiLech(doc.GetElement(peer.Key));
                    if(check!=null)throw new InvalidOperationException(check+" ID "+peer.Key);
                }
                foreach (var pair in dauMay)
                {
                    var c = ((Duct)doc.GetElement(pair.ong)).ConnectorManager.Lookup(pair.dau);
                    var p = Peer(pair.may,pair.cong);
                    if (!c.IsConnectedTo(p) || c.Origin.DistanceTo(pair.a)>1e-7 || p.Origin.DistanceTo(pair.b)>1e-7 ||
                        Math.Abs(p.Width-pair.w)>1e-7 || Math.Abs(p.Height-pair.h)>1e-7)
                        throw new InvalidOperationException("Đầu nối thiết bị thay đổi tại ống " + pair.ong);
                    bc.CanKiem(peers.ContainsKey(pair.may) ? "Hai ống nối trực tiếp khác cỡ từ trước" : "Đầu ống và đầu máy khác kích thước từ trước", "Giữ nguyên kết nối hiện hữu. Kiểm tra lại quy cách.",
                        new[]{Compat.Id(pair.ong)}, new[]{Compat.Id(pair.may)}, chiKhiGiuThayDoi:true);
                }
                foreach (var id in ongSua)
                {
                    var reason = banDau[id].SaiLech(doc.GetElement(id));
                    if (reason != null) throw new InvalidOperationException(reason + " ID " + id);
                }
                foreach (var g in xong.GroupBy(id => canDoi[id].Dong.Kieu + " — " + canDoi[id].TypeDich))
                    bc.Xong("Đổi sang " + g.Key, g.Select(Compat.Id));
            }

            // 7) đổi phụ kiện (đổi type tại chỗ, cùng loại; rời kết nối → giữ nguyên phụ kiện đó + báo)
            if (pkSua.Count > 0)
            {
                nc.DoGio.Buoc("đổi phụ kiện");
                var ports=new Dictionary<ElementId,List<XYZ>>();var doiTac = new Dictionary<ElementId,string>();var noiTruoc = new Dictionary<ElementId, int>();
                pkSua=pkSua.OrderBy(id=>ConPorts(doc.GetElement(id))==null?0:1).ThenBy(id=>Compat.Id(pkDoi[id])).ToList();var rejected=new Dictionary<ElementId,(BatLoiRevit error,int version)>();var pkXong = GiaoDich.TheoLo(nc, "Đổi type phụ kiện", pkSua,
                    lamLo: lo =>
                    {
                        var con = lo.Where(id => doc.GetElement(id) is FamilyInstance).ToList();
                        foreach(var id in con)ports[id]=ConPorts(doc.GetElement(id));foreach(var id in con)doiTac[id]=DoiTac(doc.GetElement(id));foreach (var id in con) noiTruoc[id] = PhuKienTheoKieu.SoDauNoi((FamilyInstance)doc.GetElement(id));
                        foreach (var g in con.GroupBy(id => pkDoi[id]))
                        {
                            nc.KiemHuy();
                            if(con.Count==1)doc.GetElement(con[0]).ChangeTypeId(g.Key);else Element.ChangeTypeId(doc, g.ToList(), g.Key);
                        }
                    },
                    moTa: MoTa,
                    sauDungLai: id =>
                    {
                        var fi = doc.GetElement(id) as FamilyInstance;
                        if (fi == null || !noiTruoc.ContainsKey(id)) throw new InvalidOperationException(MAT_KHOI_MO_HINH);
                        if(!CungDau(ports[id],fi))throw new InvalidOperationException(MoveError);if (PhuKienTheoKieu.SoDauNoi(fi) < noiTruoc[id]) throw new InvalidOperationException(ROI_KET_NOI);
                    },
                    kiemSauLuu:id=>!CungDau(ports[id],doc.GetElement(id))?MoveError:doiTac.TryGetValue(id,out var peersFound)&&peersFound!=null&&DoiTac(doc.GetElement(id))==peersFound&&doc.GetElement(id).GetTypeId()==pkDoi[id]?null:SaiBanNoi, loToiDa: 24, thatBai:(id,bat,count)=>rejected[id]=(bat,count), canhBaoLaLoi: CanhBaoLaLoi);
                foreach (var g in pkXong.GroupBy(id =>
                {
                    var fi = (FamilyInstance)doc.GetElement(id);
                    return PhuKienTheoKieu.TenLoai(PhuKienTheoKieu.Loai(fi) ?? PartType.Undefined) + " → " + fi.Symbol.FamilyName + " : " + fi.Symbol.Name;
                }))
                    bc.Xong("Đổi " + g.Key, g.Select(Compat.Id));
                // phụ kiện Revit không cho đổi (tap rời / rời kết nối): thử lại riêng từng cái, không được thì đo + ghi lý do cụ thể (DoiKieuOng.Sua.cs)
                nc.DoGio.Buoc("thử lại + chẩn đoán");
                ThuLaiVaChanDoan(nc, pkDoi,rejected.Where(k=>k.Value.version==pkXong.Count).ToDictionary(k=>k.Key,k=>k.Value.error));
            }
            else if (!doiPhuKien && baoPhuKienNoi && xong.Count > 0)
            {
                // chế độ chỉ đổi ống: Revit không thay phụ kiện đã đặt khi đổi Duct Type → báo cút / tê / côn đang nối để anh xem
                var noi = xong.SelectMany(id => PhuKienNoi(doc.GetElement(id))).Distinct().ToList();
                if (noi.Count > 0)
                    bc.CanKiem(noi.Count + " phụ kiện nối với ống vừa đổi", "Còn family cũ — chạy lại có phụ kiện",
                        null, noi.Select(Compat.Id), chiKhiGiuThayDoi: true);
            }
            return khoaDuoc;
        }

        static readonly BuiltInCategory[] LoaiMangGio =
        {
            BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_FlexDuctCurves, BuiltInCategory.OST_DuctAccessory, BuiltInCategory.OST_DuctTerminal,
            BuiltInCategory.OST_DuctInsulations, BuiltInCategory.OST_DuctLinings, BuiltInCategory.OST_MechanicalEquipment,
        };

        /// <summary>Phụ kiện / ống mềm / phụ kiện ống / miệng gió / bảo ôn / thiết bị — phần mạng gió không phải ống thẳng (Chia đốt bỏ qua im lặng).</summary>
        static bool LaPhanTuMangGio(Element e)
            => !(e is Duct) && e.Category != null && LoaiMangGio.Any(c => e.Category.Id.Equals(new ElementId(c)));

        /// <summary>Phần tử đang chọn nhưng không thuộc lệnh: đăng ký đầu vào + báo Cần kiểm gộp theo loại (không để chúng biến mất khỏi báo cáo).</summary>
        static void BaoNgoaiPhamVi(NguCanh nc, List<Element> ngoai)
        {
            if (ngoai.Count == 0) return;
            var doc = nc.Doc;
            nc.BaoCao.DauVao(ngoai.Select(e => Compat.Id(e.Id)));
            foreach (var g in ngoai.GroupBy(e => LyDoNgoai(e, doc)))
                nc.BaoCao.CanKiem(g.Key.Item1 + " (" + g.Count() + ")", g.Key.Item2, g.Select(e => Compat.Id(e.Id)));
        }

        static Tuple<string, string> LyDoNgoai(Element e, Document doc)
        {
            var h = Hinh(e, doc);
            if (h == ConnectorProfileType.Round || h == ConnectorProfileType.Oval)
            {
                var hinh = h == ConnectorProfileType.Round ? HinhOng.Tron : HinhOng.Oval;
                var lyDo = DoiKieuOngLuat.QuyetDinh(hinh, 0, 0, null, new BangKieuOng(), _ => false).LyDo;
                return Tuple.Create(h == ConnectorProfileType.Round ? "Ống gió tròn" : "Ống gió oval", lyDo);
            }
            var cat = e.Category?.Name ?? e.GetType().Name;
            return Tuple.Create(cat, "Không phải ống gió chữ nhật");
        }

        /// <summary>
        /// Gợi ý type cho ống thuộc dòng chưa chọn type / ghi type dự án không có: 1 ứng viên → nêu tên; nhiều → LIỆT KÊ HẾT để anh chọn
        /// (trước đây nêu type đứng đầu ABC, vd "Radius Elbows / Taps_TDC" dù dự án còn "Tap_TDC Flanged"). Tính một lần cho mỗi kiểu.
        /// </summary>
        static string GoiY(QuyetDinhKieu q, IEnumerable<string> tenType, Dictionary<string, string> daTinh)
        {
            if (q.Dong == null || (q.KetLuan != KetLuanKieu.ChuaChonType && q.KetLuan != KetLuanKieu.DuAnKhongCoType)) return "";
            var kieu = q.Dong.Kieu ?? "";
            if (!daTinh.TryGetValue(kieu, out var cau)) daTinh[kieu] = cau = " · " + DoiKieuOngLuat.CauGoiYType(kieu, tenType);
            return cau;
        }

        static double Mm(Element e, BuiltInParameter bp)
        {
            var p = e.get_Parameter(bp);
            return p != null && p.HasValue ? DonVi.FtSangMm(p.AsDouble()) : double.NaN;
        }

        static string KichThuoc(Element e)
            => e == null ? "?" : Math.Round(Mm(e, BuiltInParameter.RBS_CURVE_WIDTH_PARAM)) + "x" + Math.Round(Mm(e, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM));

        /// <summary>Chỉ cút / tê / côn (OST_DuctFitting) đang nối — không lấy miệng gió, VAV, van… (đổi Duct Type không liên quan tới chúng).</summary>
        static IEnumerable<ElementId> PhuKienNoi(Element e)
        {
            if (!(e is MEPCurve c) || c.ConnectorManager == null) yield break;
            var catPhuKien = new ElementId(BuiltInCategory.OST_DuctFitting);
            foreach (Connector k in c.ConnectorManager.Connectors)
            {
                if (!k.IsConnected) continue;
                foreach (Connector r in k.AllRefs)
                    if (r.Owner is FamilyInstance fi && fi.Id != e.Id && fi.Category != null && fi.Category.Id.Equals(catPhuKien)) yield return fi.Id;
            }
        }

        static int SoDauNoi(Element e)
        {
            if (!(e is MEPCurve c) || c.ConnectorManager == null) return 0;
            int n = 0;
            foreach (Connector k in c.ConnectorManager.Connectors) if (k.IsConnected) n++;
            return n;
        }

        /// <summary>
        /// Trạng thái ống trước khi đổi type. Sau khi đổi (đã dựng lại mô hình): trả W/H như cũ; nếu đường tim lệch > 0,1 mm hoặc bớt đầu nối
        /// thì ống này KHÔNG đạt (ném) → GiaoDich tách ra, hoàn tác riêng nó và báo. KHÔNG tự kéo lại đường tim (có thể làm rời phụ kiện).
        /// </summary>
        static List<XYZ> ConPorts(Element e)
        {
            var fi=e as FamilyInstance;
            if(fi==null || PhuKienTheoKieu.Loai(fi)!=PartType.Transition)return null;
            return fi.MEPModel.ConnectorManager.Connectors.Cast<Connector>()
                .Where(c=>c.ConnectorType==ConnectorType.End&&c.IsConnected).Select(c=>c.Origin).ToList();
        }
        static bool CungDau(List<XYZ> before,Element e)
        {
            if(before==null)return true;
            var after=ConPorts(e);
            if(after==null||after.Count!=before.Count)return false;
            foreach(var p in before){
                int i=after.FindIndex(q=>p.DistanceTo(q)<=0.1/304.8);
                if(i<0)return false;
                after.RemoveAt(i);
            }
            return true;
        }
        const string MoveError="Côn mới làm dịch đầu ống — giữ nguyên côn cũ.";
        static string DoiTac(Element e)
        {
            var cm=(e as FamilyInstance)?.MEPModel?.ConnectorManager ?? (e as Duct)?.ConnectorManager;
            if(cm==null)return null;
            var ids=new List<long>();
            foreach(Connector c in cm.Connectors){
                if(c.ConnectorType==ConnectorType.Logical)continue;
                foreach(Connector p in c.AllRefs)
                    if(p.ConnectorType!=ConnectorType.Logical && p.Owner!=null && p.Owner.Id!=e.Id &&
                       (p.Owner is FamilyInstance || p.Owner is Duct) && c.IsConnectedTo(p))
                       ids.Add(Compat.Id(p.Owner.Id));
            }
            ids.Sort();return string.Join(",",ids);
        }
        const string SaiBanNoi="Đổi phụ kiện làm thay đổi phần tử đang nối — giữ nguyên.";
        sealed class TrangThaiOng
        {
            double _w, _h;
            XYZ _a, _b;
            int _noi; string _links;

            public static TrangThaiOng Doc(Element e)
            {
                var s = new TrangThaiOng
                {
                    _w = e.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM)?.AsDouble() ?? 0,
                    _h = e.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM)?.AsDouble() ?? 0,
                    _links=DoiTac(e),_noi = SoDauNoi(e),
                };
                if (e.Location is LocationCurve lc) { s._a = lc.Curve.GetEndPoint(0); s._b = lc.Curve.GetEndPoint(1); }
                return s;
            }

            public string SaiLech(Element e)
            {
                if (!(e is Duct d) || !(e.Location is LocationCurve lc) || _a == null)
                    return "Không còn đường tim ống sau khi lưu.";
                double tol = DonVi.MmSangFt(0.1);
                var a = lc.Curve.GetEndPoint(0);
                var b = lc.Curve.GetEndPoint(1);
                var da = a.DistanceTo(_a);
                var db = b.DistanceTo(_b);
                if (da > tol || db > tol)
                    return $"Sau lưu lệch đầu 1 {da*304.8:0.###} mm, đầu 2 {db*304.8:0.###} mm.";
                if (Math.Abs(d.Width-_w)>tol || Math.Abs(d.Height-_h)>tol)
                    return $"Sau lưu đổi cỡ {_w*304.8:0.##}×{_h*304.8:0.##} thành {d.Width*304.8:0.##}×{d.Height*304.8:0.##} mm.";
                if(DoiTac(e)!=_links)return SaiBanNoi;int n = SoDauNoi(e);
                return n < _noi ? $"Sau lưu giảm số đầu nối từ {_noi} còn {n}." : null;
            }
            public void KiemSau(Element e)
            {
                if (e == null) throw new InvalidOperationException(MAT_KHOI_MO_HINH);
                if (_a != null && e.Location is LocationCurve lc)
                {
                    double tol = DonVi.MmSangFt(0.1);
                    if (lc.Curve.GetEndPoint(0).DistanceTo(_a) > tol || lc.Curve.GetEndPoint(1).DistanceTo(_b) > tol)
                        throw new InvalidOperationException("Đổi type làm lệch tim ống");
                }
                if (SoDauNoi(e) < _noi) throw new InvalidOperationException("Đổi type làm rời phụ kiện");
                Dat(e, BuiltInParameter.RBS_CURVE_WIDTH_PARAM, _w);
                Dat(e, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM, _h);
            }

            static void Dat(Element e, BuiltInParameter bp, double ft)
            {
                var p = e.get_Parameter(bp);
                if (ft > 0 && p != null && !p.IsReadOnly && Math.Abs(p.AsDouble() - ft) > DonVi.MmSangFt(0.05)) p.Set(ft);
            }
        }
    }
}
