using System;
using System.Collections.Generic;
using System.Linq;

namespace XMEP.Core.Luat
{
    /// <summary>
    /// Loại giá đỡ theo dáng ống / nhóm hệ. Đợt 1: ống gió ngang chữ nhật / tròn, 2 lớp chồng nhau. Đợt "các hệ" (anh 22/11): ống nước theo NHÓM HỆ
    /// (Chiller, cấp nước, thoát nước, PCCC, khác — cỡ = đường kính danh định), nhiều ống nước chung giá, máng cáp. Thêm giá trị mới ở CUỐI
    /// (bảng lưu XML ghi theo tên nên không vỡ bảng cũ).
    /// </summary>
    public enum LoaiGiaDo
    {
        /// <summary>Ống gió chữ nhật ngang: thanh V + 2 ty (trapeze).</summary>
        OngGioChuNhat,
        /// <summary>Ống gió tròn ngang: đai ôm + ty.</summary>
        OngGioTron,
        /// <summary>2 ống gió chồng nhau (lớp trên + lớp dưới) dùng chung 2 ty.</summary>
        OngGio2Lop,
        /// <summary>Ống nước lạnh / giải nhiệt (Hydronic Supply / Return): ống thép, thường bảo ôn. Cỡ = DN.</summary>
        OngChiller,
        /// <summary>Cấp nước (Domestic Cold / Hot Water): PPR / thép. Cỡ = DN.</summary>
        OngCapNuoc,
        /// <summary>Thoát nước + thông hơi (Sanitary / Vent): uPVC / HDPE, CÓ DỐC. Cỡ = DN.</summary>
        OngThoatNuoc,
        /// <summary>PCCC (Fire Protection Wet / Dry / Pre-Action / Other): ống thép. Cỡ = DN.</summary>
        OngPCCC,
        /// <summary>Ống nước hệ khác (Other / chưa phân loại). Cỡ = DN.</summary>
        OngNuocKhac,
        /// <summary>Nhiều ống nước song song cùng cao độ đáy, CÙNG nhóm hệ, chung một giá V. Cỡ = bề rộng ngoài cả nhóm.</summary>
        OngNuocChung,
        /// <summary>Máng cáp (một máng hoặc nhiều máng sát nhau chung giá). Cỡ = bề rộng (cả nhóm).</summary>
        MangCap,
        /// <summary>ỐNG ĐỨNG (anh 22/11 20:20): khung V đặt trên mặt sàn thật tại mỗi tầng ống xuyên qua (như v1 "Đặt sàn" anh dùng 20/11).
        /// Cỡ = bề rộng ô khung (ống + khe). Có trong bảng của cả 3 vùng.</summary>
        KhungDung,
        /// <summary>Ê KE TƯỜNG cho ống đứng (anh 22/11 21h "làm ê ke tiếp"): giữa 2 sàn khi khoảng giữa 2 khung sàn &gt; Khoảng của dòng; ống đứng
        /// không qua sàn: rải dọc ống. Bắt vào mặt tường / cột gần nhất sau ống. Cỡ = bề rộng ô (ống + khe). Có trong bảng của cả 3 vùng.</summary>
        EkeTuong,
    }

    /// <summary>Một dòng bảng giá đỡ: loại + cỡ (cạnh lớn / đường kính, mm) → family : type, khoảng cách tối đa, đường kính ty.</summary>
    public sealed class DongGiaDo
    {
        public LoaiGiaDo Loai { get; set; }
        /// <summary>Cỡ từ (mm, không gồm) — cạnh lớn ống chữ nhật / đường kính ống tròn.</summary>
        public double TuMm { get; set; }
        /// <summary>Cỡ đến (mm, gồm).</summary>
        public double DenMm { get; set; }
        /// <summary>"Family : Type" giá dùng (vd "XMEP_GD_Trapeze : V40x4").</summary>
        public string Gia { get; set; }
        /// <summary>Khoảng cách tối đa 2 giá liền nhau (mm).</summary>
        public double KhoangMaxMm { get; set; }
        /// <summary>Đường kính ty (mm).</summary>
        public double DkTyMm { get; set; }
        /// <summary>
        /// Mẫu VẬT LIỆU (tuỳ chọn, anh 22/11 "các hệ"): "PPR", "PVC", "HDPE"… (nhiều mẫu nối "/" hoặc ","), so với tên kiểu ống + vật liệu ống
        /// (<see cref="VatLieuGiaDo.Khop"/>). null / rỗng = mọi vật liệu. Bảng lưu trước 22/11 không có trường này → đọc ra null, như cũ.
        /// </summary>
        public string VatLieu { get; set; }

        public override string ToString() => Loai + (VatLieuGiaDo.CoMau(VatLieu) ? " [" + VatLieu.Trim() + "]" : "") + " " + TuMm + "–" + DenMm + " " + Gia + " · " + KhoangMaxMm + " · M" + DkTyMm;
    }

