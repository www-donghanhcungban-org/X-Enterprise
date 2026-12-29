using System;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Serialization;
using Autodesk.Revit.DB;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// Cài đặt từng lệnh, lưu XML ở %LOCALAPPDATA%\X-Enterprise\MEP\Professional\cai_dat:
    ///   &lt;khoá&gt;@&lt;dự án&gt;.xml  — riêng cho một dự án (ưu tiên);
    ///   &lt;khoá&gt;.xml           — mặc định của người dùng;
    ///   không có tệp → giá trị mặc định trong mã (new T()).
    /// Đọc theo TỪNG CẤP được (<see cref="DocCap{T}"/>) để lệnh tự quyết khi tệp hỏng (bảng nghiệp vụ hỏng thì DỪNG, không rơi sang bảng khác).
    /// Lưu nguyên tử: ghi tệp tạm rồi thay (File.Replace có bản sao lưu .cu) — lỗi giữa chừng thì tệp cũ còn / được khôi phục,
    /// còn dấu vết lưu dở thì lần đọc sau báo hỏng (không rơi im lặng sang cấp khác).
    /// </summary>
    public static class CaiDat
    {
        /// <summary>%LOCALAPPDATA%\X-Enterprise\MEP\Professional\cai_dat; biến môi trường XMEP_CAI_DAT đổi được (bộ thử dùng thư mục tạm, không đụng cài đặt thật).</summary>
        public static string ThuMuc
        {
            get
            {
                var khac = Environment.GetEnvironmentVariable("XMEP_CAI_DAT");
                return string.IsNullOrWhiteSpace(khac) ? Path.Combine(NhatKy.ThuMuc, "cai_dat") : khac;
            }
        }

        /// <summary>Đọc theo thứ tự dự án → người dùng → mặc định. Tệp hỏng: dùng cấp kế tiếp và trả lý do qua <paramref name="canhBao"/>.</summary>
        public static T Doc<T>(string khoa, Document doc, out string nguon, out string canhBao) where T : class, new()
        {
            canhBao = null;
            if (doc != null)
            {
                var v = DocCap<T>(khoa, doc, true, out var tep, out var loi);
                if (loi != null) canhBao = loi;
                else if (v != null) { nguon = "dự án (" + Path.GetFileName(tep) + ")"; return v; }
            }
            var c = DocCap<T>(khoa, doc, false, out var tepC, out var loiC);
            if (loiC != null) canhBao = canhBao == null ? loiC : canhBao + " " + loiC;
            else if (c != null) { nguon = "người dùng (" + Path.GetFileName(tepC) + ")"; return c; }
            nguon = "mặc định của X-MEP";
            return new T();
        }

        /// <summary>
        /// Đọc đúng MỘT cấp: dự án (<paramref name="duAn"/> = true) hoặc người dùng.
        /// Trả null khi không có tệp (loi = null) hoặc tệp hỏng (loi = lý do, đã ghi loi.txt).
        /// </summary>
        public static T DocCap<T>(string khoa, Document doc, bool duAn, out string tep, out string loi) where T : class
        {
            loi = null;
            tep = null;
            if (duAn && doc == null) return null;
            tep = Tep(khoa, duAn ? KhoaDuAn(doc) : null);
            if (!File.Exists(tep))
            {
                // lần lưu trước hỏng giữa chừng (còn bản sao lưu .cu mà mất tệp chính) → báo hỏng để lệnh DỪNG, không rơi im lặng sang cấp khác.
                // (.tam sót lại KHÔNG tính: lần lưu ĐẦU hỏng thì cấp này vốn chưa có bảng, và lỗi đã hiện lúc bấm Lưu)
                var cu = tep + ".cu";
                if (File.Exists(cu))
                    loi = "tệp " + Path.GetFileName(tep) + " đang thiếu vì lần lưu trước bị lỗi giữa chừng (bản cũ còn ở " + cu
                          + ") — mở lại cửa sổ cài đặt rồi Lưu, hoặc đổi tên tệp đó thành " + Path.GetFileName(tep);
                return null;
            }
            try
            {
                using (var r = XmlReader.Create(tep))
                    return (T)new XmlSerializer(typeof(T)).Deserialize(r);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is XmlException || ex is IOException || ex is UnauthorizedAccessException)
            {
                loi = "tệp " + Path.GetFileName(tep) + " không đọc được (" + ex.Message + ")";
                NhatKy.Loi("CaiDat.DocCap " + tep, ex);
                return null;
            }
        }

        /// <summary>Lưu cài đặt; <paramref name="theoDuAn"/> = chỉ áp cho dự án đang mở. Trả đường dẫn tệp.</summary>
        public static string Luu<T>(string khoa, T giaTri, Document doc, bool theoDuAn) where T : class
        {
            var tep = Tep(khoa, theoDuAn && doc != null ? KhoaDuAn(doc) : null);
            Directory.CreateDirectory(ThuMuc);
            var tam = tep + ".tam";
            using (var w = XmlWriter.Create(tam, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) }))
                new XmlSerializer(typeof(T)).Serialize(w, giaTri);
            if (!File.Exists(tep)) { File.Move(tam, tep); return tep; }
            // thay có BẢN SAO LƯU: File.Replace không sao lưu có nhánh lỗi làm MẤT tệp đích; có .cu thì mọi nhánh lỗi vẫn còn bản cũ.
            // ignoreMetadataErrors = true: ổ mạng / ổ không giữ ACL không làm hỏng lần lưu.
            var cu = tep + ".cu";
            try { File.Replace(tam, tep, cu, true); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is PlatformNotSupportedException)
            {
                string khoiPhuc = "";
                if (!File.Exists(tep) && File.Exists(cu))
                {
                    try { File.Copy(cu, tep); khoiPhuc = " — đã khôi phục bản cũ"; }
                    catch (Exception ex2) when (ex2 is IOException || ex2 is UnauthorizedAccessException)
                    {
                        NhatKy.Loi("CaiDat.Luu khôi phục " + cu, ex2);
                        khoiPhuc = " — CHƯA khôi phục được bản cũ, bản cũ đang ở " + cu;
                    }
                }
                throw new IOException("Không lưu được " + Path.GetFileName(tep) + " (" + ex.Message + ")" + khoiPhuc + ".", ex);
            }
            // lưu xong: bỏ bản sao lưu (còn .cu mà mất tệp chính = dấu hiệu lưu hỏng, DocCap dựa vào đó)
            try { File.Delete(cu); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { NhatKy.Loi("CaiDat.Luu xoá bản sao lưu " + cu, ex); }
            return tep;
        }

        /// <summary>
        /// Khoá ổn định của dự án: tên tệp gốc + mã băm đường dẫn central (hoặc đường dẫn tệp).
        /// Bản local của nhiều người dùng chung một central → cùng khoá.
        /// </summary>
        public static string KhoaDuAn(Document doc)
        {
            string goc = null;
            if (doc.IsWorkshared)
            {
                var mp = doc.GetWorksharingCentralModelPath();
                if (mp != null) goc = ModelPathUtils.ConvertModelPathToUserVisiblePath(mp);
            }
            if (string.IsNullOrEmpty(goc)) goc = doc.PathName;
            if (string.IsNullOrEmpty(goc)) goc = doc.Title;   // tệp chưa lưu
            var ten = Path.GetFileNameWithoutExtension(goc.Replace('/', '\\'));
            return Sach(ten) + "_" + Bam(goc.ToLowerInvariant());
        }

        static string Tep(string khoa, string duAn) => Path.Combine(ThuMuc, Sach(khoa) + (duAn == null ? "" : "@" + duAn) + ".xml");

        static string Sach(string s)
        {
            var sb = new StringBuilder();
            foreach (var ch in s ?? "") sb.Append(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '_');
            return sb.Length == 0 ? "_" : sb.ToString();
        }

        /// <summary>FNV-1a 32 bit, đủ để phân biệt đường dẫn (không dùng cho bảo mật).</summary>
        static string Bam(string s)
        {
            uint h = 2166136261;
            foreach (var ch in s) { h ^= ch; h *= 16777619; }
            return h.ToString("x8");
        }
    }
}
