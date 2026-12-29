using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Autodesk.Revit.UI;
using XMEP.Core.KetQua;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;
using Grid = System.Windows.Controls.Grid;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;

namespace XMEP.Revit.Lenh
{
    /// <summary>Việc của hộp thoại 2 vùng (anh 21/11: một nút, trên đỉnh 2 vùng Đổi kiểu | Chia đốt). PUBLIC vì XmlSerializer.</summary>
    public enum ViecOngGio { DoiKieu = 0, ChiaDot = 1, ChiaMEP = 2 }

    /// <summary>Chế độ chạy (nhớ lần trước, cấp người dùng). PUBLIC vì XmlSerializer (CaiDat) chỉ ghi được kiểu public.</summary>
    public sealed class TuyChonDoiKieu
    {
        /// <summary>Vùng anh chọn ở đỉnh hộp thoại.</summary>
        public ViecOngGio Viec { get; set; } = ViecOngGio.DoiKieu;

        /// <summary>true = mọi ống gió chữ nhật + phụ kiện đang hiện trong view đang mở; false = tự chọn (đang chọn / quét chọn).</summary>
        public bool CaView { get; set; }

        /// <summary>Đổi kiểu: đổi cả cút / tê / côn / thập / mặt bích cho đúng kiểu nối (anh 21/11: quên đổi type → phụ kiện sai theo).</summary>
        public bool DoiPhuKien { get; set; } = true;

        /// <summary>Chia đốt: phần dư nằm ở ĐẦU chia (nối tiếp đợt trước) thay vì ở cuối.</summary>
        public bool DuODau { get; set; }

        /// <summary>Bỏ từ 21/11 20:40 (anh: chia không đổi type, chia theo kích thước trong bảng); giữ để đọc tuỳ chọn cũ, lệnh không dùng.</summary>
        public bool DoiKieuTruoc { get; set; }

        /// <summary>Chia đốt: đoạn dư nhỏ hơn số này (mm) → cộng đốt bên rồi chia đều (anh chốt 300; anh 21/11: "thêm 1 ô L nhỏ nhất").</summary>
        public double LNhoNhat { get; set; } = 300;
        public LoaiChiaMEP LoaiChia { get; set; }
        public int DaiDoanMm { get; set; } = 3000;
        public bool DungDauNong { get; set; } = true;
        public long PhuKienMangId { get; set; }
    }

    /// <summary>
    /// Hộp thoại MỘT nút cho ống gió theo bảng kiểu nối (anh 21/11: "trên đỉnh có 2 vùng, 1 vùng đổi kiểu, 1 vùng chia ống; bấm vùng nào
    /// thì hiện phạm vi công việc vùng đó"):
    ///  - đỉnh: 2 thẻ vùng Đổi kiểu ống | Chia đốt (thẻ đang chọn sáng + viền màu trạng thái, chữ phụ là trạng thái / số dự kiến);
    ///  - giữa: MỘT bảng kiểu nối dùng chung — vùng Đổi kiểu hiện Duct Type, vùng Chia đốt hiện Dài đốt; sửa ở đâu cũng lưu chung;
    ///  - vùng Chia đốt thêm một hàng: L nhỏ nhất · Dư ở cuối / đầu (chia theo kích thước trong bảng, bỏ qua type ống). Không hiện chi tiết từng đốt — bảng đã quy định
    ///    dài đốt theo cỡ, tool tự tính (anh 21/11: "cái này không thể hiện bên ngoài, để tool tự hiểu");
    ///  - chân: Cả view | Tự chọn (+ Đổi cả phụ kiện ở vùng Đổi kiểu) + Huỷ / Chạy.
    /// Nền "A + B": ánh cực quang tràn mềm, màu theo trạng thái bảng (xanh ngọc sẵn sàng · hổ phách cần sửa · hồng đỏ lỗi chặn).
    /// Enter = chạy (Enter trong ô mốc / dài đốt chỉ ghi ô), Esc = huỷ.
    /// </summary>
    internal sealed class CuaSoChayDoiKieu : Window
    {
        /// <summary>Cỡ thiết kế (DIP): rộng cố định, cao điển hình (cao thật theo nội dung) — để tính tỷ lệ cân đối theo màn hình.</summary>
        internal const double RongThietKe = 820, CaoThietKe = 720;

        public const string KhoaTuyChon = "DoiKieuOng.TuyChon";
        const string KhChay = "";
        const double LNhoNhatMin = 50, LNhoNhatMax = 2000;

