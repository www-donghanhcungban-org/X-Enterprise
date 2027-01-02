#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>
    /// Đọc và sửa tệp cài đặt khoa=giatri dùng chung cho nhiều phiên AutoCAD. Mỗi lượt giữ khoá liên tiến trình theo đường dẫn tệp.
    /// Lỗi đọc hoặc ghi luôn ném ra ngoài, tệp cũ còn nguyên. Không dùng API AutoCAD nên kiểm được bằng bài thử.
    /// </summary>
    public static class KhoCaiDat
    {
        static readonly TimeSpan ChoKhoa = TimeSpan.FromSeconds(5);
        const int SoLanThu = 5;

        public static Dictionary<string, string> Doc(string path) => TrongKhoa(path, () => DocTep(path));

        /// <summary>Đọc lại tệp, đổi một khoá rồi thay cả tệp một lần. Trả bảng giá trị vừa ghi.</summary>
        public static Dictionary<string, string> Sua(string path, string khoa, string giaTri) => TrongKhoa(path, () =>
        {
            var map = DocTep(path);
            map[khoa] = giaTri ?? "";
            GhiTep(path, map);
            return map;
        });

        static T TrongKhoa<T>(string path, Func<T> viec)
        {
            var ma = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant()));
            using (var khoa = new Mutex(false, "Local\\XEnterprise.MEP.CaiDat." + Convert.ToHexString(ma, 0, 16)))
            {
                bool giu;
                // phiên trước tắt ngang khi đang giữ khoá: khoá vẫn về tay phiên này, tệp luôn nguyên vẹn nhờ thay một lần
                try { giu = khoa.WaitOne(ChoKhoa); }
                catch (AbandonedMutexException) { giu = true; }
                if (!giu) throw new IOException("Phiên AutoCAD khác đang giữ tệp cài đặt.");
                try { return viec(); }
                finally { khoa.ReleaseMutex(); }
            }
        }

        /// <summary>Phần mềm quét virus hay đồng bộ có thể giữ tệp trong chốc lát. Thử lại ngắn rồi mới báo lỗi.</summary>
        static void ThuLai(Action viec)
        {
            for (int lan = 1; ; lan++)
            {
                try { viec(); return; }
                catch (IOException) when (lan < SoLanThu) { Thread.Sleep(20 * lan); }
            }
        }

        static Dictionary<string, string> DocTep(string path)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var dong = Array.Empty<string>();
            ThuLai(() =>
            {
                try { dong = File.ReadAllLines(path, Encoding.UTF8); }
                catch (FileNotFoundException) { dong = Array.Empty<string>(); }
            });
            foreach (var line in dong)
            {
                int i = line.IndexOf('=');
                if (i > 0) map[line.Substring(0, i).Trim()] = line.Substring(i + 1);
            }
            return map;
        }

        static void GhiTep(string path, Dictionary<string, string> map)
        {
            string tam = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var f = new FileStream(tam, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    using (var w = new StreamWriter(f, new UTF8Encoding(false), 4096, leaveOpen: true))
                        foreach (var kv in map.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase)) w.WriteLine(kv.Key + "=" + kv.Value);
                    f.Flush(true);
                }
                ThuLai(() =>
                {
                    if (File.Exists(path)) File.Replace(tam, path, null);
                    else File.Move(tam, path);
                });
            }
            finally
            {
                try { File.Delete(tam); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
