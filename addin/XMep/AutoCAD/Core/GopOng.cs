#nullable disable
using System;
using System.Collections.Generic;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>Thông tin ống CTN gắn trên một đoạn. Null trong danh sách nghĩa là đoạn thường, không phải ống.</summary>
    public sealed class ThongTinOng
    {
        public string He;
        public int Dn;
        public double Doc;
    }

    public enum CachGop
    {
        /// <summary>Không đoạn nào là ống: nối như đường thường.</summary>
        DuongThuong,
        /// <summary>Mọi đoạn là ống cùng hệ và DN: nối và chép dữ liệu ống.</summary>
        CungOng,
        /// <summary>Lẫn hệ, lẫn DN hoặc lẫn đường thường: không nối.</summary>
        KhacOng,
    }

    /// <summary>Quyết định nối các đoạn có dữ liệu ống XE_CTN. Không dùng API AutoCAD.</summary>
    public static class GopOng
    {
        /// <param name="ketQua">Dữ liệu cho polyline mới khi cùng ống. Độ dốc khác nhau giữa các đoạn thì ghi 0.</param>
        public static CachGop Xet(IReadOnlyList<ThongTinOng> doan, out ThongTinOng ketQua)
        {
            ketQua = null;
            ThongTinOng dau = null;
            int soOng = 0;
            bool cungDoc = true;
            foreach (var d in doan)
            {
                if (d == null) continue;
                soOng++;
                if (dau == null) { dau = d; continue; }
                if (d.Dn != dau.Dn || !string.Equals(d.He, dau.He, StringComparison.OrdinalIgnoreCase)) return CachGop.KhacOng;
                if (Math.Abs(d.Doc - dau.Doc) > 1e-9) cungDoc = false;
            }
            if (soOng == 0) return CachGop.DuongThuong;
            if (soOng < doan.Count) return CachGop.KhacOng;
            ketQua = new ThongTinOng { He = dau.He, Dn = dau.Dn, Doc = cungDoc ? dau.Doc : 0 };
            return CachGop.CungOng;
        }
    }
}