    /// <summary>
    /// MẪU VẬT LIỆU của dòng bảng giá (tieu_chuan.md mục 8: khoảng giá phụ thuộc vật liệu hơn hệ — PP-R 0,6 m ↔ thép 2,1 m cùng cỡ; v1 khoá theo
    /// vật liệu trước nhóm hệ). Ô anh gõ ("PPR", "PVC", "HDPE"; nhiều mẫu nối "/", ",", ";") so với "tên kiểu ống + vật liệu ống": KHÔNG dấu,
    /// KHÔNG phân biệt hoa thường, chỉ chữ + số (PP-R = PPR; "uPVC_Tien Phong" chứa PVC). Ô rỗng = mọi vật liệu.
    /// </summary>
    public static class VatLieuGiaDo
    {
        static readonly char[] Ngat = { '/', ',', ';', '|' };

        /// <summary>Bỏ dấu, viết hoa, chỉ giữ chữ + số ("PP-R Tiền Phong" → "PPRTIENPHONG").</summary>
        public static string ChuanHoa(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var d = s.Normalize(System.Text.NormalizationForm.FormD);
            var sb = new System.Text.StringBuilder(d.Length);
            foreach (var c in d)
            {
                if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
                var x = c == 'đ' ? 'd' : c == 'Đ' ? 'D' : c;
                if (char.IsLetterOrDigit(x)) sb.Append(char.ToUpperInvariant(x));
            }
            return sb.ToString();
        }

        /// <summary>Các mẫu đã chuẩn hoá (khác rỗng, không trùng) trong ô vật liệu: "PPR / PP-R" → [PPR].</summary>
        public static List<string> CacMau(string mau)
            => (mau ?? "").Split(Ngat).Select(ChuanHoa).Where(x => x.Length > 0).Distinct().ToList();

        /// <summary>Ô vật liệu có mẫu (khác "mọi vật liệu").</summary>
        public static bool CoMau(string mau) => CacMau(mau).Count > 0;

        /// <summary>Một mẫu của ô nằm trong <paramref name="vatLieu"/> (tên kiểu ống + vật liệu). Ô rỗng → false (dòng mọi vật liệu xét riêng).</summary>
        public static bool Khop(string mau, string vatLieu)
        {
            var v = ChuanHoa(vatLieu);
            return v.Length > 0 && CacMau(mau).Any(m => v.Contains(m));
        }

        /// <summary>Khoá nhóm dòng theo vật liệu (kiểm cỡ chồng nhau theo loại + vật liệu): các mẫu chuẩn hoá xếp thứ tự nối "/"; ô rỗng = "".</summary>
        public static string Khoa(string mau) => string.Join("/", CacMau(mau).OrderBy(x => x, StringComparer.Ordinal));
    }

    /// <summary>
    /// CỠ TY TREO của mọi giá X-MEP (anh 22/11 19:30: "ty treo từ M6 đến M16, M16 là lớn nhất cho hệ MEP thường dùng"): chỉ M6 / M8 / M10 / M12 / M16 —
    /// bảng mặc định, ô chọn ty của hộp thoại, family giá. Chuẩn ghi cỡ lớn hơn (MSS: M20 cho ống thép DN150+) thì lấy M16. Bảng anh đã lưu có ty
    /// lạ (vd M20) giữ nguyên để anh sửa (hộp thoại vẫn hiện cỡ đó, lệnh báo Cần kiểm) — không tự đổi.
    /// </summary>
    public static class TyGiaDo
    {
        /// <summary>Các cỡ ty (đường kính danh định, mm) theo thứ tự ô chọn.</summary>
        public static readonly IReadOnlyList<double> CacCo = new double[] { 6, 8, 10, 12, 16 };

        /// <summary>Cỡ lớn nhất anh dùng (mm).</summary>
        public const double LonNhatMm = 16;

        /// <summary>Cỡ thuộc bộ M6–M16 (lệch &lt; 0,5 mm).</summary>
        public static bool LaCoChuan(double dkMm) => CacCo.Any(c => Math.Abs(c - dkMm) < 0.5);

