using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Shell;
using XMEP.Core.KetQua;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// Bảng màu cửa sổ X-MEP — phong cách "cực quang" anh chọn 21/11: nền pastel đào → hồng → oải hương, nhấn chuyển sắc cam → hồng → tím,
    /// góc bo mềm, trạng thái dịu (xanh ngọc / hổ phách / hồng đỏ). Sáng / tối theo giao diện Revit.
    /// Chỉ chứa Color + Brush ĐÃ ĐÓNG BĂNG → dùng được trên luồng khác (cửa sổ tiến trình chạy luồng riêng).
    /// </summary>
    internal sealed class BangMau
    {
        public readonly bool Toi;
        internal readonly bool BocKL;
        public readonly Color CNen, CThe, CVien, CVienManh, CChu, CChuPhu, CChuMo, CHover, CNhan, CChon, CNhanMau, CNhanMauDam;
        public readonly Color CHong, CTim, CXanhNgoc, CNenThan, CMatThe, CHoverMem, CChonMem, CVienMem, COMoNhap;
        public readonly Brush Nen, The, Vien, VienManh, Chu, ChuPhu, ChuMo, Hover, Chon, NhanMau;
        /// <summary>Nền thân cửa sổ, mặt thẻ, rê chuột / chọn dịu, viền dịu, cầu vồng chéo / ngang, nền cực quang của đầu cửa sổ.</summary>
        public readonly Brush NenThan, MatThe, HoverMem, ChonMem, VienMem, CauVong, CauVongNgang, NenCucQuang, OMoNhap;

        BangMau(bool toi, bool bocKL = false)
        {
            Toi = toi;
            BocKL = bocKL;
            CNen = toi ? Mau(0x22262C) : Mau(0xF4F5F7);
            CThe = toi ? Mau(0x2C3138) : Mau(0xFFFFFF);
            CVien = toi ? Mau(0x3E444D) : Mau(0xDADDE2);
            CVienManh = toi ? Mau(0x555C66) : Mau(0xC3C8CF);
            CChu = toi ? Mau(0xEDEBF2) : Mau(0x231F2E);
            CChuPhu = toi ? Mau(0xB3AEC2) : Mau(0x5E5873);
            CChuMo = toi ? Mau(0x857F96) : Mau(0x8E88A0);
            CHover = toi ? Mau(0x363C44) : Mau(0xEEF0F3);
            CNhan = toi ? Mau(0x40474F) : Mau(0xE2E5E9);
            CChon = toi ? Mau(0x3A4048) : Mau(0xE3E6EA);
            CNhanMau = toi ? Mau(0xF08A2E) : Mau(0xE07A1F);
            CNhanMauDam = toi ? Mau(0xD9771F) : Mau(0xC4660F);
            CHong = toi ? Mau(0xFF77A8) : Mau(0xF0568C);
            CTim = toi ? Mau(0xA78BFA) : Mau(0x8B5CF6);
            CXanhNgoc = toi ? Mau(0x34D399) : Mau(0x10B981);
            // 21/11 (mẫu nền A): thân nâng gần màu canvas Revit tối #222933 — #17181F cũ tối hơn canvas, trông như hố đen trên bản vẽ;
            // thẻ / viền nâng theo để phần tử bên trong vẫn nổi (anh 21/11 sáng: phần tử bên trong không nổi)
            CNenThan = toi ? Mau(0x1D2029) : Mau(0xF3F1F8);
            CMatThe = toi ? Mau(0x2A2D3E) : Mau(0xFFFFFF);
            CHoverMem = toi ? Mau(0x363A52) : Mau(0xF4F0FD);
            CChonMem = toi ? Mau(0x463C6E) : Mau(0xECE4FF);
            CVienMem = toi ? Mau(0x454A62) : Mau(0xE2DDEE);
            COMoNhap = toi ? Mau(0x202332) : Mau(0xF8F6FC);   // ô nhập / ô chọn lõm xuống trên thẻ
            if (bocKL)
            {
                CNen = CNenThan = Mau(0x35404A);
                CThe = Mau(0xD2D6D9);
                CMatThe = MauNenBangKL;
                CVien = CVienMem = Mau(0xBDC4C9);
                CVienManh = Mau(0x8F9AA3);
                CChu = Mau(0x202832);
                CChuPhu = Mau(0x394552);
                CChuMo = Mau(0x55626E);
                CHover = CHoverMem = Mau(0xB9C0C5);
                CNhan = CChon = CChonMem = Mau(0xAFC4CF);
                CNhanMau = Mau(0x286181);
                CNhanMauDam = Mau(0x214F68);
                CHong = Mau(0x2D6C92);
                CTim = Mau(0x316F95);
                CXanhNgoc = Mau(0x247D77);
                COMoNhap = Mau(0xD0D4D7);
            }

            Nen = Co(CNen); The = Co(CThe); Vien = Co(CVien); VienManh = Co(CVienManh); Chu = Co(CChu); ChuPhu = Co(CChuPhu);
            ChuMo = Co(CChuMo); Hover = Co(CHover); Chon = Co(CChon); NhanMau = Co(CNhanMau);
            NenThan = Co(CNenThan); MatThe = Co(CMatThe); HoverMem = Co(CHoverMem); ChonMem = Co(CChonMem); VienMem = Co(CVienMem); OMoNhap = Co(COMoNhap);
            CauVong = GiaoDien.ChuyenSac(0, 0, 1, 1, CNhanMau, CHong, CTim);
            CauVongNgang = GiaoDien.ChuyenSac(0, 0.5, 1, 0.5, CNhanMau, CHong, CTim);
            NenCucQuang = bocKL ? Co(Mau(0x29333E)) : toi ? GiaoDien.ChuyenSac(0, 0, 1, 1, Mau(0x2E2530), Mau(0x2B2538), Mau(0x24283A))
                              : GiaoDien.ChuyenSac(0, 0, 1, 1, Mau(0xFFF5EE), Mau(0xFFF0F6), Mau(0xF3F0FF));
        }

        static readonly BangMau _sang = new BangMau(false), _toi = new BangMau(true);
        internal static readonly Color MauNenBangKL = Mau(0xCBCFD2);
        internal static readonly Brush NenBangKL = Co(MauNenBangKL);
        internal static readonly Brush NenTuyenKL = Co(Mau(0xB6BDC2));
        internal static readonly Brush ChuDauKL = Co(Mau(0xE9EEF2));
        internal static readonly Brush ChuPhuDauKL = Co(Mau(0xD2DBE2));
        internal static readonly Brush VienNutDauKL = Co(Mau(0x566471));
        internal static readonly Brush KeNgangBangKL = Co(Mau(0x9DA9B2));
        internal static readonly Color MauHangChonKL = Mau(0x78AFD0);
        internal static readonly Brush NenHangChonKL = Co(MauHangChonKL);
        internal static readonly Brush VienHangChonKL = Co(Mau(0x245775));
        internal static readonly Thickness DoDayVienHangChonKL = new Thickness(3, 1, 0, 1);
        internal static readonly Brush KeDocBangKL = Co(Mau(0xA3AEB6));
        internal static BangMau NenSangBocKL { get; } = new BangMau(false, bocKL: true);

        /// <summary>Bộ thử: dựng cửa sổ với màu cố định để chụp cả hai giao diện.</summary>
        internal static BangMau MauSang => _sang;
        internal static BangMau MauToi => _toi;

        /// <summary>Bảng màu theo giao diện Revit lúc này — gọi trên LUỒNG REVIT (đọc UIThemeManager).</summary>
        public static BangMau TheoRevit()
        {
            try { return Compat.GiaoDienToi() ? _toi : _sang; }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.InvalidOperationException || ex is InvalidOperationException)
            {
                NhatKy.Loi("Đọc giao diện sáng / tối của Revit", ex);
                return _sang;
            }
        }

        /// <summary>Nền dịu / chữ / màu nhấn của một mức báo cáo (xanh ngọc · hổ phách · hồng đỏ).</summary>
        public (Brush nen, Brush chu, Brush vach) TheoMuc(Muc m)
        {
            switch (m)
            {
                case Muc.Xong: return Toi ? (Co(Mau(0x163A2E)), Co(Mau(0x7EE2B8)), Co(Mau(0x34D399))) : (Co(Mau(0xE7F8F0)), Co(Mau(0x0F7A55)), Co(Mau(0x10B981)));
                case Muc.CanKiem: return Toi ? (Co(Mau(0x3A2C12)), Co(Mau(0xFBD38D)), Co(Mau(0xFBBF24))) : (Co(Mau(0xFFF4E2)), Co(Mau(0x92550B)), Co(Mau(0xF59E0B)));
                default: return Toi ? (Co(Mau(0x3D1A28)), Co(Mau(0xFDA4C0)), Co(Mau(0xFF77A8))) : (Co(Mau(0xFFE9EF)), Co(Mau(0xA3214B)), Co(Mau(0xF0568C)));
            }
        }

        /// <summary>Nền CHUYỂN SẮC pastel của ô tổng theo mức.</summary>
        public Brush NenMuc(Muc m)
        {
            switch (m)
            {
                case Muc.Xong: return Toi ? GiaoDien.ChuyenSac(0, 0, 1, 1, Mau(0x183B30), Mau(0x173540)) : GiaoDien.ChuyenSac(0, 0, 1, 1, Mau(0xE9FBF3), Mau(0xDDF6FA));
                case Muc.CanKiem: return Toi ? GiaoDien.ChuyenSac(0, 0, 1, 1, Mau(0x3B2E15), Mau(0x3A2420)) : GiaoDien.ChuyenSac(0, 0, 1, 1, Mau(0xFFF6E6), Mau(0xFFEBDD));
                default: return Toi ? GiaoDien.ChuyenSac(0, 0, 1, 1, Mau(0x3E1B2A), Mau(0x33203F)) : GiaoDien.ChuyenSac(0, 0, 1, 1, Mau(0xFFEEF3), Mau(0xFBE8FF));
            }
        }

        public static Color Mau(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

        public static Brush Co(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        internal static string Hex(Color c) => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
    }

    /// <summary>
    /// Bộ dựng giao diện chung cho mọi cửa sổ X-MEP (không XAML tệp): khung cửa sổ mềm + đầu cực quang, kiểu nút / nhãn lọc / lưới,
    /// chữ, ký hiệu, hiệu ứng hiện vào, số đếm chạy. Kiểu dựng bằng XamlReader cho TỪNG cửa sổ (Style thuộc luồng tạo ra nó).
    /// Mọi lệnh đi qua khung (Runner) tự dùng các cửa sổ này — lệnh mới không phải làm giao diện riêng.
    /// </summary>
    internal static class GiaoDien
    {
        public static readonly FontFamily ChuThuong = new FontFamily("Segoe UI");
        /// <summary>Ký hiệu Windows (Win11: Fluent, Win10: MDL2).</summary>
        public static readonly FontFamily ChuKyHieu = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        public const string KhXong = "", KhCanhBao = "", KhCam = "", KhSaoChep = "", KhThuMuc = "",
                            KhHoanTac = "", KhThongTin = "", KhLoi = "", KhChon = "", KhBang = "", KhThem = "",
                            KhXoa = "", KhLuu = "", KhGoiY = "", KhLamMoi = "", KhDung = "",
                            KhThuNho = "", KhDong = "";

        /// <summary>Cờ lê (Repair) — nút "Sửa" trên bảng kết quả.</summary>
        public const string KhSua = "";

        public static string KyHieuMuc(Muc m) => m == Muc.Xong ? KhXong : m == Muc.CanKiem ? KhCanhBao : KhCam;

        /// <summary>Áp nền, chữ, kiểu cho một cửa sổ X-MEP (gọi trên luồng của cửa sổ).</summary>
        public static void ApDung(Window w, BangMau m)
        {
            w.Background = m.Nen;
            w.Foreground = m.Chu;
            w.FontFamily = ChuThuong;
            w.FontSize = 13;
            w.UseLayoutRounding = true;
            w.SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(w, TextFormattingMode.Display);   // chữ nhỏ nét như giao diện Revit
            w.Resources.MergedDictionaries.Add(TaoKieu(m));
        }

        public static Brush ChuyenSac(double x0, double y0, double x1, double y1, params Color[] mau)
        {
            var b = new LinearGradientBrush { StartPoint = new Point(x0, y0), EndPoint = new Point(x1, y1) };
            for (int i = 0; i < mau.Length; i++) b.GradientStops.Add(new GradientStop(mau[i], mau.Length == 1 ? 0 : i / (double)(mau.Length - 1)));
            b.Freeze();
            return b;
        }

        public static TextBlock Chu(string s, double co = 13, Brush mau = null, bool dam = false, bool xuongDong = true)
        {
            var t = new TextBlock { Text = s ?? "", FontSize = co, FontWeight = dam ? FontWeights.SemiBold : FontWeights.Normal };
            if (mau != null) t.Foreground = mau;
            if (xuongDong) t.TextWrapping = TextWrapping.Wrap;
            else t.TextTrimming = TextTrimming.CharacterEllipsis;
            return t;
        }

        public static TextBlock KyHieu(string kh, double co, Brush mau)
            => new TextBlock { Text = kh, FontFamily = ChuKyHieu, FontSize = co, Foreground = mau, VerticalAlignment = VerticalAlignment.Center };

        /// <summary>Nút có (tuỳ chọn) ký hiệu + chữ. kieu: "NutMem" (mềm, mặc định), "NutRuc" (chuyển sắc — một nút chính mỗi cửa sổ), "NutPhu", "NutNho".</summary>
        public static Button Nut(FrameworkElement chua, string chu, string kh = null, string kieu = "NutMem")
        {
            var b = new Button { Style = (Style)chua.FindResource(kieu) };
            if (kh == null) b.Content = chu;
            else
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new TextBlock { Text = kh, FontFamily = ChuKyHieu, FontSize = 12, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(new TextBlock { Text = chu, VerticalAlignment = VerticalAlignment.Center });
                b.Content = sp;
            }
            return b;
        }

        /// <summary>Đốm màu mờ (tâm đậm → viền trong suốt) trôi qua lại chậm — chất liệu của nền cực quang.</summary>
        public static Ellipse DomMau(Color mau, byte alpha, double co, double x, double y, double dx, double dy, double giay)
        {
            var e = new Ellipse
            {
                Width = co, Height = co, IsHitTestVisible = false,
                Fill = new RadialGradientBrush(Color.FromArgb(alpha, mau.R, mau.G, mau.B), Color.FromArgb(0, mau.R, mau.G, mau.B)),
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

        /// <summary>Lớp đốm màu cho một dải rộng (đầu cửa sổ): cam trái, hồng giữa, tím phải.</summary>
        public static Canvas CucQuang(BangMau m)
        {
            var c = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
            byte a = m.Toi ? (byte)85 : (byte)115;
            c.Children.Add(DomMau(m.CNhanMau, a, 230, -60, -90, 40, 22, 6.0));
            c.Children.Add(DomMau(m.CHong, a, 260, 260, -120, -40, 30, 7.2));
            c.Children.Add(DomMau(m.CTim, a, 280, 560, -60, 30, -24, 8.1));
            return c;
        }

        /// <summary>
        /// Khung cửa sổ mềm: bỏ thanh tiêu đề Windows (đầu cực quang thay vào), GIỮ viền đổi cỡ, snap, bóng và góc bo của Windows (WindowChrome —
        /// không dùng AllowsTransparency nên không tốn sức vẽ). Phóng to thì lùi nội dung vào để không tràn mép màn hình.
        /// </summary>
        public static void KhungMem(Window w, FrameworkElement goc)
        {
            WindowChrome.SetWindowChrome(w, new WindowChrome
            {
                CaptionHeight = 44,
                ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false,
            });
            w.StateChanged += (s, e) => goc.Margin = w.WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        }

        /// <summary>
        /// Đầu cửa sổ cực quang: nền pastel + đốm màu trôi, ô ảnh lệnh, tên, dòng phụ, DÒNG CẢM XÚC (chữ chuyển sắc), nút thu nhỏ / đóng.
        /// Vùng 44 px trên cùng kéo được cửa sổ (WindowChrome).
        /// </summary>
        public static Grid DauCucQuang(Window w, BangMau m, ImageSource anh, string khThay, string ten, bool coThuNho,
                                       out TextBlock oTen, out TextBlock oPhu, out TextBlock oCamXuc, out Border oAnh, bool gon = false,
                                       FrameworkElement menu = null)
        {
            var g = new Grid { Background = m.NenCucQuang, ClipToBounds = true };
            if(menu==null) g.Children.Add(CucQuang(m));
            else if (!m.BocKL) g.Background=new LinearGradientBrush(
                BangMau.Mau(m.Toi?0x343149:0xEDEAF6),
                BangMau.Mau(m.Toi?0x253548:0xE3F0F7),new Point(0,0),new Point(1,0));
            var noi = new Grid { Margin = gon ? new Thickness(18, 5, 12, 5) : new Thickness(22, 16, 12, 16) };
            noi.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            noi.ColumnDefinitions.Add(new ColumnDefinition { Width = menu==null?new GridLength(1, GridUnitType.Star):new GridLength(204) });
            if(menu!=null)noi.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1,GridUnitType.Star) });
            noi.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            oAnh = new Border
            {
                Width = gon ? 34 : 54, Height = gon ? 34 : 54, CornerRadius = new CornerRadius(gon ? 9 : 16), Margin = new Thickness(0, 0, gon ? 10 : 16, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = m.BocKL ? m.NenThan : new SolidColorBrush(m.Toi ? Color.FromArgb(28, 255, 255, 255) : Color.FromArgb(190, 255, 255, 255)),
                BorderBrush = m.BocKL ? BangMau.VienNutDauKL : new SolidColorBrush(m.Toi ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(255, 255, 255, 255)), BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { Color = m.CHong, BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = m.BocKL ? 0.07 : m.Toi ? 0.25 : 0.18 },
            };
            DatAnh(oAnh, anh, khThay, m);
            var cot = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            oTen = Chu(ten, 18, m.BocKL ? BangMau.ChuDauKL : m.Chu, dam: true, xuongDong: false);
            oPhu = Chu("", 12, m.BocKL ? BangMau.ChuPhuDauKL : m.ChuPhu);
            oPhu.Margin = new Thickness(0, 2, 0, 0);
            oCamXuc = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = m.BocKL ? BangMau.ChuPhuDauKL : m.CauVongNgang, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
            if (gon)
            {
                if (oAnh.Child is Image icon) icon.Width = icon.Height = 25;
                oTen.FontSize = 16;
                oTen.VerticalAlignment = VerticalAlignment.Center;
                oPhu.Margin = new Thickness(12, 0, 0, 0);
                oPhu.TextWrapping = TextWrapping.NoWrap;
                oPhu.TextTrimming = TextTrimming.CharacterEllipsis;
                oPhu.VerticalAlignment = VerticalAlignment.Center;
                oCamXuc.FontSize = 12;
                oCamXuc.Margin = new Thickness(0, 1, 0, 0);
                oCamXuc.TextWrapping = TextWrapping.NoWrap;
                oCamXuc.TextTrimming = TextTrimming.CharacterEllipsis;
                var tren = new DockPanel();
                DockPanel.SetDock(oTen, Dock.Left);
                tren.Children.Add(oTen);
                tren.Children.Add(oPhu);
                cot.Children.Add(tren);
            }
            else
            {
                cot.Children.Add(oTen);
                cot.Children.Add(oPhu);
            }
            cot.Children.Add(oCamXuc);
            Grid.SetColumn(cot, 1);

            var nut = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, gon ? 0 : -6, 0, 0) };
            nut.Children.Add(NutTiLe(w));
            if (coThuNho) nut.Children.Add(NutKhung(w, KhThuNho, "Thu nhỏ", () => w.WindowState = WindowState.Minimized));
            nut.Children.Add(NutKhung(w, KhDong, "Đóng (Esc)", w.Close));
            Grid.SetColumn(nut, menu==null?2:3);
            noi.Children.Add(oAnh); noi.Children.Add(cot); noi.Children.Add(nut);
            if(menu!=null){Grid.SetColumn(menu,2);noi.Children.Add(menu);}
            g.Children.Add(noi);
            return g;
        }

        /// <summary>Đặt ảnh lệnh (hoặc ký hiệu thay) vào ô ảnh của đầu cửa sổ.</summary>
        public static void DatAnh(Border oAnh, ImageSource anh, string khThay, BangMau m)
        {
            if (anh != null)
            {
                var hinh = new Image { Source = anh, Width = 40, Height = 40, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(hinh, BitmapScalingMode.HighQuality);
                oAnh.Child = hinh;
            }
            else oAnh.Child = new TextBlock { Text = khThay, FontFamily = ChuKyHieu, FontSize = 22, Foreground = m.CauVong, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }

        /// <summary>Kính lúp (Zoom) — nút tỷ lệ hộp thoại ở đầu cửa sổ.</summary>
        public const string KhTiLe = "";

        /// <summary>
        /// Nút TỶ LỆ HỘP THOẠI (đầu mọi cửa sổ X-MEP): menu Tự động / 80 … 175 % — áp ngay cho mọi cửa sổ đang mở, nhớ cho lần sau (cấp người dùng).
        /// Phím: Ctrl + lăn chuột, Ctrl + / Ctrl −, Ctrl 0 = Tự động.
        /// </summary>
        internal static Button NutTiLe(Window w)
        {
            Button b = null;
            b = NutKhung(w, KhTiLe, "Tỷ lệ hộp thoại", () =>
            {
                var menu = new ContextMenu { PlacementTarget = b, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                int hien = TiLeGiaoDien.PhanTram;
                foreach (int p in XMEP.Core.GiaoDien.CoCuaSo.MucChon)
                {
                    var mi = new MenuItem { Header = p == 0 ? "Tự động (vừa màn hình)" : XMEP.Core.GiaoDien.CoCuaSo.Nhan(p), IsCheckable = true, IsChecked = p == hien };
                    int chon = p;
                    mi.Click += (s, e) => TiLeGiaoDien.Dat(chon);
                    menu.Items.Add(mi);
                }
                menu.Items.Add(new Separator());
                menu.Items.Add(new MenuItem { Header = "Ctrl + lăn chuột · Ctrl + / Ctrl − · Ctrl 0 = Tự động", IsEnabled = false });
                menu.IsOpen = true;
            });
            b.ToolTipOpening += (s, e) => b.ToolTip = "Tỷ lệ hộp thoại: " + XMEP.Core.GiaoDien.CoCuaSo.Nhan(TiLeGiaoDien.PhanTram)
                + " (đang " + Math.Round(ViTriCuaSo.LayTiLe(w) * 100) + " %) — Ctrl + lăn chuột để đổi, áp cho mọi hộp thoại X-MEP";
            return b;
        }

        internal static Button NutKhung(Window w, string kh, string goiY, Action bam)
        {
            var b = new Button { Style = (Style)w.FindResource("NutKhung"), Content = kh, ToolTip = goiY };
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            b.Click += (s, e) => bam();
            return b;
        }

        /// <summary>Hiện vào mềm: mờ → rõ + trượt nhẹ lên, trễ <paramref name="treMs"/> (danh sách hiện lần lượt).</summary>
        public static void HienVao(UIElement e, int treMs, double dichY = 8)
        {
            e.Opacity = 0;
            var t = new TranslateTransform(0, dichY);
            e.RenderTransform = t;
            var bd = TimeSpan.FromMilliseconds(treMs);
            e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)) { BeginTime = bd });
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(320)) { BeginTime = bd, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        /// <summary>Dải báo dịu bo tròn (vd "Đã hoàn tác", "Lỗi tool"): ký hiệu + chữ trên nền nhạt của mức.</summary>
        public static Border DaiBao(BangMau m, Muc muc, string kh, string noiDung)
        {
            var (nen, chu, vach) = m.TheoMuc(muc);
            var sp = new DockPanel();
            var k = KyHieu(kh, 14, vach);
            k.Margin = new Thickness(0, 1, 10, 0);
            k.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(k, Dock.Left);
            sp.Children.Add(k);
            sp.Children.Add(Chu(noiDung, 12.5, chu));
            return new Border { Background = nen, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 9, 14, 9), Child = sp };
        }

        /// <summary>Thẻ mặt sáng bo 16, viền dịu.</summary>
        public static Border The(BangMau m, UIElement noiDung, Thickness? dem = null)
            => new Border { Background = m.MatThe, BorderBrush = m.VienMem, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = dem ?? new Thickness(0), Child = noiDung };

        /// <summary>Đầu cửa sổ kiểu cũ (giữ cho chỗ còn dùng): ảnh lệnh + tên + dòng phụ.</summary>
        public static Grid TieuDe(BangMau m, ImageSource anh, string kyHieuThay, string ten, out TextBlock oTen, out TextBlock oPhu)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var o = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(12), Background = m.MatThe, BorderBrush = m.VienMem, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 12, 0) };
            DatAnh(o, anh, kyHieuThay, m);
            var cot = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            oTen = Chu(ten, 16, m.Chu, dam: true, xuongDong: false);
            oPhu = Chu("", 12, m.ChuPhu);
            cot.Children.Add(oTen);
            cot.Children.Add(oPhu);
            Grid.SetColumn(cot, 1);
            g.Children.Add(o);
            g.Children.Add(cot);
            return g;
        }

        /// <summary>Bộ thử: lưu ảnh PNG nội dung cửa sổ đang hiện (cả nền), tỉ lệ 1,5 cho nét — để xem giao diện thật không cần mở tay.</summary>
        internal static void ChupAnh(Window w, string tep, double tiLe = 1.5, int choMs = 0)
        {
            if (choMs > 0)
            {
                // cho hiệu ứng hiện vào / số đếm chạy xong: bơm vòng thông điệp (hiệu ứng WPF chỉ chạy khi dispatcher được tick)
                var khung = new System.Windows.Threading.DispatcherFrame();
                var hen = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, w.Dispatcher) { Interval = TimeSpan.FromMilliseconds(choMs) };
                hen.Tick += (s, e) => { hen.Stop(); khung.Continue = false; };
                hen.Start();
                System.Windows.Threading.Dispatcher.PushFrame(khung);
            }
            var fe = (FrameworkElement)w.Content;
            // cho WPF chạy hết việc dựng giao diện đang xếp hàng (DataGrid chia cột * sau một lượt dispatcher) rồi mới chụp
            w.Dispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
            double rong = fe.ActualWidth + fe.Margin.Left + fe.Margin.Right, cao = fe.ActualHeight + fe.Margin.Top + fe.Margin.Bottom;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(w.Background, null, new Rect(0, 0, rong, cao));
                dc.DrawRectangle(new VisualBrush(fe), null, new Rect(fe.Margin.Left, fe.Margin.Top, fe.ActualWidth, fe.ActualHeight));
            }
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(rong * tiLe), (int)Math.Ceiling(cao * tiLe), 96 * tiLe, 96 * tiLe, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using (var f = System.IO.File.Create(tep)) enc.Save(f);
        }

        static ResourceDictionary TaoKieu(BangMau m)
        {
            var x = KieuXaml
                .Replace("%CHU_PHU%", BangMau.Hex(m.CChuPhu)).Replace("%CHU%", BangMau.Hex(m.CChu))
                .Replace("%THE%", BangMau.Hex(m.CThe)).Replace("%NEN%", BangMau.Hex(m.CNen))
                .Replace("%VIEN_MANH%", BangMau.Hex(m.CVienManh)).Replace("%VIEN_MEM%", BangMau.Hex(m.CVienMem)).Replace("%VIEN%", BangMau.Hex(m.CVien))
                .Replace("%HOVER_MEM%", BangMau.Hex(m.CHoverMem)).Replace("%HOVER%", BangMau.Hex(m.CHover)).Replace("%NHAN%", BangMau.Hex(m.CNhan))
                .Replace("%CHON_MEM%", BangMau.Hex(m.CChonMem)).Replace("%CHON%", BangMau.Hex(m.CChon)).Replace("%MAT_THE%", BangMau.Hex(m.CMatThe))
                .Replace("%HOVER_NUT_KHUNG%", m.BocKL ? "#465561" : m.Toi ? "#33FF77A8" : "#FFFFE4EE")
                .Replace("%CHU_NUT_KHUNG%", m.BocKL ? "#D2DBE2" : BangMau.Hex(m.CChuPhu))
                .Replace("%CHU_RE_NUT_KHUNG%", m.BocKL ? "#F4F7F9" : BangMau.Hex(m.CChu))
                .Replace("%NEN_TIEU_DE_COT%", m.BocKL ? "#B9C0C5" : BangMau.Hex(m.CHoverMem))
                .Replace("%VIEN_TIEU_DE_COT%", m.BocKL ? "#8999A4" : BangMau.Hex(m.CVienMem))
                .Replace("%DO_DAY_VIEN_TIEU_DE_COT%", m.BocKL ? "0,0,1,1" : "0,0,0,1")
                .Replace("%NEN_HANG_CHON%", BangMau.Hex(m.BocKL ? BangMau.MauHangChonKL : m.CChonMem))
                .Replace("%NEN_HANG_LUOI%", BangMau.Hex(m.BocKL ? BangMau.MauNenBangKL : m.CMatThe))
                .Replace("%O_NHAP%", BangMau.Hex(m.COMoNhap)).Replace("%BONG%", m.Toi ? "0.45" : "0.16")
                .Replace("%MAU_DAM%", BangMau.Hex(m.CNhanMauDam)).Replace("%MAU%", BangMau.Hex(m.CNhanMau))
                .Replace("%HONG%", BangMau.Hex(m.CHong)).Replace("%TIM%", BangMau.Hex(m.CTim)).Replace("%THANH_CUON%", m.BocKL ? "#BCCDD9" : m.Toi ? "#4A4E66" : "#C9C3D9")
                .Replace("%NEN_CUON_DOC%", m.BocKL ? "#B4BEC6" : "Transparent")
                .Replace("%TAY_CUON_DOC%", m.BocKL ? "#A34F29" : m.Toi ? "#4A4E66" : "#C9C3D9")
                // nút mềm: nền trong mờ, viền hồng nhạt, rê chuột ửng hồng
                .Replace("%MEM_NEN%", m.BocKL ? "#C4C9CD" : m.Toi ? "#14FFFFFF" : "#B3FFFFFF")
                .Replace("%MEM_VIEN%", m.BocKL ? "#A2AAB1" : m.Toi ? "#55FF77A8" : "#66F0568C")
                .Replace("%MEM_HOVER%", m.BocKL ? "#B7C3CA" : m.Toi ? "#33FF77A8" : "#FFFFE4EE")
                .Replace("%CHU_RE_NUT_PHU%", m.BocKL
                    ? "<Setter TargetName='noiDung' Property='TextElement.Foreground' Value='#202832'/>" : string.Empty)
                .Replace("%NUT_DANG_DUNG%", m.BocKL ? TriggerNutDangDung.Replace("%NEN_NUT%", BangMau.Hex(m.CNhanMau))
                    .Replace("%NHAN_NUT%", XMEP.Revit.Lenh.NutSangKL.DangDung) : string.Empty);
            return (ResourceDictionary)XamlReader.Parse(x);
        }

        const string TriggerNutDangDung = @"<Trigger Property='AutomationProperties.ItemStatus' Value='%NHAN_NUT%'>
            <Setter TargetName='b' Property='Background' Value='%NEN_NUT%'/>
            <Setter TargetName='b' Property='BorderBrush' Value='%NEN_NUT%'/>
            <Setter TargetName='noiDung' Property='TextElement.Foreground' Value='#FFFFFF'/>
            <Setter Property='Opacity' Value='1'/>
          </Trigger>";

        const string KieuXaml = @"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='NutPhu' TargetType='Button'>
    <Setter Property='Foreground' Value='%CHU%'/>
    <Setter Property='Background' Value='%THE%'/>
    <Setter Property='BorderBrush' Value='%VIEN_MANH%'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Padding' Value='12,5'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value>
      <ControlTemplate TargetType='Button'>
        <Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='8' Padding='{TemplateBinding Padding}' SnapsToDevicePixels='True'>
          <ContentPresenter x:Name='noiDung' HorizontalAlignment='Center' VerticalAlignment='Center' RecognizesAccessKey='False'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='%HOVER%'/>%CHU_RE_NUT_PHU%</Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='%NHAN%'/>%CHU_RE_NUT_PHU%</Trigger>
          <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='%MAU%'/></Trigger>
          <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger>
          %NUT_DANG_DUNG%
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <Style x:Key='NutNho' TargetType='Button' BasedOn='{StaticResource NutPhu}'>
    <Setter Property='Padding' Value='10,2'/>
    <Setter Property='FontSize' Value='12'/>
  </Style>
  <Style x:Key='NutChinh' TargetType='Button'>
    <Setter Property='Foreground' Value='#FFFFFF'/>
    <Setter Property='Background' Value='%MAU%'/>
    <Setter Property='Padding' Value='14,5'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value>
      <ControlTemplate TargetType='Button'>
        <Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='8' Padding='{TemplateBinding Padding}' SnapsToDevicePixels='True'>
          <ContentPresenter x:Name='noiDung' HorizontalAlignment='Center' VerticalAlignment='Center' RecognizesAccessKey='False'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='%MAU_DAM%'/></Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.85'/></Trigger>
          <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger>
          %NUT_DANG_DUNG%
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <Style x:Key='NutMem' TargetType='Button'>
    <Setter Property='Foreground' Value='%CHU_PHU%'/>
    <Setter Property='Background' Value='%MEM_NEN%'/>
    <Setter Property='BorderBrush' Value='%MEM_VIEN%'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Padding' Value='14,5'/>
    <Setter Property='FontSize' Value='12.5'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value>
      <ControlTemplate TargetType='Button'>
        <Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='15' Padding='{TemplateBinding Padding}' SnapsToDevicePixels='True'>
          <ContentPresenter x:Name='noiDung' HorizontalAlignment='Center' VerticalAlignment='Center' RecognizesAccessKey='False'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='%MEM_HOVER%'/><Setter Property='Foreground' Value='%CHU%'/></Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.85'/></Trigger>
          <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.6'/></Trigger>
          %NUT_DANG_DUNG%
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <Style x:Key='NutRuc' TargetType='Button'>
    <Setter Property='Foreground' Value='#FFFFFF'/>
    <Setter Property='Padding' Value='16,6'/>
    <Setter Property='FontSize' Value='12.5'/>
    <Setter Property='FontWeight' Value='SemiBold'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value>
      <ControlTemplate TargetType='Button'>
        <Border x:Name='b' CornerRadius='15' Padding='{TemplateBinding Padding}' SnapsToDevicePixels='True'>
          <Border.Background><LinearGradientBrush StartPoint='0,0' EndPoint='1,1'><GradientStop Color='%MAU%' Offset='0'/><GradientStop Color='%HONG%' Offset='1'/></LinearGradientBrush></Border.Background>
          <Border.Effect><DropShadowEffect Color='%HONG%' BlurRadius='14' ShadowDepth='3' Direction='270' Opacity='0.35'/></Border.Effect>
          <ContentPresenter x:Name='noiDung' HorizontalAlignment='Center' VerticalAlignment='Center' RecognizesAccessKey='False'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.9'/></Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.78'/></Trigger>
          <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.5'/></Trigger>
          %NUT_DANG_DUNG%
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <Style x:Key='NutKhung' TargetType='Button'>
    <Setter Property='Foreground' Value='%CHU_NUT_KHUNG%'/>
    <Setter Property='Width' Value='34'/>
    <Setter Property='Height' Value='34'/>
    <Setter Property='FontFamily' Value='Segoe Fluent Icons, Segoe MDL2 Assets'/>
    <Setter Property='FontSize' Value='10.5'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value>
      <ControlTemplate TargetType='Button'>
        <Border x:Name='b' CornerRadius='17' Background='Transparent'>
          <ContentPresenter x:Name='noiDung' HorizontalAlignment='Center' VerticalAlignment='Center' RecognizesAccessKey='False'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='%HOVER_NUT_KHUNG%'/><Setter Property='Foreground' Value='%CHU_RE_NUT_KHUNG%'/></Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.8'/></Trigger>
          %NUT_DANG_DUNG%
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <Style x:Key='Loc' TargetType='RadioButton'>
    <Setter Property='Foreground' Value='%CHU_PHU%'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Margin' Value='0,0,6,0'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value>
      <ControlTemplate TargetType='RadioButton'>
        <Grid>
          <Border x:Name='nen' CornerRadius='15' Background='%MEM_NEN%' BorderBrush='%VIEN_MEM%' BorderThickness='1'/>
          <Border x:Name='ruc' CornerRadius='15' Opacity='0'>
            <Border.Background><LinearGradientBrush StartPoint='0,0' EndPoint='1,1'><GradientStop Color='%MAU%' Offset='0'/><GradientStop Color='%HONG%' Offset='0.6'/><GradientStop Color='%TIM%' Offset='1'/></LinearGradientBrush></Border.Background>
          </Border>
          <ContentPresenter Margin='14,5' VerticalAlignment='Center' RecognizesAccessKey='False'/>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='nen' Property='Background' Value='%MEM_HOVER%'/></Trigger>
          <Trigger Property='IsChecked' Value='True'><Setter TargetName='ruc' Property='Opacity' Value='1'/><Setter Property='Foreground' Value='#FFFFFF'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <Style x:Key='TieuDeCot' TargetType='DataGridColumnHeader'>
    <Setter Property='Background' Value='%NEN_TIEU_DE_COT%'/>
    <Setter Property='Foreground' Value='%CHU_PHU%'/>
    <Setter Property='FontWeight' Value='SemiBold'/>
    <Setter Property='Padding' Value='10,8'/>
    <Setter Property='BorderBrush' Value='%VIEN_TIEU_DE_COT%'/>
    <Setter Property='BorderThickness' Value='%DO_DAY_VIEN_TIEU_DE_COT%'/>
  </Style>
  <Style x:Key='HangLuoi' TargetType='DataGridRow'>
    <Setter Property='Background' Value='%NEN_HANG_LUOI%'/>
    <Style.Triggers>
      <Trigger Property='IsMouseOver' Value='True'><Setter Property='Background' Value='%HOVER_MEM%'/></Trigger>
      <Trigger Property='IsSelected' Value='True'><Setter Property='Background' Value='%NEN_HANG_CHON%'/></Trigger>
    </Style.Triggers>
  </Style>
  <Style x:Key='OLuoi' TargetType='DataGridCell'>
    <Setter Property='BorderThickness' Value='0'/>
    <Setter Property='Foreground' Value='%CHU%'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Style.Triggers>
      <Trigger Property='IsSelected' Value='True'><Setter Property='Background' Value='Transparent'/><Setter Property='Foreground' Value='%CHU%'/></Trigger>
    </Style.Triggers>
  </Style>
  <Style x:Key='ONhap' TargetType='TextBox'>
    <Setter Property='Background' Value='%MAT_THE%'/>
    <Setter Property='Foreground' Value='%CHU%'/>
    <Setter Property='BorderBrush' Value='%VIEN_MEM%'/>
    <Setter Property='Padding' Value='6,4'/>
    <Setter Property='VerticalContentAlignment' Value='Center'/>
  </Style>
  <!-- kiểu NGẦM (không khoá) cho ô chọn / thanh cuộn / ô nhập trong lưới: giao diện tối không còn mảng trắng của Windows -->
  <Style TargetType='ComboBoxItem'>
    <Setter Property='Foreground' Value='%CHU%'/>
    <Setter Property='Padding' Value='8,5'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value>
      <ControlTemplate TargetType='ComboBoxItem'>
        <Border x:Name='b' Background='Transparent' CornerRadius='6' Padding='{TemplateBinding Padding}'>
          <ContentPresenter/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='b' Property='Background' Value='%HOVER_MEM%'/></Trigger>
          <Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='Background' Value='%CHON_MEM%'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <!-- ô chọn: khung theo Background / BorderBrush (lệnh tô đỏ / vàng ô lỗi), mũi tên theo màu chữ; danh sách thả CÙNG nền tối/sáng của X-MEP
       (21/11 anh: danh sách trắng chữ sáng — mắt thường không đọc được) -->
  <Style TargetType='ComboBox'>
    <Setter Property='Foreground' Value='%CHU%'/>
    <Setter Property='Background' Value='%O_NHAP%'/>
    <Setter Property='BorderBrush' Value='%VIEN_MEM%'/>
    <Setter Property='MinHeight' Value='28'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value>
      <ControlTemplate TargetType='ComboBox'>
        <Grid>
          <Border x:Name='khung' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='7' SnapsToDevicePixels='True'/>
          <ToggleButton Focusable='False' ClickMode='Press' IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
            <ToggleButton.Template>
              <ControlTemplate TargetType='ToggleButton'>
                <Border Background='Transparent'>
                  <Path HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,10,0' Data='M0,0 L4,4 L8,0' StrokeThickness='1.6' Opacity='0.8'
                        Stroke='{Binding Foreground, RelativeSource={RelativeSource AncestorType=ComboBox}}'/>
                </Border>
              </ControlTemplate>
            </ToggleButton.Template>
          </ToggleButton>
          <ContentPresenter IsHitTestVisible='False' Margin='9,2,28,2' VerticalAlignment='Center' Content='{TemplateBinding SelectionBoxItem}'
                            ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' ContentStringFormat='{TemplateBinding SelectionBoxItemStringFormat}'/>
          <Popup x:Name='PART_Popup' IsOpen='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}' Placement='Bottom' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>
            <Border x:Name='nenTha' Background='%MAT_THE%' BorderBrush='%VIEN_MEM%' BorderThickness='1' CornerRadius='9' Padding='4' Margin='0,3,10,10'
                    MinWidth='{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}' MaxHeight='340'>
              <Border.Effect><DropShadowEffect BlurRadius='14' ShadowDepth='4' Direction='270' Opacity='%BONG%' Color='#000000'/></Border.Effect>
              <ScrollViewer KeyboardNavigation.DirectionalNavigation='Contained'><ItemsPresenter/></ScrollViewer>
            </Border>
          </Popup>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='khung' Property='BorderBrush' Value='%VIEN_MANH%'/></Trigger>
          <Trigger Property='IsKeyboardFocusWithin' Value='True'><Setter TargetName='khung' Property='BorderBrush' Value='%MAU%'/></Trigger>
          <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.5'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <Style TargetType='TextBox'>
    <Setter Property='Foreground' Value='%CHU%'/>
    <Setter Property='Background' Value='%O_NHAP%'/>
    <Setter Property='BorderBrush' Value='%VIEN_MEM%'/>
    <Setter Property='CaretBrush' Value='%CHU%'/>
    <Setter Property='SelectionBrush' Value='%MAU%'/>
    <Setter Property='Padding' Value='6,3'/>
    <Setter Property='MinHeight' Value='28'/>
    <Setter Property='VerticalContentAlignment' Value='Center'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value>
      <ControlTemplate TargetType='TextBox'>
        <Border x:Name='khung' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='7' SnapsToDevicePixels='True'>
          <ScrollViewer x:Name='PART_ContentHost' Margin='{TemplateBinding Padding}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}' Focusable='False'
                        HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Hidden'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='khung' Property='BorderBrush' Value='%VIEN_MANH%'/></Trigger>
          <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='khung' Property='BorderBrush' Value='%MAU%'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <!-- nút gạt đoạn (vd 'Cả view | Tự chọn'): nằm trong một khung bo chung, đoạn đang chọn tô chuyển sắc -->
  <Style x:Key='Doan' TargetType='RadioButton'>
    <Setter Property='Foreground' Value='%CHU_PHU%'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FontSize' Value='12.5'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value>
      <ControlTemplate TargetType='RadioButton'>
        <Grid>
          <Border x:Name='nen' CornerRadius='13' Background='Transparent'/>
          <Border x:Name='ruc' CornerRadius='13' Opacity='0'>
            <Border.Background><LinearGradientBrush StartPoint='0,0' EndPoint='1,1'><GradientStop Color='%MAU%' Offset='0'/><GradientStop Color='%HONG%' Offset='0.6'/><GradientStop Color='%TIM%' Offset='1'/></LinearGradientBrush></Border.Background>
          </Border>
          <ContentPresenter Margin='13,4' VerticalAlignment='Center' RecognizesAccessKey='False'/>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='nen' Property='Background' Value='%MEM_HOVER%'/></Trigger>
          <Trigger Property='IsChecked' Value='True'><Setter TargetName='ruc' Property='Opacity' Value='1'/><Setter Property='Foreground' Value='#FFFFFF'/><Setter Property='FontWeight' Value='SemiBold'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='10'/>
    <Setter Property='MinWidth' Value='10'/>
    <Setter Property='Background' Value='%NEN_CUON_DOC%'/>
    <Setter Property='Template'><Setter.Value>
      <ControlTemplate TargetType='ScrollBar'>
        <Border Background='{TemplateBinding Background}' CornerRadius='5'>
          <Track x:Name='PART_Track' IsDirectionReversed='True'>
            <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='%TAY_CUON_DOC%' CornerRadius='4' Margin='2'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
          </Track>
        </Border>
      </ControlTemplate>
    </Setter.Value></Setter>
    <Style.Triggers>
      <Trigger Property='Orientation' Value='Horizontal'>
        <Setter Property='Width' Value='Auto'/>
        <Setter Property='MinWidth' Value='0'/>
        <Setter Property='Height' Value='10'/>
        <Setter Property='MinHeight' Value='10'/>
        <Setter Property='Template'><Setter.Value>
          <ControlTemplate TargetType='ScrollBar'>
            <Border Background='%NEN_CUON_DOC%' CornerRadius='5'><Track x:Name='PART_Track'>
              <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='%TAY_CUON_DOC%' CornerRadius='4' Margin='2'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
            </Track></Border>
          </ControlTemplate>
        </Setter.Value></Setter>
      </Trigger>
    </Style.Triggers>
  </Style>
  <!-- thẻ chọn chế độ (cửa sổ chạy lệnh): viền chuyển sắc khi chọn -->
  <Style x:Key='TheChon' TargetType='RadioButton'>
    <Setter Property='Foreground' Value='%CHU%'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value>
      <ControlTemplate TargetType='RadioButton'>
        <Grid>
          <Border x:Name='nen' CornerRadius='14' Background='%MAT_THE%' BorderBrush='%VIEN_MEM%' BorderThickness='1.5'/>
          <Border x:Name='vien' CornerRadius='14' BorderThickness='2' Opacity='0'>
            <Border.BorderBrush><LinearGradientBrush StartPoint='0,0' EndPoint='1,1'><GradientStop Color='%MAU%' Offset='0'/><GradientStop Color='%HONG%' Offset='0.6'/><GradientStop Color='%TIM%' Offset='1'/></LinearGradientBrush></Border.BorderBrush>
          </Border>
          <ContentPresenter Margin='16,12' RecognizesAccessKey='False'/>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='nen' Property='Background' Value='%HOVER_MEM%'/></Trigger>
          <Trigger Property='IsChecked' Value='True'><Setter TargetName='vien' Property='Opacity' Value='1'/><Setter TargetName='nen' Property='Background' Value='%CHON_MEM%'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <Style TargetType='CheckBox'>
    <Setter Property='Foreground' Value='%CHU%'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value>
      <ControlTemplate TargetType='CheckBox'>
        <Grid Background='Transparent'>
          <Grid.ColumnDefinitions><ColumnDefinition Width='Auto'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions>
          <Border x:Name='o' Width='20' Height='20' CornerRadius='6' Background='%MAT_THE%' BorderBrush='%VIEN_MANH%' BorderThickness='1.5' VerticalAlignment='Top' Margin='0,1,10,0'>
            <Path x:Name='dau' Data='M4,10 L8,14 L16,5' Stroke='#FFFFFF' StrokeThickness='2.2' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed' Margin='-1,-1,0,0'/>
          </Border>
          <ContentPresenter Grid.Column='1' VerticalAlignment='Center' RecognizesAccessKey='False'/>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property='IsChecked' Value='True'>
            <Setter TargetName='o' Property='Background'><Setter.Value><LinearGradientBrush StartPoint='0,0' EndPoint='1,1'><GradientStop Color='%MAU%' Offset='0'/><GradientStop Color='%HONG%' Offset='1'/></LinearGradientBrush></Setter.Value></Setter>
            <Setter TargetName='o' Property='BorderThickness' Value='0'/>
            <Setter TargetName='dau' Property='Visibility' Value='Visible'/>
          </Trigger>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='o' Property='BorderBrush' Value='%HONG%'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
    }

    /// <summary>Số đếm chạy lên (0 → n, chậm dần) — ô tổng của cửa sổ kết quả.</summary>
    internal sealed class SoDem : TextBlock
    {
        static readonly CultureInfo Vi = new CultureInfo("vi-VN");

        public static readonly DependencyProperty GiaTriProperty = DependencyProperty.Register(nameof(GiaTri), typeof(double), typeof(SoDem),
            new PropertyMetadata(0.0, (d, e) => ((SoDem)d).Text = Math.Round((double)e.NewValue).ToString("N0", Vi)));

        public SoDem() { Text = "0"; }

        public double GiaTri { get => (double)GetValue(GiaTriProperty); set => SetValue(GiaTriProperty, value); }

        public void DemToi(double n, int ms = 750, int treMs = 0)
            => BeginAnimation(GiaTriProperty, new DoubleAnimation(0, n, TimeSpan.FromMilliseconds(ms))
            { BeginTime = TimeSpan.FromMilliseconds(treMs), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

        /// <summary>Trượt từ số đang hiện tới số mới (sau Sửa / Bỏ qua trên bảng kết quả).</summary>
        public void DoiToi(double n, int ms = 450)
            => BeginAnimation(GiaTriProperty, new DoubleAnimation(n, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
}
