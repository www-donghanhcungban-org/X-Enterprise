using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>Thông tin môi trường chạy.</summary>
    public static class Env
    {
        public static string Version => typeof(Env).Assembly.GetName().Version.ToString(3);
        public const string ProductName = "X-MEP";

        /// <summary>true khi đang chạy trong accoreconsole (không có giao diện, không có menu).</summary>
        public static readonly bool IsConsole = DetectConsole();

        static bool DetectConsole()
        {
            try { return Process.GetCurrentProcess().ProcessName.Equals("accoreconsole", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        public static string Runtime
        {
            get { try { return RuntimeInformation.FrameworkDescription; } catch { return "?"; } }
        }

        /// <summary>Thư mục chứa XEnterprise.Mep.AutoCAD.dll.</summary>
        public static string AssemblyDir => Path.GetDirectoryName(typeof(Env).Assembly.Location);

        /// <summary>
        /// %APPDATA%\X-Enterprise\MEP - cài đặt, nhật ký, menu.
        /// Biến môi trường XMEP_DATADIR (nếu có) thay thư mục này - dùng khi chạy thử song song để mỗi lượt có cài đặt riêng.
        /// </summary>
        public static string DataDir
        {
            get
            {
                string d = null;
                try { d = Environment.GetEnvironmentVariable("XMEP_DATADIR"); } catch { }
                if (string.IsNullOrWhiteSpace(d))
                    d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "X-Enterprise", "MEP");
                Directory.CreateDirectory(d);
                return d;
            }
        }
    }

    /// <summary>Nhật ký lỗi: %APPDATA%\X-Enterprise\MEP\log.txt</summary>
    public static class Log
    {
        static readonly object Sync = new object();

        public static string FilePath => Path.Combine(Env.DataDir, "log.txt");

        public static void Info(string msg) => Write("INFO", msg);

        public static void Error(string where, Exception ex) => Write("LOI ", where + ": " + ex);

        static void Write(string level, string msg)
        {
            try
            {
                lock (Sync)
                {
                    var p = FilePath;
                    var fi = new FileInfo(p);
                    if (fi.Exists && fi.Length > 2_000_000)
                    {
                        var old = p + ".cu";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(p, old);
                    }
                    File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + level + "] " + msg + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch
            {
                // không để lỗi ghi log làm hỏng lệnh
            }
        }
    }
}
