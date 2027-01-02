#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace XMEP.Core.Luat
{
    /// <summary>Đọc và thay tệp XML có bản sao .cu, để lần lưu hỏng giữa chừng không làm mất dữ liệu cũ.</summary>
    public static class KhoXml
    {
        public static string BanCu(string tep) => tep + ".cu";

        /// <summary>Đọc tệp chính. Thiếu tệp chính mà còn .cu thì lần lưu trước đã đứt: đọc .cu. Không có cả hai thì trả null.</summary>
        public static XDocument Doc(string tep)
        {
            foreach (var t in new[] { tep, BanCu(tep) })
            {
                try
                {
                    using (var s = File.Open(t, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        return XDocument.Load(s);
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
            return null;
        }

        /// <summary>Ghi tệp tạm rồi thay. Lỗi ở bất kỳ bước nào thì tệp chính hoặc .cu vẫn là bản cũ nguyên vẹn.</summary>
        /// <param name="thay">Bộ thử thay vào để mô phỏng File.Replace lỗi. Tham số: tạm, chính, .cu.</param>
        public static void Luu(XDocument x, string tep, Action<string, string, string> thay = null)
        {
            string tam = tep + "." + Guid.NewGuid().ToString("N") + ".tmp", cu = BanCu(tep);
            Directory.CreateDirectory(Path.GetDirectoryName(tep));
            try
            {
                x.Save(tam);
                if (!File.Exists(tep)) File.Move(tam, tep);
                else
                {
                    try { (thay ?? ((a, b, c) => File.Replace(a, b, c, true)))(tam, tep, cu); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is PlatformNotSupportedException)
                    {
                        // Replace có nhánh lỗi đã đổi tên tệp chính thành .cu. Đưa về, không được thì Doc vẫn đọc .cu.
                        if (!File.Exists(tep) && File.Exists(cu)) File.Copy(cu, tep);
                        throw new IOException("Không lưu được quy cách đã chốt. Bản cũ còn nguyên. " + ex.Message, ex);
                    }
                }
                try { File.Delete(cu); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            finally { if (File.Exists(tam)) File.Delete(tam); }
        }

        /// <summary>Thêm các mục của <paramref name="cu"/> mà <paramref name="moi"/> chưa có theo uid. Mục trùng giữ bản mới.</summary>
        public static int Gop(XElement moi, XElement cu)
        {
            var co = new HashSet<string>(moi.Elements().Select(e => (string)e.Attribute("uid")));
            var them = cu.Elements().Where(e => co.Add((string)e.Attribute("uid"))).ToArray();
            moi.Add(them);
            return them.Length;
        }
    }
}