        readonly BangMau _m;
        readonly BangKieuNoiSua _bang;
        readonly RadioButton _caView, _tuChon, _duCuoi, _duDau;
        readonly CheckBox _phuKien;
        readonly TextBox _oLNhoNhat;
        readonly Border _theDoi, _theChia, _theMEP;
        readonly TextBlock _phuDoi, _phuChia, _phuMEP, _chuChay;
        readonly FrameworkElement _trangMEP;
        ComboBox _loaiMEP, _noiMang;
        TextBox _daiMEP;
        CheckBox _dauNong;
        TextBlock _baoMEP;
        readonly StackPanel _hangChia;
        /// <summary>Thân cuộn (bảng kiểu nối + hàng Chia đốt) — đỉnh và chân nằm ngoài, luôn thấy.</summary>
        readonly ScrollViewer _cuonThan;
        readonly Button _nutChay;
        readonly Func<BangKieuOng, string> _luuDuAn;
        readonly Func<TuyChonDoiKieu, BangKieuOng, XemTruocChia> _xemTruoc;
        readonly DispatcherTimer _hen;
        /// <summary>Nguồn bảng chưa phải bảng đã lưu của dự án (mặc định / v1 / tệp hỏng) → bấm chạy phải lưu.</summary>
        readonly bool _canLuu;
        readonly GradientStop[] _tam = new GradientStop[3], _bien = new GradientStop[3], _vien = new GradientStop[3];
        ViecOngGio _viec;
        XemTruocChia _xem;
        bool _daVe;
        string _loiL;

        /// <summary>Kết quả: null = Huỷ.</summary>
        public TuyChonDoiKieu KetQua { get; private set; }

