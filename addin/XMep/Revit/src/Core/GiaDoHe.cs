using System;
using System.Collections.Generic;
using System.Linq;

namespace XMEP.Core.Luat
{
    /// <summary>
    /// NHÓM HỆ cho giá đỡ "các hệ" (anh 22/11: Chiller, CTN, PCCC, Điện). Ống nước phân nhóm theo PHÂN LOẠI HỆ Revit (PipingSystemType.SystemClassification,
    /// truyền vào dưới dạng tên enum) — không theo tên hệ (tên do người vẽ đặt, vd "FSP 696", "CHWS 1"). Mỗi nhóm một bảng khoảng / ty riêng:
    /// ống thép nước lạnh, PPR cấp nước, uPVC thoát nước, thép PCCC khác nhau xa.
    /// </summary>
    public static class NhomHe
    {
        /// <summary>Các loại ống nước theo nhóm hệ (thứ tự hiện trong bảng).</summary>
        public static readonly LoaiGiaDo[] OngNuoc = { LoaiGiaDo.OngChiller, LoaiGiaDo.OngCapNuoc, LoaiGiaDo.OngThoatNuoc, LoaiGiaDo.OngPCCC, LoaiGiaDo.OngNuocKhac };

        /// <summary>Phân loại hệ ống Revit (tên enum PipeSystemType) → nhóm giá. Chưa biết / Other / không hệ → ống khác.</summary>
        public static LoaiGiaDo TheoPhanLoai(string phanLoai)
        {
            switch ((phanLoai ?? "").Trim())
            {
                case "SupplyHydronic":
                case "ReturnHydronic":
                    return LoaiGiaDo.OngChiller;
                case "DomesticColdWater":
                case "DomesticHotWater":
                    return LoaiGiaDo.OngCapNuoc;
                case "Sanitary":
                case "Vent":
                case "CondensateDrain":   // nước ngưng (MEPSystemClassification) — ống thoát, có dốc
                case "Storm":             // nước mưa
                    return LoaiGiaDo.OngThoatNuoc;
                case "Recirculation":     // hồi nước nóng sinh hoạt
                    return LoaiGiaDo.OngCapNuoc;
                case "FireProtectWet":
                case "FireProtectDry":
                case "FireProtectPreaction":
                case "FireProtectOther":
                    return LoaiGiaDo.OngPCCC;
                default:
                    return LoaiGiaDo.OngNuocKhac;
            }
        }

        public static bool LaOngNuoc(LoaiGiaDo l) => Array.IndexOf(OngNuoc, l) >= 0;

        /// <summary>Phân loại Revit "yếu" (người vẽ hay dùng bừa: file dự án thử xếp "chileer SHWS" vào FireProtectOther) → nhận theo TÊN trước.</summary>
        static readonly string[] PhanLoaiYeu = { "", "OtherPipe", "UndefinedSystemType", "FireProtectOther", "Global", "Fitting" };

        // chữ đầu (token) của tên hệ / viết tắt / tên loại hệ: "CHWS 1" → CHWS; "Nuoc - SP" → NUOC, SP. So KHỚP NGUYÊN token (CW ≠ CWS).
        static readonly string[] TokChiller = { "CHWS", "CHWR", "CHS", "CHR", "CHW", "CWS", "CWR", "CDWS", "CDWR", "CDW", "SHWS", "SHWR", "HWS", "HWR" };
        static readonly string[] TokCap = { "CW", "HW", "DCW", "DHW", "HWC", "WS" };
        static readonly string[] TokThoat = { "SP", "WP", "DP", "KP", "VP", "RWP", "RW", "CDP", "SD" };
        static readonly string[] TokPCCC = { "FSP", "FP", "SPK", "FH", "FW", "PCCC" };
        // cụm chữ trong tên (đã bỏ dấu, viết hoa)
        static readonly string[] ChuChiller = { "CHILLER", "CHILEER", "CONDENSER", "GIAI NHIET", "NUOC LANH", "HYDRONIC" };
        static readonly string[] ChuPCCC = { "SPRINKLER", "FIRE", "CHUA CHAY", "PCCC" };
        static readonly string[] ChuThoat = { "DRAIN", "THOAT", "VENT", "THONG HOI", "NUOC THAI", "SANITARY", "NGUNG" };
        static readonly string[] ChuCap = { "COLD WATER", "HOT WATER", "CAP NUOC", "NUOC NONG", "SINH HOAT", "DOMESTIC" };

