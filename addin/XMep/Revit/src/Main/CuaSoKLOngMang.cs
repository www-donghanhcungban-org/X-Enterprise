using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Threading;
using XMEP.Revit.Khung;
using RvDoc = Autodesk.Revit.DB.Document;
using XYZ = Autodesk.Revit.DB.XYZ;

namespace XMEP.Revit.Lenh
{
    internal sealed partial class CuaSoKLOngMang
    {
        readonly CuaSoKL _host;
        readonly RvDoc _doc;
        readonly BangMau _m;
        readonly TextBlock _phu, _dem, _bao;
        readonly ProgressBar _tienTrinh;
        readonly Border _hangTongBang;
        readonly TextBlock _nhanTongBang, _tongBang;
        readonly TextBox _l, _tim;
        readonly CheckBox _chia;
        readonly DataGrid _chiTiet, _tongHop, _canKiem, _daBo;
        readonly FrameworkElement[] _noiDungBang;
        int _bangDangXem;
        readonly ToggleButton[] _nutsBang;
        readonly Button _xuat;
        readonly Grid _phamVi;
        readonly StackPanel _cay;
        readonly TextBlock _demTuyen;
        string _tuyenChon;
        readonly string _heMenu;
        readonly TuyChonCotHeKL _tuyChonCot;
        readonly HashSet<string> _cotMacDinh = new HashSet<string>(StringComparer.Ordinal);
        List<long> _vungQuet;
        List<KhungQuetKL> _khungQuet = new List<KhungQuetKL>();
        Dictionary<long, string> _dauVungQuet = new Dictionary<long, string>();
        readonly Dictionary<long, int> _thuTuVung = new Dictionary<long, int>();
        List<long> _diemChon;
        string _phamViDaBoc;
        Autodesk.Revit.DB.ElementId _viewDaBoc;
        Button _nutCapNhatKL;
        List<DongOngMang> _rows = new List<DongOngMang>();
        List<DongOngMang> _visible = new List<DongOngMang>();
        readonly HashSet<(string Ids, string Ma, string Nguon, int Doan, double? Dai, string Dau, string Cuoi)> _dongBoKL
            = new HashSet<(string, string, string, int, double?, string, string)>();
        bool _ban;
        bool _canNapBang;
        bool _canNapDatHang;
        long _luotZoom, _luotNut3D;

        internal FrameworkElement NoiDung { get; }
        internal TextBlock Phu => _phu;
        internal TextBlock DongTongHop => _dem;
        internal bool DangBan => _ban || _nhapQuyCach!=null;
        internal bool CoKetQua => _phamViDaBoc != null || _rows.Count > 0 || _vungQuet?.Count > 0;

        internal void LamTrong()
        {
            HuyDinhVi();
            _canNapBang = false;
            _vungQuet = null;
            _khungQuet.Clear();
            _dauVungQuet = new Dictionary<long, string>();
            _thuTuVung.Clear();
            _diemChon = null;
            _phamViDaBoc = null;
            _viewDaBoc = null;
            _nutCapNhatKL.IsEnabled = false;
            _tuyenChon = null;
            _khoaChot = null;
            _rows.Clear();
            _dongBoKL.Clear();
            _tim.Clear();
            _hienDaBo.IsChecked = false;
            _hienDaChot.IsChecked = false;
            _bangDangXem = 0;
            Loc();
            DanhDauBang();
            _phu.Text = "";
            _dem.Text = "";
            _bao.Text = string.Empty;
            _tienTrinh.Value = 0;
            _tienTrinh.Visibility = Visibility.Collapsed;
        }

        internal void HuyDinhVi()
        {
            _luotZoom++;
            _luotNut3D++;
        }

        internal CuaSoKLOngMang(CuaSoKL host, RvDoc doc, BangMau m, string he)
        {
            _host=host;
            _doc = doc;
            _m=m;
            _heMenu=he;
            _tuyChonCot = host.TuyChonCotHe(he);
            var root = new Grid { Background = _m.NenThan };
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            NoiDung=root;
            _phu=new TextBlock();
            _dem=new TextBlock();
            Button NutPhamVi(string phamVi)
            {
                var b = _host.NutChucNang(phamVi);
                if (phamVi == "Quét vùng") b.ToolTip = "Kéo các vùng cần bốc. Bấm vào bảng KL hoặc bấm Esc để kết thúc.";
                b.Click += (s, e) => Chay(phamVi, nut: b);
                return b;
            }
            _phamVi = CuaSoKL.CumNutPhamViKL(NutPhamVi("Cả view"), NutPhamVi("Quét vùng"), NutPhamVi("Chọn tuyến"));
            var cat = new StackPanel { Orientation = Orientation.Horizontal };
            if (he == MenuHeBocKL.Mang) cat.Visibility = Visibility.Collapsed;
            _chia = new CheckBox { Content = "Chia ống", IsChecked = false, Foreground = _m.Chu, VerticalContentAlignment = VerticalAlignment.Center };
            _chia.ToolTip = "Tích để chia khối lượng theo chiều dài nhập bên cạnh. Bỏ tích để lấy chiều dài từng ống trong Revit.";
            _l = new TextBox { Text = he == MenuHeBocKL.Chiller ? "6" : "3", Width = 48, IsEnabled = false, Margin = new Thickness(6, 2, 5, 2), VerticalContentAlignment = VerticalAlignment.Center };
            _chia.Checked += (s,e) => _l.IsEnabled = true;
            _chia.Unchecked += (s,e) => _l.IsEnabled = false;
            _chia.Click += (s,e) =>
            {
                if (_phamViDaBoc != null) Chay(_phamViDaBoc, capNhat: true);
            };
            cat.Children.Add(_chia); cat.Children.Add(_l);
            cat.Children.Add(Nhan("m"));
            _tim = new TextBox { VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "Tìm theo tên tuyến, cỡ, mã hoặc ID Revit" };
            System.Windows.Automation.AutomationProperties.SetName(_tim, _tim.ToolTip.ToString());
            var tim = new Grid();
            tim.Children.Add(_tim);
            var goiY = Nhan("Tên tuyến, cỡ, mã hoặc ID Revit…");
            goiY.Margin = new Thickness(10, 0, 0, 0);
            goiY.TextTrimming = TextTrimming.CharacterEllipsis;
            goiY.IsHitTestVisible = false;
            tim.Children.Add(goiY);
            _tim.TextChanged += (s, e) =>
            {
                goiY.Visibility = _tim.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                Loc();
            };
            var tuRevit = _host.NutTimTuRevit(TimRevit);
            tim.Margin = new Thickness(0, 5, 0, 0);
            var tra = new DockPanel { Margin = new Thickness(10) };
            var dauTra = new StackPanel();
            dauTra.Children.Add(_phamVi);
            dauTra.Children.Add(GiaoDien.Chu("Tuyến có khối lượng", 14, m.Chu, dam: true));
            dauTra.Children.Add(tim);
            _demTuyen = Nhan("");
            _demTuyen.Margin = new Thickness(0, 5, 0, 4);
            dauTra.Children.Add(_demTuyen);
            DockPanel.SetDock(dauTra, Dock.Top);
            tra.Children.Add(dauTra);
            _cay = new StackPanel();
            tra.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _cay });

