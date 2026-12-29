using System;
using System.IO;
using XMEP.Core.GiaoDien;

namespace XMEP.Revit.Khung
{
    /// <summary>Cài đặt giao diện của NGƯỜI DÙNG (mọi dự án) — XmlSerializer cần lớp public có setter.</summary>
    public sealed class CaiDatGiaoDien
    {
        /// <summary>0 = Tự động (vừa màn hình đang có Revit); khác = phần trăm cố định.</summary>
        public int TiLePhanTram { get; set; }
    }

    /// <summary>
    /// TỶ LỆ HỘP THOẠI do người dùng chọn — áp cho MỌI cửa sổ X-MEP (anh 23/11: "tỷ lệ hộp thoại mặc định hoặc tự động để tương lai tool phát triển cho
    /// cộng đồng"). Mặc định Tự động; đổi bằng nút kính lúp ở đầu cửa sổ, Ctrl + lăn chuột, Ctrl + / Ctrl − / Ctrl 0 (về Tự động). Lưu ở
    /// %LOCALAPPDATA%\X-Enterprise\MEP\Professional\cai_dat\GiaoDien.xml (cấp người dùng); đổi xong mọi cửa sổ đang mở co / giãn lại ngay (<see cref="DaDoi"/>).
    /// </summary>
    internal static class TiLeGiaoDien
    {
        public const string Khoa = "GiaoDien";
        static readonly object Khoa_ = new object();
        static int? _phanTram;

        /// <summary>Đổi tỷ lệ xong (gọi trên luồng đã đổi — người nghe tự chuyển về luồng cửa sổ của mình).</summary>
        public static event Action DaDoi;

        /// <summary>0 = Tự động; khác = phần trăm người dùng chọn.</summary>
        public static int PhanTram
        {
            get
            {
                lock (Khoa_)
                {
                    if (_phanTram == null)
                    {
                        var c = CaiDat.DocCap<CaiDatGiaoDien>(Khoa, null, false, out _, out _);
                        _phanTram = Chuan(c?.TiLePhanTram ?? 0);
                    }
                    return _phanTram.Value;
                }
            }
        }

        static int Chuan(int p) => p <= 0 ? 0 : Math.Max(CoCuaSo.PhanTramMin, Math.Min(CoCuaSo.PhanTramMax, p));

        /// <summary>Đặt tỷ lệ (0 = Tự động), lưu cấp người dùng, báo mọi cửa sổ đang mở.</summary>
        public static void Dat(int phanTram)
        {
            int p = Chuan(phanTram);
            lock (Khoa_)
            {
                if (_phanTram == p) return;
                _phanTram = p;
            }
            try { CaiDat.Luu(Khoa, new CaiDatGiaoDien { TiLePhanTram = p }, null, false); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
            {
                NhatKy.Loi("Lưu tỷ lệ hộp thoại", ex);
            }
            DaDoi?.Invoke();
        }

        /// <summary>Bộ thử: quên giá trị đã đọc (đọc lại từ thư mục cài đặt hiện hành ở lần sau).</summary>
        internal static void QuenDaDoc()
        {
            lock (Khoa_) _phanTram = null;
        }
    }
}
