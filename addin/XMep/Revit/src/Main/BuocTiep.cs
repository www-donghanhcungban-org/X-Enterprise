using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// Bước tiếp theo sau một lệnh, chạy khi anh bấm "Xong" trên bảng kết quả (anh 21/11: Đổi kiểu xong → đóng bảng kết quả thì trở lại
    /// hộp thoại để làm bước tiếp là Chia đốt). Lệnh gán vào <see cref="NguCanh.TiepTheo"/>; khung chỉ đưa ra bảng kết quả khi lệnh chạy xong.
    /// </summary>
    internal sealed class BuocTiep
    {
        /// <summary>Tên bước (gợi ý trên nút Xong), vd "Chia đốt".</summary>
        public string Ten;
        public string NhanNut;
        public string GoiY;
        public Action<UIApplication> Chay;
    }

    /// <summary>Chạy bước tiếp theo từ cửa sổ không modal (bảng kết quả) qua ExternalEvent — lệnh Revit chỉ chạy trong ngữ cảnh API.</summary>
    internal sealed class ChayBuocTiep : IExternalEventHandler
    {
        static readonly ChayBuocTiep Mot = new ChayBuocTiep();
        static ExternalEvent _suKien;
        BuocTiep _buoc;
        Document _doc;

        /// <summary>Gọi trong App.OnStartup (ExternalEvent phải tạo trong ngữ cảnh API).</summary>
        internal static void TaoSuKien() => _suKien = ExternalEvent.Create(Mot);

        /// <summary>Bộ thử: tên bước được yêu cầu lần cuối.</summary>
        internal static string YeuCuoi { get; private set; }

        /// <summary>Yêu cầu chạy <paramref name="b"/> khi Revit rảnh. false = không gửi được (X-MEP chưa khởi động đủ / Revit từ chối).</summary>
        internal static bool Yeu(BuocTiep b, Document doc)
        {
            if (b?.Chay == null) return false;
            YeuCuoi = b.Ten;
            if (_suKien == null || Mot._buoc != null) return false;
            Mot._buoc = b;
            Mot._doc = doc;
            var kq = _suKien.Raise();
            if (kq == ExternalEventRequest.Accepted || kq == ExternalEventRequest.Pending) return true;
            Mot._buoc = null;
            Mot._doc = null;
            return false;
        }

        public void Execute(UIApplication app)
        {
            var b = _buoc;
            var doc = _doc;
            _buoc = null;
            _doc = null;
            if (b == null) return;
            if (!Compat.CungTaiLieu(app.ActiveUIDocument?.Document, doc))
            {
                TaskDialog.Show("X-MEP", "Bước tiếp theo thuộc mô hình của bảng kết quả. Mở đúng mô hình và chạy lại lệnh.");
                return;
            }
            try { b.Chay(app); }
            catch (Exception ex) { NhatKy.Loi("Bước tiếp: " + b.Ten, ex); }
        }

        public string GetName() => "X-MEP – bước tiếp theo";
    }
}
