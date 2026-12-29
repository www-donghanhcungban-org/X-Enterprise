using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using XMEP.Core.GiaoDien;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// HỘP THOẠI GIỮA MÀN HÌNH + CỠ CÂN ĐỐI (anh 23/11: "vị trí xuất hiện hộp thoại là tâm màn hình … tự nhận diện màn hình tỷ lệ 150 % hoặc
    /// 100 %"). Đo 23/11: laptop 2560×1600 150 % là màn CHÍNH, màn rời 2560×1440 100 % bên phải; Revit 2024 chỉ biết DPI màn chính (system-aware,
    /// 144) — WPF tính DIP theo 150 % ở mọi màn, Windows co ảnh khi cửa sổ nằm màn 100 %. Bản cũ lấy SystemParameters.WorkArea (vùng làm việc màn
    /// CHÍNH) để giới hạn / kéo cửa sổ → Revit ở màn rời thì hộp thoại bị đẩy lên sát mép trên.
    /// Cách làm: màn hình = màn đang có cửa sổ Revit (MonitorFromWindow; không có thì màn có con trỏ); vùng làm việc lấy bằng GetMonitorInfo trên
    /// luồng giao diện (cùng hệ toạ độ với WPF) ÷ tỉ lệ DIP của cửa sổ → cỡ co / giãn theo <see cref="CoCuaSo.TiLe"/>, đặt GIỮA vùng ở lần bố cục
    /// đầu; sau đó đổi cao (SizeToContent) giữ mép trên, chỉ kéo lên khi tràn đáy màn đang chứa hộp thoại.
    /// </summary>
    internal static class ViTriCuaSo
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO mi);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT pt);
        const uint GanNhat = 2;   // MONITOR_DEFAULTTONEAREST

        /// <summary>Cửa sổ Revit của tiến trình này (bộ thử / lệnh không truyền owner).</summary>
        static IntPtr CuaSoRevit()
        {
            try { return Process.GetCurrentProcess().MainWindowHandle; }
            catch (InvalidOperationException) { return IntPtr.Zero; }
        }

        /// <summary>Vùng làm việc (DIP WPF) của màn hình chứa cửa sổ <paramref name="owner"/> (0 = cửa sổ Revit; không có → màn có con trỏ; lỗi → màn chính).</summary>
        internal static Rect VungLamViec(Visual w, IntPtr owner)
        {
            try
            {
                if (owner == IntPtr.Zero) owner = CuaSoRevit();
                IntPtr mon = owner != IntPtr.Zero ? MonitorFromWindow(owner, GanNhat) : IntPtr.Zero;
                if (mon == IntPtr.Zero && GetCursorPos(out var p)) mon = MonitorFromPoint(p, GanNhat);
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref mi) && mi.rcWork.R > mi.rcWork.L && mi.rcWork.B > mi.rcWork.T)
                {
                    var dpi = VisualTreeHelper.GetDpi(w);
                    double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1, sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
                    return new Rect(mi.rcWork.L / sx, mi.rcWork.T / sy, (mi.rcWork.R - mi.rcWork.L) / sx, (mi.rcWork.B - mi.rcWork.T) / sy);
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is InvalidOperationException) { }
            return SystemParameters.WorkArea;
        }

        /// <summary>Tỉ lệ đang áp cho cửa sổ (nút tỷ lệ, Ctrl + lăn chuột, bộ thử đọc).</summary>
        internal static readonly DependencyProperty TiLeProperty =
            DependencyProperty.RegisterAttached("TiLeXMEP", typeof(double), typeof(ViTriCuaSo), new PropertyMetadata(1.0));

        internal static double LayTiLe(Window w) => w == null ? 1 : (double)w.GetValue(TiLeProperty);

        /// <summary>
        /// Hộp thoại cao theo nội dung (SizeToContent.Height): <paramref name="noiDung"/> co / giãn (LayoutTransform), rộng = <paramref name="rongChuan"/>
        /// × tỉ lệ, cao tối đa = vùng làm việc, đặt GIỮA màn hình có Revit. Gọi TRƯỚC ShowDialog / Show. Trả tỉ lệ đã áp.
        /// </summary>
        internal static double CanGiua(Window w, FrameworkElement noiDung, IntPtr owner, double rongChuan, double caoChuan)
            => Gan(w, noiDung, owner, rongChuan, caoChuan, false);

        /// <summary>
        /// Cửa sổ LỚN đổi cỡ được (danh sách bốc KL, bảng kết quả): cỡ thiết kế <paramref name="rongChuan"/> × <paramref name="caoChuan"/> × tỉ lệ nhưng
        /// không quá vùng làm việc; nội dung co / giãn theo tỉ lệ; đặt GIỮA màn hình có Revit.
        /// </summary>
        /// <param name="viTri">
        /// Cửa sổ tự chọn chỗ (DIP) theo vùng làm việc màn có Revit — vd danh sách Bốc KL: dải dưới màn / chỗ anh đặt lần trước. null = giữa màn.
        /// Có <paramref name="viTri"/> thì đổi tỷ lệ chỉ co / giãn NỘI DUNG, giữ nguyên chỗ + cỡ cửa sổ anh đã đặt.
        /// </param>
        internal static double CanGiuaLon(Window w, FrameworkElement noiDung, IntPtr owner, double rongChuan, double caoChuan, Func<Rect, Rect> viTri = null)
            => Gan(w, noiDung, owner, rongChuan, caoChuan, true, viTri);

        [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref RECT rc, uint flags);

        /// <summary>Hình chữ nhật (DIP) có nằm trên một màn hình đang cắm không (chỗ lưu lần trước có thể ở màn đã rút).</summary>
        internal static bool TrenManHinh(Visual w, Rect r)
        {
            try
            {
                var dpi = VisualTreeHelper.GetDpi(w);
                double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1, sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
                var rc = new RECT { L = (int)(r.Left * sx), T = (int)(r.Top * sy), R = (int)(r.Right * sx), B = (int)(r.Bottom * sy) };
                return MonitorFromRect(ref rc, 0) != IntPtr.Zero;   // MONITOR_DEFAULTTONULL
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is InvalidOperationException) { return false; }
        }

        /// <summary>
        /// Vùng làm việc (DIP WPF) của màn CHỨA hình chữ nhật <paramref name="r"/> (DIP): màn giao nhiều nhất, không giao thì màn gần nhất; lỗi → màn
        /// chính. Kẹp chỗ nhớ cửa sổ theo màn của CHÍNH nó, không theo màn Revit — giữ ý #24 (soát 23/11 chiều #6).
        /// </summary>
        internal static Rect VungLamViecCua(Visual w, Rect r)
        {
            try
            {
                var dpi = VisualTreeHelper.GetDpi(w);
                double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1, sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
                var rc = new RECT { L = (int)(r.Left * sx), T = (int)(r.Top * sy), R = (int)(r.Right * sx), B = (int)(r.Bottom * sy) };
                IntPtr mon = MonitorFromRect(ref rc, GanNhat);
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref mi) && mi.rcWork.R > mi.rcWork.L && mi.rcWork.B > mi.rcWork.T)
                    return new Rect(mi.rcWork.L / sx, mi.rcWork.T / sy, (mi.rcWork.R - mi.rcWork.L) / sx, (mi.rcWork.B - mi.rcWork.T) / sy);
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is InvalidOperationException) { }
            return SystemParameters.WorkArea;
        }

        /// <summary>
        /// Kẹp chỗ + cỡ <paramref name="r"/> (DIP) vào vùng làm việc của màn CHỨA nó (<see cref="CoCuaSo.KepDoan"/> cả 2 chiều): cỡ không quá vùng, dời
        /// cho lọt — đổi độ phân giải / tỷ lệ Windows / taskbar, đổi màn rời, kéo mép dưới đè taskbar thì hàng chân vẫn thấy (soát 23/11 chiều #6).
        /// Không đặt MaxHeight (giữ ý #24).
        /// </summary>
        internal static Rect KepVaoManChua(Visual w, Rect r)
        {
            var v = VungLamViecCua(w, r);
            var doc = CoCuaSo.KepDoan(r.Top, r.Height, v.Top, v.Height);
            var ngang = CoCuaSo.KepDoan(r.Left, r.Width, v.Left, v.Width);
            return new Rect(ngang.dau, doc.dau, ngang.co, doc.co);
        }

        static double Ap(Window w, FrameworkElement noiDung, Rect vung, double rongChuan, double caoChuan, bool lon, bool chiNoiDung = false)
        {
            double s = CoCuaSo.TiLe(vung.Width, vung.Height, rongChuan, caoChuan, TiLeGiaoDien.PhanTram, lon);
            noiDung.LayoutTransform = Math.Abs(s - 1) > 1e-3 ? new ScaleTransform(s, s) : null;
            w.SetValue(TiLeProperty, s);
            if (chiNoiDung) return s;
            // hộp thoại nhỏ (NoResize + SizeToContent): cao tối đa = vùng làm việc để thân dài thì cuộn. Cửa sổ LỚN đổi cỡ được: vùng chỉ dùng tính cỡ
            // ban đầu — KHÔNG chốt MaxHeight theo màn lúc mở (soát 23/11 #24: kéo sang màn cao hơn rồi phóng to bị lùn; chỗ + cỡ nhớ từ màn cao hơn
            // bị kẹp lại, LuuViTri lưu luôn cỡ đã kẹp)
            if (!lon) w.MaxHeight = vung.Height;
            if (lon)
            {
                w.Width = Math.Min(Math.Round(rongChuan * s), vung.Width);
                w.Height = Math.Min(Math.Round(caoChuan * s), vung.Height);
                if (w.MinWidth > w.Width) w.MinWidth = w.Width;
                if (w.MinHeight > w.Height) w.MinHeight = w.Height;
            }
            else
            {
                // cửa sổ ĐÃ HIỆN + WindowChrome GlassFrameThickness 0 (khung mềm X-MEP) + SizeToContent: WPF bỏ qua Width gán bằng mã (thử 23/11:
                // 862 → gán 1148 vẫn 862). Tạm SizeToContent = Manual khi gán rồi trả lại — cao vẫn theo nội dung.
                double rong = Math.Round(rongChuan * s);
                var stc = w.SizeToContent;
                if (w.IsLoaded && stc != SizeToContent.Manual)
                {
                    w.SizeToContent = SizeToContent.Manual;
                    w.Width = rong;
                    w.SizeToContent = stc;
                }
                else w.Width = rong;
            }
            return s;
        }

        static double Gan(Window w, FrameworkElement noiDung, IntPtr owner, double rongChuan, double caoChuan, bool lon, Func<Rect, Rect> viTri = null)
        {
            var vung = VungLamViec(w, owner);
            double s = Ap(w, noiDung, vung, rongChuan, caoChuan, lon);
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            if (viTri != null)
            {
                // cửa sổ TỰ CHỌN CHỖ: đặt đúng hình chữ nhật trả về; đổi tỷ lệ chỉ co / giãn nội dung (giữ chỗ + cỡ anh đã kéo)
                var rc = viTri(vung);
                w.Width = rc.Width; w.Height = rc.Height; w.Left = rc.Left; w.Top = rc.Top;
                if (w.MinWidth > w.Width) w.MinWidth = w.Width;
                if (w.MinHeight > w.Height) w.MinHeight = w.Height;
                Action doiNoiDung = () => w.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { Ap(w, noiDung, VungLamViec(w, new System.Windows.Interop.WindowInteropHelper(w).Handle), rongChuan, caoChuan, lon, true); }
                    catch (InvalidOperationException ex) { NhatKy.Loi("Áp lại tỷ lệ hộp thoại", ex); }
                }));
                TiLeGiaoDien.DaDoi += doiNoiDung;
                w.Closed += (o, e) => TiLeGiaoDien.DaDoi -= doiNoiDung;
                GanPhimTiLe(w);
                return s;
            }
            // GIỮA màn chỉ ở lần bố cục ĐẦU (trước khi hiện xong). Sau đó đổi cao (dòng báo khi gõ, đổi phần / vùng, thêm dòng) GIỮ mép trên — canh
            // giữa lại làm hộp thoại nhảy lúc đang gõ và nút vừa bấm chạy khỏi con trỏ (soát 23/11); chỉ kéo lên khi tràn đáy vùng làm việc của màn
            // ĐANG chứa hộp thoại (anh kéo sang màn kia thì theo màn đó)
            bool daHien = false;
            w.Left = CoCuaSo.Giua(vung.Left, vung.Width, w.Width);
            w.Top = CoCuaSo.Giua(vung.Top, vung.Height, Math.Min(lon ? w.Height : caoChuan * s, vung.Height));
            w.ContentRendered += (o, e) => daHien = true;
            w.SizeChanged += (o, e) =>
            {
                if (!daHien)
                {
                    w.Left = CoCuaSo.Giua(vung.Left, vung.Width, w.ActualWidth);
                    w.Top = CoCuaSo.Giua(vung.Top, vung.Height, w.ActualHeight);
                    return;
                }
                // cửa sổ LỚN: đổi cỡ chỉ do anh kéo mép / phóng to (hoặc "doi" đã tự kéo vào màn) — không cập nhật MaxHeight, không kéo Top lên giữa lúc
                // đang kéo mép dưới (soát 23/11 #24: cửa sổ giật qua lại, mép dưới không theo chuột)
                if (lon) return;
                var nay = VungLamViec(w, new System.Windows.Interop.WindowInteropHelper(w).Handle);
                if (Math.Abs(w.MaxHeight - nay.Height) > 0.5) w.MaxHeight = nay.Height;
                if (w.Top + w.ActualHeight > nay.Bottom) w.Top = Math.Max(nay.Top, nay.Bottom - w.ActualHeight);
            };
            // người dùng đổi tỷ lệ khi cửa sổ đang mở: áp lại trên LUỒNG CỬA SỔ (cửa sổ tiến trình chạy luồng riêng), GIỮ TÂM, kéo lại vào màn
            Action doi = () => w.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var nay = VungLamViec(w, new System.Windows.Interop.WindowInteropHelper(w).Handle);
                    double cx = w.Left + w.ActualWidth / 2, cy = w.Top + w.ActualHeight / 2;
                    Ap(w, noiDung, nay, rongChuan, caoChuan, lon);
                    w.UpdateLayout();
                    w.Left = Math.Max(nay.Left, Math.Min(cx - w.ActualWidth / 2, nay.Right - w.ActualWidth));
                    w.Top = Math.Max(nay.Top, Math.Min(cy - w.ActualHeight / 2, nay.Bottom - w.ActualHeight));
                }
                catch (InvalidOperationException ex) { NhatKy.Loi("Áp lại tỷ lệ hộp thoại", ex); }
            }));
            TiLeGiaoDien.DaDoi += doi;
            w.Closed += (o, e) => TiLeGiaoDien.DaDoi -= doi;
            GanPhimTiLe(w);
            return s;
        }

        /// <summary>
        /// Ctrl + lăn chuột / Ctrl + / Ctrl − đổi tỷ lệ (áp mọi cửa sổ X-MEP), Ctrl 0 về Tự động. Bước tính cả mức anh đã chọn: hộp đang bị kẹp cho lọt
        /// màn thì lăn LÊN không hạ mức chung (soát 23/11 #22: 100 % → 90 làm mọi hộp thoại khác nhỏ lại).
        /// </summary>
        static void GanPhimTiLe(Window w)
        {
            w.PreviewKeyDown += (o, e) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                int p;
                if (e.Key == Key.OemPlus || e.Key == Key.Add) p = BuocTiLe(w, +1);
                else if (e.Key == Key.OemMinus || e.Key == Key.Subtract) p = BuocTiLe(w, -1);
                else if (e.Key == Key.D0 || e.Key == Key.NumPad0) { p = 0; QuenMucNho(); }
                else return;
                e.Handled = true;
                TiLeGiaoDien.Dat(p);
            };
            w.PreviewMouseWheel += (o, e) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                e.Handled = true;
                TiLeGiaoDien.Dat(BuocTiLe(w, e.Delta > 0 ? +1 : -1));
            };
        }

        static readonly object _khoaMuc = new object();
        /// <summary>Mức chung TRƯỚC lần Ctrl − hạ trên hộp bị kẹp (0 = không nhớ) — chỉ trong phiên, không lưu tệp (soát 23/11 chiều #5).</summary>
        static int _mucTruocKhiHa;
        /// <summary>Mức chung do chính phím Ctrl đặt lần cuối (−1 = chưa): mức chung khác số này (anh chọn ở menu kính lúp, đọc lại tệp cài đặt) → quên mức nhớ.</summary>
        static int _mucPhimDat = -1;

        static void QuenMucNho()
        {
            lock (_khoaMuc)
            {
                _mucTruocKhiHa = 0;
                _mucPhimDat = -1;
            }
        }

        /// <summary>
        /// Mức phần trăm sau một bước Ctrl trên cửa sổ <paramref name="w"/> (bộ thử gọi đúng hàm phím tắt dùng; nơi gọi đặt <see cref="TiLeGiaoDien.Dat"/>
        /// đúng số trả về). Nhớ mức trước lần Ctrl − trên hộp bị kẹp để Ctrl + trả lại (soát 23/11 chiều #5: Ctrl −, Ctrl +, Ctrl + trước đây kẹt 125 thay
        /// 150 → mọi hộp thoại khác nhỏ đi).
        /// </summary>
        internal static int BuocTiLe(Window w, int huong)
        {
            int dat = TiLeGiaoDien.PhanTram;
            double tl = LayTiLe(w);
            lock (_khoaMuc)
            {
                if (dat != _mucPhimDat) _mucTruocKhiHa = 0;
                int p = CoCuaSo.Buoc(tl, huong, dat, _mucTruocKhiHa);
                _mucTruocKhiHa = CoCuaSo.NhoMucTruocKhiHa(tl, huong, dat, p, _mucTruocKhiHa);
                _mucPhimDat = p;
                return p;
            }
        }
    }
}
