using System;

namespace XMEP.Core.HinhHoc
{
    /// <summary>
    /// Toán TAM GIÁC mặt kết cấu (Revit đổi tam giác Face.Triangulate sang <see cref="Diem3"/> ở ranh giới; mọi toạ độ cùng một đơn vị). Dò ty
    /// SÁT MÉP dầm (KhoKetCau.MatTrenGan — soát 23/11 #8): lấy cao độ MẶT PHẲNG của tam giác tại chỗ ty, không lấy đỉnh thấp nhất — dưới mái dốc /
    /// dầm kèo xiên, đỉnh phía máng xối thấp hơn mặt tại ty nhiều mét làm mọi giá báo nhầm "Ty sát mép dầm".
    /// </summary>
    public static class TamGiac3
    {
        /// <summary>
        /// Cao độ MẶT PHẲNG chứa tam giác abc tại (<paramref name="x"/>, <paramref name="y"/>): toạ độ trọng tâm 2D, KHÔNG loại toạ độ âm (điểm
        /// hỏi được nằm ngoài tam giác — mặt phẳng kéo dài). null = tam giác suy biến trên mặt bằng (mặt đứng / 3 đỉnh thẳng hàng).
        /// </summary>
        public static double? ZMatPhang(Diem3 a, Diem3 b, Diem3 c, double x, double y)
        {
            double d = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
            if (Math.Abs(d) < 1e-12) return null;
            double l1 = ((b.Y - c.Y) * (x - c.X) + (c.X - b.X) * (y - c.Y)) / d;
            double l2 = ((c.Y - a.Y) * (x - c.X) + (a.X - c.X) * (y - c.Y)) / d;
            return l1 * a.Z + l2 * b.Z + (1 - l1 - l2) * c.Z;
        }

        /// <summary>Khoảng cách MẶT BẰNG từ (<paramref name="x"/>, <paramref name="y"/>) tới tam giác abc (0 = nằm trong).</summary>
        public static double CachMatBang(Diem3 a, Diem3 b, Diem3 c, double x, double y)
        {
            double d = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
            if (Math.Abs(d) > 1e-12)
            {
                double l1 = ((b.Y - c.Y) * (x - c.X) + (c.X - b.X) * (y - c.Y)) / d;
                double l2 = ((c.Y - a.Y) * (x - c.X) + (a.X - c.X) * (y - c.Y)) / d;
                if (l1 >= -1e-9 && l2 >= -1e-9 && 1 - l1 - l2 >= -1e-9) return 0;
            }
            return Math.Min(CachDoan(x, y, a, b), Math.Min(CachDoan(x, y, b, c), CachDoan(x, y, c, a)));
        }

        static double CachDoan(double x, double y, Diem3 a, Diem3 b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
            double u = l2 < 1e-18 ? 0 : Math.Max(0, Math.Min(1, ((x - a.X) * dx + (y - a.Y) * dy) / l2));
            double ex = a.X + u * dx - x, ey = a.Y + u * dy - y;
            return Math.Sqrt(ex * ex + ey * ey);
        }

        /// <summary>
        /// Mặt dưới tam giác abc GẦN điểm <paramref name="p"/>: tam giác cách p (mặt bằng) ≤ <paramref name="banKinh"/> → cao độ MẶT PHẲNG tại
        /// (p.X, p.Y) nếu nằm trong (p.Z + <paramref name="dungSai"/>, p.Z + <paramref name="toiDa"/>]; ngoài ra null. Mặt nghiêng (mái dốc, đáy dầm kèo
        /// xiên) cho đúng cao độ tại chỗ ty — nửa tam giác bên kia đường chéo của CÙNG tấm cho đúng cao độ đó (không báo nhầm sát mép); dầm ngang cạnh
        /// ty vẫn cho cao độ đáy dầm; dầm xiên có đầu thấp dưới đáy ống không bị bỏ (xét tại chỗ ty, không theo đỉnh thấp nhất).
        /// </summary>
        public static double? ZGan(Diem3 a, Diem3 b, Diem3 c, Diem3 p, double banKinh, double toiDa, double dungSai)
        {
            if (CachMatBang(a, b, c, p.X, p.Y) > banKinh) return null;
            var z = ZMatPhang(a, b, c, p.X, p.Y);
            if (z == null || z.Value <= p.Z + dungSai || z.Value > p.Z + toiDa) return null;
            return z;
        }
    }
}
