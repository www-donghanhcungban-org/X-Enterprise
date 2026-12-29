using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// Biểu tượng nút ribbon.
    ///  - <see cref="Gan"/>: icon PNG của gói đã chốt (ICON_REVIT 21/11, kiểu CAMduct), nhúng trong DLL — xem Icons\00_DOC_TRUOC.txt.
    ///  - <see cref="Tao"/>: icon chữ tạm (ô màu + 2 chữ) cho lệnh gói chưa có icon, và để dự phòng khi thiếu ảnh.
    /// </summary>
    internal static class BieuTuong
    {
        public static readonly Color Hvac = Color.FromRgb(0xE0, 0x7A, 0x1F);
        public static readonly Color Chung = Color.FromRgb(0x4A, 0x5A, 0x6A);

        /// <summary>Tiền tố tên tài nguyên nhúng (csproj: LogicalName="XMEP.Icons.%(Filename)%(Extension)").</summary>
        public const string TienTo = "XMEP.Icons.";

        /// <summary>
        /// Gắn icon <paramref name="ten"/> (vd "hvac_ong_gio") cho nút: Image 16, LargeImage 32, ToolTipImage 256.
        /// Màn hình phóng &gt; 100 % dùng bản _hd (vẽ 2×, ghi 192 dpi → vẫn chiếm đúng 16 / 32 DIP nhưng nét gấp đôi).
        /// Thiếu ảnh (lỗi đóng gói) → ghi loi.txt và dùng icon chữ, nút vẫn có icon (không im lặng).
        /// </summary>
        public static void Gan(PushButtonData nut, string ten, string vietTat, Color mau)
        {
            bool hd = HeSoManHinh() > 1.01;
            var nho = (hd ? Nap(ten + "_16_hd") : null) ?? Nap(ten + "_16");
            var lon = (hd ? Nap(ten + "_32_hd") : null) ?? Nap(ten + "_32");
            if (nho == null || lon == null)
                NhatKy.Loi("Khởi động: icon " + ten, new InvalidOperationException("DLL thiếu tài nguyên " + TienTo + ten + "_16/_32.png — dùng icon chữ \"" + vietTat + "\""));
            nut.Image = (ImageSource)nho ?? Tao(vietTat, mau, 16);
            nut.LargeImage = (ImageSource)lon ?? Tao(vietTat, mau, 32);
            var goiY = Nap(ten + "_tooltip");
            if (goiY != null) nut.ToolTipImage = goiY;
        }

        static Dictionary<string, string> _ganLenh;

        /// <summary>
        /// Icon gắn cho lệnh theo Icons\gan_lenh.txt (nhúng "XMEP.GanIcon.txt": "<tên lớp lệnh> = <tên icon>"); null = chưa gắn.
        /// Anh chốt icon mới bên phiên vẽ icon → tools\nhan-icon.ps1 nhận gói, sửa dòng gắn, build lại — không sửa mã.
        /// </summary>
        public static string IconChoLenh(Type lenh)
        {
            if (_ganLenh == null)
            {
                var d = new Dictionary<string, string>(StringComparer.Ordinal);
                using (var s = typeof(BieuTuong).Assembly.GetManifestResourceStream("XMEP.GanIcon.txt"))
                {
                    if (s == null) NhatKy.Loi("Khởi động: gắn icon", new InvalidOperationException("DLL thiếu tài nguyên XMEP.GanIcon.txt (Icons\\gan_lenh.txt) — mọi nút dùng icon mặc định trong mã"));
                    else
                        using (var r = new System.IO.StreamReader(s, System.Text.Encoding.UTF8))
                        {
                            string dong;
                            while ((dong = r.ReadLine()) != null)
                            {
                                var t = dong.Trim();
                                if (t.Length == 0 || t[0] == '#') continue;
                                int i = t.IndexOf('=');
                                if (i > 0) d[t.Substring(0, i).Trim()] = t.Substring(i + 1).Trim();
                            }
                        }
                }
                _ganLenh = d;
            }
            return _ganLenh.TryGetValue(lenh.FullName ?? "", out var icon) && icon.Length > 0 ? icon : null;
        }

        static readonly Dictionary<string, string> _iconLenh = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Ghi icon của lệnh theo TÊN LỆNH trong báo cáo (App gọi khi tạo nút) → cửa sổ kết quả hiện đúng ảnh lệnh.</summary>
        public static void GhiIconLenh(string tenLenh, string icon)
        {
            if (!string.IsNullOrEmpty(tenLenh) && !string.IsNullOrEmpty(icon)) _iconLenh[tenLenh] = icon;
        }

        /// <summary>Ảnh lớn (256 px) của lệnh cho tiêu đề cửa sổ kết quả; null nếu lệnh chưa có icon.</summary>
        public static ImageSource AnhLenh(string tenLenh)
            => tenLenh != null && _iconLenh.TryGetValue(tenLenh, out var icon) ? Nap(icon + "_tooltip") : null;

        /// <summary>Tiền tố hình minh hoạ hộp thoại (csproj: MinhHoa\*.png → "XMEP.MinhHoa.&lt;tên&gt;.png") — riêng với icon (bộ thử icon kiểm 5 cỡ / DIP).</summary>
        public const string TienToMinhHoa = "XMEP.MinhHoa.";

        /// <summary>Đọc một PNG nhúng (tên không đuôi, vd "hvac_dim_32_hd"); null nếu DLL không có. Giữ DPI của tệp (PngBitmapDecoder).</summary>
        public static BitmapSource Nap(string ten) => NapTaiNguyen(TienTo + ten + ".png");

        /// <summary>Hình minh hoạ hộp thoại (vd "minh_hoa_ong_gio", 480×270 DIP @192 dpi); null nếu DLL không có.</summary>
        public static BitmapSource NapMinhHoa(string ten) => NapTaiNguyen(TienToMinhHoa + ten + ".png");

        static BitmapSource NapTaiNguyen(string tenTaiNguyen)
        {
            using (var s = typeof(BieuTuong).Assembly.GetManifestResourceStream(tenTaiNguyen))
            {
                if (s == null) return null;
                var dec = new PngBitmapDecoder(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapSource anh = dec.Frames[0];
                anh.Freeze();
                return anh;
            }
        }

        /// <summary>Hệ số phóng màn hình của hệ thống (1,0 = 100 %, 1,5 = 150 %). Lúc OnStartup chưa có cửa sổ → đọc DPI hệ thống qua WPF.</summary>
        static double HeSoManHinh() => VisualTreeHelper.GetDpi(new DrawingVisual()).DpiScaleX;

        /// <summary>Icon chữ tạm: ô màu theo hệ + 2 chữ viết tắt, vẽ 2× điểm ảnh (192 dpi) để màn 150 % vẫn nét.</summary>
        public static ImageSource Tao(string chu, Color mau, int dip)
        {
            int px = dip * 2;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                double bo = dip * 0.18;
                dc.DrawRoundedRectangle(new SolidColorBrush(mau), null, new Rect(0.5, 0.5, dip - 1, dip - 1), bo, bo);
                var ft = new FormattedText(chu, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                    dip * (chu.Length > 2 ? 0.34 : 0.44), Brushes.White, 2.0);
                dc.DrawText(ft, new Point((dip - ft.Width) / 2, (dip - ft.Height) / 2));
            }
            var bmp = new RenderTargetBitmap(px, px, 192, 192, PixelFormats.Pbgra32);
            bmp.Render(dv);
            bmp.Freeze();
            return bmp;
        }
    }
}
