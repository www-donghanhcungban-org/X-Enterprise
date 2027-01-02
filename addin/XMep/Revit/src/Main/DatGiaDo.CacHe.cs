using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Plumbing;
using XMEP.Core.HinhHoc;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    /// <summary>
    /// ĐẶT GIÁ ĐỠ "CÁC HỆ" (anh 22/11, THIET_KE mục 3): vùng ỐNG NƯỚC (nhóm hệ theo chip: nước lạnh / giải nhiệt, cấp nước, thoát nước có dốc,
    /// PCCC, ống khác) và vùng MÁNG CÁP — ngang. Ống đơn → quang treo (gốc TÂM ống tại chỗ giá, theo dốc thật; Duong_kinh = Ø ngoài gồm bảo ôn;
    /// ty đo 1 tia tại tâm); máng đơn → giá V (gốc đáy máng, 2 ty đo thật). Nhiều ống / máng PHẲNG song song cùng level, cùng khoá nhóm (cùng nhóm
    /// hệ / cùng Service Type — anh bác dùng chung giá cho nhiều hệ), đáy lệch ít, khe nhỏ → giá V CHUNG (Core <see cref="NhomOng"/>: chia đoạn,
    /// thanh phủ mép ngoài cả nhóm; ống khác chen giữa → không gom); phần ngoài đoạn chung → giá đơn. Đứng / xiên dài, ống luồn dây → bước sau.
    /// Dùng chung với ống gió: nạp family, kết cấu, chỉ mục ống, giá đã có, đo ty, đặt (DatGiaDo.cs).
    /// </summary>
    public sealed partial class DatGiaDo
    {
        /// <summary>Một đoạn ống nước / máng đọc MỘT lần từ Revit → số mm chung cho phần còn lại của lệnh.</summary>
        sealed class DoanHe
        {
            public MEPCurve E;
            public bool LaMang;
            /// <summary>Nhóm hệ (ống nước) / MangCap.</summary>
            public LoaiGiaDo Nhom;
            /// <summary>Không nhận ra hệ (xếp Ống khác) — Cần kiểm.</summary>
            public bool ChuaNhanRa;
            /// <summary>Cỡ tra bảng: DN (ống) / bề rộng (máng).</summary>
            public double CoMm;
            /// <summary>Bề rộng / cao NGOÀI (ống: OD + 2 bảo ôn; máng: W / H).</summary>
            public double NgoaiMm, CaoMm, BaoOnMm;
            /// <summary>Máng: đáy thật − (tâm − H/2) đo bằng hộp bao (0 = đường định vị ở giữa tiết diện).</summary>
            public double LechDayMm;
            /// <summary>Khoá gom giá chung (nhóm hệ / Service Type) và khoá đi tuyến (lớp + nhóm + cỡ + bảo ôn).</summary>
            public string KhoaNhom, KhoaTuyen;
            /// <summary>XMEP_He: tên loại hệ (PipingSystemType) / Service Type (trống → tên type máng).</summary>
            public string He;
            /// <summary>Ống: tên kiểu ống + tên vật liệu ống — so mẫu Vật liệu của bảng (BangGiaDo.DongCho); máng: null.</summary>
            public string VatLieu;
        }

        /// <summary>Khung chuẩn của MỘT tuyến thẳng (chiều cố định X tăng rồi Y tăng — chạy lại vị trí không đổi), toạ độ dọc tuyến mm từ Dau.</summary>
        sealed class KhungHe
        {
            public TuyenThang T;
            /// <summary>Đoạn đầu tuyến: nhóm, cỡ, khoá (mọi đoạn cùng tuyến cùng khoá).</summary>
            public DoanHe D;
            public readonly List<long> OngTuyen = new List<long>(), Ong = new List<long>();
            public XYZ Dau, Truc, NgangH, N;
            public double Dai, GocQuay;
            public List<VungCam> Cam;
            public readonly List<Tuple<double, double, DoanHe>> Doan = new List<Tuple<double, double, DoanHe>>();
            public Level Lv;
            /// <summary>Đoạn (khung riêng, mm) đỡ bằng giá CHUNG → giá đơn chỉ rải phần ngoài.</summary>
            public readonly List<VungCam> DoanChung = new List<VungCam>();
            public bool CoGiaChungMoi;
            public int ChungNgoaiPhamVi;
            /// <summary>Trạm giá chung bỏ vì giá cũ chỉ đỡ CÁC ỐNG KHÁC của trạm — ống / máng này chưa có giá ở đó (soát 23/11 #2).</summary>
            public int ChungThieu;
            /// <summary>Trạm giá chung bỏ vì giá cũ của chính ống / máng này lệch cao độ.</summary>
            public int ChungLechCao;
            /// <summary>UniqueId mọi đoạn của tuyến (kể cả ngoài phạm vi chọn): khớp giá đã có theo XMEP_Ong — giá sau Chia đốt vẫn khớp.</summary>
            public HashSet<string> UidTuyen;
            public bool Phang => LuatGiaDoHe.Phang(Truc.Z);
            /// <summary>Nửa bề rộng ngoài (mm).</summary>
            public double R => D.NgoaiMm / 2;
            public DoanHe DoanTai(double s) => Doan.FirstOrDefault(x => s >= x.Item1 - 1 && s <= x.Item2 + 1)?.Item3 ?? D;
            /// <summary>Đáy ngoài (feet) của đoạn <paramref name="d"/> tại điểm trục <paramref name="p"/>.</summary>
            public static double DayTai(XYZ p, DoanHe d) => p.Z - (d.CaoMm / 2 - d.LechDayMm) * MM;
        }

        /// <summary>Việc của một tuyến: giá đơn của nó + giá chung nó mang (tuyến đầu của nhóm) — cùng một SubTransaction.</summary>
        sealed class ViecHe
        {
            public KhungHe K;
            public readonly List<GiaDat> Gia = new List<GiaDat>();
            public ElementId DaiDien;
            public string Co, KhongLam, KhongCan, CanKiemKhongGia;
            public int DaCo, NgoaiPhamVi;
            /// <summary>Có giá cũ của tuyến lệch cao độ — không báo "Đã có giá".</summary>
            public bool LechCao;
            /// <summary>Cần kiểm của tuyến / nhóm: (câu, ống trong phạm vi được nêu).</summary>
            public readonly List<Tuple<string, IEnumerable<long>>> CanKiemTuyen = new List<Tuple<string, IEnumerable<long>>>();
            public List<long> Ong => K.Ong;
        }

        const string DoChung = "Đỡ bằng giá V chung";

        void ChayCacHe(NguCanh nc, View view, bool caView, BangGiaDo bang, VungGiaDo vung, List<LoaiGiaDo> nhomOng, PhanGiaDo phan = PhanGiaDo.CaHai)
        {
            var doc = nc.Doc;
            var bc = nc.BaoCao;
            bool mang = vung == VungGiaDo.MangCap;
            string ten = mang ? "máng cáp" : "ống nước", tenNgan = mang ? "máng" : "ống";

            // 1) gom đối tượng của vùng
            nc.DoGio.Buoc("chọn");
            List<Element> ds;
            var ngoai = new List<Element>();
            if (_ongDaXem != null) ds = _ongDaXem.Select(doc.GetElement).Where(e => mang ? e is CableTray : e is Pipe).ToList();
            else if (caView)
            {
                if (view == null || view.IsTemplate || view is ViewSheet || view is ViewSchedule)
                {
                    bc.KhongCoGiDeLam("View này không phải mặt bằng / mặt cắt / 3D");
                    return;
                }
                ds = mang
                    ? new FilteredElementCollector(doc, view.Id).OfClass(typeof(CableTray)).ToElements().Concat(new FilteredElementCollector(doc, view.Id).OfClass(typeof(Conduit)).ToElements()).ToList()
                    : new FilteredElementCollector(doc, view.Id).OfClass(typeof(Pipe)).ToElements().ToList();
            }
            else ds = nc.DangChonHoacQuet(e => mang ? e is CableTray || e is Conduit : e is Pipe, "Chọn " + ten + " cần đặt giá", out ngoai);

            // đọc mỗi đoạn MỘT lần: nhóm hệ (nhớ theo loại hệ + tên hệ), cỡ, bảo ôn (một lần quét bảo ôn cả dự án), khoá
            var baoOn = mang ? new Dictionary<long, double>() : BaoOnOng(doc);
            var heDaDoc = new Dictionary<string, Tuple<LoaiGiaDo?, string>>();
            var vlDaDoc = new Dictionary<string, string>();
            var daDoc = new Dictionary<long, DoanHe>();
            DoanHe DocDoan(MEPCurve e)
            {
                long id = Compat.Id(e.Id);
                if (!daDoc.TryGetValue(id, out var d)) daDoc[id] = d = e is CableTray ct ? DocMang(ct) : DocOng(doc, (Pipe)e, baoOn, heDaDoc, vlDaDoc);
                return d;
            }

            // chip nhóm hệ: nhóm tắt — cả view không nhận vào, không báo (THIET_KE 3.1); tự chọn mà chọn trúng → báo giữ nguyên
            var nhomBat = new HashSet<LoaiGiaDo>((nhomOng ?? new List<LoaiGiaDo>()).Where(NhomHe.LaOngNuoc));
            if (nhomBat.Count == 0) nhomBat.UnionWith(NhomHe.OngNuoc);
            var vao = new List<Element>();
            var tat = new List<Pipe>();
            foreach (var e in ds)
            {
                if (!mang && e is Pipe p && !nhomBat.Contains(DocDoan(p).Nhom))
                {
                    if (!caView) tat.Add(p);
                    continue;
                }
                vao.Add(e);
            }
            // ống / máng của nhóm đang bật nhận vào SAU khi phân loại — chỉ PHẦN đang chạy (KetPhan)
            bc.DauVao(tat.Cast<Element>().Concat(ngoai).Select(e => Compat.Id(e.Id)));
            if (ngoai.Count > 0)
                bc.KhongLam(ngoai.Count + " phần tử không phải " + ten, "Vùng " + (mang ? "Máng cáp" : "Ống nước") + " chỉ đặt giá cho " + ten + " — giữ nguyên", ngoai.Select(e => Compat.Id(e.Id)));
            foreach (var g in tat.GroupBy(p => DocDoan(p).Nhom))
                bc.KhongLam(g.Count() + " ống " + NhomHe.Ten(g.Key), "Nhóm hệ đang tắt — giữ nguyên", g.Select(p => Compat.Id(p.Id)));
            if (vao.Count == 0)
            {
                if (ngoai.Count == 0 && tat.Count == 0)
                    bc.KhongCoGiDeLam(!caView ? "Không chọn được " + ten + " nào." : mang ? "View không có máng cáp nào đang hiện." : "View không có ống nước nào thuộc nhóm hệ đang chọn.");
                return;
            }

            // 2) phân loại: ngang (dốc ≤ bảng) làm; ĐỨNG → khung V trên sàn (DatGiaDo.OngDung.cs); xiên ngắn = ống bên đỡ; xiên dài, ống luồn,
            // không thẳng: báo
            nc.DoGio.Buoc("phân loại");
            var luon = new List<long>();
            var cong = new List<long>();
            var nganXien = new List<long>();
            var dungXien = new List<long>();
            var chuaRa = new List<long>();
            var dung = new List<MEPCurve>();
            var ngang = new List<MEPCurve>();
            foreach (var e in vao)
            {
                long id = Compat.Id(e.Id);
                if (e is Conduit) { luon.Add(id); continue; }
                var m = (MEPCurve)e;
                if (!(m.Location is LocationCurve lc) || !(lc.Curve is Line ln)) { cong.Add(id); continue; }
                if (Math.Abs(ln.Direction.Z) > 0.98)
                {
                    // ống đứng hệ chưa nhận ra: vẫn báo (khoảng ê ke theo dòng thép có thể sai với ống nhựa)
                    if (!mang && DocDoan(m).ChuaNhanRa) chuaRa.Add(id);
                    dung.Add(m);
                    continue;
                }
                var kd = LuatGiaDoHe.XetDoc(ln.Direction.Z, ln.Length / MM, bang.DocToiDaPhanTram);
                if (kd == KieuDoc.NganDungXien) { nganXien.Add(id); continue; }
                if (kd == KieuDoc.DungXien) { dungXien.Add(id); continue; }
                if (DocDoan(m).ChuaNhanRa) chuaRa.Add(id);
                ngang.Add(m);
            }
            var idDung = new HashSet<long>(dung.Select(e => Compat.Id(e.Id)));
            // ống đứng CẤP / THOÁT nước (ống nhựa thường gặp): ê ke không thưa hơn giá NGANG cùng hệ + cỡ (anh 23/11 bỏ cột vật liệu — PP-R / uPVC
            // đứng theo dòng ê ke thép là quá thưa); ống thép (nước lạnh, PCCC, khác) giữ khoảng dòng ê ke (đứng ≤ 4,5 m mỗi sàn)
            Func<MEPCurve, double> khoangNgang = mang ? (Func<MEPCurve, double>)null
                : e =>
                {
                    // cấp nước (PP-R: đứng = ngang, Firat) 1 × khoảng ngang; thoát nước (uPVC: đứng 1,2–2,0 m ≈ 2 × ngang, BS EN 12056 / FloPlast) 2 ×
                    var dh = DocDoan(e);
                    double kn = dh.Nhom == LoaiGiaDo.OngCapNuoc || dh.Nhom == LoaiGiaDo.OngThoatNuoc ? bang.DongCho(dh.Nhom, dh.CoMm, null)?.KhoangMaxMm ?? 0 : 0;
                    return dh.Nhom == LoaiGiaDo.OngThoatNuoc ? 2 * kn : kn;
                };
            void DatDung() => DatOngDung(nc, bang, vung, dung, e => DocDoan(e).He, e => baoOn.TryGetValue(Compat.Id(e.Id), out var bo) ? bo : 0,
                mang ? null : (Func<MEPCurve, Tuple<double, string>>)(e => CoEkeOng(DocDoan(e), bang)), khoangNgang);
            // ĐẦU VÀO THEO PHẦN (anh chạy thật 23/11: phần kia vẫn nhận vào → "Lỗi tool") — phần kia: Cả view 1 dòng thông tin, Tự chọn 1 dòng Không làm
            KetPhan(bc, phan, caView, ten, idDung.ToList(), vao.Select(e => Compat.Id(e.Id)).ToList(), out var conPhan);
            if (phan == PhanGiaDo.Dung)
            {
                var chuaRaDung = chuaRa.Where(idDung.Contains).ToList();
                if (chuaRaDung.Count > 0) bc.CanKiem(chuaRaDung.Count + " ống chưa nhận ra hệ", "Xếp nhóm Ống khác — anh xem hệ", chuaRaDung);
                if (dung.Count == 0)
                {
                    if (caView) bc.KhongCoGiDeLam("View không có " + ten + " đứng nào đang hiện — phần Đứng chỉ đặt khung / ê ke " + ten + " đứng.");
                    return;
                }
                DatDung();
                return;
            }
            if (luon.Count > 0) bc.KhongLam(luon.Count + " ống luồn dây", "Làm ở bước sau", luon);
            if (cong.Count > 0) bc.KhongLam(cong.Count + " " + ten + " không thẳng", "Không đọc được trục", cong);
            if (dungXien.Count > 0) bc.KhongLam(dungXien.Count + " " + ten + " xiên", "Làm ở bước sau", dungXien);
            if (nganXien.Count > 0) bc.Xong(mang ? "Máng xiên ngắn — máng bên đỡ" : "Ống xiên ngắn — ống bên đỡ", nganXien);
            var chuaRaBao = phan == PhanGiaDo.Ngang ? chuaRa.Where(id => !idDung.Contains(id)).ToList() : chuaRa;
            if (chuaRaBao.Count > 0) bc.CanKiem(chuaRaBao.Count + " ống chưa nhận ra hệ", "Xếp nhóm Ống khác — anh xem hệ", chuaRaBao);
            if (dung.Count > 0 && phan != PhanGiaDo.Ngang) DatDung();
            if (!conPhan)
            {
                if (caView) bc.KhongCoGiDeLam("View chỉ có " + ten + " đứng — chọn phần Đứng để đặt khung / ê ke.");
                return;
            }
            nc.DoGio.Ghi(mang ? "máng ngang" : "ống ngang", ngang.Count);
            if (ngang.Count == 0) return;
            var trongPhamVi = new HashSet<long>(ngang.Select(o => Compat.Id(o.Id)));

            // 3) tuyến thẳng: qua mối nối + tê cùng cỡ, dừng ở van / co / côn… (Khung\TuyenThang); dò lỗi → theo từng đoạn + Cần kiểm
            nc.DoGio.Buoc("dò tuyến");
            var daXet = new HashSet<long>(nganXien.Concat(dungXien).Concat(cong).Concat(dung.Select(e => Compat.Id(e.Id))));   // không đi vào đoạn đứng / xiên / cong
            string KhoaTuyen(MEPCurve e) => (mang ? e is CableTray : e is Pipe) ? DocDoan(e).KhoaTuyen : null;
            var tuyen = new List<TuyenThang>();
            var loiTuyen = new List<long>();
            var dai0 = new List<long>();
            int dem = 0;
            foreach (var m in ngang)
            {
                if (++dem % 500 == 0) nc.KiemHuy();
                long id = Compat.Id(m.Id);
                if (daXet.Contains(id)) continue;
                TuyenThang t = null;
                var truoc = new HashSet<long>(daXet);
                try { t = TuyenThang.Do(m, daXet, KhoaTuyen, bang.NeMoiMm); }
                catch (Exception ex) when (!(ex is HuyLenhException) && !(ex is OutOfMemoryException))
                {
                    // dò hỏng giữa chừng: trả các đoạn bộ dò đã đánh dấu (chúng được xét lại), đoạn này đặt riêng + báo
                    daXet.Clear();
                    daXet.UnionWith(truoc);
                    t = null;
                    loiTuyen.Add(id);
                    NhatKy.Loi("Đặt giá " + ten + ": dò tuyến " + id + " (đặt theo từng đoạn)", ex);
                }
                if (t == null) t = TuyenThang.MotDoan(m, bang.NeMoiMm);
                daXet.Add(id);
                if (t == null) { dai0.Add(id); continue; }
                tuyen.Add(t);
            }
            nc.DoGio.Ghi("tuyến", tuyen.Count);
            nc.DoGio.Ghi("mối / tê / tap", tuyen.Sum(t => t.SoMoi) + "/" + tuyen.Sum(t => t.SoTe) + "/" + tuyen.Sum(t => t.SoTap));
            if (loiTuyen.Count > 0) bc.CanKiem(loiTuyen.Count + " " + ten, "Dò tuyến lỗi — đặt giá theo từng đoạn", loiTuyen);
            if (dai0.Count > 0) bc.KhongLam(dai0.Count + " " + ten + " dài 0", "Không đọc được trục", dai0);
            if (tuyen.Count == 0) return;

            // 4) family (nạp nếu thiếu — đã báo ở hộp thoại; bản cũ → nạp đè + 1 dòng báo)
            nc.DoGio.Buoc("nạp family");
            NapFamily(nc, HoNgang(vung).Where(h => BangDung(bang, h)).ToList());
            var sym = TimType(doc);

            // 5) kết cấu + chỉ mục mọi ống / máng (cả file link) + tường
            nc.DoGio.Buoc("đọc kết cấu");
            DocKetCau(nc, tuyen.SelectMany(t => t.Ong.Select(o => o.Id)), bang, out var kho, out var ongKhac, out var tuong);

            // 6) giá đã có (mọi nhóm giá các hệ + family giá riêng của bảng) kèm ống nó đỡ (XMEP_Ong) → chạy lại không đặt trùng, khớp giá theo ống
            nc.DoGio.Buoc("giá đã có");
            var daCo = GiaDaCoOng(doc, bang);
            nc.DoGio.Ghi("giá đã có", daCo.Count);

            // 7) khung từng tuyến → giá CHUNG (nhiều ống / máng song song) → giá ĐƠN phần còn lại
            nc.DoGio.Buoc("tính vị trí");
            var khung = tuyen.Select(t => DungKhungHe(t, DocDoan, trongPhamVi)).ToList();
            var viec = new Dictionary<KhungHe, ViecHe>();
            foreach (var k in khung) viec[k] = new ViecHe { K = k, DaiDien = k.T.Ong[0].Id, Co = TenCo(k.D) };
            nc.DoGio.Ghi("máng lệch đáy (hộp bao)", daDoc.Values.Count(d => d.LechDayMm != 0));
            var moiDon = new List<XYZ>();
            var moiChung = new List<XYZ>();
            var canKiemChung = new List<Tuple<string, List<long>>>();
            int soChung = KeHoachChung(khung, viec, bang, sym, kho, ongKhac, tuong, daCo, moiChung, trongPhamVi, mang, canKiemChung);
            nc.DoGio.Ghi("giá chung", soChung);
            foreach (var k in khung) KeHoachDon(k, viec[k], bang, sym, kho, ongKhac, tuong, daCo, moiDon, trongPhamVi, mang);
            var tatCa = viec.Values.ToList();
            int ngoaiPv = tatCa.Sum(v => v.NgoaiPhamVi);
            if (ngoaiPv > 0) nc.DoGio.Ghi("vị trí trên " + tenNgan + " ngoài phạm vi (bỏ)", ngoaiPv);
            // ty ngoài M6–M16 (bảng lưu trước luật anh 22/11 19:30) → 1 dòng Cần kiểm
            BaoTyLa(bc, tatCa.SelectMany(v => v.Gia));
            nc.DoGio.Ghi("bộ số đo", tatCa.SelectMany(v => v.Gia).Select(g => Compat.Id(g.Sym.Id) + "|" + g.ThanhMm + "|" + g.TyMm + "|" + g.DkTyMm + "|" + (g.Tron ? g.DuongKinhMm : 0)).Distinct().Count());
            nc.DoGio.Ghi("bước ty", bang.TyLamTronMm);

            // 8) đặt: mỗi tuyến một SubTransaction (giá đơn + giá chung nó mang; tuyến hỏng chỉ hoàn tác phần của nó)
            nc.DoGio.Buoc("đặt");
            var coGia = tatCa.Where(v => v.Gia.Count > 0).ToList();
            var theoId = coGia.ToDictionary(v => Compat.Id(v.DaiDien));
            var boi = new BoiDat(nc.DoGio);
            var xong = coGia.Count == 0 ? new List<ElementId>()
                : GiaoDich.TungPhanTuRieng(nc, "Đặt giá đỡ " + ten, coGia.Select(v => v.DaiDien).ToList(),
                    id => Dat(doc, theoId[Compat.Id(id)].Gia, boi),
                    id => "Tuyến " + ten + (theoId.TryGetValue(Compat.Id(id), out var vt) ? " " + vt.Co : ""), loToiDa: 40);
            nc.DoGio.Buoc("báo cáo");

            // 9) báo cáo gọn: cùng loại / cùng lý do một dòng, tiêu đề là phần tử gì, không Id (anh 21/11)
            var daXong = new HashSet<long>(xong.Select(Compat.Id));
            bool Ok(ViecHe v) => daXong.Contains(Compat.Id(v.DaiDien));
            var moi = coGia.Where(Ok).SelectMany(v => v.Gia.Select(g => Tuple.Create(v, g))).Where(x => x.Item2.Moi != null).ToList();
            foreach (var g in moi.Where(x => !x.Item2.Chung).GroupBy(x => x.Item2.Nhan))
            {
                var gia = g.Select(x => Compat.Id(x.Item2.Moi)).ToList();
                bc.Xong("Đặt " + gia.Count + " " + g.Key, g.Select(x => x.Item1).Distinct().SelectMany(v => v.Ong), gia);
            }
            var phuChung = new HashSet<long>();
            foreach (var g in moi.Where(x => x.Item2.Chung).GroupBy(x => x.Item2.Nhan))
            {
                var gia = g.Select(x => Compat.Id(x.Item2.Moi)).ToList();
                var ong = g.SelectMany(x => x.Item2.OngNhom).Where(trongPhamVi.Contains).Distinct().ToList();
                phuChung.UnionWith(ong);
                int soTram = g.SelectMany(x => x.Item2.OngChung).Distinct().Count();
                bc.Xong("Đặt " + gia.Count + " " + g.Key + " (" + soTram + " " + tenNgan + ")", ong, gia);
            }
            // tuyến hỏng: ống của tuyến + ống cùng giá chung nó mang nhận ĐÚNG lý do khung ghi cho ống đại diện
            foreach (var g in coGia.Where(v => !Ok(v)).GroupBy(v => LyDoHong(bc, v.DaiDien)))
            {
                var hong = g.SelectMany(v => v.Ong.Where(i => i != Compat.Id(v.DaiDien))
                    .Concat(v.Gia.Where(x => x.Chung).SelectMany(x => x.OngNhom).Where(trongPhamVi.Contains))).Distinct().ToList();
                if (hong.Count > 0) bc.KhongLam(hong.Count + " " + ten + " cùng tuyến / giá chung", g.Key, hong);
            }
            foreach (var g in moi.Where(x => x.Item2.CanKiem != null).GroupBy(x => x.Item2.CanKiem))
                bc.CanKiem(g.Count() + " giá", g.Key, g.SelectMany(x => x.Item2.Chung ? x.Item2.OngChung : new List<long> { x.Item2.OngId }).Where(trongPhamVi.Contains).Distinct(),
                    g.Select(x => Compat.Id(x.Item2.Moi)));
            var dem2 = moi.Where(x => x.Item2.Chung && LuatGiaDoHe.CanDem(x.Item2.ChenhDemMm)).ToList();
            if (dem2.Count > 0)
                bc.CanKiem(dem2.Count + " giá chung có " + tenNgan + " cần đệm", "Chênh đáy tới " + Math.Round(dem2.Max(x => x.Item2.ChenhDemMm)) + " mm — kê đệm",
                    dem2.SelectMany(x => x.Item2.OngChung).Where(trongPhamVi.Contains).Distinct(), dem2.Select(x => Compat.Id(x.Item2.Moi)));
            foreach (var g in tatCa.Where(v => v.Gia.Count == 0 || Ok(v)).SelectMany(v => v.CanKiemTuyen.Select(c => Tuple.Create(v, c))).GroupBy(x => x.Item2.Item1))
                bc.CanKiem(g.Select(x => x.Item1).Distinct().Count() + " tuyến", g.Key, g.SelectMany(x => x.Item2.Item2).Where(trongPhamVi.Contains).Distinct(),
                    g.Select(x => x.Item1).Distinct().Where(Ok).SelectMany(v => v.Gia).Where(x => x.Moi != null).Select(x => Compat.Id(x.Moi)));
            foreach (var g in canKiemChung.GroupBy(x => x.Item1))
            {
                var ids = g.SelectMany(x => x.Item2).Distinct().ToList();
                bc.CanKiem(ids.Count + " " + ten, g.Key, ids);
            }
            // giá đơn không làm được (bảng / family) — kể cả tuyến có giá chung (phần ngoài đoạn chung vẫn thiếu giá)
            foreach (var g in tatCa.Where(v => v.KhongLam != null).GroupBy(v => v.KhongLam))
                bc.KhongLam(g.Sum(v => v.Ong.Count) + " " + ten, g.Key, g.SelectMany(v => v.Ong));
            foreach (var g in tatCa.Where(v => v.KhongLam == null && v.CanKiemKhongGia != null).GroupBy(v => v.CanKiemKhongGia))
                bc.CanKiem(g.Sum(v => v.Ong.Count) + " " + ten + " không có giá", g.Key, g.SelectMany(v => v.Ong));
            var khongGia = tatCa.Where(v => v.Gia.Count == 0 && v.KhongLam == null && v.CanKiemKhongGia == null).ToList();
            foreach (var g in khongGia.Where(v => v.KhongCan != null).GroupBy(v => v.KhongCan))
            {
                // ống đỡ bằng giá chung tuyến khác mang: đã nêu ở dòng "Đặt … giá V chung" — chỉ ghi ống chưa được nêu
                var ids = g.SelectMany(v => v.Ong).Where(i => g.Key != DoChung || !phuChung.Contains(i)).ToList();
                if (ids.Count > 0) bc.Xong(g.Key, ids);
            }
            // giá cũ chỉ đỡ ống bên cạnh ở đoạn chung (soát 23/11 #2): đã báo Cần kiểm — không "Đã có giá"
            var chiDaCo = khongGia.Where(v => v.KhongCan == null && v.K.ChungThieu == 0 && !v.LechCao).ToList();
            if (chiDaCo.Count > 0) bc.Xong("Đã có giá — giữ nguyên", chiDaCo.SelectMany(v => v.Ong));
            BaoBoiDat(doc, bc, boi);
        }

        /// <summary>
        /// Khoá tra dòng Ê ke tường của ống nước đứng: DN + chuỗi vật liệu (tên kiểu ống + vật liệu). Thoát nước không khớp mẫu vật liệu nào của dòng
        /// Ê ke → coi uPVC (như bảng ngang: dòng thoát nước không ghi vật liệu là uPVC).
        /// </summary>
        static Tuple<double, string> CoEkeOng(DoanHe d, BangGiaDo bang)
        {
            string vl = d.VatLieu ?? "";
            if (d.Nhom == LoaiGiaDo.OngThoatNuoc && !bang.Dong.Any(x => x != null && x.Loai == LoaiGiaDo.EkeTuong && VatLieuGiaDo.Khop(x.VatLieu, vl)))
                vl += " " + BangGiaDoHe.MauPVC;
            return Tuple.Create(d.CoMm, vl);
        }

        /// <summary>Bề dày bảo ôn lớn nhất (mm) theo ống chủ — MỘT lần quét bảo ôn ống cả dự án (thay vì hỏi từng ống: PCCC hàng nghìn ống).</summary>
        static Dictionary<long, double> BaoOnOng(Document doc)
        {
            var d = new Dictionary<long, double>();
            foreach (var i in new FilteredElementCollector(doc).OfClass(typeof(PipeInsulation)).Cast<PipeInsulation>())
            {
                long h = Compat.Id(i.HostElementId);
                double t = i.Thickness / MM;
                if (!d.TryGetValue(h, out var cu) || t > cu) d[h] = t;
            }
            return d;
        }

        /// <summary>
        /// Chuỗi VẬT LIỆU của ống để so mẫu cột Vật liệu của bảng (Core VatLieuGiaDo): tên kiểu ống (PipeType, vd "PPR_Tien Phong - PN10") + tên vật liệu
        /// đoạn ống (RBS_PIPE_MATERIAL_PARAM → Material). Nhớ theo (kiểu ống, vật liệu) — PCCC hàng nghìn ống chỉ đọc vài lần.
        /// </summary>
        static string VatLieuOng(Document doc, Pipe p, Dictionary<string, string> daDoc)
        {
            var pv = p.get_Parameter(BuiltInParameter.RBS_PIPE_MATERIAL_PARAM);
            var idVl = pv != null && pv.StorageType == StorageType.ElementId ? pv.AsElementId() : ElementId.InvalidElementId;
            string chuVl = idVl == ElementId.InvalidElementId ? pv?.AsValueString() ?? "" : null;
            string khoa = Compat.Id(p.GetTypeId()) + "|" + Compat.Id(idVl) + "|" + chuVl;
            if (daDoc.TryGetValue(khoa, out var s)) return s;
            string tenVl = chuVl ?? (doc.GetElement(idVl) as Material)?.Name ?? "";
            daDoc[khoa] = s = ((doc.GetElement(p.GetTypeId())?.Name ?? "") + " " + tenVl).Trim();
            return s;
        }

        /// <summary>
        /// Ống nước: DN (RBS_PIPE_DIAMETER_PARAM), OD (0 → DN), bảo ôn = max(tham số "Insulation Thickness", bảo ôn gắn ống) → Ø ngoài = OD + 2·bảo ôn;
        /// nhóm hệ = Core NhomHe.NhanDien(phân loại hệ, tên hệ, tên loại hệ, viết tắt) ?? Ống khác (+ cờ chưa nhận ra); XMEP_He = tên loại hệ; vật liệu
        /// (<see cref="VatLieuOng"/>). Khoá tuyến gồm vật liệu: đổi vật liệu giữa tuyến (PPR nối thép) là tách tuyến — khoảng giá khác nhau.
        /// </summary>
        static DoanHe DocOng(Document doc, Pipe p, Dictionary<long, double> baoOn, Dictionary<string, Tuple<LoaiGiaDo?, string>> heDaDoc,
            Dictionary<string, string> vlDaDoc)
        {
            double dn = (p.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)?.AsDouble() ?? 0) / MM;
            double od = (p.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() ?? 0) / MM;
            if (!(od > 0)) od = dn;
            double ins = Math.Max(0, (p.get_Parameter(BuiltInParameter.RBS_REFERENCE_INSULATION_THICKNESS)?.AsDouble() ?? 0) / MM);
            if (baoOn.TryGetValue(Compat.Id(p.Id), out var t)) ins = Math.Max(ins, t);
            var thamSoHe = p.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
            var heId = thamSoHe?.AsElementId() ?? ElementId.InvalidElementId;
            string tenHe = p.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)?.AsString() ?? "";
            string khoa = Compat.Id(heId) + "|" + tenHe;
            if (!heDaDoc.TryGetValue(khoa, out var nh))
            {
                var loaiHe = doc.GetElement(heId) as PipingSystemType;
                var nhom = NhomHe.NhanDien(loaiHe?.SystemClassification.ToString() ?? "", tenHe, loaiHe?.Name, loaiHe?.Abbreviation);
                heDaDoc[khoa] = nh = Tuple.Create(nhom, loaiHe?.Name ?? thamSoHe?.AsValueString() ?? "");
            }
            var n = nh.Item1 ?? LoaiGiaDo.OngNuocKhac;
            double ngoai = od + 2 * ins;
            var vl = VatLieuOng(doc, p, vlDaDoc);
            return new DoanHe
            {
                E = p, Nhom = n, ChuaNhanRa = nh.Item1 == null, CoMm = dn, NgoaiMm = ngoai, CaoMm = ngoai, BaoOnMm = ins, VatLieu = vl,
                KhoaNhom = LuatGiaDoHe.KhoaNhom(n), He = nh.Item2,
                KhoaTuyen = "P|" + n + "|" + Math.Round(dn) + "|" + Math.Round(ins) + "|" + VatLieuGiaDo.ChuanHoa(vl),
            };
        }

        /// <summary>
        /// Máng cáp: W / H (RBS_CABLETRAY_WIDTH / HEIGHT), khoá nhóm = Service Type (trống = chung). Đáy = tâm − H/2, KIỂM bằng hộp bao (máng ngang):
        /// lệch &gt; 2 mm thì lấy đáy theo hộp bao (đường định vị không ở giữa tiết diện).
        /// </summary>
        static DoanHe DocMang(CableTray m)
        {
            double w = (m.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)?.AsDouble() ?? 0) / MM;
            double h = (m.get_Parameter(BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM)?.AsDouble() ?? 0) / MM;
            string dv = (m.get_Parameter(BuiltInParameter.RBS_CTC_SERVICE_TYPE)?.AsString() ?? "").Trim();
            double lech = 0;
            if (m.Location is LocationCurve lc && lc.Curve is Line ln && Math.Abs(ln.Direction.Z) < 0.001)
            {
                var bb = m.get_BoundingBox(null);
                if (bb != null)
                {
                    double l = (bb.Min.Z - (Math.Min(ln.GetEndPoint(0).Z, ln.GetEndPoint(1).Z) - h / 2 * MM)) / MM;
                    if (Math.Abs(l) > 2 && Math.Abs(l) < h) lech = l;
                }
            }
            return new DoanHe
            {
                E = m, LaMang = true, Nhom = LoaiGiaDo.MangCap, CoMm = w, NgoaiMm = w, CaoMm = h, LechDayMm = lech,
                KhoaNhom = LuatGiaDoHe.KhoaMang(dv), KhoaTuyen = "M|" + dv + "|" + Math.Round(w) + "x" + Math.Round(h),
                He = dv.Length > 0 ? dv : m.Document.GetElement(m.GetTypeId())?.Name ?? "Máng cáp",
            };
        }

        static string TenCo(DoanHe d) => d.LaMang ? Math.Round(d.CoMm) + "x" + Math.Round(d.CaoMm) : "DN" + Math.Round(d.CoMm);

        /// <summary>
        /// Câu Cần kiểm của luật rải bỏ con số khoảng ("vượt 600 mm" → "vượt khoảng tối đa"): ống nhựa mỗi cỡ một khoảng, giữ số thì báo cáo tách gần chục
        /// dòng cùng một lý do (thử dự án thử 22/11 20:07) — anh: cùng lý do gộp MỘT dòng.
        /// </summary>
        static string GonKhoang(string s)
            => System.Text.RegularExpressions.Regex.Replace(s ?? "", @"(vượt|>)\s*\d+\s*mm", "$1 khoảng tối đa của bảng");

        /// <summary>Điểm trên trục (đường định vị, theo dốc thật) của <paramref name="e"/> có hình chiếu mặt bằng gần <paramref name="p"/> nhất; trục không đọc được → p.</summary>
        static XYZ TrenTruc(MEPCurve e, XYZ p)
        {
            if (!(e.Location is LocationCurve lc) || !(lc.Curve is Line ln)) return p;
            XYZ a = ln.GetEndPoint(0), v = ln.GetEndPoint(1) - a;
            double vv = v.X * v.X + v.Y * v.Y;
            if (vv < 1e-12) return p;
            return a + v * (((p.X - a.X) * v.X + (p.Y - a.Y) * v.Y) / vv);
        }

        /// <summary>Khung chuẩn: chiều CỐ ĐỊNH (X tăng, rồi Y tăng) → vị trí giá không đổi theo đoạn được dò trước (chạy lại không lệch, không trùng).</summary>
        static KhungHe DungKhungHe(TuyenThang t, Func<MEPCurve, DoanHe> docDoan, HashSet<long> trongPhamVi)
        {
            var k = new KhungHe { T = t, D = docDoan(t.Ong[0]), Lv = t.Ong[0].ReferenceLevel };
            k.OngTuyen.AddRange(t.Ong.Select(o => Compat.Id(o.Id)));
            k.UidTuyen = new HashSet<string>(t.Ong.Select(o => o.UniqueId), StringComparer.Ordinal);
            k.Ong.AddRange(k.OngTuyen.Where(trongPhamVi.Contains));
            XYZ dau = t.Dau, truc = t.Truc;
            double dai = t.DaiMm;
            var cam = t.Cam.ToList();
            var doan = t.Doan.ToList();
            if (truc.X < -1e-9 || (Math.Abs(truc.X) <= 1e-9 && truc.Y < 0))
            {
                dau = dau + truc * (dai * MM);
                truc = truc.Negate();
                cam = cam.Select(c => new VungCam(dai - c.DenMm, dai - c.TuMm)).ToList();
                doan = doan.Select(x => Tuple.Create(dai - x.Item2, dai - x.Item1, x.Item3)).OrderBy(x => x.Item1).ToList();
            }
            k.Dau = dau;
            k.Truc = truc;
            k.Dai = dai;
            k.Cam = cam;
            var ngangH = new XYZ(truc.X, truc.Y, 0);
            k.NgangH = ngangH.GetLength() > 1e-9 ? ngangH.Normalize() : XYZ.BasisX;
            k.N = new XYZ(-k.NgangH.Y, k.NgangH.X, 0);
            // thanh (trục X family) ⊥ tuyến; quang treo: vòng ⊥ ống (như đai ống gió tròn)
            k.GocQuay = Math.Atan2(k.NgangH.Y, k.NgangH.X) + Math.PI / 2;
            foreach (var x in doan) k.Doan.Add(Tuple.Create(x.Item1, x.Item2, docDoan(x.Item3)));
            return k;
        }

        /// <summary>Giá V (gốc đáy, thanh + 2 ty) hay quang treo / đai (gốc tâm, Duong_kinh, 1 ty)? Máng luôn giá V; ống: family "Trapeze" là giá V.</summary>
        static bool KieuThanh(FamilySymbol s, bool mang) => mang || (s.FamilyName ?? "").IndexOf("Trapeze", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Nhãn dòng kết quả cho giá đơn: "quang treo PCCC : Chuan", "giá V máng cáp : V40x4"…</summary>
        static string NhanDon(FamilySymbol s, bool mang, LoaiGiaDo nhom)
        {
            var ho = s.FamilyName ?? "";
            if (mang) return (ho == BangGiaDo.HoTrapezeMangCap ? "giá V máng cáp" : "giá " + Gon(ho) + " máng cáp") + " : " + s.Name;
            if (ho == BangGiaDo.HoTreoOngNuoc) return "quang treo " + NhomHe.Ten(nhom) + " : " + s.Name;
            if (ho == BangGiaDo.HoTrapezeOngNuoc) return "giá V " + NhomHe.Ten(nhom) + " : " + s.Name;
            return "giá " + Gon(ho) + " " + NhomHe.Ten(nhom) + " : " + s.Name;
        }

        /// <summary>
        /// GIÁ CHUNG (THIET_KE 3.4): ứng viên = tuyến PHẲNG, có level, trong phạm vi. Cụm = tuyến song song (≤ 1°) cùng level, chồng dọc ≥ đi chung
        /// tối thiểu, khe ngang ≤ khe tối đa, cao độ chạm nhau (mọi khoá — để ống khác hệ chen giữa cắt chuỗi). Khung trục = tuyến dài nhất của cụm;
        /// thêm ống / máng KHÁC (mọi lớp, mọi hệ, ngoài cụm) nằm giữa trong dải cao độ của thanh làm vật chắn. Core <see cref="NhomOng.ChiaDoan"/> →
        /// đoạn nhóm (cùng khoá, đáy lệch ≤, khe ≤, đủ dài). Mỗi đoạn: dòng "Nhiều ống" / "Máng cáp" theo BỀ RỘNG NGOÀI cả nhóm, khoảng = min (dòng
        /// nhóm, dòng từng ống), ty = max; vùng cấm = hợp vùng cấm thành viên + ống cắt ngang phía trên mà ty chung chạm. Trạm: gốc = mặt trên thanh =
        /// đáy THẤP NHẤT tại trạm, thanh = <see cref="NhomOng.Thanh"/>, 2 ty đo thật; XMEP_Ong = UniqueId các ống (theo thứ tự ngang) nối ";".
        /// Giá chung gắn vào việc của tuyến đầu nhóm (cùng SubTransaction). Trả số giá chung.
        /// </summary>
        static int KeHoachChung(List<KhungHe> ks, Dictionary<KhungHe, ViecHe> viec, BangGiaDo bang, Func<string, FamilySymbol> sym, KhoKetCau kho,
            ChiMucOng ongKhac, LuoiDoan<DoanTuong> tuong, List<GiaCo> daCo, List<XYZ> moiChung, HashSet<long> trongPhamVi, bool mang,
            List<Tuple<string, List<long>>> canKiemChung)
        {
            var ung = ks.Where(k => k.Phang && k.Lv != null && k.Ong.Count > 0 && k.Dai >= bang.NhomChongMinMm - 1e-6).ToList();
            int n = ung.Count;
            if (n < 2) return 0;
            // giá đã có (soát 23/11 #2): giá KHÔNG rõ ống (v1 / XMEP_Ong trống) → như trước, trong hành lang tâm thanh là cả trạm đã có; giá ghi XMEP_Ong
            // → xét RIÊNG từng ống của trạm (OngCoGia)
            var daCoKhongRo = daCo.Where(g => g.Ong.Count == 0).Select(g => g.P).ToList();
            var daCoRo = daCo.Where(g => g.Ong.Count > 0).ToList();
            var cha = Enumerable.Range(0, n).ToArray();
            int Goc(int i)
            {
                while (cha[i] != i) { cha[i] = cha[cha[i]]; i = cha[i]; }
                return i;
            }
            double cos1 = Math.Cos(Math.PI / 180);
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    KhungHe a = ung[i], b = ung[j];
                    if (!a.Lv.Id.Equals(b.Lv.Id) || Math.Abs(a.NgangH.DotProduct(b.NgangH)) < cos1) continue;
                    double b0 = (b.Dau - a.Dau).DotProduct(a.NgangH) / MM, b1 = (b.Dau + b.Truc * (b.Dai * MM) - a.Dau).DotProduct(a.NgangH) / MM;
                    double lo = Math.Max(0, Math.Min(b0, b1)), hi = Math.Min(a.Dai, Math.Max(b0, b1));
                    if (hi - lo < bang.NhomChongMinMm - 1e-6) continue;
                    XYZ pa = a.Dau + a.Truc * ((lo + hi) / 2 * MM);
                    XYZ pb = b.Dau + b.Truc * (pa - b.Dau).DotProduct(b.Truc);
                    if (Math.Abs((pb - pa).DotProduct(a.N)) / MM > a.R + b.R + bang.NhomKheMaxMm) continue;
                    double aDay = KhungHe.DayTai(pa, a.D), bDay = KhungHe.DayTai(pb, b.D);
                    if (aDay + a.D.CaoMm * MM < bDay || bDay + b.D.CaoMm * MM < aDay) continue;   // cao độ không chạm nhau
                    int ga = Goc(i), gb = Goc(j);
                    if (ga != gb) cha[ga] = gb;
                }

            int soGia = 0;
            foreach (var cum in Enumerable.Range(0, n).GroupBy(Goc).Where(g => g.Count() >= 2))
            {
                var tv = cum.Select(i => ung[i]).ToList();
                var chinh = tv.OrderByDescending(k => k.Dai).First();
                XYZ dau0 = chinh.Dau, X = chinh.NgangH, N = chinh.N;
                double Sx(XYZ p) => (p - dau0).DotProduct(X) / MM;   // toạ độ dọc trục chung (mặt bằng, mm)
                var ds = new List<ThanhVienNhom>();
                for (int m = 0; m < tv.Count; m++)
                {
                    var k = tv[m];
                    XYZ giua = k.Dau + k.Truc * (k.Dai / 2 * MM);
                    double s0 = Sx(k.Dau), s1 = Sx(k.Dau + k.Truc * (k.Dai * MM));
                    ds.Add(new ThanhVienNhom
                    {
                        Ma = m, Khoa = k.D.KhoaNhom, U = (giua - dau0).DotProduct(N) / MM, R = k.R, Day = KhungHe.DayTai(giua, k.D) / MM,
                        Tu = Math.Min(s0, s1), Den = Math.Max(s0, s1),
                    });
                }
                var boQuaCum = new HashSet<long>(tv.SelectMany(k => k.OngTuyen));
                if (ongKhac != null)
                {
                    double zMin = ds.Min(t => t.Day) * MM - 60 * MM, zMax = tv.Max(k => KhungHe.DayTai(k.Dau + k.Truc * (k.Dai / 2 * MM), k.D) + k.D.CaoMm * MM);
                    ds.AddRange(ongKhac.ChanGiua(dau0, X, N, ds.Min(t => t.U - t.R), ds.Max(t => t.U + t.R), ds.Min(t => t.Tu), ds.Max(t => t.Den), zMin, zMax, boQuaCum, 100000));
                }
                foreach (var d in NhomOng.ChiaDoan(ds, bang.NhomKheMaxMm, bang.NhomLechDayMm, bang.NhomChongMinMm))
                {
                    var thanhVien = d.Ma.Where(m => m < tv.Count).Select(m => tv[m]).ToList();
                    if (thanhVien.Count < 2) continue;
                    var idsTv = thanhVien.SelectMany(k => k.Ong).ToList();
                    // dòng chung theo bề rộng ngoài cả nhóm (đo giữa đoạn)
                    XYZ aGiua = dau0 + X * ((d.Tu + d.Den) / 2 * MM);
                    var tvGiua = thanhVien.Select((k, i) => new ThanhVienNhom
                    {
                        Ma = i, U = (k.Dau + k.Truc * ((aGiua - k.Dau).DotProduct(k.NgangH)) - aGiua).DotProduct(N) / MM, R = k.R,
                    }).ToList();
                    double rong = tvGiua.Max(t => t.U + t.R) - tvGiua.Min(t => t.U - t.R);
                    var loaiNhom = mang ? LoaiGiaDo.MangCap : LoaiGiaDo.OngNuocChung;
                    // cỡ tra dòng nhóm: máng = bề rộng cả nhóm; ống nước = DN LỚN NHẤT (tieu_chuan 7.4 — thanh V theo ống nặng nhất, không theo bề rộng)
                    double coNhom = mang ? rong : thanhVien.Max(k => k.D.CoMm);
                    var dong = LuatGiaDoHe.DongChung(bang, loaiNhom, coNhom,
                        thanhVien.Select(k => bang.DongCho(mang ? LoaiGiaDo.MangCap : k.D.Nhom, k.D.CoMm, k.D.VatLieu)));
                    string tenNgan = mang ? "máng" : "ống";
                    if (dong == null)
                    {
                        canKiemChung.Add(Tuple.Create("Bảng chưa có dòng " + NhomHe.Ten(loaiNhom) + " cho " + (mang ? "rộng " : "DN") + Math.Round(coNhom)
                            + " — giá riêng từng " + tenNgan, idsTv));
                        continue;
                    }
                    var s = sym(dong.Gia);
                    if (s == null)
                    {
                        canKiemChung.Add(Tuple.Create("Dự án không có family / type " + dong.Gia + " — giá riêng từng " + tenNgan, idsTv));
                        continue;
                    }
                    // nhận đoạn: các thành viên chỉ rải giá đơn NGOÀI đoạn này (khung riêng từng tuyến)
                    foreach (var k in thanhVien)
                    {
                        double a0 = (dau0 + X * (d.Tu * MM) - k.Dau).DotProduct(k.NgangH) / MM, a1 = (dau0 + X * (d.Den * MM) - k.Dau).DotProduct(k.NgangH) / MM;
                        k.DoanChung.Add(new VungCam(a0, a1));
                    }
                    var mang_ = viec[thanhVien[0]];
                    string nhan = (mang ? (s.FamilyName == BangGiaDo.HoTrapezeMangCap ? "giá V chung máng cáp" : "giá chung " + Gon(s.FamilyName) + " máng cáp")
                        : (s.FamilyName == BangGiaDo.HoTrapezeOngNuoc ? "giá V chung " : "giá chung " + Gon(s.FamilyName) + " ") + NhomHe.Ten(thanhVien[0].D.Nhom)) + " : " + s.Name;
                    var luat = bang.LuatRai(dong);
                    double L = d.Den - d.Tu;
                    // vùng cấm: hợp vùng cấm các thành viên (đổi về trục chung) + ống cắt ngang phía trên mà ty chung chạm (thanh đo giữa đoạn)
                    var cam = new List<VungCam>();
                    foreach (var k in thanhVien)
                        foreach (var c in k.Cam)
                        {
                            double c0 = Sx(k.Dau + k.Truc * (c.TuMm * MM)), c1 = Sx(k.Dau + k.Truc * (c.DenMm * MM));
                            double lo = Math.Min(c0, c1), hi = Math.Max(c0, c1);
                            if (hi > d.Tu && lo < d.Den) cam.Add(new VungCam(lo - d.Tu, hi - d.Tu));
                        }
                    var boQua = new HashSet<long>(thanhVien.SelectMany(k => k.OngTuyen));
                    var thGiua = NhomOng.Thanh(tvGiua, bang.TimTyCachMepMm, bang.TyCachDauThanhMm);
                    double zDayGiua = thanhVien.Min(k => KhungHe.DayTai(k.Dau + k.Truc * ((aGiua - k.Dau).DotProduct(k.NgangH)), k.D));
                    // ống cắt ngang mà ty chung chạm — chỉ ống DƯỚI mặt kết cấu ty bắt vào tại chỗ giao (soát 23/11 #7) — và chỗ nhóm XUYÊN TƯỜNG (#6)
                    var camNgoai = new List<VungCam>();
                    if (ongKhac != null)
                        camNgoai.AddRange(ongKhac.VungCat(dau0 + N * (thGiua.TamMm * MM), X, N, d.Den, (thGiua.DaiMm / 2 - bang.TyCachDauThanhMm) * MM,
                            zDayGiua, zDayGiua + bang.TyMaxMm * MM, boQua, kho));
                    double zDinhGiua = thanhVien.Max(k => KhungHe.DayTai(k.Dau + k.Truc * ((aGiua - k.Dau).DotProduct(k.NgangH)), k.D) + k.D.CaoMm * MM);
                    camNgoai.AddRange(VungCatTuong(tuong, dau0 + N * (thGiua.TamMm * MM), X, d.Den, zDayGiua, zDinhGiua, thGiua.DaiMm / 2, BeThepMm(s)));
                    foreach (var c in camNgoai)
                        if (c.DenMm > d.Tu && c.TuMm < d.Den) cam.Add(new VungCam(c.TuMm - d.Tu, c.DenMm - d.Tu));
                    var kq = RaiTheoBuoc(L, luat, cam);
                    if (kq.CanKiem != null) mang_.CanKiemTuyen.Add(Tuple.Create("Giá chung: " + GonKhoang(kq.CanKiem), (IEnumerable<long>)idsTv));
                    if (kq.ViTriMm.Count == 0) mang_.CanKiemTuyen.Add(Tuple.Create("Giá chung: " + (kq.KhongDat ?? "không có chỗ đặt giá"), (IEnumerable<long>)idsTv));
                    double tyMax = bang.TyMaxMm * MM, nuaKhoang = luat.KhoangMaxMm / 2 * MM;
                    var ongNhom = idsTv.Distinct().ToList();
                    int batDauChung = moiChung.Count;   // giá chung của chính đoạn này (thêm sau) không tự chặn nhau (soát thật 23/11)
                    foreach (var x in kq.ViTriMm)
                    {
                        XYZ A = dau0 + X * ((d.Tu + x) * MM);
                        // điểm trục từng thành viên tại trạm; ống nào ngoài phạm vi (anh không chọn / ngoài view) → bỏ trạm
                        var tram = new List<Tuple<KhungHe, DoanHe, XYZ>>();
                        bool ngoaiPv = false;
                        foreach (var k in thanhVien)
                        {
                            double sk = (A - k.Dau).DotProduct(k.NgangH) / MM;
                            var dk = k.DoanTai(sk);
                            if (!trongPhamVi.Contains(Compat.Id(dk.E.Id))) { ngoaiPv = true; break; }
                            tram.Add(Tuple.Create(k, dk, TrenTruc(dk.E, k.Dau + k.Truc * (sk * MM))));
                        }
                        if (ngoaiPv)
                        {
                            foreach (var k in thanhVien) k.ChungNgoaiPhamVi++;
                            mang_.NgoaiPhamVi++;
                            continue;
                        }
                        tram = tram.OrderBy(t => (t.Item3 - A).DotProduct(N)).ToList();
                        var th = NhomOng.Thanh(tram.Select((t, i) => new ThanhVienNhom { Ma = i, U = (t.Item3 - A).DotProduct(N) / MM, R = t.Item2.NgoaiMm / 2 }),
                            bang.TimTyCachMepMm, bang.TyCachDauThanhMm);
                        var day = tram.Select(t => KhungHe.DayTai(t.Item3, t.Item2)).ToList();
                        double zDay = day.Min();
                        XYZ tam = A + N * (th.TamMm * MM);
                        var goc = new XYZ(tam.X, tam.Y, zDay);
                        XYZ dauDoan = dau0 + X * (d.Tu * MM);
                        if (DaCoGia(daCoKhongRo, goc, dauDoan, X, N, L, nuaKhoang) || TrungSat(moiChung, batDauChung, goc, X, N) != null)
                        {
                            mang_.DaCo++;
                            continue;
                        }
                        // giá ghi XMEP_Ong: bỏ trạm khi MỌI ống của trạm đã có giá (chạy lại); chỉ một số ống có (quang treo cũ của MỘT ống lệch tâm thanh
                        // 80 mm vẫn lọt hành lang ±100 / ±60 — soát 23/11 #2) → KHÔNG đặt giá chung chồng lên giá cũ, ống thiếu → Cần kiểm (KeHoachDon)
                        var xet = tram.Select(t => Tuple.Create(t.Item1, OngCoGia(daCoRo, t.Item1, t.Item2, t.Item3, goc, X, N, nuaKhoang))).ToList();
                        var thieu = xet.Where(t => t.Item2 == KetQuaKhopGia.Khong).Select(t => t.Item1).ToList();
                        if (thieu.Count < tram.Count)
                        {
                            mang_.DaCo++;
                            foreach (var (k, kq1) in xet.Select(t => (t.Item1, t.Item2))) if (kq1 == KetQuaKhopGia.LechCao) k.ChungLechCao++;
                            foreach (var k in thieu) k.ChungThieu++;
                            continue;
                        }
                        var ck = DoTy(kho, ongKhac, goc, N, (th.DaiMm / 2 - bang.TyCachDauThanhMm) * MM, tyMax, bang, boQua, out var tyMm, GoiYXuyenHe);
                        var dau1 = tram[0].Item2;
                        mang_.Gia.Add(new GiaDat
                        {
                            Goc = goc, GocQuay = chinh.GocQuay, Sym = s, Lv = dau1.E.ReferenceLevel ?? tram[0].Item1.Lv,
                            ThanhMm = Math.Round(th.DaiMm), TyMm = bang.LamTronTy(tyMm), DkTyMm = dong.DkTyMm, TyCachDauMm = bang.TyCachDauThanhMm,
                            Tron = false, CoTacKe = true, Chung = true, Nhan = nhan,
                            He = LuatGiaDoHe.HeChung(tram.Select(t => t.Item2.He)), Ong = string.Join(";", tram.Select(t => t.Item2.E.UniqueId)),
                            OngId = Compat.Id(dau1.E.Id), OngChung = tram.Select(t => Compat.Id(t.Item2.E.Id)).ToList(), OngNhom = ongNhom,
                            Ws = dau1.E.WorksetId, CanKiem = ck, ChenhDemMm = (day.Max() - zDay) / MM,
                        });
                        moiChung.Add(goc);
                        foreach (var k in thanhVien) k.CoGiaChungMoi = true;
                        soGia++;
                    }
                }
            }
            return soGia;
        }

        /// <summary>
        /// Ống / máng (tuyến <paramref name="k"/>, đoạn <paramref name="dk"/>, điểm trục <paramref name="pTruc"/> tại trạm) đã có giá CỦA NÓ (soát 23/11 #2):
        /// giá ghi XMEP_Ong trỏ một đoạn của tuyến, cách trạm &lt; nửa khoảng dọc trục, nằm đúng chỗ — trong hành lang tâm thanh (giá chung cũ, gốc
        /// <paramref name="goc"/>: ±100 ngang, ±60 cao) hoặc quanh chính ống (quang treo / giá V đơn cũ: lệch ngang theo trục ống ≤ hành lang hẹp,
        /// cao độ từ đáy − 60 tới trục + 60). Giá đúng hành lang ngang mà lệch cao độ (ống đổi cỡ / dời cao độ) → LechCao: không đặt chồng, báo Cần
        /// kiểm. Ống đã dời NGANG xa giá cũ, hoặc giá lệch cao quá <see cref="KhopGiaCu.TranLechCaoMm"/> (chép sang tầng khác) thì giá đó không tính.
        /// </summary>
        static KetQuaKhopGia OngCoGia(List<GiaCo> daCo, KhungHe k, DoanHe dk, XYZ pTruc, XYZ goc, XYZ X, XYZ N, double nuaKhoang)
        {
            double hep = HanhLangGiaDo.HepMm(dk.NgoaiMm), day = KhungHe.DayTai(pTruc, dk);
            var kq = KetQuaKhopGia.Khong;
            foreach (var g in daCo)
            {
                if (!g.Ong.Overlaps(k.UidTuyen)) continue;
                var q = g.P;
                if (Math.Abs((q - goc).DotProduct(X)) >= nuaKhoang) continue;
                var thanh = KhopGiaCu.Ngang((q.Z - goc.Z) / MM, (q - goc).DotProduct(N) / MM, true, HanhLangGiaDo.RongMm, hep);
                // quanh chính ống: cao độ đúng là từ đáy tới trục, lệch tính từ mép khoảng đó
                double lechCao = q.Z < day ? q.Z - day : q.Z > pTruc.Z ? q.Z - pTruc.Z : 0;
                var rieng = KhopGiaCu.Ngang(lechCao / MM, (q - pTruc).DotProduct(k.N) / MM, true, hep, hep);
                if (thanh == KetQuaKhopGia.DaCo || rieng == KetQuaKhopGia.DaCo) return KetQuaKhopGia.DaCo;
                if (thanh == KetQuaKhopGia.LechCao || rieng == KetQuaKhopGia.LechCao) kq = KetQuaKhopGia.LechCao;
            }
            return kq;
        }

        /// <summary>Cần kiểm của ống / máng mà giá cũ ở đoạn chung chỉ đỡ các ống bên cạnh (soát 23/11 #2).</summary>
        static string CauChungThieu(bool mang)
        {
            string t = mang ? "máng" : "ống";
            return "Giá chung: giá cũ chỉ đỡ " + t + " bên cạnh — " + t + " này chưa có giá ở đoạn chung (xoá giá cũ đoạn chung rồi chạy lại để đặt giá V chung)";
        }

        /// <summary>
        /// Giá ĐƠN của một tuyến trên phần NGOÀI các đoạn giá chung (± khoảng tối thiểu 2 giá), mỗi phần như một tuyến riêng (giá cách đầu phần =
        /// cách phụ kiện). Ống → quang treo (gốc TÂM ống tại vị trí giá, theo dốc thật; Ø = Ø ngoài gồm bảo ôn; 1 ty đo tại tâm); máng → giá V (gốc
        /// đáy máng, thanh = W + 2·tim ty cách mép + 2·ty cách đầu, 2 ty đo thật). Ống dốc trong giới hạn bảng: KHÔNG Cần kiểm vì dốc.
        /// </summary>
        static void KeHoachDon(KhungHe k, ViecHe v, BangGiaDo bang, Func<string, FamilySymbol> sym, KhoKetCau kho, ChiMucOng ongKhac,
            LuoiDoan<DoanTuong> tuong, List<GiaCo> daCo, List<XYZ> moiDon, HashSet<long> trongPhamVi, bool mang)
        {
            // giá cũ ở trạm giá chung chỉ đỡ ống / máng bên cạnh (KeHoachChung, soát 23/11 #2) → Cần kiểm, không rơi về "Đã có giá"
            if (k.ChungThieu > 0) v.CanKiemTuyen.Add(Tuple.Create(CauChungThieu(mang), (IEnumerable<long>)k.Ong));
            if (k.ChungLechCao > 0) BaoLechCao();
            void BaoLechCao()
            {
                if (v.LechCao) return;
                v.LechCao = true;
                v.CanKiemTuyen.Add(Tuple.Create(CauLechCao, (IEnumerable<long>)k.Ong));
            }
            var phan = NhomOng.PhanNgoai(0, k.Dai, k.DoanChung, new LuatRaiGiaDo().CachGiaToiThieuMm);
            if (phan.Count == 0)
            {
                // cả tuyến đỡ bằng giá chung
                if (k.CoGiaChungMoi) v.KhongCan = DoChung;
                else if (k.ChungNgoaiPhamVi > 0) v.CanKiemKhongGia = "Giá chung rơi vào " + (mang ? "máng" : "ống") + " chưa chọn — chọn cả các " + (mang ? "máng" : "ống") + " đi cùng";
                return;
            }
            var loai = mang ? LoaiGiaDo.MangCap : k.D.Nhom;
            // dòng có mẫu vật liệu khớp (PPR / PVC / HDPE…) ưu tiên, rồi dòng mọi vật liệu (Core BangGiaDo.DongCho)
            var dong = bang.DongCho(loai, k.D.CoMm, k.D.VatLieu);
            if (dong == null) { v.KhongLam = "Bảng giá chưa có dòng " + NhomHe.Ten(loai) + " cho " + TenCo(k.D); return; }
            var s = sym(dong.Gia);
            if (s == null) { v.KhongLam = "Dự án không có family / type " + dong.Gia; return; }
            bool thanh = KieuThanh(s, mang);
            string nhan = NhanDon(s, mang, loai);
            var luat = bang.LuatRai(dong);

            // ống khác CẮT NGANG mà ty sẽ chạm (phía trên / gần cùng cao độ; chỉ ống DƯỚI mặt kết cấu ty bắt vào tại chỗ giao — soát 23/11 #7)
            // → vùng cấm, giá tự né (như ống gió); chỗ tuyến XUYÊN TƯỜNG: quang treo / thanh không nằm trong tường (#6)
            double nuaTy = thanh ? (k.D.NgoaiMm / 2 + bang.TimTyCachMepMm) * MM : 0;
            double zGoc = thanh ? KhungHe.DayTai(k.Dau, k.D) : k.Dau.Z;
            var camDu = k.Cam.ToList();
            if (ongKhac != null) camDu.AddRange(ongKhac.VungCat(k.Dau, k.NgangH, k.N, k.Dai, nuaTy, zGoc, zGoc + bang.TyMaxMm * MM, new HashSet<long>(k.OngTuyen), kho));
            double zDay = KhungHe.DayTai(k.Dau, k.D);
            camDu.AddRange(VungCatTuong(tuong, k.Dau, k.NgangH, k.Dai, zDay, zDay + k.D.CaoMm * MM, thanh ? bang.DaiThanhMm(k.D.NgoaiMm) / 2 : k.D.NgoaiMm / 2, BeThepMm(s)));

            var viTri = new List<double>();
            string khongDat = null;
            foreach (var p in phan)
            {
                double a = p.TuMm, b = p.DenMm;
                var camDoan = camDu.Where(c => c.DenMm > a && c.TuMm < b).Select(c => new VungCam(c.TuMm - a, c.DenMm - a)).ToArray();
                var kq = RaiTheoBuoc(b - a, luat, camDoan);
                if (kq.CanKiem != null) v.CanKiemTuyen.Add(Tuple.Create(GonKhoang(kq.CanKiem), (IEnumerable<long>)k.Ong));
                if (kq.ViTriMm.Count == 0 && khongDat == null && b - a >= luat.OngNganMinMm) khongDat = kq.KhongDat ?? "Không có chỗ đặt giá";
                viTri.AddRange(kq.ViTriMm.Select(x => a + x));
            }
            if (viTri.Count == 0)
            {
                if (khongDat != null) v.CanKiemKhongGia = khongDat;
                else if (k.CoGiaChungMoi) v.KhongCan = DoChung;
                else if (k.DoanChung.Count > 0)
                {
                    // phần ngoài giá chung chỉ còn mẩu ngắn; giá chung đã có từ lần trước → "Đã có giá"
                    if (k.ChungNgoaiPhamVi > 0) v.CanKiemKhongGia = "Giá chung rơi vào " + (mang ? "máng" : "ống") + " chưa chọn — chọn cả các " + (mang ? "máng" : "ống") + " đi cùng";
                }
                else if (k.Dai < luat.OngNganMinMm)
                    v.KhongCan = (mang ? "Máng ngắn < " : "Ống ngắn < ") + luat.OngNganMinMm + " mm — " + (mang ? "máng" : "ống") + " bên đỡ, không đặt giá";
                else v.CanKiemKhongGia = "Không có chỗ đặt giá";
                return;
            }

            double tyMax = bang.TyMaxMm * MM, nuaKhoang = luat.KhoangMaxMm / 2 * MM;
            var boQua = new HashSet<long>(k.OngTuyen);
            // giá mới của CHÍNH tuyến này (từ batDau) không tự chặn nhau; giá đã có lệch chỗ → soát lại khoảng thật (soát thật 23/11)
            int batDau = moiDon.Count;
            var mocThat = new List<double>();
            bool coBoVi = false;
            foreach (var s0 in viTri)
            {
                var d = k.DoanTai(s0);
                long oid = Compat.Id(d.E.Id);
                if (!trongPhamVi.Contains(oid)) { v.NgoaiPhamVi++; mocThat.Add(s0); continue; }   // anh không chọn / ngoài view
                // điểm trên TRỤC THẬT của đoạn đỡ: tuyến nhiều đoạn cho đoạn lệch trục tuyến tới 5 mm (luật thẳng hàng TuyenThang) — quang treo phải ôm
                // đúng tâm ống, giá V đúng đáy máng tại chỗ giá
                var c = TrenTruc(d.E, k.Dau + k.Truc * (s0 * MM));
                var goc = thanh ? new XYZ(c.X, c.Y, KhungHe.DayTai(c, d)) : c;
                // giá của CHÍNH tuyến (soát 23/11 #1): giá ghi XMEP_Ong của tuyến → hành lang ±100; giá không rõ ống / của ống khác, giá mới của tuyến
                // khác → hành lang hẹp theo cỡ (ống / máng nhỏ đi sát nhau không nhận giá của nhau rồi báo "Đã có giá" khi chưa có giá nào)
                double hep = HanhLangGiaDo.HepMm(d.NgoaiMm);
                var gan = DaCoGanTuyen(daCo, k.UidTuyen, goc, k.Dau, k.NgangH, k.N, k.Dai, nuaKhoang, hep, out bool lechCao);
                if (lechCao) BaoLechCao();
                if (gan == null) gan = TrungSat(moiDon, batDau, goc, k.NgangH, k.N, hep);
                if (gan != null)
                {
                    v.DaCo++;
                    coBoVi = true;
                    mocThat.Add((gan - k.Dau).DotProduct(k.NgangH) / MM);
                    continue;
                }
                mocThat.Add(s0);
                double nua = thanh ? (d.NgoaiMm / 2 + bang.TimTyCachMepMm) * MM : 0;
                var ck = DoTy(kho, ongKhac, goc, k.N, nua, tyMax, bang, boQua, out var tyMm, GoiYXuyenHe);
                v.Gia.Add(new GiaDat
                {
                    Goc = goc, GocQuay = k.GocQuay, Sym = s, Lv = d.E.ReferenceLevel ?? k.Lv,
                    ThanhMm = thanh ? bang.DaiThanhMm(d.NgoaiMm) : 0, TyMm = bang.LamTronTy(tyMm), DkTyMm = dong.DkTyMm, DuongKinhMm = d.NgoaiMm,
                    TyCachDauMm = bang.TyCachDauThanhMm, Tron = !thanh, CoTacKe = true, Nhan = nhan,
                    He = d.He, Ong = d.E.UniqueId, OngId = oid, Ws = d.E.WorksetId, CanKiem = ck,
                });
                moiDon.Add(goc);
            }
            // bỏ vị trí vì giá đã có lệch chỗ → khoảng thật có thể vượt: soát lại (tuyến có đoạn giá chung: đoạn đó do giá chung đỡ — không soát)
            if (coBoVi && k.DoanChung.Count == 0 && !v.CanKiemTuyen.Any(x => x.Item1.StartsWith("Khoảng giá vượt", StringComparison.Ordinal)))
            {
                var ds = mocThat.OrderBy(x => x).ToList();
                double S = luat.KhoangMaxMm;
                bool vuot = ds[0] > S + 5 || k.Dai - ds[ds.Count - 1] > S + 5;
                for (int i = 1; i < ds.Count && !vuot; i++) vuot = ds[i] - ds[i - 1] > S + 5;
                if (vuot) v.CanKiemTuyen.Add(Tuple.Create(GonKhoang("Khoảng giá vượt " + Math.Round(S) + " mm (giá đã có lệch chỗ so với vị trí tính) — anh xem / thêm giá"), (IEnumerable<long>)k.Ong));
            }
            if (v.Gia.Count == 0 && v.DaCo == 0 && v.NgoaiPhamVi > 0 && v.KhongCan == null)
                v.KhongCan = "Giá của tuyến rơi vào " + (mang ? "máng" : "ống") + " bên cạnh (đoạn anh chọn nằm giữa 2 giá) — không cần thêm";
        }

        /// <summary>
        /// Bộ thử: đọc ống nước NHƯ LỆNH (quét bảo ôn một lần): nhóm hệ (null = chưa nhận ra → lệnh xếp Ống khác), Ø ngoài (mm, gồm bảo ôn), XMEP_He.
        /// </summary>
        internal static Func<Pipe, Tuple<LoaiGiaDo?, double, string>> DocOngThu(Document doc)
        {
            var baoOn = BaoOnOng(doc);
            var he = new Dictionary<string, Tuple<LoaiGiaDo?, string>>();
            var vl = new Dictionary<string, string>();
            return p =>
            {
                var d = DocOng(doc, p, baoOn, he, vl);
                return Tuple.Create(d.ChuaNhanRa ? (LoaiGiaDo?)null : d.Nhom, d.NgoaiMm, d.He);
            };
        }

        /// <summary>Bộ thử: chuỗi vật liệu của ống NHƯ LỆNH đọc (tên kiểu ống + vật liệu) — soát dòng bảng theo vật liệu.</summary>
        internal static Func<Pipe, string> VatLieuThu(Document doc)
        {
            var vl = new Dictionary<string, string>();
            return p => VatLieuOng(doc, p, vl);
        }

        /// <summary>Bộ thử: đáy máng (feet) tại điểm trục <paramref name="p"/> như lệnh tính (tâm − H/2, sửa theo hộp bao) + XMEP_He.</summary>
        internal static double DayMangTai(CableTray m, XYZ p, out string he)
        {
            var d = DocMang(m);
            he = d.He;
            return KhungHe.DayTai(p, d);
        }
    }
}
