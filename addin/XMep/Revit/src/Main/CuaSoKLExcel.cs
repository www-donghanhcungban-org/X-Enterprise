using System;
using System.Collections.Generic;
using Autodesk.Revit.DB.Events;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

using XMEP.Core.KhoiLuong;
using XMEP.Revit.Khung;
using RvDoc = Autodesk.Revit.DB.Document;
using RvId = Autodesk.Revit.DB.ElementId;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using System.Windows.Forms.Integration;

namespace XMEP.Revit.Lenh
{
    /// <summary>Một dòng của bảng KL trong hộp thoại (tiêu đề mục khi <see cref="Dong"/> = null).</summary>
    internal sealed class HangKL : INotifyPropertyChanged
    {
        public MucKL Muc;
        public DongKL Dong;
        internal string KhoaBoKL;
        internal List<DongKL> DongTrongNhom;
        internal int LuotQuet;
        internal string[] TenNguonRevit = Array.Empty<string>();
        // Các giá trị gia công thuộc dòng hiện tại. Nạp lại phạm vi sẽ dựng đối tượng HangKL mới.
        string _tenRevit, _moTa, _dienTich, _ghiChu, _ghiChuTuDong, _ghiChuTay;
        string _d, _e, _f, _g, _h, _i, _j, _k, _l, _n;
        public string TenRevit => _tenRevit ?? (_tenRevit = string.Join(" / ", TenNguonRevit));
        public string He { get; set; }
        public string DauTuyen { get; set; }
        public string NhomHe => CuaSoKL.NhanNhomHe(He);
        public string NhomDauTuyen => DauTuyen ?? DocMangKL.ChuaRoDauTuyen;
        internal string TenTuyenGop;
        internal int? SttTuyenGop;
        public string NhomTuyen => CuaSoKL.NhanTuyen(TenTuyenGop ?? Muc?.Ten ?? "Chưa xác định tuyến", NhomDauTuyen);

        public bool LaTieuDe => Dong == null;
        public bool CanKiem => Dong?.CanKiem != null;
        public bool DaBo { get; set; }
        public int DauCotSua { get; private set; }

        internal static int BitCot(char cot) => 1 << (cot - 'A');

        internal void DatDauSua(int dau)
        {
            if (DauCotSua == dau) return;
            DauCotSua = dau;
            Bao(nameof(DauCotSua));
        }
        public string Stt => Dong == null ? "" : (SttTuyenGop ?? Dong.Stt).ToString(CultureInfo.InvariantCulture);
        public string Ma
        {
            get => Dong?.Ma ?? "";
            set
            {
                if (Dong == null || Dong.Ma == value) return;
                Dong.Ma = value;
                _moTa = _dienTich = _ghiChu = _ghiChuTuDong = null;
                Bao(nameof(Ma));
                Bao(nameof(MoTa));
                Bao(nameof(DienTich));
                BaoGhiChu();
            }
        }
        public string MoTa => Dong != null ? (DaBo ? "Đã loại · " + MoTaDong : MoTaDong) :
            LuotQuet > 0 ? Muc.Ten + " · Vùng " + LuotQuet : Muc.Ten;
        string MoTaDong => _moTa ?? (_moTa = Dong.MoTa);
        public string D => _d ?? (_d = MoTaKL.So(Dong?.D));
        public string E => _e ?? (_e = MoTaKL.So(Dong?.E));
        public string F => _f ?? (_f = MoTaKL.So(Dong?.F));
        public string G => _g ?? (_g = MoTaKL.So(Dong?.G));
        public string H => _h ?? (_h = MoTaKL.So(Dong?.H));
        public string I => _i ?? (_i = MoTaKL.So(Dong?.I));
        public string J => _j ?? (_j = MoTaKL.So(Dong?.J));
        public string K => _k ?? (_k = MoTaKL.So(Dong?.K));
        public string L => _l ?? (_l = MoTaKL.So(Dong?.L));
        // Cột nhập sử dụng luồng lưu thủ công của bảng, qua cùng trình chỉnh sửa với cột Mã.
        public string OSoNhap { get; set; }
        internal void BaoDoiSo(string cot)
        {
            _d = _e = _f = _g = _h = _i = _j = _k = _l = _moTa = _dienTich = _ghiChu = _ghiChuTuDong = null;
            Bao(cot);
            Bao(nameof(MoTa));
            Bao(nameof(DienTich));
            BaoGhiChu();
        }

        public string N => Dong == null ? "" : _n ?? (_n = MoTaKL.So(Dong.N));
        public string R => Dong?.R;
        public string T => Dong?.T;
        public string KieuMoiGhepTuDong { get; set; }
        public string KieuMoiGhepSuaTay { get; set; }
        public string KieuMoiGhep => KieuMoiGhepSuaTay ?? KieuMoiGhepTuDong;
        public string DienTich => _dienTich ?? (_dienTich = Dong?.DienTichM2?.ToString("N3", CultureInfo.CurrentCulture));
        public string GhiChuTay
        {
            get => _ghiChuTay;
            set
            {
                if (_ghiChuTay == value) return;
                _ghiChuTay = value;
                _ghiChu = null;
            }
        }
        public bool TraTuRevit { get; set; }
        public string GhiChuTuDong => Dong == null ? "" : _ghiChuTuDong ?? (_ghiChuTuDong = string.Join(" · ", new[]
            { Dong.CanKiem == null ? null : "⚠ " + Dong.CanKiem, XuatExcelKL.GhiChuDong(Dong) }
            .Where(x => !string.IsNullOrEmpty(x))));
        public string GhiChuConLai => string.IsNullOrEmpty(GhiChuTay) || GhiChuTuDong.Length == 0
            ? GhiChuTuDong : " · " + GhiChuTuDong;
        public string GhiChu => _ghiChu ?? (_ghiChu = string.Join(" · ", new[] { GhiChuTay, GhiChuTuDong }
            .Where(x => !string.IsNullOrEmpty(x))));

        internal void BaoGhiChu()
        {
            Bao(nameof(GhiChuTay));
            Bao(nameof(GhiChuConLai));
            Bao(nameof(GhiChu));
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public void Bao(string ten) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(ten));
    }

    /// <summary>
    /// HỘP THOẠI BỐC KL (anh 23/11): danh sách KL đúng thứ tự sheet (mục → trục chính → khối nhánh), bấm dòng → chọn + zoom phần tử trong view đang mở,
    /// lọc dòng cần kiểm, đổi thứ tự nhánh (lớn trước / dọc trục), làm mới theo mô hình, XUẤT EXCEL. Cửa sổ không chặn (anh vừa xem
    /// vừa xoay mô hình), giao diện cực quang của XMEP.
    /// </summary>
    internal sealed class CuaSoKL : Window
    {
        static CuaSoKL _mo;
        static readonly List<CuaSoKL> _bangTrongPhien = new List<CuaSoKL>();
        bool _ketThuc;

        /// <summary>Bộ thử: cửa sổ đang mở (chụp ảnh giao diện).</summary>
        internal static CuaSoKL DangMo => _mo;

        readonly BangMau _m;
        RvDoc _doc;
        KetQuaKL _kq;
        List<NutKL> _nut;
        TuyChonKL _tc;
        readonly TuyChonBocKL _tuyChon;
        string _phamVi;
        RvId _viewId;
        RvId _viewTuyenId;
        List<long> _chon;
        bool _quetVung;
        List<KhungQuetKL> _khungQuet = new List<KhungQuetKL>();
        List<KhungQuetKL> _khungDaDocLai;
        List<long> _phanTuDaDocLai;
        readonly HashSet<RvId> _phanTuVungCanDoc = new HashSet<RvId>();
        Autodesk.Revit.ApplicationServices.Application _ungDungTheoDoi;
        Dictionary<long, string> _dauVungQuet = new Dictionary<long, string>();
        readonly Dictionary<long, int> _thuTuVung = new Dictionary<long, int>();
        bool _diToiDong;
        bool _dangDoiPhamVi;
        List<TuyenTraKL> _tuyen = new List<TuyenTraKL>();
        TuyenTraKL _tuyenDangMo;
        Dictionary<MucKL, MucKL> _tuyenGop = new Dictionary<MucKL, MucKL>();
        readonly List<HangKL> _dongTraKL = new List<HangKL>();
        List<HangKL> _hang = new List<HangKL>();
        ICollectionView _xem;
        DataGrid _luoi, _luoiVatTu, _luoiDat;
        Button _nutVatTu;
        List<DongVatTuKL> _vatTu = new List<DongVatTuKL>();

        List<NutKL> _nguonVatTu;
        Dictionary<long, string> _loaiHeOngGio = new Dictionary<long, string>();
        readonly HashSet<string> _khoaBoKL = new HashSet<string>(StringComparer.Ordinal);
        sealed class MaNguonKL
        {
            internal readonly string GiaTri;
            internal MaNguonKL(string giaTri) { GiaTri = giaTri; }
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DongKL, MaNguonKL> MaNguonTheoDong =
            new System.Runtime.CompilerServices.ConditionalWeakTable<DongKL, MaNguonKL>();
        readonly Dictionary<string, string> _maTayKL = new Dictionary<string, string>(StringComparer.Ordinal);
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DongKL, double?[]> SoNguonTheoDong =
            new System.Runtime.CompilerServices.ConditionalWeakTable<DongKL, double?[]>();
        readonly Dictionary<string, Dictionary<int, double?>> _soTayKL =
            new Dictionary<string, Dictionary<int, double?>>(StringComparer.Ordinal);
        BangMoiGhepExcel _bangMoiGhepOngGio;
        readonly Dictionary<string, string> _moiGhepTayKL = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly Dictionary<string, string> _ghiChuTayKL = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly HashSet<DongKL> _dongDaBo = new HashSet<DongKL>();
        readonly HashSet<DongKL> _dongDuoiLMin = new HashSet<DongKL>();
        readonly TextBox _oLMin;
        double _lMinMm;
        Button _nutBoKL;
        CheckBox _hienDongDaBo;
        double _tongDienTich;
        Border _hangTongBang;
        TextBlock _tongSoLuongBang, _tongDienTichBang;
        bool _dangXemVatTu;
        readonly Dictionary<string, DataGridColumn> _cotBang = new Dictionary<string, DataGridColumn>(StringComparer.Ordinal);
        readonly Dictionary<string, DataGridColumn> _cotDatHang = new Dictionary<string, DataGridColumn>(StringComparer.Ordinal);
        StackPanel _cay;
        TextBlock _oPhu, _oCamXuc, _oTrangThai;
        TextBox _oSheet, _tuKhoa;
        OUnicode _nhapTenSheet;
        TextBlock _demTuyen, _tieuDeBang;
        Button _nutVeToanBo;
        Button _nutKiemKLTong;
        HashSet<RvId> _chonKiemKL;
        ICollection<RvId> _chonTruocKiemKL;
        ProgressBar _dangDoc;
        StackPanel _tienTrinh;
        TextBlock _phanTram;
        bool _coKetQua;
        Button _nutXuat, _nutThemSheet, _nutBoTatCa;
        Button _nutCapNhatKL;
        ToggleButton _locTatCa, _locKiem, _locDat;
        readonly CheckBox _gopDatHang;
        int _loc;   // 0 theo vị trí, 1 cần kiểm, 2 đặt hàng
        bool _dangXuat;
        readonly MenuHeBocKL _menuHe;
        readonly Grid _thanOngGio;
        readonly Grid _phanHe;
        readonly Dictionary<string, CuaSoKLOngMang> _bangTheoHe = new Dictionary<string, CuaSoKLOngMang>();
        readonly TextBlock _phuChung, _tongChung;
        CuaSoKLOngMang _ongMang;
        string _heHien=MenuHeBocKL.OngGio;
        Button _nutXem3D, _nutVe3D;
        List<long> _chonXem3D;
        bool _dangXem3D;

        internal static void MoTuMenu(Autodesk.Revit.UI.UIApplication app,RvDoc doc,string he)
        {
            if (!ChuyenBang(doc))
            {
                var tc=BocKLOngGio.TuyChon(doc,out var tuyChon);
                Hien(app,doc,new KetQuaKL(),new List<NutKL>(),tc,tuyChon,"Chọn phạm vi bốc khối lượng",null,null);
            }
            _mo.ChonHeMenu(he);
            _mo.HienLai();
        }

        internal static bool MoLai(RvDoc doc)
        {
            if (!ChuyenBang(doc)) return false;
            _mo.HienLai();
            return true;
        }

        static bool ChuyenBang(RvDoc doc)
        {
            foreach (var w in _bangTrongPhien.Where(b => b._doc?.IsValidObject != true).ToArray())
            {
                w._ketThuc = true;
                w.Close();
            }
            var bang = _bangTrongPhien.FirstOrDefault(w => Compat.CungTaiLieu(w._doc, doc));
            if (_mo != bang) _mo?.AnBang();
            _mo = bang;
            return bang != null;
        }

        internal static void DongPhien()
        {
            foreach (var w in _bangTrongPhien.ToArray())
            {
                w._ketThuc = true;
                w.Close();
            }
        }

        internal void AnBang()
        {
            if (_dangDoiPhamVi || _dangXuat || _ongMang?.DangBan == true) return;
            _ongMang?.HuyDinhVi();
            LuuViTri(this);
            Hide();
        }

        void HienLai()
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        void HienTieuDe(TextBlock phu,TextBlock tong)
        {
            _phuChung.SetBinding(TextBlock.TextProperty,new Binding(nameof(TextBlock.Text)){Source=phu,Mode=BindingMode.OneWay});
            _tongChung.SetBinding(TextBlock.TextProperty,new Binding(nameof(TextBlock.Text)){Source=tong,Mode=BindingMode.OneWay});
        }

        static void AnChuTieuDeKhiTrong(TextBlock chu)
        {
            var kieu = new Style(typeof(TextBlock), chu.Style);
            var trigger = new DataTrigger
            {
                Binding = new Binding(nameof(TextBlock.Text)) { RelativeSource = RelativeSource.Self },
                Value = ""
            };
            trigger.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
            kieu.Triggers.Add(trigger);
            chu.Style = kieu;
        }

        internal bool DangHien(CuaSoKLOngMang bang) => _mo == this && ReferenceEquals(_ongMang, bang);
        internal int[] VungCheCuaSo() => VungChe();
        internal bool DangBocPhamVi => _dangDoiPhamVi || _dangXuat;

        CuaSoKLOngMang LayBangHe(string he)
        {
            if (_bangTheoHe.TryGetValue(he, out var bang)) return bang;
            bang = new CuaSoKLOngMang(this, _doc, _m, he);
            bang.NoiDung.Visibility = Visibility.Collapsed;
            _bangTheoHe.Add(he, bang);
            _phanHe.Children.Add(bang.NoiDung);
            return bang;
        }
        internal void KhoaMenu(bool khoa)
        {
            _menuHe.IsEnabled = !khoa;
            CapNhatNutBangKL();
        }

        void ChonHeMenu(string he)
        {
            if(_dangDoiPhamVi||_dangXuat||_ongMang?.DangBan==true||_heHien==he)return;
            _ongMang?.HuyDinhVi();
            (_ongMang?.NoiDung ?? _thanOngGio).Visibility = Visibility.Collapsed;
            _heHien = he;
            _menuHe.DanhDau(he);
            if (he == MenuHeBocKL.OngGio)
            {
                _ongMang = null;
                _thanOngGio.Visibility = Visibility.Visible;
                HienTieuDe(_oPhu, _oCamXuc);
                CapNhatNutBangKL();
                return;
            }
            _ongMang = LayBangHe(he);
            _ongMang.HienDuLieu();
            _ongMang.NoiDung.Visibility = Visibility.Visible;
            HienTieuDe(_ongMang.Phu, _ongMang.DongTongHop);
            CapNhatNutBangKL();
        }

        public static void Hien(Autodesk.Revit.UI.UIApplication app, RvDoc doc, KetQuaKL kq, List<NutKL> nut, TuyChonKL tc, TuyChonBocKL tuyChon, string phamVi,
            RvId viewId, List<long> chon, bool quetVung = false, bool giuCuaSo = false, Action<CuaSoKL> truocNap = null,
            RvId viewTuyenId = null, bool napNen = false)
        {
            bool daMo = ChuyenBang(doc);
            if (napNen && daMo) throw new InvalidOperationException("Đã có bảng, không ghi đè.");
            if (giuCuaSo && daMo)
            {
                var tenCu = _mo._kq.Muc.Where(m => m.Khoa != null).GroupBy(m => m.Khoa).ToDictionary(g => g.Key, g => g.First().Ten);
                foreach (var m in kq.Muc)
                    if (m.Khoa != null && tenCu.TryGetValue(m.Khoa, out var ten)) m.Ten = ten;
                _mo._tuyenDangMo = null;
                _mo._tuKhoa.Clear();
                _mo._loc = 0;
                _mo.DatChip();
                _mo.Nap(doc, kq, nut, tc, phamVi, viewId, chon, quetVung, viewTuyenId);
                _mo._oTrangThai.Text = "Đã bốc khối lượng theo phạm vi mới.";
                return;
            }
            if (daMo)
            {
                if ((viewId != null || chon?.Count > 0 || quetVung) &&
                    !_mo._dangDoiPhamVi && !_mo._dangXuat && _mo._ongMang?.DangBan != true)
                {
                    _mo.ChonHeMenu(MenuHeBocKL.OngGio);
                    _mo.Nap(doc, kq, nut, tc, phamVi, viewId, chon, quetVung, viewTuyenId);
                }
                _mo.HienLai();
                return;
            }
            var w = new CuaSoKL(BangMau.NenSangBocKL, tuyChon);
            truocNap?.Invoke(w);
            w.Nap(doc, kq, nut, tc, phamVi, viewId, chon, quetVung, viewTuyenId);
            new WindowInteropHelper(w).Owner = app.MainWindowHandle;
            // anh 23/11: "bản quá to bấm tích thì bị che hết" → mặc định DẢI DƯỚI màn có Revit (rộng hết, cao 32 %), anh kéo / đổi cỡ thì lần sau
            // mở đúng chỗ đó (kể cả màn thứ hai); nội dung co / giãn theo tỷ lệ chung; bấm dòng zoom phần tử vào phần màn KHÔNG bị cửa sổ che
            ViTriCuaSo.CanGiuaLon(w, (FrameworkElement)w.Content, app.MainWindowHandle, RongThietKe, CaoThietKe, vung => ViTriMo(w, vung));
            w.Closing += (s, e) =>
            {
                if (w._ketThuc) return;
                e.Cancel = true;
                w.Dispatcher.BeginInvoke(new Action(w.AnBang));
            };
            _mo = w;
            _bangTrongPhien.Add(w);
            w.Closed += (s, e) =>
            {
                if (w._ungDungTheoDoi != null) w._ungDungTheoDoi.DocumentChanged -= w.KhiMoHinhDoi;
                _bangTrongPhien.Remove(w);
                if (_mo == w) _mo = null;
            };
            if (!napNen) w.Show();
        }

        internal static List<long> NapLaiVungDangMo(Autodesk.Revit.UI.UIApplication app, RvDoc doc,
            List<KhungQuetKL> khung, Dictionary<long, int> thuTu, HashSet<string> daBo, Dictionary<string, string> ghiChu, int cheDo)
        {
            App.KhoiTaoLenhBocKL();
            if (khung.Count == 0) throw new InvalidOperationException("Không có khung quét để chuyển.");
            if (_bangTrongPhien.Any(w => Compat.CungTaiLieu(w._doc, doc)))
                throw new InvalidOperationException("Đã có bảng trong bản mới. Giữ lại hai phạm vi để tránh ghi đè.");
            var thuTuMoi = new Dictionary<long, int>();
            var phanTu = KhungQuetKL.Doc(doc, khung, BocKLOngGio.LoaiMang, thuTuCu: thuTu, thuTuMoi: thuTuMoi);
            var ids = phanTu.Select(e => Compat.Id(e.Id)).ToList();
            var nut = BocKLOngGio.DocVungChon(doc, phanTu);
            var tc = BocKLOngGio.TuyChon(doc, out var tuyChon);
            var kq = BocKLOngGio.TinhKiemNguon(nut, tc, true);
            var view = doc.GetElement(khung[0].ViewId) as Autodesk.Revit.DB.View;
            Hien(app, doc, kq, nut, tc, tuyChon, BocKLOngGio.NhanVungQuet(view, khung.Count, ids.Count),
                null, ids, quetVung: true, truocNap: w =>
                {
                    w.ShowActivated = false;
                    w._loc = cheDo;
                    w._locTatCa.IsChecked = cheDo == 0;
                    w._locKiem.IsChecked = cheDo == 1;
                    w._locDat.IsChecked = cheDo == 2;
                    w._khungQuet = khung;
                    w._khoaBoKL.UnionWith(daBo);
                    foreach (var cap in ghiChu) w._ghiChuTayKL.Add(cap.Key, cap.Value);
                    foreach (var cap in thuTuMoi) w._thuTuVung.Add(cap.Key, cap.Value);
                    w._dauVungQuet = KhungQuetKL.DauVet(phanTu);
                });
            _mo._oTrangThai.Text = "Đã cập nhật " + khung.Count + " khung theo đúng cao độ tầng.";
            return ids;
        }

        /// <summary>Cỡ thiết kế (DIP) trước khi co / giãn theo màn hình.</summary>
        internal const double RongThietKe = 1460, CaoThietKe = 940;

        /// <summary>Chỗ + cỡ cửa sổ anh đặt lần trước (cấp người dùng, mọi dự án).</summary>
        internal const string KhoaViTri = "BocKLOngGio.CuaSoGon";

        /// <summary>Phần cao vùng làm việc của dải dưới mặc định.</summary>
        internal const double PhanCaoDaiDuoi = 0.32;

        /// <summary>Chỗ mở: chỗ anh đặt lần trước nếu còn trên một màn đang cắm; không thì dải dưới màn có Revit.</summary>
        static Rect ViTriMo(Window w, Rect vung)
        {
            var nho = CaiDat.DocCap<ViTriCuaSoKL>(KhoaViTri, null, false, out _, out _);
            if (nho != null && nho.Rong >= 400 && nho.Cao >= 240)
            {
                var r = new Rect(nho.Trai, nho.Tren, nho.Rong, nho.Cao);
                // thanh tiêu đề (dải 40 DIP trên cùng) phải nằm trên một màn đang cắm — màn đã rút thì về mặc định. Còn thì KẸP vào vùng làm việc của màn
                // CHỨA chỗ nhớ (soát 23/11 chiều #6: chỗ nhớ cao hơn vùng / đổi độ phân giải → hàng chân Xuất Excel / Đóng nằm dưới taskbar)
                if (ViTriCuaSo.TrenManHinh(w, new Rect(r.Left + 40, r.Top, Math.Max(10, r.Width - 80), 40))) return ViTriCuaSo.KepVaoManChua(w, r);
            }
            return DaiDuoi(vung);
        }

        internal static Rect DaiDuoi(Rect vung)
        {
            double cao = Math.Min(vung.Height, Math.Max(284, Math.Round(vung.Height * PhanCaoDaiDuoi)));
            return new Rect(vung.Left, vung.Bottom - cao, vung.Width, cao);
        }

        static void LuuViTri(Window w)
        {
            if (w.WindowState != WindowState.Normal || w.ActualWidth < 400 || w.ActualHeight < 240) return;
            try { CaiDat.Luu(KhoaViTri, new ViTriCuaSoKL { Trai = w.Left, Tren = w.Top, Rong = w.ActualWidth, Cao = w.ActualHeight }, null, false); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) { NhatKy.Loi("Bốc KL: nhớ chỗ cửa sổ", ex); }
        }

        /// <summary>Bộ thử: vùng che hiện tại.</summary>
        internal int[] VungCheThu => VungChe();

        /// <summary>Bộ thử: nút Xuất Excel (đo đáy hàng chân so với vùng làm việc).</summary>
        internal Button NutXuatThu => _nutXuat;

        /// <summary>Vùng màn hình (điểm ảnh) cửa sổ đang che — để zoom đặt phần tử ra chỗ không bị che.</summary>
        int[] VungChe()
        {
            if (!IsVisible || WindowState == WindowState.Minimized) return null;
            var src = PresentationSource.FromVisual(this);
            if (src?.CompositionTarget == null) return null;
            var m = src.CompositionTarget.TransformToDevice;
            var a = m.Transform(new Point(Left, Top));
            var b = m.Transform(new Point(Left + ActualWidth, Top + ActualHeight));
            return new[] { (int)Math.Round(a.X), (int)Math.Round(a.Y), (int)Math.Round(b.X), (int)Math.Round(b.Y) };
        }

        internal static void ThemBenPhai(DockPanel thanh, params FrameworkElement[] cacMuc)
        {
            foreach (var muc in cacMuc)
            {
                muc.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(muc, Dock.Right);
                thanh.Children.Add(muc);
            }
        }