        /// <summary>
        /// Nhận nhóm hệ ống nước: phân loại Revit "mạnh" (Hydronic / Domestic / Sanitary / Vent / FireProtectWet…) dùng thẳng; phân loại "yếu"
        /// (Other / chưa xác định / FireProtectOther) thì nhận theo TÊN: token đầu (CHWS, CWS, CW, SP, FSP…) rồi cụm chữ (chiller, sprinkler, drain…).
        /// Không nhận ra → null (lệnh xếp "Ống khác" + Cần kiểm, không đoán).
        /// </summary>
        public static LoaiGiaDo? NhanDien(string phanLoai, params string[] cacTen)
        {
            var pl = (phanLoai ?? "").Trim();
            if (Array.IndexOf(PhanLoaiYeu, pl) < 0)
            {
                var theoPl = TheoPhanLoai(pl);
                if (theoPl != LoaiGiaDo.OngNuocKhac) return theoPl;
            }
            var ten = (cacTen ?? new string[0]).Where(t => !string.IsNullOrWhiteSpace(t)).Select(BoDauHoa).ToList();
            foreach (var t in ten)
                foreach (var tok in t.Split(new[] { ' ', '-', '_', '.', '/', '(', ')', ',', ':' }, StringSplitOptions.RemoveEmptyEntries).Select(x => new string(x.TakeWhile(char.IsLetter).ToArray())))
                {
                    if (tok.Length == 0) continue;
                    if (Array.IndexOf(TokChiller, tok) >= 0) return LoaiGiaDo.OngChiller;
                    if (Array.IndexOf(TokPCCC, tok) >= 0) return LoaiGiaDo.OngPCCC;
                    if (Array.IndexOf(TokThoat, tok) >= 0) return LoaiGiaDo.OngThoatNuoc;
                    if (Array.IndexOf(TokCap, tok) >= 0) return LoaiGiaDo.OngCapNuoc;
                }
            foreach (var t in ten)
            {
                if (ChuChiller.Any(t.Contains)) return LoaiGiaDo.OngChiller;
                if (ChuPCCC.Any(t.Contains)) return LoaiGiaDo.OngPCCC;
                if (ChuThoat.Any(t.Contains)) return LoaiGiaDo.OngThoatNuoc;
                if (ChuCap.Any(t.Contains)) return LoaiGiaDo.OngCapNuoc;
            }
            return null;
        }

        static string BoDauHoa(string s)
        {
            var d = s.Normalize(System.Text.NormalizationForm.FormD);
            var sb = new System.Text.StringBuilder();
            foreach (var c in d)
                if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark) sb.Append(c);
            return sb.ToString().Replace('đ', 'd').Replace('Đ', 'D').ToUpperInvariant();
        }

