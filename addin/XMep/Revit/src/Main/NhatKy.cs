using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using XMEP.Core.KetQua;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// Nhật ký X-MEP ở %LOCALAPPDATA%\X-Enterprise\MEP\Professional:
    ///   nhat_ky.txt — MỘT dòng cho mỗi lần chạy lệnh (vào / ra / thời gian / thông tin / lỗi tool) để soát lỗi dùng thật;
    ///   loi.txt     — ngoại lệ kèm stack trace.
    /// Không ghi log dựng ribbon hay chi tiết vụn (v1 có ~1.000 dòng log ribbon vô ích).
    /// Mỗi tệp tối đa 2 MB, quá thì chuyển sang .1 (giữ 1 bản cũ).
    /// </summary>
    public static class NhatKy
    {
        const long ToiDa = 2L * 1024 * 1024;
        static readonly object Khoa = new object();
        static readonly List<string> _loiGhi = new List<string>();

        public static string ThuMuc => ProfessionalPaths.Data;
        public static string TepLenh => Path.Combine(ThuMuc, "nhat_ky.txt");
        public static string TepLoi => Path.Combine(ThuMuc, "loi.txt");

        /// <summary>
        /// Lỗi khi GHI nhật ký trong lần chạy lệnh hiện tại (đĩa đầy / tệp bị khoá...). Không ghi được vào chính nhật ký nên giữ ở đây
        /// để cửa sổ kết quả hiện ra. Thay cờ toàn cục cũ (bị xoá bởi bất kỳ lần ghi thành công nào → lỗi ghi loi.txt bị che).
        /// </summary>
        public static IReadOnlyList<string> LoiGhiTrongLan { get { lock (Khoa) return _loiGhi.ToList(); } }

        /// <summary>Lỗi ghi gần nhất trong lần chạy (null nếu không có).</summary>
        public static string LoiGhiCuoi { get { lock (Khoa) return _loiGhi.Count > 0 ? _loiGhi[_loiGhi.Count - 1] : null; } }

        /// <summary>Runner gọi đầu mỗi lần chạy lệnh.</summary>
        public static void BatDauLanChay() { lock (Khoa) _loiGhi.Clear(); }

        public static void Lenh(BaoCao bc, string tenFile, string banRevit)
        {
            var dong = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | " + bc.TenLenh + " | vào " + bc.SoDauVao + " | " + bc.TomTat()
                       + " | " + (tenFile ?? "-") + " | Revit " + banRevit;
            if (!string.IsNullOrEmpty(bc.PhamVi)) dong += " | " + bc.PhamVi;
            if (bc.ThongTin.Count > 0) dong += " | " + string.Join("; ", bc.ThongTin);
            if (bc.ChiNhatKy.Count > 0) dong += " | " + string.Join("; ", bc.ChiNhatKy);
            if (bc.LoiTool.Count > 0) dong += " | LỖI TOOL: " + string.Join("; ", bc.LoiTool);
            Ghi(TepLenh, MotDong(dong));
        }

        public static void Loi(string noi, Exception ex)
            => Ghi(TepLoi, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | " + noi + Environment.NewLine + ex + Environment.NewLine);

        static string MotDong(string s) => s.Replace("\r", " ").Replace("\n", " ⏎ ");

        static void Ghi(string tep, string noiDung)
        {
            lock (Khoa)
            {
                try
                {
                    Directory.CreateDirectory(ThuMuc);
                    var fi = new FileInfo(tep);
                    if (fi.Exists && fi.Length > ToiDa)
                    {
                        var cu = tep + ".1";
                        if (File.Exists(cu)) File.Delete(cu);
                        File.Move(tep, cu);
                    }
                    File.AppendAllText(tep, noiDung.EndsWith(Environment.NewLine) ? noiDung : noiDung + Environment.NewLine, new UTF8Encoding(false));
                }
                catch (IOException ex) { _loiGhi.Add("Không ghi được " + Path.GetFileName(tep) + ": " + ex.Message); }
                catch (UnauthorizedAccessException ex) { _loiGhi.Add("Không có quyền ghi " + Path.GetFileName(tep) + ": " + ex.Message); }
            }
        }
    }
}