        /// <param name="nguon">Bảng kiểu nối của dự án (NguonBangKieuOng.Doc).</param>
        /// <param name="luuDuAn">Lưu bảng cho dự án (trả đường dẫn tệp) — gọi khi bấm chạy mà bảng đã sửa / chưa phải bảng dự án.</param>
        /// <param name="luuMacDinh">Lưu bảng làm mặc định mọi dự án (nút trong "⋯").</param>
        /// <param name="xemTruoc">Số dự kiến vùng Chia đốt (tuỳ chọn đang chọn, bảng) — chỉ đọc mô hình; null = không có số dự kiến.</param>
        public CuaSoChayDoiKieu(TuyChonDoiKieu cu, int soDangChon, string tenView, NguonBangKieuOng.KetQua nguon, List<string> types, List<string> bich,
                                Func<BangKieuOng, string> luuDuAn, Func<BangKieuOng, string> luuMacDinh, BangMau mau = null,
                                Func<TuyChonDoiKieu, BangKieuOng, XemTruocChia> xemTruoc = null,
                                IReadOnlyList<(long Id, string Ten)> noiMang = null)
        {
            _m = mau ?? BangMau.TheoRevit();
            _luuDuAn = luuDuAn;
            _xemTruoc = xemTruoc;
            _canLuu = nguon == null || nguon.Hong != null || !nguon.LaDuAn;
            Title = "X-MEP – Đổi kiểu và chia đoạn MEP";
            Width = RongThietKe; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            GiaoDien.ApDung(this, _m);
            Background = _m.NenThan;

            var ghiDau = new List<string>();
            if (nguon?.Hong != null) ghiDau.Add("Tệp bảng hỏng (" + nguon.Hong + ") — đang hiện bảng mặc định X-MEP; bấm chạy sẽ lưu đè.");
            else if (nguon != null && !nguon.LaDuAn) ghiDau.Add("Chưa lưu cho dự án này (đang lấy " + (nguon.LaV1 ? "bảng XMep v1" : nguon.Nguon) + ") — bấm chạy sẽ lưu.");
            if (nguon?.LoiV1 != null) ghiDau.Add("Bảng XMep v1 không đọc được: " + nguon.LoiV1);
            _bang = new BangKieuNoiSua(this, _m, nguon?.Bang ?? BangKieuOng.MacDinh(), types, bich, luuMacDinh, ghiDau, tuGoiY: _canLuu);

            // ---- đỉnh: 2 thẻ vùng + nút đóng ----
            var dau = new DockPanel { Margin = new Thickness(24, 18, 24, 16) };
            var dong = GiaoDien.NutKhung(this, GiaoDien.KhDong, "Đóng (Esc)", Close);
            dong.VerticalAlignment = VerticalAlignment.Top;
            dong.Margin = new Thickness(0, -6, -8, 0);
            DockPanel.SetDock(dong, Dock.Right);
            dau.Children.Add(dong);
            var tiLe = GiaoDien.NutTiLe(this);
            tiLe.VerticalAlignment = VerticalAlignment.Top;
            tiLe.Margin = new Thickness(10, -6, 0, 0);
            DockPanel.SetDock(tiLe, Dock.Right);
            dau.Children.Add(tiLe);
            var vung = new Grid();
            vung.ColumnDefinitions.Add(new ColumnDefinition());
            vung.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            vung.ColumnDefinitions.Add(new ColumnDefinition());
            vung.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            vung.ColumnDefinitions.Add(new ColumnDefinition());
            _theDoi = TheVung("hvac_noi_tdc", "Đổi kiểu ống gió", "Đổi Duct Type + phụ kiện theo bảng (C / TDC / V theo cạnh lớn)", out _phuDoi);
            _theChia = TheVung("hvac_dim", "Chia đốt ống gió", "Chia tuyến ống thẳng theo dài đốt của bảng, chèn mặt bích đúng kiểu", out _phuChia);
            _theDoi.MouseLeftButtonUp += (s, e) => AnToan(() => ChonVung(ViecOngGio.DoiKieu));
            _theChia.MouseLeftButtonUp += (s, e) => AnToan(() => ChonVung(ViecOngGio.ChiaDot));
            _theMEP = TheVung("hvac_dim", "Chia Pipe / máng", "Chia đoạn và gắn mối nối trong Revit", out _phuMEP);
            _theMEP.MouseLeftButtonUp += (s, e) => AnToan(() => ChonVung(ViecOngGio.ChiaMEP));
            Grid.SetColumn(_theChia, 2);
            Grid.SetColumn(_theMEP, 4);
            vung.Children.Add(_theDoi);
            vung.Children.Add(_theChia);
            vung.Children.Add(_theMEP);
            dau.Children.Add(vung);

            // ---- hàng riêng vùng Chia đốt: L nhỏ nhất · Dư ở cuối / đầu (anh 21/11: chia theo kích thước trong bảng, bỏ qua type ống) ----
            _hangChia = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 14, 0, 0) };
            var nhanL = GiaoDien.Chu("L nhỏ nhất", 13, _m.Chu, xuongDong: false);
            nhanL.VerticalAlignment = VerticalAlignment.Center;
            nhanL.Margin = new Thickness(0, 0, 8, 0);
            _hangChia.Children.Add(nhanL);
            _oLNhoNhat = new TextBox
            {
                Text = So(cu?.LNhoNhat > 0 ? cu.LNhoNhat : 300), Width = 64, FontSize = 12.5, HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Đoạn dư nhỏ hơn số này → cộng đốt bên rồi chia đều (vd 1110 + 70 → 590 + 590). Áp cả ống đứng.",
            };
            _oLNhoNhat.LostKeyboardFocus += (s, e) => AnToan(DocLNhoNhat);
            _oLNhoNhat.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; AnToan(DocLNhoNhat); } };
            _hangChia.Children.Add(_oLNhoNhat);
            var mm = GiaoDien.Chu("mm", 12.5, _m.ChuMo, xuongDong: false);
            mm.VerticalAlignment = VerticalAlignment.Center;
            mm.Margin = new Thickness(6, 0, 18, 0);
            _hangChia.Children.Add(mm);
            _duCuoi = Doan("Dư ở cuối", "duOngGio", "Đốt đủ dài từ đầu chia (ống ngang: phía máy; ống đứng: từ dưới lên), phần dư ở cuối tuyến");
            _duDau = Doan("Dư ở đầu", "duOngGio", "Phần dư nằm ở đầu tuyến — khi nối tiếp đợt trước");
            (cu?.DuODau == true ? _duDau : _duCuoi).IsChecked = true;
            _hangChia.Children.Add(KhungDoan(_duCuoi, _duDau));

            // ---- chân: phạm vi (+ Đổi cả phụ kiện) | Huỷ + Chạy ----
            var duoi = new DockPanel { Margin = new Thickness(24, 18, 24, 20) };
            var phai = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var huy = GiaoDien.Nut(this, "Huỷ");
            huy.Click += (s, e) => Close();
            _nutChay = new Button { Style = (Style)FindResource("NutRuc"), Margin = new Thickness(8, 0, 0, 0) };
            var spChay = new StackPanel { Orientation = Orientation.Horizontal };
            spChay.Children.Add(new TextBlock { Text = KhChay, FontFamily = GiaoDien.ChuKyHieu, FontSize = 11, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            _chuChay = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            spChay.Children.Add(_chuChay);
            _nutChay.Content = spChay;
            _nutChay.Click += (s, e) => AnToan(Chay);
            phai.Children.Add(huy);
            phai.Children.Add(_nutChay);
            DockPanel.SetDock(phai, Dock.Right);
            duoi.Children.Add(phai);

            var trai = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _caView = Doan("Cả view", "phamViOngGio", "Mọi ống gió chữ nhật (+ phụ kiện) đang hiện trong view \"" + tenView + "\"");
            _tuChon = Doan(soDangChon > 0 ? "Tự chọn · " + soDangChon : "Tự chọn", "phamViOngGio",
                soDangChon > 0 ? "Dùng " + soDangChon + " phần tử đang chọn" : "Quét chọn sau khi bấm chạy");
            trai.Children.Add(KhungDoan(_caView, _tuChon));
            // mặc định: đang chọn sẵn → Tự chọn; còn lại theo lần trước
            if (soDangChon > 0 || !(cu?.CaView ?? false)) _tuChon.IsChecked = true; else _caView.IsChecked = true;
            _phuKien = new CheckBox
            {
                Content = "Đổi cả phụ kiện", IsChecked = cu?.DoiPhuKien ?? true, Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Cút, tê, côn, thập, mặt bích: xét theo cạnh lớn của chính nó, lấy đúng loại trong Routing Preferences của Duct Type kiểu đó;"
                          + " mặt bích theo cột Mặt bích. Giữ nguyên kết nối.",
            };
            trai.Children.Add(_phuKien);
            duoi.Children.Add(trai);

            // 3 hàng như hộp Đặt giá đỡ: đỉnh (thẻ vùng) | THÂN CUỘN (bảng kiểu nối + hàng Chia đốt) | chân cố định. Bảng nhiều dòng / dòng báo dài
            // trên màn nhỏ hoặc tỷ lệ chọn tay lớn: cửa sổ chạm MaxHeight (vùng làm việc) thì thân cuộn — hàng Cả view / Tự chọn và Huỷ / Chạy luôn
            // thấy (soát 23/11 #23: StackPanel không cuộn → chân bị cắt mất)
            var than = new StackPanel { Margin = new Thickness(24, 0, 24, 0) };
            than.Children.Add(_bang.Goc);
            than.Children.Add(_hangChia);
            _trangMEP = TaoTrangMEP(cu, noiMang);
            than.Children.Add(_trangMEP);
            _cuonThan = new ScrollViewer
            {
                Content = than, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
            };

            // ---- nền A + B: đốm cực quang tràn từ trên xuống, màu theo trạng thái bảng; viền chuyển sắc cùng màu ----
            var anh = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
            anh.Children.Add(Dom(0, 470, -180, -270, 44, 26, 6.4));
            anh.Children.Add(Dom(1, 520, 170, -310, -36, 30, 7.6));
            anh.Children.Add(Dom(2, 520, 440, -280, 30, -24, 8.4));
            var vb = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            for (int i = 0; i < 3; i++) { _vien[i] = new GradientStop(Colors.Transparent, i / 2.0); vb.GradientStops.Add(_vien[i]); }
            var vien = new Border { BorderThickness = new Thickness(1), BorderBrush = vb, IsHitTestVisible = false };

            var goc = new Grid { ClipToBounds = true };
            goc.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            goc.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            goc.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRowSpan(anh, 3);
            Grid.SetRowSpan(vien, 3);
            Grid.SetRow(dau, 0);
            Grid.SetRow(_cuonThan, 1);
            Grid.SetRow(duoi, 2);
            goc.Children.Add(anh);
            goc.Children.Add(dau);
            goc.Children.Add(_cuonThan);
            goc.Children.Add(duoi);
            goc.Children.Add(vien);
            Content = goc;
            GiaoDien.KhungMem(this, goc);

            // số dự kiến chia đốt: tính lại sau 250 ms khi đổi bảng / phạm vi / tuỳ chọn (không tính lại theo từng phím)
            _hen = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _hen.Tick += (s, e) => { _hen.Stop(); AnToan(TinhXemTruoc); };
            RoutedEventHandler doiTuyChon = (s, e) => { if (_viec == ViecOngGio.ChiaDot) HenTinh(); };
            foreach (var r in new[] { _caView, _tuChon, _duCuoi, _duDau }) r.Checked += doiTuyChon;
            _bang.DaDoi += () => { VeTrangThai(); if (_viec == ViecOngGio.ChiaDot) HenTinh(); };

            ChonVung(cu?.Viec ?? ViecOngGio.DoiKieu);
            KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; Close(); }
                else if (e.Key == Key.Enter) { e.Handled = true; AnToan(Chay); }
            };
            Closed += (s, e) => _hen.Stop();
        }

        FrameworkElement TaoTrangMEP(TuyChonDoiKieu cu, IReadOnlyList<(long Id, string Ten)> noiMang)
        {
            var trang = new StackPanel { Margin = new Thickness(2, 0, 2, 0) };
            var dong = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            void Nhan(string text)
            {
                var t = GiaoDien.Chu(text, 13, _m.ChuPhu, xuongDong: false);
                t.Margin = new Thickness(0, 0, 8, 0);
                t.VerticalAlignment = VerticalAlignment.Center;
                dong.Children.Add(t);
            }
            Nhan("Đối tượng");
            _loaiMEP = new ComboBox { Width = 174, Margin = new Thickness(0, 0, 20, 0),
                ItemsSource = Enum.GetValues(typeof(LoaiChiaMEP)).Cast<LoaiChiaMEP>().Select(ChiaDoanMEP.TenLoai).ToArray(),
                SelectedIndex = (int)(cu?.LoaiChia ?? LoaiChiaMEP.Upvc) };
            dong.Children.Add(_loaiMEP);
            Nhan("Dài đoạn L");
            _daiMEP = new TextBox { Width = 82,
                Text = (cu?.DaiDoanMm ?? 3000).ToString(CultureInfo.InvariantCulture),
                VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0) };
            dong.Children.Add(_daiMEP);
            Nhan("mm");
            trang.Children.Add(dong);
            _dauNong = new CheckBox
            {
                Content = "Dùng đầu nong khi hai đoạn đủ L",
                IsChecked = cu?.DungDauNong ?? true, Margin = new Thickness(0, 0, 0, 8),
                ToolTip = "Các mối còn lại đặt phụ kiện nối theo Routing Preferences của Pipe Type."
            };
            trang.Children.Add(_dauNong);
            var mang = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var nhanNoi = GiaoDien.Chu("Phụ kiện nối máng", 13, _m.ChuPhu);
            nhanNoi.Margin = new Thickness(0, 0, 10, 0);
            nhanNoi.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(nhanNoi, Dock.Left);
            mang.Children.Add(nhanNoi);
            _noiMang = new ComboBox { MinWidth = 240 };
            _noiMang.Items.Add(new ComboBoxItem { Content = "Theo type máng trong Revit", Tag = 0L });
            foreach (var noi in noiMang ?? Array.Empty<(long Id, string Ten)>())
                _noiMang.Items.Add(new ComboBoxItem { Content = noi.Ten, Tag = noi.Id });
            _noiMang.SelectedItem = _noiMang.Items.OfType<ComboBoxItem>().FirstOrDefault(x => Equals(x.Tag, cu?.PhuKienMangId))
                ?? _noiMang.Items[0];
            mang.Children.Add(_noiMang);
            trang.Children.Add(mang);
            var ghi = GiaoDien.Chu("", 12.5, _m.ChuPhu);
            trang.Children.Add(ghi);
            _baoMEP = GiaoDien.Chu("", 12.5, _m.TheoMuc(Muc.KhongLam).chu);
            trang.Children.Add(_baoMEP);
            void CapNhat()
            {
                var loai = (LoaiChiaMEP)_loaiMEP.SelectedIndex;
                _dauNong.Visibility = loai == LoaiChiaMEP.Upvc ? Visibility.Visible : Visibility.Collapsed;
                mang.Visibility = loai == LoaiChiaMEP.MangCap ? Visibility.Visible : Visibility.Collapsed;
                ghi.Text = loai == LoaiChiaMEP.MangCap
                    ? "Chia máng thật và đặt phụ kiện nối. Chọn family nối nếu type chưa có sẵn."
                    : "Chia Pipe thật. Mối cần phụ kiện dùng quy tắc định tuyến của Pipe Type.";
                _baoMEP.Text = "";
            }
            _loaiMEP.SelectionChanged += (s, e) => CapNhat();
            _daiMEP.TextChanged += (s, e) => _baoMEP.Text = "";
            CapNhat();
            return GiaoDien.The(_m, trang, new Thickness(16));
        }

        static string So(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        RadioButton Doan(string chu, string nhom, string goiY)
            => new RadioButton { Content = chu, GroupName = nhom, Style = (Style)FindResource("Doan"), ToolTip = goiY };

        Border KhungDoan(RadioButton a, RadioButton b)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(a);
            sp.Children.Add(b);
            return new Border
            {
                CornerRadius = new CornerRadius(16), Padding = new Thickness(2), BorderThickness = new Thickness(1), BorderBrush = _m.VienMem, Child = sp,
                Background = new SolidColorBrush(_m.Toi ? Color.FromArgb(0x14, 255, 255, 255) : Color.FromArgb(0xC0, 255, 255, 255)),
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        /// <summary>Thẻ vùng ở đỉnh: ảnh lệnh + tên + chữ phụ (trạng thái khi đang chọn, mô tả ngắn khi không).</summary>
        Border TheVung(string icon, string ten, string goiY, out TextBlock phu)
        {
            var oAnh = new Border
            {
                Width = 44, Height = 44, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(_m.Toi ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(200, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(_m.Toi ? Color.FromArgb(44, 255, 255, 255) : Colors.White), BorderThickness = new Thickness(1),
            };
            GiaoDien.DatAnh(oAnh, BieuTuong.Nap(icon + "_tooltip"), GiaoDien.KhBang, _m);
            var dp = new DockPanel();
            DockPanel.SetDock(oAnh, Dock.Left);
            dp.Children.Add(oAnh);
            var cot = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            cot.Children.Add(GiaoDien.Chu(ten, 16, _m.Chu, dam: true, xuongDong: false));
            phu = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            cot.Children.Add(phu);
            dp.Children.Add(cot);
            var the = new Border
            {
                CornerRadius = new CornerRadius(18), Padding = new Thickness(12, 10, 14, 10), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand,
                Child = dp, ToolTip = goiY, Background = Brushes.Transparent,
            };
            // thẻ nằm một phần trong dải 44 px kéo cửa sổ (WindowChrome) → phải bật bấm trong dải đó, không thì nửa trên thẻ không bấm được (anh 21/11)
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(the, true);
            return the;
        }

        /// <summary>Bộ thử: cả 2 thẻ vùng bấm được trên toàn thẻ (kể cả phần nằm trong dải kéo cửa sổ).</summary>
        internal bool HaiTheBamDuocCaThe
            => System.Linq.Enumerable.All(new[] { _theDoi, _theChia }, t => System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(t) && t.Background != null);

        void ChonVung(ViecOngGio v)
        {
            _viec = v;
            bool chia = v == ViecOngGio.ChiaDot;
            bool mep = v == ViecOngGio.ChiaMEP;
            _bang.CheDoChia = chia;
            _bang.Goc.Visibility = mep ? Visibility.Collapsed : Visibility.Visible;
            _trangMEP.Visibility = mep ? Visibility.Visible : Visibility.Collapsed;
            _hangChia.Visibility = chia ? Visibility.Visible : Visibility.Collapsed;
            _phuKien.Visibility = v == ViecOngGio.DoiKieu ? Visibility.Visible : Visibility.Collapsed;
            _nutChay.ToolTip = mep ? "Chia đoạn và nối trong Revit. Một lần chạy là một bước Undo." : chia
                ? "Lưu bảng (nếu đã sửa) rồi chia các tuyến ống thẳng theo dài đốt, chèn mặt bích đúng kiểu. Một lần chạy = một bước Undo. (Enter)"
                : "Lưu bảng kiểu nối cho dự án (nếu đã sửa) rồi đổi ống + phụ kiện. Một lần chạy = một bước Undo. (Enter)";
            if (chia && _xem == null) TinhXemTruoc();
            VeTrangThai();
        }

        void HenTinh()
        {
            _hen.Stop();
            _hen.Start();
        }

        /// <summary>Đọc ô L nhỏ nhất; sai → ô đỏ + câu ngắn, chặn chạy.</summary>
        double? DocLNhoNhatSo()
        {
            if (!BangKieuNoiSua.DocSo(_oLNhoNhat.Text, out var v) || v < LNhoNhatMin || v > LNhoNhatMax) return null;
            return v;
        }

        void DocLNhoNhat()
        {
            var v = DocLNhoNhatSo();
            _loiL = v == null ? "L nhỏ nhất phải từ " + So(LNhoNhatMin) + " tới " + So(LNhoNhatMax) + " mm" : null;
            if (v != null && _oLNhoNhat.Text != So(v.Value)) _oLNhoNhat.Text = So(v.Value);
            var (nen, chu, vach) = _m.TheoMuc(Muc.KhongLam);
            if (_loiL != null) { _oLNhoNhat.Background = nen; _oLNhoNhat.BorderBrush = vach; _oLNhoNhat.Foreground = chu; }
            else { _oLNhoNhat.ClearValue(Control.BackgroundProperty); _oLNhoNhat.ClearValue(Control.BorderBrushProperty); _oLNhoNhat.ClearValue(Control.ForegroundProperty); }
            if (_viec == ViecOngGio.ChiaDot) HenTinh();
            VeTrangThai();
        }

        TuyChonDoiKieu TuyChonHienTai() => new TuyChonDoiKieu
        {
            Viec = _viec, CaView = _caView.IsChecked == true, DoiPhuKien = _phuKien.IsChecked == true,
            DuODau = _duDau.IsChecked == true, LNhoNhat = DocLNhoNhatSo() ?? 300,
            LoaiChia = (LoaiChiaMEP)_loaiMEP.SelectedIndex, DungDauNong = _dauNong.IsChecked == true,
            DaiDoanMm = int.TryParse(_daiMEP.Text, out int dai) ? dai : 3000,
            PhuKienMangId = (_noiMang.SelectedItem as ComboBoxItem)?.Tag is long id ? id : 0,
        };

        void TinhXemTruoc()
        {
            if (_xemTruoc == null || _bang.CoLoiChan || _loiL != null) { _xem = null; VeTrangThai(); return; }
            var b = _bang.Tao();
            b.ChuanHoa();
            try { _xem = _xemTruoc(TuyChonHienTai(), b); }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                NhatKy.Loi("Hộp thoại chia đốt: số dự kiến", ex);
                _xem = new XemTruocChia { KhongCo = "Sẵn sàng chia" };
            }
            VeTrangThai();
        }

        /// <summary>Đốm cực quang có điểm dừng màu đổi được (màu theo trạng thái bảng), trôi chậm qua lại.</summary>
        Ellipse Dom(int i, double co, double x, double y, double dx, double dy, double giay)
        {
            _tam[i] = new GradientStop(Colors.Transparent, 0);
            _bien[i] = new GradientStop(Colors.Transparent, 1);
            var br = new RadialGradientBrush();
            br.GradientStops.Add(_tam[i]);
            br.GradientStops.Add(_bien[i]);
            var e = new Ellipse { Width = co, Height = co, Fill = br, IsHitTestVisible = false, RenderTransform = new TranslateTransform() };
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
            var t = (TranslateTransform)e.RenderTransform;
            var muot = new SineEase { EasingMode = EasingMode.EaseInOut };
            t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, dx, TimeSpan.FromSeconds(giay)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = muot });
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dy, TimeSpan.FromSeconds(giay * 0.83)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = muot });
            return e;
        }

        /// <summary>Màu ánh theo trạng thái: xanh ngọc = sẵn sàng · hổ phách = cần sửa · hồng đỏ = lỗi chặn.</summary>
        static Color[] MauAnh(Muc m)
        {
            switch (m)
            {
                case Muc.Xong: return new[] { BangMau.Mau(0x34D399), BangMau.Mau(0x14B8A6), BangMau.Mau(0xA78BFA) };
                case Muc.CanKiem: return new[] { BangMau.Mau(0xFBBF24), BangMau.Mau(0xF08A2E), BangMau.Mau(0xFF77A8) };
                default: return new[] { BangMau.Mau(0xFF77A8), BangMau.Mau(0xEF4444), BangMau.Mau(0xA78BFA) };
            }
        }

        /// <summary>Chữ trạng thái trên nền tối (sáng hơn màu ánh cho dễ đọc).</summary>
        static Color[] MauChuToi(Muc m)
        {
            switch (m)
            {
                case Muc.Xong: return new[] { BangMau.Mau(0x34D399), BangMau.Mau(0x2DD4BF) };
                case Muc.CanKiem: return new[] { BangMau.Mau(0xFBBF24), BangMau.Mau(0xFB923C) };
                default: return new[] { BangMau.Mau(0xFF77A8), BangMau.Mau(0xF87171) };
            }
        }

        Muc TrangThai => _viec == ViecOngGio.ChiaMEP ? Muc.Xong :
            _bang.TrangThai == Muc.KhongLam || _viec == ViecOngGio.ChiaDot && _loiL != null ? Muc.KhongLam : _bang.TrangThai;

        /// <summary>Câu trạng thái vùng Chia đốt: chỉ số tuyến / mối dự kiến — không chi tiết từng đốt.</summary>
        string CamXucChia()
        {
            if (_bang.TrangThai == Muc.KhongLam) return _bang.CamXuc;
            if (_loiL != null) return _loiL;
            if (_xem == null) return _xemTruoc == null ? "Sẵn sàng chia" : "Đang tính…";
            if (_xem.SoMoi == 0) return _xem.KhongCo ?? "Không có tuyến cần chia";
            return _xem.SoTuyen + " tuyến · " + _xem.SoMoi + " mối — sẵn sàng";
        }

        void VeTrangThai()
        {
            var muc = TrangThai;
            var mau = MauAnh(muc);
            byte a = _m.Toi ? (byte)0x52 : (byte)0x6E, av = _m.Toi ? (byte)0xA0 : (byte)0xB8;
            for (int i = 0; i < 3; i++)
            {
                DatMau(_tam[i], Color.FromArgb(a, mau[i].R, mau[i].G, mau[i].B));
                DatMau(_bien[i], Color.FromArgb(0, mau[i].R, mau[i].G, mau[i].B));
                DatMau(_vien[i], Color.FromArgb(av, mau[i].R, mau[i].G, mau[i].B));
            }
            _daVe = true;
            bool chia = _viec == ViecOngGio.ChiaDot;
            var chuMuc = _m.Toi ? (Brush)GiaoDien.ChuyenSac(0, 0.5, 1, 0.5, MauChuToi(muc)) : _m.TheoMuc(muc).chu;
            // thẻ đang chọn: nền sáng hơn + viền chuyển sắc màu trạng thái; chữ phụ = trạng thái. Thẻ kia: viền mờ, chữ phụ = mô tả ngắn.
            var vienChon = new LinearGradientBrush(Color.FromArgb(0xD0, mau[0].R, mau[0].G, mau[0].B), Color.FromArgb(0xD0, mau[2].R, mau[2].G, mau[2].B), 0);
            var nenChon = new SolidColorBrush(_m.Toi ? Color.FromArgb(0x22, 255, 255, 255) : Color.FromArgb(0xEE, 255, 255, 255));
            foreach (var (the, phu, dangChon, moTa, trangThai) in new[]
            {
                (_theDoi, _phuDoi, _viec == ViecOngGio.DoiKieu, "Đổi Duct Type + phụ kiện", _bang.CamXuc),
                (_theChia, _phuChia, chia, "Chia theo dài đốt", chia ? CamXucChia() : ""),
                (_theMEP, _phuMEP, _viec == ViecOngGio.ChiaMEP, "uPVC, thép, thang máng cáp", "Theo chiều dài L nhập")
            })
            {
                the.BorderBrush = dangChon ? (Brush)vienChon : _m.VienMem;
                the.Background = dangChon ? (Brush)nenChon : Brushes.Transparent;
                the.Opacity = dangChon ? 1 : 0.78;
                phu.Text = dangChon ? trangThai : moTa;
                phu.Foreground = dangChon ? chuMuc : _m.ChuMo;
                phu.FontWeight = dangChon ? FontWeights.SemiBold : FontWeights.Normal;
            }
            bool luu = _bang.DaSua || _canLuu;
            _chuChay.Text = _viec == ViecOngGio.ChiaMEP ? "Chia và nối" : chia
                ? (luu ? "Lưu bảng và chia" : "Chia") + (_xem?.SoMoi > 0 ? " " + _xem.SoMoi + " mối" : "")
                : (luu ? "Lưu bảng và chạy" : "Chạy");
        }

        /// <summary>Lần đầu đặt thẳng; sau đó chuyển màu mềm 0,6 s.</summary>
        void DatMau(GradientStop g, Color c)
        {
            if (!_daVe) { g.Color = c; return; }
            g.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(c, TimeSpan.FromMilliseconds(600)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        }

        void Chay()
        {
            if (_viec == ViecOngGio.ChiaMEP)
            {
                if (!int.TryParse(_daiMEP.Text, out int dai) || dai < ChiaDoanMEP.DaiToiThieu || dai > ChiaDoanMEP.DaiToiDa)
                {
                    _baoMEP.Text = $"Nhập L nguyên từ {ChiaDoanMEP.DaiToiThieu} đến {ChiaDoanMEP.DaiToiDa} mm.";
                    _daiMEP.Focus();
                    return;
                }
                KetQua = TuyChonHienTai();
                Close();
                return;
            }
            _bang.GhiHet();   // ô mốc / dài đốt đang gõ (chưa mất tiêu điểm) cũng được đọc
            if (_viec == ViecOngGio.ChiaDot)
            {
                DocLNhoNhat();
                if (_loiL != null) { _oLNhoNhat.Focus(); _oLNhoNhat.SelectAll(); return; }
            }
            if (_bang.CoLoiChan) { _bang.NhayLoi(); return; }
            var b = _bang.Tao();
            b.ChuanHoa();
            if (_bang.DaSua || _canLuu)
            {
                try { _luuDuAn?.Invoke(b); }
                catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
                {
                    NhatKy.Loi("Lưu bảng kiểu nối cho dự án", ex);
                    _bang.NhanGhi("Không lưu được bảng cho dự án: " + ex.Message + " — chưa chạy.", true);
                    _bang.GhiHet();
                    return;
                }
            }
            KetQua = TuyChonHienTai();
            Close();
        }

        void AnToan(Action viec)
        {
            try { viec(); }
            catch (Exception ex)
            {
                NhatKy.Loi("Hộp thoại ống gió theo bảng", ex);
                var phu = _viec == ViecOngGio.ChiaMEP ? _phuMEP :
                    _viec == ViecOngGio.ChiaDot ? _phuChia : _phuDoi;
                phu.Text = "Lỗi: " + ex.Message;
                phu.Foreground = _m.TheoMuc(Muc.KhongLam).chu;
            }
        }

        // ---- móc cho bộ thử ----
        internal BangKieuNoiSua BangSua => _bang;
        internal string CamXucHienTai => (_viec == ViecOngGio.ChiaDot ? _phuChia : _phuDoi).Text;
        internal string ChuNutChay => _chuChay.Text;
        internal TextBox OLNhoNhat => _oLNhoNhat;
        internal bool HienHangChia => _hangChia.Visibility == Visibility.Visible;
        internal void ChayThu() => Chay();
        internal void ChonVungThu(ViecOngGio v) => ChonVung(v);
        internal void ChonDuODauThu(bool dau) => (dau ? _duDau : _duCuoi).IsChecked = true;
        /// <summary>Nút Chạy nằm trọn trong cửa sổ (thân dài hơn màn thì thân cuộn, chân vẫn thấy).</summary>
        internal bool NutChayThayDuoc
        {
            get
            {
                UpdateLayout();
                var day = _nutChay.TranslatePoint(new Point(0, _nutChay.ActualHeight), this);
                return _nutChay.IsVisible && day.Y <= ActualHeight + 0.5;
            }
        }
        /// <summary>Nút "Cả view" nằm trọn trong cửa sổ (hàng phạm vi ở chân không bị cắt).</summary>
        internal bool CaViewThayDuoc
        {
            get
            {
                UpdateLayout();
                var day = _caView.TranslatePoint(new Point(0, _caView.ActualHeight), this);
                return _caView.IsVisible && day.Y <= ActualHeight + 0.5;
            }
        }
        /// <summary>Thân đang phải cuộn (dài hơn chỗ của cửa sổ trên màn này).</summary>
        internal bool ThanCuon => _cuonThan.ScrollableHeight > 0.5;

        /// <summary>Vùng mở sẵn ở lần mở hộp thoại kế tiếp (một lần) — bước tiếp sau bảng kết quả Đổi kiểu = Chia đốt (anh 21/11).</summary>
        internal static ViecOngGio? VungLanSau { get; set; }

        /// <summary>Tuỳ chọn mở đầu: lần trước, riêng vùng theo <see cref="VungLanSau"/> nếu có (dùng xong xoá).</summary>
        internal static TuyChonDoiKieu TuyChonMoDau(TuyChonDoiKieu cu)
        {
            if (VungLanSau == null) return cu;
            var tc = cu ?? new TuyChonDoiKieu();
            tc.Viec = VungLanSau.Value;
            VungLanSau = null;
            return tc;
        }

        /// <summary>Mở hộp thoại (modal, trên Revit). null = anh bấm Huỷ / Esc. Lưu lựa chọn cho lần sau.</summary>
        public static TuyChonDoiKieu Hoi(UIApplication app)
        {
            var uidoc = app.ActiveUIDocument;
            var doc = uidoc.Document;
            var cu = TuyChonMoDau(CaiDat.Doc<TuyChonDoiKieu>(KhoaTuyChon, null, out _, out _));
            var nguon = NguonBangKieuOng.Doc(doc);
            var tuyen = new Dictionary<bool, List<TuyenOng>>();   // tuyến theo phạm vi gom một lần cho cả phiên hộp thoại
            var w = new CuaSoChayDoiKieu(cu, uidoc.Selection.GetElementIds().Count, uidoc.ActiveView?.Name ?? "?", nguon,
                NguonBangKieuOng.TypeChuNhat(doc), NguonBangKieuOng.MatBich(doc),
                b => CaiDat.Luu(DoiKieuOng.KhoaBang, b, doc, true), b => CaiDat.Luu(DoiKieuOng.KhoaBang, b, doc, false),
                xemTruoc: (tc, bang) => DoiKieuOng.XemTruoc(uidoc, tc, bang, tuyen),
                noiMang: ChiaDoanMEP.PhuKienMang(doc));
            new WindowInteropHelper(w).Owner = app.MainWindowHandle;
            // giữa màn có Revit + tỷ lệ chung (Tự động / người dùng chọn) — bản cũ rộng cố định 820, giữa Revit, có thể tràn màn nhỏ
            ViTriCuaSo.CanGiua(w, (FrameworkElement)w.Content, app.MainWindowHandle, RongThietKe, CaoThietKe);
            w.ShowDialog();
            if (w.KetQua != null)
            {
                try { CaiDat.Luu(KhoaTuyChon, w.KetQua, null, false); }
                catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
                { NhatKy.Loi("Lưu chế độ ống gió theo bảng", ex); }
            }
            return w.KetQua;
        }
    }
}
