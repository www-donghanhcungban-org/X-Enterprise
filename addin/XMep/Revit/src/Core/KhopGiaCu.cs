#nullable disable
using System;

namespace XMEP.Core.Luat
{
    public enum KetQuaKhopGia
    {
        /// <summary>Giá cũ không thuộc vị trí đang xét.</summary>
        Khong,
        /// <summary>Vị trí đã có giá.</summary>
        DaCo,
        /// <summary>Giá cũ của chính ống nhưng lệch cao độ: không đặt thêm, báo Cần kiểm.</summary>
        LechCao,
    }

    /// <summary>Đối chiếu một giá đã có với vị trí đang xét. Đơn vị mm, không dùng API Revit.</summary>
    public static class KhopGiaCu
    {
        public const double LechCaoMm = 60;

        /// <summary>
        /// Lệch cao lớn nhất còn coi là giá cũ của ống đã đổi cỡ hoặc dời. Ống gió 300 đổi thành 1200 hạ đáy 450 mm. Quá trần là giá chép sang
        /// tầng khác mang theo XMEP_Ong, không thuộc ống này.
        /// </summary>
        public const double TranLechCaoMm = 500;

        /// <param name="lechCaoMm">Cao độ giá cũ trừ cao độ vị trí.</param>
        /// <param name="lechNgangMm">Lệch vuông góc trục trên mặt bằng.</param>
        /// <param name="cuaOng">XMEP_Ong của giá trỏ một đoạn của tuyến.</param>
        /// <param name="rongMm">Hành lang ngang cho giá của chính tuyến.</param>
        /// <param name="hepMm">Hành lang ngang cho giá không rõ ống hoặc của ống khác.</param>
        public static KetQuaKhopGia Ngang(double lechCaoMm, double lechNgangMm, bool cuaOng, double rongMm, double hepMm)
        {
            if (!HanhLangGiaDo.Trong(lechNgangMm, cuaOng ? rongMm : hepMm)) return KetQuaKhopGia.Khong;
            if (Math.Abs(lechCaoMm) < LechCaoMm) return KetQuaKhopGia.DaCo;
            // dung sai 1e-6: cao độ đổi từ feet
            return cuaOng && Math.Abs(lechCaoMm) <= TranLechCaoMm + 1e-6 ? KetQuaKhopGia.LechCao : KetQuaKhopGia.Khong;
        }

        /// <summary>
        /// Giá trên trục ống đứng, chỉ xét mặt bằng. Giá ghi đúng ống giữ ô ±100 mm. Giá không rõ ống hoặc của ống khác phải nằm trong
        /// <see cref="HanhLangGiaDo.HepMm"/> tính theo cạnh nhỏ của ống, nên giá của ống đứng bên cạnh không lọt.
        /// </summary>
        public static bool Dung(double dxMm, double dyMm, bool cuaOng, double canhNhoMm)
            => cuaOng ? Math.Abs(dxMm) <= HanhLangGiaDo.RongMm && Math.Abs(dyMm) <= HanhLangGiaDo.RongMm
                : HanhLangGiaDo.Trong(Math.Sqrt(dxMm * dxMm + dyMm * dyMm), HanhLangGiaDo.HepMm(canhNhoMm));
    }

    /// <summary>
    /// Hành lang NGANG (mm, vuông góc trục) khi coi một giá có sẵn / giá mới của tuyến khác là "giá của ống đang xét" (không đặt trùng). Ống gió:
    /// ±100 như cũ. Ống nước / máng nhỏ (soát 23/11 #1): ±min(100, max(10, nửa bề rộng ngoài)) — 2 ống / máng không chạm nhau có tâm cách
    /// ≥ R1 + R2 &gt; R của ống đang xét, nên giá của ống nằm cạnh không bao giờ lọt hành lang; giá của chính ống (gốc trên trục) lệch ≈ 0.
    /// </summary>
    public static class HanhLangGiaDo
    {
        /// <summary>Hành lang ống gió / giá chung (mm).</summary>
        public const double RongMm = 100;

        /// <summary>Hành lang hẹp cho ống / máng bề rộng ngoài <paramref name="ngoaiMm"/> (mm): min(100, max(10, ngoài / 2)).</summary>
        public static double HepMm(double ngoaiMm) => Math.Min(RongMm, Math.Max(10, (double.IsNaN(ngoaiMm) ? 0 : ngoaiMm) / 2));

        /// <summary>Lệch ngang <paramref name="lechNgangMm"/> nằm trong hành lang <paramref name="hanhLangMm"/>.</summary>
        public static bool Trong(double lechNgangMm, double hanhLangMm) => Math.Abs(lechNgangMm) <= hanhLangMm + 1e-9;
    }
}