        /// <summary>Tên cỡ ty: 10 → "M10".</summary>
        public static string Ten(double dkMm) => "M" + Math.Round(dkMm).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Bảng giá đỡ của dự án (lưu theo dự án như Bảng kiểu nối). Mặc định = cài đặt ty treo anh đã lưu ở v1 (TyTreo_OngGioCN.xml: Trapeze V40x4,
    /// khoảng 1700; TyTreo_Chung.xml: giá 2 lớp V50x5) + quy cách bản tầng 5 (cách phụ kiện 500) + luật anh chốt 13/11 (tim ty cách mép ống 25,
    /// ty cách đầu thanh 40, né bích 150). Anh sửa được trong hộp thoại.
    /// </summary>
    public sealed class BangGiaDo
    {
        /// <summary>Bộ family giá đỡ X-MEP (nhóm Duct Accessories — anh 22/11: giá theo phụ kiện của hệ, tắt hệ là giá tắt theo).</summary>
        public const string HoTrapeze = "XMEP_GD_Trapeze_Ong_Gio", HoDaiTron = "XMEP_GD_Dai_Treo_Ong_Gio_Tron";

        /// <summary>Bộ family giá "các hệ": ống nước (Pipe Accessories) — đai treo 1 ống + giá V chung nhiều ống; máng cáp (Cable Tray Fittings) — giá V.</summary>
        public const string HoTreoOngNuoc = "XMEP_GD_Dai_Treo_Ong_Nuoc", HoTrapezeOngNuoc = "XMEP_GD_Trapeze_Ong_Nuoc", HoTrapezeMangCap = "XMEP_GD_Trapeze_Mang_Cap";

        /// <summary>Khung V trên sàn cho ống đứng — mỗi hệ một bản (nhóm phụ kiện của hệ): gốc tâm ống, MẶT TRÊN THANH; tham số Rong / Sau (ô khung).</summary>
        public const string HoKhungDungOngGio = "XMEP_GD_Khung_Dung_Ong_Gio", HoKhungDungOngNuoc = "XMEP_GD_Khung_Dung_Ong_Nuoc", HoKhungDungMangCap = "XMEP_GD_Khung_Dung_Mang_Cap";

        /// <summary>Ê ke tường cho ống đứng — mỗi hệ một bản (nhóm phụ kiện của hệ): gốc tâm ống, mặt trên thanh; bản mã ở phía −Y (mặt tường).</summary>
        public const string HoEkeTuongOngGio = "XMEP_GD_Eke_Tuong_Ong_Gio", HoEkeTuongOngNuoc = "XMEP_GD_Eke_Tuong_Ong_Nuoc", HoEkeTuongMangCap = "XMEP_GD_Eke_Tuong_Mang_Cap";

        /// <summary>
        /// ĐỜI bảng: 0 = bảng anh lưu trước khi có dòng "Ống đứng" (22/11 21h; XML cũ không có trường này → 0), 1 = có "Ống đứng", chưa có "Ê ke tường";
        /// bảng mặc định = <see cref="DoiHienTai"/>. <see cref="BoSungLoai"/> nâng đời MỘT lần — sau đó anh xoá dòng nào thì dòng đó không tự quay lại.
        /// </summary>
        public int Doi { get; set; }

        public const int DoiHienTai = 2;

        /// <summary>Loại có từ đời 1 / đời 2 (bảng đời thấp hơn thiếu thì bổ sung).</summary>
        static readonly LoaiGiaDo[] LoaiDoi1 = { LoaiGiaDo.KhungDung }, LoaiDoi2 = { LoaiGiaDo.EkeTuong };

        /// <summary>
        /// Bảng anh ĐÃ LƯU đời cũ: thêm dòng của các loại MỚI có ở đời sau (đời 1 "Ống đứng", đời 2 "Ê ke tường") mà bảng chưa có, lấy từ
        /// <paramref name="macDinh"/>, rồi nâng đời. KHÔNG đụng dòng / thông số anh đã có, không thêm lại loại cũ anh đã xoá (vd 2 lớp). Trả số dòng đã thêm.
        /// </summary>
        public int BoSungLoai(BangGiaDo macDinh)
        {
            if (macDinh == null || Doi >= DoiHienTai) return 0;
            var moi = new HashSet<LoaiGiaDo>((Doi < 1 ? LoaiDoi1 : new LoaiGiaDo[0]).Concat(LoaiDoi2));
            Doi = DoiHienTai;
            if (Dong == null) Dong = new List<DongGiaDo>();
            var co = new HashSet<LoaiGiaDo>(Dong.Where(d => d != null).Select(d => d.Loai));
            var them = macDinh.Dong.Where(d => d != null && moi.Contains(d.Loai) && !co.Contains(d.Loai)).Select(d => new DongGiaDo
            {
                Loai = d.Loai, TuMm = d.TuMm, DenMm = d.DenMm, Gia = d.Gia, KhoangMaxMm = d.KhoangMaxMm, DkTyMm = d.DkTyMm, VatLieu = d.VatLieu,
            }).ToList();
            Dong.AddRange(them);
            return them.Count;
        }

        public List<DongGiaDo> Dong { get; set; } = new List<DongGiaDo>();
        public double CachPhuKienMm { get; set; } = 500;
        public double NeMoiMm { get; set; } = 150;
        public double TimTyCachMepMm { get; set; } = 25;
        public double TyCachDauThanhMm { get; set; } = 40;
        /// <summary>Ty dài nhất (mm): không thấy sàn / dầm phía trên trong khoảng này → dùng TyMacDinhMm + Cần kiểm.</summary>
        public double TyMaxMm { get; set; } = 6000;
        public double TyMacDinhMm { get; set; } = 500;
        /// <summary>2 lớp: khe đứng tối đa giữa đáy ống trên và đỉnh ống dưới (mm) — v1 TierMm.</summary>
        public double HaiLopCachMaxMm { get; set; } = 1500;
        /// <summary>2 lớp: đoạn 2 ống chồng nhau (dọc tuyến) ngắn hơn mức này thì không làm giá chung (mm) — v1 OverlapMm.</summary>
        public double HaiLopChongMinMm { get; set; } = 300;
        /// <summary>2 lớp: 2 ống lệch ngang, mép cách nhau dưới mức này vẫn tính là chồng (ty ống dưới vướng ống trên) (mm) — v1 SideMm.</summary>
        public double HaiLopSatMm { get; set; } = 50;
        /// <summary>
        /// Bước làm tròn XUỐNG chiều dài ty (mm). Đo thật 22/11: Revit dựng hình RIÊNG cho mỗi bộ số đo (ty × thanh) khác nhau của family giá,
        /// ~50–130 ms mỗi bộ mới — ty lẻ từng mm thì mỗi giá một bộ (385 giá ≈ 17 s). Làm tròn xuống: ty không dài quá chỗ đo (tắc kê vẫn ăn sàn).
        /// </summary>
        public double TyLamTronMm { get; set; } = 10;

        /// <summary>Nhiều ống / máng chung giá: khe ngang tối đa giữa mặt ngoài 2 ống kề nhau (mm) — v1 GroupGap 300.</summary>
        public double NhomKheMaxMm { get; set; } = 300;
        /// <summary>Nhiều ống / máng chung giá: đáy ngoài (gồm bảo ôn) lệch nhau tối đa (mm) — lệch hơn thì mỗi ống giá riêng.</summary>
        public double NhomLechDayMm { get; set; } = 20;
        /// <summary>Nhiều ống / máng chung giá: đoạn đi cùng nhau ngắn hơn mức này thì không làm giá chung (mm).</summary>
        public double NhomChongMinMm { get; set; } = 1000;
        /// <summary>Ống / máng dốc tối đa vẫn đặt giá treo (%). Ống gió 2 (đợt 1); ống nước thoát dốc 1–2,5 % → bảng ống nước 5. Dốc hơn = ống xiên, báo bước sau.</summary>
        public double DocToiDaPhanTram { get; set; } = 2;

        /// <summary>Ty đo được <paramref name="tyMm"/> làm tròn XUỐNG theo <see cref="TyLamTronMm"/> (ít nhất 1 bước).</summary>
        public double LamTronTy(double tyMm)
        {
            double b = TyLamTronMm > 0 ? TyLamTronMm : 1;
            return Math.Max(b, Math.Floor(tyMm / b + 1e-9) * b);
        }

        public static BangGiaDo MacDinh() => new BangGiaDo
        {
            Doi = DoiHienTai,
            Dong = new List<DongGiaDo>
            {
                new DongGiaDo { Loai = LoaiGiaDo.OngGioChuNhat, TuMm = 0, DenMm = 1500, Gia = HoTrapeze + " : V40x4", KhoangMaxMm = 1700, DkTyMm = 10 },
                new DongGiaDo { Loai = LoaiGiaDo.OngGioChuNhat, TuMm = 1500, DenMm = 99999, Gia = HoTrapeze + " : V50x5", KhoangMaxMm = 1700, DkTyMm = 12 },
                new DongGiaDo { Loai = LoaiGiaDo.OngGioTron, TuMm = 0, DenMm = 99999, Gia = HoDaiTron + " : Chuan", KhoangMaxMm = 1700, DkTyMm = 10 },
                new DongGiaDo { Loai = LoaiGiaDo.OngGio2Lop, TuMm = 0, DenMm = 99999, Gia = HoTrapeze + " : V50x5", KhoangMaxMm = 1700, DkTyMm = 12 },
                // ống đứng: khung V trên sàn — anh dùng v1 20/11: V40x4 (GiaTrucDung.xml); ô khung > 1000 → V50x5. Ty = bu lông nở M10 (khoảng: không dùng
                // — khoảng đứng nằm ở dòng Ê ke tường)
                new DongGiaDo { Loai = LoaiGiaDo.KhungDung, TuMm = 0, DenMm = 1000, Gia = HoKhungDungOngGio + " : V40x4", KhoangMaxMm = 3000, DkTyMm = 10 },
                new DongGiaDo { Loai = LoaiGiaDo.KhungDung, TuMm = 1000, DenMm = 99999, Gia = HoKhungDungOngGio + " : V50x5", KhoangMaxMm = 3000, DkTyMm = 10 },
                // ê ke tường ống gió đứng: khoảng đứng tối đa 3000 (v1 Mid; tieu_chuan.md không có số SMACNA), cỡ = ô (như khung), bu lông nở M10
                new DongGiaDo { Loai = LoaiGiaDo.EkeTuong, TuMm = 0, DenMm = 1000, Gia = HoEkeTuongOngGio + " : V40x4", KhoangMaxMm = 3000, DkTyMm = 10 },
                new DongGiaDo { Loai = LoaiGiaDo.EkeTuong, TuMm = 1000, DenMm = 99999, Gia = HoEkeTuongOngGio + " : V50x5", KhoangMaxMm = 3000, DkTyMm = 10 },
            },
        };

        /// <summary>Dòng cho loại + cỡ (mm), vật liệu không rõ: chỉ dòng KHÔNG ghi vật liệu (bảng ống gió / máng: mọi dòng) — xem overload theo vật liệu.</summary>
        public DongGiaDo DongCho(LoaiGiaDo loai, double coMm) => DongCho(loai, coMm, null);

        /// <summary>
        /// BỎ DÒNG THEO VẬT LIỆU (anh 23/11 "vật liệu bỏ — vô nghĩa"): loại nào còn dòng có mẫu vật liệu thì thay TOÀN BỘ dòng loại đó bằng dòng cùng loại
        /// (không vật liệu) của <paramref name="macDinh"/>, tại chỗ dòng đầu của loại. Lý do không chỉ xoá dòng vật liệu: bảng lưu bản 22/11 có cấp nước
        /// PP-R + PVC + bộ THÉP dự phòng — xoá dòng vật liệu thì còn bộ thép, ống PP-R lặng lẽ dùng khoảng thép (DN25 2100 thay 750; soát 23/11).
        /// Trả các loại đã thay (rỗng = bảng không có dòng vật liệu, không đổi gì).
        /// </summary>
        public List<LoaiGiaDo> BoDongVatLieu(BangGiaDo macDinh)
        {
            var loai = (Dong ?? new List<DongGiaDo>()).Where(d => d != null && VatLieuGiaDo.CoMau(d.VatLieu)).Select(d => d.Loai).Distinct().ToList();
            if (loai.Count == 0) return loai;
            var moi = new List<DongGiaDo>();
            var daChen = new HashSet<LoaiGiaDo>();
            foreach (var d in Dong)
            {
                if (d == null) continue;
                if (!loai.Contains(d.Loai)) { moi.Add(d); continue; }
                if (!daChen.Add(d.Loai)) continue;
                moi.AddRange((macDinh?.Dong ?? new List<DongGiaDo>()).Where(x => x != null && x.Loai == d.Loai && !VatLieuGiaDo.CoMau(x.VatLieu))
                    .Select(x => new DongGiaDo { Loai = x.Loai, TuMm = x.TuMm, DenMm = x.DenMm, Gia = x.Gia, KhoangMaxMm = x.KhoangMaxMm, DkTyMm = x.DkTyMm }));
            }
            Dong = moi;
            return loai;
        }

        /// <summary>
        /// Dòng cho loại + cỡ (mm): TuMm &lt; cỡ ≤ DenMm (cỡ 0 vào dòng đầu của loại). ƯU TIÊN dòng có mẫu vật liệu khớp <paramref name="vatLieu"/>
        /// (tên kiểu ống + vật liệu ống — <see cref="VatLieuGiaDo.Khop"/>), rồi dòng không ghi vật liệu. null = bảng không có dòng nào cho cỡ này.
        /// </summary>
        public DongGiaDo DongCho(LoaiGiaDo loai, double coMm, string vatLieu)
        {
            var hop = Dong.Where(d => d != null && d.Loai == loai && (coMm > d.TuMm || (d.TuMm <= 0 && coMm >= 0)) && coMm <= d.DenMm + 1e-6)
                          .OrderBy(d => d.TuMm).ToList();
            if (!string.IsNullOrWhiteSpace(vatLieu))
            {
                var theoVatLieu = hop.FirstOrDefault(d => VatLieuGiaDo.Khop(d.VatLieu, vatLieu));
                if (theoVatLieu != null) return theoVatLieu;
            }
            return hop.FirstOrDefault(d => !VatLieuGiaDo.CoMau(d.VatLieu));
        }

        /// <summary>Khoá nhóm kiểm cỡ (chồng / hở) của một dòng: loại + vật liệu — dòng KHÁC vật liệu được trùng cỡ (PPR và thép cùng DN25).</summary>
        public static string KhoaKiemCo(LoaiGiaDo loai, string vatLieu) => loai + "|" + VatLieuGiaDo.Khoa(vatLieu);

        /// <summary>
        /// Các cặp dòng (chỉ số trong <see cref="Dong"/>, nhỏ trước) CHỒNG cỡ nhau trong cùng (loại, vật liệu) — lệnh lấy dòng đầu khớp nên dòng sau
        /// bị lờ lặng lẽ. Dòng khác vật liệu được trùng cỡ (dòng có mẫu khớp được ưu tiên). Dòng Từ ≥ Đến bỏ qua (hộp thoại báo riêng).
        /// </summary>
        public List<Tuple<int, int>> CoChongNhau()
        {
            var kq = new List<Tuple<int, int>>();
            foreach (var g in Dong.Select((d, i) => new { d, i }).Where(x => x.d != null && x.d.DenMm > x.d.TuMm).GroupBy(x => KhoaKiemCo(x.d.Loai, x.d.VatLieu)))
            {
                var s = g.OrderBy(x => x.d.TuMm).ThenBy(x => x.i).ToList();
                for (int j = 1; j < s.Count; j++)
                    if (s[j].d.TuMm < s[j - 1].d.DenMm - 1e-6) kq.Add(Tuple.Create(Math.Min(s[j - 1].i, s[j].i), Math.Max(s[j - 1].i, s[j].i)));
            }
            return kq;
        }

        /// <summary>Thanh trapeze (mm) cho ống rộng ngoài (gồm bảo ôn) <paramref name="rongNgoaiMm"/>: rộng + 2 × tim ty cách mép + 2 × ty cách đầu thanh.</summary>
        public double DaiThanhMm(double rongNgoaiMm) => rongNgoaiMm + 2 * TimTyCachMepMm + 2 * TyCachDauThanhMm;

        /// <summary>Luật rải dọc tuyến cho dòng <paramref name="d"/>.</summary>
        public LuatRaiGiaDo LuatRai(DongGiaDo d) => new LuatRaiGiaDo { KhoangMaxMm = d?.KhoangMaxMm > 0 ? d.KhoangMaxMm : 1700, CachPhuKienMm = CachPhuKienMm };
    }

    /// <summary>Luật rải giá trên MỘT tuyến ống thẳng (mm). Mặc định = quy cách bản tầng 5 của anh.</summary>
    public sealed class LuatRaiGiaDo
    {
        /// <summary>Khoảng 2 giá liền nhau tối đa (bản T5: 1700 cho mọi cỡ).</summary>
        public double KhoangMaxMm { get; set; } = 1700;
        /// <summary>Giá đầu / cuối cách phụ kiện ở 2 đầu tuyến (bản T5: ~500).</summary>
        public double CachPhuKienMm { get; set; } = 500;
        /// <summary>Tuyến ngắn hơn mức này: không đặt (ống bên đỡ) — luật 13/11.</summary>
        public double OngNganMinMm { get; set; } = 400;
        /// <summary>Tuyến tới mức này: 1 giá giữa — luật 13/11.</summary>
        public double MotGiaToiDaMm { get; set; } = 1000;
        /// <summary>2 giá liền nhau không gần hơn mức này.</summary>
        public double CachGiaToiThieuMm { get; set; } = 300;
        /// <summary>Tim giá không sát 2 đầu tuyến hơn mức này (bích nối phụ kiện ở đầu tuyến).</summary>
        public double SatDauToiThieuMm { get; set; } = 150;
    }

    /// <summary>Kết quả rải giá một tuyến.</summary>
    public sealed class KetQuaRaiGia
    {
        /// <summary>Tim giá, tính từ đầu tuyến (mm), tăng dần.</summary>
        public List<double> ViTriMm { get; } = new List<double>();
        /// <summary>null = ổn; có = câu Cần kiểm ngắn (vd khoảng giá vượt khoảng tối đa vì vùng cấm dài).</summary>
        public string CanKiem { get; internal set; }
        /// <summary>Vì sao không đặt giá nào (ống ngắn, không có chỗ…); null khi có giá.</summary>
        public string KhongDat { get; internal set; }
    }

    /// <summary>
    /// RẢI GIÁ ĐỠ dọc một tuyến ống thẳng (thuần, không Revit). Quy cách bản tầng 5 của anh: giá đầu cách phụ kiện 500, các giá cách nhau ĐÚNG
    /// khoảng tối đa (1700), giá cuối cách phụ kiện 500 (khoảng cuối ngắn hơn). Né vùng cấm (mối bích ± 150, thân tap, ống chắn ty, tường ống
    /// xuyên qua…): dời giá về chỗ được gần nhất, ưu tiên dời LÙI để khoảng không vượt tối đa. Tuyến &lt; 400 không đặt; ≤ 1000 (hoặc chưa đủ chỗ
    /// 2 giá) đặt 1 giá giữa.
    /// </summary>
    public static class RaiGiaDo
    {
        const double Buoc = 5;

        public static KetQuaRaiGia Rai(double daiMm, LuatRaiGiaDo luat, IReadOnlyList<VungCam> cam = null)
        {
            if (luat == null) throw new ArgumentNullException(nameof(luat));
            var kq = new KetQuaRaiGia();
            double L = daiMm;
            if (!(L > 0)) { kq.KhongDat = "Ống dài 0"; return kq; }
            var vung = cam ?? new VungCam[0];
            // min ≥ bước dò: CachGiaToiThieuMm = 0 (anh sửa trong bảng) thì LuiToi trả lại chính p → vòng lặp không tiến, treo Revit (soát 22/11)
            double sat = Math.Max(0, luat.SatDauToiThieuMm), S = Math.Max(Buoc, luat.KhoangMaxMm), min = Math.Max(Buoc, luat.CachGiaToiThieuMm);
            bool Duoc(double x) => x >= sat - 1e-6 && x <= L - sat + 1e-6 && !vung.Any(v => x > v.TuMm + 1e-6 && x < v.DenMm - 1e-6);
            // chỗ được gần đích nhất trong [lo, hi] (bước 5 mm, hoà → phía thấp)
            double? GanNhat(double dich, double lo, double hi)
            {
                if (hi < lo) return null;
                dich = Math.Min(hi, Math.Max(lo, dich));
                for (double d = 0; d <= hi - lo + Buoc; d += Buoc)
                {
                    double a = dich - d, b = dich + d;
                    if (a >= lo - 1e-6 && Duoc(a)) return Math.Max(lo, a);
                    if (b <= hi + 1e-6 && Duoc(b)) return Math.Min(hi, b);
                }
                return null;
            }
            // chỗ được LỚN NHẤT ≤ dich, không dưới lo (giữ khoảng ≤ tối đa)
            double? LuiToi(double dich, double lo)
            {
                for (double x = dich; x >= lo - 1e-6; x -= Buoc) if (Duoc(x)) return x;
                return null;
            }

            if (L < luat.OngNganMinMm)
            {
                kq.KhongDat = "Ống ngắn " + Math.Round(L) + " < " + Math.Round(luat.OngNganMinMm) + " — ống bên đỡ";
                return kq;
            }
            double a0 = Math.Max(sat, Math.Min(luat.CachPhuKienMm, L / 2));
            if (L <= luat.MotGiaToiDaMm || L - 2 * a0 < min)
            {
                var g = GanNhat(L / 2, sat, L - sat);
                if (g == null) kq.KhongDat = "Không có chỗ đặt giá " + LyDoVuong;
                else kq.ViTriMm.Add(g.Value);
                return kq;
            }

            var dau = GanNhat(a0, sat, a0 + S / 2) ?? GanNhat(a0, sat, L - sat);
            if (dau == null) { kq.KhongDat = "Không có chỗ đặt giá " + LyDoVuong; return kq; }
            kq.ViTriMm.Add(dau.Value);
            double p = dau.Value, cuoi = L - a0;
            while (cuoi - p > S + 1e-6)
            {
                // còn đúng 1 giá giữa mà đặt ở p + S thì khoảng cuối < tối thiểu (giá cuối bị bỏ, giá cuối thật xa phụ kiện) → kéo giá giữa về cuoi − tối thiểu.
                // CHỈ kéo khi kéo được mà 2 khoảng vẫn ≥ tối thiểu; không thì bước thường p + S (soát 23/11 #11: khoảng < 2 × tối thiểu, vd thoát nước
                // 500 — kéo về dưới p + tối thiểu → LuiToi trả null → báo nhầm "Khoảng giá vượt" dù giá vẫn cách đều 500)
                double dich = cuoi - p < S + min && cuoi - min >= p + min - 1e-6 ? cuoi - min : p + S;
                var x = LuiToi(dich, p + min);
                if (x == null)
                {
                    // vùng cấm dài hơn khoảng tối đa: lấy chỗ được đầu tiên sau đó + báo khi khoảng THẬT vượt
                    x = GanNhat(p + S, p + S, L - sat);
                    if (x == null) break;
                    if (x.Value - p > S + 1e-6) kq.CanKiem = kq.CanKiem ?? "Khoảng giá vượt " + Math.Round(S) + " mm " + LyDoVuong;
                }
                kq.ViTriMm.Add(x.Value);
                p = x.Value;
            }
            if (cuoi - p >= min - 1e-6)
            {
                var x = GanNhat(cuoi, p + min, L - sat);
                if (x != null && x.Value - p > S + 1e-6) kq.CanKiem = kq.CanKiem ?? "Khoảng giá vượt " + Math.Round(S) + " mm " + LyDoVuong;
                if (x != null) kq.ViTriMm.Add(x.Value);
            }
            // đoạn ĐẦU / CUỐI tuyến không giá dài hơn khoảng tối đa (giá đầu bị đẩy xa, vòng rải dừng sớm) → báo, không im lặng (soát 22/11)
            if (kq.CanKiem == null && kq.ViTriMm.Count > 0 && (kq.ViTriMm[0] > S + 1e-6 || L - kq.ViTriMm[kq.ViTriMm.Count - 1] > S + 1e-6))
                kq.CanKiem = "Đầu / cuối tuyến có đoạn không giá > " + Math.Round(S) + " mm " + LyDoVuong;
            return kq;
        }

        /// <summary>Lý do chung của câu Cần kiểm / không đặt được (vùng cấm gồm mối bích, tap, ống chắn ty, tường ống xuyên qua).</summary>
        const string LyDoVuong = "(vướng mối bích / tap / ống chắn ty / tường)";

        /// <summary>Vùng cấm đặt giá quanh mối bích (tâm mối ± <paramref name="neMm"/>).</summary>
        public static List<VungCam> VungMoi(IEnumerable<double> tamMoiMm, double neMm)
            => (tamMoiMm ?? Enumerable.Empty<double>()).Select(m => new VungCam(m - neMm, m + neMm)).ToList();

        /// <summary>sin của góc ống – tường nhỏ hơn mức này (≈ 10°): ống chạy dọc tường, không phải xuyên qua — <see cref="VungTuong"/> không áp.</summary>
        public static readonly double SinXuyenTuongMin = Math.Sin(10 * Math.PI / 180);

        /// <summary>
        /// Vùng cấm quanh chỗ trục ống XUYÊN TƯỜNG (soát 23/11 #6: giá rơi đúng tim tường — thanh V / đai và ty nằm trong tường, không né, không báo).
        /// Tim tường cắt trục ống tại <paramref name="sGiaoMm"/> (mm dọc trục), tường dày <paramref name="dayMm"/>, góc ống – tường có sin / cos
        /// <paramref name="sinGoc"/> / <paramref name="cosGoc"/>. Thanh (hoặc đai) vuông góc trục, nửa dài <paramref name="nuaThanhMm"/>, bề thép
        /// <paramref name="beThanhMm"/> (dọc trục), lề <paramref name="leMm"/> (ê cu, khe hở). Thanh không chạm dải tường khi
        /// |x − s|·sin − nửa thanh·|cos| &gt; dày / 2 → r = (dày / 2 + nửa thanh·|cos|) / |sin| + bề thép / 2 + lề. Ống gần song song tường
        /// (|sin| &lt; <see cref="SinXuyenTuongMin"/>) → null (không phải chỗ xuyên).
        /// </summary>
        public static VungCam VungTuong(double sGiaoMm, double dayMm, double sinGoc, double cosGoc, double nuaThanhMm, double beThanhMm, double leMm)
        {
            double sin = Math.Abs(sinGoc), cos = Math.Abs(cosGoc);
            if (sin < SinXuyenTuongMin) return null;
            double r = (Math.Max(0, dayMm) / 2 + Math.Max(0, nuaThanhMm) * cos) / sin + Math.Max(0, beThanhMm) / 2 + Math.Max(0, leMm);
            return new VungCam(sGiaoMm - r, sGiaoMm + r);
        }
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

    /// <summary>
    /// GIÁ 2 LỚP (anh 22/11: 2 ống chồng nhau dùng CHUNG 2 cây ty, kéo dài thanh V — không để ty ống dưới đâm ống trên, không thừa giá).
    /// Toạ độ NGANG đo vuông góc tuyến (mm): ống 1 tâm u1, nửa bề rộng ngoài (gồm bảo ôn) r1; ống 2 tâm u2, nửa bề rộng r2.
    /// </summary>
    public static class HaiLop
    {
        /// <summary>2 ống (nhìn mặt bằng) chồng lên nhau hoặc mép cách nhau dưới <paramref name="satMm"/> → ty của ống dưới vướng ống trên.</summary>
        public static bool ChongNgang(double u1, double r1, double u2, double r2, double satMm) => Math.Abs(u1 - u2) < r1 + r2 + satMm;

        /// <summary>
        /// Thanh CHUNG cho 2 ống: phủ từ mép ngoài trái nhất tới mép ngoài phải nhất (2 ống lệch nhau vẫn đủ), tim ty cách mép
        /// <paramref name="timTyCachMepMm"/>, ty cách đầu thanh <paramref name="tyCachDauMm"/>. Trả tâm thanh (toạ độ ngang) + dài thanh.
        /// </summary>
        public static ThanhHaiLop ThanhChung(double u1, double r1, double u2, double r2, double timTyCachMepMm, double tyCachDauMm)
        {
            double trai = Math.Min(u1 - r1, u2 - r2), phai = Math.Max(u1 + r1, u2 + r2);
            return new ThanhHaiLop((trai + phai) / 2, (phai - trai) + 2 * timTyCachMepMm + 2 * tyCachDauMm);
        }

        /// <summary>Đoạn chung dọc tuyến của [a0, a1] và [b0, b1] (mm); null nếu ngắn hơn <paramref name="chongMinMm"/>.</summary>
        public static VungCam DoanChung(double a0, double a1, double b0, double b1, double chongMinMm)
        {
            double tu = Math.Max(Math.Min(a0, a1), Math.Min(b0, b1)), den = Math.Min(Math.Max(a0, a1), Math.Max(b0, b1));
            return den - tu >= chongMinMm - 1e-6 ? new VungCam(tu, den) : null;
        }
    }

    /// <summary>Thanh chung của giá 2 lớp: tâm (toạ độ ngang, mm) + dài thanh (mm).</summary>
    public sealed class ThanhHaiLop
    {
        public ThanhHaiLop(double tamMm, double daiMm) { TamMm = tamMm; DaiMm = daiMm; }
        public double TamMm { get; }
        public double DaiMm { get; }
    }
}
