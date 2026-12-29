using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    /// <summary>
    /// MỘT chỗ quyết định lấy bảng kiểu ống từ đâu — dùng chung cho lệnh Đổi kiểu ống VÀ cửa sổ Bảng kiểu ống
    /// (trước đây cửa sổ mở bảng RỖNG trong khi lệnh dùng bảng v1 → anh lưu là mất bảng v1).
    /// Thứ tự: dự án → mặc định người dùng → XMep v1 (BangKieuOng.xml) → mặc định XMEP.
    /// Tệp bảng dự án / người dùng HỎNG → <see cref="KetQua.Hong"/> (lệnh phải DỪNG, không rơi sang bảng khác: đổi type hàng loạt theo bảng
    /// của cấp khác là sai im lặng).
    /// Bảng XMep v1 (<see cref="KetQua.LaV1"/>) dùng chung MỌI dự án → lệnh KHÔNG đổi type theo nó; bảng vẫn trả về NGUYÊN VẸN (cả cột
    /// Duct Type) để cửa sổ mở sẵn cho anh kiểm rồi "Lưu cho dự án này".
    /// </summary>
    internal static class NguonBangKieuOng
    {
        internal sealed class KetQua
        {
            /// <summary>Bảng dùng (đã ChuanHoa); khi Hong thì là bảng mặc định X-MEP (chỉ để cửa sổ hiện, lệnh không dùng).</summary>
            public BangKieuOng Bang;
            public string Nguon;
            public bool LaDuAn;

            /// <summary>
            /// Bảng lấy từ XMep v1 — dùng chung mọi dự án, cột Duct Type là tên type của dự án đã lưu nó (vd "GIÓ CẤP LẠNH" của dự án khí sạch).
            /// Lệnh Đổi kiểu ống KHÔNG đổi type theo bảng này (Không làm được, chỉ cách lưu cho dự án); cửa sổ vẫn hiện đủ để anh kiểm rồi lưu.
            /// </summary>
            public bool LaV1;

            /// <summary>Lý do khi tệp bảng dự án / người dùng hỏng (null = không hỏng).</summary>
            public string Hong;
            /// <summary>Bảng v1 có nhưng không đọc được (null = không có lỗi).</summary>
            public string LoiV1;
        }

        /// <summary>
        /// Bảng kiểu ống của XMep v1: %APPDATA%\XMep_Revit\BangKieuOng.xml. Biến môi trường XMEP_TEP_V1 (đọc MỖI lần gọi) đổi được
        /// đường dẫn — bộ thử trỏ sang tệp mẫu / tệp không có, không bao giờ đụng bảng v1 thật của người dùng.
        /// </summary>
        public static string TepV1
        {
            get
            {
                var khac = Environment.GetEnvironmentVariable("XMEP_TEP_V1");
                return string.IsNullOrWhiteSpace(khac)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XMep_Revit", "BangKieuOng.xml")
                    : khac;
            }
        }

        public static KetQua Doc(Document doc)
        {
            var kq = new KetQua();
            var da = CaiDat.DocCap<BangKieuOng>(DoiKieuOng.KhoaBang, doc, true, out var tepDa, out var loiDa);
            if (loiDa != null) return Hong(kq, "bảng dự án " + loiDa);
            if (da != null) return Dung(kq, da, "dự án (" + Path.GetFileName(tepDa) + ")", laDuAn: true);

            var nd = CaiDat.DocCap<BangKieuOng>(DoiKieuOng.KhoaBang, doc, false, out var tepNd, out var loiNd);
            if (loiNd != null) return Hong(kq, "bảng mặc định người dùng " + loiNd);
            if (nd != null) return Dung(kq, nd, "mặc định người dùng (" + Path.GetFileName(tepNd) + ")", laDuAn: false);

            var tepV1 = TepV1;   // đọc biến môi trường MỘT lần cho cả lượt đọc
            if (File.Exists(tepV1))
            {
                try
                {
                    var v1 = DoiKieuOngLuat.NhapTuV1(File.ReadAllText(tepV1));
                    if (v1 != null)
                    {
                        kq.LaV1 = true;
                        return Dung(kq, v1, "XMep v1 (" + Path.GetFileName(tepV1) + ", dùng chung mọi dự án) — chưa lưu cho dự án này", laDuAn: false);
                    }
                    kq.LoiV1 = "tệp " + tepV1 + " không đúng định dạng bảng kiểu ống v1";
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    kq.LoiV1 = ex.Message;
                    NhatKy.Loi("Đọc bảng kiểu ống v1 " + tepV1, ex);
                }
            }
            return Dung(kq, BangKieuOng.MacDinh(), "mặc định X-MEP", laDuAn: false);
        }

        /// <summary>Tên mọi Duct Type CHỮ NHẬT của dự án (cột Duct Type của bảng chỉ chọn trong danh sách này).</summary>
        public static List<string> TypeChuNhat(Document doc) => new FilteredElementCollector(doc).OfClass(typeof(DuctType)).Cast<DuctType>()
            .Where(t => t.Shape == ConnectorProfileType.Rectangular).Select(t => t.Name).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();

        /// <summary>Mọi family mặt bích (phụ kiện ống gió loại Union) dạng "Family : Type".</summary>
        public static List<string> MatBich(Document doc) => new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_DuctFitting)
            .Cast<FamilySymbol>().Where(LaUnion).Select(s => s.FamilyName + " : " + s.Name).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();

        static bool LaUnion(FamilySymbol s)
        {
            var p = s.Family?.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE);
            return p != null && p.AsInteger() == (int)PartType.Union;
        }

        static KetQua Dung(KetQua kq, BangKieuOng b, string nguon, bool laDuAn)
        {
            b.ChuanHoa();
            kq.Bang = b;
            kq.Nguon = nguon;
            kq.LaDuAn = laDuAn;
            return kq;
        }

        static KetQua Hong(KetQua kq, string lyDo)
        {
            kq.Hong = lyDo;
            kq.Bang = BangKieuOng.MacDinh();
            kq.Bang.ChuanHoa();
            kq.Nguon = "HỎNG — " + lyDo;
            return kq;
        }
    }
}
