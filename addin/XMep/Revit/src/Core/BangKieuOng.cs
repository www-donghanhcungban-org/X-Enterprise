using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XMEP.Core.Luat
{
    /// <summary>
    /// Một dòng bảng kiểu ống gió chữ nhật: áp cho ống có CẠNH LỚN max(W, H) thoả Tu ≤ cạnh &lt; Den (Den ≤ 0 = không giới hạn).
    /// Giữ đúng ngữ nghĩa bảng của XMep v1 (DuctKindRow) để nhập lại được bảng anh đang dùng.
    /// </summary>
    public sealed class DongKieuOng
    {
        /// <summary>Cạnh lớn từ (mm, tính cả mốc này).</summary>
        public double Tu { get; set; }

        /// <summary>Cạnh lớn đến (mm, KHÔNG tính mốc này); ≤ 0 = không giới hạn.</summary>
        public double Den { get; set; }

        /// <summary>Kiểu mối ghép: C / TDC / V.</summary>
        public string Kieu { get; set; } = "TDC";

        /// <summary>Tên Duct Type (chữ nhật) trong mô hình; rỗng = lệnh không đổi type cho dòng này.</summary>
        public string DuctType { get; set; } = "";

        /// <summary>Family mặt bích "Family : Type" (dùng cho Chia ống); rỗng = không chèn.</summary>
        public string MoiNoi { get; set; } = "";

        /// <summary>Quy cách dài đốt (mm). Lệnh chia C và TDC dùng phủ bì tới tâm mối; V dùng chiều dài thân.</summary>
        public double DaiDot { get; set; }

        public bool Khop(double canhLonMm) => canhLonMm >= Tu && (Den <= 0 || canhLonMm < Den);

        public string MoTaKhoang()
            => Den <= 0 ? "≥ " + So(Tu) + " mm" : So(Tu) + "–" + So(Den) + " mm";

        internal static string So(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>Một vấn đề của bảng kiểu ống (kết quả <see cref="BangKieuOng.KiemTraDayDu"/>).</summary>
    public sealed class VanDeBang
    {
        public VanDeBang(bool chan, string moTa, bool chiChiaOng = false)
        {
            Chan = chan;
            MoTa = moTa;
            ChiChiaOng = chiChiaOng;
        }

        /// <summary>
        /// Vấn đề chỉ ảnh hưởng việc CHIA ỐNG (dài đốt) — lệnh Đổi kiểu ống bỏ qua, hộp thoại Đổi kiểu (không có cột dài đốt) không hiện
        /// (anh 21/11: chỉ hiện chữ cần thiết).
        /// </summary>
        public bool ChiChiaOng { get; }

        /// <summary>
        /// true = lỗi CHẶN (bảng rỗng, chồng lấn, Từ ≥ Đến, kiểu lạ, mốc không phải số): lệnh Đổi kiểu ống ghi Không làm được cho MỌI ống,
        /// không mở giao dịch — không đoán dòng nào đúng (đặc tả doi_kieu_ong.md:205, ca C23).
        /// false = không chặn (khoảng hở, thiếu dòng đầu / cuối, Từ âm, dài đốt): chỉ ống rơi vào chỗ đó mới không đổi được (có lý do riêng),
        /// lệnh ghi một dòng Cần kiểm chung.
        /// </summary>
        public bool Chan { get; }

        /// <summary>Câu báo — nêu số dòng (thứ tự trong bảng, bắt đầu từ 1) và kiểu của dòng.</summary>
        public string MoTa { get; }

        public override string ToString() => MoTa;
    }

    /// <summary>
    /// Bảng kiểu ống gió (C / TDC / V) theo cạnh lớn. Luật mặc định theo anh Vĩnh (ghi nhớ 12/11): ống &lt; 600 bích C dài đốt 1180;
    /// ≥ 600 TDC 1110; mặc định thêm V cho ≥ 2500 (như v1). Bảng do người dùng sửa; <see cref="KiemTraDayDu"/> bắt lỗi bảng
    /// (khoảng hở, chồng lấn) mà v1 bỏ qua — vd bảng 0–500 C / 601–2500 TDC làm ống cạnh 500…600 không đổi được mà không báo.
    /// </summary>
    public sealed class BangKieuOng
    {
        public static readonly string[] CacKieu = { "C", "TDC", "V" };

        /// <summary>Dung sai cộng thêm vào cạnh lớn khi so (sai số đổi feet ↔ mm), giống v1.</summary>
        public const double DungSaiMm = 0.01;

        public List<DongKieuOng> Dong { get; set; } = new List<DongKieuOng>();

        /// <summary>Dài đốt ống gió TRÒN (không theo bảng chữ nhật), mm.</summary>
        public double DaiDotOngTron { get; set; } = 3000;

        /// <summary>Mối nối ống tròn "Family : Type"; rỗng = theo Routing Preferences của type ống.</summary>
        public string MoiNoiOngTron { get; set; } = "";

        /// <summary>
        /// Dài đốt ban đầu theo kiểu: TDC 1110; C và V 1180 (anh xác nhận 13/10/2026 trong BKL.lsp: "TDC dài nhất 1110, C và V dài nhất 1180";
        /// skill quy-dinh.md, ghi nhớ duct-takeoff-rules). XMep v1 (CmdDuctKind) để V 1110 là SAI — đã sửa 21/11.
        /// </summary>
        public static double DaiDotBanDau(string kieu) => kieu == "TDC" ? 1110 : 1180;

        /// <summary>Dài đốt hợp lý (mm): ngoài khoảng này gần như chắc là gõ nhầm (vd "1.180" kiểu Việt bị hiểu thành 1,18).</summary>
        public const double DaiDotNhoNhat = 300, DaiDotLonNhat = 6000;

        public static BangKieuOng MacDinh()
        {
            var b = new BangKieuOng();
            b.Dong.Add(new DongKieuOng { Tu = 0, Den = 600, Kieu = "C", DaiDot = 1180 });
            b.Dong.Add(new DongKieuOng { Tu = 600, Den = 2500, Kieu = "TDC", DaiDot = 1110 });
            b.Dong.Add(new DongKieuOng { Tu = 2500, Den = 0, Kieu = "V", DaiDot = 1180 });
            return b;
        }

        /// <summary>
        /// Dòng ĐẦU TIÊN khớp cạnh lớn (đã cộng dung sai); null nếu không dòng nào khớp. Bảng chồng lấn là lỗi CHẶN
        /// (<see cref="LoiChan"/>): lệnh phải dừng TRƯỚC khi gọi hàm này, không để "dòng đầu tiên" lặng lẽ thắng như v1.
        /// </summary>
        public DongKieuOng DongCho(double canhLonMm)
        {
            if (double.IsNaN(canhLonMm) || canhLonMm <= 0) return null;
            var b = canhLonMm + DungSaiMm;
            return Dong.FirstOrDefault(d => d.Khop(b));
        }
        /// <summary>
        /// Chuẩn hoá bảng (khi đọc từ tệp VÀ trước khi lưu): SẮP DÒNG THEO MỐC 'TỪ' (như v1 khi lưu — trước đây cửa sổ lưu theo thứ tự
        /// thêm dòng, nên "dòng thứ mấy" trong câu báo phụ thuộc thao tác); dài đốt ≤ 0 → giá trị ban đầu theo kiểu; chuỗi null → rỗng.
        /// Sắp ổn định: dòng cùng mốc 'từ' giữ thứ tự cũ. Giữ nguyên đối tượng danh sách <see cref="Dong"/>.
        /// </summary>
        public void ChuanHoa()
        {
            if (Dong == null) Dong = new List<DongKieuOng>();
            foreach (var d in Dong)
            {
                d.Kieu = (d.Kieu ?? "").Trim().ToUpperInvariant();
                d.DuctType = d.DuctType ?? "";
                d.MoiNoi = d.MoiNoi ?? "";
                if (d.DaiDot <= 0) d.DaiDot = DaiDotBanDau(d.Kieu);
            }
            var sap = Dong.OrderBy(d => d.Tu).ToList();   // LINQ OrderBy ổn định (List.Sort thì không)
            Dong.Clear();
            Dong.AddRange(sap);
            if (DaiDotOngTron <= 0) DaiDotOngTron = 3000;
            MoiNoiOngTron = MoiNoiOngTron ?? "";
        }

        /// <summary>
        /// Nối liền mốc (hộp thoại Đổi kiểu ống: MỖI MỐC NHẬP MỘT LẦN, dùng chung cho 2 dòng liền nhau — không thể hở / chồng).
        /// Sắp theo 'Từ'; dòng đầu bắt đầu từ 0; dòng nào cũng KẾT THÚC đúng chỗ dòng sau BẮT ĐẦU (Đến[i] = Từ[i+1]) — khoảng hở
        /// thuộc về dòng TRÊN (bảng anh nhập kiểu "0–600 C / 601–2500 TDC" nghĩa là 600 vẫn là C), chỗ chồng thì dòng sau thắng.
        /// Dòng cuối giữ Đến (0 = không giới hạn). Trả câu ngắn cho từng chỗ đã đổi (rỗng = bảng vốn liền mốc).
        /// </summary>
        public List<string> NoiLienMoc()
        {
            var ghi = new List<string>();
            if (Dong == null || Dong.Count == 0) return ghi;
            var sap = Dong.OrderBy(d => d.Tu).ToList();   // ổn định
            Dong.Clear();
            Dong.AddRange(sap);
            if (Dong[0].Tu != 0 && MocLaSo(Dong[0]))
            {
                ghi.Add("Dòng " + Dong[0].Kieu + " nay bắt đầu từ 0 (trước " + DongKieuOng.So(Dong[0].Tu) + ").");
                Dong[0].Tu = 0;
            }
            for (int i = 0; i + 1 < Dong.Count; i++)
            {
                var d = Dong[i];
                var sau = Dong[i + 1];
                if (!MocLaSo(d) || !MocLaSo(sau) || d.Den == sau.Tu) continue;
                ghi.Add(d.Den <= 0
                    ? "Dòng " + d.Kieu + " nay tới " + DongKieuOng.So(sau.Tu) + " (trước không giới hạn)."
                    : "Dòng " + d.Kieu + " nay tới " + DongKieuOng.So(sau.Tu) + " (trước " + DongKieuOng.So(d.Den) + ")"
                      + (sau.Tu > d.Den ? " — nối khe " + DongKieuOng.So(d.Den) + "–" + DongKieuOng.So(sau.Tu) + "." : " — bỏ chỗ chồng lên dòng " + sau.Kieu + "."));
                d.Den = sau.Tu;
            }
            return ghi;
        }

        /// <summary>Mọi vấn đề của bảng, chỉ lấy câu báo (cửa sổ Bảng kiểu ống liệt kê đủ). Phân mức chặn / không chặn: <see cref="KiemTraDayDu"/>.</summary>
        public List<string> KiemTra() => KiemTraDayDu().Select(v => v.MoTa).ToList();

        /// <summary>Lỗi CHẶN (lệnh Đổi kiểu ống phải dừng cả lệnh): bảng rỗng, chồng lấn, Từ ≥ Đến, kiểu lạ, mốc không phải số.</summary>
        public List<string> LoiChan() => KiemTraDayDu().Where(v => v.Chan).Select(v => v.MoTa).ToList();

        /// <summary>Vấn đề KHÔNG chặn (lệnh vẫn chạy, ghi Cần kiểm chung): khoảng hở, thiếu dòng đầu / cuối, Từ âm, dài đốt.</summary>
        public List<string> VanDeKhongChan() => KiemTraDayDu().Where(v => !v.Chan).Select(v => v.MoTa).ToList();

        /// <summary>
        /// Kiểm bảng, trả danh sách vấn đề kèm mức (rỗng = ổn). CHẶN: bảng rỗng, kiểu lạ, Từ ≥ Đến, mốc không phải số, CHỒNG LẤN
        /// (không đoán dòng nào thắng — v1 lấy dòng đầu, im lặng). KHÔNG CHẶN: KHOẢNG HỞ giữa các dòng, thiếu dòng đầu / dòng tới vô hạn,
        /// Từ âm, dài đốt ≤ 0 / bất thường. Câu báo nêu số dòng (thứ tự trong bảng, từ 1) và kiểu của dòng.
        /// </summary>
        public List<VanDeBang> KiemTraDayDu()
        {
            var vd = new List<VanDeBang>();
            if (Dong == null || Dong.Count == 0) { vd.Add(new VanDeBang(true, "Bảng kiểu nối rỗng — không ống nào đổi được.")); return vd; }
            for (int i = 0; i < Dong.Count; i++)
            {
                var d = Dong[i];
                var ten = TenDong(i);
                if (!MocLaSo(d)) vd.Add(new VanDeBang(true, ten + ": mốc 'từ' / 'đến' không phải số hữu hạn — sửa lại."));
                if (Array.IndexOf(CacKieu, d.Kieu) < 0) vd.Add(new VanDeBang(true, ten + ": kiểu \"" + d.Kieu + "\" không thuộc C / TDC / V."));
                if (d.Tu < 0) vd.Add(new VanDeBang(false, ten + ": mốc 'từ' âm."));
                if (d.Den > 0 && d.Den <= d.Tu) vd.Add(new VanDeBang(true, ten + ": mốc 'đến' không lớn hơn mốc 'từ' — dòng không bao giờ khớp."));
                if (d.DaiDot <= 0) vd.Add(new VanDeBang(false, ten + ": dài đốt phải > 0.", chiChiaOng: true));
                else if (d.DaiDot < DaiDotNhoNhat || d.DaiDot > DaiDotLonNhat)
                    vd.Add(new VanDeBang(false, ten + ": dài đốt " + DongKieuOng.So(d.DaiDot) + " mm bất thường (ngoài " + DongKieuOng.So(DaiDotNhoNhat) + "–" + DongKieuOng.So(DaiDotLonNhat)
                           + " mm) — kiểm lại (gõ \"1.180\" kiểu Việt sẽ thành 1,18 mm).", chiChiaOng: true));
            }
            // dò hở / chồng trên các dòng dùng được (dòng hỏng mốc đã báo ở trên thì bỏ qua), sắp theo mốc 'từ' nhưng GIỮ SỐ DÒNG GỐC
            // để câu báo chỉ đúng dòng anh thấy trong bảng (trước đây câu "chồng lên dòng trước" gắn vào dòng có 'từ' lớn hơn — dễ hiểu ngược)
            var ds = Enumerable.Range(0, Dong.Count).Where(i => DungDuoc(Dong[i])).OrderBy(i => Dong[i].Tu).ToList();
            if (ds.Count == 0) return vd;
            var dau = Dong[ds[0]];
            if (dau.Tu > 0)
                vd.Add(new VanDeBang(false, "Cạnh lớn dưới " + DongKieuOng.So(dau.Tu) + " mm không có dòng nào (trước " + TenNgan(ds[0]) + ") — ống cỡ này sẽ không đổi kiểu."));
            int iPhu = ds[0];             // dòng đang phủ xa nhất
            double phu = DenThuc(dau);    // mốc phủ xa nhất tới lúc này
            for (int k = 1; k < ds.Count; k++)
            {
                int i = ds[k];
                var d = Dong[i];
                double den = DenThuc(d);
                if (d.Tu > phu)
                    vd.Add(new VanDeBang(false, "Khoảng cạnh lớn " + DongKieuOng.So(phu) + "–" + DongKieuOng.So(d.Tu) + " mm không có dòng nào (giữa "
                                                 + TenNgan(iPhu) + " và " + TenNgan(i) + ") — ống cỡ này sẽ không đổi kiểu."));
                else if (d.Tu < phu)
                    vd.Add(new VanDeBang(true, TenDong(i) + " chồng lên " + TenDong(iPhu, false) + " ở khoảng " + Khoang(d.Tu, Math.Min(phu, den))
                                                + " — không biết ống cỡ này theo dòng nào; sửa mốc cho liền nhau."));
                if (den > phu) { phu = den; iPhu = i; }
            }
            if (!double.IsPositiveInfinity(phu))
                vd.Add(new VanDeBang(false, "Cạnh lớn từ " + DongKieuOng.So(phu) + " mm trở lên không có dòng nào (sau " + TenNgan(iPhu) + ") — ống cỡ này sẽ không đổi kiểu."));
            return vd;
        }

        /// <summary>"Dòng 2 (TDC, 600–2500 mm)" — số dòng theo thứ tự trong bảng, bắt đầu từ 1.</summary>
        string TenDong(int i, bool vietHoa = true) => (vietHoa ? "Dòng " : "dòng ") + (i + 1) + " (" + Dong[i].Kieu + ", " + Dong[i].MoTaKhoang() + ")";

        /// <summary>"dòng 2 (TDC)".</summary>
        string TenNgan(int i) => "dòng " + (i + 1) + " (" + Dong[i].Kieu + ")";

        static bool MocLaSo(DongKieuOng d) => !double.IsNaN(d.Tu) && !double.IsInfinity(d.Tu) && !double.IsNaN(d.Den);

        /// <summary>Dòng có thể khớp một cạnh nào đó (mốc là số, Đến &gt; Từ hoặc không giới hạn).</summary>
        static bool DungDuoc(DongKieuOng d) => MocLaSo(d) && (d.Den <= 0 || d.Den > d.Tu);

        /// <summary>Mốc 'đến' thực: ≤ 0 (không giới hạn) → +∞.</summary>
        static double DenThuc(DongKieuOng d) => d.Den <= 0 ? double.PositiveInfinity : d.Den;

        static string Khoang(double tu, double den)
            => double.IsPositiveInfinity(den) ? "≥ " + DongKieuOng.So(tu) + " mm" : DongKieuOng.So(tu) + "–" + DongKieuOng.So(den) + " mm";
    }
}
