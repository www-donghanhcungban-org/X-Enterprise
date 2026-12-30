using System;
using System.Globalization;
using System.IO;
using System.Reflection;

namespace XMEP.Revit.Lenh
{
    internal static class ExcelAnToan
    {
        internal static bool ChoPhepTuMo(string path) =>
            string.Equals(Path.GetExtension(path), ".xlsx", StringComparison.OrdinalIgnoreCase);

        internal static void YeuCauXlsx(string path)
        {
            if (!ChoPhepTuMo(path)) throw new ArgumentException("Hãy lưu bảng Excel với đuôi .xlsx.");
        }

        // Tuần tự hóa bước công bố trong cùng tiến trình. Không giữ khóa khi tạo workbook.
        private static readonly object KhoaCongBo = new object();

        private static void CongBo(string temp, string dest)
        {
            // Vẫn dùng Move không ghi đè để bảo vệ đích do tiến trình khác tạo.
            lock (KhoaCongBo) File.Move(temp, dest);
        }

        internal static string LuuKhongTrung(string temp, string path)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var ext = Path.GetExtension(path);
            var dir = Path.GetDirectoryName(path) ?? "";
            for (int i = 1; ; i++)
            {
                var dest = i == 1 ? path : Path.Combine(dir, name + " (" + i + ")" + ext);
                try
                {
                    CongBo(temp, dest);
                    return dest;
                }
                catch (IOException) when (File.Exists(temp) && File.Exists(dest)) { }
            }
        }

        internal static void LuuMoi(string temp, string path)
        {
            try { CongBo(temp, path); }
            catch (IOException ex) when (File.Exists(path))
            {
                throw new IOException("Đã có báo cáo cùng tên. Hãy chọn tên tệp khác.", ex);
            }
        }

        // Excel chạy trong tiến trình riêng. Không mở sổ nếu Excel từ chối tắt VBA.
        internal static object Mo(object app, Func<object> moSo)
        {
            const int msoAutomationSecurityForceDisable = 3;
            var lcid = CultureInfo.GetCultureInfo(1033);
            var type = app.GetType();
            type.InvokeMember("AutomationSecurity", BindingFlags.SetProperty, null, app,
                new object[] { msoAutomationSecurityForceDisable }, lcid);
            var security = type.InvokeMember("AutomationSecurity", BindingFlags.GetProperty, null, app,
                Array.Empty<object>(), lcid);
            if (Convert.ToInt32(security, lcid) != msoAutomationSecurityForceDisable)
                throw new InvalidOperationException("Excel chưa tắt macro. Đã dừng mở tệp.");
            return moSo();
        }

        internal static void TaoBanSao(string tam, Action<Stream> ghi, Action<string> don)
        {
            // Nếu CreateNew thất bại thì tệp có thể thuộc lượt khác.
            var ra = new FileStream(tam, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (ra) ghi(ra);
            }
            catch
            {
                don(tam);
                throw;
            }
        }
    }
}