            _chiTiet = Luoi(false);
            _tongHop = Luoi(true);
            _canKiem = Luoi(false);
            _daBo = Luoi(false);
            DatLaiCotHienThi();
            TaoNutKiem();
            _noiDungBang = new FrameworkElement[] { _chiTiet, _tongHop, TaoBangKiem() };
            _tongHop.Visibility = _noiDungBang[2].Visibility = _daBo.Visibility = Visibility.Collapsed;
            _nutsBang = new[] { CuaSoKL.NutLoaiBangKL(_host, "Theo vị trí", true),
                CuaSoKL.NutLoaiBangKL(_host, "Đặt hàng", false), CuaSoKL.NutLoaiBangKL(_host, "Cần kiểm (0)", false) };
            _nutsBang[1].ToolTip = "Gom theo quy cách và đơn vị. Xem Cần kiểm để chốt các dòng còn thiếu thông tin.";
            for (int i = 0; i < _nutsBang.Length; i++)
            {
                int index = i;
                _nutsBang[i].Click += (s, e) => { _bangDangXem = index; DanhDauBang(); };
            }
            var bang = new DockPanel();
            var loaiBang = CuaSoKL.ThanhLoaiBangKL(_nutsBang);
            TaoNutBoKL();
            var tuyChonBang = _host.NutTuyChon(menu =>
            {
                var row = DongChonBoKL();
                menu.Items.Add(CuaSoKL.MucXemDongRevit(row?.Ids.Count > 0 ? (Action)(() => Zoom(row)) : null));
                menu.Items.Add(MucHienAnCot());
                menu.Items.Add(CuaSoKL.MucBatTat(_hienDaBo));
                if (_hienDaBo.IsChecked != true && _bangDangXem == 2)
                {
                    menu.Items.Add(CuaSoKL.MucLenh(_nutChot));
                    menu.Items.Add(CuaSoKL.MucLenh(_nutBoChot));
                    menu.Items.Add(CuaSoKL.MucBatTat(_hienDaChot));
                }
                menu.Items.Add(new Separator());
                menu.Items.Add(_host.MucXoaTatCaKL());
            });
            _nutBoKL.Margin = new Thickness(6, 0, 0, 0);
            _nutCapNhatKL.Margin = new Thickness(6, 0, 6, 0);
            cat.Margin = new Thickness(8, 0, 3, 0);
            cat.VerticalAlignment = VerticalAlignment.Center;
            loaiBang.Children.Add(cat);
            tuRevit.Margin = new Thickness(7, 0, 0, 0);
            tuyChonBang.Margin = new Thickness(7, 0, 0, 0);
            foreach (var muc in new[] { tuRevit, _nutCapNhatKL, _nutBoKL, tuyChonBang })
            {
                muc.VerticalAlignment = VerticalAlignment.Center;
                loaiBang.Children.Add(muc);
            }
            CuaSoKL.ThemThanhBangKL(bang, loaiBang);
            var cacBang = new Grid();
            foreach (var noiDung in _noiDungBang) cacBang.Children.Add(noiDung);
            cacBang.Children.Add(_daBo);
            var tong = new WrapPanel();
            _nhanTongBang = GiaoDien.Chu("Tổng cộng", 12, _m.Chu, dam: true, xuongDong: false);
            _nhanTongBang.Margin = new Thickness(0, 0, 20, 0);
            _tongBang = GiaoDien.Chu("", 12, _m.Chu, dam: true, xuongDong: true);
            tong.Children.Add(_nhanTongBang);
            tong.Children.Add(_tongBang);
            tong.Children.Add(_host.NutTongTheoHe(() => DongBangDangXem()
                .GroupBy(r => CuaSoKL.NhanNhomHe(r.He)).Select(g => (g.Key, MoTaTong(g)))));
            _hangTongBang = CuaSoKL.KhungHangTong(tong, _m);
            DockPanel.SetDock(_hangTongBang, Dock.Bottom);
            bang.Children.Add(_hangTongBang);
            bang.Children.Add(cacBang);
            var than = CuaSoKL.ThanBangKL(m, tra, bang);
            root.Children.Add(than);
            _chiTiet.SelectionChanged += (s,e) =>
            {
                CapNhatNutChot();
                Zoom(_chiTiet.SelectedItem as DongOngMang);
            };
            _tongHop.SelectionChanged += (s,e) =>
            {
                CapNhatNutChot();
                if (_bangDangXem == 1 && _hienDaBo.IsChecked != true) Zoom(_tongHop.SelectedItem as DongOngMang);
            };
            _daBo.SelectionChanged += (s,e) =>
            {
                CapNhatNutChot();
                Zoom(_daBo.SelectedItem as DongOngMang);
            };
            _canKiem.SelectionChanged += (s,e) =>
            {
                CapNhatNutChot();
                Zoom(_canKiem.SelectedItem as DongOngMang);
            };
            _tongHop.MouseDoubleClick += (s,e) =>
            {
                if (!(_tongHop.SelectedItem is DongOngMang r)) return;
                _bangDangXem = 0;
                DanhDauBang();
                var d = _visible.FirstOrDefault(x => x.DatDuoc && Khoa(x).Equals(Khoa(r)) &&
                    x.NhomDauTuyen == r.NhomDauTuyen && x.NhomTuyen == r.NhomTuyen);
                if (d != null) { _chiTiet.SelectedItem = d; _chiTiet.ScrollIntoView(d); }
            };
            var footer = new DockPanel { Margin = CuaSoKL.LeChanKL };
            var nut = new StackPanel { Orientation = Orientation.Horizontal };