        internal Button NutTimTuRevit(Action tim)
        {
            var nut = NutChucNang("Tìm từ Revit");
            nut.FontWeight = FontWeights.SemiBold;
            nut.Padding = new Thickness(8, 4, 8, 4);
            nut.Background = BangMau.Co(BangMau.Mau(0xBAD1DE));
            nut.BorderBrush = BangMau.Co(BangMau.Mau(0x48758B));
            nut.ToolTip = "Chọn phần tử trên mô hình rồi bấm để tới dòng trong bảng KL.";
            System.Windows.Automation.AutomationProperties.SetName(nut, "Tìm từ phần chọn Revit");
            nut.Click += (s, e) => tim();
            return nut;
        }

        internal static MenuItem MucXemDongRevit(Action xem)
        {
            var muc = new MenuItem { Header = "Xem dòng đã chọn trên Revit", IsEnabled = xem != null };
            muc.Click += (s, e) => xem?.Invoke();
            return muc;
        }
        internal Button NutTuyChon(Action<ContextMenu> themMuc)
        {
            var b = GiaoDien.Nut(this, "Tùy chọn ▾", null, "NutNho");
            b.ToolTip = "Các tùy chọn của bảng khối lượng.";
            b.Click += (s, e) =>
            {
                var menu = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Bottom };
                themMuc(menu);
                b.ContextMenu = menu;
                menu.Opened += (o, a) => NutSangKL.Dat(b, true);
                menu.Closed += (o, a) => NutSangKL.Dat(b, false);
                menu.IsOpen = true;
            };
            return b;
        }

        internal static MenuItem MucBatTat(CheckBox o)
        {
            var muc = new MenuItem { Header = o.Content, IsEnabled = o.IsEnabled,
                IsCheckable = true, IsChecked = o.IsChecked == true };
            muc.Click += (s, e) => o.IsChecked = muc.IsChecked;
            return muc;
        }

