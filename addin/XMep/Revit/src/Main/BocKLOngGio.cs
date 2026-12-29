using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using XMEP.Core.HinhHoc;
using XMEP.Core.KhoiLuong;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    internal enum PhamViBocKL { CaView, ChonTuyen, QuetVung }

    /// <summary>
    /// BỐC KL ỐNG GIÓ (anh 23/11 — làm mới, KHÔNG theo V1): đọc mạng ống gió sau Chia đốt (mỗi ống Revit một dòng, theo mô hình) → xếp 2 cấp
    /// (lõi <see cref="XepKL"/>) → cửa sổ danh sách (bấm dòng tới ống / phụ kiện, tick đã kiểm) → Xuất Excel đúng khuôn file KL tổng.
    /// Phạm vi: cả view, mạng nối với các ống chọn, hoặc chỉ các phần tử nằm trong lượt quét vùng.
    /// Lệnh CHỈ ĐỌC mô hình.
    /// </summary>
    [Autodesk.Revit.Attributes.Transaction(Autodesk.Revit.Attributes.TransactionMode.Manual)]
    [Autodesk.Revit.Attributes.Regeneration(Autodesk.Revit.Attributes.RegenerationOption.Manual)]
    public sealed class BocKLOngGio : LenhHT
    {
        public const string TenLenh = "Bốc KL ống gió";
        public override string Ten => TenLenh;

        /// <summary>Cài đặt người dùng (nhớ giữa các lần): thứ tự nhánh, tệp mẫu Excel, thư mục xuất.</summary>
        public const string KhoaTuyChon = "BocKLOngGio.TuyChon";

        /// <summary>Bộ thử: true = cả view, false = đang chọn; null = như người dùng (có chọn → mạng chọn).</summary>
        internal static bool? CaViewThu { get; set; }

        /// <summary>Bộ thử: không mở cửa sổ; kết quả lần chạy cuối để soát.</summary>
        internal static KetQuaKL KetQuaThu { get; private set; }
        internal static List<NutKL> NutThu { get; private set; }

        PhamViBocKL? _phamVi;
        bool _daHuyQuet;
        IntPtr _cuaSoQuet;
        TrangThaiKhungQuet _trangThaiQuet;

        List<KhungQuetKL> _khung;
        IReadOnlyList<long> _daQuet;
        Action<List<Element>> _ghiVungQuet;
        IReadOnlyList<long> _diemTuyenCu;

        internal static Func<UIDocument, ISelectionFilter, List<ElementId>> ChonTuyenThu { get; set; }

        internal static string ChayPhamVi(UIApplication app, PhamViBocKL phamVi, Action daChonXong,
            Action<int, string> tienTrinh, List<KhungQuetKL> khung, IReadOnlyList<long> daQuet,
            Action<List<Element>> ghiVungQuet, IntPtr cuaSoQuet,
            out bool daHuy, out TrangThaiKhungQuet trangThaiQuet, IReadOnlyList<long> diemTuyenCu = null)
        {
            var lenh = new BocKLOngGio { _phamVi = phamVi, _daChonXong = daChonXong, _tienTrinh = tienTrinh, _khung = khung, _daQuet = daQuet, _ghiVungQuet = ghiVungQuet, _cuaSoQuet = cuaSoQuet, _diemTuyenCu = diemTuyenCu };
            var kq = lenh.ChayTu(app);
            trangThaiQuet = lenh._trangThaiQuet;
            daHuy = phamVi == PhamViBocKL.QuetVung ? lenh._daHuyQuet : kq == Result.Cancelled;
            if (daHuy) return "Đã dừng hoặc huỷ chọn phạm vi.";
            if (kq != Result.Succeeded) return "Không bốc được khối lượng. Xem nhật ký XMEP.";
            return lenh._ghiChuPhamVi;
        }

        Action _daChonXong;
        Action<int, string> _tienTrinh;
        string _ghiChuPhamVi;

        protected override void Chay(NguCanh nc)
        {
            App.KhoiTaoLenhBocKL();
            var doc = nc.Doc;
            var bc = nc.BaoCao;
            var view = nc.UiDoc.ActiveView;
            KetQuaThu = null;
            NutThu = null;
            if (!_phamVi.HasValue && !CaViewThu.HasValue && Runner.HienKetQua && CuaSoKL.MoLai(doc))
            {
                nc.TuMoCuaSo = true;
                bc.KhongCoGiDeLam("Đã mở lại bảng KL trong phiên Revit.");
                return;
            }
            var idChon = nc.UiDoc.Selection.GetElementIds();
            // phần chọn do chính danh sách KL đặt (bấm dòng) mà còn y nguyên → coi như không chọn (không thu hẹp lặng lẽ về một mạng)
            bool chonCuaDanhSach = CuaSoKL.LaPhanChonDanhSach(doc, idChon.Select(Compat.Id));
            var chon = chonCuaDanhSach ? new List<Element>() : HatGiong(doc, idChon);
            nc.TuMoCuaSo = _phamVi.HasValue;
            if (!_phamVi.HasValue && !CaViewThu.HasValue && chon.Count == 0 && Runner.HienKetQua)
            {
                var tcMo = TuyChon(doc, out var tuyChonMo);
                nc.TuMoCuaSo = true;
                bc.KhongCoGiDeLam("Đang chờ chọn phạm vi bốc khối lượng.");
                CuaSoKL.Hien(nc.UiApp, doc, new KetQuaKL(), new List<NutKL>(), tcMo, tuyChonMo,
                    "Chọn phạm vi bốc khối lượng", null, null);
                return;
            }
            var kieu = _phamVi ?? ((CaViewThu ?? chon.Count == 0) ? PhamViBocKL.CaView : PhamViBocKL.ChonTuyen);
            if (!Compat.DocDuocTrongView(doc, view))
            {
                _ghiChuPhamVi = "Mở mặt bằng, mặt cắt hoặc view 3D có ống gió rồi chạy lại.";
                bc.KhongCoGiDeLam(_ghiChuPhamVi);
                return;
            }
            if (kieu == PhamViBocKL.QuetVung && view is View3D v3 && v3.IsPerspective)
            {
                _ghiChuPhamVi = "Quét vùng trên mặt bằng, mặt cắt hoặc view 3D song song.";
                bc.KhongCoGiDeLam(_ghiChuPhamVi);
                return;
            }
            if (kieu == PhamViBocKL.QuetVung)
            {
                try
                {
                    chon = nc.ChoAnh(() => KhungQuetKL.ChonThem(nc.UiDoc, _khung, new LocMang(false),
                        _daQuet, _cuaSoQuet, out _trangThaiQuet));
                    if (_trangThaiQuet != TrangThaiKhungQuet.DaChon)
                    {
                        bc.KhongCoGiDeLam(_trangThaiQuet == TrangThaiKhungQuet.BamBang
                            ? "Đã kết thúc quét vùng khi bấm vào bảng KL."
                            : "Khung quá nhỏ, chờ quét vùng tiếp theo.");
                        return;
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    _daHuyQuet = true;
                    throw;
                }
            }
            else if (kieu == PhamViBocKL.ChonTuyen && !CaViewThu.HasValue && (_phamVi.HasValue || chon.Count == 0))
            {
                var loc = new LocMang(true);
                var ids = nc.ChoAnh(() => ChonTuyenThu?.Invoke(nc.UiDoc, loc) ??
                    nc.UiDoc.Selection.PickObjects(ObjectType.Element, loc,
                        "Chọn một ống trên mỗi tuyến cần thêm, rồi bấm Finish.").Select(r => r.ElementId).ToList());
                chon = HopDiemChonTuyen(doc, _diemTuyenCu, HatGiong(doc, ids));
            }

            _daChonXong?.Invoke();
            _tienTrinh?.Invoke(30, "Đang đọc mạng ống gió…");
            nc.DoGio.Buoc("đọc mạng");
            bool caView = kieu == PhamViBocKL.CaView;
            bool quetVung = kieu == PhamViBocKL.QuetVung;
            List<NutKL> nut;
            string phamVi;
            if (caView)
            {
                nut = DocCaView(doc, view);
                phamVi = "Cả view \"" + view.Name + "\"";
            }
            else if (quetVung)
            {
                nut = DocVungChon(doc, chon);
                phamVi = NhanVungQuet(view, _khung.Count, chon.Count);
            }
            else
            {
                nut = DocMangKL.Doc(doc, chon, null, out var tk);
                phamVi = "Tuyến tự chọn · " + chon.Count + " điểm chọn · \"" + view.Name + "\"";
                nc.DoGio.Ghi("vòng nối ảo", tk.SoVong);
                nc.DoGio.Ghi("ứng viên nối ảo", tk.SoUngVien);
                if (tk.ChamTran)
                    bc.GhiThongTin("Tìm cổ dừng sát mặt ống dừng ở " + DocMangKL.ToiDaVongNoiAo + " vòng mà vẫn còn cổ mới — có thể thiếu phần mạng nối qua cổ, anh xem");
            }
            nc.DoGio.Ghi("phần tử", nut.Count);
            bc.PhamVi = phamVi;
            if (!quetVung && !nut.Any(n => n.Loai == LoaiNutKL.Ong || DongVatTuKL.Nhom(n) != null))
            {
                _ghiChuPhamVi = caView ? "View không có ống gió nào đang hiện." : quetVung ? "Vùng quét không có ống gió nào được chọn." : "Phần tử đang chọn không thuộc mạng ống gió nào.";
                bc.KhongCoGiDeLam(_ghiChuPhamVi);
                return;
            }
            nc.DoGio.Buoc("xếp KL");
            _tienTrinh?.Invoke(70, "Đang tính và xếp bảng khối lượng…");
            var tc = TuyChon(doc, out var tuyChon);
            if (tc.GhiChuBang != null) bc.GhiThongTin(tc.GhiChuBang);
            var kq = TinhKiemNguon(nut, tc, quetVung || (caView && view is ViewPlan));
            nc.DoGio.Ghi("dòng", kq.SoDong);
            if (!quetVung && kq.SoDong == 0 && !nut.Any(n => DongVatTuKL.Nhom(n) != null))
            {
                _ghiChuPhamVi = "Phạm vi đã đọc không có dòng khối lượng để hiển thị.";
                bc.KhongCoGiDeLam(_ghiChuPhamVi);
                return;
            }
            bc.Xong("Bốc KL: " + kq.Muc.Count + " mục, " + kq.SoDong + " dòng" + (kq.SoCanKiem > 0 ? " (" + kq.SoCanKiem + " dòng cần kiểm — tô hồng)" : ""));
            foreach (var t in kq.ThongTin.Take(20)) bc.GhiThongTin(t);
            KetQuaThu = kq;
            NutThu = nut;
            if (!Runner.HienKetQua) return;
            nc.TuMoCuaSo = true;
            _tienTrinh?.Invoke(92, "Đang cập nhật bảng khối lượng…");
            if (quetVung) _ghiVungQuet?.Invoke(chon);
            CuaSoKL.Hien(nc.UiApp, doc, kq, nut, tc, tuyChon, phamVi, caView ? view.Id : null, chon.Select(e => Compat.Id(e.Id)).ToList(), quetVung,
                giuCuaSo: _phamVi.HasValue, viewTuyenId: kieu == PhamViBocKL.ChonTuyen ? view.Id : null);
        }

        internal static List<Element> HopDiemChonTuyen(Document doc, IReadOnlyList<long> diemCu, IEnumerable<Element> diemMoi)
        {
            var cu = (diemCu ?? Array.Empty<long>()).Select(id => doc.GetElement(Compat.Id(id)));
            var daCo = new HashSet<ElementId>();
            return cu.Concat(diemMoi).Where(e => e != null && daCo.Add(e.Id)).ToList();
        }

        internal static string NhanVungQuet(View view, int soKhung, int soPhanTu)
            => "Vùng quét · " + PhamViTangKL.Nhan(view) + " · " + soKhung + " khung · " + soPhanTu + " phần tử";

        internal static List<NutKL> DocCaView(Document doc, View view)
        {
            var tang = PhamViTangKL.Tao(view);
            var trong = new FilteredElementCollector(doc, view.Id).WherePasses(new ElementMulticategoryFilter(LoaiMang))
                .WhereElementIsNotElementType().Where(e => tang?.Chua(e) != false).ToList();
            var ids = new HashSet<long>(trong.Select(e => Compat.Id(e.Id)));
            return tang != null ? DocMangKL.DocVung(doc, trong, ids) : DocMangKL.Doc(doc, trong, ids);
        }

        internal static List<NutKL> DocVungChon(Document doc, List<Element> chon)
            => DocMangKL.DocVung(doc, chon, new HashSet<long>(chon.Select(e => Compat.Id(e.Id))));

        internal static KetQuaKL TinhKiemNguon(List<NutKL> nut, TuyChonKL tc, bool gioiHanPhamVi)
        {
            var kq = XepKL.Chay(nut, tc);
            if (gioiHanPhamVi)
                KiemNguonKL.KiemTra(new HashSet<long>(nut.Where(n => !n.NgoaiPhamViVatTu).Select(n => n.Id)),
                    kq.Muc.SelectMany(m => m.Dong).Select(d => d.Ids));
            return kq;
        }

        sealed class LocMang : ISelectionFilter
        {
            readonly bool _chonTuyen;
            public LocMang(bool chonTuyen) { _chonTuyen = chonTuyen; }
            public bool AllowElement(Element e) => LaMangGio(e) || (_chonTuyen && (e is IndependentTag || e is InsulationLiningBase));
            public bool AllowReference(Reference r, XYZ p) => true;
        }

        internal static readonly List<BuiltInCategory> LoaiMang = new List<BuiltInCategory>
        {
            BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_DuctAccessory, BuiltInCategory.OST_FlexDuctCurves,
            BuiltInCategory.OST_DuctTerminal, BuiltInCategory.OST_MechanicalEquipment,
        };

        internal static bool LaMangGio(Element e)
        {
            if (e?.Category == null) return false;
            long c = Compat.Id(e.Category.Id);
            return LoaiMang.Any(b => (long)b == c);
        }

        /// <summary>
        /// Phần chọn → hạt giống mạng (soát 23/11 — trước đây chọn bảo ôn / hệ bị lọc mất rồi lặng lẽ bốc CẢ VIEW, chọn AHU thì báo "không thuộc
        /// mạng"): bảo ôn / lớp lót → ống chủ; tag → phần tử được tag; hệ (System Browser) → phần tử của hệ; thiết bị / miệng gió / ống mềm (điểm
        /// DỪNG — đọc mạng không đi qua) → ống / phụ kiện nối thẳng với nó (qua tối đa 3 điểm dừng nối tiếp, vd miệng gió → ống mềm → ống).
        /// </summary>
        internal static List<Element> HatGiong(Document doc, ICollection<ElementId> ids)
        {
            var kq = new Dictionary<long, Element>();
            void Them(Element x)
            {
                if (x != null && LaMangGio(x)) kq[Compat.Id(x.Id)] = x;
            }
            var hangDoi = new Queue<Element>();
            foreach (var id in ids)
            {
                var e = doc.GetElement(id);
                if (e is IndependentTag tag)
                {
                    foreach (var t in tag.GetTaggedLocalElementIds()) hangDoi.Enqueue(doc.GetElement(t));
                    continue;
                }
                hangDoi.Enqueue(e);
            }
            while (hangDoi.Count > 0)
            {
                var e = hangDoi.Dequeue();
                if (e is InsulationLiningBase il) e = doc.GetElement(il.HostElementId);
                if (e == null) continue;
                if (e is MechanicalSystem he)
                {
                    var mang = he.DuctNetwork;
                    if (mang != null) foreach (Element x in mang) Them(x);
                    continue;
                }
                if (!LaMangGio(e)) continue;
                if (!DocMangKL.LaDiemDung(e)) { Them(e); continue; }
                var hang = new Queue<(Element x, int sau)>();
                var da = new HashSet<long> { Compat.Id(e.Id) };
                hang.Enqueue((e, 0));
                while (hang.Count > 0)
                {
                    var (x, sau) = hang.Dequeue();
                    foreach (var o in DocMangKL.NoiVoi(x).ToList())
                    {
                        if (!da.Add(Compat.Id(o.Id)) || !LaMangGio(o)) continue;
                        if (!DocMangKL.LaDiemDung(o)) Them(o);
                        else if (sau < 3) hang.Enqueue((o, sau + 1));
                    }
                }
            }
            return kq.Values.ToList();
        }

        /// <summary>
        /// Tuỳ chọn lõi từ cài đặt người dùng + bảng Chia đốt của DỰ ÁN (dài đốt theo cạnh lớn — soát "ống chưa chia", kẹp J đốt cuối).
        /// Không có bảng X-MEP (chỉ có bảng XMep v1 — KHÔNG dùng) hoặc bảng hỏng → dài đốt MẶC ĐỊNH X-MEP (C / V 1180, TDC 1110 — anh chốt 13/10)
        /// + ghi chú vào báo cáo (soát 23/11: trước đây lặng lẽ bỏ soát).
        /// </summary>
        internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TuyChonKL,BangKieuOng> BangTheoLanBoc = new System.Runtime.CompilerServices.ConditionalWeakTable<TuyChonKL,BangKieuOng>();
        internal static TuyChonKL TuyChon(Document doc, out TuyChonBocKL tuyChon)
        {
            tuyChon = CaiDat.Doc<TuyChonBocKL>(KhoaTuyChon, doc, out _, out _) ?? new TuyChonBocKL();
            var tc = new TuyChonKL { NhanhLonTruoc = tuyChon.NhanhLonTruoc };
            BangKieuOng bang = null;
            try
            {
                var nguon = NguonBangKieuOng.Doc(doc);
                if (nguon.Hong == null && !nguon.LaV1 && nguon.Bang != null) bang = nguon.Bang;
                else tc.GhiChuBang = nguon.Hong != null
                    ? "Bảng Chia đốt của dự án HỎNG (" + nguon.Hong + ") — soát \"ống chưa chia\" theo dài đốt mặc định X-MEP (C / V 1180, TDC 1110)."
                    : "Dự án chưa lưu bảng Chia đốt X-MEP — soát \"ống chưa chia\" theo dài đốt mặc định X-MEP (C / V 1180, TDC 1110).";
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is InvalidOperationException || ex is UnauthorizedAccessException)
            {
                NhatKy.Loi("Bốc KL: đọc bảng kiểu ống", ex);
                tc.GhiChuBang = "Không đọc được bảng Chia đốt của dự án (" + ex.Message + ") — soát \"ống chưa chia\" theo dài đốt mặc định XMEP.";
            }
            if (bang == null)
            {
                bang = BangKieuOng.MacDinh();
                bang.ChuanHoa();
            }
            BangTheoLanBoc.Add(tc,bang);
            var b = bang;
            tc.DaiDotTheoCanh = canh => b.DongCho(canh)?.DaiDot;
            tc.DaiDotOngTron = b.DaiDotOngTron > 0 ? b.DaiDotOngTron : 3000;
            var moc = b.Dong.Where(d => d != null && d.DaiDot > 0).Select(d => d.DaiDot).Distinct().ToList();
            if (moc.Count > 0) tc.MocChuan = moc;
            return tc;
        }
    }

    /// <summary>Cài đặt lệnh Bốc KL (XmlSerializer — public, có setter).</summary>
    /// <summary>Chỗ + cỡ cửa sổ danh sách Bốc KL anh đặt lần trước (DIP) — XmlSerializer cần lớp public có setter.</summary>
    public sealed class ViTriCuaSoKL
    {
        public double Trai { get; set; }
        public double Tren { get; set; }
        public double Rong { get; set; }
        public double Cao { get; set; }
    }

    /// <summary>Thống kê bước tìm cổ nối ảo ở chế độ chọn (đo giờ / báo chạm trần).</summary>
    internal sealed class ThongKeNoiAo
    {
        public int SoVong;
        public int SoUngVien;
        public bool ChamTran;
    }

    public sealed class TuyChonBocKL
    {
        public bool DaNhomBangTheoHe { get; set; }
         // Giá trị cũ được tự lưu cả khi người dùng chưa từng chọn nhánh lớn.
        [System.Xml.Serialization.XmlElement("NhanhLonTruocV2")]
        public bool NhanhLonTruoc { get; set; }
        /// <summary>Tệp KL tổng dùng làm MẪU (tool chỉ CHÉP, không ghi vào tệp này).</summary>
        public string TepMau { get; set; }
        public string ThuMucXuat { get; set; }
        /// <summary>Danh sách chữ cái cột cần ẩn khi xuất, cách nhau bằng dấu phẩy. Null dùng mặc định.</summary>
        public string CotExcelAn { get; set; }
        public string CotVatTuAn { get; set; }
        public bool GopDatHangOngGio { get; set; }
        public bool DaThemCotDienTich { get; set; }
        public bool DaHienCotLopBoc { get; set; }
        public List<TuyChonCotHeKL> CotTheoHe { get; set; } = new List<TuyChonCotHeKL>();
        /// <summary>File đích riêng của người dùng. Bỏ trống thì chỉ hiện xuất tệp mới.</summary>
        public string TepExcelCaNhan { get; set; }
    }

    public sealed class TuyChonCotHeKL
    {
        public string He { get; set; }
        public List<string> CotAn { get; set; } = new List<string>();
        public List<string> CotHien { get; set; } = new List<string>();
    }

    /// <summary>
    /// ĐỌC MẠNG ỐNG GIÓ từ Revit sang lõi (mm, toạ độ dự án). Đi theo đầu nối VẬT LÝ (bỏ đầu nối logic, bảo ôn / lớp lót trong AllRefs);
    /// ống mềm, miệng gió, thiết bị là điểm DỪNG (có nút để biết gốc / dòng nối ống mềm, không đi qua). Giá đỡ X-MEP / phần tử khác không thuộc mạng.
    /// </summary>
    internal static class DocMangKL
    {
        const double Mm = 304.8;

        /// <summary>Trần số vòng tìm cổ nối ảo (mỗi vòng thêm ít nhất 1 nút nên tự dừng; trần chỉ chặn mạng lạ) — chạm trần thì báo.</summary>
        internal const int ToiDaVongNoiAo = 50;

        /// <summary>Bộ thử: khác null → ghi Id mọi ứng viên nối ảo đã đọc (DocMot) — soát mỗi ứng viên chỉ đọc một lần.</summary>
        internal static List<long> UngVienDocThu { get; set; }

        /// <param name="hat">Phần tử bắt đầu.</param>
        /// <param name="phamVi">Id phần tử được bốc (cả view); null = trọn mạng chứa <paramref name="hat"/>.</param>
        public static List<NutKL> Doc(Document doc, IEnumerable<Element> hat, HashSet<long> phamVi) => Doc(doc, hat, phamVi, out _);

        /// <param name="tk">Thống kê bước tìm cổ nối ảo (chế độ chọn): số vòng, số ứng viên đã đọc, chạm trần.</param>
        internal static List<NutKL> Doc(Document doc, IEnumerable<Element> hat, HashSet<long> phamVi, out ThongKeNoiAo tk)
        {
            tk = new ThongKeNoiAo();
            var kq = DocMot(doc, hat, phamVi);
            if (phamVi != null) return kq;   // cả view: lõi tự nối ảo các cổ dừng sát mặt ống trong view
            // CHỌN mạng: đọc THÊM phần chỉ gắn với mạng qua cổ dừng sát mặt ống (không có đầu nối — cách vẽ anh đã chốt), lặp tới khi hết
            // (soát 23/11: trước đây chọn ống chính là mất cổ + G1 / mất trọn khối nhánh, không báo).
            // Soát 23/11 #20: trước đây MỖI vòng dựng hộp bao CẢ mạng (ống đứng nhiều tầng → gần cả toà nhà) và đọc lại mọi ứng viên. Nay: vòng sau
            // chỉ quét quanh các nút vừa thêm; ứng viên đã đọc mà chưa nối được NHỚ lại (không đọc lần 2) và chỉ soát với phần MỚI —
            // NoiAoVoi(A ∪ B, U) = NoiAoVoi(A, U) ∪ NoiAoVoi(B, U). Không bỏ hẳn ứng viên cũ: cổ cấp 2 nằm sát nhánh vừa đọc ở vòng trước.
            var daCo = new HashSet<long>(kq.Select(n => n.Id));
            var ungDaDoc = new Dictionary<long, NutKL>();   // ứng viên đã đọc, CHƯA nối
            var daXetUng = new HashSet<long>();              // mọi Id ứng viên đã quét (kể cả phần tử không thành nút)
            var moi = kq;                                    // nút thêm ở vòng trước (vòng đầu: cả phần đã đọc)
            for (int vong = 0; ; vong++)
            {
                if (vong >= ToiDaVongNoiAo) { tk.ChamTran = true; break; }
                tk.SoVong = vong + 1;
                var cu = ungDaDoc.Values.ToList();
                var ungMoi = DocUngVien(doc, moi, daCo, daXetUng);
                tk.SoUngVien += ungMoi.Count;
                var noi = new HashSet<long>(XepKL.NoiAoVoi(kq, ungMoi).Select(n => n.Id));
                if (vong > 0 && cu.Count > 0) foreach (var n in XepKL.NoiAoVoi(moi, cu)) noi.Add(n.Id);
                foreach (var n in ungMoi) ungDaDoc[n.Id] = n;
                if (noi.Count == 0) break;
                var them = noi.Select(id => doc.GetElement(Compat.Id(id))).Where(e => e != null).ToList();
                moi = new List<NutKL>();
                foreach (var n in DocMot(doc, them, null))
                    if (daCo.Add(n.Id)) { kq.Add(n); moi.Add(n); }
                // phần tử vừa vào mạng (kể cả ứng viên cũ nằm trong mạng con vừa đọc) không còn là ứng viên — DocMot(…, null) đã đọc lại đủ
                foreach (var id in ungDaDoc.Keys.Where(daCo.Contains).ToList()) ungDaDoc.Remove(id);
                if (moi.Count == 0) break;
            }
            return kq.OrderBy(n => n.Id).ToList();
        }

        /// <summary>
        /// Ứng viên MỚI quanh <paramref name="quanh"/> (hộp bao đầu nối + nửa cạnh lớn nhất + 200): ống / phụ kiện / phụ kiện ống chưa thuộc mạng và
        /// chưa quét ở vòng trước — đọc (DocMot) mỗi ứng viên đúng một lần. Một collector mỗi vòng (quét cả dự án ~25–50 ms).
        /// </summary>
        static List<NutKL> DocUngVien(Document doc, List<NutKL> quanh, HashSet<long> daCo, HashSet<long> daXetUng)
        {
            var cong = quanh.SelectMany(n => n.Cong).ToList();
            if (cong.Count == 0) return new List<NutKL>();
            double co = cong.Select(c => c.Hinh == HinhCong.Tron ? c.DuongKinhMm : Math.Max(c.RongMm, c.CaoMm)).Max();
            double le = co / 2 + 200;
            var min = new XYZ((cong.Min(c => c.Goc.X) - le) / Mm, (cong.Min(c => c.Goc.Y) - le) / Mm, (cong.Min(c => c.Goc.Z) - le) / Mm);
            var max = new XYZ((cong.Max(c => c.Goc.X) + le) / Mm, (cong.Max(c => c.Goc.Y) + le) / Mm, (cong.Max(c => c.Goc.Z) + le) / Mm);
            var loai = new ElementMulticategoryFilter(new List<BuiltInCategory> { BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_DuctAccessory });
            var ung = new FilteredElementCollector(doc).WherePasses(new LogicalAndFilter(loai, new BoundingBoxIntersectsFilter(new Outline(min, max))))
                .WhereElementIsNotElementType().Where(e => { long id = Compat.Id(e.Id); return !daCo.Contains(id) && daXetUng.Add(id); }).ToList();
            if (ung.Count == 0) return new List<NutKL>();
            UngVienDocThu?.AddRange(ung.Select(e => Compat.Id(e.Id)));
            return DocMot(doc, ung, new HashSet<long>(ung.Select(e => Compat.Id(e.Id))));
        }

        internal static List<NutKL> DocVung(Document doc, IEnumerable<Element> hat, HashSet<long> phamVi) => DocMot(doc, hat, phamVi, vungNghiem: true);

        static List<NutKL> DocMot(Document doc, IEnumerable<Element> hat, HashSet<long> phamVi, bool vungNghiem = false)
        {
            var laBichPhuBi = DoiKieuOng.NhanMatBichPhuBi(doc);
            var nut = new Dictionary<long, NutKL>();
            var cong = new Dictionary<(long, int), CongKL>();
            var doi = new List<(CongKL, long, int)>();
            var hang = new Queue<Element>();
            var daXet = new HashSet<long>();
            foreach (var e in hat)
                if (e != null && daXet.Add(Compat.Id(e.Id))) hang.Enqueue(e);
            while (hang.Count > 0)
            {
                var e = hang.Dequeue();
                var n = TaoNut(doc, e);
                if (n == null) continue;
                long id = Compat.Id(e.Id);
                n.NgoaiPhamViVatTu = phamVi != null && !phamVi.Contains(id);
                nut[id] = n;
                var cm = QuanLyDauNoi(e);
                if (cm == null) continue;
                // Thứ tự ConnectorSet có thể đổi khi mở lại mô hình. Giữ thứ tự cổng theo ID đầu nối.
                var dauNoi = cm.Connectors.Cast<Connector>()
                    .Where(k => PhuKienTheoKieu.LaVatLy(k) && k.Domain == Domain.DomainHvac)
                    .OrderBy(k => k.Id).ToList();
                if (n.Loai == LoaiNutKL.Tap)
                {
                    var daNoi = dauNoi.Where(k => k.IsConnected &&
                        k.AllRefs.Cast<Connector>().Any(r => DoiVatLy(r, e))).ToList();
                    // Chân rẽ đã nối đủ hai phía: bỏ các cổng dự phòng của family khỏi mạng KL.
                    // Chân rẽ thiếu một kết nối vẫn cần đầu hở để dò cổ dừng sát ống.
                    if (daNoi.Count >= 2) dauNoi = daNoi;
                }
                foreach (var k in dauNoi)
                {
                    var c = TaoCong(k);
                    if(e is Duct && k.ConnectorType==ConnectorType.End && n.HinhOng==HinhCong.ChuNhat)
                        c.HoVatLy=!k.IsConnected;
                    n.Them(c);
                    cong[(id, k.Id)] = c;
                    if (!k.IsConnected) continue;
                    bool daBuMatBich = false;
                    foreach (var r in k.AllRefs.Cast<Connector>().Where(r => DoiVatLy(r, e))
                        .OrderBy(r => Compat.Id(r.Owner.Id)).ThenBy(r => r.Id))
                    {
                        var o = r.Owner;
                        long oid = Compat.Id(o.Id);
                        if(c.HoVatLy==false && phamVi!=null && !phamVi.Contains(oid) && o is FamilyInstance nap &&
                            nap.Category!=null && Compat.Id(nap.Category.Id)==(long)BuiltInCategory.OST_DuctFitting &&
                            PhuKienTheoKieu.Loai(nap)==PartType.Cap)c.NapNgoaiPhamVi=true;
                        if (!daBuMatBich && k.ConnectorType == ConnectorType.End && n.HinhOng == HinhCong.ChuNhat &&
                            e is Duct ong && ong.Location is LocationCurve viTri && viTri.Curve is Line)
                        {
                            double bu = DoiKieuOng.NuaBichPhuBi(ong, r, laBichPhuBi);
                            n.BuMatBichMm += bu;
                            daBuMatBich = bu > 0;
                        }
                        if (n.Loai == LoaiNutKL.Tap && r.ConnectorType == ConnectorType.Curve && o is Duct ongChinh)
                        {
                            switch (ongChinh.DuctType?.Shape)
                            {
                                case ConnectorProfileType.Rectangular: c.HinhOngChinh = HinhCong.ChuNhat; break;
                                case ConnectorProfileType.Round:
                                    c.HinhOngChinh = HinhCong.Tron;
                                    c.DuongKinhOngChinhMm = SoMm(ongChinh, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
                                    break;
                                case ConnectorProfileType.Oval: c.HinhOngChinh = HinhCong.Oval; break;
                            }
                        }
                        doi.Add((c, oid, r.Id));
                        if (n.LaDung) continue;   // không đi qua điểm dừng
                        bool laDung = LaDiemDung(o);
                        // cả view: phần tử ống / phụ kiện ngoài view là đầu hở; điểm dừng (thiết bị, miệng gió, ống mềm) vẫn đọc để biết gốc / nối ống mềm
                        if (phamVi != null && !phamVi.Contains(oid) && (vungNghiem || !laDung)) continue;
                        if (daXet.Add(oid)) hang.Enqueue(o);
                    }
                }
            }
            foreach (var (c, oid, kid) in doi)
            {
                if (cong.TryGetValue((oid, kid), out var k)) c.Doi = k;
                else c.NgoaiPhamVi = true;
            }
            // đầu nối THÂN ống (chỗ tap gắn): hệ trục / cỡ / gốc của đầu nối Curve không tin được → theo đầu nối tap đối tác (gốc trên mặt ống,
            // hướng ngược, cùng cỡ chỗ gắn)
            foreach (var c in cong.Values.Where(c => c.LaThan && c.Doi != null))
            {
                c.Goc = c.Doi.Goc;
                c.Huong = -c.Doi.Huong;
                c.TrucRong = c.Doi.TrucRong;
                c.Hinh = c.Doi.Hinh;
                c.RongMm = c.Doi.RongMm;
                c.CaoMm = c.Doi.CaoMm;
                c.DuongKinhMm = c.Doi.DuongKinhMm;
            }
            return nut.Values.OrderBy(n => n.Id).ToList();
        }

        static bool DoiVatLy(Connector r, Element e)
            => r.Owner != null && !r.Owner.Id.Equals(e.Id) &&
               r.ConnectorType != ConnectorType.Logical && !(r.Owner is InsulationLiningBase) &&
               r.Domain == Domain.DomainHvac;

        static ConnectorManager QuanLyDauNoi(Element e)
        {
            if (e is MEPCurve mc) return mc.ConnectorManager;
            return (e as FamilyInstance)?.MEPModel?.ConnectorManager;
        }

        /// <summary>Các phần tử nối với <paramref name="e"/> qua đầu nối VẬT LÝ ống gió (bỏ đầu nối logic, bảo ôn / lớp lót).</summary>
        internal static IEnumerable<Element> NoiVoi(Element e)
        {
            var cm = QuanLyDauNoi(e);
            if (cm == null) yield break;
            foreach (Connector k in cm.Connectors)
            {
                if (!PhuKienTheoKieu.LaVatLy(k) || k.Domain != Domain.DomainHvac || !k.IsConnected) continue;
                foreach (Connector r in k.AllRefs)
                {
                    if (DoiVatLy(r, e)) yield return r.Owner;
                }
            }
        }

        internal static bool LaDiemDung(Element e)
        {
            if (e is FlexDuct) return true;
            long c = e.Category == null ? 0 : Compat.Id(e.Category.Id);
            return c == (long)BuiltInCategory.OST_DuctTerminal || c == (long)BuiltInCategory.OST_MechanicalEquipment
                   || (c != (long)BuiltInCategory.OST_DuctCurves && c != (long)BuiltInCategory.OST_DuctFitting && c != (long)BuiltInCategory.OST_DuctAccessory);
        }

        internal static NutKL TaoNut(Document doc, Element e)
        {
            var n = new NutKL { Id = Compat.Id(e.Id), UniqueId = e.UniqueId };
            if (e is Duct d)
            {
                n.Loai = LoaiNutKL.Ong;
                var hinh = (doc.GetElement(d.GetTypeId()) as DuctType)?.Shape ?? ConnectorProfileType.Rectangular;
                n.HinhOng = hinh == ConnectorProfileType.Round ? HinhCong.Tron : hinh == ConnectorProfileType.Oval ? HinhCong.Oval : HinhCong.ChuNhat;
                n.RongMm = SoMm(e, BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
                n.CaoMm = SoMm(e, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM);
                n.DuongKinhMm = SoMm(e, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
                n.Ho = d.DuctType?.FamilyName;
                n.Kieu = d.DuctType?.Name;
            }
            else if (e is FlexDuct flex)
            {
                n.Loai = LoaiNutKL.OngMem;
                n.Ho = (doc.GetElement(flex.GetTypeId()) as ElementType)?.FamilyName;
                n.Kieu = doc.GetElement(flex.GetTypeId())?.Name;
                n.DuongKinhMm = SoMm(e, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
                n.RongMm = SoMm(e, BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
                n.CaoMm = SoMm(e, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM);
            }
            else if (e is FamilyInstance fi)
            {
                if ((fi.Symbol?.FamilyName ?? "").StartsWith("XMEP_GD_", StringComparison.Ordinal) || (fi.Symbol?.FamilyName ?? "").StartsWith("HT_GD_", StringComparison.Ordinal))
                    return null;   // giá đỡ — không thuộc mạng
                n.Ho = fi.Symbol?.FamilyName;
                n.Kieu = fi.Symbol?.Name;
                long c = fi.Category == null ? 0 : Compat.Id(fi.Category.Id);
                if (c == (long)BuiltInCategory.OST_DuctFitting) n.Loai = LoaiPhuKien(PhuKienTheoKieu.Loai(fi));
                else if (c == (long)BuiltInCategory.OST_DuctAccessory) n.Loai = LoaiNutKL.PhuKienOng;
                else if (c == (long)BuiltInCategory.OST_DuctTerminal) n.Loai = LoaiNutKL.MiengGio;
                else n.Loai = LoaiNutKL.ThietBi;
                if (n.Loai == LoaiNutKL.Con)
                    n.DaiThanConMm = DaiThanCon(fi);
                if (n.Loai == LoaiNutKL.ThietBi)
                {
                    var mark = fi.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
                    n.TenThietBi = !string.IsNullOrWhiteSpace(mark) ? mark.Trim() : fi.Symbol?.Name;
                }
            }
            else return null;
            if (e is MEPCurve)
            {
                n.DaiOngMm = SoMm(e, BuiltInParameter.CURVE_ELEM_LENGTH);
                if (n.DaiOngMm <= 0 && e.Location is LocationCurve lc && lc.Curve.IsBound)
                    n.DaiOngMm = lc.Curve.Length * Mm;
            }
            n.TenHe = e.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)?.AsString();
            n.VietTatHe = e.get_Parameter(BuiltInParameter.RBS_SYSTEM_ABBREVIATION_PARAM)?.AsString();
            if (string.IsNullOrWhiteSpace(n.VietTatHe) && e.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM)?.AsElementId() is ElementId idHe
                && idHe != ElementId.InvalidElementId && doc.GetElement(idHe) is MEPSystemType loaiHe)
                n.VietTatLoaiHe = loaiHe.Abbreviation;
            if (n.Loai != LoaiNutKL.ThietBi && n.Loai != LoaiNutKL.MiengGio && n.Loai != LoaiNutKL.OngMem) n.LopBoc = LopBoc(doc, e);
            return n;
        }

        static LoaiNutKL LoaiPhuKien(PartType? p)
        {
            switch (p)
            {
                case PartType.Elbow: return LoaiNutKL.Cut;
                case PartType.Transition: return LoaiNutKL.Con;
                case PartType.Tee: return LoaiNutKL.Te;
                case PartType.Cross: return LoaiNutKL.Thap;
                case PartType.Wye:
                case PartType.LateralTee:
                case PartType.LateralCross:
                case PartType.Pants: return LoaiNutKL.Chac;
                case PartType.TapPerpendicular:
                case PartType.TapAdjustable:
                case PartType.SpudPerpendicular:
                case PartType.SpudAdjustable: return LoaiNutKL.Tap;
                case PartType.Union: return LoaiNutKL.Bich;
                case PartType.Cap: return LoaiNutKL.Nap;
                case PartType.Offset: return LoaiNutKL.LechTam;
                default: return LoaiNutKL.PhuKienKhac;
            }
        }

        static double? DaiThanCon(FamilyInstance fi)
        {
            double? Doc(Element e)
            {
                if (e == null) return null;
                var giaTri = new List<double>();
                foreach (var p in e.GetParameters("Duct_Length"))
                {
                    if (!p.HasValue) continue;
                    var kieu = p.Definition.GetDataType();
                    double mm;
                    if (p.StorageType == StorageType.Double && (kieu == SpecTypeId.Length || kieu == SpecTypeId.DuctSize))
                        mm = UnitUtils.ConvertFromInternalUnits(p.AsDouble(), UnitTypeId.Millimeters);
                    else
                        continue;
                    if (mm > 0 && !double.IsInfinity(mm)) giaTri.Add(Math.Round(mm, 2));
                }
                return giaTri.Count > 0 && giaTri.All(mm => mm == giaTri[0]) ? giaTri[0] : (double?)null;
            }

            return Doc(fi) ?? Doc(fi.Symbol);
        }

        static double SoMm(Element e, BuiltInParameter bip)
        {
            var p = e.get_Parameter(bip);
            return p != null && p.HasValue && p.StorageType == StorageType.Double ? Math.Round(p.AsDouble() * Mm, 2) : 0;
        }

        static Diem3 D3(XYZ p) => new Diem3(p.X * Mm, p.Y * Mm, p.Z * Mm);
        static Diem3 V3(XYZ p) => new Diem3(p.X, p.Y, p.Z);

        static CongKL TaoCong(Connector k)
        {
            var c = new CongKL { LaThan = k.ConnectorType == ConnectorType.Curve };
            try { c.Goc = D3(k.Origin); }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException) { c.Goc = Diem3.O; }   // đầu nối không có gốc: lấy theo đối tác (dưới)
            try
            {
                var cs = k.CoordinateSystem;
                c.Huong = V3(cs.BasisZ);
                c.TrucRong = V3(cs.BasisX);
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.InvalidOperationException || ex is Autodesk.Revit.Exceptions.ArgumentException)
            {
                // đầu nối Curve (thân ống) không có hệ trục: hướng lấy ngược đầu nối tap đối tác (Doc gán sau)
                c.Huong = Diem3.O;
                c.TrucRong = Diem3.O;
            }
            try
            {
                switch (k.Shape)
                {
                    case ConnectorProfileType.Round:
                        c.Hinh = HinhCong.Tron;
                        c.DuongKinhMm = Math.Round(k.Radius * 2 * Mm, 2);
                        break;
                    case ConnectorProfileType.Oval:
                        c.Hinh = HinhCong.Oval;
                        c.RongMm = Math.Round(k.Width * Mm, 2);
                        c.CaoMm = Math.Round(k.Height * Mm, 2);
                        break;
                    default:
                        c.Hinh = HinhCong.ChuNhat;
                        c.RongMm = Math.Round(k.Width * Mm, 2);
                        c.CaoMm = Math.Round(k.Height * Mm, 2);
                        break;
                }
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.InvalidOperationException || ex is Autodesk.Revit.Exceptions.ArgumentException)
            {
                // cỡ không đọc được (đầu nối Curve): để 0 → lấy theo đầu nối đối tác (Doc gán sau)
                c.RongMm = c.CaoMm = c.DuongKinhMm = 0;
            }
            return c;
        }

        internal const string ChuaRoDauTuyen = "Chưa xác định thiết bị đầu tuyến";

        internal static Dictionary<long, string> ThietBiDauTuyen(Document doc, IEnumerable<long> ids)
            => DocThietBiDauTuyen(doc, ids).ToDictionary(x => x.Key, x => x.Value.Ten);

        internal static Dictionary<long, (long? Id, string Ten)> DocThietBiDauTuyen(
            Document doc, IEnumerable<long> ids, Dictionary<long, long?> maTuyen = null)
        {
            var phanTu = ids.Distinct().Select(id => doc.GetElement(Compat.Id(id)))
                .Where(e => e != null).ToDictionary(e => Compat.Id(e.Id));
            var ketQua = new Dictionary<long, (long? Id, string Ten)>();
            var ke = new Dictionary<long, HashSet<long>>();
            var ungVien = new Dictionary<long, HashSet<long>>();
            var ungVienCuaHut = new Dictionary<long, HashSet<long>>();
            var nhan = new Dictionary<long, string>();
            bool LaThietBi(Element e) => e?.Category != null &&
                (Compat.Id(e.Category.Id) == (long)BuiltInCategory.OST_MechanicalEquipment ||
                 Compat.Id(e.Category.Id) == (long)BuiltInCategory.OST_ElectricalEquipment);
            long ThemTen(Element e)
            {
                long id = Compat.Id(e.Id);
                if (nhan.ContainsKey(id)) return id;
                var ma = e.get_Parameter(BuiltInParameter.RBS_ELEC_PANEL_NAME)?.AsString();
                if (string.IsNullOrWhiteSpace(ma)) ma = e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
                var fi = e as FamilyInstance;
                var ten = TenFamilyVaType(fi?.Symbol?.FamilyName, e.Name);
                nhan[id] = string.IsNullOrWhiteSpace(ma) ? ten + " · ID " + id : ma.Trim() + " · " + ten;
                return id;
            }
            (long? Id, string Ten) Nhan(IEnumerable<long> nguon)
            {
                var co = nguon.Take(2).ToArray();
                return co.Length == 1 ? ((long?)co[0], nhan[co[0]]) :
                    (null, co.Length == 0 ? ChuaRoDauTuyen : "Nhiều thiết bị đầu tuyến · cần kiểm");
            }
            var idsCanMa = maTuyen == null ? null : new HashSet<long>(phanTu.Keys);
            var canDoc = new Queue<Element>(phanTu.Values);
            while (canDoc.Count > 0)
            {
                var e = canDoc.Dequeue();
                long id = Compat.Id(e.Id);
                var cum = new HashSet<long>();
                var canh = new HashSet<long>();
                var chinh = new HashSet<long>();
                ungVien[id] = cum;
                var cuaHut = new HashSet<long>();
                ungVienCuaHut[id] = cuaHut;
                ke[id] = canh;
                bool layMa = idsCanMa?.Contains(id) == true;
                long? maOng = null;
                bool nhieuMaOng = false;
                var cm = QuanLyDauNoi(e);
                if (cm != null)
                    foreach (Connector c in cm.Connectors)
                    {
                        if (!PhuKienTheoKieu.LaVatLy(c)) continue;
                        if (c.Domain == Domain.DomainHvac || c.Domain == Domain.DomainPiping)
                        {
                            var he = c.MEPSystem;
                            var dau = he?.BaseEquipment;
                            if (LaThietBi(dau)) chinh.Add(ThemTen(dau));
                            if (layMa && he is Autodesk.Revit.DB.Plumbing.PipingSystem)
                            {
                                long ma = Compat.Id(he.Id);
                                nhieuMaOng |= maOng.HasValue && maOng.Value != ma;
                                maOng = ma;
                            }
                        }
                        if (!c.IsConnected) continue;
                        foreach (Connector r in c.AllRefs)
                        {
                            var owner = r.Owner;
                            if (owner == null || owner.Id == e.Id || r.Domain != c.Domain ||
                                !PhuKienTheoKieu.LaVatLy(r) || !c.IsConnectedTo(r)) continue;
                            if (LaThietBi(owner))
                            {
                                // Cả cửa hút và cửa đẩy của quạt đều xác định cùng một thiết bị của tuyến gió.
                                if (r.Domain == Domain.DomainCableTrayConduit || r.Domain == Domain.DomainHvac ||
                                    (r.Domain == Domain.DomainPiping && r.Direction == FlowDirectionType.Out))
                                    cum.Add(ThemTen(owner));
                                else if (r.Domain == Domain.DomainPiping && r.Direction == FlowDirectionType.In)
                                    cuaHut.Add(ThemTen(owner));
                            }
                            else if (!LaThietBi(e))
                            {
                                long idKe = Compat.Id(owner.Id);
                                if (!phanTu.ContainsKey(idKe) &&
                                    (BocKLOngGio.LaMangGio(owner) || DocKLOngMang.HopLe(owner)))
                                {
                                    phanTu.Add(idKe, owner);
                                    canDoc.Enqueue(owner);
                                }
                                if (phanTu.ContainsKey(idKe)) canh.Add(idKe);
                            }
                        }
                    }
                if (layMa)
                    maTuyen[id] = e is Autodesk.Revit.DB.Electrical.CableTray mang &&
                        mang.RunId != ElementId.InvalidElementId ? Compat.Id(mang.RunId) :
                        nhieuMaOng ? null : maOng;
                cum.UnionWith(chinh);
                if (chinh.Count > 0) ketQua[id] = Nhan(chinh);
                else if (LaThietBi(e)) ketQua[id] = (null, ChuaRoDauTuyen);
            }
            var daXet = new HashSet<long>();
            foreach (long id in phanTu.Keys)
            {
                if (!daXet.Add(id)) continue;
                var thanhPhan = new List<long> { id };
                var dau = new HashSet<long>();
                var dauHut = new HashSet<long>();
                for (int i = 0; i < thanhPhan.Count; i++)
                {
                    long hien = thanhPhan[i];
                    dau.UnionWith(ungVien[hien]);
                    dauHut.UnionWith(ungVienCuaHut[hien]);
                    foreach (long lien in ke[hien])
                        if (daXet.Add(lien)) thanhPhan.Add(lien);
                }
                var ten = Nhan(dau.Count > 0 ? dau : dauHut);
                foreach (long x in thanhPhan)
                    if (!ketQua.ContainsKey(x)) ketQua[x] = ten;
            }
            foreach (var cap in nhan)
                if (ketQua.TryGetValue(cap.Key, out var daCo) && daCo.Id == null)
                    ketQua[cap.Key] = (cap.Key, cap.Value);
            return ketQua;
        }

        internal static string TenLoaiHe(Element e, bool ongGio)
        {
            if (e == null) return null;
            var doc = e.Document;
            var param = e.get_Parameter(ongGio ? BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM :
                BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
            if (param?.StorageType == StorageType.ElementId && doc.GetElement(param.AsElementId()) is MEPSystemType trucTiep)
                return trucTiep.Name;

            return TenLoaiHeTuDauNoi(e, ongGio);
        }

        internal static string TenLoaiHeTuDauNoi(Element e, bool ongGio)
        {
            var doc = e.Document;
            var cm = QuanLyDauNoi(e);
            if (cm == null) return null;
            var mien = ongGio ? Domain.DomainHvac : Domain.DomainPiping;
            bool DungMien(Connector c) => c.Domain == mien && PhuKienTheoKieu.LaVatLy(c);
            var cong = cm.Connectors.Cast<Connector>().Where(DungMien).ToList();
            string TenTuCong(IEnumerable<Connector> ds) => NoiTenRevit(ds
                .Select(c => c.MEPSystem).Where(he => he != null).Select(he => he.GetTypeId()).Distinct()
                .Select(id => (doc.GetElement(id) as MEPSystemType)?.Name));
            var ten = TenTuCong(cong);
            return !string.IsNullOrEmpty(ten) ? ten : TenTuCong(cong.Where(c => c.IsConnected)
                .SelectMany(c => c.AllRefs.Cast<Connector>().Where(r => r.Owner.Id != e.Id && DungMien(r) && c.IsConnectedTo(r))));
        }

        internal static string TenFamilyVaType(string family, string type)
            => string.Join(" · ", new[] { family, type }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal));

        internal static string NoiTenRevit(IEnumerable<string> ten)
            => string.Join(" / ", ten.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal)
                .OrderBy(s => s, StringComparer.Ordinal));

        static string MoTaLopBoc(Document doc, InsulationLiningBase lop, string tenMacDinh)
        {
            var type = doc.GetElement(lop.GetTypeId())?.Name;
            var ten = string.IsNullOrWhiteSpace(type) ? tenMacDinh : type;
            var day = (lop.Thickness * Mm).ToString("0.##", CultureInfo.InvariantCulture);
            return ten + " · " + day + " mm";
        }

        static string LopBoc(Document doc, Element e)
        {
            var ds = new List<string>();
            try
            {
                foreach (var id in InsulationLiningBase.GetInsulationIds(doc, e.Id))
                    if (doc.GetElement(id) is DuctInsulation di)
                        ds.Add(MoTaLopBoc(doc, di, "Bọc ngoài"));
                foreach (var id in InsulationLiningBase.GetLiningIds(doc, e.Id))
                    if (doc.GetElement(id) is DuctLining dl)
                        ds.Add("Lót trong · " + MoTaLopBoc(doc, dl, "Chưa rõ type"));
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException ex) { NhatKy.Loi("Bốc KL: đọc lớp bọc " + e.Id, ex); }
            return ds.Count == 0 ? null : string.Join(" / ", ds.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal));
        }
    }
    internal sealed class DongVatTuKL
    {
        public string Loai { get; set; }
        public string Ho { get; set; }
        public string Kieu { get; set; }
        public string Co { get; set; }
        public string DonVi { get; set; }
        public double SoLuong { get; set; }
        public int SoPhanTu { get; set; }
        public int ThieuChieuDai { get; set; }
        public string LopBoc { get; set; }
        public string TenRevit => DocMangKL.TenFamilyVaType(Ho, Kieu);
        public string He { get; set; }
        public List<long> Ids { get; set; }

        internal static string Nhom(NutKL n)
        {
            if (n.NgoaiPhamViVatTu) return null;
            switch (n.Loai)
            {
                case LoaiNutKL.Ong when n.HinhOng == HinhCong.Tron: return "Ống gió tròn";
                case LoaiNutKL.OngMem: return "Ống gió mềm";
                case LoaiNutKL.PhuKienOng: return "Van / phụ kiện ống gió";
                case LoaiNutKL.MiengGio: return "Miệng gió";
                case LoaiNutKL.ThietBi when n.Cong.Count > 0: return "Thiết bị HVAC";
                default: return null;
            }
        }

        static string CoVatTu(NutKL n)
        {
            string CoDauNoi(double d, double w, double h)
                => d > 0 ? "Ø" + MoTaKL.So(d) : w > 0 && h > 0 ? MoTaKL.So(w) + "×" + MoTaKL.So(h) : null;
            return CoDauNoi(n.DuongKinhMm, n.RongMm, n.CaoMm) ??
                string.Join(" / ", n.Cong.Select(c => CoDauNoi(c.DuongKinhMm, c.RongMm, c.CaoMm))
                    .Where(c => c != null).Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal));
        }

        internal static List<NutKL> DocNguon(Document doc, IEnumerable<NutKL> nut, bool tuyen)
        {
            var ds = nut.Where(n => Nhom(n) != null).ToDictionary(n => n.Id);
            if (tuyen)
            {
                // Mạng gia công dừng ở ống mềm. Thống kê vẫn lấy miệng gió nối trực tiếp sau ống mềm.
                foreach (var mem in ds.Values.Where(n => n.Loai == LoaiNutKL.OngMem).ToList())
                {
                    var e = doc.GetElement(Compat.Id(mem.Id));
                    if (e == null) continue;
                    foreach (var mieng in DocMangKL.NoiVoi(e).Where(x => x.Category != null &&
                        Compat.Id(x.Category.Id) == (long)BuiltInCategory.OST_DuctTerminal))
                    {
                        long id = Compat.Id(mieng.Id);
                        if (ds.ContainsKey(id)) continue;
                        var n = DocMangKL.TaoNut(doc, mieng);
                        if (n != null && n.Loai == LoaiNutKL.MiengGio) ds.Add(id, n);
                    }
                }
            }

            return ds.Values.ToList();
        }

        internal static List<DongVatTuKL> Gom(IEnumerable<NutKL> nut, IReadOnlyDictionary<long, string> heTheoId)
        {
            return nut.GroupBy(n => (Loai: Nhom(n), n.Ho, n.Kieu, Co: CoVatTu(n), n.LopBoc, He: heTheoId.TryGetValue(n.Id, out var he) ? he : null))
                .OrderBy(g => g.Key.Loai).ThenBy(g => g.Key.Ho).ThenBy(g => g.Key.Kieu).ThenBy(g => g.Key.Co).ThenBy(g => g.Key.LopBoc, StringComparer.Ordinal)
                .Select(g =>
                {
                    bool tinhMet = g.First().Loai == LoaiNutKL.Ong || g.First().Loai == LoaiNutKL.OngMem;
                    return new DongVatTuKL
                    {
                        Loai = g.Key.Loai, Ho = g.Key.Ho, Kieu = g.Key.Kieu, Co = g.Key.Co, LopBoc = g.Key.LopBoc, He = g.Key.He,
                        DonVi = tinhMet ? "m" : "cái",
                        SoLuong = tinhMet ? g.Sum(n => n.DaiOngMm) / 1000 : g.Count(),
                        SoPhanTu = g.Count(), ThieuChieuDai = tinhMet ? g.Count(n => n.DaiOngMm <= 0) : 0,
                        Ids = g.Select(n => n.Id).ToList(),
                    };
                }).ToList();
        }
    }
}