            _xuat = Nut("Xuất Excel", ChonXuat, "NutRuc");
            _xuat.IsEnabled = false;
            nut.Children.Add(_xuat);
            nut.Children.Add(Nut("Đóng", _host.AnBang));
            DockPanel.SetDock(nut, Dock.Right); footer.Children.Add(nut);
            _tienTrinh = new ProgressBar { Width = 105, Height = 7, Maximum = 100, Foreground = BangMau.Co(_m.CNhanMau), Visibility = Visibility.Collapsed, Margin = new Thickness(0,0,8,0) };
            DockPanel.SetDock(_tienTrinh, Dock.Left); footer.Children.Add(_tienTrinh);
            _bao = Nhan("");
            _bao.Foreground = BangMau.ChuPhuDauKL;
            _bao.TextTrimming = TextTrimming.CharacterEllipsis;
            footer.Children.Add(_bao);
            Grid.SetRow(footer, 1);
            root.Children.Add(footer);
            DungCay(_rows);
        }

        void DanhDauBang()
        {
            if (_canNapBang) return;
            NapDatHangKhiHien();
            for (int i = 0; i < _nutsBang.Length; i++)
                _nutsBang[i].IsChecked = _bangDangXem == i;
            bool xemDaBo = _hienDaBo.IsChecked == true;
            for (int i = 0; i < _noiDungBang.Length; i++)
                _noiDungBang[i].Visibility = !xemDaBo && i == _bangDangXem ? Visibility.Visible : Visibility.Collapsed;
            _daBo.Visibility = xemDaBo ? Visibility.Visible : Visibility.Collapsed;
            CapNhatTongBang();
            CapNhatNutChot();
        }

        TextBlock Nhan(string text)
        {
            var t = GiaoDien.Chu(text, 12.5, _m.ChuPhu, xuongDong: false);
            t.Margin = new Thickness(0,0,6,0);
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        Button Nut(string ten, Action action, string style = "NutPhu")
        {
            var b = GiaoDien.Nut(_host, ten, null, style);
            b.Margin = new Thickness(0,0,6,0);
            b.Click += (s,e) => action();
            return b;
        }

        DataGrid Luoi(bool tong)
        {
            var g = new DataGrid
            {
                AutoGenerateColumns = false, IsReadOnly = true, HeadersVisibility = DataGridHeadersVisibility.Column,
                SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow,
                GridLinesVisibility = DataGridGridLinesVisibility.All, HorizontalGridLinesBrush = BangMau.KeNgangBangKL,
                VerticalGridLinesBrush = BangMau.KeDocBangKL, Background = BangMau.NenBangKL, Foreground = _m.Chu,
                BorderThickness = new Thickness(0), EnableRowVirtualization = true, EnableColumnVirtualization = true
            };
            _host.DatTieuDeCotKL(g);
            if (_host.TryFindResource("OLuoi") is Style cell) g.CellStyle = cell;
            var hang = new Style(typeof(DataGridRow), _host.TryFindResource("HangLuoi") as Style);
            if (!tong)
            {
                var can = new DataTrigger { Binding = new Binding(nameof(DongOngMang.CanRasoat)), Value = true };
                can.Setters.Add(new Setter(Control.BackgroundProperty, _m.TheoMuc(XMEP.Core.KetQua.Muc.CanKiem).nen));
                hang.Triggers.Add(can);
            }
            var chon = new Trigger { Property = DataGridRow.IsSelectedProperty, Value = true };
            chon.Setters.Add(new Setter(Control.BackgroundProperty, BangMau.NenHangChonKL));
            chon.Setters.Add(new Setter(Control.BorderBrushProperty, BangMau.VienHangChonKL));
            chon.Setters.Add(new Setter(Control.BorderThicknessProperty, BangMau.DoDayVienHangChonKL));
            hang.Triggers.Add(chon); g.RowStyle = hang;
            var cotBang = tong ? ExcelKLOngMang.CotDat : ExcelKLOngMang.Cot;
            foreach (var c in cotBang.Where(c => _heMenu == MenuHeBocKL.Chiller || !ExcelKLOngMang.LaCotCachNhiet(c)))
            {
                var binding = new Binding(c.Ten == nameof(DongOngMang.Tuyen) ? nameof(DongOngMang.TuyenHien) : c.Ten);
                if (c.SoLe) binding.StringFormat = "0.###";
                if (!c.An && c.Ten != nameof(DongOngMang.IdsRevit) && c.Ten != nameof(DongOngMang.He))
                    _cotMacDinh.Add(c.Ten);
                var cot = new DataGridTextColumn { Header = c.Nhan, Binding = binding, SortMemberPath = c.Ten,
                    Width = new DataGridLength(c.Rong) };
                if (c.Ten == nameof(DongOngMang.TenRevit))
                    cot.ElementStyle = CuaSoKL.KieuChuTenRevit(cot.ElementStyle);
                if (c.Ten == nameof(DongOngMang.KiemTra))
                {
                    var style = new Style(typeof(TextBlock), cot.ElementStyle);
                    style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
                    style.Setters.Add(new Setter(ToolTipService.ToolTipProperty, new Binding(nameof(DongOngMang.KiemTra))));
                    cot.ElementStyle = style;
                    cot.MinWidth = 330;
                }
                g.Columns.Add(cot);
            }
            return g;
        }


        IEnumerable<DataGrid> CacBangCoCot()
        {
            yield return _chiTiet;
            yield return _tongHop;
            yield return _canKiem;
            yield return _daBo;
        }

        bool CoTheAnCot(string ten)
            => !CacBangCoCot().Any(bang => bang.Columns.Any(c => c.SortMemberPath == ten && c.Visibility == Visibility.Visible)
                && bang.Columns.Count(c => c.Visibility == Visibility.Visible) == 1);

        void DatLaiCotHienThi()
        {
            foreach (var cot in CacBangCoCot().SelectMany(bang => bang.Columns))
            {
                var ten = cot.SortMemberPath;
                cot.Visibility = _tuyChonCot.CotHien.Contains(ten) ||
                    (!_tuyChonCot.CotAn.Contains(ten) && _cotMacDinh.Contains(ten))
                    ? Visibility.Visible : Visibility.Collapsed;
            }

            // Cài đặt cũ hoặc thiếu cột mới vẫn phải chừa lại một cột để đọc bảng.
            foreach (var bang in CacBangCoCot().Where(b => b.Columns.All(c => c.Visibility != Visibility.Visible)))
                bang.Columns.First(c => c.SortMemberPath == nameof(DongOngMang.DienGiai)).Visibility = Visibility.Visible;
        }

        MenuItem MucHienAnCot()
        {
            var bang = _hienDaBo.IsChecked == true ? _daBo :
                _bangDangXem == 1 ? _tongHop : _bangDangXem == 2 ? _canKiem : _chiTiet;
            var menu = new MenuItem { Header = "Hiện / ẩn cột" };
            var items = new List<(DataGridColumn Cot, MenuItem Muc)>();
            void CapNhatMuc()
            {
                foreach (var (cot, muc) in items)
                {
                    muc.IsChecked = cot.Visibility == Visibility.Visible;
                    muc.IsEnabled = !muc.IsChecked || CoTheAnCot(cot.SortMemberPath);
                }
            }

            foreach (var cot in bang.Columns.OrderBy(c => c.DisplayIndex))
            {
                var muc = new MenuItem { Header = cot.Header, IsCheckable = true, StaysOpenOnClick = true };
                muc.Click += (s, e) =>
                {
                    string ten = cot.SortMemberPath;
                    bool hien = muc.IsChecked;
                    if (hien || CoTheAnCot(ten))
                    {
                        _tuyChonCot.CotAn.Remove(ten);
                        _tuyChonCot.CotHien.Remove(ten);
                        if (hien != _cotMacDinh.Contains(ten))
                            (hien ? _tuyChonCot.CotHien : _tuyChonCot.CotAn).Add(ten);
                        DatLaiCotHienThi();
                        _host.LuuTuyChon();
                    }
                    CapNhatMuc();
                };
                items.Add((cot, muc));
                menu.Items.Add(muc);
            }
            menu.Items.Add(new Separator());
            var macDinh = new MenuItem { Header = "Khôi phục cột mặc định", StaysOpenOnClick = true };
            macDinh.Click += (s, e) =>
            {
                _tuyChonCot.CotAn.Clear();
                _tuyChonCot.CotHien.Clear();
                DatLaiCotHienThi();
                CapNhatMuc();
                _host.LuuTuyChon();
            };
            menu.Items.Add(macDinh);
            CapNhatMuc();
            return menu;
        }


        internal double? DocDoanChuan()
        {
            double? lCat = null;
            if (_chia.IsChecked == true)
            {
                if (!double.TryParse(_l.Text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var l) || l < 0.1 || l > 100)
                {
                    throw new InvalidOperationException(_heMenu + ": nhập chiều dài đoạn chuẩn từ 0,1 đến 100 m.");
                }
                lCat = l;
            }
            return lCat;
        }

        internal void BaoPhamViChung(int pct, string msg) => Bao(pct, msg);

        internal void HienDuLieu()
        {
            if (!_canNapBang) return;
            _canNapBang = false;
            CapNhatMaDoiChieu();
            Loc();
            DanhDauBang();
        }

        void Chay(string phamVi, bool capNhat = false, Button nut = null)
        {
            if (DangBan || phamVi == null || _host.DangBocPhamVi) return;
            double? lCat;
            try { lCat = DocDoanChuan(); }
            catch (InvalidOperationException ex)
            {
                _bao.Text = ex.Message;
                _l.Focus();
                return;
            }
            bool quet = phamVi == "Quét vùng";
            bool chonTuyen = phamVi == "Chọn tuyến";
            bool chonMoi = !capNhat && chonTuyen;
            bool quetMoi = !capNhat && quet;
            var choRevit = quetMoi ? new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) } : null;
            KhoaGiaoDien(true);
            NutSangKL.Dat(nut, true);
            Bao(0, capNhat ? "Đang cập nhật khối lượng từ mô hình…" :
                quetMoi || chonMoi ? "Đang mở chọn trong Revit…" : "Đang bắt đầu đọc view…");
            Action<Autodesk.Revit.UI.UIApplication> yeuCau = app =>
            {
                choRevit?.Stop();
                bool bamBang = false;
                try
                {
                    var ui = app.ActiveUIDocument;
                    if (!Compat.CungTaiLieu(ui?.Document, _doc)) throw new InvalidOperationException("Mở lại view của mô hình đang bốc.");
                    if (!capNhat) XemKLBaChieu.VeNeuDangXem(ui);
                    if (chonMoi) _host.Hide();
                    var view = capNhat && _viewDaBoc != null ? _doc.GetElement(_viewDaBoc) as Autodesk.Revit.DB.View : ui.ActiveView;
                    if (view == null) throw new InvalidOperationException("View đã bốc không còn. Chọn lại phạm vi để cập nhật.");
                    var diemTuyenCu = chonMoi && _phamViDaBoc == phamVi && Equals(_viewDaBoc, view.Id)
                        ? _diemChon : null;
                    TrangThaiKhungQuet DocMotLan()
                    {
                        List<Autodesk.Revit.DB.Element> vung = null;
                        var khung = quet ? new List<KhungQuetKL>(_khungQuet) : null;
                        bool doiView = quetMoi && khung.Any(k => !k.ViewId.Equals(view.Id));
                        bool coDongMoi = false;
                        var thuTuMoi = capNhat && quet ? new Dictionary<long, int>() : null;
                        if (quet)
                        {
                            var loc = new DocKLOngMang.Loc(_heMenu);
                            if (quetMoi)
                            {
                                vung = KhungQuetKL.ChonThem(ui, khung, loc, _vungQuet,
                                    _host.TayNamBangKL, out var trangThai);
                                if (trangThai != TrangThaiKhungQuet.DaChon) return trangThai;
                            }
                            else vung = KhungQuetKL.Doc(_doc, khung, DocKLOngMang.Loai, loc.AllowElement,
                                thuTuCu: _thuTuVung, thuTuMoi: thuTuMoi);
                        }
                        else if (chonMoi)
                            vung = BocKLOngGio.HopDiemChonTuyen(_doc, diemTuyenCu, DocKLOngMang.ChonDiemTuyen(ui, _heMenu));
                        else if (capNhat && chonTuyen)
                            vung = _diemChon.Select(id => _doc.GetElement(Compat.Id(id))).Where(e => e != null).ToList();

                        _khoaChot=QuyCachDaChot.KhoaMoHinh(ui.Document);
                        List<long> diemChon = null;
                        var docRows = DocKLOngMang.Doc(ui, phamVi, lCat,
                            Bao, _heMenu, vung, view,
                            hat => { if (chonMoi) diemChon = hat.Where(e => e != null).Select(e => Compat.Id(e.Id)).ToList(); });
                        if (quet)
                        {
                            if (doiView)
                            {
                                _dauVungQuet.Clear();
                                _thuTuVung.Clear();
                            }
                            GiuDongDaBoKhiThay(vung);
                            var ids = vung.Select(e => Compat.Id(e.Id)).ToList();
                            coDongMoi = quetMoi && ThuTuVungQuetKL.Ghi(_thuTuVung, doiView ? null : _vungQuet, ids, khung.Count);
                            if (thuTuMoi != null)
                                foreach (var cap in thuTuMoi) _thuTuVung[cap.Key] = cap.Value;
                            _vungQuet = ids;
                            _khungQuet = khung;
                        }
                        else if (!capNhat)
                        {
                            _vungQuet = null;
                            _khungQuet.Clear();
                            _dauVungQuet = new Dictionary<long, string>();
                            _thuTuVung.Clear();
                        }
                        if (!capNhat)
                        {
                            _diemChon = diemChon;
                            _phamViDaBoc = phamVi;
                            _viewDaBoc = view.Id;
                            _tuyenChon = null;
                        }
                        int boMotPhan = XMEP.Core.KhoiLuong.GiuDongBo.Chuyen(_rows.Select(DongBo).ToList(), docRows.Select(DongBo).ToList(), _dongBoKL);
                        _rows = docRows;
                        CapNhatMaDoiChieu();
                        var tenPhamVi = !quet || vung == null ? phamVi + " · " + view.Name :
                            BocKLOngGio.NhanVungQuet(view, khung.Count, vung.Count);
                        _phu.Text = (_heMenu==null?"":MenuHeBocKL.NhanHe(_heMenu)+" · ")+tenPhamVi +
                            (_heMenu == MenuHeBocKL.Mang ? "" : lCat.HasValue ? " · Chia " + lCat.Value.ToString("0.###") + " m" : " · Chiều dài mô hình");
                        if (coDongMoi || chonMoi)
                        {
                            _tim.Clear();
                            _hienDaBo.IsChecked = false;
                            _bangDangXem = 0;
                        }
                        Loc();
                        if (coDongMoi || chonMoi)
                        {
                            DanhDauBang();
                            var first = _visible.FirstOrDefault();
                            if (first != null) _host.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                            {
                                if (_host.DangHien(this) && _bangDangXem == 0 && _chiTiet.Items.Contains(first))
                                    _chiTiet.ScrollIntoView(first);
                            }));
                        }
                        if (chonMoi) DongBoDiemChonTuyen(ui, diemChon, docRows);
                        Bao(100, docRows.Count == 0 ? "Không có dòng khối lượng trong phạm vi." :
                            capNhat ? "Đã cập nhật khối lượng từ mô hình." : diemTuyenCu?.Count > 0
                            ? "Đã cập nhật bảng với các tuyến chọn cộng dồn." : !quet ? "Đã bốc khối lượng." :
                            coDongMoi ? "Các dòng mới ở đầu bảng KL." : "Vùng quét không có phần tử mới.");
                        if (boMotPhan > 0)
                            _bao.Text += $" {boMotPhan:N0} ống trước đó chỉ loại một phần, cách chia này tính cả ống. Loại lại nếu cần.";
                        return TrangThaiKhungQuet.DaChon;
                    }

                    if (quetMoi)
                    {
                        _tienTrinh.Visibility = Visibility.Collapsed;
                        _bao.Text = "Kéo khung trên mặt bằng. Bấm vào bảng KL hoặc bấm Esc để kết thúc.";
                    }
                    do
                    {
                        var trangThai = DocMotLan();
                        if (trangThai == TrangThaiKhungQuet.BamBang)
                        {
                            bamBang = true;
                            _bao.Text = "Đã kết thúc quét vùng.";
                            break;
                        }
                        if (quetMoi)
                        {
                            if (trangThai == TrangThaiKhungQuet.KhungQuaNho) _bao.Text = "Khung quá nhỏ.";
                            _bao.Text += CuaSoKL.NhacQuetTiep;
                            _host.VeBangTruocKhiQuetTiep();
                        }
                    } while (quetMoi);
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    _bao.Text = quetMoi ? "Đã kết thúc quét vùng." : "Đã hủy chọn.";
                }
                catch (Exception ex) { _bao.Text = "Lỗi bốc KL · " + ex.Message; }
                finally
                {
                    if (chonMoi && !_host.IsVisible && _host.DangHien(this)) _host.Show();
                    if (_tienTrinh.Value < 100) _tienTrinh.Visibility = Visibility.Collapsed;
                    NutSangKL.Dat(nut, false);
                    KhoaGiaoDien(false);
                }
                if (bamBang) _host.BaoKetThucQuet(_khungQuet.Count);
            };

            void BaoChuaNhan(string bao)
            {
                _bao.Text = bao;
                _tienTrinh.Visibility = Visibility.Collapsed;
                NutSangKL.Dat(nut, false);
                KhoaGiaoDien(false);
            }

            if (quetMoi)
            {
                choRevit.Tick += (s, e) =>
                {
                    choRevit.Stop();
                    if (ViecRevitKL.HuyYeuCauDangCho(yeuCau))
                        BaoChuaNhan("Revit chưa vào chế độ quét. Có thể bấm Quét vùng lại.");
                };
                _host.KichHoatVungQuet();
            }
            _host.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (ViecRevitKL.Yeu(yeuCau)) choRevit?.Start();
                else BaoChuaNhan("Revit đang xử lý lệnh khác. Bấm lại sau khi lệnh kết thúc.");
            }));
        }

        internal static void DongBoDiemChonTuyen(Autodesk.Revit.UI.UIDocument ui,
            IReadOnlyList<long> diemChon, IReadOnlyList<DongOngMang> rows)
        {
            if (diemChon == null || diemChon.Count == 0 || rows.Count == 0) return;
            var canChon = new HashSet<long>(diemChon);
            var ids = rows.SelectMany(r => r.Ids).Where(canChon.Contains).Distinct().Select(Compat.Id).ToList();
            // PickObjects trả về các điểm đã chọn nhưng không cập nhật vùng chọn của Revit sau Finish.
            if (ids.Count > 0) ui.Selection.SetElementIds(ids);
        }

        void KhoaGiaoDien(bool ban)
        {
            _ban = ban;
            _phamVi.IsEnabled = _cay.IsEnabled = _tim.IsEnabled = !ban;
            _chia.IsEnabled = !ban;
            _l.IsEnabled = !ban && _chia.IsChecked == true;
            _nutCapNhatKL.IsEnabled = !ban && _phamViDaBoc != null;
            _host.KhoaMenu(ban);
            _xuat.IsEnabled = !ban && _visible.Count > 0;
            CapNhatNutChot();
        }

        void Bao(int pct, string msg)
        {
            _tienTrinh.Visibility = Visibility.Visible;
            _tienTrinh.Value = pct;
            _bao.Text = pct.ToString(CultureInfo.InvariantCulture) + "% · " + msg;
        }

         static (string, string, string, int, double?, string, string) KhoaBoKL(DongOngMang r)
        {
            // Phân biệt các đoạn và mối nối tính thêm dù cùng ID ống gốc.
            string Diem(XYZ p) => p == null ? null : FormattableString.Invariant($"{p.X:F6}/{p.Y:F6}/{p.Z:F6}");
            bool chia = r.Nguon != "Mô hình" || r.Doan > 0;
            return (string.Join(",", r.Ids.OrderBy(id => id)), r.LaDoanCap ? "THANG/MÁNG" : r.Ma, r.Nguon, r.Doan,
                chia ? r.Dai : null, chia ? Diem(r.Dau) : null, chia ? Diem(r.Cuoi) : null);
        }

        static XMEP.Core.KhoiLuong.DongOngBo<(string, string, string, int, double?, string, string)> DongBo(DongOngMang r)
            => new XMEP.Core.KhoiLuong.DongOngBo<(string, string, string, int, double?, string, string)>
                { Khoa = KhoaBoKL(r), Ids = r.Ids, LaNoi = r.Dvt == "vị trí" || r.Nguon == "Tính theo chiều dài" };

        void GiuDongDaBoKhiThay(List<Autodesk.Revit.DB.Element> phanTu)
            => GiuDongDaBoKhiThay(KhungQuetKL.DauVet(phanTu));

        void GiuDongDaBoKhiThay(Dictionary<long, string> dauMoi)
        {
            if (_dongBoKL.Count > 0 || _thuTuVung.Count > 0)
            {
                var thay = KhungQuetKL.TimPhanTuThay(_doc, _dauVungQuet, dauMoi);
                ThuTuVungQuetKL.ChuyenId(_thuTuVung, thay);
                if (thay.Count > 0)
                    foreach (var khoa in _dongBoKL.ToArray())
                    {
                        var ids = KhungQuetKL.DoiId(khoa.Ids, thay);
                        if (ids == khoa.Ids) continue;
                        _dongBoKL.Remove(khoa);
                        _dongBoKL.Add((ids, khoa.Ma, khoa.Nguon, khoa.Doan, khoa.Dai, khoa.Dau, khoa.Cuoi));
                    }
            }
            _dauVungQuet = dauMoi;
        }

        bool DaBoKL(DongOngMang r) => _dongBoKL.Contains(KhoaBoKL(r));

        internal IEnumerable<long> IdsDaTinhKL() => _rows.Where(r => !DaBoKL(r)).SelectMany(r => r.Ids);
        internal void BaoKiemKL(string nhan) => _bao.Text = nhan;

        void CapNhatMaDoiChieu()
        {
            foreach (var r in _rows) r.MaDoiChieu = null;
            GanMaDoiChieu(_rows.Where(r => !DaBoKL(r)));
        }

        void Loc()
        {
            if (_chiTiet == null || _canNapBang) return;
            string tim = _tim.Text.Trim();
            var tinh = _rows.Where(r => !DaBoKL(r)).ToList();
            var daBo = _rows.Where(DaBoKL).ToList();
            var khop = tim.Length == 0 ? tinh : tinh.Where(r =>
                CultureInfo.CurrentCulture.CompareInfo.IndexOf(r.Tim, tim, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0).ToList();
            if (_tuyenChon != null && !khop.Any(r => r.KhoaTuyenHien == _tuyenChon)) _tuyenChon = null;
            var hien = _tuyenChon == null ? khop : khop.Where(r => r.KhoaTuyenHien == _tuyenChon);
            var nhom = hien.GroupBy(r => r.KhoaTuyenHien);
            _visible = (_thuTuVung.Count == 0 ? nhom : nhom.OrderByDescending(g =>
                g.Max(r => ThuTuVungQuetKL.CuaDong(_thuTuVung, r.Ids)))).SelectMany(g => g).ToList();
            DungCay(khop);
            var err = _visible.Where(r=>r.CanRasoat).ToList();
            CuaSoKL.XepNhomTuyen(_chiTiet, _visible);
            _canNapDatHang = true;
            _tongHop.ItemsSource = null;
            NapDatHangKhiHien();
            _hienDaBo.Content = $"Hiện dòng đã bỏ ({daBo.Count:N0})";
            CuaSoKL.XepNhomTuyen(_daBo, daBo);
            CuaSoKL.XepNhomTuyen(_canKiem, _hienDaChot.IsChecked == true
                ? _visible.Where(r => r.CanRasoat || r.DaChot != null).ToList() : err);
            _dem.Text = _phamViDaBoc == null && _rows.Count == 0 ? "" :
                $"{tinh.Select(r => r.KhoaTuyenHien).Distinct().Count()} tuyến · {tinh.Count:N0} dòng · {tinh.Count(r => r.CanRasoat):N0} cần kiểm";
            _nutsBang[2].Content = $"Cần kiểm ({err.Count:N0})";
            _xuat.IsEnabled = !_ban && _visible.Count > 0;
            CapNhatTongBang();
            CapNhatNutChot();
        }


        void NapDatHangKhiHien()
        {
            if (!_canNapDatHang || _bangDangXem != 1 || _hienDaBo.IsChecked == true) return;
            _canNapDatHang = false;
            CuaSoKL.XepNhomTuyen(_tongHop, TongTheoTuyen(_visible));
        }

        IEnumerable<DongOngMang> DongBangDangXem()
            => (_hienDaBo.IsChecked == true ? _daBo : _bangDangXem == 1 ? _tongHop
                : _bangDangXem == 2 ? _canKiem : _chiTiet).Items.OfType<DongOngMang>();

        void CapNhatTongBang()
        {
            if (_hangTongBang == null) return;
            bool daLoai = _hienDaBo.IsChecked == true;
            var rows = DongBangDangXem();
            _hangTongBang.Visibility = rows.Any() ? Visibility.Visible : Visibility.Collapsed;
            _nhanTongBang.Text = daLoai ? "Tổng đã loại" : "Tổng cộng";
            _tongBang.Text = MoTaTong(rows);
        }

        static string MoTaTong(IEnumerable<DongOngMang> rows)
        {
            double? dai = null, phuKien = null, thietBi = null, moiNoi = null, cachNhiet = null;
            int phuKienBoc = 0, thieuDienTich = 0;
            foreach (var r in rows)
            {
                if (r.SL is double sl)
                {
                    switch (r.Dvt)
                    {
                        case "m": dai = (dai ?? 0) + sl; break;
                        case "cái" when r.Ma == "THIẾT BỊ": thietBi = (thietBi ?? 0) + sl; break;
                        case "cái": phuKien = (phuKien ?? 0) + sl; break;
                        case "vị trí": moiNoi = (moiNoi ?? 0) + sl; break;
                    }
                }
                if (r.DienTichCachNhiet is double dt)
                    cachNhiet = (cachNhiet ?? 0) + dt;
                else if (!string.IsNullOrWhiteSpace(r.LopCachNhiet))
                    thieuDienTich++;
                phuKienBoc += r.SoPhuKienBoc ?? 0;
            }

            string Hien(string ten, double? giaTri, string donVi) => giaTri.HasValue
                ? ten + " " + giaTri.Value.ToString("#,0.###", CultureInfo.CurrentCulture) + " " + donVi : null;
            return string.Join("   ·   ", new[]
            {
                Hien("Chiều dài", dai, "m"),
                Hien("Phụ kiện", phuKien, "cái"),
                Hien("Thiết bị", thietBi, "cái"),
                Hien("Mối nối", moiNoi, "vị trí"),
                Hien("Cách nhiệt", cachNhiet, "m²"),
                phuKienBoc > 0 ? Hien("Phụ kiện bọc", phuKienBoc, "cái") : null,
                thieuDienTich > 0 ? $"{thieuDienTich:N0} dòng bọc thiếu diện tích" : null
            }.Where(s => s != null));
        }


        void DungCay(IReadOnlyList<DongOngMang> khop)
        {
            var nhom = khop.GroupBy(r => r.KhoaTuyenHien).ToList();
            _demTuyen.Text = $"{nhom.Count}/{_rows.Select(r => r.KhoaTuyenHien).Distinct().Count()} tuyến";
            _cay.Children.Clear();
            if (nhom.Count == 0)
            {
                _cay.Children.Add(Nhan(_rows.Count == 0 ? "Danh sách tuyến sẽ hiện sau khi bốc." : "Không tìm thấy tuyến."));
                return;
            }
            if (_tuyenChon != null) ThemNutTuyen("Hiện cả bảng", null, "");
            foreach (var g in nhom)
                ThemNutTuyen(g.First().NhomTuyen, g.Key, $"{g.Count()} dòng");
        }

        void ThemNutTuyen(string nhan, string tuyen, string chiTiet)
        {
            var nut = Nut(nhan, () => { _tuyenChon = tuyen; Loc(); }, "NutNho");
            nut.HorizontalContentAlignment = HorizontalAlignment.Left;
            nut.Margin = new Thickness(0);
            NutSangKL.Dat(nut, tuyen != null && tuyen == _tuyenChon);
            var than = new StackPanel();
            than.Children.Add(nut);
            if (chiTiet.Length > 0) than.Children.Add(Nhan(chiTiet));
            var the = GiaoDien.The(_m, than, new Thickness(5));
            the.Margin = new Thickness(0, 0, 0, 6);
            _cay.Children.Add(the);
        }

        static (string,string,string,string,string,string,string,string,string,string,string,string) Khoa(DongOngMang r)
            => (r.HeDat, r.PhanDat, r.Ma, r.DienGiai, r.VatLieuDat, r.Dvt, r.MaBOQ??"", r.MaVatLieuDat??"", r.KhuVucDat??"", r.GhiChuDat??"", r.LopCachNhiet??"", CuaSoKL.NhanNhomHe(r.He));

        static void GanMaDoiChieu(IEnumerable<DongOngMang> rows)
        {
            foreach(var r in rows)r.MaDoiChieu=null;
            int i=0;
            foreach(var g in rows.Where(r=>r.DatDuoc).GroupBy(Khoa).OrderBy(g=>g.Key.Item1).ThenBy(g=>g.Key.Item2).ThenBy(g=>g.Key.Item4))
            {
                string ma="VT-"+(++i).ToString("D4",CultureInfo.InvariantCulture);
                foreach(var r in g)r.MaDoiChieu=ma;
            }
        }

        internal static List<DongOngMang> Tong(IEnumerable<DongOngMang> rows) => TongChung(rows, false);
        static List<DongOngMang> TongTheoTuyen(IEnumerable<DongOngMang> rows) => TongChung(rows, true);

        static List<DongOngMang> TongChung(IEnumerable<DongOngMang> rows, bool theoTuyen)
        {
            return rows.Where(r => r.DatDuoc)
                .GroupBy(r => (QuyCach: Khoa(r), Dau: theoTuyen ? r.NhomDauTuyen : null,
                    Tuyen: theoTuyen ? r.NhomTuyen : null))
                .OrderBy(g => g.Key.QuyCach.Item1).ThenBy(g => g.Key.QuyCach.Item2)
                .ThenBy(g => g.Key.QuyCach.Item4).Select((g,i)=>
            {
                var r = g.First();
                return new DongOngMang
                {
                    Stt = i+1, Ma = r.Ma, DienGiai = r.DienGiai, Nhom = r.Nhom,
                    VatLieuDat = r.VatLieuDat, Dvt = r.Dvt, SL = g.Sum(x=>x.SL), He = r.He, HeDat=r.HeDat, MaBOQ=r.MaBOQ,
                    MaVatLieuDat=r.MaVatLieuDat,KhuVucDat=r.KhuVucDat,GhiChuDat=r.GhiChuDat,MaDoiChieu=r.MaDoiChieu,
                    TenNguonRevit=DocMangKL.NoiTenRevit(g.Select(x=>x.TenRevit)),
                    DauTuyen = theoTuyen ? r.DauTuyen : null, Tuyen = theoTuyen ? r.Tuyen : null,
                    TuyenDaiDien = theoTuyen ? r.TuyenDaiDien : null,
                    LopCachNhiet=r.LopCachNhiet,
                    Ids = g.SelectMany(x => x.Ids ?? Enumerable.Empty<long>()).Distinct().ToList(),
                    DienTichCachNhiet=g.Any(x => x.DienTichCachNhiet.HasValue) ? g.Sum(x => x.DienTichCachNhiet) : null,
                    SoPhuKienBoc=g.Any(x => x.SoPhuKienBoc.HasValue) ? g.Sum(x => x.SoPhuKienBoc) : null
                };
            }).ToList();
        }

        void TimRevit() => _host.TimTuRevit();

        internal IEnumerable<long> IdTrongBang() => _rows.SelectMany(r => r.Ids);

        bool _dangTimRevit;

        internal void HienTuRevit(HashSet<long> ids, bool chuyenHe)
        {
            var khop = _rows.Where(r => r.Ids.Any(ids.Contains)).ToList();
            bool laMang = _heMenu == MenuHeBocKL.Mang;
            if (chuyenHe && khop.Count > 0) _bangDangXem = 0;
            if (_bangDangXem == 1 && _hienDaBo.IsChecked != true &&
                (!laMang || khop.Any(r => r.DatDuoc && !DaBoKL(r))))
            {
                TimNhomDatHang(khop);
                return;
            }
            var row = khop.FirstOrDefault(r => !DaBoKL(r));
            if (row == null && khop.Count > 0)
            {
                row = khop[0];
                _hienDaBo.IsChecked = true;
                ChonDongTuRevit(_daBo, row, laMang);
                _bao.Text = "Dòng đã loại khỏi KL · Bấm Khôi phục KL để đưa dòng trở lại bảng.";
                return;
            }
            if (row == null)
            {
                _bao.Text = laMang ? "Phần chọn chưa có trong bảng Hệ điện." :
                    "Phần chọn chưa có trong bảng KL hiện tại.";
                CuaSoKL.BaoKhongCoKL(_bao.Text);
                return;
            }
            _tuyenChon = row.KhoaTuyenHien;
            if (_tim.Text.Length == 0) Loc();
            else _tim.Clear();
            _hienDaBo.IsChecked = false;
            _bangDangXem = 0;
            DanhDauBang();
            ChonDongTuRevit(_chiTiet, row, laMang);
            if (laMang) _bao.Text = $"{MenuHeBocKL.NhanHe(row.HeDat)} · {row.TuyenHien} · STT {row.Stt}";
        }

        void ChonDongTuRevit(DataGrid bang, DongOngMang row, bool giuLuaChon)
        {
            _dangTimRevit = giuLuaChon;
            try
            {
                bang.SelectedItem = row;
                bang.ScrollIntoView(row);
            }
            finally { _dangTimRevit = false; }
        }

        void TimNhomDatHang(List<DongOngMang> khop)
        {
            var khoa = khop.Where(r => r.DatDuoc && !DaBoKL(r))
                .Select(r => (Khoa(r), r.NhomDauTuyen, r.NhomTuyen)).ToHashSet();
            var nhom = _tongHop.Items.OfType<DongOngMang>().FirstOrDefault(r => khoa.Contains((Khoa(r), r.NhomDauTuyen, r.NhomTuyen)));
            if (nhom == null && khoa.Count > 0 && (_tuyenChon != null || _tim.Text.Length > 0))
            {
                _tuyenChon = null;
                if (_tim.Text.Length > 0) _tim.Clear();
                else Loc();
                nhom = _tongHop.Items.OfType<DongOngMang>().FirstOrDefault(r => khoa.Contains((Khoa(r), r.NhomDauTuyen, r.NhomTuyen)));
            }
            if (nhom == null)
            {
                _tongHop.SelectedItem = null;
                _bao.Text = khop.Any(r => r.CanRasoat && !DaBoKL(r)) ? "Phần chọn nằm trong Cần kiểm."
                    : khop.Any(DaBoKL) ? "Dòng đã loại khỏi KL."
                    : "Phần chọn chưa có quy cách trong bảng Đặt hàng.";
                CuaSoKL.BaoKhongCoKL(_bao.Text);
                return;
            }
            ChonDongTuRevit(_tongHop, nhom, giuLuaChon: true);
            _bao.Text = $"Đặt hàng · STT {nhom.Stt} · {nhom.DienGiai}";
        }

        void Zoom(DongOngMang r)
        {
            if (_ban || _dangTimRevit || r?.Ids?.Count is null || r.Ids.Count == 0) return;
            long luot = ++_luotZoom;
            _bao.Text = $"STT {r.Stt} · {r.Tuyen} · Đang định vị…";
            void Goi()
            {
                if (luot != _luotZoom || !_host.DangHien(this)) return;
                if (!ViecRevitKL.Yeu(app =>
                {
                    if (luot != _luotZoom || !_host.DangHien(this)) return;
                    try
                    {
                        var ui=app.ActiveUIDocument;
                        string t=XemKLBaChieu.DangXem(ui) ?
                            XemKLBaChieu.Hien(ui,_doc,r.Ids,VungChe(),r.Dau,r.Cuoi) :
                            ChonPhanTu.ChonVaZoom(ui,_doc,r.Ids,VungChe(),r.Dau,r.Cuoi);
                        _bao.Text=$"STT {r.Stt} · {t}";
                    }
                    catch (Exception ex) { _bao.Text = "Lỗi định vị · " + ex.Message; }
                }))
                {
                    var hen = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
                    hen.Tick += (s,e) => { hen.Stop(); if (luot == _luotZoom && _host.DangHien(this)) Goi(); };
                    hen.Start();
                }
            }
            Goi();
        }

        internal void DoiXem3D(bool ve)
        {
            if(_ban)return;
            var r = (_hienDaBo.IsChecked == true ? _daBo.SelectedItem :
                _bangDangXem == 1 ? _tongHop.SelectedItem : _bangDangXem == 2 ? _canKiem.SelectedItem : _chiTiet.SelectedItem) as DongOngMang;
            if(!ve && (r?.Ids==null||r.Ids.Count==0))
            {
                _bao.Text="Chọn một dòng KL rồi bấm Xem 3D.";
                return;
            }
            _luotZoom++;
            var q=++_luotNut3D;
            var che=VungChe();
            _bao.Text=ve?"Đang về view trước…":"Đang mở 3D…";
            if(!XemKLBaChieu.Yeu(app =>
            {
                if(q!=_luotNut3D||!_host.DangHien(this))return;
                try {_bao.Text=ve?XemKLBaChieu.VeViewTruoc(app.ActiveUIDocument,_doc):
                    XemKLBaChieu.Hien(app.ActiveUIDocument,_doc,r.Ids,che,r.Dau,r.Cuoi);}
                catch(Exception ex){_bao.Text=ex.Message;}
            }))_bao.Text="Revit chưa sẵn sàng chuyển view. Bấm lại sau khi lệnh hiện tại kết thúc.";
        }

        int[] VungChe() => _host.VungCheCuaSo();

        async void ChonXuat()
        {
            if (_ban || _visible.Count == 0) return;
            var save = new Microsoft.Win32.SaveFileDialog { Title = "Lưu bảng KL ống, thang cáp và máng cáp",
                Filter = "Excel (*.xlsx)|*.xlsx", DefaultExt = ".xlsx", FileName = "KL_ong_va_thang_mang", AddExtension = true };
            save.OverwritePrompt = false;
            while (save.ShowDialog(_host) == true)
            {
                if (!System.IO.File.Exists(save.FileName))
                {
                    await Xuat(save.FileName);
                    return;
                }
                System.Windows.MessageBox.Show(_host, "Đã có báo cáo cùng tên. Hãy chọn tên tệp khác.", "X-MEP");
            }
        }

        internal async Task Xuat(string tep)
        {
            KhoaGiaoDien(true);
            Bao(0, "Đang chuẩn bị xuất Excel…");
            var ds = _visible.ToList();
            var tong = Tong(ds);
            try
            {
                await Task.Run(() => ExcelKLOngMang.Ghi(tep, ds, tong, (p,t) => _host.Dispatcher.Invoke(() => Bao(p,t))));
                Bao(100, $"Đã lưu {ds.Count:N0} dòng · {tep}");
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(tep) { UseShellExecute = true }); }
                catch (Exception ex) { _bao.Text += " · Mở Excel thủ công (" + ex.Message + ")"; }
            }
            catch (Exception ex) { _bao.Text = "Lỗi xuất Excel · " + ex.Message; }
            finally { KhoaGiaoDien(false); }
        }
    }
}