        internal static MenuItem MucLenh(Button b)
        {
            var muc = new MenuItem { Header = b.Content, IsEnabled = b.IsEnabled, ToolTip = b.ToolTip };
            muc.Click += (s, e) =>
            {
                if (b.IsEnabled) b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            return muc;
        }

        internal MenuItem MucXoaTatCaKL() => MucLenh(_nutBoTatCa);

        static readonly Brush NenLoaiKL = BangMau.Co(BangMau.Mau(0xF1CDC5));
        static readonly Brush VienLoaiKL = BangMau.Co(BangMau.Mau(0xA45A49));
        static readonly Brush ChuLoaiKL = BangMau.Co(BangMau.Mau(0x752D20));

        internal static void DatNhanNutLoaiKL(Button nut, bool khoiPhuc, bool nhom)
        {
            nut.Content = khoiPhuc ? "Khôi phục KL" : nhom ? "Loại nhóm khỏi KL" : "Loại dòng khỏi KL";
            nut.FontWeight = FontWeights.SemiBold;
            if (khoiPhuc)
            {
                nut.ClearValue(BackgroundProperty);
                nut.ClearValue(BorderBrushProperty);
                nut.ClearValue(ForegroundProperty);
            }
            else
            {
                nut.Background = NenLoaiKL;
                nut.BorderBrush = VienLoaiKL;
                nut.Foreground = ChuLoaiKL;
            }
            nut.ToolTip = khoiPhuc ? "Đưa dòng đang chọn trở lại bảng khối lượng." :
                nhom ? "Loại toàn bộ các dòng thuộc nhóm đặt hàng đang chọn. Có thể khôi phục ở mục Hiện dòng đã bỏ." :
                "Loại dòng đang chọn khỏi khối lượng. Có thể khôi phục ở mục Hiện dòng đã bỏ.";
            ToolTipService.SetShowOnDisabled(nut, true);
        }

        internal static Grid CumNutPhamViKL(Button caView, Button quetVung, Button chonTuyen)
        {
            var cum = new Grid { Margin = new Thickness(-2, 0, -2, 5) };
            cum.ColumnDefinitions.Add(new ColumnDefinition());
            cum.ColumnDefinitions.Add(new ColumnDefinition());
            cum.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cum.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumnSpan(caView, 2);
            Grid.SetRow(chonTuyen, 1);
            Grid.SetRow(quetVung, 1);
            Grid.SetColumn(quetVung, 1);
            foreach (var nut in new[] { caView, chonTuyen, quetVung })
            {
                nut.MinWidth = 0;
                nut.Margin = new Thickness(2, 0, 2, 3);
                nut.Padding = new Thickness(3, 3, 3, 3);
                cum.Children.Add(nut);
            }
            return cum;
        }

        internal static Grid ThanBangKL(BangMau m, FrameworkElement tuyen, FrameworkElement bang)
        {
            var than = new Grid { Margin = new Thickness(18, 0, 18, 0) };
            than.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            than.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            than.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var theTuyen = GiaoDien.The(m, tuyen);
            theTuyen.Background = BangMau.NenTuyenKL;
            than.Children.Add(theTuyen);
            var theBang = GiaoDien.The(m, bang, new Thickness(2));
            Grid.SetColumn(theBang, 2);
            than.Children.Add(theBang);
            return than;
        }

        Style _kieuTieuDeCotKL;

        internal void DatTieuDeCotKL(DataGrid bang)
        {
            if (_kieuTieuDeCotKL == null)
            {
                var style = new Style(typeof(DataGridColumnHeader), TryFindResource("TieuDeCot") as Style);
                style.Setters.Add(new Setter(Control.BackgroundProperty, BangMau.Co(BangMau.Mau(0xBAC3C9))));
                style.Setters.Add(new Setter(Control.ForegroundProperty, _m.Chu));
                style.Setters.Add(new Setter(Control.BorderBrushProperty, BangMau.Co(BangMau.Mau(0x8799A6))));
                style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
                style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(7, 3, 7, 3)));
                style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
                style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 30.0));
                var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
                hover.Setters.Add(new Setter(Control.BackgroundProperty, BangMau.Co(BangMau.Mau(0xAEBCC6))));
                style.Triggers.Add(hover);
                _kieuTieuDeCotKL = style;
            }
            bang.CanUserResizeColumns = true;
            bang.ColumnHeaderStyle = _kieuTieuDeCotKL;
            bang.RowHeight = 22;
            bang.EnableRowVirtualization = true;
            bang.EnableColumnVirtualization = true;
            ScrollViewer.SetHorizontalScrollBarVisibility(bang, ScrollBarVisibility.Visible);
            ScrollViewer.SetCanContentScroll(bang, true);
            ScrollViewer.SetIsDeferredScrollingEnabled(bang, true);
            VirtualizingPanel.SetVirtualizationMode(bang, VirtualizationMode.Recycling);
            VirtualizingPanel.SetIsVirtualizingWhenGrouping(bang, true);
            VirtualizingPanel.SetScrollUnit(bang, ScrollUnit.Pixel);
            VirtualizingPanel.SetCacheLengthUnit(bang, VirtualizationCacheLengthUnit.Page);
            VirtualizingPanel.SetCacheLength(bang, new VirtualizationCacheLength(0.75));
            var cuon = new CuonBangKL(bang);
            bang.PreviewMouseWheel += cuon.NhanCuon;
        }

        internal static DockPanel ThanhLoaiBangKL(params ToggleButton[] nuts)
        {
            var thanh = new DockPanel { LastChildFill = false };
            var trai = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var nut in nuts) trai.Children.Add(nut);
            DockPanel.SetDock(trai, Dock.Left);
            thanh.Children.Add(trai);
            return thanh;
        }

        internal static void ThemThanhBangKL(DockPanel bang, DockPanel thanh)
        {
            var hang = new Viewbox
            {
                Child = thanh, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(9, 5, 9, 4)
            };
            DockPanel.SetDock(hang, Dock.Top);
            bang.Children.Add(hang);
        }

        internal static ToggleButton NutLoaiBangKL(Window host, string nhan, bool chon)
        {
            var nut = new RadioButton
            {
                Content = nhan, IsChecked = chon, Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(12, 4, 12, 4)
            };
            if (host.TryFindResource("Loc") is Style style)
                nut.Style = style;
            return nut;
        }

        internal static Thickness LeChanKL => new Thickness(18, 10, 18, 14);

        CuaSoKL(BangMau m, TuyChonBocKL tuyChon)
        {
            _m = m;
            _tuyChon = tuyChon ?? new TuyChonBocKL();
            if (!_tuyChon.DaThemCotDienTich)
            {
                if (_tuyChon.CotExcelAn != null)
                    _tuyChon.CotExcelAn = string.Join(",", _tuyChon.CotExcelAn.Split(',').Where(c => c != "O"));
                _tuyChon.DaThemCotDienTich = true;
            }
            if (!_tuyChon.DaHienCotLopBoc)
            {
                if (_tuyChon.CotExcelAn != null)
                    _tuyChon.CotExcelAn = string.Join(",", _tuyChon.CotExcelAn.Split(',').Where(c => c != "R"));
                _tuyChon.DaHienCotLopBoc = true;
            }
            if (!_tuyChon.DaNhomBangTheoHe)
            {
                var an = XuatExcelKL.DocCotAn(_tuyChon.CotExcelAn);
                an.Add(nameof(HangKL.He));
                _tuyChon.CotExcelAn = string.Join(",", an);
                _tuyChon.DaNhomBangTheoHe = true;
            }
            Title = "X-MEP · Bốc KL MEP";
            ShowInTaskbar = true;
            ResizeMode = ResizeMode.CanResize;
            GiaoDien.ApDung(this, m);
            var goc = new Grid { Background = m.NenThan, Margin = new Thickness(0, 6, 0, 0) };
            goc.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            goc.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _thanOngGio=goc;
            var khung=new DockPanel{Background=m.NenThan};
            GiaoDien.KhungMem(this, khung);
            Content = khung;
            NutSangKL.TheoDoiBam(this);

            // đầu cực quang
            _menuHe=new MenuHeBocKL(this,m,MenuHeBocKL.OngGio,ChonHeMenu);
            _nutXem3D=NutChucNang("Xem 3D",null);
            _nutVe3D=NutChucNang("Về view trước",null);
            _nutXem3D.ToolTip="Mở view 3D cắt quanh dòng KL đang chọn";
            _nutXem3D.Click+=(s,e)=>Xem3DHeHien(false);
            _nutVe3D.Click+=(s,e)=>Xem3DHeHien(true);
            _nutKiemKLTong = NutChucNang("Kiểm tra KL tổng");
            _nutKiemKLTong.ToolTip = "Tô sáng bằng vùng chọn Revit tất cả phần tử đã tính trong các hệ của bảng KL.";
            _nutKiemKLTong.Click += (s, e) => AnToan("kiểm tra KL tổng", KiemTraKLTong);
            _menuHe.DatNutXem(_nutKiemKLTong,_nutXem3D,_nutVe3D);
            var dau = GiaoDien.DauCucQuang(this, m, BieuTuong.AnhLenh(BocKLOngGio.TenLenh), GiaoDien.KhBang, "Bốc KL", true,
                out _, out _phuChung, out _tongChung, out _, gon: true, menu:_menuHe);
            AnChuTieuDeKhiTrong(_phuChung);
            AnChuTieuDeKhiTrong(_tongChung);
            _oPhu=new TextBlock();
            _oCamXuc=new TextBlock();
            HienTieuDe(_oPhu,_oCamXuc);
            DockPanel.SetDock(dau,Dock.Top);khung.Children.Add(dau);
            _phanHe = new Grid();
            _phanHe.Children.Add(goc);
            khung.Children.Add(_phanHe);

            // thanh lọc + thứ tự nhánh
            _locTatCa = Chip("Theo vị trí", 0);
            _locDat = Chip("Đặt hàng", 2);
            _locDat.ToolTip = "Gom theo quy cách gia công. Dòng có cảnh báo nằm trong Cần kiểm.";
            _locKiem = Chip("Cần kiểm", 1);
            var loc = ThanhLoaiBangKL(_locTatCa, _locDat, _locKiem);
            var nutPhamVi = CumNutPhamViKL(
                NutPhamVi("Cả view", "Bốc các tuyến trong view đang mở", PhamViBocKL.CaView),
                NutPhamVi("Quét vùng", "Kéo các vùng cần bốc. Bấm vào bảng KL hoặc bấm Esc để kết thúc.", PhamViBocKL.QuetVung),
                NutPhamVi("Chọn tuyến", "Chọn một ống trên mỗi tuyến rồi bấm Finish. Chọn tiếp trong cùng view sẽ cộng vào bảng.", PhamViBocKL.ChonTuyen));
            // Cây tuyến bên trái và bảng KL bên phải.
            var tra = new DockPanel { Margin = new Thickness(10) };
            var dauTra = new StackPanel();
            dauTra.Children.Add(nutPhamVi);
            dauTra.Children.Add(GiaoDien.Chu("Tuyến có khối lượng", 14, m.Chu, dam: true));
            _tuKhoa = new TextBox { VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Ví dụ: SAD, RAD, 129, AHU 1.2.1, 800x350" };
            System.Windows.Automation.AutomationProperties.SetName(_tuKhoa, "Tìm theo tên tuyến, mã hệ hoặc cỡ ống");
            var tim = new Grid();
            tim.Children.Add(_tuKhoa);
            var goiYTim = GiaoDien.Chu("Tên tuyến, hệ, cỡ ống…", 12, m.ChuPhu, xuongDong: false);
            goiYTim.VerticalAlignment = VerticalAlignment.Center;
            goiYTim.Margin = new Thickness(10, 0, 0, 0);
            goiYTim.TextTrimming = TextTrimming.CharacterEllipsis;
            goiYTim.IsHitTestVisible = false;
            tim.Children.Add(goiYTim);
            _tuKhoa.TextChanged += (s, e) =>
            {
                goiYTim.Visibility = _tuKhoa.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                DungCay();
            };
            _tuKhoa.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                var t = TuyenHien().FirstOrDefault();
                if (t != null) AnToan("mở tuyến", () => MoTuyen(t));
            };
            var tuRevit = NutTimTuRevit(() => AnToan("tìm từ Revit", TimTuRevit));
            tim.Margin = new Thickness(0, 5, 0, 0);
            dauTra.Children.Add(tim);
            _nutVeToanBo = GiaoDien.Nut(this, "Hiện cả bảng", null, "NutNho");
            _nutVeToanBo.Margin = new Thickness(0, 4, 0, 0);
            _nutVeToanBo.HorizontalAlignment = HorizontalAlignment.Left;
            _nutVeToanBo.Click += (s, e) => AnToan("hiện cả bảng", VeToanBo);
            dauTra.Children.Add(_nutVeToanBo);

            _demTuyen = GiaoDien.Chu("", 11.5, m.ChuPhu, xuongDong: false);
            _demTuyen.Margin = new Thickness(0, 5, 0, 4);
            dauTra.Children.Add(_demTuyen);
            DockPanel.SetDock(dauTra, Dock.Top);
            tra.Children.Add(dauTra);
            _cay = new StackPanel();
            tra.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _cay });
            _luoi = TaoLuoi();
            var bang = new DockPanel();
            var dauBang = loc;
            _nutVatTu = NutChucNang("Thiết bị / ống");
            _nutVatTu.Margin = new Thickness(6, 0, 0, 0);
            _nutVatTu.ToolTip = "Xem khối lượng miệng gió, van, thiết bị, ống tròn và ống mềm.";
            _nutVatTu.Click += (s, e) =>
            {
                _loc = 0;
                _hienDongDaBo.IsChecked = false;
                HienBangVatTu(!_dangXemVatTu);
                DatChip();
                LamTuoi();
                CapNhatTieuDeBang();
            };
            _nutVatTu.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(_nutVatTu, Dock.Left);
            dauBang.Children.Add(_nutVatTu);
            _tieuDeBang = GiaoDien.Chu("", 12, BangMau.ChuPhuDauKL, dam: true, xuongDong: false);
            _tieuDeBang.VerticalAlignment = VerticalAlignment.Center;
            _tieuDeBang.TextTrimming = TextTrimming.CharacterEllipsis;
            _tieuDeBang.Margin = new Thickness(8, 0, 8, 0);
            _tieuDeBang.MaxWidth = 170;
            _dangDoc = new ProgressBar { Width = 104, Height = 7, Minimum = 0, Maximum = 100, VerticalAlignment = VerticalAlignment.Center, Foreground = m.NhanMau };
            _phanTram = GiaoDien.Chu("", 12, BangMau.ChuPhuDauKL, dam: true, xuongDong: false);
            _phanTram.TextAlignment = TextAlignment.Right;
            _phanTram.MinWidth = 36;
            _phanTram.Margin = new Thickness(6, 0, 0, 0);
            _phanTram.VerticalAlignment = VerticalAlignment.Center;
            _tienTrinh = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            _tienTrinh.Children.Add(_dangDoc);
            _tienTrinh.Children.Add(_phanTram);
            var lMin = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 2, 0) };
            var nhanLMin = GiaoDien.Chu("L min (mm)", 12, m.ChuPhu, xuongDong: false);
            nhanLMin.VerticalAlignment = VerticalAlignment.Center;
            lMin.Children.Add(nhanLMin);
            _oLMin = new TextBox { Width = 48, Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
            _oLMin.ToolTip = "Bỏ dòng ống gió thẳng và đoạn nối tròn có chiều dài bốc nhỏ hơn mức nhập. Để trống hoặc nhập 0 để tắt.";
            System.Windows.Automation.AutomationProperties.SetName(_oLMin, "Chiều dài tối thiểu của ống gió thẳng, mm");
            _oLMin.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                AnToan("áp dụng L min", ApDungLMin);
            };
            _oLMin.LostKeyboardFocus += (s, e) => AnToan("áp dụng L min", ApDungLMin);
            lMin.Children.Add(_oLMin);
            DockPanel.SetDock(lMin, Dock.Left);
            dauBang.Children.Add(lMin);
            _nutBoKL = GiaoDien.Nut(this, "Loại dòng đang chọn", null, "NutPhu");
            _nutBoKL.Click += (s, e) => AnToan("cập nhật dòng KL", DoiBoKhoiKL);
            DatNhanNutLoaiKL(_nutBoKL, false, false);
            _hienDongDaBo = new CheckBox { Content = "Hiện dòng đã bỏ (0)", Foreground = m.Chu,
                Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            _hienDongDaBo.Checked += (s, e) => DoiDanhSachBoKL();
            _hienDongDaBo.Unchecked += (s, e) => DoiDanhSachBoKL();
            _nutCapNhatKL = NutCapNhatKL(CapNhatKL);
            _nutBoTatCa = GiaoDien.Nut(this, "Xóa toàn bộ KL", null, "NutPhu");
            _nutBoTatCa.Margin = new Thickness(8, 0, 0, 0);
            _nutBoTatCa.ToolTip = "Đưa bảng khối lượng của cả bảy hệ về trống và xóa các phạm vi đã bốc. Mô hình Revit giữ nguyên.";
            ToolTipService.SetShowOnDisabled(_nutBoTatCa, true);
            _nutBoTatCa.Click += (s, e) => AnToan("bỏ toàn bộ khối lượng", BoTatCa);
            var tuyChonBang = NutTuyChon(menu =>
            {
                var ids = _dangXemVatTu ? (_luoiVatTu.SelectedItem as DongVatTuKL)?.Ids :
                    _loc == 2 && !DangHienDongDaBo ? (_luoiDat.SelectedItem as DongDatHangGio)?.Ids :
                    (_luoi.SelectedItem as HangKL)?.Dong?.Ids;
                menu.Items.Add(MucXemDongRevit(ids?.Count > 0 ? (Action)(() => Chon(ids)) : null));
                menu.Items.Add(MucCotExcel());
                menu.Items.Add(MucBatTat(_hienDongDaBo));
                var thuTu = new MenuItem { Header = "Thứ tự nhánh cấp 2", IsEnabled = !_dangDoiPhamVi && !_dangXuat };
                thuTu.Items.Add(MucThuTu("Theo dọc trục (mặc định)", false));
                thuTu.Items.Add(MucThuTu("Nhánh lớn trước", true));
                menu.Items.Add(thuTu);
                menu.Items.Add(new Separator());
                menu.Items.Add(MucXoaTatCaKL());
            });
            _gopDatHang = new CheckBox
            {
                Content = "Gộp theo quy cách", IsChecked = _tuyChon.GopDatHangOngGio,
                Visibility = Visibility.Collapsed, Foreground = _m.Chu,
                Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Cộng các dòng cùng quy cách trong từng hệ. Bỏ tiêu đề từng tuyến. Bỏ tích để xem theo tuyến."
            };
            _gopDatHang.Click += (s, e) => AnToan("gộp bảng đặt hàng", () =>
            {
                _tuyChon.GopDatHangOngGio = _gopDatHang.IsChecked == true;
                NapBangDatHang();
                CapNhatTieuDeBang();
                LuuTuyChon();
            });

            _nutBoKL.Margin = new Thickness(6, 0, 0, 0);
            _nutCapNhatKL.Margin = new Thickness(6, 0, 6, 0);
            tuRevit.Margin = new Thickness(7, 0, 0, 0);
            tuyChonBang.Margin = new Thickness(7, 0, 0, 0);
            foreach (var muc in new[] { tuRevit, _nutCapNhatKL, _nutBoKL, tuyChonBang })
            {
                muc.VerticalAlignment = VerticalAlignment.Center;
                dauBang.Children.Add(muc);
            }
            ThemThanhBangKL(bang, dauBang);
            _luoiVatTu = TaoLuoiVatTu();
            DockPanel.SetDock(_gopDatHang, Dock.Left);
            dauBang.Children.Insert(dauBang.Children.IndexOf(_nutVatTu), _gopDatHang);
            _luoiDat = TaoLuoiDatHang();
            var cacBang = new Grid();
            cacBang.Children.Add(_luoi);
            cacBang.Children.Add(_luoiVatTu);
            cacBang.Children.Add(_luoiDat);
            _hangTongBang = TaoHangTongBang();
            DockPanel.SetDock(_hangTongBang, Dock.Bottom);
            bang.Children.Add(_hangTongBang);
            bang.Children.Add(cacBang);
            var than = ThanBangKL(m, tra, bang);
            Grid.SetRow(than, 0);
            goc.Children.Add(than);

            // chân: trạng thái + tên sheet + nút
            var chan = new DockPanel { Margin = LeChanKL, LastChildFill = true };
            Grid.SetRow(chan, 1);
            var nut = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(nut, Dock.Right);
            nut.Children.Add(GiaoDien.Chu("Tên sheet", 12.5, BangMau.ChuPhuDauKL, xuongDong: false));
            ((TextBlock)nut.Children[0]).VerticalAlignment = VerticalAlignment.Center;
            ((TextBlock)nut.Children[0]).Margin = new Thickness(0, 0, 8, 0);
            _oSheet = new TextBox();
            _nhapTenSheet = new OUnicode(m.OMoNhap, m.Chu, FontSize);
            _oSheet.TextChanged += (s, e) =>
            {
                if (_nhapTenSheet.Native.Text != _oSheet.Text) _nhapTenSheet.Native.Text = _oSheet.Text;
            };
            _nhapTenSheet.Native.TextChanged += (s, e) =>
            {
                if (_oSheet.Text != _nhapTenSheet.Native.Text) _oSheet.Text = _nhapTenSheet.Native.Text;
            };
            _nhapTenSheet.Native.AccessibleName = "Tên sheet";
            var vienTen = new Border
            {
                Child = _nhapTenSheet, Background = m.OMoNhap, BorderBrush = m.VienMem,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                Width = 170, MinHeight = 28, Padding = new Thickness(9, 3, 9, 3),
                Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Tên sheet hỗ trợ tiếng Việt Unicode."
            };
            _nhapTenSheet.Native.GotFocus += (s, e) => vienTen.BorderBrush = BangMau.Co(m.CNhanMau);
            _nhapTenSheet.Native.LostFocus += (s, e) => vienTen.BorderBrush = m.VienMem;
            Closed += (s, e) => _nhapTenSheet.Dispose();
            nut.Children.Add(vienTen);


            _nutXuat = GiaoDien.Nut(this, "Xuất Excel", GiaoDien.KhLuu, "NutRuc");
            _nutXuat.Margin = new Thickness(0, 0, 8, 0);
            _nutXuat.ToolTip = "Tạo file .xlsx mới từ bảng và các cột đang hiển thị.";
            _nutXuat.Click += (s, e) => Xuat();
            nut.Children.Add(_nutXuat);
            if (!string.IsNullOrWhiteSpace(_tuyChon.TepExcelCaNhan))
            {
                _nutThemSheet = GiaoDien.Nut(this, "Thêm sheet vào file", null, "NutPhu");
                _nutThemSheet.Margin = new Thickness(0, 0, 8, 0);
                _nutThemSheet.ToolTip = "Chọn workbook nhận sheet mới, dùng quy tắc của chính workbook đó.";
                _nutThemSheet.Click += (s, e) => Xuat(themSheet: true);
                nut.Children.Add(_nutThemSheet);
            }
            var dong = GiaoDien.Nut(this, "Đóng", null, "NutPhu");
            dong.Click += (s, e) => AnBang();
            nut.Children.Add(dong);
            chan.Children.Add(nut);
            ThemBenPhai(chan, _tienTrinh, _tieuDeBang);
            _oTrangThai = GiaoDien.Chu("", 12.5, BangMau.ChuPhuDauKL);
            _oTrangThai.VerticalAlignment = VerticalAlignment.Center;
            AnChuTieuDeKhiTrong(_oTrangThai);
            chan.Children.Add(_oTrangThai);
            goc.Children.Add(chan);

            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && !(_luoi.CurrentColumn is CotNhapKL cot && cot.DangSua)) AnBang();
            };
        }

        // ---------------- dữ liệu ----------------

        void Nap(RvDoc doc, KetQuaKL kq, List<NutKL> nut, TuyChonKL tc, string phamVi, RvId viewId, List<long> chon, bool quetVung, RvId viewTuyenId = null)
        {
            _doc = doc;
            _kq = kq;
            bool laTuyen = viewId == null && !quetVung && chon?.Count > 0;
            _nguonVatTu = DongVatTuKL.DocNguon(doc, nut, laTuyen);
            _nut = nut;
            _tc = tc;
            _phamVi = phamVi;
            _viewId = viewId;
            _viewTuyenId = viewTuyenId;
            _chon = chon ?? new List<long>();
            _quetVung = quetVung;
            if (quetVung) TheoDoiThayDoiVung();
            else
            {
                _khungQuet.Clear();
                BoDanhSachDaDocLai();
                _dauVungQuet.Clear();
                _thuTuVung.Clear();
            }
            var khoaTuyen = _tuyenDangMo?.Muc.Khoa;
            _tuyen = TuyenTraKL.Lap(kq.Muc, nut);
            _tuyenDangMo = khoaTuyen == null ? null : _tuyen.FirstOrDefault(t => t.Muc.Khoa == khoaTuyen);
            BoDauTraKL();
            var hangMoi = new List<HangKL>();
            var trungKhoa = new Dictionary<string, int>(StringComparer.Ordinal);
            var soDongTheoNguon = kq.Muc.SelectMany(m => m.Dong).Where(d => d.Ids.Count > 0)
                .GroupBy(KhoaNguonDongKL).ToDictionary(g => g.Key, g => g.Count());
            var nguonKL = tc;
            if (!BocKLOngGio.BangTheoLanBoc.TryGetValue(nguonKL, out var bangKL))
            {
                nguonKL = BocKLOngGio.TuyChon(doc, out _);
                bangKL = BocKLOngGio.BangTheoLanBoc.GetValue(nguonKL, _ => XMEP.Core.Luat.BangKieuOng.MacDinh());
            }
            _bangMoiGhepOngGio = BangMoiGhepExcel.Doc(TepMauXuat()).TheoBang(bangKL);
            var tenTheoId = nut.GroupBy(n => n.Id).ToDictionary(g => g.Key, g =>
                DocMangKL.TenFamilyVaType(g.First().Ho, g.First().Kieu));
            _loaiHeOngGio = nut.Concat(_nguonVatTu).Select(n => n.Id).Distinct()
                .ToDictionary(id => id, id => DocMangKL.TenLoaiHe(doc.GetElement(Compat.Id(id)), ongGio: true));
            var dauTheoId = DocMangKL.ThietBiDauTuyen(doc, nut.Select(n => n.Id));
            var dong = new List<HangKL>();
            foreach (var muc in kq.Muc)
            {
                foreach (var d in muc.Dong)
                {
                    var h = new HangKL
                    {
                        Muc = muc, Dong = d,
                        He = DocMangKL.NoiTenRevit(d.Ids.Where(_loaiHeOngGio.ContainsKey).Select(id => _loaiHeOngGio[id])),
                        DauTuyen = NhanDauTuyen(d.Ids.Where(dauTheoId.ContainsKey).Select(id => dauTheoId[id])),
                        TenNguonRevit = d.Ids.Where(tenTheoId.ContainsKey).Select(id => tenTheoId[id])
                            .Where(ten => !string.IsNullOrWhiteSpace(ten)).Distinct(StringComparer.Ordinal)
                            .OrderBy(ten => ten, StringComparer.Ordinal).ToArray(),
                        KhoaBoKL = d.Ids.Count > 0 && soDongTheoNguon[KhoaNguonDongKL(d)] == 1
                            ? KhoaNguonDongKL(d) : KhoaDongKL(muc, d, trungKhoa),
                    };
                    var maGoc = MaGocDongKL(d);
                    if (_maTayKL.TryGetValue(h.KhoaBoKL, out var maTay))
                    {
                        GiuMaGocKhiNap(d, maGoc);
                        h.Ma = maTay;
                    }
                    else h.Ma = maGoc;
                    if (_soTayKL.TryGetValue(h.KhoaBoKL, out var soTay))
                    {
                        SoNguonTheoDong.GetValue(d, DocChinSo);
                        foreach (var cap in soTay) DatSo(d, cap.Key, cap.Value);
                    }
                    h.KieuMoiGhepTuDong = _bangMoiGhepOngGio.TinhTheoKieu(d,h.TenNguonRevit);
                    if (_moiGhepTayKL.TryGetValue(h.KhoaBoKL, out var cachGhep)) h.KieuMoiGhepSuaTay = cachGhep;
                    if (_ghiChuTayKL.TryGetValue(h.KhoaBoKL, out var ghiChu)) h.GhiChuTay = ghiChu;
                    CapNhatDauSua(h);
                    if (quetVung) h.LuotQuet = ThuTuVungQuetKL.CuaDong(_thuTuVung, d.Ids);
                    dong.Add(h);
                }
            }
            foreach (var luot in dong.GroupBy(h => h.LuotQuet).OrderByDescending(n => n.Key))
                foreach (var muc in luot.GroupBy(h => h.Muc))
                {
                    hangMoi.Add(new HangKL { Muc = muc.Key, LuotQuet = luot.Key, DongTrongNhom = muc.Select(h => h.Dong).ToList() });
                    hangMoi.AddRange(muc);
                }
            _hang = GopCacPhanCungTuyen(hangMoi);
            CapNhatDongDaBo();
            HienBangVatTu(_loc == 0 && _vatTu.Count > 0 && _dangXemVatTu);
            _xem = CollectionViewSource.GetDefaultView(_hang);
            _xem.Filter = o => Loc((HangKL)o);
            XepNhomTuyen(_luoi, _xem);
            if (_loc == 2) NapBangDatHang();
            if (_coKetQua && string.IsNullOrWhiteSpace(_oSheet.Text)) _oSheet.Text = XuatExcelKL.TenSheet(TenSheetMacDinh(phamVi));
            CapNhatNutBangKL();
            DatNutXuat(_coKetQua && !_dangXuat && !_dangDoiPhamVi);
            _oPhu.Text = CoPhamViOngGio ? phamVi : "";
            CapNhatTieuDeBang();
            DungCay();
            CapNhatDem();
        }

        static string TenSheetMacDinh(string phamVi)
        {
            var s = phamVi ?? "KL";
            int a = s.IndexOf('"'), b = s.LastIndexOf('"');
            return "KL_" + (a >= 0 && b > a ? s.Substring(a + 1, b - a - 1) : "ong gio");
        }

        internal static void GiuMaGocKhiNap(DongKL dong, string maGoc)
            => MaNguonTheoDong.GetValue(dong, _ => new MaNguonKL(maGoc));

        static string MaGocDongKL(DongKL d)
            => MaNguonTheoDong.TryGetValue(d, out var ma) ? ma.GiaTri : d.Ma;

        static string KhoaNguonDongKL(DongKL d)
            => string.Join(",", d.Ids.Distinct().OrderBy(i => i)) + "|" + MaGocDongKL(d);

        static string KhoaDongKL(MucKL muc, DongKL d, Dictionary<string, int> dem)
        {
            // Cùng phần tử có thể sinh nhiều dòng gia công, nên giữ cả mã và kích thước.
            var ids = d.Ids.Count > 0 ? string.Join(",", d.Ids.Distinct().OrderBy(i => i)) : muc.Khoa ?? muc.Ten;
            var kt = string.Join("/", (SoNguonTheoDong.TryGetValue(d, out var goc) ? goc : DocChinSo(d)).Select(MoTaKL.So));
            var khoa = ids + "|" + MaGocDongKL(d) + "|" + kt;
            dem.TryGetValue(khoa, out int so);
            dem[khoa] = ++so;
            return khoa + "|" + so;
        }

        bool DangHienDongDaBo => _hienDongDaBo.IsChecked == true;

        static string GocTenTuyen(string ten) => System.Text.RegularExpressions.Regex.Replace(
            ten ?? "", @"\s+\(phần \d+\)$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        List<HangKL> GopCacPhanCungTuyen(List<HangKL> hang)
        {
            _tuyenGop = new Dictionary<MucKL, MucKL>();
            var muc = hang.Where(h => !h.LaTieuDe).GroupBy(h => h.Muc)
                .Select(g => new { Muc = g.Key, Dong = g.ToList(),
                    Dau = g.Select(h => h.NhomDauTuyen).Distinct().ToArray(),
                    He = g.Select(h => h.NhomHe).Distinct().ToArray() })
                .Where(g => g.Dau.Length == 1 && g.Dau[0] != DocMangKL.ChuaRoDauTuyen &&
                    g.Dau[0] != "Nhiều thiết bị đầu tuyến · cần kiểm" && g.He.Length == 1 &&
                    g.He[0] != NhanNhomHe(null))
                .GroupBy(g => (Ten: GocTenTuyen(g.Muc.Ten), Dau: g.Dau[0], He: g.He[0]));
            var dongGop = new Dictionary<MucKL, List<HangKL>>();
            foreach (var nhom in muc.Where(g => g.Count() > 1 && !string.IsNullOrWhiteSpace(g.Key.Ten)))
            {
                var cacPhan = nhom.ToArray();
                var chinh = cacPhan[0].Muc;
                var ds = cacPhan.SelectMany(g => g.Dong)
                    // Sắp ổn định, giữ nguyên thứ tự trong từng khối và các khóa sửa tay.
                    .OrderBy(h => h.Dong.Gom ? (h.Dong.Ma == "D" ? 2 : 3) : h.Dong.Cap == 2 ? 1 : 0)
                    .ToList();
                foreach (var phan in cacPhan) _tuyenGop.Add(phan.Muc, chinh);
                for (int i = 0; i < ds.Count; i++)
                {
                    ds[i].TenTuyenGop = nhom.Key.Ten;
                    ds[i].SttTuyenGop = i + 1;
                }
                dongGop.Add(chinh, ds);
            }
            var daGhi = new HashSet<MucKL>();
            var kq = new List<HangKL>();
            foreach (var h in hang)
            {
                if (h.LaTieuDe || !_tuyenGop.TryGetValue(h.Muc, out var chinh)) kq.Add(h);
                else if (daGhi.Add(chinh)) kq.AddRange(dongGop[chinh]);
            }
            return kq;
        }

        MucKL MucDaiDien(MucKL muc) => muc != null && _tuyenGop.TryGetValue(muc, out var chinh) ? chinh : muc;

        bool Loc(HangKL h)
        {
            if (h.LaTieuDe) return false;
            if (DangHienDongDaBo) return _dongDaBo.Contains(h.Dong);
            return (_tuyenDangMo == null || MucDaiDien(h.Muc) == MucDaiDien(_tuyenDangMo.Muc)) && HienTrongDanhSach(h.Dong);
        }

        bool HienTrongDanhSach(DongKL dong)
            => !_dongDuoiLMin.Contains(dong) && (_loc != 1 || dong.CanKiem != null);

        bool DaLoaiKhoiKL(DongKL dong) => _dongDaBo.Contains(dong) || _dongDuoiLMin.Contains(dong);

        void ApDungLMin()
        {
            if (_dangDoiPhamVi || _dangXuat) return;
            var nhap = _oLMin.Text.Trim();
            double mm = 0;
            if (nhap.Length > 0 && (!double.TryParse(nhap.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out mm) || double.IsInfinity(mm)))
            {
                _oLMin.Text = _lMinMm > 0 ? _lMinMm.ToString(CultureInfo.CurrentCulture) : "";
                _oTrangThai.Text = "L min cần là số từ 0 trở lên, tính bằng mm.";
                return;
            }
            if (mm == _lMinMm) return;
            _lMinMm = mm;
            BoDauTraKL();
            CapNhatDongDaBo();
            if (_tuyenDangMo != null && !_tuyenDangMo.Muc.Dong.Any(d => !DaLoaiKhoiKL(d))) _tuyenDangMo = null;
            if (_loc == 2) NapBangDatHang();
            DoiDanhSachBoKL();
            DungCay();
            CapNhatDem();
            DatNutXuat(_coKetQua);
            _oTrangThai.Text = mm > 0
                ? $"L min {mm:N2} mm · Đã bỏ {_dongDuoiLMin.Count:N0} dòng ống và đoạn nối."
                : "Đã tắt L min.";
        }

        double? ChieuDaiSoLMin(DongKL dong, NutKL ong)
        {
            // Dòng D do lõi sinh tại chỗ nối có ID của các chi tiết lân cận. J là chiều dài bốc của đoạn nối.
            if (ong == null) return dong.Ma == "D" ? dong.J : null;
            if (dong.SoMiengAo == 0) return ong.DaiOngMm > 0 ? (double?)ong.DaiOngMm : null;

            // Ống cổ: so chiều dài còn lại sau khi trừ miệng và phần lấn, trước khi làm tròn J.
            var dau = ong.Cong.Where(c => !c.LaThan).ToList();
            var ao = dau.Where(c => c.Ao).ToList();
            if (dau.Count < 2 || ao.Count != dong.SoMiengAo) return dong.J;
            double mieng = dong.Ma == "D" ? _tc.JG3Mm : _tc.JTapAoMm;
            return Math.Max(0, dau[0].Goc.Cach(dau[1].Goc) - ao.Sum(c => c.LanMm) - ao.Count * mieng);
        }

        void CapNhatDongDaBo()
        {
            _dongDuoiLMin.Clear();
            var idsOngDuoiLMin = new HashSet<long>();
            if (_lMinMm > 0)
            {
                var ongTheoId = _nut.Where(n => n.Loai == LoaiNutKL.Ong).ToDictionary(n => n.Id);
                foreach (var hang in _hang.Where(h => !h.LaTieuDe && (h.Ma == "T" || h.Ma == "B" || h.Ma == "D")))
                {
                    var dong = hang.Dong;
                    NutKL ong = null;
                    if (dong.Ids.Count == 1) ongTheoId.TryGetValue(dong.Ids[0], out ong);
                    var dai = ChieuDaiSoLMin(dong, ong);
                    if (!dai.HasValue || dai.Value < 0 || dai.Value + 0.000001 >= _lMinMm) continue;
                    _dongDuoiLMin.Add(dong);
                    if (ong != null) idsOngDuoiLMin.Add(ong.Id);
                }
            }
            _dongDaBo.Clear();
            foreach (var hang in _hang.Where(h => !h.LaTieuDe))
            {
                bool daBo = _khoaBoKL.Contains(hang.KhoaBoKL);
                if (daBo) _dongDaBo.Add(hang.Dong);
                if (hang.DaBo == daBo) continue;
                hang.DaBo = daBo;
                hang.Bao(nameof(HangKL.DaBo));
                hang.Bao(nameof(HangKL.MoTa));
            }
            var tinh = _hang.Where(h => !h.LaTieuDe && !DaLoaiKhoiKL(h.Dong)).Select(h => h.Dong).ToList();
            var idsBo = new HashSet<long>(_dongDaBo.SelectMany(d => d.Ids));
            idsBo.ExceptWith(tinh.SelectMany(d => d.Ids));
            idsBo.UnionWith(idsOngDuoiLMin);
            _vatTu = DongVatTuKL.Gom(_nguonVatTu.Where(n => !idsBo.Contains(n.Id)), _loaiHeOngGio);
            _luoiVatTu.ItemsSource = _vatTu;
            _tongDienTich = tinh.Sum(d => d.DienTichM2 ?? 0);
            _coKetQua = tinh.Count > 0 || _vatTu.Count > 0;
            _nutVatTu.IsEnabled = _vatTu.Count > 0;
            CapNhatNutBoKL();
        }

        IList<MucKL> MucXuatExcel()
        {
            if (_dongDaBo.Count == 0 && _dongDuoiLMin.Count == 0) return _kq.Muc;
            var ds = new List<MucKL>();
            foreach (var m in _kq.Muc)
            {
                var muc = new MucKL { Khoa = m.Khoa, Ten = m.Ten };
                muc.Dong.AddRange(m.Dong.Where(d => !DaLoaiKhoiKL(d)));
                if (muc.Dong.Count > 0) ds.Add(muc);
            }
            return ds;
        }

        void CapNhatNutBoKL()
        {
            bool xemDaBo = DangHienDongDaBo;
            bool nhom = !xemDaBo && _loc == 2;
            _hienDongDaBo.Content = $"Hiện dòng đã bỏ ({_dongDaBo.Count:N0})";
            _hienDongDaBo.IsEnabled = !_dangDoiPhamVi && !_dangXuat;
            var hang = _luoi.SelectedItem as HangKL;
            DatNhanNutLoaiKL(_nutBoKL, xemDaBo || (!nhom && hang?.DaBo == true), nhom);
            _nutBoKL.IsEnabled = !_dangDoiPhamVi && !_dangXuat &&
                (nhom ? _luoiDat.SelectedItem is DongDatHangGio :
                    (xemDaBo || !_dangXemVatTu) && _luoi.SelectedItem is HangKL h &&
                    !h.LaTieuDe);
        }

        void DoiDanhSachBoKL()
        {
            HienBangVatTu(_dangXemVatTu);
            LamTuoi();
            CapNhatTieuDeBang();
            CapNhatNutBoKL();
        }

        void DoiBoKhoiKL()
        {
            if (!_nutBoKL.IsEnabled) return;
            bool phucHoi = DangHienDongDaBo || (_loc != 2 && (_luoi.SelectedItem as HangKL)?.DaBo == true);
            bool giuCho = !DangHienDongDaBo && _loc != 2;
            var dong = !phucHoi && _loc == 2 && _luoiDat.SelectedItem is DongDatHangGio nhom
                ? nhom.Dong
                : _luoi.SelectedItem is HangKL h ? new List<HangKL> { h } : null;
            if (dong == null || dong.Count == 0) return;
            foreach (var item in dong)
            {
                if (phucHoi) _khoaBoKL.Remove(item.KhoaBoKL);
                else _khoaBoKL.Add(item.KhoaBoKL);
            }
            if (!giuCho)
            {
                _luoi.SelectedItem = null;
                _luoiDat.SelectedItem = null;
                _chonXem3D = null;
            }
            CapNhatDongDaBo();
            if (_loc == 2) NapBangDatHang();
            if (giuCho) CapNhatTieuDeBang();
            else DoiDanhSachBoKL();
            CapNhatDem();
            DungCay();
            DatNutXuat(_coKetQua);
            _oTrangThai.Text = (phucHoi ? "Đã khôi phục" : "Đã bỏ khỏi KL và Excel") + $" {dong.Count} dòng · " + dong[0].MoTa;
        }

        void CapNhatDem()
        {
            int soDong = _hang.Count(h => !h.LaTieuDe && !DaLoaiKhoiKL(h.Dong));
            int soKiem = _hang.Count(h => h.CanKiem && !DaLoaiKhoiKL(h.Dong));
            int soMuc = _kq.Muc.Count(m => m.Dong.Any(d => !DaLoaiKhoiKL(d)));
            _oCamXuc.Text = !CoPhamViOngGio && !_coKetQua && _dongDaBo.Count == 0 ? "" : soMuc + " mục · " + soDong + " dòng" + (soKiem > 0 ? " · " + soKiem + " dòng cần kiểm" : " · không dòng nào cần kiểm") + " · " + _tongDienTich.ToString("N3", CultureInfo.CurrentCulture) + " m²";
            _locKiem.Content = "Cần kiểm (" + soKiem + ")";
        }

        /// <summary>
        /// Lọc lại danh sách AN TOÀN: kết thúc ô đang sửa trước — Refresh giữa lúc DataGrid đang EditItem ném InvalidOperationException trên
        /// luồng chính Revit.
        /// </summary>
        void LamTuoi()
        {
            if (_xem == null) return;
            try
            {
                _luoi?.CommitEdit(DataGridEditingUnit.Row, true);
                _xem.Refresh();
                var dangDiToiDong = _diToiDong;
                _diToiDong = true;
                try { XepNhomTuyen(_luoi, _xem); }
                finally { _diToiDong = dangDiToiDong; }
            }
            catch (InvalidOperationException ex) { NhatKy.Loi("Bốc KL: lọc lại danh sách", ex); }
        }

        // ---------------- cây mục ----------------

        IEnumerable<TuyenTraKL> TuyenCoKL()
            => _tuyen.Where(t => MucDaiDien(t.Muc) == t.Muc &&
                CacMucTrongTuyen(t.Muc).Any(m => m.Dong.Any(d => !_dongDuoiLMin.Contains(d))));

        IEnumerable<MucKL> CacMucTrongTuyen(MucKL muc)
            => _tuyenGop.ContainsKey(muc) ? _tuyenGop.Where(cap => cap.Value == MucDaiDien(muc)).Select(cap => cap.Key) :
                new[] { muc };

        IEnumerable<TuyenTraKL> TuyenHien()
            => TuyenCoKL().Where(t => t.Khop(_tuKhoa.Text) || (_tuyenGop.ContainsKey(t.Muc) &&
                _tuyen.Any(x => MucDaiDien(x.Muc) == t.Muc && x.Khop(_tuKhoa.Text))));

        void DungCay()
        {
            _cay.Children.Clear();
            var hitt = TuyenHien().ToList();
            _demTuyen.Text = hitt.Count + "/" + TuyenCoKL().Count() + " tuyến";
            if (hitt.Count == 0)
            {
                _cay.Children.Add(GiaoDien.Chu(_coKetQua ? "Không tìm thấy tuyến." : "Danh sách tuyến sẽ hiện sau khi bốc.", 12, _m.ChuPhu));
                return;
            }
            foreach (var tuy in hitt)
            {
                var muc = tuy.Muc;
                bool dangMo = muc == MucDaiDien(_tuyenDangMo?.Muc);
                var cacMuc = CacMucTrongTuyen(muc).ToArray();
                var the = new Border
                {
                    Background = dangMo ? _m.ChonMem : BangMau.NenTuyenKL,
                    BorderBrush = dangMo ? _m.NhanMau : _m.VienMem,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Margin = new Thickness(0, 0, 0, 6),
                    Padding = new Thickness(6, 4, 6, 4),
                };
                var cau = new StackPanel();
                string NhanTuyenBenTrai() => cacMuc.Length > 1 ? GocTenTuyen(muc.Ten) : tuy.TieuDe;
                var b = GiaoDien.Nut(this, NhanTuyenBenTrai(), null, "NutNho");
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.HorizontalContentAlignment = HorizontalAlignment.Left;
                b.ToolTip = "Hiện các dòng khối lượng của tuyến này";
                NutSangKL.Dat(b, dangMo);
                b.Click += (s, e) => AnToan("mở tuyến", () => MoTuyen(tuy));
                cau.Children.Add(b);
                string ChiTietTuyen()
                {
                    int bo = cacMuc.Sum(m => m.Dong.Count(_dongDaBo.Contains));
                    var ten = cacMuc.Length > 1 ? $"{cacMuc.Sum(m => m.Dong.Count)} dòng" : tuy.ChiTiet;
                    return ten + (bo == 0 ? "" : $" · bỏ {bo}");
                }
                var chiTiet = GiaoDien.Chu(ChiTietTuyen(), 11.5, _m.ChuPhu);
                chiTiet.Margin = new Thickness(6, 1, 4, 3);
                cau.Children.Add(chiTiet);
                if (dangMo)
                {
                    var xem = GiaoDien.Nut(this, "Xem tuyến trong Revit", GiaoDien.KhChon, "NutNho");
                    xem.Click += (s, e) => AnToan("xem tuyến trong Revit", () => Chon(
                        cacMuc.SelectMany(m => m.IdTuyen.Concat(m.Dong.SelectMany(d => d.Ids))).Distinct().ToList()));
                    cau.Children.Add(xem);
                    foreach (var k in muc.Khoi)
                    {
                        int dem = CacDongKhoi(muc, k).Count();
                        if (dem == 0) continue;
                        var nh = GiaoDien.Nut(this, (k.Cap == 1 ? "Trục chính" : k.Ten) + " · " + dem + " dòng", null, "NutNho");
                        nh.HorizontalAlignment = HorizontalAlignment.Stretch;
                        nh.HorizontalContentAlignment = HorizontalAlignment.Left;
                        nh.Margin = new Thickness(k.Cap == 1 ? 0 : 8, 2, 0, 2);
                        nh.Click += (s, e) => AnToan("tới nhánh", () => TroiToiKhoi(muc, k));
                        cau.Children.Add(nh);
                    }
                    int gom = muc.Dong.Count(d => d.Gom && !DaLoaiKhoiKL(d));
                    if (gom > 0)
                    {
                        var denGom = GiaoDien.Nut(this, "Gom cuối mục · " + gom + " dòng", null, "NutNho");
                        denGom.HorizontalAlignment = HorizontalAlignment.Stretch;
                        denGom.Click += (s, e) => AnToan("tới dòng gom", () => MoTuyen(tuy, muc.Dong.First(d => d.Gom && !DaLoaiKhoiKL(d))));
                        cau.Children.Add(denGom);
                    }
                    var sua = new Expander { Header = "Đổi tên mục Excel", Margin = new Thickness(4, 5, 0, 2), Foreground = _m.ChuPhu };
                    var oTen = new TextBox { Text = muc.Ten, Margin = new Thickness(0, 4, 0, 1) };
                    oTen.TextChanged += (s, e) =>
                    {
                        if (_dangXuat || string.IsNullOrWhiteSpace(oTen.Text)) return;
                        muc.Ten = oTen.Text;
                        b.Content = NhanTuyenBenTrai();
                        chiTiet.Text = ChiTietTuyen();
                        CapNhatTieuDeBang();
                        foreach (var h in _hang.Where(x => x.LaTieuDe && x.Muc == muc)) h.Bao(nameof(HangKL.MoTa));
                    };
                    sua.Content = oTen;
                    cau.Children.Add(sua);
                }
                the.Child = cau;
                _cay.Children.Add(the);
            }
        }

        void HienBangVatTu(bool hien)
        {
            _dangXemVatTu = hien;
            NutSangKL.Dat(_nutVatTu, hien);
            bool xemDaBo = DangHienDongDaBo;
            _luoi.Visibility = xemDaBo || (!hien && _loc != 2) ? Visibility.Visible : Visibility.Collapsed;
            _luoiVatTu.Visibility = !xemDaBo && hien ? Visibility.Visible : Visibility.Collapsed;
            _luoiDat.Visibility = !xemDaBo && !hien && _loc == 2 ? Visibility.Visible : Visibility.Collapsed;
            _gopDatHang.Visibility = _luoiDat.Visibility;
            _nutVatTu.Content = hien ? "Bảng gia công" : "Thiết bị / ống (" + _vatTu.Count + ")";
            CapNhatNutBoKL();
        }

        DataGrid TaoLuoiVatTu()
        {
            var g = new DataGrid
            {
                AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
                Background = BangMau.NenBangKL, Foreground = _m.Chu, Visibility = Visibility.Collapsed, RowHeaderWidth = 0,
                SelectionMode = DataGridSelectionMode.Single, GridLinesVisibility = DataGridGridLinesVisibility.All,
                HorizontalGridLinesBrush = BangMau.KeNgangBangKL, VerticalGridLinesBrush = BangMau.KeDocBangKL,
            };
            var an = DocCotVatTuAn();
            foreach (var c in new[] { ("Nhóm", "Loai", 160), ("SL", "SoLuong", 68), ("ĐVT", "DonVi", 60),
                         ("Tên trong Revit", nameof(DongVatTuKL.TenRevit), 300), ("Hệ", nameof(DongVatTuKL.He), 125), ("Cỡ (mm)", "Co", 110), ("Lớp bọc", nameof(DongVatTuKL.LopBoc), 185), ("Số phần tử", "SoPhanTu", 80), ("Thiếu chiều dài", "ThieuChieuDai", 125) })
            {
                var binding = new Binding(c.Item2);
                if (c.Item2 == nameof(DongVatTuKL.SoLuong)) binding.StringFormat = "0.###";
                var cot = new DataGridTextColumn { Header = c.Item1, Binding = binding, Width = c.Item3, SortMemberPath = c.Item2,
                    Visibility = an.Contains(c.Item2) ? Visibility.Collapsed : Visibility.Visible };
                if (c.Item2 == nameof(DongVatTuKL.TenRevit)) cot.ElementStyle = KieuChuTenRevit(cot.ElementStyle);
                g.Columns.Add(cot);
            }
            DatTieuDeCotKL(g);
            if (TryFindResource("HangLuoi") is Style row) g.RowStyle = row;
            if (TryFindResource("OLuoi") is Style cell) g.CellStyle = cell;
            g.SelectionChanged += (s, e) => { if (!_diToiDong && g.SelectedItem is DongVatTuKL vat) Chon(vat.Ids); };
            return g;
        }

        DataGrid TaoLuoiDatHang()
        {
            var g = new DataGrid
            {
                AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column, Visibility = Visibility.Collapsed,
                Background = BangMau.NenBangKL, Foreground = _m.Chu, BorderThickness = new Thickness(0),
                SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow,
                GridLinesVisibility = DataGridGridLinesVisibility.All, HorizontalGridLinesBrush = BangMau.KeNgangBangKL,
                VerticalGridLinesBrush = BangMau.KeDocBangKL
            };
            var an = XuatExcelKL.DocCotAn(_tuyChon.CotExcelAn);
            foreach (var c in new (string Ma, string Nhan, string ThuocTinh, int Rong)[] {
                (nameof(HangKL.He), "Hệ", nameof(DongDatHangGio.He), 125),
                ("A", "STT", nameof(DongDatHangGio.Stt), 54), ("B", "Mã", nameof(DongDatHangGio.Ma), 54),
                ("C", "Diễn giải", nameof(DongDatHangGio.MoTa), 300),
                (nameof(HangKL.TenRevit), "Tên trong Revit", nameof(DongDatHangGio.TenRevit), 250),
                ("M", "ĐVT", nameof(DongDatHangGio.DonVi), 60),
                ("N", "SL", nameof(DongDatHangGio.SoLuong), 65), ("O", "Diện tích (m²)", nameof(DongDatHangGio.DienTich), 100),
                ("R", "Lớp bọc", nameof(DongDatHangGio.LopBoc), 185), ("Q", "Kiểu mối ghép", nameof(DongDatHangGio.KieuMoiGhep), 120),
                ("T", "Kiểu lệch", nameof(DongDatHangGio.KieuLech), 120), ("S", "Ghi chú", nameof(DongDatHangGio.GhiChu), 240) })
            {
                var b = new Binding(c.ThuocTinh);
                if (c.Ma == "O") b.StringFormat = "0.###";
                var cot = new DataGridTextColumn { Header = c.Nhan, Binding = b, Width = c.Rong,
                    Visibility = an.Contains(c.Ma) ? Visibility.Collapsed : Visibility.Visible };
                if (c.Ma == nameof(HangKL.TenRevit)) cot.ElementStyle = KieuChuTenRevit(cot.ElementStyle);
                _cotDatHang.Add(c.Ma, cot);
                g.Columns.Add(cot);
            }
            DatTieuDeCotKL(g);
            if (TryFindResource("HangLuoi") is Style row) g.RowStyle = row;
            if (TryFindResource("OLuoi") is Style cell) g.CellStyle = cell;
            g.SelectionChanged += (s, e) =>
            {
                CapNhatNutBoKL();
                if (_diToiDong || _loc != 2 || DangHienDongDaBo) return;
                var nhom = g.SelectedItem as DongDatHangGio;
                _chonXem3D = nhom?.Ids;
                if (nhom != null) Chon(nhom.Ids);
            };
            g.MouseDoubleClick += (s, e) =>
            {
                if (!(g.SelectedItem is DongDatHangGio d)) return;
                var tuy = _tuyen.FirstOrDefault(t => t.Muc == d.Goc.Muc);
                if (tuy == null) return;
                MoTuyen(tuy, d.Goc.Dong);
                Chon(d.Goc.Dong.Ids);
            };
            return g;
        }

        sealed class DongDatHangGio
        {
            public int Stt { get; set; }
            public List<HangKL> Dong { get; set; }
            public List<long> Ids { get; set; }
            public HangKL Goc => Dong[0];
            public string Ma => Goc.Ma;
            public string MoTa => Goc.MoTa;
            public string DonVi => MoTaKL.DonVi(Ma);
            public double SoLuong { get; set; }
            public double? DienTich { get; set; }
            public string LopBoc => Goc.R;
            public string TenRevit { get; set; }
            public string He => Goc.He;
            public string NhomHe => Goc.NhomHe;
            public string NhomDauTuyen => Goc.NhomDauTuyen;
            public string NhomTuyen => Goc.NhomTuyen;
            public string KieuMoiGhep => Goc.KieuMoiGhep;
            public string KieuLech => Goc.T;
            public string GhiChu => Goc.GhiChu;
        }

        void NapBangDatHang()
        {
            bool gop = _tuyChon.GopDatHangOngGio;
            var dat = _hang.Where(h => !h.LaTieuDe && !h.CanKiem && !DaLoaiKhoiKL(h.Dong) &&
                   (_tuyenDangMo == null || MucDaiDien(h.Muc) == MucDaiDien(_tuyenDangMo.Muc)))
                .GroupBy(h => (h.Ma, h.Dong.D, h.Dong.E, h.Dong.F, h.Dong.G, h.Dong.H, h.Dong.I,
                    h.Dong.J, h.Dong.K, h.Dong.L, h.R, h.T, h.KieuMoiGhep, h.Dong.U, h.NhomHe,
                    DauTuyen: gop ? null : h.NhomDauTuyen, Tuyen: gop ? null : h.NhomTuyen,
                    DongGhiChuRieng: string.IsNullOrWhiteSpace(h.GhiChuTay) ? null : h))
                .OrderBy(g => gop ? g.Key.NhomHe : null).ThenBy(g => g.Key.Ma).ThenBy(g => g.First().MoTa)
                .Select((g, i) => new DongDatHangGio
                {
                    Stt = i + 1, Dong = g.ToList(), SoLuong = g.Sum(h => h.Dong.N),
                    Ids = g.SelectMany(h => h.Dong.Ids).Distinct().ToList(),
                    TenRevit = DocMangKL.NoiTenRevit(g.SelectMany(h => h.TenNguonRevit)),
                    DienTich = g.Any(h => h.Dong.DienTichM2.HasValue) ? g.Sum(h => h.Dong.DienTichM2) : null
                }).ToList();
            XepNhomTuyen(_luoiDat, dat, theoTuyen: !gop);
        }

        Border TaoHangTongBang()
        {
            var noiDung = new StackPanel { Orientation = Orientation.Horizontal };
            noiDung.Children.Add(GiaoDien.Chu("Tổng cộng", 12, _m.Chu, dam: true, xuongDong: false));
            _tongSoLuongBang = GiaoDien.Chu("", 12, _m.Chu, dam: true, xuongDong: false);
            _tongDienTichBang = GiaoDien.Chu("", 12, _m.Chu, dam: true, xuongDong: false);
            foreach (var nhan in new[] { _tongSoLuongBang, _tongDienTichBang })
            {
                nhan.Margin = new Thickness(20, 0, 0, 0);
                noiDung.Children.Add(nhan);
            }
            var khung = new DockPanel();
            var theoHe = NutTongTheoHe(TongOngGioTheoHe);
            DockPanel.SetDock(theoHe, Dock.Right);
            khung.Children.Add(theoHe);
            khung.Children.Add(noiDung);
            noiDung.VerticalAlignment = VerticalAlignment.Center;
            theoHe.Padding = new Thickness(7, 0, 7, 0);
            theoHe.MinHeight = 19;
            theoHe.Height = 19;
            var tong = KhungHangTong(khung, _m);
            tong.Padding = new Thickness(10, 1, 6, 1);
            return tong;
        }

        static string NhanDauTuyen(IEnumerable<string> ten)
        {
            var co = ten.Where(s => !string.IsNullOrWhiteSpace(s) && s != DocMangKL.ChuaRoDauTuyen)
                .Distinct(StringComparer.Ordinal).Take(2).ToList();
            return co.Count == 1 ? co[0] : co.Count == 0 ? DocMangKL.ChuaRoDauTuyen :
                "Nhiều thiết bị đầu tuyến · cần kiểm";
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DataGrid, NhomBangKL> CacNhomBang =
            new System.Runtime.CompilerServices.ConditionalWeakTable<DataGrid, NhomBangKL>();

        internal static void XepNhomTuyen(DataGrid bang, System.Collections.IEnumerable duLieu, bool theoTuyen = true)
            => CacNhomBang.GetValue(bang, b => new NhomBangKL(b)).Nap(duLieu, theoTuyen);

        sealed class TieuDeNhomKL
        {
            static readonly Brush NenHe = BangMau.Co(BangMau.Mau(0xA5B4BE));
            static readonly Brush NenTuyen = BangMau.Co(BangMau.Mau(0xC0CBD2));
            public string Ten { get; }
            public Brush Nen { get; }
            public Thickness Le { get; }

            internal TieuDeNhomKL(object ten, int cap)
            {
                Ten = Convert.ToString(ten, CultureInfo.CurrentCulture);
                Nen = cap == 0 ? NenHe : NenTuyen;
                Le = new Thickness(cap == 0 ? 8 : 20, 2, 4, 2);
            }
        }

        sealed class LaTieuDeNhomKL : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is TieuDeNhomKL;
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
        }

        // Các tiêu đề thuộc cùng danh sách hiển thị để bảng tái sử dụng hàng qua cả ranh giới nhóm.
        sealed class NhomBangKL
        {
            readonly DataGrid _bang;
            ICollectionView _nguon;

            internal NhomBangKL(DataGrid bang)
            {
                _bang = bang;
                var nhan = new FrameworkElementFactory(typeof(TextBlock));
                nhan.SetBinding(TextBlock.TextProperty, new Binding(nameof(TieuDeNhomKL.Ten)));
                nhan.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(TieuDeNhomKL.Ten)));
                nhan.SetBinding(TextBlock.PaddingProperty, new Binding(nameof(TieuDeNhomKL.Le)));
                nhan.SetBinding(TextBlock.BackgroundProperty, new Binding(nameof(TieuDeNhomKL.Nen)));
                nhan.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
                nhan.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
                var mau = new ControlTemplate(typeof(DataGridRow)) { VisualTree = nhan };
                var style = new Style(typeof(DataGridRow), bang.RowStyle);
                var tieuDe = new DataTrigger { Binding = new Binding { Converter = new LaTieuDeNhomKL() }, Value = true };
                tieuDe.Setters.Add(new Setter(Control.TemplateProperty, mau));
                tieuDe.Setters.Add(new Setter(UIElement.FocusableProperty, false));
                tieuDe.Setters.Add(new Setter(UIElement.IsHitTestVisibleProperty, false));
                style.Triggers.Add(tieuDe);
                bang.RowStyle = style;
                bang.Sorting += SapCot;
            }

            internal void Nap(System.Collections.IEnumerable duLieu, bool theoTuyen)
            {
                var nguon = CollectionViewSource.GetDefaultView(duLieu);
                bool locLai = ReferenceEquals(_nguon, nguon);
                var chon = locLai ? _bang.SelectedItem : null;
                var cuon = locLai ? _bang.Template?.FindName("DG_ScrollViewer", _bang) as ScrollViewer : null;
                double viTri = cuon?.ContentVerticalOffset ?? 0;
                if (!locLai)
                {
                    _nguon = nguon;
                    foreach (var cot in _bang.Columns) cot.SortDirection = null;
                    if (nguon?.CanGroup == true && nguon.GroupDescriptions.Count == 0)
                        using (nguon.DeferRefresh())
                        {
                            nguon.GroupDescriptions.Add(new PropertyGroupDescription("NhomHe"));
                            if (theoTuyen) nguon.GroupDescriptions.Add(new PropertyGroupDescription("NhomTuyen"));
                        }
                }
                Hien();
                if (chon != null && _bang.Items.Contains(chon)) _bang.SelectedItem = chon;
                if (viTri > 0) cuon.ScrollToVerticalOffset(viTri);
            }

            void Hien()
            {
                if (_nguon?.Groups == null)
                {
                    _bang.ItemsSource = _nguon;
                    return;
                }
                var hang = new List<object>();
                void Them(CollectionViewGroup nhom, int cap)
                {
                    hang.Add(new TieuDeNhomKL(nhom.Name, cap));
                    foreach (var muc in nhom.Items)
                        if (muc is CollectionViewGroup con) Them(con, cap + 1);
                        else hang.Add(muc);
                }
                foreach (CollectionViewGroup nhom in _nguon.Groups) Them(nhom, 0);
                _bang.ItemsSource = hang;
            }

            void SapCot(object sender, DataGridSortingEventArgs e)
            {
                if (_nguon?.CanSort != true || string.IsNullOrWhiteSpace(e.Column.SortMemberPath)) return;
                e.Handled = true;
                var huong = e.Column.SortDirection == ListSortDirection.Ascending
                    ? ListSortDirection.Descending : ListSortDirection.Ascending;
                var muc = e.Column.SortMemberPath;
                using (_nguon.DeferRefresh())
                {
                    if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0)
                    {
                        _nguon.SortDescriptions.Clear();
                        foreach (var cot in _bang.Columns) cot.SortDirection = null;
                    }
                    for (int i = 0; i < _nguon.SortDescriptions.Count; i++)
                        if (_nguon.SortDescriptions[i].PropertyName == muc)
                        {
                            _nguon.SortDescriptions.RemoveAt(i);
                            break;
                        }
                    _nguon.SortDescriptions.Add(new SortDescription(muc, huong));
                }
                var chon = _bang.SelectedItem;
                Hien();
                _bang.SelectedItem = chon;
                e.Column.SortDirection = huong;
            }
        }

        sealed class CuonBangKL
        {
            const double KhungChuanMs = 17;
            readonly DataGrid _bang;
            ScrollViewer _cuon;
            bool _dangCuon, _choDich;
            double _dich, _viTriGui, _khungTruoc;

            internal CuonBangKL(DataGrid bang)
            {
                _bang = bang;
                bang.IsVisibleChanged += (sender, args) => { if (!bang.IsVisible) DatLai(); };
                bang.Unloaded += (sender, args) => { DatLai(); _cuon = null; };
                bang.PreviewMouseDown += (sender, args) => DatLai();
                bang.PreviewKeyDown += (sender, args) => DatLai();
                ((System.Collections.Specialized.INotifyCollectionChanged)bang.Items).CollectionChanged +=
                    (sender, args) => DatLai();
                bang.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((sender, args) =>
                {
                    if (ReferenceEquals(args.OriginalSource, _cuon) &&
                        Math.Abs(args.VerticalOffset - GioiHan(_viTriGui)) < 0.5)
                        _choDich = false;
                }));
            }

            static double DongHo => System.Diagnostics.Stopwatch.GetTimestamp() *
                (1000.0 / System.Diagnostics.Stopwatch.Frequency);

            internal void NhanCuon(object sender, MouseWheelEventArgs e)
            {
                if (e.Handled || Keyboard.Modifiers != ModifierKeys.None) return;
                int soDong = SystemParameters.WheelScrollLines;
                if (soDong == 0) return;
                var cuon = _cuon ?? _bang.Template?.FindName("DG_ScrollViewer", _bang) as ScrollViewer;
                if (cuon == null || cuon.ScrollableHeight <= 0) return;
                double buoc = soDong < 0 ? cuon.ViewportHeight : soDong * _bang.RowHeight;
                CongDelta(cuon, -e.Delta * buoc / 120.0, DongHo, soDong > 0 && SystemParameters.ClientAreaAnimation);
                e.Handled = true;
            }

            internal void CongDelta(ScrollViewer cuon, double delta, double luc, bool noiSuy)
            {
                if (!ReferenceEquals(_cuon, cuon))
                {
                    DatLai();
                    _cuon = cuon;
                }

                double hienTai = _dangCuon || _choDich ? GioiHan(_viTriGui) : cuon.ContentVerticalOffset;
                double dich = GioiHan((_dangCuon ? _dich : hienTai) + delta);
                if (dich == hienTai)
                {
                    Dung();
                    return;
                }

                bool vuaBatDau = !_dangCuon;
                _viTriGui = hienTai;
                if (!noiSuy || (vuaBatDau && Math.Abs(dich - hienTai) <= _bang.RowHeight))
                {
                    Dung();
                    Gui(dich);
                    return;
                }

                _dich = dich;
                if (vuaBatDau)
                {
                    // Cho bảng dịch chuyển từ xung đầu, rồi trải phần còn lại qua các lần dựng kế tiếp.
                    Gui(GioiHan(Math.Round(hienTai + (dich - hienTai) / 4)));
                    _khungTruoc = luc;
                    _dangCuon = true;
                    CompositionTarget.Rendering += KhiDungKhung;
                }
            }

            void KhiDungKhung(object sender, EventArgs e) => DungKhung(DongHo);

            internal void DungKhung(double luc)
            {
                if (!_dangCuon) return;
                double dich = GioiHan(_dich);
                double khoang = Math.Min(KhungChuanMs, Math.Max(0, luc - _khungTruoc));
                if (khoang == 0) return;
                _khungTruoc = luc;

                double conLai = dich - _viTriGui;
                double chieuCao = _bang.RowHeight;
                // Tiếp tục theo nhịp hiện tại khi có xung mới. Tăng tốc vừa đủ khi nhiều nấc đang chờ.
                double tocDo = chieuCao / 20 + Math.Max(0, Math.Abs(conLai) - chieuCao * 3) / 32;
                double buoc = Math.Min(chieuCao * 3, tocDo * khoang);
                if (Math.Abs(conLai) <= buoc)
                {
                    Gui(dich);
                    Dung();
                }
                else Gui(_viTriGui + Math.Sign(conLai) * buoc);
            }

            double GioiHan(double viTri) => Math.Max(0, Math.Min(_cuon.ScrollableHeight, viTri));

            void Gui(double viTri)
            {
                if (_viTriGui == viTri) return;
                _viTriGui = viTri;
                _choDich = true;
                _cuon.ScrollToVerticalOffset(viTri);
            }

            void DatLai()
            {
                Dung();
                _choDich = false;
            }

            void Dung()
            {
                if (!_dangCuon) return;
                CompositionTarget.Rendering -= KhiDungKhung;
                _dangCuon = false;
            }
        }

        internal static string NhanTuyen(string tuyen, string thietBi)
        {
            if (string.IsNullOrWhiteSpace(thietBi) || thietBi == DocMangKL.ChuaRoDauTuyen) return tuyen;
            int tach = thietBi.IndexOf(" · ", StringComparison.Ordinal);
            if (tach > 0)
            {
                string ma = thietBi.Substring(0, tach);
                if (tuyen.Equals(ma, StringComparison.OrdinalIgnoreCase) ||
                    tuyen.StartsWith(ma + " (", StringComparison.OrdinalIgnoreCase))
                    thietBi = thietBi.Substring(tach + 3);
            }
            return tuyen + " · " + thietBi;
        }

        internal static string NhanNhomHe(string he) => string.IsNullOrWhiteSpace(he) ? "Chưa có tên hệ" : he.Trim();

        internal Button NutTongTheoHe(Func<IEnumerable<(string He, string Tong)>> doc)
        {
            var nut = NutChucNang("Tổng theo hệ ▾");
            nut.Margin = new Thickness(12, 0, 0, 0);
            nut.Padding = new Thickness(7, 1, 7, 1);
            nut.Click += (s, e) =>
            {
                var ds = new StackPanel();
                foreach (var cap in doc().OrderBy(x => x.He, StringComparer.CurrentCultureIgnoreCase))
                    ds.Children.Add(GiaoDien.Chu(cap.He + "   ·   " + cap.Tong, 12, _m.Chu));
                if (ds.Children.Count == 0) ds.Children.Add(GiaoDien.Chu("Bảng đang xem chưa có khối lượng.", 12, _m.Chu));
                var menu = new ContextMenu { PlacementTarget = nut, Placement = PlacementMode.Top };
                menu.Items.Add(new ScrollViewer
                {
                    Content = ds, MaxHeight = 330, MaxWidth = 620, Padding = new Thickness(8),
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                });
                nut.ContextMenu = menu;
                menu.IsOpen = true;
            };
            return nut;
        }

        IEnumerable<(string He, string Tong)> TongOngGioTheoHe()
        {
            if (_dangXemVatTu)
            {
                return _luoiVatTu.Items.OfType<DongVatTuKL>().GroupBy(v => NhanNhomHe(v.He))
                    .Select(g => (g.Key, string.Join(" · ", g.GroupBy(v => v.DonVi)
                        .Select(d => $"{d.Sum(v => v.SoLuong):#,0.###} {d.Key}"))));
            }
            var rows = _loc == 2 ? _luoiDat.Items.OfType<DongDatHangGio>().SelectMany(g => g.Dong) :
                _luoi.Items.OfType<HangKL>().Where(h => !h.LaTieuDe && !DaLoaiKhoiKL(h.Dong));
            return rows.GroupBy(h => NhanNhomHe(h.He)).Select(g =>
                (g.Key, $"Số lượng {g.Sum(h => h.Dong.N):#,0.###} · Diện tích {g.Sum(h => h.Dong.DienTichM2 ?? 0):N3} m²"));
        }

        internal static Border KhungHangTong(UIElement noiDung, BangMau mau)
        {
            return new Border
            {
                Child = noiDung, Padding = new Thickness(10, 4, 6, 4),
                BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = BangMau.KeNgangBangKL,
                Background = mau.HoverMem, Visibility = Visibility.Collapsed
            };
        }

        bool CoTongBang => !DangHienDongDaBo && !_dangXemVatTu && (_loc == 0 || _loc == 2);

        (double SoLuong, double DienTich) TongBangDangXem()
        {
            double soLuong = 0, dienTich = 0;
            if (_loc == 2)
            {
                foreach (var dong in _luoiDat.Items.OfType<DongDatHangGio>())
                {
                    soLuong += dong.SoLuong;
                    dienTich += dong.DienTich ?? 0;
                }
            }
            else
            {
                foreach (var hang in _luoi.Items.OfType<HangKL>())
                {
                    if (hang.LaTieuDe || DaLoaiKhoiKL(hang.Dong)) continue;
                    soLuong += hang.Dong.N;
                    dienTich += hang.Dong.DienTichM2 ?? 0;
                }
            }
            return (soLuong, dienTich);
        }

        void CapNhatTongBang()
        {
            if (!CoTongBang)
            {
                _tongSoLuongBang.Text = "";
                _tongDienTichBang.Text = "";
                _hangTongBang.Visibility = (_dangXemVatTu && _luoiVatTu.Items.Count > 0 ||
                    _loc == 1 && !DangHienDongDaBo && _luoi.Items.Count > 0)
                    ? Visibility.Visible : Visibility.Collapsed;
                return;
            }
            var tong = TongBangDangXem();
            _tongSoLuongBang.Text = "Số lượng " + tong.SoLuong.ToString("#,0.###", CultureInfo.CurrentCulture);
            _tongDienTichBang.Text = "Diện tích " + tong.DienTich.ToString("N3", CultureInfo.CurrentCulture) + " m²";
            _hangTongBang.Visibility = (_loc == 2 ? _luoiDat : _luoi).Items.Count > 0
                ? Visibility.Visible : Visibility.Collapsed;
        }

        void CapNhatTieuDeBang()
        {
            CapNhatTongBang();
            _tieuDeBang.Text = DangHienDongDaBo ? "Dòng đã bỏ khỏi KL" : _loc == 2 ? (_tuyenDangMo == null ? "Tổng hợp đặt hàng" : _tuyenDangMo.TieuDe) + " · " + _luoiDat.Items.OfType<DongDatHangGio>().Count() + " quy cách" : _dangXemVatTu ? "Thiết bị và ống theo phạm vi bốc · " + _vatTu.Count + " nhóm" : !_coKetQua ? "Chưa bốc khối lượng" : _tuyenDangMo == null ? "Toàn bộ bảng khối lượng" : _tuyenDangMo.TieuDe + " · " + _tuyenDangMo.Muc.Dong.Count(d => !DaLoaiKhoiKL(d)) + " dòng";
            _nutVeToanBo.Visibility = _tuyenDangMo == null && _dongTraKL.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        void MoTuyen(TuyenTraKL tuy, DongKL dong = null)
        {
            BoDauTraKL();
            var cu = _tuyenDangMo;
            _tuyenDangMo = tuy;
            _hienDongDaBo.IsChecked = false;
            _loc = 0;
            DatChip();
            LamTuoi();
            CapNhatTieuDeBang();
            if (cu != tuy) DungCay();
            var hang = _hang.FirstOrDefault(h => h.Muc == tuy.Muc && h.Dong == dong);
            if (hang == null) return;
            _diToiDong = true;
            try
            {
                _luoi.SelectedItem = hang;
                _luoi.ScrollIntoView(hang);
            }
            finally { _diToiDong = false; }
        }

        void VeToanBo()
        {
            var cu = _tuyenDangMo;
            BoDauTraKL();
            _tuyenDangMo = null;
            _tuKhoa.Clear();
            _hienDongDaBo.IsChecked = false;
            _loc = 0;
            DatChip();
            LamTuoi();
            CapNhatTieuDeBang();
            DungCay();
            var hang = _hang.FirstOrDefault(h => h.Muc == cu?.Muc && !h.LaTieuDe && _luoi.Items.Contains(h));
            if (hang != null) _luoi.ScrollIntoView(hang);
        }

        IEnumerable<DongKL> CacDongKhoi(MucKL muc, KhoiKL k)
            => muc.Dong.Skip(k.DongDau).Take(k.DongCuoi - k.DongDau + 1).Where(d => !DaLoaiKhoiKL(d));

        void TroiToiKhoi(MucKL muc, KhoiKL k)
        {
            var ds = CacDongKhoi(muc, k).ToList();
            if (ds.Count == 0) return;
            MoTuyen(_tuyenDangMo, ds[0]);
            Chon(ds.SelectMany(d => d.Ids).Distinct().ToList());
        }

        void BoDauTraKL()
        {
            if (_dongTraKL.Count == 0) return;
            if (_luoi.SelectedItem is HangKL h && h.TraTuRevit) _luoi.SelectedItem = null;
            foreach (var dong in _dongTraKL)
            {
                dong.TraTuRevit = false;
                dong.Bao(nameof(HangKL.TraTuRevit));
            }
            _dongTraKL.Clear();
        }

        internal void TimTuRevit()
        {
            if (DangBocPhamVi || _ongMang?.DangBan == true) return;
            if (!ViecRevitKL.Yeu(app => AnToan("tìm từ Revit", () =>
            {
                if (_mo != this || !IsVisible || DangBocPhamVi) return;
                var ui = app.ActiveUIDocument;
                if (!Compat.CungTaiLieu(ui?.Document, _doc))
                {
                    BaoKetQuaTim("Chuyển sang đúng mô hình của bảng KL.");
                    return;
                }
                TimTuRevitTrongCacBang(ui.Selection.GetElementIds());
            }))) BaoKetQuaTim("Revit đang xử lý yêu cầu. Bấm lại khi Revit rảnh.");
        }

        void BaoKetQuaTim(string nhan)
        {
            if (_ongMang != null) _ongMang.BaoPhamViChung(100, nhan);
            else _oTrangThai.Text = nhan;
        }

        void TimTuRevitTrongCacBang(ICollection<RvId> idChon)
        {
            if (idChon.Count == 0)
            {
                BaoKetQuaTim("Chọn hệ hoặc phần tử trong Revit, rồi bấm Tìm từ Revit.");
                return;
            }

            var idTrucTiep = new HashSet<long>();
            var tuyenMang = new HashSet<RvId>();
            bool chonMang = false;
            void Them(Autodesk.Revit.DB.Element e)
            {
                if (e is Autodesk.Revit.DB.InsulationLiningBase boc)
                    idTrucTiep.Add(Compat.Id(boc.HostElementId));
                else if (e is Autodesk.Revit.DB.Electrical.CableTrayRun tuyen)
                {
                    tuyenMang.Add(tuyen.Id);
                    chonMang = true;
                }
                else if (e != null)
                {
                    idTrucTiep.Add(Compat.Id(e.Id));
                    long loai = e.Category == null ? 0 : Compat.Id(e.Category.Id);
                    chonMang |= loai == (long)Autodesk.Revit.DB.BuiltInCategory.OST_CableTray ||
                        loai == (long)Autodesk.Revit.DB.BuiltInCategory.OST_CableTrayFitting;
                }
            }
            var canDoc = new Queue<RvId>(idChon);
            var daDoc = new HashSet<RvId>();
            while (canDoc.Count > 0)
            {
                var id = canDoc.Dequeue();
                if (!daDoc.Add(id)) continue;
                var e = _doc.GetElement(id);
                if (e is Autodesk.Revit.DB.IndependentTag tag)
                {
                    foreach (var idTag in tag.GetTaggedLocalElementIds()) canDoc.Enqueue(idTag);
                }
                else if (e is Autodesk.Revit.DB.Group nhom)
                {
                    foreach (var idThanhVien in nhom.GetMemberIds()) canDoc.Enqueue(idThanhVien);
                }
                else if (e is Autodesk.Revit.DB.MEPSystem he)
                {
                    var mang = (he as Autodesk.Revit.DB.Plumbing.PipingSystem)?.PipingNetwork ??
                        (he as Autodesk.Revit.DB.Mechanical.MechanicalSystem)?.DuctNetwork;
                    if (mang != null)
                        foreach (Autodesk.Revit.DB.Element phanTu in mang) Them(phanTu);
                    if (he.Elements != null)
                        foreach (Autodesk.Revit.DB.Element phanTu in he.Elements) Them(phanTu);
                    Them(he.BaseEquipment);
                }
                else Them(e);
            }

            if (tuyenMang.Count > 0 && _bangTheoHe.TryGetValue(MenuHeBocKL.Mang, out var bangMang))
            {
                foreach (long id in bangMang.IdTrongBang().Distinct())
                    if (_doc.GetElement(Compat.Id(id)) is Autodesk.Revit.DB.Electrical.CableTray mang &&
                        tuyenMang.Contains(mang.RunId))
                        idTrucTiep.Add(id);
            }

            var idGio = new HashSet<long>(idTrucTiep);
            var heTimThay = HeCoPhanChon(idTrucTiep);
            if (heTimThay == null)
            {
                idGio.UnionWith(BocKLOngGio.HatGiong(_doc, idChon).Select(e => Compat.Id(e.Id)));
                if (HeCoPhanChon(idGio) == MenuHeBocKL.OngGio) heTimThay = MenuHeBocKL.OngGio;
            }

            if (heTimThay == null && chonMang) heTimThay = MenuHeBocKL.Mang;
            bool chuyenHe = heTimThay != null && heTimThay != _heHien;
            if (chuyenHe) ChonHeMenu(heTimThay);
            if (_ongMang != null)
            {
                _ongMang.HienTuRevit(idTrucTiep, chuyenHe);
                return;
            }
            if (chuyenHe)
            {
                _loc = 0;
                _hienDongDaBo.IsChecked = false;
                DatChip();
            }
            TimTrongBangOngGio(idChon, idGio, idTrucTiep);
        }

        string HeCoPhanChon(HashSet<long> ids)
        {
            var diem = new Dictionary<string, int>
            {
                [MenuHeBocKL.OngGio] = _hang.Where(h => !h.LaTieuDe).SelectMany(h => h.Dong.Ids)
                    .Concat(_vatTu.SelectMany(v => v.Ids)).Where(ids.Contains).Distinct().Count()
            };
            foreach (var cap in _bangTheoHe)
                diem[cap.Key] = cap.Value.IdTrongBang().Where(ids.Contains).Distinct().Count();
            return diem.Where(cap => cap.Value > 0)
                .OrderByDescending(cap => cap.Value).ThenByDescending(cap => cap.Key == _heHien)
                .Select(cap => cap.Key).FirstOrDefault();
        }

        void TimTrongBangOngGio(ICollection<RvId> idChon, HashSet<long> ids, HashSet<long> chonTrucTiep)
        {
            var khop = _hang.Where(h => !h.LaTieuDe && h.Dong.Ids.Any(ids.Contains)).ToList();
            var con = khop.Where(h => !DaLoaiKhoiKL(h.Dong)).ToList();
            var vatTu = _vatTu.FirstOrDefault(v => v.Ids.Any(ids.Contains));
            BoDauTraKL();
            var daBo = khop.Where(h => _dongDaBo.Contains(h.Dong)).ToList();
            if (khop.Count == 0 && vatTu == null && idChon.Count == 1 &&
                DocKLOngMang.HeThietBiOng(_doc, _doc.GetElement(idChon.First())) is string he)
            {
                var tab = MenuHeBocKL.TabCuaHe(he);
                _oTrangThai.Text = "Thiết bị thuộc " + (tab ?? he) + " và chưa có trong phạm vi đã bốc.";
                BaoKhongCoKL(_oTrangThai.Text);
                return;
            }
            if (_loc == 2 && !DangHienDongDaBo)
            {
                TimNhomDatHang(khop, chonTrucTiep);
                return;
            }
            bool dungDongDaBo = chonTrucTiep.Count == 1 &&
                daBo.Any(h => h.Dong.Ids.Count == 1 && h.Dong.Ids.Any(chonTrucTiep.Contains)) &&
                !con.Any(h => h.Dong.Ids.Count == 1 && h.Dong.Ids.Any(chonTrucTiep.Contains));
            if (daBo.Count > 0 && (con.Count == 0 || dungDongDaBo))
            {
                HienDongTuRevit(daBo.OrderBy(h => h.Dong.Ids.Count).ToList(), daBo: true);
                _oTrangThai.Text = "Dòng đã loại khỏi KL · Bấm Khôi phục KL để đưa dòng trở lại bảng.";
                BaoPhanChuaCoKL(idChon);
                return;
            }
            if (con.Count == 0)
            {
                if (vatTu != null)
                {
                    _diToiDong = true;
                    try
                    {
                        _tuyenDangMo = null;
                        _tuKhoa.Clear();
                        _hienDongDaBo.IsChecked = false;
                        _loc = 0;
                        HienBangVatTu(true);
                        DatChip();
                        LamTuoi();
                        DungCay();
                        _luoiVatTu.SelectedItem = vatTu;
                        _luoiVatTu.ScrollIntoView(vatTu);
                        CapNhatTieuDeBang();
                    }
                    finally { _diToiDong = false; }
                    _oTrangThai.Text = "Đã tìm thấy phần tử trong Thiết bị / ống.";
                    BaoPhanChuaCoKL(idChon);
                    return;
                }
                CapNhatTieuDeBang();
                _oTrangThai.Text = khop.Any(h => _dongDuoiLMin.Contains(h.Dong)) ? "Dòng tương ứng ngắn hơn L min và đã được bỏ qua."
                    : khop.Count > 0 ? "Dòng tương ứng đã bỏ khỏi KL. Có thể xem ở Hiện dòng đã bỏ."
                    : _tuyen.Any(t => t.PhanTu.Overlaps(ids)) ? "Phần chọn thuộc tuyến đã bốc và không có dòng gia công riêng trong bảng KL."
                    : "Phần chọn chưa có trong bảng KL hiện tại.";
                BaoKhongCoKL(_oTrangThai.Text);
                return;
            }

            HienDongTuRevit(con);
            _oTrangThai.Text = con.Count == 1
                ? con[0].Muc.Ten + " · STT " + con[0].Stt
                : "Tìm thấy " + con.Count + " dòng KL trong bảng.";
            if (khop.Count > con.Count)
                _oTrangThai.Text += " · " + (khop.Count - con.Count) + " dòng đã bỏ khỏi KL.";
            BaoPhanChuaCoKL(idChon);
        }

        void TimNhomDatHang(List<HangKL> khop, HashSet<long> chonTrucTiep)
        {
            var trucTiep = khop.Where(h => h.Dong.Ids.Any(chonTrucTiep.Contains)).ToList();
            var canTim = trucTiep.Count > 0 ? trucTiep : khop;
            var dongDat = new HashSet<HangKL>(canTim.Where(h => !h.CanKiem && !DaLoaiKhoiKL(h.Dong)));
            var nhom = _luoiDat.Items.OfType<DongDatHangGio>().Where(g => g.Dong.Any(dongDat.Contains)).ToList();
            if (nhom.Count == 0 && dongDat.Count > 0 && _tuyenDangMo != null)
            {
                _tuyenDangMo = null;
                _tuKhoa.Clear();
                NapBangDatHang();
                DungCay();
                CapNhatTieuDeBang();
                nhom = _luoiDat.Items.OfType<DongDatHangGio>().Where(g => g.Dong.Any(dongDat.Contains)).ToList();
            }
            if (nhom.Count == 0)
            {
                _luoiDat.SelectedItem = null;
                _oTrangThai.Text = canTim.Any(h => h.CanKiem && !DaLoaiKhoiKL(h.Dong))
                    ? "Phần chọn nằm trong Cần kiểm."
                    : canTim.Any(h => _dongDaBo.Contains(h.Dong))
                    ? "Dòng đã loại khỏi KL. Có thể xem trong Theo vị trí."
                    : canTim.Any(h => _dongDuoiLMin.Contains(h.Dong))
                    ? "Dòng ngắn hơn L min."
                    : "Phần chọn chưa có quy cách trong bảng Đặt hàng.";
                BaoKhongCoKL(_oTrangThai.Text);
                return;
            }

            var dau = nhom[0];
            _diToiDong = true;
            try
            {
                _luoiDat.SelectedItem = dau;
                _luoiDat.ScrollIntoView(dau);
                _chonXem3D = dau.Ids;
            }
            finally { _diToiDong = false; }
            _oTrangThai.Text = nhom.Count == 1 ? $"Đặt hàng · STT {dau.Stt} · {dau.MoTa}"
                : $"Đặt hàng · Tìm thấy {nhom.Count} nhóm quy cách.";
        }

        void HienDongTuRevit(List<HangKL> con, bool daBo = false)
        {
            _diToiDong = true;
            try
            {
                _tuyenDangMo = null;
                _tuKhoa.Clear();
                _hienDongDaBo.IsChecked = daBo;
                _loc = 0;
                HienBangVatTu(false);
                foreach (var h in con)
                {
                    h.TraTuRevit = true;
                    h.Bao(nameof(HangKL.TraTuRevit));
                }
                _dongTraKL.AddRange(con);
                DatChip();
                LamTuoi();
                DungCay();
                _luoi.SelectedItem = con[0];
                _luoi.ScrollIntoView(con[0]);
                CapNhatTieuDeBang();
            }
            finally { _diToiDong = false; }
        }

        void BaoPhanChuaCoKL(ICollection<RvId> chon)
        {
            if (chon.Count < 2) return;
            var coKL = new HashSet<long>(_hang.Where(h => !h.LaTieuDe).SelectMany(h => h.Dong.Ids)
                .Concat(_vatTu.SelectMany(v => v.Ids)));
            int thieu = chon.Count(id => !coKL.Contains(Compat.Id(id)) &&
                !BocKLOngGio.HatGiong(_doc, new[] { id }).Any(e => coKL.Contains(Compat.Id(e.Id))));
            if (thieu > 0) BaoKhongCoKL($"{thieu}/{chon.Count} phần tử được chọn chưa có trong bảng KL hiện tại.");
        }

        internal static void BaoKhongCoKL(string noiDung)
        {
            Autodesk.Revit.UI.TaskDialog.Show("Bốc KL MEP", noiDung);
        }

        void KiemTraKLTong()
        {
            if (_dangDoiPhamVi || _dangXuat || _bangTheoHe.Values.Any(b => b.DangBan)) return;
            if (!ViecRevitKL.Yeu(app => AnToan("kiểm tra KL tổng", () =>
            {
                if (_mo != this || !IsVisible) return;
                var ui = app.ActiveUIDocument;
                void Bao(string nhan)
                {
                    if (_ongMang == null) _oTrangThai.Text = nhan;
                    else _ongMang.BaoKiemKL(nhan);
                }
                if (!Compat.CungTaiLieu(ui?.Document, _doc))
                {
                    Bao("Chuyển sang đúng mô hình của bảng KL.");
                    return;
                }

                var chon = ui.Selection.GetElementIds();
                if (_chonKiemKL != null)
                {
                    if (_chonKiemKL.SetEquals(chon))
                    {
                        ui.Selection.SetElementIds(_chonTruocKiemKL.Where(id => _doc.GetElement(id) != null).ToList());
                        ui.RefreshActiveView();
                        ChonBoiCuaSo = null;
                        _docChonBoiCuaSo = null;
                    }
                    _chonKiemKL = null;
                    _chonTruocKiemKL = null;
                    _nutKiemKLTong.Content = "Kiểm tra KL tổng";
                    NutSangKL.Dat(_nutKiemKLTong, false);
                    Bao("Đã thoát kiểm tra KL tổng.");
                    return;
                }

                var ids = _hang.Where(h => !h.LaTieuDe && !DaLoaiKhoiKL(h.Dong)).SelectMany(h => h.Dong.Ids)
                    .Concat(_vatTu.SelectMany(v => v.Ids))
                    .Concat(_bangTheoHe.Values.SelectMany(b => b.IdsDaTinhKL()))
                    .Distinct().Select(Compat.Id).Where(id => _doc.GetElement(id) != null).ToList();
                if (ids.Count == 0)
                {
                    _chonKiemKL = null;
                    _chonTruocKiemKL = null;
                    _nutKiemKLTong.Content = "Kiểm tra KL tổng";
                    NutSangKL.Dat(_nutKiemKLTong, false);
                    Bao("Bảng chưa có phần tử để kiểm tra.");
                    return;
                }

                ui.Selection.SetElementIds(ids);
                _chonTruocKiemKL = chon.ToList();
                _chonKiemKL = new HashSet<RvId>(ui.Selection.GetElementIds());
                ChonBoiCuaSo = new HashSet<long>(_chonKiemKL.Select(Compat.Id));
                _docChonBoiCuaSo = _doc;
                ui.RefreshActiveView();
                _nutKiemKLTong.Content = "Thoát kiểm tra KL";
                NutSangKL.Dat(_nutKiemKLTong, true);
                Bao($"Đã chọn {_chonKiemKL.Count:N0} phần tử có trong KL. Revit làm sáng các phần tử đang thấy trong view.");
            }))) _oTrangThai.Text = "Revit đang xử lý yêu cầu. Bấm lại khi Revit rảnh.";
        }

        internal Button NutChucNang(string nhan, string bieuTuong = null)
        {
            var b = GiaoDien.Nut(this, nhan, bieuTuong, "NutPhu");
            b.Background = _m.MatThe;
            b.BorderBrush = _m.VienManh;
            b.FontWeight = FontWeights.SemiBold;
            return b;
        }

        static IEnumerable<(string Cot, string Nhan, bool AnMacDinh)> CacCotBangKL()
            => XuatExcelKL.CotHienThi.Concat(new[] { (nameof(HangKL.TenRevit), "Tên trong Revit", false), (nameof(HangKL.He), "Hệ", false) });

        internal static Style KieuChuTenRevit(Style goc)
        {
            var kieu = new Style(typeof(TextBlock), goc);
            kieu.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
            kieu.Setters.Add(new Setter(ToolTipService.ToolTipProperty, new Binding(nameof(TextBlock.Text)) { RelativeSource = RelativeSource.Self }));
            return kieu;
        }

        MenuItem MucCotExcel()
        {
            var menu = new MenuItem { Header = "Hiện / ẩn cột" };
            if (_luoiVatTu.Visibility == Visibility.Visible)
            {
                var anVatTu = DocCotVatTuAn();
                foreach (var cot in _luoiVatTu.Columns.OrderBy(c => c.DisplayIndex))
                    ThemMucCot(menu, NhanCot(cot), cot.SortMemberPath, cot.Visibility == Visibility.Visible, hien =>
                    {
                        cot.Visibility = hien ? Visibility.Visible : Visibility.Collapsed;
                        if (hien) anVatTu.Remove(cot.SortMemberPath); else anVatTu.Add(cot.SortMemberPath);
                        _tuyChon.CotVatTuAn = string.Join(",", _luoiVatTu.Columns.OrderBy(c => c.DisplayIndex)
                            .Select(c => c.SortMemberPath).Where(anVatTu.Contains));
                        LuuTuyChon();
                    });
                return menu;
            }

            bool xemDatHang = _luoiDat.Visibility == Visibility.Visible;
            var cotDangXem = xemDatHang ? _cotDatHang : _cotBang;
            menu.Items.Add(new MenuItem { Header = xemDatHang ? "Bảng đặt hàng" : "Bảng KL", IsEnabled = false });
            foreach (var cap in cotDangXem.OrderBy(c => c.Value.DisplayIndex))
                ThemMucCot(menu, NhanCot(cap.Value), cap.Key, cap.Value.Visibility == Visibility.Visible,
                    hien => DatHienCotExcel(cap.Key, hien));

            var chiTrongExcel = XuatExcelKL.CotHienThi.Where(c => !cotDangXem.ContainsKey(c.Cot)).ToArray();
            if (chiTrongExcel.Length > 0)
            {
                var an = XuatExcelKL.DocCotAn(_tuyChon.CotExcelAn);
                menu.Items.Add(new Separator());
                menu.Items.Add(new MenuItem { Header = "Cột Excel ngoài bảng này", IsEnabled = false });
                foreach (var c in chiTrongExcel)
                    ThemMucCot(menu, c.Nhan, c.Cot, !an.Contains(c.Cot), hien => DatHienCotExcel(c.Cot, hien));
            }
            return menu;
        }

        static string NhanCot(DataGridColumn cot)
            => (cot.Header as TextBlock)?.Text ?? Convert.ToString(cot.Header, CultureInfo.CurrentCulture);

        static void ThemMucCot(MenuItem menu, string nhan, string khoa, bool hien, Action<bool> dat)
        {
            var item = new MenuItem { Header = nhan, Tag = khoa, IsCheckable = true, IsChecked = hien, StaysOpenOnClick = true };
            item.Click += (s, e) => dat(item.IsChecked);
            menu.Items.Add(item);
        }

        HashSet<string> DocCotVatTuAn() => new HashSet<string>(
            (_tuyChon.CotVatTuAn ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries),
            StringComparer.Ordinal);

        void DatHienCotExcel(string cot, bool hien)
        {
            var an = XuatExcelKL.DocCotAn(_tuyChon.CotExcelAn);
            if (hien) an.Remove(cot); else an.Add(cot);
            var trangThai = hien ? Visibility.Visible : Visibility.Collapsed;
            if (_cotBang.TryGetValue(cot, out var chiTiet)) chiTiet.Visibility = trangThai;
            if (_cotDatHang.TryGetValue(cot, out var datHang)) datHang.Visibility = trangThai;
            _tuyChon.CotExcelAn = string.Join(",", CacCotBangKL().Where(x => an.Contains(x.Cot)).Select(x => x.Cot));
            LuuTuyChon();
        }

        Button NutPhamVi(string nhan, string goiY, PhamViBocKL phamVi)
        {
            var b = NutChucNang(nhan);
            b.Margin = new Thickness(0, 0, 4, 3);
            b.Padding = new Thickness(7, 4, 7, 4);
            b.MinWidth = 0;
            b.ToolTip = goiY;
            b.Click += (s, e) => AnToan("đổi phạm vi", () => DoiPhamVi(phamVi, b));
            return b;
        }

        [DllImport("user32.dll")]
        static extern IntPtr SetActiveWindow(IntPtr hWnd);

        internal IntPtr TayNamBangKL => new WindowInteropHelper(this).Handle;
        internal const string NhacQuetTiep = " Kéo vùng tiếp theo, bấm vào bảng KL hoặc bấm Esc để kết thúc.";

        internal void BaoKetThucQuet(int soKhung)
        {
            var hop = new Autodesk.Revit.UI.TaskDialog("Bốc KL MEP")
            {
                TitleAutoPrefix = false,
                MainInstruction = "Đã kết thúc quét vùng",
                MainContent = soKhung > 0 ? $"Đã giữ {soKhung:N0} vùng quét trong bảng KL." : "Chưa thêm vùng nào.",
                CommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons.Ok
            };
            hop.Show();
        }

        internal void KichHoatVungQuet()
        {
            var cuaSoRevit = new WindowInteropHelper(this).Owner;
            if (cuaSoRevit != IntPtr.Zero) SetActiveWindow(cuaSoRevit);
        }

        void DoiPhamVi(PhamViBocKL phamVi, Button nut)
        {
            if (_dangDoiPhamVi || _dangXuat) return;
            bool quet = phamVi == PhamViBocKL.QuetVung;
            _dangDoiPhamVi = true;
            NutSangKL.Dat(nut, true);
            HienDangDoc(5, phamVi == PhamViBocKL.CaView ? "Đang bốc cả view…" :
                phamVi == PhamViBocKL.ChonTuyen ? "Đang mở chế độ chọn tuyến…" : "Đang mở chế độ quét vùng…");
            var choRevit = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            Action<Autodesk.Revit.UI.UIApplication> yeuCau = app => AnToan("bốc theo phạm vi", () =>
            {
                choRevit?.Stop();
                bool xong = false;
                bool bamBang = false;
                try
                {
                    if (_mo != this) return;
                    if (!Compat.CungTaiLieu(app.ActiveUIDocument?.Document, _doc))
                    {
                        _oTrangThai.Text = "Chuyển sang đúng mô hình của bảng KL.";
                        return;
                    }
                    XemKLBaChieu.VeNeuDangXem(app.ActiveUIDocument);
                    _dangXem3D=false;
                    _chonXem3D=null;
                    if (phamVi == PhamViBocKL.ChonTuyen) Hide();
                    if (quet)
                    {
                        _tienTrinh.Visibility = Visibility.Collapsed;
                        CapNhatTieuDeBang();
                        _oTrangThai.Text = "Kéo khung trên mặt bằng. Bấm vào bảng KL hoặc bấm Esc để kết thúc.";
                    }
                    do
                    {
                        var khung = quet ? new List<KhungQuetKL>(_khungQuet) : null;
                        bool doiView = quet && khung.Any(k => !k.ViewId.Equals(app.ActiveUIDocument.ActiveView.Id));
                        bool coDongMoi = false;
                        var diemTuyenCu = phamVi == PhamViBocKL.ChonTuyen && Equals(_viewTuyenId, app.ActiveUIDocument.ActiveView.Id)
                            ? _chon : null;
                        var bao = BocKLOngGio.ChayPhamVi(app, phamVi, () =>
                        {
                            if (_mo != this) return;
                            if (!IsVisible) Show();
                        }, (phanTram, nhan) => HienDangDoc(phanTram, nhan, veNgay: true), khung,
                            _quetVung ? _chon : null, phanTu =>
                        {
                            if (doiView)
                            {
                                _dauVungQuet.Clear();
                                _thuTuVung.Clear();
                                BoDanhSachDaDocLai();
                            }
                            GiuDongDaBoKhiThay(phanTu);
                            coDongMoi = ThuTuVungQuetKL.Ghi(_thuTuVung, doiView ? null : _chon, phanTu.Select(e => Compat.Id(e.Id)), khung.Count);
                            _khungQuet = khung;
                            if (coDongMoi)
                            {
                                _hienDongDaBo.IsChecked = false;
                                HienBangVatTu(false);
                            }
                        }, quet ? TayNamBangKL : IntPtr.Zero, out var daHuy, out var trangThaiQuet, diemTuyenCu);
                        if (trangThaiQuet == TrangThaiKhungQuet.BamBang)
                        {
                            bamBang = true;
                            _oTrangThai.Text = "Đã kết thúc quét vùng.";
                            break;
                        }
                        if (trangThaiQuet == TrangThaiKhungQuet.KhungQuaNho)
                        {
                            _oTrangThai.Text = "Khung quá nhỏ." + NhacQuetTiep;
                            VeBangTruocKhiQuetTiep();
                            continue;
                        }
                        if (!string.IsNullOrEmpty(bao))
                        {
                            _oTrangThai.Text = quet && daHuy ? "Đã kết thúc quét vùng." : bao;
                            break;
                        }

                        xong = true;
                        _oTrangThai.Text = !quet ? (diemTuyenCu?.Count > 0
                            ? "Đã cập nhật bảng với các tuyến chọn cộng dồn."
                            : "Đã bốc khối lượng theo phạm vi mới.") :
                            (coDongMoi ? "Các dòng mới ở đầu bảng KL." : "Vùng quét không có phần tử mới.") +
                            NhacQuetTiep;
                        if (coDongMoi && _luoi.Items.OfType<HangKL>().FirstOrDefault() is HangKL hangDau)
                            _luoi.ScrollIntoView(hangDau);
                        if (quet)
                        {
                            KetThucTienTrinh(true);
                            VeBangTruocKhiQuetTiep();
                        }
                    } while (quet);
                }
                finally
                {
                    if (_mo == this && !IsVisible) Show();
                    NutSangKL.Dat(nut, false);
                    DongDangDoc(xong);
                }
                if (bamBang) BaoKetThucQuet(_khungQuet.Count);
            });

            void HienLaiKhiChuaNhan(string bao)
            {
                if (_mo == this && !IsVisible) Show();
                _oTrangThai.Text = bao;
                NutSangKL.Dat(nut, false);
                DongDangDoc();
            }

            if (!quet)
            {
                if (!ViecRevitKL.Yeu(yeuCau))
                    HienLaiKhiChuaNhan("Revit đang xử lý yêu cầu. Bấm lại khi Revit rảnh.");
                return;
            }

            // Kích hoạt cửa sổ chủ để Revit nhận khung quét, giữ bảng KL hiện nguyên vị trí.
            choRevit.Tick += (s, e) =>
            {
                choRevit.Stop();
                if (ViecRevitKL.HuyYeuCauDangCho(yeuCau))
                    HienLaiKhiChuaNhan("Revit chưa vào được chế độ quét. Bảng KL vẫn còn, có thể bấm Quét vùng lại.");
            };
            KichHoatVungQuet();
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
            {
                if (_mo == this && ViecRevitKL.Yeu(yeuCau)) choRevit.Start();
                else HienLaiKhiChuaNhan("Revit đang xử lý yêu cầu. Bấm lại khi Revit rảnh.");
            }));
        }

        internal void VeBangTruocKhiQuetTiep()
        {
            if (IsVisible)
                Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => { }));
        }

        void CapNhatTienTrinh(int phanTram, string nhan)
        {
            _tienTrinh.Visibility = Visibility.Visible;
            _dangDoc.Value = phanTram;
            _phanTram.Text = phanTram.ToString(CultureInfo.InvariantCulture) + "%";
            _tieuDeBang.Text = nhan;
            _oTrangThai.Text = nhan;
        }

        void HienDangDoc(int phanTram, string nhan, bool veNgay = false)
        {
            CapNhatTienTrinh(phanTram, nhan);
            _nutBoTatCa.IsEnabled = false;
            _nutCapNhatKL.IsEnabled = false;
            _oLMin.IsEnabled = false;
            DatNutXuat(false);
            if (veNgay) VeBangTruocKhiQuetTiep();
        }

        void KetThucTienTrinh(bool xong)
        {
            if (xong)
            {
                _dangDoc.Value = 100;
                _phanTram.Text = "100%";
            }
            else
            {
                _tienTrinh.Visibility = Visibility.Collapsed;
            }
            CapNhatTieuDeBang();
            CapNhatNutBangKL();
            DatNutXuat(_coKetQua && !_dangXuat && !_dangDoiPhamVi);
        }

        void DongDangDoc(bool xong = false)
        {
            _dangDoiPhamVi = false;
            KetThucTienTrinh(xong);
        }

        // ---------------- lưới ----------------

        DataGrid TaoLuoi()
        {
            var g = new DataGrid
            {
                AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, CanUserReorderColumns = false, CanUserSortColumns = false,
                HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow,
                GridLinesVisibility = DataGridGridLinesVisibility.All, HorizontalGridLinesBrush = BangMau.KeNgangBangKL, VerticalGridLinesBrush = BangMau.KeDocBangKL, Background = BangMau.NenBangKL, BorderThickness = new Thickness(0),
                // Các cột nhập giữ cơ chế định vị của dòng.
                EnableRowVirtualization = true, EnableColumnVirtualization = true, RowHeaderWidth = 0, FontSize = 12.5,
            };
            DatTieuDeCotKL(g);
            if (TryFindResource("OLuoi") is Style ol) g.CellStyle = ol;
            var kieuHang = new Style(typeof(DataGridRow), TryFindResource("HangLuoi") as Style);
            var tdNen = _m.HoverMem;
            var tdChu = _m.Chu;
            var kiemNen = _m.TheoMuc(XMEP.Core.KetQua.Muc.CanKiem).nen;
            var t1 = new DataTrigger { Binding = new Binding(nameof(HangKL.LaTieuDe)), Value = true };
            t1.Setters.Add(new Setter(BackgroundProperty, tdNen));
            t1.Setters.Add(new Setter(ForegroundProperty, tdChu));
            t1.Setters.Add(new Setter(FontWeightProperty, FontWeights.Bold));
            var t2 = new DataTrigger { Binding = new Binding(nameof(HangKL.CanKiem)), Value = true };
            t2.Setters.Add(new Setter(BackgroundProperty, kiemNen));
            kieuHang.Triggers.Add(t2);
            kieuHang.Triggers.Add(t1);
            var tra = new DataTrigger { Binding = new Binding(nameof(HangKL.TraTuRevit)), Value = true };
            tra.Setters.Add(new Setter(BorderBrushProperty, BangMau.Co(BangMau.Mau(_m.Toi ? 0x81BCFF : 0x3569A5))));
            tra.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0, 1, 0, 1)));
            kieuHang.Triggers.Add(tra);
            var dangChon = new Trigger { Property = DataGridRow.IsSelectedProperty, Value = true };
            dangChon.Setters.Add(new Setter(BackgroundProperty, BangMau.NenHangChonKL));
            dangChon.Setters.Add(new Setter(BorderBrushProperty, BangMau.VienHangChonKL));
            dangChon.Setters.Add(new Setter(BorderThicknessProperty, BangMau.DoDayVienHangChonKL));
            kieuHang.Triggers.Add(dangChon);
            var daBo = new DataTrigger { Binding = new Binding(nameof(HangKL.DaBo)), Value = true };
            daBo.Setters.Add(new Setter(BackgroundProperty, BangMau.Co(BangMau.Mau(0xE1D4D0))));
            kieuHang.Triggers.Add(daBo);
            var daBoDangChon = new MultiDataTrigger();
            daBoDangChon.Conditions.Add(new Condition(new Binding(nameof(HangKL.DaBo)), true));
            daBoDangChon.Conditions.Add(new Condition(new Binding(nameof(DataGridRow.IsSelected))
                { RelativeSource = RelativeSource.Self }, true));
            daBoDangChon.Setters.Add(new Setter(BackgroundProperty, BangMau.Co(BangMau.Mau(0xE5B8AB))));
            daBoDangChon.Setters.Add(new Setter(BorderBrushProperty, VienLoaiKL));
            kieuHang.Triggers.Add(daBoDangChon);
            g.RowStyle = kieuHang;

            Cot(g, "Hệ", nameof(HangKL.He), 125, nameof(HangKL.He));
            Cot(g, "STT", nameof(HangKL.Stt), 44, "A");
            Cot(g, "Mã", nameof(HangKL.Ma), 42, "B",
                goiY: "Gõ để thay mã. Bấm đúp đặt con trỏ tại chỗ bấm, F2 sửa từ cuối. Để trống để dùng mã tự nhận.",
                luu: LuuMaDong, docKhiSua: h => h.Ma, truongNhap: nameof(HangKL.Ma));
            Cot(g, "Diễn giải", nameof(HangKL.MoTa), 300, "C", xuongDong: true);
            Cot(g, "Tên trong Revit", nameof(HangKL.TenRevit), 250, nameof(HangKL.TenRevit),
                goiY: "Tên Family và Type gốc. Rê chuột để xem đầy đủ.");
            foreach (var c in new[] { ("W", "D"), ("H", "E"), ("W'", "F"), ("H'", "G"), ("W''", "H"), ("H''", "I"), ("L", "J"), ("R/Ø", "K"), ("E/góc", "L") })
            {
                int chiSo = c.Item2[0] - 'D';
                Cot(g, c.Item1, c.Item2, 54, c.Item2,
                    goiY: "Gõ đè hoặc bấm đúp để sửa số. Dùng dấu phẩy hoặc dấu chấm cho phần thập phân.",
                    luu: (h, chu) => LuuSoDong(h, chiSo, chu),
                    docKhiSua: h => MoTaKL.So(DocChinSo(h.Dong)[chiSo]), truongNhap: nameof(HangKL.OSoNhap));
            }
            Cot(g, "SL", nameof(HangKL.N), 40, "N");
            Cot(g, "Diện tích (m²)", nameof(HangKL.DienTich), 115, "O", goiY: "Diện tích gia công cả dòng, đã nhân số lượng.");
            Cot(g, "Lớp bọc", nameof(HangKL.R), 185, "R", xuongDong: true, goiY: "Tên type và độ dày lớp bọc theo Revit.");
            Cot(g, "Kiểu mối ghép", nameof(HangKL.KieuMoiGhep), 120, "Q",
                goiY: "Gõ để thay kiểu mối ghép. Bấm đúp đặt con trỏ tại chỗ bấm, F2 sửa từ cuối. Để trống để dùng kiểu tự nhận.",
                luu: LuuKieuMoiGhepDong, docKhiSua: h => h.KieuMoiGhep, truongNhap: nameof(HangKL.KieuMoiGhepSuaTay));
            Cot(g, "Kiểu lệch", nameof(HangKL.T), 150, "T");
            Cot(g, "Ghi chú / Cần kiểm", nameof(HangKL.GhiChu), 360, "S", xuongDong: true,
                goiY: "Gõ để thay ghi chú. Bấm đúp đặt con trỏ tại chỗ bấm, F2 sửa từ cuối. Enter lưu. Esc hủy.", luu: LuuGhiChuDong, docKhiSua: h => h.GhiChuTay, truongNhap: nameof(HangKL.GhiChuTay));
            g.BeginningEdit += (s, e) => e.Cancel = _dangDoiPhamVi || _dangXuat ||
                !(e.Row.Item is HangKL h) || h.LaTieuDe;
            g.PreviewTextInput += (s, e) =>
            {
                if (_dangDoiPhamVi || _dangXuat || string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl) ||
                    !(g.CurrentColumn is CotNhapKL cot) || cot.DangSua ||
                    !(g.CurrentCell.Item is HangKL h) || h.LaTieuDe) return;
                // Truyền luôn ký tự đầu vào trình nhập để thay giá trị cũ.
                if (g.BeginEdit(e)) e.Handled = true;
            };
            g.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter || !(g.SelectedItem is HangKL h) || h.LaTieuDe ||
                    _dangDoiPhamVi || _dangXuat) return;
                e.Handled = true;
                if (g.CurrentColumn is CotNhapKL cot && cot.DangSua)
                    cot.KetThucSua(h, huy: false);
                else
                    KiemDongTiep(g, h);
            };
            g.SelectionChanged += (s, e) =>
            {
                CapNhatNutBoKL();
                if (!_diToiDong && g.SelectedItem is HangKL h)
                {
                    if (h.Dong != null) Chon(h.Dong.Ids);
                    else if (h.LuotQuet > 0) Chon(h.DongTrongNhom.SelectMany(d => d.Ids).Distinct().ToList());
                    else Chon(h.Muc.IdTuyen.Concat(h.Muc.Dong.SelectMany(d => d.Ids)).Distinct().ToList());
                }
            };
            return g;
        }

        void Cot(DataGrid g, string tieuDe, string thuocTinh, double rong, string cotExcel, bool xuongDong = false, string goiY = null, Action<HangKL, string> luu = null, Func<HangKL, string> docKhiSua = null, string truongNhap = null)
        {
            DataGridTextColumn c = luu == null ? new DataGridTextColumn() : new CotNhapKL(g, _m, tieuDe, thuocTinh, docKhiSua, luu,
                hang => KiemDongTiep(g, hang));
            c.Header = new TextBlock { Text = tieuDe, ToolTip = goiY };
            c.Binding = luu == null ? new Binding(thuocTinh) { Mode = BindingMode.OneWay } : new Binding(truongNhap) { Mode = BindingMode.TwoWay };
            c.Width = rong;
            c.IsReadOnly = luu == null;
            c.Visibility = XuatExcelKL.DocCotAn(_tuyChon.CotExcelAn).Contains(cotExcel) ? Visibility.Collapsed : Visibility.Visible;
            _cotBang.Add(cotExcel, c);
            if (luu != null && cotExcel != "S")
            {
                var kieuO = new Style(typeof(DataGridCell), g.CellStyle);
                var suaTay = new DataTrigger
                {
                    Binding = new Binding(nameof(HangKL.DauCotSua))
                        {
                            Converter = CotDaSuaKL.Mot,
                            ConverterParameter = HangKL.BitCot(cotExcel[0])
                        },
                    Value = true
                };
                suaTay.Setters.Add(new Setter(Control.BackgroundProperty, BangMau.Co(BangMau.Mau(0xD6B7F4))));
                suaTay.Setters.Add(new Setter(Control.ForegroundProperty, BangMau.Co(BangMau.Mau(0x27213A))));
                suaTay.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
                suaTay.Setters.Add(new Setter(ToolTipService.ToolTipProperty, "Đã sửa tay"));
                kieuO.Triggers.Add(suaTay);
                c.CellStyle = kieuO;
            }
            if (xuongDong)
            {
                var k = new Style(typeof(TextBlock));
                k.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
                k.Setters.Add(new Setter(ToolTipService.ToolTipProperty, new Binding(nameof(TextBlock.Text)) { RelativeSource = RelativeSource.Self }));
                k.Setters.Add(new Setter(VerticalAlignmentProperty, VerticalAlignment.Center));
                c.ElementStyle = k;
            }
            else
            {
                var k = new Style(typeof(TextBlock));
                k.Setters.Add(new Setter(VerticalAlignmentProperty, VerticalAlignment.Center));
                k.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Center));
                c.ElementStyle = k;
            }
            if (thuocTinh == nameof(HangKL.TenRevit)) c.ElementStyle = KieuChuTenRevit(c.ElementStyle);
            g.Columns.Add(c);
        }

        static HangKL DongChiTietTiep(DataGrid bang, HangKL hang)
        {
            int viTri = bang.Items.IndexOf(hang);
            if (viTri < 0) return null;
            for (int i = viTri + 1; i < bang.Items.Count; i++)
                if (bang.Items[i] is HangKL tiep && !tiep.LaTieuDe) return tiep;
            return null;
        }

        HangKL MoTuyenKiemTiep(DataGrid bang)
        {
            if (_tuyenDangMo == null || bang != _luoi || DangHienDongDaBo) return null;

            var mucHienTai = MucDaiDien(_tuyenDangMo.Muc);

            var mucCoDong = new HashSet<MucKL>(_hang.Where(h => !h.LaTieuDe && HienTrongDanhSach(h.Dong))
                .Select(h => MucDaiDien(h.Muc)));
            var tuyenTiep = TuyenCoKL().SkipWhile(t => t.Muc != mucHienTai).Skip(1)
                .FirstOrDefault(t => mucCoDong.Contains(t.Muc));
            if (tuyenTiep == null) return null;

            BoDauTraKL();
            _tuyenDangMo = tuyenTiep;
            if (!TuyenHien().Contains(tuyenTiep)) _tuKhoa.Clear();
            LamTuoi();
            CapNhatTieuDeBang();
            DungCay();
            return bang.Items.OfType<HangKL>().FirstOrDefault(h => !h.LaTieuDe);
        }

        void KiemDongTiep(DataGrid bang, HangKL hang)
        {
            var dangDiToiDong = _diToiDong;
            _diToiDong = true;
            HangKL tiep;
            try
            {
                var cot = bang.CurrentColumn;
                tiep = DongChiTietTiep(bang, hang) ?? MoTuyenKiemTiep(bang);
                if (tiep == null) return;

                bang.SelectedItem = tiep;
                if (cot != null && cot.Visibility == Visibility.Visible)
                    bang.CurrentCell = new DataGridCellInfo(tiep, cot);
                bang.ScrollIntoView(tiep);
                if (bang.IsKeyboardFocusWithin) bang.Focus();
            }
            finally { _diToiDong = dangDiToiDong; }

            Chon(tiep.Dong.Ids);
        }

        sealed class NhapUnicodeKL : Forms.TextBox
        {
            internal Action<bool> KetThuc { get; set; }
            int? _dauKeo;

            protected override bool ProcessCmdKey(ref Forms.Message msg, Forms.Keys keyData)
            {
                return XuLyPhimKetThuc(keyData) || base.ProcessCmdKey(ref msg, keyData);
            }

            protected override bool ProcessDialogKey(Forms.Keys keyData)
                => XuLyPhimKetThuc(keyData) || base.ProcessDialogKey(keyData);

            bool XuLyPhimKetThuc(Forms.Keys keyData)
            {
                var phim = keyData & Forms.Keys.KeyCode;
                if (KetThuc == null || (phim != Forms.Keys.Enter && phim != Forms.Keys.Escape)) return false;
                KetThuc(phim == Forms.Keys.Escape);
                return true;
            }

            internal int MocChu(Drawing.Point diem)
            {
                if (TextLength == 0 || diem.X <= 0) return 0;
                if (diem.X >= ClientSize.Width) return TextLength;
                // Đây là ô một dòng. Kéo lệch lên hoặc xuống vẫn chọn theo vị trí X.
                diem.Y = Math.Max(0, ClientSize.Height / 2);
                int i = GetCharIndexFromPosition(diem);
                int trai = GetPositionFromCharIndex(i).X;
                int phai = i + 1 < TextLength ? GetPositionFromCharIndex(i + 1).X :
                    trai + Forms.TextRenderer.MeasureText(Text.Substring(i, 1), Font, Drawing.Size.Empty,
                        Forms.TextFormatFlags.NoPadding | Forms.TextFormatFlags.SingleLine).Width;
                return diem.X - trai >= (phai - trai) / 2.0 ? Math.Min(i + 1, TextLength) : i;
            }

            protected override void WndProc(ref Forms.Message msg)
            {
                const int PhimXuong = 0x0100, NhayFocus = 0x0021, Bam = 0x0201, Keo = 0x0200, Tha = 0x0202, DoiBatChu = 0x0215;
                if (msg.Msg == PhimXuong && XuLyPhimKetThuc((Forms.Keys)msg.WParam.ToInt32()))
                {
                    msg.Result = IntPtr.Zero;
                    return;
                }
                if (KetThuc != null)
                {
                    if (msg.Msg == NhayFocus)
                    {
                        // HWND con xử lý con trỏ và bôi chữ mà không kích hoạt lại hàng WPF.
                        msg.Result = (IntPtr)3; // MA_NOACTIVATE
                        return;
                    }
                    if (msg.Msg == Bam)
                    {
                        _dauKeo = MocChu(DiemChuot(msg.LParam));
                        Capture = true;
                    }
                    if (_dauKeo.HasValue && (msg.Msg == Bam || msg.Msg == Keo || msg.Msg == Tha))
                    {
                        int dau = _dauKeo.Value;
                        int cuoi = MocChu(DiemChuot(msg.LParam));
                        Select(Math.Min(dau, cuoi), Math.Abs(cuoi - dau));
                        if (msg.Msg == Tha)
                        {
                            _dauKeo = null;
                            Capture = false;
                        }
                        msg.Result = IntPtr.Zero;
                        return;
                    }
                    if (msg.Msg == DoiBatChu && _dauKeo.HasValue)
                    {
                        _dauKeo = null;
                        msg.Result = IntPtr.Zero;
                        return;
                    }
                }
                base.WndProc(ref msg);
            }

            static Drawing.Point DiemChuot(IntPtr lParam)
            {
                int lp = unchecked((int)lParam.ToInt64());
                return new Drawing.Point(unchecked((short)(lp & 0xFFFF)), unchecked((short)(lp >> 16)));
            }
        }

        // Ô Win32 Unicode nhận tổ hợp dấu UniKey trực tiếp khi bảng modeless chạy trong Revit.
        sealed class OUnicode : WindowsFormsHost
        {
            internal readonly NhapUnicodeKL Native;

            internal OUnicode(Brush nen, Brush chu, double co)
            {
                VerticalAlignment = VerticalAlignment.Center;
                Native = new NhapUnicodeKL
                {
                    BorderStyle = Forms.BorderStyle.None,
                    BackColor = Mau(nen, Drawing.SystemColors.Window),
                    ForeColor = Mau(chu, Drawing.SystemColors.WindowText),
                    Font = new Drawing.Font(GiaoDien.ChuThuong.Source, (float)(co * 0.75)),
                    Margin = new Forms.Padding(0)
                };
                Child = Native;
            }

            static Drawing.Color Mau(Brush b, Drawing.Color macDinh)
                => b is SolidColorBrush sb ? Drawing.Color.FromArgb(sb.Color.R, sb.Color.G, sb.Color.B) : macDinh;
        }

        sealed class CotNhapKL : DataGridTextColumn
        {
            readonly DataGrid _luoi;
            readonly BangMau _mau;
            readonly Action<HangKL, string> _luu;
            readonly Action<HangKL> _sangDongTiep;

            readonly string _tieuDe;
            readonly Binding _hien;
            internal string CotXuat => _hien.Path.Path;
            readonly Func<HangKL, string> _doc;
            FrameworkElement _editor;
            readonly bool _nhapUnicode;
            readonly bool _laGhiChu;
            bool _dangXuLy;
            internal bool DangSua => _editor != null;

            internal void KetThucSua(HangKL hang, bool huy)
            {
                if (_dangXuLy) return;
                _dangXuLy = true;
                _luoi.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    try { ChotO(hang, huy); }
                    finally { _dangXuLy = false; }
                }));
            }

            void ChotO(HangKL hang, bool huy)
            {
                if (!Equals(_luoi.CurrentCell.Item, hang) || _luoi.CurrentCell.Column != this || !DangSua) return;
                bool dangNhap = _luoi.IsKeyboardFocusWithin || (_editor is OUnicode noi && noi.Native.Focused);
                if (huy)
                {
                    if (_luoi.CancelEdit(DataGridEditingUnit.Cell) && dangNhap) _luoi.Focus();
                    return;
                }

                if (!_luoi.CommitEdit(DataGridEditingUnit.Cell, true)) return;
                if (!_luoi.CommitEdit(DataGridEditingUnit.Row, true)) return;
                if (dangNhap) _luoi.Focus();
                _sangDongTiep(hang);
            }

            internal CotNhapKL(DataGrid luoi, BangMau mau, string tieuDe, string thuocTinh, Func<HangKL, string> doc, Action<HangKL, string> luu, Action<HangKL> sangDongTiep)
            {
                _luoi = luoi;
                _mau = mau;
                _tieuDe = tieuDe;
                _laGhiChu = thuocTinh == nameof(HangKL.GhiChu);
                _nhapUnicode = _laGhiChu || thuocTinh == nameof(HangKL.KieuMoiGhep) || thuocTinh == nameof(HangKL.Ma);
                _hien = new Binding(thuocTinh) { Mode = BindingMode.OneWay };
                _doc = doc;
                _luu = luu;
                _sangDongTiep = sangDongTiep;
            }

            protected override FrameworkElement GenerateElement(DataGridCell cell, object item)
            {
                var text = new TextBlock { Style = ElementStyle };
                if (_laGhiChu)
                {
                    var suaTay = new System.Windows.Documents.Run
                    {
                        Background = BangMau.Co(BangMau.Mau(0xD6B7F4)),
                        Foreground = BangMau.Co(BangMau.Mau(0x27213A)),
                        FontWeight = FontWeights.SemiBold
                    };
                    suaTay.SetBinding(System.Windows.Documents.Run.TextProperty, new Binding(nameof(HangKL.GhiChuTay)) { Mode = BindingMode.OneWay });
                    var tuDong = new System.Windows.Documents.Run();
                    tuDong.SetBinding(System.Windows.Documents.Run.TextProperty, new Binding(nameof(HangKL.GhiChuConLai)) { Mode = BindingMode.OneWay });
                    text.Inlines.Add(suaTay);
                    text.Inlines.Add(tuDong);
                    text.SetBinding(ToolTipService.ToolTipProperty, new Binding(nameof(HangKL.GhiChu)));
                }
                else text.SetBinding(TextBlock.TextProperty, _hien);
                return text;
            }

            protected override FrameworkElement GenerateEditingElement(DataGridCell cell, object item)
            {
                var h = (HangKL)item;
                if (_nhapUnicode)
                {
                    var noi = new OUnicode(_mau.OMoNhap, _mau.Chu, cell.FontSize)
                    {
                        Tag = h, Margin = new Thickness(4, 0, 4, 0)
                    };
                    noi.Native.AccessibleName = _tieuDe;
                    noi.Native.HideSelection = false;
                    noi.Native.Text = _doc(h) ?? "";
                    noi.Native.KetThuc = huy => KetThucSua(h, huy);
                    _editor = noi;
                    noi.Unloaded += (s, e) =>
                    {
                        if (ReferenceEquals(_editor, noi)) _editor = null;
                        noi.Dispose();
                    };
                    return noi;
                }
                var editor = new TextBox
                {
                    Tag = h,
                    Text = _doc(h) ?? "",
                    FontFamily = cell.FontFamily,
                    FontSize = cell.FontSize,
                    Foreground = _mau.Chu,
                    Background = _mau.OMoNhap,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(2, 0, 2, 0),
                    Margin = new Thickness(4, 0, 4, 0),
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                System.Windows.Automation.AutomationProperties.SetName(editor, _tieuDe);
                _editor = editor;
                editor.Unloaded += (s, e) =>
                {
                    if (ReferenceEquals(_editor, editor)) _editor = null;
                };
                editor.PreviewKeyDown += (s, e) =>
                {
                    if (e.Key != Key.Escape) return;
                    e.Handled = true;
                    KetThucSua(h, huy: true);
                };
                return editor;
            }

            protected override object PrepareCellForEdit(FrameworkElement editingElement, RoutedEventArgs editingEventArgs)
            {
                if (editingElement is OUnicode noi) return ChuanBiNhapUnicode(noi, editingEventArgs);
                var editor = (TextBox)editingElement;
                var truoc = editor.Text;
                if (editingEventArgs is TextCompositionEventArgs nhap && !string.IsNullOrEmpty(nhap.Text))
                    editor.Text = nhap.Text;
                Point? diemBam = editingEventArgs is MouseButtonEventArgs chuot ? (Point?)chuot.GetPosition(_luoi) : null;
                editor.CaretIndex = diemBam.HasValue ? 0 : editor.Text.Length;
                var khiMo = editor.Text;
                bool daBamTrongO = false;
                MouseButtonEventHandler ghiNhanBam = (s, e) => daBamTrongO = true;
                editor.PreviewMouseLeftButtonDown += ghiNhanBam;
                editor.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    if (!ReferenceEquals(_editor, editor) || !editor.IsLoaded) return;
                    editor.PreviewMouseLeftButtonDown -= ghiNhanBam;
                    editor.Focus();
                    if (editor.Text != khiMo || daBamTrongO) return;
                    int viTri = diemBam.HasValue
                        ? editor.GetCharacterIndexFromPoint(_luoi.TranslatePoint(diemBam.Value, editor), true)
                        : khiMo.Length;
                    editor.Select(viTri < 0 ? khiMo.Length : viTri, 0);
                }));
                return truoc;
            }


            object ChuanBiNhapUnicode(OUnicode noi, RoutedEventArgs suKien)
            {
                var o = noi.Native;
                var cu = o.Text;
                if (suKien is TextCompositionEventArgs nhap && !string.IsNullOrEmpty(nhap.Text)) o.Text = nhap.Text;
                Point? diem = suKien is MouseButtonEventArgs bam && PresentationSource.FromVisual(_luoi) != null
                    ? (Point?)_luoi.PointToScreen(bam.GetPosition(_luoi)) : null;
                var chuKhiMo = o.Text;
                int viTriKhiMo = diem.HasValue ? 0 : o.TextLength;
                o.Select(viTriKhiMo, 0);
                noi.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    if (!noi.IsLoaded || !ReferenceEquals(_editor, noi)) return;
                    o.Focus();
                    if (!diem.HasValue || o.Text != chuKhiMo ||
                        o.SelectionStart != viTriKhiMo || o.SelectionLength != 0) return;
                    var p = diem.Value;
                    int i = o.MocChu(o.PointToClient(new Drawing.Point((int)Math.Round(p.X), (int)Math.Round(p.Y))));
                    o.Select(i, 0);
                }));
                return cu;
            }

            protected override bool CommitCellEdit(FrameworkElement editingElement)
            {
                string chu = editingElement is OUnicode noi ? noi.Native.Text : ((TextBox)editingElement).Text;
                _luu((HangKL)editingElement.Tag, chu);
                return true;
            }
        }

        sealed class CotDaSuaKL : IValueConverter
        {
            internal static readonly CotDaSuaKL Mot = new CotDaSuaKL();
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
                => value is int dau && parameter is int cot && (dau & cot) != 0;
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
                => Binding.DoNothing;
        }

        void CapNhatDauSua(HangKL hang)
        {
            var khoa = hang.KhoaBoKL;
            int dau = 0;
            if (_maTayKL.ContainsKey(khoa)) dau |= HangKL.BitCot('B');
            if (_moiGhepTayKL.ContainsKey(khoa)) dau |= HangKL.BitCot('Q');
            if (_ghiChuTayKL.ContainsKey(khoa)) dau |= HangKL.BitCot('S');
            if (_soTayKL.TryGetValue(khoa, out var so))
                foreach (int i in so.Keys) dau |= HangKL.BitCot((char)('D' + i));
            hang.DatDauSua(dau);
        }

        static double?[] DocChinSo(DongKL d) => new[] { d.D, d.E, d.F, d.G, d.H, d.I, d.J, d.K, d.L };

        static void DatSo(DongKL d, int viTri, double? giaTri)
        {
            switch (viTri)
            {
                case 0: d.D = giaTri; break;
                case 1: d.E = giaTri; break;
                case 2: d.F = giaTri; break;
                case 3: d.G = giaTri; break;
                case 4: d.H = giaTri; break;
                case 5: d.I = giaTri; break;
                case 6: d.J = giaTri; break;
                case 7: d.K = giaTri; break;
                case 8: d.L = giaTri; break;
            }
        }

        void LuuSoDong(HangKL hang, int viTri, string noiDung)
        {
            string chu = noiDung.Trim();
            double? so = null;
            if (chu.Length > 0)
            {
                if (!double.TryParse(chu.Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out double giaTri) || double.IsNaN(giaTri) || double.IsInfinity(giaTri)
                    || (viTri != 8 && giaTri < 0))
                {
                    _oTrangThai.Text = "Giá trị \"" + chu + "\" không hợp lệ cho cột này.";
                    return;
                }
                so = giaTri;
            }

            var dong = hang.Dong;
            if (DocChinSo(dong)[viTri] == so) return;
            var goc = SoNguonTheoDong.GetValue(dong, DocChinSo);
            if (!_soTayKL.TryGetValue(hang.KhoaBoKL, out var soTay))
                _soTayKL.Add(hang.KhoaBoKL, soTay = new Dictionary<int, double?>());
            if (goc[viTri] == so) soTay.Remove(viTri);
            else soTay[viTri] = so;
            if (soTay.Count == 0) _soTayKL.Remove(hang.KhoaBoKL);

            double dienTichCu = dong.DienTichM2 ?? 0;
            DatSo(dong, viTri, so);
            CapNhatDauSua(hang);
            hang.BaoDoiSo(((char)('D' + viTri)).ToString());
            hang.KieuMoiGhepTuDong = _bangMoiGhepOngGio.TinhTheoKieu(dong,hang.TenNguonRevit);
            hang.Bao(nameof(HangKL.KieuMoiGhep));
            if (!DaLoaiKhoiKL(dong)) _tongDienTich += (dong.DienTichM2 ?? 0) - dienTichCu;
            CapNhatTieuDeBang();
            CapNhatDem();
            _oTrangThai.Text = "";
        }

        void LuuMaDong(HangKL hang, string noiDung)
        {
            var dong = hang.Dong;
            string maGoc = MaGocDongKL(dong);
            string ma = noiDung.Trim().ToUpperInvariant();
            if (ma.Length > 0 && ma != maGoc && MoTaKL.MoTa(new DongKL { Ma = ma }) == "Dữ liệu không đúng")
            {
                _oTrangThai.Text = "Mã " + ma + " chưa có quy tắc diễn giải. Dùng mã trong mẫu KL hoặc để trống để trả về mã tự nhận.";
                return;
            }

            if (ma.Length == 0 || ma == maGoc)
            {
                _maTayKL.Remove(hang.KhoaBoKL);
                ma = maGoc;
            }
            else
            {
                GiuMaGocKhiNap(dong, maGoc);
                _maTayKL[hang.KhoaBoKL] = ma;
            }
            CapNhatDauSua(hang);
            if (hang.Ma == ma) return;

            double truoc = dong.DienTichM2 ?? 0;
            hang.Ma = ma;
            hang.KieuMoiGhepTuDong = _bangMoiGhepOngGio.TinhTheoKieu(dong,hang.TenNguonRevit);
            hang.Bao(nameof(HangKL.KieuMoiGhep));
            if (!DaLoaiKhoiKL(dong)) _tongDienTich += (dong.DienTichM2 ?? 0) - truoc;
            CapNhatTieuDeBang();
            CapNhatDem();
            _oTrangThai.Text = "";
        }

        void LuuKieuMoiGhepDong(HangKL hang, string noiDung)
        {
            string kieu = noiDung.Trim();
            if (kieu.Length == 0 || string.Equals(kieu, hang.KieuMoiGhepTuDong, StringComparison.Ordinal))
                _moiGhepTayKL.Remove(hang.KhoaBoKL);
            else _moiGhepTayKL[hang.KhoaBoKL] = kieu;
            _moiGhepTayKL.TryGetValue(hang.KhoaBoKL, out var sua);
            hang.KieuMoiGhepSuaTay = sua;
            CapNhatDauSua(hang);
            hang.Bao(nameof(HangKL.KieuMoiGhep));
        }

        void LuuGhiChuDong(HangKL hang, string noiDung)
        {
            string ghi = noiDung.Trim();
            if (ghi.Length == 0) _ghiChuTayKL.Remove(hang.KhoaBoKL);
            else _ghiChuTayKL[hang.KhoaBoKL] = ghi;
            hang.GhiChuTay = ghi;
            CapNhatDauSua(hang);
            hang.BaoGhiChu();
        }

        ToggleButton Chip(string chu, int loc)
        {
            var t = NutLoaiBangKL(this, chu, loc == 0);
            t.Click += (o, e) =>
            {
                _loc = loc;
                HienBangVatTu(false);
                DatChip();
                LamTuoi();
                CapNhatTieuDeBang();
            };
            return t;
        }

        /// <summary>Handler giao diện chạy trên luồng chính Revit: lỗi ghi nhật ký + thanh trạng thái, không lọt ra Revit.</summary>
        void AnToan(string viec, Action lam)
        {
            try { lam(); }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                NhatKy.Loi("Bốc KL: " + viec, ex);
                _oTrangThai.Text = "Lỗi khi " + viec + ": " + ex.Message;
            }
        }

        void DatChip()
        {
            _locTatCa.IsChecked = _loc == 0;
            _locKiem.IsChecked = _loc == 1;
            _locDat.IsChecked = _loc == 2;
            if (_loc == 2) NapBangDatHang();
            HienBangVatTu(_loc == 0 && _dangXemVatTu);
            CapNhatNutBoKL();
        }

        MenuItem MucThuTu(string nhan, bool lonTruoc)
        {
            var muc = new MenuItem { Header = nhan, IsCheckable = true, IsChecked = _tc.NhanhLonTruoc == lonTruoc };
            muc.Click += (s, e) => AnToan("đổi thứ tự nhánh", () => DoiThuTu(lonTruoc));
            return muc;
        }

        /// <summary>Đổi thứ tự khối nhánh: chạy lại lõi xếp trên mạng đã đọc (không cần Revit), nhớ lựa chọn.</summary>
        void DoiThuTu(bool lonTruoc)
        {
            if (_dangDoiPhamVi || _dangXuat || _tc.NhanhLonTruoc == lonTruoc) return;
            _dangDoiPhamVi = true;
            bool xong = false;
            try
            {
                HienDangDoc(15, "Đang xếp lại thứ tự nhánh…", veNgay: true);
                _tc.NhanhLonTruoc = lonTruoc;
                _tuyChon.NhanhLonTruoc = lonTruoc;
                LuuTuyChon();
                var ten = _kq.Muc.ToDictionary(x => x.Khoa ?? "", x => x.Ten);
                bool matBang = _viewId != null && _doc.GetElement(_viewId) is Autodesk.Revit.DB.ViewPlan;
                var kq = BocKLOngGio.TinhKiemNguon(_nut, _tc, _quetVung || matBang);
                foreach (var x in kq.Muc) if (x.Khoa != null && ten.TryGetValue(x.Khoa, out var t)) x.Ten = t;
                HienDangDoc(92, "Đang cập nhật thứ tự nhánh…");
                Nap(_doc, kq, _nut, _tc, _phamVi, _viewId, _chon, _quetVung, _viewTuyenId);
                _oTrangThai.Text = lonTruoc ? "Đã xếp nhánh lớn trước." : "Đã xếp theo thứ tự dọc trục.";
                xong = true;
            }
            finally { DongDangDoc(xong); }
        }

        internal TuyChonCotHeKL TuyChonCotHe(string he)
        {
            var cot = _tuyChon.CotTheoHe.FirstOrDefault(t => t.He == he);
            if (cot != null) return cot;
            cot = new TuyChonCotHeKL { He = he };
            _tuyChon.CotTheoHe.Add(cot);
            return cot;
        }

        internal void LuuTuyChon()
        {
            try { CaiDat.Luu(BocKLOngGio.KhoaTuyChon, _tuyChon, _doc, false); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) { NhatKy.Loi("Bốc KL: lưu tuỳ chọn", ex); }
        }

        /// <summary>
        /// Phần chọn Revit do CỬA SỔ này đặt (bấm dòng / khối / mục) — lệnh chạy lại mà phần chọn vẫn y nguyên tập này thì coi như KHÔNG chọn
        /// (bốc lại cả view như lần trước), không thu hẹp lặng lẽ về một mạng (soát 23/11).
        /// </summary>
        static HashSet<long> ChonBoiCuaSo;
        static RvDoc _docChonBoiCuaSo;

        internal static bool LaPhanChonDanhSach(RvDoc doc, IEnumerable<long> ids)
        {
            if (_docChonBoiCuaSo?.IsValidObject != true)
            {
                _docChonBoiCuaSo = null;
                ChonBoiCuaSo = null;
                return false;
            }

            return ChonBoiCuaSo != null && Compat.CungTaiLieu(doc, _docChonBoiCuaSo) && ChonBoiCuaSo.SetEquals(ids);
        }


        void Chon(List<long> ids)
        {
            if (ids == null || ids.Count == 0) return;
            ChonBoiCuaSo = new HashSet<long>(ids);
            _docChonBoiCuaSo = _doc;
            _chonXem3D=ids;
            if(_dangXem3D){DoiXem3D(false,true);return;}
            ChonPhanTu.Yeu(_doc, ids, bao => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ReferenceEquals(_chonXem3D, ids)) BaoDinhViDong(bao);
            })), VungChe());
        }

        void BaoDinhViDong(string bao)
            => _oTrangThai.Text = bao.Contains("phần tử, zoom tới ") ? "" : bao;

        void Xem3DHeHien(bool ve)
        {
            if(_heHien==MenuHeBocKL.OngGio)DoiXem3D(ve);
            else _ongMang?.DoiXem3D(ve);
        }

        void DoiXem3D(bool ve,bool theoDong=false)
        {
            if(_dangDoiPhamVi||_dangXuat)return;
            if (!ve && _loc == 2 && !DangHienDongDaBo)
                _chonXem3D = (_luoiDat.SelectedItem as DongDatHangGio)?.Ids;
            var ids=_chonXem3D;
            if(!ve&&(ids==null||ids.Count==0)){_oTrangThai.Text="Chọn một dòng KL rồi bấm Xem 3D.";return;}
            var che=VungChe();
            _oTrangThai.Text=ve?"Đang về view trước…":"Đang mở 3D…";
            if(!XemKLBaChieu.Yeu(app =>
            {
                if (_mo != this || !IsVisible || _heHien != MenuHeBocKL.OngGio ||
                    (!ve && !ReferenceEquals(_chonXem3D, ids))) return;
                try
                {
                    var ui=app.ActiveUIDocument;
                    if(ve){_oTrangThai.Text=XemKLBaChieu.VeViewTruoc(ui,_doc);_dangXem3D=false;}
                    else if(theoDong&&!XemKLBaChieu.DangXem(ui))
                    {
                        _dangXem3D=false;
                        BaoDinhViDong(ChonPhanTu.ChonVaZoom(ui,_doc,ids,che));
                    }
                    else
                    {
                        _oTrangThai.Text=XemKLBaChieu.Hien(ui,_doc,ids,che);
                        _dangXem3D=true;
                    }
                }
                catch(Exception ex){_oTrangThai.Text=ex.Message;}
            }))_oTrangThai.Text="Revit đang xử lý yêu cầu.";
        }

        // ---------------- làm mới ----------------

        internal Button NutCapNhatKL(Action<Button> capNhat)
        {
            var nut = GiaoDien.Nut(this, "Cập nhật KL", GiaoDien.KhLamMoi, "NutPhu");
            nut.Margin = new Thickness(12, 0, 0, 0);
            nut.ToolTip = "Đọc lại mô hình của hệ hiện tại theo phạm vi đã bốc và giữ các dòng đã bỏ.";
            nut.Click += (s, e) => AnToan("cập nhật khối lượng", () => capNhat(nut));
            return nut;
        }

        bool CoPhamViOngGio => _viewId != null || _quetVung || _chon?.Count > 0;

        void CapNhatNutBangKL()
        {
            bool ranh = !_dangDoiPhamVi && !_dangXuat && !_bangTheoHe.Values.Any(bang => bang.DangBan);
            _oLMin.IsEnabled = ranh;
            _gopDatHang.IsEnabled = ranh;
            _nutCapNhatKL.IsEnabled = ranh && CoPhamViOngGio;
            _nutBoTatCa.IsEnabled = ranh &&
                (CoPhamViOngGio || _coKetQua || _bangTheoHe.Values.Any(bang => bang.CoKetQua));
        }

        void TheoDoiThayDoiVung()
        {
            if (_ungDungTheoDoi != null) return;
            _ungDungTheoDoi = _doc.Application;
            _ungDungTheoDoi.DocumentChanged += KhiMoHinhDoi;
        }

        void KhiMoHinhDoi(object sender, DocumentChangedEventArgs e)
        {
            if (!Compat.CungTaiLieu(e.GetDocument(), _doc) || _khungDaDocLai == null) return;
            foreach (var id in e.GetDeletedElementIds())
            {
                // Phần tử đã xóa không còn đọc được category. Nếu nằm ngoài danh sách đã bốc,
                // đó có thể là tầng hoặc phần tử ảnh hưởng phạm vi của cả view.
                if (!_phanTuDaDocLai.Contains(Compat.Id(id)))
                {
                    BoDanhSachDaDocLai();
                    return;
                }
                _phanTuVungCanDoc.Add(id);
            }
            foreach (var id in e.GetAddedElementIds().Concat(e.GetModifiedElementIds()))
            {
                var element = _doc.GetElement(id);
                if (element is Autodesk.Revit.DB.View v && !v.IsTemplate &&
                    !_khungDaDocLai.Any(k => k.ViewId.Equals(id))) continue;
                if (element?.Category != null &&
                    BocKLOngGio.LoaiMang.Any(c => (long)c == Compat.Id(element.Category.Id)) &&
                    !(element is Autodesk.Revit.DB.ElementType))
                {
                    _phanTuVungCanDoc.Add(id);
                    continue;
                }
                // Mạng MEP, tag và bảo ôn thường đổi cùng ống. Chúng không thuộc tập
                // phần tử của vùng. Hình học và thông số của mạng vẫn được đọc lại.
                if (element is Autodesk.Revit.DB.MEPSystem || element is Autodesk.Revit.DB.IndependentTag ||
                    element is Autodesk.Revit.DB.InsulationLiningBase ||
                    element?.GetType() == typeof(Autodesk.Revit.DB.Element)) continue;
                // Thiết lập hiển thị hoặc kiểu phần tử có thể ảnh hưởng cả vùng.
                BoDanhSachDaDocLai();
                return;
            }
        }

        void BoDanhSachDaDocLai()
        {
            _khungDaDocLai = null;
            _phanTuDaDocLai = null;
            _phanTuVungCanDoc.Clear();
        }

        List<Autodesk.Revit.DB.Element> DocVungHienTai(Dictionary<long, int> thuTuMoi = null)
        {
            TheoDoiThayDoiVung();
            bool onDinh = KhungQuetKL.KhongCoCheDoXemTam(_doc, _khungQuet);
            List<Autodesk.Revit.DB.Element> phanTu;
            if (onDinh && ReferenceEquals(_khungDaDocLai, _khungQuet))
            {
                var cu = _phanTuDaDocLai.Select(Compat.Id).Where(id => !_phanTuVungCanDoc.Contains(id))
                    .Select(_doc.GetElement).Where(element => element != null);
                var canDoc = _phanTuVungCanDoc.Where(id => _doc.GetElement(id) != null).ToList();
                var moi = KhungQuetKL.Doc(_doc, _khungQuet, BocKLOngGio.LoaiMang, chiDoc: canDoc, thuTuCu: _thuTuVung, thuTuMoi: thuTuMoi);
                phanTu = cu.Concat(moi).OrderBy(element => Compat.Id(element.Id)).ToList();
            }
            else
            {
                phanTu = KhungQuetKL.Doc(_doc, _khungQuet, BocKLOngGio.LoaiMang,
                    thuTuCu: _thuTuVung, thuTuMoi: thuTuMoi);
            }
            BoDanhSachDaDocLai();
            if (onDinh)
            {
                _khungDaDocLai = _khungQuet;
                _phanTuDaDocLai = phanTu.Select(element => Compat.Id(element.Id)).ToList();
            }
            return phanTu;
        }
        void CapNhatKL(Button nutCapNhat)
        {
            if (_dangDoiPhamVi || _dangXuat || !CoPhamViOngGio) return;
            _dangDoiPhamVi = true;
            NutSangKL.Dat(nutCapNhat, true);
            HienDangDoc(5, "Đang cập nhật khối lượng từ mô hình…");
            if (ViecRevitKL.Yeu(app =>
            {
                bool xong = false;
                try
                {
                    if (_mo != this || !Compat.CungTaiLieu(app.ActiveUIDocument?.Document, _doc))
                    {
                        _oTrangThai.Text = "Chuyển sang đúng mô hình của bảng KL.";
                        return;
                    }
                    var view = _viewId == null ? null : _doc.GetElement(_viewId) as Autodesk.Revit.DB.View;
                    if (_viewId != null && !Compat.DocDuocTrongView(_doc, view))
                    {
                        _oTrangThai.Text = "View đã bốc không còn. Chọn lại phạm vi để cập nhật.";
                        return;
                    }

                    var dangChon = app.ActiveUIDocument.Selection.GetElementIds();
                    long? idCanHien = _loc == 0 && !_dangXemVatTu && !DangHienDongDaBo && dangChon.Count == 1
                        ? Compat.Id(dangChon.First()) : (long?)null;
                    CapNhatTienTrinh(15, "Đang đọc phạm vi bốc…");
                    var thuTuMoi = _quetVung ? new Dictionary<long, int>() : null;
                    var chon = _quetVung ? DocVungHienTai(thuTuMoi) :
                        _chon.Select(id => _doc.GetElement(Compat.Id(id))).Where(e => e != null).ToList();
                    CapNhatTienTrinh(45, "Đang đọc mạng ống…");
                    var nut = view != null ? BocKLOngGio.DocCaView(_doc, view) : _quetVung
                        ? BocKLOngGio.DocVungChon(_doc, chon) : DocMangKL.Doc(_doc, chon, null);
                    CapNhatTienTrinh(70, "Đang tính khối lượng…");
                    var tc = BocKLOngGio.TuyChon(_doc, out _);
                    var kq = BocKLOngGio.TinhKiemNguon(nut, tc, _quetVung || view is Autodesk.Revit.DB.ViewPlan);
                    var ten = _kq.Muc.Where(m => m.Khoa != null).GroupBy(m => m.Khoa)
                        .ToDictionary(g => g.Key, g => g.First().Ten);
                    foreach (var muc in kq.Muc)
                        if (muc.Khoa != null && ten.TryGetValue(muc.Khoa, out var tenCu)) muc.Ten = tenCu;
                    if (_loc != 2) _luoiDat.ItemsSource = null;
                    if (_quetVung)
                    {
                        GiuDongDaBoKhiThay(chon);
                        foreach (var cap in thuTuMoi) _thuTuVung[cap.Key] = cap.Value;
                    }
                    var viewVung = _quetVung && _khungQuet.Count > 0
                        ? _doc.GetElement(_khungQuet[0].ViewId) as Autodesk.Revit.DB.View : null;
                    var phamVi = _quetVung ? BocKLOngGio.NhanVungQuet(viewVung, _khungQuet.Count, chon.Count) : _phamVi;
                    var ids = _quetVung ? chon.Select(e => Compat.Id(e.Id)).ToList() : _chon;
                    int them = _quetVung ? ids.Except(_chon).Count() : 0;
                    int bo = _quetVung ? _chon.Except(ids).Count() : 0;
                    CapNhatTienTrinh(90, "Đang cập nhật bảng…");
                    Nap(_doc, kq, nut, tc, phamVi, _viewId, ids, _quetVung, _viewTuyenId);
                    _oTrangThai.Text = them + bo > 0
                        ? $"Đã cập nhật vùng quét · Thêm {them:N0} · Ra khỏi vùng hoặc đã xóa {bo:N0}."
                        : "Đã cập nhật khối lượng từ mô hình.";
                    if (idCanHien.HasValue)
                    {
                        var con = _hang.Where(h => !h.LaTieuDe && !DaLoaiKhoiKL(h.Dong) &&
                                h.Dong.Ids.Contains(idCanHien.Value))
                            .OrderBy(h => h.Dong.Ids.Count).ToList();
                        if (con.Count > 0)
                        {
                            HienDongTuRevit(con);
                            _oTrangThai.Text = "Đã cập nhật · " + con[0].Muc.Ten + " · STT " + con[0].Stt +
                                " · " + con[0].MoTa;
                        }
                    }
                    xong = true;
                }
                catch (Exception ex)
                {
                    _oTrangThai.Text = "Không cập nhật được khối lượng. Xem nhật ký XMEP.";
                    NhatKy.Loi("cập nhật khối lượng ống gió", ex);
                }
                finally
                {
                    NutSangKL.Dat(nutCapNhat, false);
                    DongDangDoc(xong);
                }
            })) return;
            _oTrangThai.Text = "Revit đang xử lý yêu cầu. Bấm Cập nhật KL lại khi Revit rảnh.";
            NutSangKL.Dat(nutCapNhat, false);
            DongDangDoc();
        }

        void GiuDongDaBoKhiThay(List<Autodesk.Revit.DB.Element> phanTu)
        {
            var dauMoi = KhungQuetKL.DauVet(phanTu);
            if (_khoaBoKL.Count > 0 || _ghiChuTayKL.Count > 0 || _moiGhepTayKL.Count > 0 || _maTayKL.Count > 0 || _soTayKL.Count > 0 || _thuTuVung.Count > 0)
            {
                var thay = KhungQuetKL.TimPhanTuThay(_doc, _dauVungQuet, dauMoi);
                ThuTuVungQuetKL.ChuyenId(_thuTuVung, thay);
                if (thay.Count > 0)
                    foreach (string khoa in _khoaBoKL.Concat(_ghiChuTayKL.Keys).Concat(_moiGhepTayKL.Keys).Concat(_maTayKL.Keys).Concat(_soTayKL.Keys).Distinct().ToArray())
                    {
                        int tach = khoa.IndexOf('|');
                        if (tach < 0) continue;
                        string khoaMoi = KhungQuetKL.DoiId(khoa.Substring(0, tach), thay) + khoa.Substring(tach);
                        if (khoaMoi == khoa) continue;
                        if (_khoaBoKL.Remove(khoa)) _khoaBoKL.Add(khoaMoi);
                        if (_soTayKL.TryGetValue(khoa, out var so) && !_soTayKL.ContainsKey(khoaMoi))
                        {
                            _soTayKL.Add(khoaMoi, so);
                            _soTayKL.Remove(khoa);
                        }
                        if (_maTayKL.TryGetValue(khoa, out var ma) && !_maTayKL.ContainsKey(khoaMoi))
                        {
                            _maTayKL.Add(khoaMoi, ma);
                            _maTayKL.Remove(khoa);
                        }
                        if (_moiGhepTayKL.TryGetValue(khoa, out var kieu) && !_moiGhepTayKL.ContainsKey(khoaMoi))
                        {
                            _moiGhepTayKL.Add(khoaMoi, kieu);
                            _moiGhepTayKL.Remove(khoa);
                        }
                        if (_ghiChuTayKL.TryGetValue(khoa, out var ghiChu) && !_ghiChuTayKL.ContainsKey(khoaMoi))
                        {
                            _ghiChuTayKL.Add(khoaMoi, ghiChu);
                            _ghiChuTayKL.Remove(khoa);
                        }
                    }
            }
            _dauVungQuet = dauMoi;
        }

        void BoTatCa()
        {
            if (_dangDoiPhamVi || _dangXuat || _bangTheoHe.Values.Any(bang => bang.DangBan)) return;
            var hoi = new Autodesk.Revit.UI.TaskDialog("Bốc KL MEP")
            {
                TitleAutoPrefix = false,
                MainInstruction = "Xóa khối lượng đã bốc của cả bảy hệ?",
                MainContent = "Phạm vi đã quét, dòng đã loại, mã, số lượng và ghi chú nhập tay sẽ mất, không hoàn lại được. Mô hình Revit giữ nguyên.",
                CommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons.Yes | Autodesk.Revit.UI.TaskDialogCommonButtons.No,
                DefaultButton = Autodesk.Revit.UI.TaskDialogResult.No
            };
            if (hoi.Show() != Autodesk.Revit.UI.TaskDialogResult.Yes) return;
            foreach (var bang in _bangTheoHe.Values) bang.LamTrong();
            _khoaBoKL.Clear();
            _ghiChuTayKL.Clear();
            _moiGhepTayKL.Clear();
            _maTayKL.Clear();
            _soTayKL.Clear();
            _chonXem3D = null;
            _tuyenDangMo = null;
            _loc = 0;
            _hienDongDaBo.IsChecked = false;
            _tuKhoa.Clear();
            _oSheet.Clear();
            DatChip();
            Nap(_doc, new KetQuaKL(), new List<NutKL>(), _tc, "Chọn phạm vi bốc khối lượng", null, null, false);
            _luoiDat.ItemsSource = null;
            _dangDoc.Value = 0;
            _phanTram.Text = string.Empty;
            _oTrangThai.Text = string.Empty;
            KetThucTienTrinh(false);
        }

        // ---------------- xuất Excel ----------------

        void Xuat(bool themSheet = false)
        {
            if (_dangXuat || _dangDoiPhamVi || !_coKetQua) return;
            if (_oSheet.Text.IndexOf('?') >= 0 || _oSheet.Text.IndexOf('\uFFFD') >= 0)
            {
                _oTrangThai.Text = "Tên sheet có ký tự lỗi. Hãy sửa hoặc dán lại tên tiếng Việt đúng dấu.";
                _nhapTenSheet.Native.Focus();
                return;
            }
            _luoi.CommitEdit(DataGridEditingUnit.Cell, true);
            CapNhatTienTrinh(0, themSheet ? "Chọn workbook để thêm sheet…" : "Chọn nơi lưu Excel…");
            try { if (themSheet) ChonTepThemSheet(); else XuatCore(); }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                // handler Click chạy trên luồng chính Revit — không để ngoại lệ lọt ra (soát 23/11)
                NhatKy.Loi("Bốc KL: chuẩn bị xuất Excel", ex);
                _dangXuat = false;
                _oTrangThai.Text = "Không xuất được: " + ex.Message;
            }
            finally
            {
                if (!_dangXuat) KetThucTienTrinh(false);
            }
        }

        void DatNutXuat(bool bat)
        {
            _nutXuat.IsEnabled = bat;
            if (_nutThemSheet != null) _nutThemSheet.IsEnabled = bat;
            CapNhatNutBoKL();
        }

        void ChonTepThemSheet()
        {
            var chon = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Chọn file Excel để thêm sheet KL",
                Filter = "Excel có macro (*.xlsm)|*.xlsm",
                CheckFileExists = true,
                InitialDirectory = Path.GetDirectoryName(_tuyChon.TepExcelCaNhan),
                FileName = Path.GetFileName(_tuyChon.TepExcelCaNhan),
            };
            if (chon.ShowDialog(this) != true) return;
            string tep = chon.FileName;
            if (DangKhoa(tep))
            {
                _oTrangThai.Text = "Tệp đang mở hoặc bị khóa. Đóng tệp Excel rồi thử lại.";
                return;
            }
            _tuyChon.TepExcelCaNhan = tep;
            LuuTuyChon();
            ChayXuat(tep, tep, XuatExcelKL.TenSheet(_oSheet.Text), themSheet: true);
        }

        string TepMauXuat()
        {
            if (File.Exists(_tuyChon.TepMau)) return _tuyChon.TepMau;
            var macDinh = Path.Combine(Path.GetDirectoryName(typeof(CuaSoKL).Assembly.Location) ?? "", "MAU_KL_ONG_GIO.xlsm");
            return File.Exists(macDinh) ? macDinh : null;
        }

        void XuatCore()
        {
            string thuMuc = _tuyChon.ThuMucXuat;
            if (string.IsNullOrWhiteSpace(thuMuc) || !Directory.Exists(thuMuc))
            {
                // dự án có thể đã đóng khi cửa sổ (không chặn) còn mở → PathName ném InvalidObjectException
                string duAn = _doc != null && _doc.IsValidObject ? _doc.PathName : null;
                thuMuc = !string.IsNullOrEmpty(duAn) ? Path.GetDirectoryName(duAn) : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            }
            string sheet = XuatExcelKL.TenSheet(_oSheet.Text);
            string tenTep = string.Concat(("KL ong gio - " + sheet).Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? ' ' : ch)).Trim();
            var luu = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Xuất bảng KL đang xem", Filter = "Excel (*.xlsx)|*.xlsx", InitialDirectory = thuMuc, OverwritePrompt = false,
                FileName = tenTep + " - " + DateTime.Now.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture) + ".xlsx",
            };
            if (luu.ShowDialog(this) != true) return;
            var tepRa = luu.FileName;
            _tuyChon.ThuMucXuat = Path.GetDirectoryName(tepRa);
            LuuTuyChon();
            var bang = ChupBangDangXem();
            ChayXuatNen(bao => XuatExcelKL.XuatBangDangXem(tepRa, sheet, bang.TieuDe, bang.Rong, bang.Dong));
        }

        internal (string[] TieuDe, double[] Rong, List<(object[] GiaTri, int MauDong)> Dong) ChupBangDangXem()
        {
            var luoi = _luoiDat.Visibility == Visibility.Visible ? _luoiDat :
                _luoiVatTu.Visibility == Visibility.Visible ? _luoiVatTu : _luoi;
            var cot = luoi.Columns.OfType<DataGridBoundColumn>().Where(c => c.Visibility == Visibility.Visible)
                .OrderBy(c => c.DisplayIndex).ToList();
            var tieuDe = cot.Select(c => c.Header is TextBlock tb ? tb.Text : Convert.ToString(c.Header)).ToArray();
            var rong = cot.Select(c => c.ActualWidth).ToArray();
            var ten = cot.Select(c => c is CotNhapKL nhap ? nhap.CotXuat : ((Binding)c.Binding).Path.Path).ToArray();
            var dong = new List<(object[] GiaTri, int MauDong)>();
            var hangXuat = luoi.Items.Cast<object>().Where(r => !(r is TieuDeNhomKL)).Where(r => !(r is HangKL h) ||
                h.LaTieuDe || !DaLoaiKhoiKL(h.Dong)).ToList();
            var nhomCoDong = new HashSet<(MucKL, int)>(hangXuat.OfType<HangKL>()
                .Where(h => !h.LaTieuDe).Select(h => (h.Muc, h.LuotQuet)));
            var nhomExcel = new ExcelKLOngMang.DauMucViTri();
            bool theoViTri = luoi == _luoi && _loc == 0 && !DangHienDongDaBo;
            foreach (var r in hangXuat)
            {
                if (r is HangKL t && t.LaTieuDe && !nhomCoDong.Contains((t.Muc, t.LuotQuet))) continue;
                if (theoViTri && r is HangKL viTri)
                {
                    if (viTri.LaTieuDe) continue;
                    nhomExcel.Them(dong, ten.Length, viTri.NhomHe, viTri.NhomTuyen);
                }
                var thuoc = TypeDescriptor.GetProperties(r);
                var giaTri = ten.Select(t => GiaTriExcel(r, t, thuoc[t]?.GetValue(r))).ToArray();
                int mau = r is HangKL h ? (h.LaTieuDe ? 3 : h.CanKiem ? 4 : 0) : 0;
                dong.Add((giaTri, mau));
            }
            if (CoTongBang && dong.Count > 0) ThemTongExcel(ten, rong, dong);
            return (tieuDe, rong, dong);
        }

        void ThemTongExcel(string[] ten, double[] rong, List<(object[] GiaTri, int MauDong)> dong)
        {
            if (ten.Length == 0) return;
            var tong = TongBangDangXem();
            int sl = Array.IndexOf(ten, _loc == 2 ? nameof(DongDatHangGio.SoLuong) : nameof(HangKL.N));
            int dt = Array.IndexOf(ten, _loc == 2 ? nameof(DongDatHangGio.DienTich) : nameof(HangKL.DienTich));
            int nhan = Array.IndexOf(ten, nameof(HangKL.MoTa));
            if (nhan < 0) nhan = Enumerable.Range(0, ten.Length).Where(i => i != sl && i != dt)
                .OrderByDescending(i => rong[i]).DefaultIfEmpty(-1).First();
            var giaTri = new object[ten.Length];
            string text = "Tổng cộng";
            if (sl < 0 || nhan == sl || nhan < 0) text += " · SL " + tong.SoLuong.ToString("#,0.###");
            if (dt < 0 || nhan == dt || nhan < 0) text += " · " + tong.DienTich.ToString("N3") + " m²";
            if (sl >= 0) giaTri[sl] = tong.SoLuong;
            if (dt >= 0) giaTri[dt] = Math.Round(tong.DienTich, 3);
            giaTri[Math.Max(0, nhan)] = text;
            dong.Add((giaTri, ExcelKLOngMang.MauDongTong));
        }

        static object GiaTriExcel(object dong, string ten, object hien)
        {
            if (!(dong is HangKL h) || h.Dong == null) return hien;
            var d = h.Dong;
            switch (ten)
            {
                case nameof(HangKL.Stt): return h.SttTuyenGop ?? d.Stt;
                case nameof(HangKL.D): return d.D;
                case nameof(HangKL.E): return d.E;
                case nameof(HangKL.F): return d.F;
                case nameof(HangKL.G): return d.G;
                case nameof(HangKL.H): return d.H;
                case nameof(HangKL.I): return d.I;
                case nameof(HangKL.J): return d.J;
                case nameof(HangKL.K): return d.K;
                case nameof(HangKL.L): return d.L;
                case nameof(HangKL.N): return d.N;
                case nameof(HangKL.DienTich): return d.DienTichM2;
                default: return hien;
            }
        }

        void ChayXuat(string tepMau, string tepRa, string sheet, bool themSheet)
        {
            var muc = MucXuatExcel();
            var ghiChuTay = _hang.Where(h => !h.LaTieuDe && !string.IsNullOrEmpty(h.GhiChuTay))
                .ToDictionary(h => h.Dong, h => h.GhiChuTay);
            var moiGhepTay = _hang.Where(h => !h.LaTieuDe && !string.IsNullOrWhiteSpace(h.KieuMoiGhep) && (h.KieuMoiGhepSuaTay != null || BangMoiGhepExcel.TheoCanh(h.Dong.Ma)))
                .ToDictionary(h => h.Dong, h => h.KieuMoiGhep);
            var vatTu = _vatTu;
            ChayXuatNen(bao => XuatExcelKL.Xuat(muc, tepMau, tepRa, sheet, bao, null, themSheet, vatTu, ghiChuTay, moiGhepTay));
        }

        void ChayXuatNen(Func<Action<int, string>, KetQuaXuatKL> ghi)
        {
            _dangXuat = true;
            HienDangDoc(2, "Đang chuẩn bị bảng xuất…", veNgay: true);
            var luong = new Thread(() =>
            {
                KetQuaXuatKL kq = null;
                string loi = null;
                try { kq = ghi((phanTram, nhan) => Dispatcher.BeginInvoke(new Action(() => CapNhatTienTrinh(phanTram, nhan)))); }
                catch (Exception ex) when (!(ex is OutOfMemoryException))
                {
                    NhatKy.Loi("Bốc KL: xuất Excel", ex);
                    loi = ex.InnerException?.Message ?? ex.Message;
                }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (loi != null)
                    {
                        _dangXuat = false;
                        _oTrangThai.Text = "Không xuất được: " + loi;
                        KetThucTienTrinh(false);
                        return;
                    }
                    HienDangDoc(98, "Đang hoàn tất xuất Excel…", veNgay: true);
                    if (!ExcelAnToan.ChoPhepTuMo(kq.Tep))
                        kq.GhiChu.Add("Tệp có thể chứa macro. Chỉ mở khi tin cậy nguồn. " + kq.Tep);
                    var thongBao = "Đã xuất " + kq.SoDong + " dòng → " + Path.GetFileName(kq.Tep) + " (sheet " + kq.Sheet + ")"
                        + (kq.Dat ? " · đọc lại khớp 100 %" : " · " + kq.Lech.Count + " chỗ lệch: " + string.Join(" | ", kq.Lech.Take(3)))
                        + (string.IsNullOrWhiteSpace(kq.KiemTong) ? "" : " · Tổng: " + kq.KiemTong)
                        + (kq.GhiChu.Count > 0 ? " · " + string.Join(" · ", kq.GhiChu) : "");
                    try { XuatExcelKL.MoTepDaXuat(kq); }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
                    {
                        NhatKy.Loi("Bốc KL: mở tệp xuất", ex);
                        thongBao += " · Không mở được Excel: " + ex.Message;
                    }
                    _oTrangThai.Text = thongBao;
                    _dangXuat = false;
                    KetThucTienTrinh(true);
                }));
            });
            luong.SetApartmentState(ApartmentState.STA);
            luong.IsBackground = true;
            luong.Start();
        }

        static bool DangKhoa(string tep)
        {
            try
            {
                using (new FileStream(tep, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return false;
            }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }

        /// <summary>Bộ thử: xuất thẳng (không hộp thoại chọn tệp), chờ xong.</summary>
        internal static KetQuaXuatKL XuatThu(KetQuaKL kq, string tepMau, string tepRa, string sheet)
        {
            KetQuaXuatKL ra = null;
            Exception loi = null;
            var t = new Thread(() =>
            {
                try { ra = XuatExcelKL.Xuat(kq.Muc, tepMau, tepRa, sheet, null); }
                catch (Exception ex) when (!(ex is OutOfMemoryException)) { loi = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (loi != null) throw new InvalidOperationException("Xuất Excel lỗi: " + loi.Message, loi);
            return ra;
        }
    }

    /// <summary>Việc cần ngữ cảnh API Revit từ cửa sổ không chặn (làm mới danh sách KL) — ExternalEvent tạo lúc khởi động.</summary>
    internal sealed class ViecRevitKL : Autodesk.Revit.UI.IExternalEventHandler
    {
        static readonly ViecRevitKL Mot = new ViecRevitKL();
        static Autodesk.Revit.UI.ExternalEvent _suKien;
        Action<Autodesk.Revit.UI.UIApplication> _viec;

        public static void TaoSuKien()
        {
            if (_suKien == null) _suKien = Autodesk.Revit.UI.ExternalEvent.Create(Mot);
        }

        public static bool Yeu(Action<Autodesk.Revit.UI.UIApplication> viec)
        {
            if (_suKien == null || Mot._viec != null) return false;
            Mot._viec = viec;
            var kq = _suKien.Raise();
            if (kq == Autodesk.Revit.UI.ExternalEventRequest.Accepted || kq == Autodesk.Revit.UI.ExternalEventRequest.Pending) return true;
            Mot._viec = null;
            return false;
        }

        public static bool HuyYeuCauDangCho(Action<Autodesk.Revit.UI.UIApplication> viec)
        {
            if (!ReferenceEquals(Mot._viec, viec)) return false;
            Mot._viec = null;
            return true;
        }

        public void Execute(Autodesk.Revit.UI.UIApplication app)
        {
            var v = _viec;
            _viec = null;
            v?.Invoke(app);
        }

        public string GetName() => "X-MEP – Bốc KL: tìm tuyến và đọc mô hình";
    }
}