        /// <summary>Tên hiện cho anh (bảng, báo cáo).</summary>
        public static string Ten(LoaiGiaDo l)
        {
            switch (l)
            {
                case LoaiGiaDo.OngGioChuNhat: return "Ống chữ nhật";
                case LoaiGiaDo.OngGioTron: return "Ống tròn";
                case LoaiGiaDo.OngGio2Lop: return "2 lớp";
                case LoaiGiaDo.OngChiller: return "Nước lạnh / GN";   // thuật ngữ anh duyệt 10/11: không ghi "Chiller"
                case LoaiGiaDo.OngCapNuoc: return "Cấp nước";
                case LoaiGiaDo.OngThoatNuoc: return "Thoát nước";
                case LoaiGiaDo.OngPCCC: return "PCCC";
                case LoaiGiaDo.OngNuocKhac: return "Ống khác";
                case LoaiGiaDo.OngNuocChung: return "Nhiều ống";
                case LoaiGiaDo.MangCap: return "Máng cáp";
                case LoaiGiaDo.KhungDung: return "Khung trên sàn";   // anh 23/11: "Ống đứng" sai với máng cáp — đây là khung V trên mặt sàn
                case LoaiGiaDo.EkeTuong: return "Ê ke tường";
                default: return l.ToString();
            }
        }
    }

    /// <summary>
    /// Bảng giá MẶC ĐỊNH cho vùng ống nước / máng cáp (mỗi vùng một bảng, lưu riêng khoá — bảng ống gió của anh không đổi). Số khởi đầu CÓ NGUỒN
    /// (tai_lieu\gia_do_cac_he\tieu_chuan.md, v1 DefaultsOf); anh sửa trong hộp thoại (anh 09/11: quy định do anh nhập).
    /// </summary>
    public static class BangGiaDoHe
    {
        static DongGiaDo D(LoaiGiaDo l, double tu, double den, string gia, double khoang, double ty, string vatLieu = null)
            => new DongGiaDo { Loai = l, TuMm = tu, DenMm = den, Gia = gia, KhoangMaxMm = khoang, DkTyMm = ty, VatLieu = vatLieu };

        const double VoHan = 99999;

        /// <summary>Mẫu vật liệu các dòng mặc định ống nhựa (so với tên kiểu ống + vật liệu — <see cref="VatLieuGiaDo"/>).</summary>
        public const string MauPPR = "PPR", MauPVC = "PVC", MauHDPE = "HDPE";

        /// <summary>
        /// Bảng mặc định vùng ỐNG NƯỚC theo tieu_chuan.md mục 7 (số làm tròn XUỐNG 100 mm, luôn ≤ chuẩn; nguồn từng dòng ở đó). Cỡ = DN
        /// (RBS_PIPE_DIAMETER_PARAM; ống nhựa dự án ghi DN = đường kính ngoài d). Dòng có mẫu VẬT LIỆU được ưu tiên (cấp nước PPR / PVC, thoát nước
        /// HDPE); dòng rỗng = vật liệu còn lại. Dòng cuối mỗi (nhóm, vật liệu) tới ∞ — ống nhựa cỡ lớn không rơi về khoảng ống thép. Dòng liền nhau cùng
        /// số đã gộp. Cách phụ kiện 300 (UFGS / USask / MSU: giá ≤ 300 mm từ mối nối chỗ đổi hướng).
        /// TY theo luật anh 22/11 19:30 (<see cref="TyGiaDo"/>: chỉ M6–M16): ống nhựa (PPR / PVC / HDPE, thoát nước uPVC) ≤ Ø63 M8, lớn hơn M10 (HDPE
        /// d315 M12); ống thép ≤ DN50 M10 · DN65–DN100 M12 · ≥ DN125 M16 (MSS ghi M20 / M24 cho thép lớn → lấy M16); PCCC theo NFPA 13 (tối đa M16).
        /// </summary>
        public static BangGiaDo MacDinhOngNuoc()
        {
            string treo = BangGiaDo.HoTreoOngNuoc + " : Chuan", v = BangGiaDo.HoTrapezeOngNuoc + " : ";
            var dong = new List<DongGiaDo>();
            // 7.1 nước lạnh / giải nhiệt — ống thép
            dong.AddRange(Thep(LoaiGiaDo.OngChiller, treo));
            // 7.3 cấp nước — anh 23/11 "vật liệu bỏ" (hệ tách bằng chip, ống chọn bằng Cả view / Tự chọn): MỘT bộ dòng theo DN, lấy PP-R nước LẠNH
            // (Firat 20 °C — ống cấp nước thường gặp, khoảng ngắn nhất nên an toàn cho uPVC / thép cùng hệ; anh sửa cột Khoảng nếu dự án khác).
            // Ty: ≤ Ø63 M8, lớn hơn M10
            dong.AddRange(new[]
            {
                D(LoaiGiaDo.OngCapNuoc, 0, 20, treo, 600, 8),
                D(LoaiGiaDo.OngCapNuoc, 20, 25, treo, 750, 8),
                D(LoaiGiaDo.OngCapNuoc, 25, 32, treo, 900, 8),
                D(LoaiGiaDo.OngCapNuoc, 32, 40, treo, 1000, 8),
                D(LoaiGiaDo.OngCapNuoc, 40, 50, treo, 1200, 8),
                D(LoaiGiaDo.OngCapNuoc, 50, 63, treo, 1400, 8),
                D(LoaiGiaDo.OngCapNuoc, 63, 75, treo, 1500, 10),
                D(LoaiGiaDo.OngCapNuoc, 75, 90, treo, 1600, 10),
                D(LoaiGiaDo.OngCapNuoc, 90, VoHan, treo, 1800, 10),
            });
            // 7.3 thoát nước: uPVC (BS EN 12056 qua FloPlast; giữa các mốc nội suy) — một bộ dòng (bỏ dòng HDPE theo vật liệu, anh 23/11). Ty: ≤ Ø63
            // M8, lớn hơn M10
            dong.AddRange(new[]
            {
                D(LoaiGiaDo.OngThoatNuoc, 0, 42, treo, 500, 8),
                D(LoaiGiaDo.OngThoatNuoc, 42, 63, treo, 600, 8),
                D(LoaiGiaDo.OngThoatNuoc, 63, 76, treo, 700, 10),
                D(LoaiGiaDo.OngThoatNuoc, 76, 90, treo, 800, 10),
                D(LoaiGiaDo.OngThoatNuoc, 90, 114, treo, 1000, 10),
                D(LoaiGiaDo.OngThoatNuoc, 114, VoHan, treo, 1200, 10),
            });
            // 7.2 PCCC — ống thép (NFPA 13 bảng 17.4.2.1(b) + ty 17.2.1.1: ≤ DN100 3/8″, DN125–200 1/2″, DN250–300 5/8″ = M16 — vừa đúng cỡ lớn nhất
            // anh dùng; DN32–50 chặn 4 m theo SP 5.13130)
            dong.AddRange(new[]
            {
                D(LoaiGiaDo.OngPCCC, 0, 32, treo, 3700, 10),
                D(LoaiGiaDo.OngPCCC, 32, 50, treo, 4000, 10),
                D(LoaiGiaDo.OngPCCC, 50, 100, treo, 4600, 10),
                D(LoaiGiaDo.OngPCCC, 100, 200, treo, 4600, 12),
                D(LoaiGiaDo.OngPCCC, 200, VoHan, treo, 4600, 16),
            });
            // hệ khác — như ống thép 7.1
            dong.AddRange(Thep(LoaiGiaDo.OngNuocKhac, treo));
            // 7.4 nhiều ống chung giá V: cỡ = DN LỚN NHẤT trong nhóm (tính tay thanh V 6.3: V40x4 thiếu cho 2 × DN150 thép); khoảng 4800 / ty M10 không
            // chặn — khoảng thật = min (dòng từng ống), ty = max (dòng từng ống) (LuatGiaDoHe.DongChung)
            dong.AddRange(new[]
            {
                D(LoaiGiaDo.OngNuocChung, 0, 80, v + "V40x4", 4800, 10),
                D(LoaiGiaDo.OngNuocChung, 80, 150, v + "V50x5", 4800, 10),
                D(LoaiGiaDo.OngNuocChung, 150, VoHan, v + "V63x6", 4800, 10),
            });
            // ống đứng: khung V trên sàn (cỡ = bề rộng ô khung = Ø ngoài + 60) — như bản ống gió (khoảng: không dùng — khoảng đứng ở dòng Ê ke)
            dong.Add(D(LoaiGiaDo.KhungDung, 0, 600, BangGiaDo.HoKhungDungOngNuoc + " : V40x4", 3000, 10));
            dong.Add(D(LoaiGiaDo.KhungDung, 600, VoHan, BangGiaDo.HoKhungDungOngNuoc + " : V50x5", 3000, 10));
            // ê ke tường ống đứng (anh 22/11 21h): cỡ = DN, KHOẢNG ĐỨNG tối đa theo tieu_chuan.md (làm tròn xuống 100, ≤ mọi chuẩn có nguồn):
            // thép / PCCC / khác — UFGS 15569A "mỗi sàn, ≤ 4,5 m" (A) + SP 5.13130 ≤ 4 m tới DN50 (B) → 4000 / 4500; PP-R Firat 20 °C "đứng = ngang" (B);
            // uPVC FloPlast BS EN 12056 đứng 1,2 m Ø32–50, 2,0 m Ø110 + ống đứng ≤ 2 m (A); HDPE Geberit PE đứng (A). Thép: theo DN như giá chung.
            // Bu lông nở M10 (v1 đếm 2 × M10 mỗi bản mã).
            string e = BangGiaDo.HoEkeTuongOngNuoc + " : ";
            // anh 23/11 bỏ vật liệu: một bộ dòng ê ke theo DN; lệnh lấy khoảng ê ke ≤ khoảng giá NGANG cùng hệ + cỡ (ống nhựa đứng tự dày hơn)
            dong.AddRange(new[]
            {
                D(LoaiGiaDo.EkeTuong, 0, 80, e + "V40x4", 4000, 10),
                D(LoaiGiaDo.EkeTuong, 80, 150, e + "V50x5", 4500, 10),
                D(LoaiGiaDo.EkeTuong, 150, VoHan, e + "V63x6", 4500, 10),
            });
            // TyLamTronMm 50: thử dự án thử tầng 7 (22/11 20:07) 1427 ống / 661 giá — 194 bộ số đo, dựng lại khi xoay 11,3 s, cả tầng 17,4 s > 15 s.
            // Ty làm tròn XUỐNG 50 mm vẫn chạm sàn (tắc kê thò 50 mm vào sàn); anh sửa được trong bảng (1–50).
            return new BangGiaDo { Doi = BangGiaDo.DoiHienTai, CachPhuKienMm = 300, NeMoiMm = 150, DocToiDaPhanTram = 5, NhomLechDayMm = 50, TyLamTronMm = 50, Dong = dong };
        }

        /// <summary>
        /// 7.1 ống THÉP nước (MSS SP-58 / ASME B31.1; khoảng chặn theo đặc tả USask cho ống nối rãnh — nhỏ hơn MSS ở DN ≥ 80): khoá DN. Ty theo luật anh
        /// 22/11 19:30: ≤ DN50 M10 · DN65–DN100 M12 · ≥ DN125 M16 (B31.1 tối thiểu M10 / M12; MSS ghi M16–M24 cho DN100+ → tối đa M16, cỡ lớn nhất anh
        /// dùng). Dòng liền nhau cùng khoảng + ty đã gộp.
        /// </summary>
        static IEnumerable<DongGiaDo> Thep(LoaiGiaDo l, string gia) => new[]
        {
            D(l, 0, 32, gia, 2100, 10),
            D(l, 32, 40, gia, 2400, 10),
            D(l, 40, 50, gia, 3000, 10),
            D(l, 50, 65, gia, 3300, 12),
            D(l, 65, 100, gia, 3600, 12),
            D(l, 100, 200, gia, 4200, 16),
            D(l, 200, VoHan, gia, 4800, 16),
        };

        public static BangGiaDo MacDinhMangCap()
        {
            string v = BangGiaDo.HoTrapezeMangCap + " : ";
            return new BangGiaDo
            {
                Doi = BangGiaDo.DoiHienTai,
                CachPhuKienMm = 500, NeMoiMm = 150, DocToiDaPhanTram = 2, NhomLechDayMm = 20,
                Dong = new List<DongGiaDo>
                {
                    D(LoaiGiaDo.MangCap, 0, 400, v + "V40x4", 1500, 10),
                    D(LoaiGiaDo.MangCap, 400, 800, v + "V50x5", 1500, 10),
                    D(LoaiGiaDo.MangCap, 800, VoHan, v + "V63x6", 1500, 12),
                    D(LoaiGiaDo.KhungDung, 0, 1000, BangGiaDo.HoKhungDungMangCap + " : V40x4", 3000, 10),
                    D(LoaiGiaDo.KhungDung, 1000, VoHan, BangGiaDo.HoKhungDungMangCap + " : V50x5", 3000, 10),
                    // ê ke tường máng đứng: khoảng đứng 1500 = khoảng giá ngang anh dùng (tieu_chuan.md không có số máng đứng; ≤ ống luồn đứng BS 2,0–2,5 m)
                    D(LoaiGiaDo.EkeTuong, 0, 1000, BangGiaDo.HoEkeTuongMangCap + " : V40x4", 1500, 10),
                    D(LoaiGiaDo.EkeTuong, 1000, VoHan, BangGiaDo.HoEkeTuongMangCap + " : V50x5", 1500, 10),
                },
            };
        }
    }

    /// <summary>
    /// CAO ĐỘ Ê KE TƯỜNG trên MỘT ống đứng (anh 22/11 21h "làm ê ke tiếp"; v1 CmdRiser kiểu "Tự chọn", RIS:487-495, thử v1 sàn 0 / 5000 / 9500 →
    /// ê ke 2500 + 7250). Mốc đỡ = 2 đầu ống (ống nối tiếp đỡ) + khung sàn (đã có / sẽ đặt) + giá đã có trên trục; mỗi khoảng giữa 2 mốc liền nhau
    /// dài hơn khoảng tối đa K → chia ĐỀU n = ⌈L / K⌉ − 1 ê ke. Tính trên CẢ ống đứng (không theo phần anh chọn) → chạy lại / chọn một phần không lệch
    /// vị trí; giá đã có là mốc → chạy lại không thêm. Ống KHÔNG có mốc nào ngoài 2 đầu (không qua sàn) dài hơn <c>nganMm</c>: ít nhất 1 ê ke (chỉ có
    /// ê ke đỡ ống — v1 kiểu "Ê ke" n ≥ 1).
    /// </summary>
    public static class LuatEkeTuong
    {
        /// <summary>
        /// Bộ CỘT + THANH XIÊN của ê ke V2 (mẫu anh 22/11 22:30: mỗi bên là tam giác — cột thép áp tường 2 bu lông, tay, thanh xiên từ cột lên tay):
        /// tầm với của thanh xiên R (mm, tính từ mặt cột). 0 = tay ngắn — chỉ cột 150, không xiên.
        /// </summary>
        public static readonly IReadOnlyList<double> CacTamXien = new double[] { 0, 200, 350, 500, 700 };

        /// <summary>Thanh xiên với tới (từ mặt tường) = R + 45 (bề cột 50 − dày 5) — phải cách đầu tay ≥ 10.</summary>
        public const double XienQuaCotMm = 45, XienCachDauTayMm = 10;

        /// <summary>
        /// Thanh xiên ĐẶT GIỮA TAY (anh 23/11 12:50 vẽ lại ê ke: "V xiên đặt giữa, chiều dài ê ke tính ngắn lại để tiết kiệm"): chọn bộ R gần NỬA
        /// tay nhất (bằng nhau lấy bộ lớn) — bản 22/11 lấy bộ LỚN NHẤT vừa tay nên xiên chạm gần đầu tay, cột thòng dài. Không bộ nào vừa → 0.
        /// </summary>
        public static double TamXien(double tayMm) => TamXien(tayMm, double.PositiveInfinity);

        /// <summary>Như <see cref="TamXien(double)"/> nhưng không quá <paramref name="toiDaMm"/> (lệnh hạ bộ khi tường không đủ cao / cột chạm sàn, ê ke dưới).</summary>
        public static double TamXien(double tayMm, double toiDaMm)
        {
            double giua = tayMm / 2;
            return CacTamXien.Where(r => r > 0 && r + XienQuaCotMm <= tayMm - XienCachDauTayMm && r <= toiDaMm + 1e-6)
                .OrderBy(r => Math.Abs(r - giua)).ThenByDescending(r => r).DefaultIfEmpty(0).First();
        }

        /// <summary>
        /// Độ dốc thanh xiên = phần cột thòng / tầm với (anh 23/11 12:50 vẽ đường xiên thoải ~1 : 2 thay 45° — "dài quá, tính ngắn lại"): cột thòng
        /// R / 2 thay vì R → cột + thanh xiên ngắn đi (R 500: cột 570 → 320, xiên 707 → 559). Góc xiên ~27°.
        /// </summary>
        public const double TiLeDocXien = 0.5;

        /// <summary>Điểm tim thanh xiên gặp cột, dưới mặt tay (mm) với bộ <paramref name="r"/>: R × <see cref="TiLeDocXien"/>, tròn 5 mm; 0 = không xiên.</summary>
        public static double DoXienMm(double r) => r <= 0 ? 0 : Math.Round(r * TiLeDocXien / 5) * 5;

        /// <summary>
        /// Cột ê ke V2 (anh 22/11 23:00): không xiên cao 150; có xiên dài quá điểm tim xiên (<see cref="DoXienMm"/> dưới mặt tay) 70; bu lông trên cách
        /// mặt tay 40, dưới THẤP HƠN chỗ xiên gặp cột 35 (như mẫu anh). Đỉnh cột ngay dưới cánh ngang tay (dày t). Một nguồn cho family (bộ thử dựng)
        /// và lệnh (dò tường / sàn).
        /// </summary>
        public const double CotKhongXienMm = 150, CotQuaXienMm = 70, BuLongTrenMm = 40, BuLongDuoiXienMm = 35;

        /// <summary>Cao cột (mặt tay → chân cột, chưa gồm dày thép) với bộ xiên <paramref name="r"/>.</summary>
        public static double CaoCotMm(double r) => r <= 0 ? CotKhongXienMm : DoXienMm(r) + CotQuaXienMm;

        /// <summary>Chân cột cách mặt tay (mm) với bộ xiên <paramref name="r"/>, thép dày <paramref name="dayMm"/>.</summary>
        public static double ChanCotMm(double r, double dayMm) => CaoCotMm(r) + dayMm;

        /// <summary>Bu lông dưới cách mặt tay (mm) với bộ xiên <paramref name="r"/>.</summary>
        public static double BuLongDuoiMm(double r) => r <= 0 ? CotKhongXienMm - BuLongTrenMm : DoXienMm(r) + BuLongDuoiXienMm;

        /// <summary>
        /// Ê ke trên ống đứng [<paramref name="dau"/>, <paramref name="cuoi"/>] (mm, cùng hệ cao độ): (cao độ, mốc dưới, mốc trên của khoảng chứa nó).
        /// <paramref name="moc"/> = mốc đỡ trong ống (ngoài khoảng bỏ qua). K ≤ 0 → không ê ke.
        /// </summary>
        public static List<Tuple<double, double, double>> CaoDo(double dau, double cuoi, IEnumerable<double> moc, double khoangMm, double nganMm)
        {
            var kq = new List<Tuple<double, double, double>>();
            if (khoangMm <= 0 || cuoi - dau <= 1e-6) return kq;
            var trong = (moc ?? Enumerable.Empty<double>()).Where(z => z > dau + 1e-6 && z < cuoi - 1e-6).OrderBy(z => z).ToList();
            var diem = new List<double> { dau };
            diem.AddRange(trong);
            diem.Add(cuoi);
            for (int i = 0; i + 1 < diem.Count; i++)
            {
                double a = diem[i], b = diem[i + 1], L = b - a;
                int n = (int)Math.Ceiling(L / khoangMm - 1e-9) - 1;
                if (trong.Count == 0 && L > nganMm + 1e-6) n = Math.Max(1, n);   // ống không qua sàn: ê ke là giá duy nhất
                for (int k = 1; k <= n; k++) kq.Add(Tuple.Create(a + L * k / (n + 1), a, b));
            }
            return kq;
        }
    }

    /// <summary>
    /// GOM NHIỀU ỐNG / MÁNG SONG SONG lên giá chung (v1 GroupFamily / GroupGap): chia trục chung thành các ĐOẠN, mỗi đoạn biết ống nào có mặt;
    /// trong một đoạn, các ống xếp theo phương ngang, ống kề nhau cùng khoá nhóm (cùng nhóm hệ — anh bác dùng chung giá cho nhiều hệ), đáy lệch
    /// ≤ <c>lechDay</c>, khe mặt ngoài ≤ <c>kheMax</c> thì nối chuỗi; ống chen giữa không thoả là đứt chuỗi (thanh giá sẽ cắt qua nó).
    /// Chuỗi ≥ 2 ống = một nhóm chung giá trên đoạn đó; đoạn liền nhau cùng nhóm thì gộp; đoạn ngắn hơn <c>doanMin</c> bỏ (mỗi ống giá riêng).
    /// </summary>
    public static class NhomOng
    {
        public static List<DoanNhom> ChiaDoan(IList<ThanhVienNhom> ds, double kheMaxMm, double lechDayMm, double doanMinMm)
        {
            var kq = new List<DoanNhom>();
            if (ds == null || ds.Count < 2) return kq;
            var moc = ds.SelectMany(t => new[] { Math.Min(t.Tu, t.Den), Math.Max(t.Tu, t.Den) }).Distinct().OrderBy(x => x).ToList();
            for (int i = 0; i + 1 < moc.Count; i++)
            {
                double a = moc[i], b = moc[i + 1];
                if (b - a < 1e-6) continue;
                double giua = (a + b) / 2;
                var co = ds.Where(t => Math.Min(t.Tu, t.Den) <= giua && Math.Max(t.Tu, t.Den) >= giua).OrderBy(t => t.U).ToList();
                // các chuỗi trong đoạn sơ cấp này
                var chuoi = new List<List<ThanhVienNhom>>();
                List<ThanhVienNhom> hienTai = null;
                for (int j = 0; j < co.Count; j++)
                {
                    var t = co[j];
                    if (hienTai != null)
                    {
                        var truoc = hienTai[hienTai.Count - 1];
                        double khe = (t.U - t.R) - (truoc.U + truoc.R);
                        // khe âm quá 5 mm = 2 ống chồng lên nhau trên mặt bằng (chồng tầng / vẽ va nhau) — không phải nằm cạnh nhau
                        if (t.Khoa == truoc.Khoa && Math.Abs(t.Day - hienTai[0].Day) <= lechDayMm + 1e-6 && Math.Abs(t.Day - truoc.Day) <= lechDayMm + 1e-6
                            && khe <= kheMaxMm + 1e-6 && khe >= -5)
                        {
                            hienTai.Add(t);
                            continue;
                        }
                        if (hienTai.Count >= 2) chuoi.Add(hienTai);
                    }
                    hienTai = new List<ThanhVienNhom> { t };
                }
                if (hienTai != null && hienTai.Count >= 2) chuoi.Add(hienTai);

                // gộp với đoạn trước nếu cùng tập thành viên (đoạn trước đang mở, liền mép)
                foreach (var c in chuoi)
                {
                    var ma = c.Select(t => t.Ma).OrderBy(x => x).ToList();
                    var cu = kq.LastOrDefault(d => Math.Abs(d.Den - a) < 1e-6 && d.Ma.SequenceEqual(ma));
                    if (cu != null) cu.Den = b;
                    else kq.Add(new DoanNhom { Tu = a, Den = b, Ma = ma });
                }
            }
            return kq.Where(d => d.Den - d.Tu >= doanMinMm - 1e-6).ToList();
        }

        /// <summary>Thanh chung cho cả nhóm: phủ mép ngoài trái nhất → phải nhất, cộng 2 × tim ty cách mép + 2 × ty cách đầu thanh. Trả tâm + dài.</summary>
        public static ThanhHaiLop Thanh(IEnumerable<ThanhVienNhom> nhom, double timTyCachMepMm, double tyCachDauMm)
        {
            var ds = nhom.ToList();
            if (ds.Count == 0) throw new ArgumentException("Nhóm rỗng", nameof(nhom));
            double trai = ds.Min(t => t.U - t.R), phai = ds.Max(t => t.U + t.R);
            return new ThanhHaiLop((trai + phai) / 2, (phai - trai) + 2 * timTyCachMepMm + 2 * tyCachDauMm);
        }

        /// <summary>
        /// Phần trục của thành viên <paramref name="ma"/> KHÔNG nằm trong đoạn nhóm nào (± <paramref name="cachMm"/> để giá riêng không sát giá chung):
        /// trên các phần này ống đặt giá riêng như một tuyến.
        /// </summary>
        public static List<VungCam> PhanRieng(ThanhVienNhom t, IEnumerable<DoanNhom> doan, double cachMm)
            => PhanNgoai(t.Tu, t.Den, doan.Where(d => d.Ma.Contains(t.Ma)).Select(d => new VungCam(d.Tu, d.Den)), cachMm);

        /// <summary>
        /// Phần của [<paramref name="tu"/>, <paramref name="den"/>] NGOÀI các khoảng <paramref name="bo"/> nới ± <paramref name="cachMm"/> (các khoảng
        /// có thể chồng / lộn thứ tự) — lệnh dùng trong khung riêng của từng tuyến (đoạn giá chung đổi về toạ độ tuyến).
        /// </summary>
        public static List<VungCam> PhanNgoai(double tu, double den, IEnumerable<VungCam> bo, double cachMm)
        {
            double a = Math.Min(tu, den), b = Math.Max(tu, den);
            var ds = (bo ?? Enumerable.Empty<VungCam>()).Select(v => new VungCam(v.TuMm - cachMm, v.DenMm + cachMm)).OrderBy(v => v.TuMm).ToList();
            var kq = new List<VungCam>();
            double p = a;
            foreach (var v in ds)
            {
                if (v.TuMm > p + 1e-6) kq.Add(new VungCam(p, Math.Min(v.TuMm, b)));
                p = Math.Max(p, v.DenMm);
                if (p >= b) break;
            }
            if (b > p + 1e-6) kq.Add(new VungCam(p, b));
            return kq.Where(v => v.DenMm - v.TuMm > 1e-6).ToList();
        }
    }

    /// <summary>Kết cục phân loại một đoạn ống nước / máng cáp theo độ dốc (THIET_KE 3.1).</summary>
    public enum KieuDoc
    {
        /// <summary>Ngang hoặc dốc trong giới hạn bảng (thoát nước 1–2,5 %) → đặt giá treo theo dốc thật, KHÔNG Cần kiểm vì dốc.</summary>
        Ngang,
        /// <summary>Đứng / xiên NGẮN (ống xuống đầu phun, đoạn lượn) → ống bên đỡ (Xong) — không làm dòng "bước sau" hàng nghìn ống PCCC.</summary>
        NganDungXien,
        /// <summary>Đứng / xiên dài → bước sau (Không làm được).</summary>
        DungXien,
    }

    /// <summary>Phụ kiện gặp khi đi tuyến thẳng ống nước / máng (THIET_KE 3.2).</summary>
    public enum KieuQua
    {
        /// <summary>Dừng tuyến: van, co, côn, nắp, thiết bị, phụ kiện lạ — giá tự rơi 2 bên theo "cách phụ kiện".</summary>
        Dung,
        /// <summary>Mối nối thẳng (union / coupling / mặt bích / tấm nối máng): đi xuyên, tâm mối ± né là vùng cấm.</summary>
        DiXuyen,
        /// <summary>Tê / chữ thập: đi THẲNG qua phía chính khi đoạn sau cùng cỡ (nhánh sprinkler tê mỗi ~3 m), thân ± né là vùng cấm.</summary>
        TeThang,
    }

    /// <summary>
    /// LUẬT giá đỡ ống nước / máng cáp (đợt "các hệ", THIET_KE mục 3) — thuần, không Revit: phân loại dốc, phụ kiện trên tuyến, dòng giá chung,
    /// khoá nhóm, vùng cấm tap / thân phụ kiện, ngưỡng đệm.
    /// </summary>
    public static class LuatGiaDoHe
    {
        public static void BaoThieuSan<T>(KetQua.BaoCao bc, string ten, IEnumerable<T> viec,
            HashSet<T> daNeu, Func<T, int> soLevel, Func<T, IEnumerable<long>> ids)
        {
            // Một trục có thể đã đặt khung ở tầng này nhưng thiếu sàn ở tầng khác.
            var thieu = viec.Where(v => soLevel(v) > 0).ToList();
            if (thieu.Count == 0) return;
            bc.CanKiem(thieu.Count + " " + ten + " đứng (" + thieu.Sum(soLevel) + " level)",
                "Level không có sàn quanh " + ten + " (thông tầng / level tham chiếu) — không đặt khung ở level đó, anh xem",
                thieu.SelectMany(ids));
            daNeu.UnionWith(thieu);
        }

        /// <summary>Đứng / xiên dài tới mức này (mm) vẫn là "ống bên đỡ" (ống xuống đầu phun, đoạn lượn).</summary>
        public const double NganDungXienToiDaMm = 1000;

        /// <summary>|sin dốc| tới mức này (0,2 %) là PHẲNG — được gom giá chung (ống dốc không gom: cao độ đổi dọc tuyến).</summary>
        public const double PhangToiDa = 0.002;

        /// <summary>Ống cao hơn mặt thanh giá chung quá mức này (mm) → Cần kiểm "cần đệm".</summary>
        public const double DemToiThieuMm = 5;

        /// <summary>
        /// Phân loại theo dốc: <paramref name="sinDoc"/> = thành phần Z của hướng trục (|sin| ≈ tan với dốc nhỏ), dốc hơn
        /// <paramref name="docToiDaPhanTram"/> % là đứng / xiên; ngắn ≤ <see cref="NganDungXienToiDaMm"/> thì ống bên đỡ.
        /// </summary>
        public static KieuDoc XetDoc(double sinDoc, double daiMm, double docToiDaPhanTram)
        {
            if (Math.Abs(sinDoc) <= Math.Max(0, docToiDaPhanTram) / 100 + 1e-9) return KieuDoc.Ngang;
            return daiMm <= NganDungXienToiDaMm + 1e-6 ? KieuDoc.NganDungXien : KieuDoc.DungXien;
        }

        public static bool Phang(double sinDoc) => Math.Abs(sinDoc) <= PhangToiDa + 1e-12;

        /// <summary>
        /// Phụ kiện trên đường đi: <paramref name="partType"/> = tên PartType Revit (FAMILY_CONTENT_PART_TYPE). Chỉ phụ kiện ống / máng đi qua được
        /// (<paramref name="laPhuKien"/>); van / phụ kiện ống (Pipe Accessories) luôn DỪNG — tách tuyến, giá rơi 2 bên van.
        /// </summary>
        public static KieuQua KieuQuaPhuKien(string partType, bool laPhuKien, bool laVan)
        {
            if (laVan || !laPhuKien) return KieuQua.Dung;
            switch ((partType ?? "").Trim())
            {
                case "Union":
                case "PipeFlange":
                case "PipeMechanicalCoupling":
                case "ChannelCableTrayUnion":
                case "LadderCableTrayUnion":
                    return KieuQua.DiXuyen;
                case "Tee":
                case "Cross":
                case "Wye":
                case "LateralTee":
                case "LateralCross":
                case "ChannelCableTrayTee":
                case "ChannelCableTrayCross":
                case "LadderCableTrayTee":
                case "LadderCableTrayCross":
                    return KieuQua.TeThang;
                default:
                    return KieuQua.Dung;
            }
        }

        /// <summary>
        /// Dòng giá CHUNG cho nhóm (THIET_KE 3.4): dòng của <paramref name="loaiNhom"/> theo CỠ NHÓM <paramref name="coNhomMm"/> (type thanh + ty) —
        /// ống nước: DN LỚN NHẤT trong nhóm (tieu_chuan 7.4: thanh theo ống nặng nhất, không theo bề rộng); máng: bề rộng cả nhóm. Khoảng = min(khoảng
        /// dòng nhóm, khoảng dòng từng thành viên) — ống nhỏ nhất quyết khoảng; ty = max. null = bảng chưa có dòng nhóm cho cỡ này. Trả BẢN SAO.
        /// </summary>
        public static DongGiaDo DongChung(BangGiaDo bang, LoaiGiaDo loaiNhom, double coNhomMm, IEnumerable<DongGiaDo> dongThanhVien)
        {
            var d = bang?.DongCho(loaiNhom, coNhomMm);
            if (d == null) return null;
            double khoang = d.KhoangMaxMm, ty = d.DkTyMm;
            foreach (var x in dongThanhVien ?? Enumerable.Empty<DongGiaDo>())
            {
                if (x == null) continue;
                if (x.KhoangMaxMm > 0 && (!(khoang > 0) || x.KhoangMaxMm < khoang)) khoang = x.KhoangMaxMm;
                ty = Math.Max(ty, x.DkTyMm);
            }
            return new DongGiaDo { Loai = d.Loai, TuMm = d.TuMm, DenMm = d.DenMm, Gia = d.Gia, KhoangMaxMm = khoang, DkTyMm = ty };
        }

        /// <summary>Khoá gom giá chung của ống nước: CÙNG nhóm hệ (anh bác dùng chung giá cho nhiều hệ).</summary>
        public static string KhoaNhom(LoaiGiaDo nhom) => "ONG|" + nhom;

        /// <summary>Khoá gom giá chung của máng cáp: cùng Service Type (trống = chung một nhóm).</summary>
        public static string KhoaMang(string serviceType) => "MANG|" + (serviceType ?? "").Trim();

        /// <summary>XMEP_He của giá chung: tên hệ các ống (khác nhau, theo thứ tự, bỏ trống) nối " / ".</summary>
        public static string HeChung(IEnumerable<string> cacHe)
            => string.Join(" / ", (cacHe ?? Enumerable.Empty<string>()).Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim()).Distinct());

        /// <summary>Vùng cấm quanh đầu nối nhánh (tap, đầu phun nối thẳng ống): tâm ± (cỡ nhánh / 2 + né). Cỡ không đọc được (≤ 0) → coi 300.</summary>
        public static VungCam VungTap(double tamMm, double coNhanhMm, double neMm)
        {
            double nua = (coNhanhMm > 0 ? coNhanhMm : 300) / 2 + Math.Max(0, neMm);
            return new VungCam(tamMm - nua, tamMm + nua);
        }

        /// <summary>Vùng cấm thân phụ kiện giữa tuyến (tê, chữ thập): [tu, den] ± né.</summary>
        public static VungCam VungThan(double tuMm, double denMm, double neMm)
            => new VungCam(Math.Min(tuMm, denMm) - Math.Max(0, neMm), Math.Max(tuMm, denMm) + Math.Max(0, neMm));

        /// <summary>Giá chung có ống cao hơn mặt thanh (đáy thấp nhất của nhóm) quá <see cref="DemToiThieuMm"/> → cần đệm.</summary>
        public static bool CanDem(double chenhDayMm) => chenhDayMm > DemToiThieuMm + 1e-9;
    }

    /// <summary>Một ống / máng trong khung trục chung (mm): mã của người gọi, khoá nhóm, tâm ngang U, nửa bề rộng ngoài R, đáy ngoài, đoạn dọc trục.</summary>
    public sealed class ThanhVienNhom
    {
        public int Ma { get; set; }
        public string Khoa { get; set; }
        public double U { get; set; }
        public double R { get; set; }
        public double Day { get; set; }
        public double Tu { get; set; }
        public double Den { get; set; }
    }

    /// <summary>Đoạn trục chung [Tu, Den] (mm) có ≥ 2 thành viên chung giá (mã tăng dần).</summary>
    public sealed class DoanNhom
    {
        public double Tu { get; set; }
        public double Den { get; set; }
        public List<int> Ma { get; set; } = new List<int>();
    }
}
