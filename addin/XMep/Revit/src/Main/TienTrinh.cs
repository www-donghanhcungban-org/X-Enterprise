using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// Cửa sổ tiến trình chạy trên LUỒNG RIÊNG (dispatcher riêng) nên tự vẽ lại, chạy hiệu ứng mượt và nhận nút Dừng trong khi luồng Revit
    /// đang bận — không phải bơm thông điệp trên luồng Revit như v1. Chỉ hiện khi lệnh chạy quá 0,7 s (lệnh nhanh không chớp cửa sổ).
    /// Phong cách (anh 21/11: "màu mè hơn, mới mẻ mềm mại, trải nghiệm hứng thú"): thẻ bo tròn nền chuyển sắc pastel có đốm màu trôi
    /// (kiểu cực quang), vòng tiến độ chuyển sắc cam → hồng → tím với % ở giữa, lời nhắn theo chặng. Chưa biết tổng thì cung xoay đều.
    /// PHẢI KHỚP VIỆC THẬT (anh 21/11: "tiến trình báo xong mà tool vẫn còn làm việc, không chân thật"):
    ///  - vòng chỉ tiến theo phần tử ĐÃ CÓ KẾT CỤC, không lùi, tối đa 95 % trong lúc làm — 100 % + ✓ "Xong rồi!" CHỈ khi khung báo lệnh
    ///    đã xong hẳn (<see cref="KetThucLenh"/>, sau cả bước gộp 1 bước Undo);
    ///  - trước lời gọi Revit chặn lâu (lưu / dựng lại mô hình) báo <c>sapChan</c>: chữ nói đúng "Revit đang lưu…", và cửa sổ tự hiện ở mốc
    ///    0,7 s dù luồng Revit đang bận (trước đây lệnh chưa tới 0,7 s mà lần lưu kéo dài 8 s thì không hiện gì);
    ///  - bước cuối (<see cref="BuocCuoi"/>): ẩn nút Dừng (không còn dừng được), chữ "Đang gộp thay đổi…" / "Đang hoàn tác…".
    /// </summary>
    internal sealed class TienTrinh : IDisposable
    {
        const int HienSauMs = 700;
        /// <summary>Phần vòng tối đa trong lúc lệnh còn làm — 100 % dành cho lúc lệnh xong thật.</summary>
        internal const double TranKhiLam = 0.95;
        static readonly CultureInfo Vi = new CultureInfo("vi-VN");

        readonly Stopwatch _sw;
        readonly string _tieuDe;
        readonly BangMau _m;
        readonly ManualResetEventSlim _sanSang = new ManualResetEventSlim(false);
        Thread _luong;
        Dispatcher _disp;
        long _lanVe = -1000;
        int _tongTruoc = -1;
        bool _daVeCuoi, _hienNgayLucMo;
        volatile bool _dung, _dong, _thanhCong;
        volatile string _hong;

        // giao diện — CHỈ dùng trên luồng cửa sổ
        Window _w;
        Border _the;
        VongTienDo _vong;
        RotateTransform _xoay;
        TextBlock _viec, _so, _phanTram, _loiNhan;
        Polyline _dauXong;
        Button _nutDung;
        double _tiLe;
        bool _voDinh = true, _daKetThuc, _buocCuoi;

        /// <param name="dongHoLenh">Đồng hồ chạy từ đầu lệnh: mốc 0,7 s tính theo lệnh, không theo lúc tạo cửa sổ.</param>
        /// <param name="mau">Bảng màu (đọc trên luồng Revit lúc tạo — luồng cửa sổ không gọi API Revit).</param>
        public TienTrinh(string tieuDe, Stopwatch dongHoLenh = null, BangMau mau = null)
        {
            _tieuDe = tieuDe;
            _sw = dongHoLenh ?? Stopwatch.StartNew();
            _m = mau ?? BangMau.TheoRevit();
        }

        /// <summary>Người dùng bấm Dừng / Esc trên cửa sổ tiến trình / đóng cửa sổ.</summary>
        public bool BamDung => _dung;

        /// <summary>Luồng cửa sổ gặp lỗi (null = không): cửa sổ / nút Dừng có thể đã không hiện — khung ghi thông tin vào báo cáo.</summary>
        public string Hong => _hong;

        /// <param name="xong">Số đã có kết cục trong chặng (hiện "xong / tong").</param>
        /// <param name="hienNgay">Hiện cửa sổ ngay, không chờ mốc 0,7 s.</param>
        /// <param name="tiLe">Tỉ lệ vòng CẢ LỆNH (0..1); NaN = tính từ xong / tong; âm = chưa biết (cung xoay).
        /// Vòng không lùi và không vượt <see cref="TranKhiLam"/> trước khi lệnh xong thật.</param>
        /// <param name="sapChan">Ngay sau đây là lời gọi Revit CHẶN LÂU (lưu, dựng lại mô hình): vẽ ngay (không gộp 10 lần / giây), chữ "Revit đang
        /// xử lý"; chưa có cửa sổ thì dựng sẵn (ẩn) để nó tự hiện ở mốc 0,7 s trong lúc luồng Revit còn bận.</param>
        public void Bao(string viec, int xong, int tong, bool hienNgay = false, double tiLe = double.NaN, bool sapChan = false)
        {
            long bayGio = _sw.ElapsedMilliseconds;
            if (_luong == null)
            {
                if (!hienNgay && !sapChan && bayGio < HienSauMs) return;
                Mo(hienNgay || bayGio >= HienSauMs);
            }
            if (tong != _tongTruoc) { _tongTruoc = tong; _daVeCuoi = false; }
            bool cuoi = tong > 0 && xong >= tong;
            // vẽ tối đa 10 lần / giây (vòng tự trượt mượt giữa hai lần); lần ĐẦU đạt tổng và trước lời gọi chặn lâu luôn vẽ
            if (bayGio - _lanVe < 100 && !hienNgay && !sapChan && !(cuoi && !_daVeCuoi)) return;
            if (cuoi) _daVeCuoi = true;
            _lanVe = bayGio;
            double t = !double.IsNaN(tiLe) ? tiLe : tong > 0 ? TranKhiLam * Math.Min(1.0, xong / (double)tong) : -1;
            var phu = Phu(bayGio);
            var d = _disp;
            if (d == null || d.HasShutdownStarted) return;
            d.BeginInvoke(new Action(() => CapNhat(viec, xong, tong, t, phu, sapChan)));
        }

        /// <summary>
        /// Bước cuối của khung: gộp thay đổi thành 1 bước Undo (<paramref name="hoanTac"/> = false) hoặc hoàn tác (true). Nút Dừng ẩn
        /// (không còn dừng được), chữ nói đúng việc Revit đang làm; vòng giữ nguyên (không nhảy 100 % trước khi xong thật).
        /// </summary>
        public void BuocCuoi(string viec, bool hoanTac)
        {
            if (_luong == null) Mo(_sw.ElapsedMilliseconds >= HienSauMs);
            var d = _disp;
            if (d == null || d.HasShutdownStarted) return;
            var phu = Phu(_sw.ElapsedMilliseconds);
            d.BeginInvoke(new Action(() =>
            {
                if (_viec == null || _daKetThuc) return;
                _buocCuoi = true;
                if (!_dung) DoiChu(_viec, viec);
                _nutDung.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)));
                _nutDung.IsHitTestVisible = false;
                _so.Text = (_so.Text.Contains(" · ") ? _so.Text.Substring(0, _so.Text.IndexOf(" · ", StringComparison.Ordinal)) : "") + phu;
                if (!_dung) DoiChu(_loiNhan, hoanTac ? "Đang hoàn tác — chờ chút…" : "Revit đang hoàn tất — chờ chút…");
            }));
        }

        /// <summary>Khung báo lệnh đã kết thúc thật (<paramref name="thanhCong"/> = xong, không dừng / hoàn tác) rồi đóng cửa sổ.</summary>
        public void KetThucLenh(bool thanhCong)
        {
            _thanhCong = thanhCong;
            Dispose();
        }

        /// <summary>" · 3,2 s": thời gian lệnh đã chạy. KHÔNG ước "còn ~N s": lần lưu của Revit dài ngắn thất thường, ước sai còn tệ hơn không ước.</summary>
        static string Phu(long bayGio)
            => " · " + (bayGio < 60000 ? (bayGio / 1000.0).ToString("0.0", Vi) + " s" : (bayGio / 60000) + ":" + (bayGio / 1000 % 60).ToString("00", Vi));

        void Mo(bool hienNgay)
        {
            _hienNgayLucMo = hienNgay;
            _luong = new Thread(ChayLuong) { IsBackground = true, Name = "X-MEP tiến trình" };
            _luong.SetApartmentState(ApartmentState.STA);
            _luong.Start();
            _sanSang.Wait(2000);
        }

        void ChayLuong()
        {
            // Ngoại lệ chưa bắt trên luồng nền làm SẬP Revit → mọi lỗi của luồng này ghi nhật ký, tắt cửa sổ tiến trình, lệnh vẫn chạy tiếp.
            try
            {
                _disp = Dispatcher.CurrentDispatcher;
                _disp.UnhandledException += (s, e) => { NhatKy.Loi("Cửa sổ tiến trình", e.Exception); _hong = e.Exception.Message; e.Handled = true; };
                DungCuaSo();
                _sanSang.Set();
                Dispatcher.Run();
            }
            catch (Exception ex) { NhatKy.Loi("Luồng tiến trình", ex); _hong = ex.Message; }
            finally { _sanSang.Set(); }
        }

        // ---------- màu ----------
        Color MauCam => _m.CNhanMau;
        Color MauHong => _m.Toi ? BangMau.Mau(0xFF77A8) : BangMau.Mau(0xF0568C);
        Color MauTim => _m.Toi ? BangMau.Mau(0xA78BFA) : BangMau.Mau(0x8B5CF6);

        static Brush ChuyenSac(double x0, double y0, double x1, double y1, params Color[] mau)
        {
            var b = new LinearGradientBrush { StartPoint = new Point(x0, y0), EndPoint = new Point(x1, y1) };
            for (int i = 0; i < mau.Length; i++) b.GradientStops.Add(new GradientStop(mau[i], mau.Length == 1 ? 0 : i / (double)(mau.Length - 1)));
            b.Freeze();
            return b;
        }

        static Color TrongSuot(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

        void DungCuaSo()
        {
            // dựng TRÊN LUỒNG CỬA SỔ (kiểu XAML thuộc luồng tạo ra nó); bảng màu chỉ có Brush đã đóng băng → dùng chéo luồng được
            _w = new Window
            {
                Title = "X-MEP – " + _tieuDe,
                Width = 520,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,   // thẻ bo tròn + bóng màu nổi trên Revit
                ShowInTaskbar = false,
                Topmost = true,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
            };
            GiaoDien.ApDung(_w, _m);
            _w.Background = Brushes.Transparent;
            var cauVong = ChuyenSac(0, 0, 1, 1, MauCam, MauHong, MauTim);   // cam → hồng → tím

            // nền thẻ: chuyển sắc pastel + 3 đốm màu mờ trôi chậm (cực quang), cắt theo góc bo
            var nen = new Grid();
            var cucQuang = new Canvas { IsHitTestVisible = false };
            cucQuang.Children.Add(Dom(MauCam, _m.Toi ? (byte)90 : (byte)120, 200, -40, -70, 26, 18, 5.5));
            cucQuang.Children.Add(Dom(MauHong, _m.Toi ? (byte)80 : (byte)100, 220, 250, -90, -30, 24, 6.8));
            cucQuang.Children.Add(Dom(MauTim, _m.Toi ? (byte)80 : (byte)95, 240, 120, 40, 22, -20, 7.6));
            nen.Children.Add(cucQuang);

            // vòng tiến độ + % ở giữa + dấu ✓ khi xong
            _vong = new VongTienDo { Width = 84, Height = 84, Day = 8, Ranh = new SolidColorBrush(_m.Toi ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(150, 255, 255, 255)), Cung = cauVong };
            _xoay = new RotateTransform();
            _vong.RenderTransformOrigin = new Point(0.5, 0.5);
            _vong.RenderTransform = _xoay;
            _phanTram = new TextBlock { FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = cauVong, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            // dấu ✓ vẽ nét dày bo tròn (mềm hơn ký hiệu font), nảy ra khi xong
            _dauXong = new Polyline
            {
                Points = new PointCollection { new Point(27, 43), new Point(37, 53), new Point(57, 32) },
                Stroke = ChuyenSac(0, 0, 1, 1, BangMau.Mau(0x34D399), BangMau.Mau(0x10B981)),
                StrokeThickness = 6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Visibility = Visibility.Collapsed, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.2, 0.2),
            };
            var oVong = new Grid { Width = 84, Height = 84, Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
            oVong.Children.Add(_vong);
            oVong.Children.Add(_phanTram);
            oVong.Children.Add(_dauXong);

            // cột chữ: ảnh lệnh + tên, việc đang làm, lời nhắn theo chặng (chữ chuyển sắc), số + thời gian + nút Dừng
            var hangTen = new StackPanel { Orientation = Orientation.Horizontal };
            var anh = BieuTuong.AnhLenh(_tieuDe);
            if (anh != null)
            {
                var hinh = new Image { Source = anh, Width = 22, Height = 22, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(hinh, BitmapScalingMode.HighQuality);
                hangTen.Children.Add(hinh);
            }
            hangTen.Children.Add(GiaoDien.Chu(_tieuDe, 15.5, _m.Chu, dam: true, xuongDong: false));
            _viec = GiaoDien.Chu("Đang chạy…", 12.5, _m.ChuPhu, xuongDong: false);
            _viec.Margin = new Thickness(0, 3, 0, 0);
            _loiNhan = new TextBlock { Text = "Bắt đầu thôi…", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = ChuyenSac(0, 0.5, 1, 0.5, MauCam, MauHong, MauTim), Margin = new Thickness(0, 8, 0, 0) };
            _so = GiaoDien.Chu("", 12, _m.ChuMo, xuongDong: false);
            _so.VerticalAlignment = VerticalAlignment.Center;
            _nutDung = new Button
            {
                Style = (Style)_w.FindResource("NutMem"),
                Content = NoiDungNut(GiaoDien.KhDung, "Dừng"),
                ToolTip = "Dừng lệnh (Esc) — mọi thay đổi của lần chạy này được hoàn tác",
            };
            _nutDung.Click += (s, e) => BamNutDung();
            var duoi = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(_nutDung, Dock.Right);
            duoi.Children.Add(_nutDung);
            duoi.Children.Add(_so);
            var cot = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            cot.Children.Add(hangTen);
            cot.Children.Add(_viec);
            cot.Children.Add(_loiNhan);
            cot.Children.Add(duoi);

            var noiDung = new Grid { Margin = new Thickness(22, 20, 22, 18) };
            noiDung.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            noiDung.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(cot, 1);
            noiDung.Children.Add(oVong);
            noiDung.Children.Add(cot);
            nen.Children.Add(noiDung);
            nen.SizeChanged += (s, e) => nen.Clip = new RectangleGeometry(new Rect(0, 0, nen.ActualWidth, nen.ActualHeight), 18, 18);

            _the = new Border
            {
                Margin = new Thickness(22),   // chừa chỗ cho bóng màu
                CornerRadius = new CornerRadius(18),
                Background = _m.Toi
                    ? ChuyenSac(0, 0, 1, 1, BangMau.Mau(0x2E2530), BangMau.Mau(0x2B2538), BangMau.Mau(0x24283A))
                    : ChuyenSac(0, 0, 1, 1, BangMau.Mau(0xFFF5EE), BangMau.Mau(0xFFF0F6), BangMau.Mau(0xF3F0FF)),
                BorderBrush = new SolidColorBrush(_m.Toi ? Color.FromArgb(50, 255, 255, 255) : Color.FromArgb(200, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Child = nen,
                Effect = new DropShadowEffect { Color = MauHong, BlurRadius = 34, ShadowDepth = 8, Direction = 270, Opacity = _m.Toi ? 0.45 : 0.3 },
                Opacity = 0,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(0.94, 0.94),
            };
            _the.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) _w.DragMove(); };   // kéo cửa sổ đi chỗ khác
            _w.Content = _the;
            // giữa màn ĐANG CÓ REVIT + tỷ lệ chung (bản cũ CenterScreen: 2 màn thì có thể hiện ở màn kia; cỡ cố định không theo màn nhỏ / 4K)
            ViTriCuaSo.CanGiua(_w, _the, IntPtr.Zero, 520, 210);
            _w.KeyDown += (s, e) => { if (e.Key == Key.Escape) BamNutDung(); };
            _w.Closing += (s, e) => { if (!_dong) { e.Cancel = true; BamNutDung(); } };   // Alt+F4 = Dừng
            _w.Loaded += (s, e) =>
            {
                // hiện: mờ dần + phóng nhẹ (nảy mềm)
                _the.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
                var no = new DoubleAnimation(1, TimeSpan.FromMilliseconds(380)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 } };
                _the.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, no);
                _the.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, no);
                if (_voDinh) DatVoDinh(true);   // đã có tỉ lệ (cửa sổ hiện muộn) thì giữ nguyên vòng, không đặt lại về 0
            };
            if (_hienNgayLucMo || _sw.ElapsedMilliseconds >= HienSauMs) _w.Show();
            else
            {
                // dựng sẵn trước lời gọi chặn lâu: tự hiện ở mốc 0,7 s của lệnh dù luồng Revit đang bận (luồng cửa sổ vẫn chạy)
                var hen = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(1, HienSauMs - _sw.ElapsedMilliseconds)) };
                hen.Tick += (s, e) => { hen.Stop(); if (!_daKetThuc && _w != null) _w.Show(); };
                hen.Start();
            }
        }

        /// <summary>Một đốm màu mờ (tâm đậm → viền trong suốt) trôi qua lại chậm rãi.</summary>
        static Ellipse Dom(Color mau, byte alpha, double co, double x, double y, double dx, double dy, double giay)
        {
            var e = new Ellipse
            {
                Width = co, Height = co,
                Fill = new RadialGradientBrush(TrongSuot(mau, alpha), TrongSuot(mau, 0)),
                RenderTransform = new TranslateTransform(),
            };
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
            var t = (TranslateTransform)e.RenderTransform;
            var muot = new SineEase { EasingMode = EasingMode.EaseInOut };
            // đốm trôi rất chậm → 15 hình / giây là đủ mượt; 60 hình / giây (mặc định) tranh CPU với Revit, máy yếu giật (anh 21/11)
            var ax = new DoubleAnimation(0, dx, TimeSpan.FromSeconds(giay)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = muot };
            var ay = new DoubleAnimation(0, dy, TimeSpan.FromSeconds(giay * 0.83)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = muot };
            Timeline.SetDesiredFrameRate(ax, 15);
            Timeline.SetDesiredFrameRate(ay, 15);
            t.BeginAnimation(TranslateTransform.XProperty, ax);
            t.BeginAnimation(TranslateTransform.YProperty, ay);
            return e;
        }

        static StackPanel NoiDungNut(string kh, string chu)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = kh, FontFamily = GiaoDien.ChuKyHieu, FontSize = 11, Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = chu, VerticalAlignment = VerticalAlignment.Center });
            return sp;
        }

        void BamNutDung()
        {
            _dung = true;
            if (_nutDung == null || !_nutDung.IsEnabled) return;
            _nutDung.IsEnabled = false;
            _nutDung.Content = NoiDungNut(GiaoDien.KhDung, "Đang dừng…");
            _vong.Cung = ChuyenSac(0, 0, 1, 1, BangMau.Mau(0xF59E0B), BangMau.Mau(0xF97316));
            _vong.InvalidateVisual();
            DoiChu(_loiNhan, "Đang dừng — hoàn tác thay đổi…");
            _viec.Text = "Mô hình sẽ giữ nguyên như trước khi chạy lệnh";
        }

        /// <summary>Lời nhắn theo chặng — KHÔNG BAO GIỜ "Xong rồi!" (câu đó chỉ có khi khung báo lệnh xong thật, trong <see cref="KetThuc"/>).</summary>
        static string LoiNhan(double t) => t >= 0.8 ? "Sắp xong rồi" : t >= 0.5 ? "Hơn nửa chặng rồi" : t >= 0.15 ? "Đang vào guồng" : "Bắt đầu thôi…";

        static void DoiChu(TextBlock t, string moi)
        {
            if (t.Text == moi) return;
            t.Text = moi;
            t.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(260)));
        }

        /// <summary>Cập nhật trên luồng cửa sổ: chữ việc, lời nhắn chặng, % + vòng trượt mượt tới tỉ lệ mới (không lùi, ≤ 95 %), số + thời gian.</summary>
        void CapNhat(string viec, int xong, int tong, double tiLeMoi, string phu, bool sapChan)
        {
            if (_viec == null || _daKetThuc || _buocCuoi) return;
            if (!_dung) DoiChu(_viec, viec);
            if (tiLeMoi >= 0 || !_voDinh)
            {
                if (_voDinh) DatVoDinh(false);
                double tiLe = Math.Max(_tiLe, Math.Min(TranKhiLam, Math.Max(0.0, tiLeMoi)));
                _phanTram.Text = ((int)Math.Floor(tiLe * 100)).ToString(CultureInfo.InvariantCulture) + "%";
                _so.Text = (tong > 0 ? xong.ToString("N0", Vi) + " / " + tong.ToString("N0", Vi) : "") + phu;
                if (!_dung) DoiChu(_loiNhan, sapChan ? "Revit đang xử lý — chờ chút…" : LoiNhan(tiLe));
                _tiLe = tiLe;
                _vong.BeginAnimation(VongTienDo.TiLeProperty,
                    new DoubleAnimation(tiLe, TimeSpan.FromMilliseconds(420)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } },
                    HandoffBehavior.SnapshotAndReplace);
            }
            else
            {
                _phanTram.Text = "";
                _so.Text = (xong > 0 ? xong.ToString("N0", Vi) + " đã xong" : "Đang chạy") + phu;
                if (!_dung) DoiChu(_loiNhan, sapChan ? "Revit đang xử lý — chờ chút…" : "Đang xử lý…");
            }
        }

        /// <summary>Chưa biết tổng: cung 28 % xoay đều; biết tổng: dừng xoay, cung theo tỉ lệ.</summary>
        void DatVoDinh(bool vo)
        {
            _voDinh = vo;
            if (vo)
            {
                _vong.BeginAnimation(VongTienDo.TiLeProperty, null);
                _vong.TiLe = 0.28;
                var xoay = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(1100)) { RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(xoay, 30);   // vòng xoay chờ: 30 hình / giây đủ mượt, đỡ tranh CPU với Revit
                _xoay.BeginAnimation(RotateTransform.AngleProperty, xoay);
            }
            else
            {
                _xoay.BeginAnimation(RotateTransform.AngleProperty, null);
                _xoay.Angle = 0;
                _vong.TiLe = 0;
            }
        }

        /// <summary>
        /// Kết thúc trên luồng cửa sổ: khung báo lệnh XONG THẬT (<see cref="KetThucLenh"/>, không dừng) → vòng lên 100 % hoá xanh, dấu ✓ nảy ra,
        /// "Xong rồi!", rồi mờ dần; dừng / hoàn tác → mờ nhanh; cửa sổ chưa kịp hiện (lệnh nhanh) → đóng lặng. Luôn có hẹn giờ an toàn đóng hẳn
        /// (cửa sổ Topmost không bao giờ kẹt lại).
        /// </summary>
        void KetThuc()
        {
            if (_daKetThuc || _w == null) return;
            _daKetThuc = true;
            if (!_w.IsVisible) { DongHan(); return; }
            var anToan = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            anToan.Tick += (s, e) => { anToan.Stop(); DongHan(); };
            anToan.Start();
            bool anMung = _thanhCong && !_dung;
            int choMs = 0;
            if (anMung)
            {
                if (_voDinh) DatVoDinh(false);
                _vong.BeginAnimation(VongTienDo.TiLeProperty, null);
                _vong.TiLe = 1;
                _tiLe = 1;
                _vong.Cung = ChuyenSac(0, 0, 1, 1, BangMau.Mau(0x34D399), BangMau.Mau(0x10B981), BangMau.Mau(0x14B8A6));
                _vong.InvalidateVisual();
                _phanTram.Visibility = Visibility.Collapsed;
                _dauXong.Visibility = Visibility.Visible;
                var nay = new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(340)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.7 } };
                _dauXong.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, nay);
                _dauXong.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, nay);
                _loiNhan.Foreground = ChuyenSac(0, 0.5, 1, 0.5, BangMau.Mau(0x10B981), BangMau.Mau(0x14B8A6));
                DoiChu(_loiNhan, "Xong rồi!");
                DoiChu(_viec, "Đã xong — đang mở bảng kết quả…");   // không để dòng "Đang gộp…" nằm dưới chữ "Xong rồi!"
                _nutDung.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)));   // xong rồi thì không còn gì để dừng
                _nutDung.IsHitTestVisible = false;
                choMs = 520;
            }
            var mo = new DoubleAnimation(0, TimeSpan.FromMilliseconds(anMung ? 240 : 160)) { BeginTime = TimeSpan.FromMilliseconds(choMs) };
            mo.Completed += (s, e) => { anToan.Stop(); DongHan(); };
            _the.BeginAnimation(UIElement.OpacityProperty, mo);
        }

        void DongHan()
        {
            if (_w == null) return;
            var w = _w;
            _w = null;
            w.Close();
            Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
        }

        /// <summary>Bộ thử: chạy hiệu ứng kết thúc như lúc khung báo lệnh xong thật, mà chưa Dispose — để chụp khoảnh khắc "Xong rồi!".</summary>
        internal void KetThucThu()
        {
            var d = _disp;
            if (d == null || d.HasShutdownStarted) throw new InvalidOperationException("cửa sổ tiến trình chưa mở");
            _thanhCong = true;
            d.Invoke(new Action(KetThuc));
        }

        /// <summary>Bộ thử: lời nhắn + % + chữ việc đang hiện (đọc trên luồng cửa sổ).</summary>
        internal string DangHienThu()
        {
            var d = _disp;
            if (d == null || d.HasShutdownStarted) return null;
            return (string)d.Invoke(new Func<string>(() => _loiNhan?.Text + " | " + _phanTram?.Text + " | " + _viec?.Text + " | dừng=" + (_nutDung != null && _nutDung.IsHitTestVisible)));
        }

        /// <summary>Bộ thử: chụp ảnh cửa sổ tiến trình (chạy trên luồng của cửa sổ).</summary>
        internal void ChupAnhThu(string tep)
        {
            var d = _disp;
            var w = _w;
            if (d == null || d.HasShutdownStarted || w == null) throw new InvalidOperationException("cửa sổ tiến trình chưa mở");
            d.Invoke(new Action(() => GiaoDien.ChupAnh(w, tep)));
        }

        /// <summary>
        /// Đóng cửa sổ: hiệu ứng kết thúc chạy trên luồng cửa sổ (không giữ luồng Revit — chỉ chờ tối đa 150 ms;
        /// luồng nền tự tắt sau khi mờ xong, hẹn giờ an toàn 2 s).
        /// </summary>
        public void Dispose()
        {
            _dong = true;
            var d = _disp;
            if (d == null || d.HasShutdownStarted) return;
            d.BeginInvoke(new Action(KetThuc));
            _luong?.Join(150);
        }
    }

    /// <summary>
    /// Vòng tiến độ vẽ tay: rãnh tròn + cung bút chuyển sắc, đầu bút bo tròn, theo <see cref="TiLe"/> (0..1).
    /// TiLe là DependencyProperty có AffectsRender → chạy DoubleAnimation trên nó là vòng trượt mượt từng khung hình.
    /// </summary>
    internal sealed class VongTienDo : FrameworkElement
    {
        public static readonly DependencyProperty TiLeProperty = DependencyProperty.Register(nameof(TiLe), typeof(double), typeof(VongTienDo),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public double TiLe { get => (double)GetValue(TiLeProperty); set => SetValue(TiLeProperty, value); }
        public Brush Ranh { get; set; }
        public Brush Cung { get; set; }
        public double Day { get; set; } = 8;

        protected override void OnRender(DrawingContext dc)
        {
            double r = Math.Min(ActualWidth, ActualHeight) / 2 - Day / 2;
            if (r <= 0) return;
            var tam = new Point(ActualWidth / 2, ActualHeight / 2);
            if (Ranh != null) dc.DrawEllipse(null, new Pen(Ranh, Day), tam, r, r);
            double t = Math.Max(0.0, Math.Min(1.0, TiLe));
            if (t <= 0.001 || Cung == null) return;
            var but = new Pen(Cung, Day) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (t >= 0.9999) { dc.DrawEllipse(null, but, tam, r, r); return; }
            double goc = t * 2 * Math.PI;
            var dau = new Point(tam.X, tam.Y - r);
            var cuoi = new Point(tam.X + r * Math.Sin(goc), tam.Y - r * Math.Cos(goc));
            var hinh = new StreamGeometry();
            using (var g = hinh.Open())
            {
                g.BeginFigure(dau, false, false);
                g.ArcTo(cuoi, new Size(r, r), 0, t > 0.5, SweepDirection.Clockwise, true, false);
            }
            hinh.Freeze();
            dc.DrawGeometry(null, but, hinh);
        }
    }
}
