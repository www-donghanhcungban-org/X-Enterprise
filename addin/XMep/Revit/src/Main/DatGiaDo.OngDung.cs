using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using XMEP.Core;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    /// <summary>
    /// ỐNG ĐỨNG (anh 22/11): (1) khung V đặt trên MẶT SÀN THẬT tại mỗi sàn ống / máng đứng xuyên qua (20:20 — như v1 "Đặt sàn" anh dùng 20/11);
    /// (2) Ê KE TƯỜNG (21h "làm ê ke tiếp" — như v1 kiểu "Tự chọn"): mốc đỡ = 2 đầu ống + khung sàn + giá đã có trên trục, khoảng giữa 2 mốc dài
    /// hơn khoảng đứng của dòng Ê ke → chia đều (Core <see cref="LuatEkeTuong"/>), tính trên CẢ ống đứng, giữ phần anh chọn, né phụ kiện; bắt vào
    /// mặt tường / cột THẬT sau ống (<see cref="KhoTuong"/>: cả link, trừ cửa / lỗ, đủ rộng cho 2 bản mã) — chọn mặt cho tay ê ke ngắn nhất.
    /// Family theo nhóm phụ kiện của hệ (tắt hệ là giá tắt theo); khung theo level gần mặt sàn, ê ke theo level dưới nó; chạy lại không đặt trùng.
    /// Cùm chịu tải, chân ống đứng, khung chung nhiều ống: bước sau.
    /// </summary>
    public sealed partial class DatGiaDo
    {
        /// <summary>Khung V: phần thò mỗi bên ngoài ô khung (mm, v1 Le) + bu lông nở ở giữa phần thò = đúng chỗ lệnh dò mặt sàn.</summary>
        const double LeKhungMm = 150, BuLongCachDauMm = 75;

        /// <summary>Gộp đoạn anh chọn thành ống đứng: tâm lệch ≤ 5 mm, khe ≤ 600 mm (van / côn / mối nối giữa 2 đoạn).</summary>
        const double DongTrucMm = 5, KheDungMm = 600;

        /// <summary>Nối tiếp ống đứng QUA một phụ kiện có đầu nối phía bên kia cách ≤ mức này theo phương đứng (van, tiêu âm, côn dài).</summary>
        const double QuaPhuKienMm = 2000;

        /// <summary>Ống phải thò qua mặt sàn mỗi phía ít nhất (mm) mới có khung — ống dừng ở mặt sàn (phễu thu, máy đặt sàn) không khung.</summary>
        const double XuyenSanMm = 50;

        /// <summary>Mặt sàn trong khoảng này (mm) gộp làm MỘT sàn (lớp hoàn thiện trên sàn kết cấu…), khung tì mặt cao nhất.</summary>
        const double GomSanMm = 300;

        /// <summary>Mặt sàn ở 2 đầu thanh lệch quá mức này (mm) → Cần kiểm.</summary>
        const double LechHaiDauMm = 20;

        /// <summary>Vòng dò quanh ô khung (mm): có sàn ở vòng mà 2 đầu khung đều rơi vào lỗ → Cần kiểm "lỗ sàn rộng hơn khung".</summary>
        const double VongDoMm = 1000;

        /// <summary>Ê ke: tìm mặt tường / cột sau ống trong khoảng này tính từ MẶT NGOÀI ống (v1 WallFind 600 "tính từ mép ống").</summary>
        const double TimTuongMm = 600;

        /// <summary>Ê ke: mặt tường phải phủ thêm mỗi bên ngoài ô = nửa bề thép (≤ 32) + nửa bản mã 60 (X_tay = Rong/2 + Rong_thanh/2, bản mã 120).</summary>
        const double EkeBienMm = 95;

        /// <summary>Ê ke né phụ kiện nhưng vẫn cách mốc đỡ (sàn / đầu ống) ít nhất bấy nhiêu (v1 bỏ 300 mỗi đầu khoảng).</summary>
        const double EkeCachMocMm = 300;

        /// <summary>Tay ê ke (mặt tường → thanh trước) dài hơn → Cần kiểm (family không có chống xiên).</summary>
        const double EkeTayDaiMm = 600;

        /// <summary>Một đoạn trục đứng: A dưới, B trên (feet). Ngoài phạm vi = đoạn nối thêm qua phụ kiện, chỉ để biết ống có xuyên sàn không.</summary>
        sealed class TrucDoan
        {
            public MEPCurve E;
            public XYZ A, B;
            public bool TrongPhamVi;
            /// <summary>Cỡ ngoài của đoạn (gồm bảo ôn, mm): Rong = cạnh dài theo <see cref="U"/>; tròn = ống nước / ống gió tròn.</summary>
            public double RongMm, SauMm;
            public XYZ U = XYZ.BasisX;
            public bool Tron;
            public string Co;
        }

        /// <summary>Một ống / máng đứng: các đoạn đồng trục nối nhau; cỡ lớn nhất (đoạn trong phạm vi); hướng thanh khung.</summary>
        sealed class CotDung
        {
            public readonly List<TrucDoan> Doan = new List<TrucDoan>();
            /// <summary>Đoạn trong phạm vi (Id) — dòng kết quả chỉ nêu các đoạn này.</summary>
            public readonly List<long> Ong = new List<long>();
            public double Z0, Z1, ZChon0, ZChon1;
            /// <summary>Tiết diện ngoài (gồm bảo ôn, mm): Rong theo hướng thanh <see cref="U"/> (cạnh dài), Sau vuông góc.</summary>
            public double RongMm, SauMm, RongKhungMm, SauKhungMm;
            public XYZ U = XYZ.BasisX;
            public bool Tron;
            public string Co;
            public MEPCurve DaiDien;
            public TrucDoan DoanLon;
            /// <summary>Cao độ <paramref name="z"/> nằm trên một đoạn ANH CHỌN (± <paramref name="tolFt"/>).</summary>
            public bool TrongChon(double z, double tolFt) => Doan.Any(d => d.TrongPhamVi && z >= d.A.Z - tolFt && z <= d.B.Z + tolFt);

            /// <summary>Tâm trục tại cao độ <paramref name="z"/>: đoạn chứa z (nội suy — ống hơi nghiêng), không có thì đầu đoạn gần nhất.</summary>
            public XYZ TamTai(double z, out TrucDoan doan)
            {
                doan = Doan.FirstOrDefault(d => z >= d.A.Z - 1e-6 && z <= d.B.Z + 1e-6);
                if (doan != null)
                {
                    double t = doan.B.Z - doan.A.Z < 1e-9 ? 0 : (z - doan.A.Z) / (doan.B.Z - doan.A.Z);
                    return new XYZ(doan.A.X + (doan.B.X - doan.A.X) * t, doan.A.Y + (doan.B.Y - doan.A.Y) * t, z);
                }
                TrucDoan gan = null;
                XYZ p = null;
                double kc = double.MaxValue;
                foreach (var d in Doan)
                    foreach (var q in new[] { d.A, d.B })
                        if (Math.Abs(q.Z - z) < kc) { kc = Math.Abs(q.Z - z); p = q; gan = d; }
                doan = gan;
                return new XYZ(p.X, p.Y, z);
            }
        }

        /// <summary>Một sàn ống đứng xuyên qua (trạm khung): mặt sàn đã dò, lý do Cần kiểm nếu có.</summary>
        sealed class TramDung
        {
            public double SanZ;
            public XYZ Tam;
            public TrucDoan Doan;
            public string CanKiem;
            /// <summary>Trạm đặt theo cao độ LEVEL (không dò thấy mặt sàn ở 2 đầu khung — sàn mở lỗ).</summary>
            public bool TheoLevel;
            /// <summary>
            /// Phương thanh khung (anh 23/11 "tự tính chiều dài L ngắn nhất giữa 2 kết cấu"): phương có thanh NGẮN NHẤT mà 4 bu lông tì kết cấu thật;
            /// mặc định cạnh dài <see cref="CotDung.U"/> (bản cũ). <see cref="RongMm"/> = ô theo phương thanh, <see cref="SauMm"/> = ô vuông góc.
            /// </summary>
            public XYZ Huong;
            public double RongMm, SauMm;
            /// <summary>Phần thò mỗi đầu thanh ngoài ô (mm): 150 (bản cũ) … <see cref="LeKhungToiDaMm"/> khi phải vươn qua lỗ rộng tới kết cấu.</summary>
            public double LeMm = LeKhungMm;
            /// <summary>Thanh xoay theo cạnh NGẮN (khác bản cũ đặt theo cạnh dài).</summary>
            public bool Xoay;
            /// <summary>Mỗi thanh ngắn hơn bản cũ (cạnh dài, thò 150 — khi bản cũ cũng tì đủ) bao nhiêu mm; 0 = không so được.</summary>
            public double BotMm;
            /// <summary>Thanh vươn qua lỗ / hộp kỹ thuật rộng tới kết cấu (bản cũ: 2 đầu rơi vào lỗ → chỉ Cần kiểm).</summary>
            public bool VuonLo;
            /// <summary>
            /// Khung đặt ở cao độ KẾT CẤU quanh ống (đọc được sàn) nhưng 2 đầu thanh chưa tì được (lỗ / hộp kỹ thuật rộng hơn tầm vươn) — chắc chắn
            /// chưa đỡ: có tường thì dùng ê ke thay (anh 23/11 "bám theo kết cấu", bản cũ đặt ở cao độ LEVEL = cốt hoàn thiện, lơ lửng trên sàn).
            /// </summary>
            public bool KhongTi;
        }

        /// <summary>
        /// Tâm bu lông nở cách mép kết cấu tối thiểu (mm) khi khung VƯƠN / XOAY (soát 23/11: dừng ở bước đầu tiên bu lông lọt mặt bê tông thì bu lông
        /// chỉ cách mép 0–25, khoan phạm mép). Khung chuẩn (cạnh dài, thò 150) giữ như cũ.
        /// </summary>
        const double MepBuLongMm = 75;

        /// <summary>Phần thò khung dài nhất khi vươn tới kết cấu đỡ (mm) và bước dò (mm) — lỗ rộng hơn nữa thì giữ bản cũ + Cần kiểm lỗ rộng.</summary>
        const double LeKhungToiDaMm = 1000, BuocLeKhungMm = 25;

        /// <summary>Thanh khung dài hơn mức này (mm, lỗ / hộp kỹ thuật rộng) → Cần kiểm cỡ thép (bảng chọn cỡ theo ô, chưa theo nhịp).</summary>
        const double ThanhKhungDaiMm = 1600;

        /// <summary>
        /// Cao độ (ft, toạ độ trong của dự án — ProjectElevation) các level "Building Story" (bỏ level tham chiếu: trần, đỉnh dầm…); level sát nhau
        /// (≤ <see cref="GomSanMm"/>, vd "Level 4" +13.350 và "Level 4 - TH1" +13.400) gộp, giữ level CAO hơn (mặt sàn hoàn thiện).
        /// </summary>
        /// <summary>Level cách mặt sàn đã dò ≤ mức này: sàn đó là sàn của level (sàn hạ cốt / lớp cán) — không thêm khung theo level.</summary>
        const double LevelCachSanMm = 1000;

        /// <summary>
        /// Mặt KẾT CẤU cao nhất quanh ống đứng gần level <paramref name="z"/> (từ z − 1000 tới z + 300 — anh 23/11: level là cốt HOÀN THIỆN, sàn kết cấu
        /// thật thấp hơn): vòng 8 hướng cách tâm nửa khung + 1000 và + 2000 (lỗ / hộp kỹ thuật rộng), ưu tiên mặt kết cấu chịu lực hơn lớp hoàn thiện;
        /// null = không có sàn quanh ống (thông tầng, level tham chiếu).
        /// </summary>
        static double? SanVongTai(KhoKetCau kho, CotDung c, XYZ p, double z)
        {
            double nua = Math.Max(c.RongKhungMm, c.SauKhungMm) / 2;
            double? tot = null;
            foreach (var them in new[] { VongDoMm, 2 * VongDoMm })
            {
                double r = (nua + them) * MM;
                for (int k = 0; k < 8; k++)
                    foreach (var s in kho.CacMatLenKetCau(p.X + r * Math.Cos(k * Math.PI / 4), p.Y + r * Math.Sin(k * Math.PI / 4), z - LevelCachSanMm * MM,
                                                          z + GomSanMm * MM, GomSanMm * MM))
                        if (tot == null || s > tot.Value) tot = s;
                if (tot != null) return tot;
            }
            return null;
        }

        static List<double> MucLevel(Document doc)
        {
            var ds = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                .Where(l => l.get_Parameter(BuiltInParameter.LEVEL_IS_BUILDING_STORY)?.AsInteger() != 0)
                .Select(l => l.ProjectElevation).OrderByDescending(z => z).ToList();
            var kq = new List<double>();
            foreach (var z in ds)
                if (!kq.Any(k => Math.Abs(k - z) <= GomSanMm * MM)) kq.Add(z);
            return kq;
        }

        /// <summary>Một ê ke đã có chỗ: cao độ mặt trên thanh, tâm ống, pháp tuyến mặt tường (tường → ống), ô dọc / vuông góc tường, tâm → mặt tường.</summary>
        sealed class EkeDung
        {
            public double Z;
            public XYZ Tam, N;
            public TrucDoan Doan;
            public double CachTuongMm, RongMm, SauMm;
            /// <summary>Bộ xiên lớn nhất cột còn đặt được (tường tới chân cột + bu lông dưới, chân cột trên sàn / ê ke dưới) — lệnh ghi bộ ≤ số này.</summary>
            public double XienToiDaMm;
            public string CanKiem;
            /// <summary>Ê ke đặt THAY khung sàn (ống đứng sát tường, ít thép hơn khung — anh 23/11); <see cref="BotMm"/> = thép V bớt so với khung.</summary>
            public bool ThayKhung;
            public double BotMm;
            /// <summary>Khe mặt ngoài ống → mặt tường (mm).</summary>
            public double KheMm;
            /// <summary>Ê ke thay khung: mặt sàn của trạm được thay (feet).</summary>
            public double SanThay;
            /// <summary>Ê ke thay khung: trạm khung bị thay (trả lại khi bỏ thay).</summary>
            public TramDung TramThay;
        }

        /// <summary>Ê ke thay khung sàn: mặt tay cách mặt sàn (mm) — chân cột bộ xiên 500 (320 + dày) vẫn trên sàn + 100.</summary>
        const double EkeTrenSanMm = 500;

        /// <summary>Ống đứng "SÁT TƯỜNG" (anh 23/11): khe mặt ống → mặt tường ≤ mức này (mm) mới xét ê ke thay khung theo thép (tay ê ke ngắn).</summary>
        const double SatTuongMm = 300;

        /// <summary>
        /// Thép V của MỘT ê ke V2 (mm, cả 2 bên): mỗi bên tay (mặt tường → mép ngoài thanh trước) + cột + thanh xiên theo bộ lệnh sẽ ghi (xiên giữa tay,
        /// thoải R/2). Thanh trước là ty ren — không tính. Dùng so với thép khung sàn (2 thanh) khi chọn ê ke thay khung.
        /// </summary>
        static double ThepEke(EkeDung ek, double beMm)
        {
            double tay = ek.CachTuongMm + ek.SauMm / 2 + beMm;
            double r = LuatEkeTuong.TamXien(tay, ek.XienToiDaMm), d = LuatEkeTuong.DoXienMm(r);
            return 2 * (tay + LuatEkeTuong.CaoCotMm(r) + (r > 0 ? Math.Sqrt(r * r + d * d) : 0));
        }

        sealed class ViecDung
        {
            public CotDung C;
            public readonly List<TramDung> Tram = new List<TramDung>();
            /// <summary>Mọi mặt sàn dò được dọc CẢ ống đứng (feet) — mốc đỡ của ê ke.</summary>
            public readonly List<double> SanCot = new List<double>();
            public readonly List<GiaDat> Gia = new List<GiaDat>();
            public int DaCo;
            /// <summary>Có sàn quanh ống mà 2 đầu khung đều rơi vào lỗ (ít nhất một sàn).</summary>
            public bool LoRong;
            public string KhongLam;
            public DongGiaDo DongKhung, DongEke;
            /// <summary>Ê ke cần (cao độ feet, đang trùng phụ kiện) trong phần anh chọn.</summary>
            public readonly List<Tuple<double, bool>> EkeCao = new List<Tuple<double, bool>>();
            public readonly List<EkeDung> Eke = new List<EkeDung>();
            public int GiaTrenTruc, EkeNgoaiChon;
            /// <summary>Cao độ (ft) các giá ĐÃ CÓ trên trục ống đứng (mốc đỡ) — chân cột ê ke mới phải ở trên chúng.</summary>
            public readonly List<double> GiaTruc = new List<double>();
            /// <summary>Level ống xuyên (phần chọn) mà đọc được kết cấu nhưng quanh ống không có sàn — không đặt khung, Cần kiểm.</summary>
            public int LevelKhongSan;
            /// <summary>Bảng có dòng loại này nhưng không phủ cỡ ống → dùng dòng mặc định X-MEP của vùng (Cần kiểm).</summary>
            public bool KhungMacDinh, EkeMacDinh;
            /// <summary>Khoá tra dòng Ê ke ghi chữ ("ô 1420 mm" / "DN100") — câu báo dùng dòng mặc định.</summary>
            public string CoEkeChu;
            /// <summary>Chỗ ê ke không đặt được theo lý do (không thấy tường / mặt hẹp, có lỗ / ống sát tường).</summary>
            public readonly Dictionary<string, int> EkeHong = new Dictionary<string, int>();
            /// <summary>Mặt sàn vòng ngoài thấy (sàn có lỗ rộng) — vùng cấm ê ke.</summary>
            public readonly List<double> SanVong = new List<double>();
            public string KhongLamEke;
            /// <summary>Sàn đặt ê ke THAY khung (mặt sàn → mặt tay ê ke, feet): mốc đỡ của khoảng ê ke là mặt tay, không phải mặt sàn.</summary>
            public readonly List<Tuple<double, double>> MocDoi = new List<Tuple<double, double>>();
        }

        /// <summary>
        /// Khung V trên sàn + ê ke tường cho các đoạn ĐỨNG (|hướng Z| &gt; 0,98) anh chọn của vùng <paramref name="vung"/>: gộp ống đứng → dò sàn thật
        /// (2 đầu thanh) → khung mỗi sàn ống xuyên → ê ke giữa các mốc đỡ → đặt (mỗi ống đứng một SubTransaction) → báo cáo gọn.
        /// <paramref name="heCua"/>: tên hệ ghi HT_He; <paramref name="baoOnMm"/>: bề dày bảo ôn (null = hỏi từng đoạn — ống gió đứng ít; ống nước:
        /// bảng quét MỘT lần của luồng các hệ); <paramref name="coEke"/>: khoá tra dòng Ê ke (DN + vật liệu — ống nước), null = bề rộng ô.
        /// </summary>
        void DatOngDung(NguCanh nc, BangGiaDo bang, VungGiaDo vung, IList<MEPCurve> dung, Func<MEPCurve, string> heCua,
            Func<MEPCurve, double> baoOnMm = null, Func<MEPCurve, Tuple<double, string>> coEke = null, Func<MEPCurve, double> khoangNgang = null)
        {
            var doc = nc.Doc;
            var bc = nc.BaoCao;
            bool nuoc = vung == VungGiaDo.OngNuoc;
            string ten = vung == VungGiaDo.MangCap ? "máng" : "ống";
            nc.DoGio.Buoc("ống đứng");

            // 1) gộp đoạn đồng trục → ống đứng; nối thêm đoạn ngoài phạm vi qua phụ kiện (biết ống có xuyên sàn không)
            var cots = GomCot(doc, dung, baoOnMm ?? (e => e is CableTray ? 0 : BaoOnDungMm(doc, e.Id)));
            nc.DoGio.Ghi("ống đứng", cots.Count);
            double kheRong = nuoc ? 60 : 20, kheSau = nuoc ? 40 : 10;
            foreach (var c in cots)
            {
                c.RongKhungMm = Math.Round(c.RongMm + kheRong);
                c.SauKhungMm = Math.Round(c.SauMm + kheSau);
            }

            // 2) sàn quanh các ống đứng (chỉ sàn / mái, cả link) — hộp bao cả ống đứng + vòng dò
            var viec = cots.Select(c => new ViecDung { C = c }).ToList();
            KhoKetCau kho = null, khoTi = null;
            if (cots.Count > 0)
            {
                double rMax = cots.Max(c => Math.Max(c.RongKhungMm, c.SauKhungMm) / 2 + VongDoMm) * MM + 1;
                var mn = new XYZ(
                    cots.Min((CotDung c) => c.Doan.Min((TrucDoan d) => Math.Min(d.A.X, d.B.X))) - rMax,
                    cots.Min((CotDung c) => c.Doan.Min((TrucDoan d) => Math.Min(d.A.Y, d.B.Y))) - rMax,
                    cots.Min(c => c.Z0) - 1);
                var mx = new XYZ(
                    cots.Max((CotDung c) => c.Doan.Max((TrucDoan d) => Math.Max(d.A.X, d.B.X))) + rMax,
                    cots.Max((CotDung c) => c.Doan.Max((TrucDoan d) => Math.Max(d.A.Y, d.B.Y))) + rMax,
                    cots.Max(c => c.Z1) + 1);
                kho = KhoKetCau.Dung(doc, mn, mx, chiSan: true);
                nc.DoGio.Ghi("sàn (ống đứng)", kho.SoPhanTu);
                if (kho.CanhBao.Count > 0) bc.CanKiem("Dò sàn ống đứng", string.Join("; ", kho.CanhBao.Take(5)) + (kho.CanhBao.Count > 5 ? "; …" : ""));
                // kết cấu ĐỠ đầu thanh khung (anh 23/11 "L ngắn nhất giữa 2 kết cấu"): sàn / mái + đỉnh DẦM (lỗ / hộp kỹ thuật viền dầm) — chỉ để dò
                // chỗ tì 2 đầu thanh; cao độ trạm vẫn theo mặt sàn (kho chỉ sàn)
                khoTi = KhoKetCau.Dung(doc, mn, mx);
                nc.DoGio.Ghi("sàn + dầm (tì khung)", khoTi.SoPhanTu);
            }

            // 3) mặt sàn dọc CẢ ống đứng (mốc ê ke) + trạm khung trong phần anh chọn; LEVEL ống xuyên mà không dò thấy mặt sàn (sàn mở lỗ cho ống đi
            // qua — anh 23/11 "tool báo xong nhưng không thấy support … căn theo trục X là level, trục Y là tim ống") → trạm tại cao độ level, tim ống
            var mucLevel = MucLevel(doc);
            var macDinh = MacDinhCua(vung);
            bool coDongKhung = bang.Dong.Any(d => d?.Loai == LoaiGiaDo.KhungDung);
            foreach (var v in viec)
            {
                nc.KiemHuy();
                TimTram(v, kho, mucLevel, khoTi);
                v.DongKhung = bang.DongCho(LoaiGiaDo.KhungDung, v.C.RongKhungMm);
                // bảng CÓ dòng Ống đứng nhưng không phủ cỡ này (anh chạy thật 23/11: bảng dự án chỉ còn 0–1000, ống 1400 không đặt gì) → dòng mặc định
                // X-MEP của vùng + Cần kiểm; bảng KHÔNG có dòng Ống đứng nào = anh bỏ khung (giữ: không đặt)
                if (v.DongKhung == null && coDongKhung)
                {
                    v.DongKhung = macDinh.DongCho(LoaiGiaDo.KhungDung, v.C.RongKhungMm);
                    v.KhungMacDinh = v.DongKhung != null;
                }
            }
            var coTram = viec.Where(v => v.Tram.Count > 0).ToList();
            nc.DoGio.Ghi("sàn ống đứng xuyên", coTram.Sum(v => v.Tram.Count));
            nc.DoGio.Ghi("trạm theo level", viec.Sum(v => v.Tram.Count(t => t.TheoLevel)));

            // khung chạm ống đứng bên cạnh (ống sát nhau — v1 "chung khung", anh để khe 0): Cần kiểm, vẫn đặt
            foreach (var v in coTram)
                foreach (var t in v.Tram.Where(t => t.CanKiem == null))
                    if (ChamBenCanh(v.C, t, cots)) t.CanKiem = "Khung chạm ống đứng bên cạnh — gộp khung / dời";

            // 4) giá đã có (mọi nhóm giá): khung → không đặt trùng; ê ke → giá trên trục là mốc đỡ (chạy lại / chọn một phần không thêm trùng)
            var daCo = cots.Count > 0 ? GiaDaCo(doc) : new List<XYZ>();
            var thieuDiemTi = new HashSet<ViecDung>();
            foreach (var v in coTram)
            {
                var con = new List<TramDung>();
                foreach (var t in v.Tram)
                {
                    // chỉ KHUNG đã có (sàn −50 … +250); ê ke đã đặt THAY khung (mặt tay sàn + 400…750) nhận ở bước 6 đúng chỗ ê ke sẽ đặt — soát 23/11:
                    // nới cửa sổ tới sàn + 800 cho mọi giá thì ê ke giữa tầng cũ làm mất khung khi chạy lại
                    bool co = daCo.Any(q => Math.Abs(q.X - t.Tam.X) <= 100 * MM && Math.Abs(q.Y - t.Tam.Y) <= 100 * MM && q.Z - t.SanZ >= -50 * MM
                                            && q.Z - t.SanZ <= 250 * MM);
                    if (co)
                    {
                        v.DaCo++;
                        if (t.KhongTi) BaoKhungThieuDiemTi(v, t, daCoKhung: true);
                    }
                    else con.Add(t);
                }
                v.Tram.Clear();
                v.Tram.AddRange(con);
            }

            void BaoKhungThieuDiemTi(ViecDung v, TramDung t, bool daCoKhung = false)
            {
                thieuDiemTi.Add(v);
                var id = t.Doan != null && t.Doan.TrongPhamVi ? t.Doan.E.Id : v.C.DaiDien.Id;
                string lyDo = t.TheoLevel ? "Chưa đọc được mặt tì từ mô hình hoặc link kết cấu"
                    : "Chưa đủ điểm tì ở hai đầu khung và chưa có ê ke thay thế phù hợp";
                string cot = DonVi.FtSangMm(t.SanZ).ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));
                bc.CanKiem("Khung tại cốt dự án " + cot + " mm",
                    lyDo + (daCoKhung ? " — kiểm tra khung đã có" : " — bỏ qua vị trí này"), new[] { Compat.Id(id) });
            }

            // 5) ê ke: cao độ trên cả ống đứng, giữ phần anh chọn, né phụ kiện
            bool coLoaiEke = bang.Dong.Any(d => d?.Loai == LoaiGiaDo.EkeTuong);
            foreach (var v in viec) KeHoachEke(v, bang, daCo, coEke, coLoaiEke, khoangNgang, macDinh);
            int soEkeCan = viec.Sum(v => v.EkeCao.Count);
            nc.DoGio.Ghi("ê ke cần", soEkeCan);

            // 6) mặt tường / cột sau ống tại mỗi chỗ ê ke (chỉ đọc tường quanh các chỗ đó) + (anh 23/11 "ống đứng nằm sát tường → bắn ê ke vào
            // tường, kéo dài tay ra — tiết kiệm") mỗi SÀN có khung: ê ke tường ngay trên sàn THAY khung khi ít thép hơn / khung không tì được sàn.
            // Bảng không có dòng khung (anh bỏ khung) hoặc không có dòng ê ke → không thay.
            var xetThay = viec.Where(v => v.DongEke != null && v.DongKhung != null && v.Tram.Count > 0).ToList();
            if (soEkeCan > 0 || xetThay.Count > 0)
            {
                nc.DoGio.Buoc("đọc tường");
                var hop = new List<Outline>();
                void ThemHop(List<Outline> ds, ViecDung v, double z)
                {
                    var p = v.C.TamTai(z, out _);
                    double r = (Math.Sqrt(v.C.RongMm * v.C.RongMm + v.C.SauMm * v.C.SauMm) / 2 + TimTuongMm + 300) * MM;
                    // đọc cả tường / cột tới chân cột ê ke sâu nhất (tường chia đoạn theo chiều cao: đoạn dưới phải có trong kho để dò chân cột)
                    double sau = Math.Max(0.5, (LuatEkeTuong.ChanCotMm(LuatEkeTuong.CacTamXien.Max(), 6) + 20) * MM);
                    ds.Add(new Outline(new XYZ(p.X - r, p.Y - r, p.Z - sau), new XYZ(p.X + r, p.Y + r, p.Z + 0.5)));
                }
                foreach (var v in viec)
                    foreach (var x in v.EkeCao) ThemHop(hop, v, x.Item1);
                // cao độ ê ke thay khung: quanh sàn + 500, NÉ phụ kiện / nhánh trong [sàn + 400, sàn + 750] (soát 23/11: đặt cứng sàn + 500 thì ôm bích /
                // van / nhánh); hộp đọc tường quanh đúng cao độ đó
                var zThay = new Dictionary<TramDung, Tuple<double, bool>>();
                foreach (var v in xetThay)
                {
                    var cam = VungCamDung(v.C);
                    foreach (var t in v.Tram)
                    {
                        double s = t.SanZ / MM;
                        double zm = NeCam(s + EkeTrenSanMm, s + 400, s + 750, cam, out bool trung);
                        zThay[t] = Tuple.Create(zm * MM, trung);
                        ThemHop(hop, v, zm * MM);
                    }
                }
                var khoTuong = KhoTuong.Dung(doc, hop, nc.KiemHuy);
                // ê ke THAY khung sàn: mặt tay quanh sàn + 500 (chân cột ≥ sàn + 100). Thay khi:
                //  - khung CHẮC CHẮN không tì sàn (đọc được kết cấu mà 2 đầu khung vẫn rơi vào lỗ rộng, hoặc một đầu không tì) và có tường ê ke; KHÔNG
                //    tính khung theo level vì link chưa nạp (chưa biết sàn — giữ khung, Cần kiểm như cũ);
                //  - hoặc ống SÁT TƯỜNG (khe ≤ 300) và ê ke sạch ít thép V hơn khung (tay ngắn), né được phụ kiện
                // Chạy lại: đã có giá trên trục đúng chỗ ê ke (± 50) → coi như đã thay, không đặt khung, không thêm ê ke
                var thayVayRe = new HashSet<EkeDung>();
                foreach (var v in xetThay)
                {
                    CoThep(v.DongEke.Gia, out double be0, out double day0);
                    foreach (var t in v.Tram.ToList())
                    {
                        var zt = zThay[t];
                        double z = zt.Item1;
                        if (!v.C.TrongChon(z, 1 * MM)) continue;
                        var ek = TimTuong(v.C, z, khoTuong, kheRong, kheSau, ten, be0, day0, t.SanZ + 100 * MM, out _);
                        if (ek == null) continue;
                        bool khungHong = t.KhongTi;
                        if (khungHong && (zt.Item2 || ek.CanKiem != null || EkeCham(v.C, ek, cots))) continue;
                        double thepKhung = 2 * (t.RongMm + 2 * t.LeMm), thepEke = ThepEke(ek, be0);
                        bool reHon = ek.CanKiem == null && ek.KheMm <= SatTuongMm && thepEke < thepKhung - 1 && !zt.Item2;
                        if (!khungHong && !reHon) continue;
                        v.Tram.Remove(t);
                        if (daCo.Any(q => Math.Abs(q.X - ek.Tam.X) <= 100 * MM && Math.Abs(q.Y - ek.Tam.Y) <= 100 * MM && Math.Abs(q.Z - z) <= 50 * MM))
                        {
                            v.DaCo++;   // lần trước đã đặt ê ke thay khung ở đây
                            continue;
                        }
                        if (zt.Item2 && ek.CanKiem == null) ek.CanKiem = "Ê ke thay khung trùng phụ kiện trên ống đứng (không còn chỗ né) — anh xem";
                        ek.ThayKhung = true;
                        ek.SanThay = t.SanZ;
                        ek.TramThay = t;
                        ek.BotMm = Math.Max(0, thepKhung - thepEke);
                        if (!khungHong) thayVayRe.Add(ek);
                        v.Eke.Add(ek);
                    }
                }
                nc.DoGio.Ghi("ê ke thay khung sàn", viec.Sum(v => v.Eke.Count(k => k.ThayKhung)));
                // ống có ê ke thay khung: khoảng ê ke giữa 2 mốc tính LẠI với mốc ở mặt tay ê ke (không ở mặt sàn — chạy lại thêm ê ke, thử 23/11).
                // Thay vì RẺ mà ê ke giữa tầng tính lại rơi vào dải bản sàn (sàn − 400 … + 300) → bỏ thay ở sàn đó, giữ khung (soát 23/11: ê ke trong bản
                // sàn / hở 1200 > K); lặp tới khi ổn (mỗi vòng bỏ ≥ 1 chỗ thay nên dừng). Chỗ ê ke mới đọc tường riêng
                var tinhLai = viec.Where(v => v.Eke.Any(k => k.ThayKhung)).ToList();
                KhoTuong khoTuong2 = null;
                if (tinhLai.Count > 0)
                {
                    var hop2 = new List<Outline>();
                    foreach (var v in tinhLai)
                    {
                        while (true)
                        {
                            v.MocDoi.Clear();
                            foreach (var k in v.Eke.Where(k => k.ThayKhung)) v.MocDoi.Add(Tuple.Create(k.SanThay, k.Z));
                            v.EkeCao.Clear();
                            v.GiaTruc.Clear();
                            v.GiaTrenTruc = 0;
                            v.EkeNgoaiChon = 0;
                            v.KhongLamEke = null;
                            KeHoachEke(v, bang, daCo, coEke, coLoaiEke, khoangNgang, macDinh);
                            var boThay = v.Eke.Where(k => k.ThayKhung && thayVayRe.Contains(k)
                                                      && v.EkeCao.Any(x => x.Item1 > k.SanThay - 400 * MM && x.Item1 < k.SanThay + 300 * MM)).ToList();
                            if (boThay.Count == 0) break;
                            foreach (var k in boThay)
                            {
                                v.Eke.Remove(k);
                                if (k.TramThay != null) v.Tram.Add(k.TramThay);
                            }
                        }
                        foreach (var x in v.EkeCao) ThemHop(hop2, v, x.Item1);
                    }
                    if (hop2.Count > 0) khoTuong2 = KhoTuong.Dung(doc, hop2, nc.KiemHuy);
                }
                // ê ke đã đặt (lần chạy trước): cột của nó thòng xuống tới đâu — ê ke mới ngay dưới mà chạm thì Cần kiểm
                var ekeCu = EkeDaCo(doc);
                nc.DoGio.Ghi("tường / cột", khoTuong.SoPhanTu);
                nc.DoGio.Ghi("mặt đứng", khoTuong.SoMat);
                if (khoTuong.CanhBao.Count > 0) bc.CanKiem("Dò tường ê ke", string.Join("; ", khoTuong.CanhBao.Take(5)) + (khoTuong.CanhBao.Count > 5 ? "; …" : ""));
                foreach (var v in viec)
                {
                    // cột ê ke V2 thòng dưới mặt tay: chân cột phải trên mặt sàn + 100 (khung V trên sàn), trên mặt tay ê ke ngay dưới + 50 (cùng lần
                    // chạy) và trên giá ĐÃ CÓ trên trục + 50 (lần chạy trước — soát 23:55: chọn từng phần ống đứng thì cột mới đâm tay ê ke cũ)
                    CoThep(v.DongEke?.Gia, out double be, out double day);
                    var vatDuoi = v.SanCot.Concat(v.SanVong).Select(s => s + 100 * MM).Concat(v.EkeCao.Select(y => y.Item1 + 50 * MM))
                        .Concat(v.GiaTruc.Select(z => z + 50 * MM)).Concat(v.Eke.Where(k => k.ThayKhung).Select(k => k.Z + 50 * MM)).ToList();
                    foreach (var x in v.EkeCao)
                    {
                        nc.KiemHuy();
                        double zChan = vatDuoi.Where(s => s < x.Item1 - 1 * MM).DefaultIfEmpty(double.MinValue).Max();
                        var kt = khoTuong2 != null && tinhLai.Contains(v) ? khoTuong2 : khoTuong;
                        var ek = TimTuong(v.C, x.Item1, kt, kheRong, kheSau, ten, be, day, zChan, out var lyDo);
                        if (ek == null)
                        {
                            v.EkeHong[lyDo] = v.EkeHong.TryGetValue(lyDo, out var dem) ? dem + 1 : 1;
                            continue;
                        }
                        if (x.Item2 && ek.CanKiem == null) ek.CanKiem = "Ê ke trùng phụ kiện trên ống đứng (không còn chỗ né) — anh xem";
                        // ê ke cũ PHÍA TRÊN trên cùng trục: chân cột của nó (theo bộ xiên đang bật) thòng tới mặt tay ê ke mới + 50
                        if (ek.CanKiem == null && ekeCu.Any(o => o.Item1.Z > ek.Z + 1 * MM && o.Item1.Z - o.Item2 - 50 * MM < ek.Z
                                && Math.Abs(o.Item1.X - ek.Tam.X) <= 100 * MM && Math.Abs(o.Item1.Y - ek.Tam.Y) <= 100 * MM))
                            ek.CanKiem = "Cột ê ke đã có phía trên thòng tới ê ke này — anh xem / dời";
                        v.Eke.Add(ek);
                    }
                }
                foreach (var v in viec)
                    foreach (var ek in v.Eke.Where(k => k.CanKiem == null))
                        if (EkeCham(v.C, ek, cots)) ek.CanKiem = "Ê ke chạm ống đứng bên cạnh — gộp / dời";
            }

            // Giữ các trạm chưa đủ điểm tì trong báo cáo, kể cả khi cùng ống vẫn có giá ở vị trí khác.
            foreach (var v in viec)
            {
                foreach (var t in v.Tram.Where(t => t.KhongTi)) BaoKhungThieuDiemTi(v, t);
                v.Tram.RemoveAll(t => t.KhongTi);
            }
            if (_moApDung != null)
            {
                BaoXemTruocGiaDung(nc, vung, ten, dung, viec, thieuDiemTi);
                return;
            }

            // 7) family (chỉ loại có việc; nạp TRƯỚC khi tra type — TimType nhớ cả lần không thấy) → giá theo bảng
            var canKhung = viec.Where(v => v.Tram.Count > 0).ToList();
            var canEke = viec.Where(v => v.Eke.Count > 0).ToList();
            if (canKhung.Count + canEke.Count > 0)
            {
                nc.DoGio.Buoc("nạp family khung");
                var ho = new List<string>();
                if (canKhung.Count > 0) ho.Add(HoKhung(vung));
                if (canEke.Count > 0) ho.Add(HoEke(vung));
                // dòng mặc định X-MEP thay dòng bảng thiếu → family X-MEP của dòng đó cũng nạp
                NapFamily(nc, ho.Where(h => BangDung(bang, h) || (h == HoKhung(vung) && canKhung.Any(v => v.KhungMacDinh))
                                               || (h == HoEke(vung) && canEke.Any(v => v.EkeMacDinh))).ToList());
                var sym = TimType(doc);
                var lvs = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
                foreach (var v in canKhung)
                {
                    var c = v.C;
                    var dong = v.DongKhung;
                    if (dong == null)
                    {
                        v.KhongLam = bang.Dong.Any(d => d?.Loai == LoaiGiaDo.KhungDung) ? "Bảng chưa có dòng Khung trên sàn cho ô " + c.RongKhungMm + " mm"
                                   : "Bảng không có dòng Khung trên sàn — không đặt khung (thêm dòng ở hộp thoại)";
                        continue;
                    }
                    var s = sym(dong.Gia);
                    if (s == null) { v.KhongLam = "Dự án không có " + dong.Gia; continue; }
                    double day = s.LookupParameter("Day_thanh")?.AsDouble() ?? 0;
                    string nhan = "khung V trên sàn " + NhanType(dong.Gia, "XMEP_GD_Khung_Dung");
                    foreach (var t in v.Tram)
                    {
                        var e = t.Doan?.E ?? c.DaiDien;
                        if (t.Huong == null) MacDinhKhung(c, t);
                        // phương thanh + phần thò đã chọn (ChonHuongKhung — thanh ngắn nhất tì đủ 2 kết cấu)
                        v.Gia.Add(new GiaDat
                        {
                            Goc = new XYZ(t.Tam.X, t.Tam.Y, t.SanZ + day),
                            GocQuay = Math.Atan2(t.Huong.Y, t.Huong.X),
                            Sym = s,
                            Lv = LevelGan(lvs, t.SanZ),
                            Khung = true,
                            KhungRongMm = t.RongMm,
                            KhungSauMm = t.SauMm,
                            KhungLeMm = t.LeMm,
                            KhungXoay = t.Xoay,
                            KhungBotMm = t.BotMm,
                            KhungVuonLo = t.VuonLo,
                            ThanhMm = t.RongMm + 2 * t.LeMm,
                            DkTyMm = dong.DkTyMm,
                            He = heCua(e) ?? "",
                            Ong = e.UniqueId,
                            OngId = t.Doan != null && t.Doan.TrongPhamVi ? Compat.Id(e.Id) : Compat.Id(c.DaiDien.Id),
                            Ws = e.WorksetId,
                            Nhan = nhan,
                            CanKiem = t.CanKiem,
                        });
                    }
                }
                foreach (var v in canEke)
                {
                    var c = v.C;
                    var dong = v.DongEke;
                    var s = sym(dong.Gia);
                    if (s == null) { v.KhongLamEke = "Dự án không có " + dong.Gia; continue; }
                    string nhan = "ê ke tường " + NhanType(dong.Gia, "XMEP_GD_Eke_Tuong");
                    foreach (var ek in v.Eke)
                    {
                        var e = ek.Doan?.E ?? c.DaiDien;
                        v.Gia.Add(new GiaDat
                        {
                            Goc = new XYZ(ek.Tam.X, ek.Tam.Y, ek.Z),
                            // family +Y = pháp tuyến tường (tường → ống) → bản mã (−Y) áp tường
                            GocQuay = Math.Atan2(-ek.N.X, ek.N.Y),
                            Sym = s,
                            Lv = LevelDuoi(lvs, ek.Z),
                            Eke = true,
                            KhongDoiXung = true,
                            KhungRongMm = ek.RongMm,
                            KhungSauMm = ek.SauMm,
                            EkeCachTuongMm = ek.CachTuongMm,
                            EkeXienToiDaMm = ek.XienToiDaMm,
                            ThanhMm = ek.RongMm,
                            DkTyMm = dong.DkTyMm,
                            He = heCua(e) ?? "",
                            Ong = e.UniqueId,
                            OngId = ek.Doan != null && ek.Doan.TrongPhamVi ? Compat.Id(e.Id) : Compat.Id(c.DaiDien.Id),
                            Ws = e.WorksetId,
                            // ê ke thay khung sàn: dòng báo riêng (anh thấy ngay chỗ nào đổi khung sang ê ke)
                            Nhan = ek.ThayKhung ? "ê ke tường thay khung sàn " + NhanType(dong.Gia, "XMEP_GD_Eke_Tuong") : nhan,
                            EkeThayKhung = ek.ThayKhung,
                            KhungBotMm = ek.BotMm,
                            CanKiem = ek.CanKiem,
                        });
                    }
                }
            }
            nc.DoGio.Ghi("khung + ê ke", viec.Sum(v => v.Gia.Count));

            // 8) đặt: mỗi ống đứng một SubTransaction (khung + ê ke; mỗi góc một lô xoay)
            nc.DoGio.Buoc("đặt khung");
            var coGia = viec.Where(v => v.Gia.Count > 0).ToList();
            var theoId = coGia.ToDictionary(v => Compat.Id(v.C.DaiDien.Id));
            var boi = new BoiDat(nc.DoGio);
            var xong = coGia.Count == 0 ? new List<ElementId>()
                : GiaoDich.TungPhanTuRieng(nc, "Đặt giá ống đứng", coGia.Select(v => v.C.DaiDien.Id).ToList(),
                    id => DatMotOngDung(doc, theoId[Compat.Id(id)], boi),
                    id => (ten == "máng" ? "Máng đứng " : "Ống đứng ") + (theoId.TryGetValue(Compat.Id(id), out var vd) ? vd.C.Co : ""), loToiDa: 40);

            // 9) báo cáo gọn: cùng loại / cùng lý do một dòng, tiêu đề là phần tử gì, không Id
            var daXong = new HashSet<long>(xong.Select(Compat.Id));
            bool Ok(ViecDung v) => daXong.Contains(Compat.Id(v.C.DaiDien.Id));
            var daNeu = new HashSet<ViecDung>(thieuDiemTi);
            var moi = coGia.Where(Ok).SelectMany(v => v.Gia.Where(g => g.Moi != null).Select(g => Tuple.Create(v, g))).ToList();
            foreach (var g in moi.GroupBy(x => x.Item2.Nhan))
            {
                bc.Xong("Đặt " + g.Count() + " " + g.Key, g.Select(x => x.Item1).Distinct().SelectMany(v => v.C.Ong), g.Select(x => Compat.Id(x.Item2.Moi)));
                daNeu.UnionWith(g.Select(x => x.Item1));
            }
            // tiết kiệm vật tư (anh 23/11 "tool thông minh, tiết kiệm vật tư"): khung ĐÃ ĐẶT theo phương thanh ngắn nhất tì đủ 2 kết cấu — số khung xoay
            // theo cạnh ngắn + thép V bớt so với bản cũ (theo cạnh dài, thò 150); khung vươn qua lỗ rộng tới kết cấu
            var khungMoi = moi.Select(x => x.Item2).Where(g => g.Khung).ToList();
            int soXoay = khungMoi.Count(g => g.KhungXoay), soVuon = khungMoi.Count(g => g.KhungVuonLo);
            if (soXoay > 0)
                bc.GhiThongTin(soXoay + " khung " + ten + " đứng đặt thanh theo CẠNH NGẮN (nhịp ngắn nhất giữa 2 kết cấu) — bớt ≈ "
                               + (khungMoi.Sum(g => 2 * g.KhungBotMm) / 1000).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))
                               + " m thép V so với đặt theo cạnh dài");
            if (soVuon > 0)
                bc.GhiThongTin(soVuon + " khung " + ten + " đứng vươn thanh qua lỗ / hộp kỹ thuật rộng tới kết cấu (thò tới "
                               + Math.Round(khungMoi.Where(g => g.KhungVuonLo).Max(g => g.KhungLeMm)) + " mm mỗi đầu)");
            var ekeThay = moi.Select(x => x.Item2).Where(g => g.EkeThayKhung).ToList();
            if (ekeThay.Count > 0)
                bc.GhiThongTin(ekeThay.Count + " chỗ sàn " + ten + " đứng sát tường: ê ke tường thay khung sàn (mặt tay trên sàn " + EkeTrenSanMm + ") — bớt ≈ "
                               + (ekeThay.Sum(g => g.KhungBotMm) / 1000).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN")) + " m thép V");
            foreach (var g in coGia.Where(v => !Ok(v)).GroupBy(v => LyDoHong(bc, v.C.DaiDien.Id)))
            {
                daNeu.UnionWith(g);
                var ds = g.SelectMany(v => v.C.Ong.Where(i => i != Compat.Id(v.C.DaiDien.Id))).ToList();
                if (ds.Count > 0) bc.KhongLam(ds.Count + " " + ten + " cùng " + ten + " đứng", g.Key, ds);
            }
            foreach (var g in moi.Where(x => x.Item2.CanKiem != null).GroupBy(x => x.Item2.CanKiem))
                bc.CanKiem(g.Count() + (g.First().Item2.Eke ? " ê ke" : " khung"), g.Key, g.Select(x => x.Item1).Distinct().SelectMany(v => v.C.Ong), g.Select(x => Compat.Id(x.Item2.Moi)));
            // bảng thiếu dòng cho cỡ này → đã dùng dòng mặc định X-MEP: MỘT dòng mỗi cỡ, RIÊNG với Cần kiểm của từng khung / ê ke (soát 23/11: khung
            // theo level mang câu "theo level" che mất câu "dùng mặc định" — anh không biết phải thêm dòng vào bảng)
            foreach (var g in moi.Where(x => !x.Item2.Eke && x.Item1.KhungMacDinh).GroupBy(x => "Bảng chưa có dòng Khung trên sàn cho ô " + x.Item1.C.RongKhungMm
                         + " mm — dùng mặc định X-MEP " + NhanType(x.Item2.Sym?.FamilyName + " : " + x.Item2.Sym?.Name, "XMEP_GD_Khung_Dung") + " (thêm dòng ở phần Đứng)"))
                bc.CanKiem(g.Select(x => x.Item1).Distinct().Count() + " " + ten + " đứng", g.Key, g.Select(x => x.Item1).Distinct().SelectMany(v => v.C.Ong), g.Select(x => Compat.Id(x.Item2.Moi)));
            foreach (var g in moi.Where(x => x.Item2.Eke && x.Item1.EkeMacDinh).GroupBy(x => "Bảng chưa có dòng Ê ke tường cho " + x.Item1.CoEkeChu
                         + " — dùng mặc định X-MEP " + NhanType(x.Item2.Sym?.FamilyName + " : " + x.Item2.Sym?.Name, "XMEP_GD_Eke_Tuong") + " (thêm dòng ở phần Đứng)"))
                bc.CanKiem(g.Select(x => x.Item1).Distinct().Count() + " " + ten + " đứng", g.Key, g.Select(x => x.Item1).Distinct().SelectMany(v => v.C.Ong), g.Select(x => Compat.Id(x.Item2.Moi)));
            foreach (var g in viec.Where(v => v.KhongLam != null).GroupBy(v => v.KhongLam))
            {
                bc.KhongLam(g.Count() + " " + ten + " đứng", g.Key, g.SelectMany(v => v.C.Ong));
                daNeu.UnionWith(g);
            }
            foreach (var g in viec.Where(v => v.KhongLamEke != null).GroupBy(v => v.KhongLamEke))
            {
                bc.KhongLam(g.Count() + " " + ten + " đứng", g.Key, g.SelectMany(v => v.C.Ong));
                daNeu.UnionWith(g);
            }
            foreach (var g in viec.SelectMany(v => v.EkeHong.Select(kv => Tuple.Create(v, kv.Key, kv.Value))).GroupBy(x => x.Item2))
            {
                bc.CanKiem(g.Select(x => x.Item1).Distinct().Count() + " " + ten + " đứng (" + g.Sum(x => x.Item3) + " chỗ ê ke)", g.Key,
                    g.Select(x => x.Item1).Distinct().SelectMany(v => v.C.Ong));
                daNeu.UnionWith(g.Select(x => x.Item1));
            }
            // ê ke cần ở phần ống đứng anh KHÔNG chọn (khoảng giữa 2 mốc chạm phần chọn) — không báo nhầm "đủ giá"
            var ngoaiChon = viec.Where(v => v.EkeNgoaiChon > 0 && !daNeu.Contains(v)).ToList();
            if (ngoaiChon.Count > 0)
            {
                bc.CanKiem(ngoaiChon.Count + " " + ten + " đứng (" + ngoaiChon.Sum(v => v.EkeNgoaiChon) + " chỗ ê ke)",
                    "Ê ke cần ở đoạn " + ten + " đứng chưa chọn — chọn cả " + ten + " đứng để đặt", ngoaiChon.SelectMany(v => v.C.Ong));
                daNeu.UnionWith(ngoaiChon);
            }
            var loRong = viec.Where(v => v.LoRong && v.KhongLam == null).ToList();
            if (loRong.Count > 0)
            {
                bc.CanKiem(loRong.Count + " " + ten + " đứng", "Có sàn nhưng 2 đầu khung rơi vào lỗ — lỗ / hộp kỹ thuật rộng hơn khung, anh xem", loRong.SelectMany(v => v.C.Ong));
                daNeu.UnionWith(loRong);
            }
            // level ống xuyên mà quanh ống không có sàn (đọc được kết cấu): thông tầng / level tham chiếu — không đặt khung ở level đó
            var levelKhongSan = viec.Where(v => v.LevelKhongSan > 0 && v.KhongLam == null && !daNeu.Contains(v)).ToList();
            if (levelKhongSan.Count > 0)
            {
                bc.CanKiem(levelKhongSan.Count + " " + ten + " đứng (" + levelKhongSan.Sum(v => v.LevelKhongSan) + " level)",
                    "Level không có sàn quanh " + ten + " (thông tầng / level tham chiếu) — không đặt khung ở level đó, anh xem", levelKhongSan.SelectMany(v => v.C.Ong));
                daNeu.UnionWith(levelKhongSan);
            }
            // còn lại: không đặt gì mới, không lỗi
            var conLai = viec.Where(v => !daNeu.Contains(v)).ToList();
            var daCoGia = conLai.Where(v => v.DaCo > 0 || v.GiaTrenTruc > 0).ToList();
            if (daCoGia.Count > 0) bc.Xong("Đã có giá — giữ nguyên", daCoGia.SelectMany(v => v.C.Ong));
            var ngan = conLai.Except(daCoGia).Where(v => v.SanCot.Count == 0 && (v.C.ZChon1 - v.C.ZChon0) / MM <= LuatGiaDoHe.NganDungXienToiDaMm + 1e-6).ToList();
            if (ngan.Count > 0) bc.Xong((ten == "máng" ? "Máng" : "Ống") + " đứng ngắn — " + ten + " bên đỡ", ngan.SelectMany(v => v.C.Ong));
            var duGia = conLai.Except(daCoGia).Except(ngan).ToList();
            if (duGia.Count > 0) bc.Xong((ten == "máng" ? "Máng" : "Ống") + " đứng giữa các mốc đỡ ≤ khoảng ê ke — không cần thêm giá", duGia.SelectMany(v => v.C.Ong));
            BaoBoiDat(doc, bc, boi);
        }

        void BaoXemTruocGiaDung(NguCanh nc, VungGiaDo vung, string ten, IList<MEPCurve> dung,
            List<ViecDung> viec, HashSet<ViecDung> thieuDiemTi)
        {
            var bc = nc.BaoCao;
            var timType = TimType(nc.Doc);
            var hoSeNap = new[] { HoKhung(vung), HoEke(vung) }.Where(h => TimHo(nc.Doc, h) == null &&
                File.Exists(Path.Combine(Path.GetDirectoryName(typeof(DatGiaDo).Assembly.Location) ?? "", "Families", h + ".rfa"))).ToList();
            var typeKemTheo = new HashSet<string>(MacDinhCua(vung).Dong.Where(d => hoSeNap.Any(h => d.Gia.StartsWith(h + " : ", StringComparison.Ordinal))).Select(d => d.Gia));
            int soKhung = 0, soEke = 0;
            foreach (var v in viec)
            {
                nc.KiemHuy();
                int khung = BaoLoai(v, v.DongKhung, v.Tram.Select(t => t.CanKiem).ToList(), "khung");
                int eke = BaoLoai(v, v.DongEke, v.Eke.Select(e => e.CanKiem).ToList(), "ê ke");
                soKhung += khung;
                soEke += eke;
                foreach (var hong in v.EkeHong)
                    bc.CanKiem(hong.Value + " chỗ ê ke", hong.Key, v.C.Ong);
                if (v.KhongLamEke != null) bc.KhongLam(ten + " đứng", v.KhongLamEke, v.C.Ong);
                if (khung > 0 && v.KhungMacDinh)
                    bc.CanKiem(ten + " đứng " + v.C.Co, "Bảng thiếu dòng khung cho cỡ này — dự kiến dùng dòng mặc định X-MEP", v.C.Ong);
                if (eke > 0 && v.EkeMacDinh)
                    bc.CanKiem(ten + " đứng " + v.C.Co, "Bảng thiếu dòng ê ke cho cỡ này — dự kiến dùng dòng mặc định X-MEP", v.C.Ong);
                if (v.LevelKhongSan > 0)
                    bc.CanKiem(v.LevelKhongSan + " level thiếu sàn quanh " + ten, "Thông tầng hoặc level tham chiếu — kiểm tra cao độ", v.C.Ong);
                if (v.EkeNgoaiChon > 0)
                    bc.CanKiem(v.EkeNgoaiChon + " chỗ ê ke", "Ê ke cần ở đoạn chưa chọn", v.C.Ong);
                if (v.Tram.Count + v.Eke.Count + v.EkeHong.Count + v.LevelKhongSan + v.EkeNgoaiChon == 0 &&
                    v.KhongLamEke == null && !thieuDiemTi.Contains(v))
                    bc.Xong(v.DaCo > 0 || v.GiaTrenTruc > 0 ? "Đã có giá" : "Không cần thêm giá trong phạm vi", v.C.Ong);
            }
            bc.GhiThongTin("Dự kiến " + soKhung + " khung · " + soEke + " ê ke. Mô hình chưa thay đổi.");
            if (soKhung + soEke > 0) _moApDung(nc, dung.Select(e => e.Id).ToList());

            int BaoLoai(ViecDung v, DongGiaDo dong, List<string> canKiem, string loai)
            {
                if (canKiem.Count == 0) return 0;
                if (dong == null || (timType(dong.Gia) == null && !typeKemTheo.Contains(dong.Gia)))
                {
                    bc.KhongLam(canKiem.Count + " " + loai, dong == null ? "Bảng giá thiếu dòng cho kích thước này" : "Thiếu type " + dong.Gia, v.C.Ong);
                    return 0;
                }
                string nhan = ten + " đứng " + v.C.Co;
                bc.Xong(nhan + " · " + canKiem.Count + " " + loai + " dự kiến", v.C.Ong);
                foreach (var g in canKiem.Where(c => c != null).GroupBy(c => c))
                    bc.CanKiem(nhan + " · " + g.Count() + " " + loai, g.Key, v.C.Ong);
                return canKiem.Count;
            }
        }

        /// <summary>
        /// Đặt giá của MỘT ống đứng (trong SubTransaction của khung GiaoDich): khung sàn trước; ê ke trong SubTransaction RIÊNG — ê ke hỏng (vd anh
        /// chọn family ê ke gắn mặt / gắn tường) chỉ hoàn tác ê ke, giữ khung, ghi lý do.
        /// </summary>
        static void DatMotOngDung(Document doc, ViecDung v, BoiDat boi)
        {
            var khung = v.Gia.Where(g => !g.Eke).ToList();
            var eke = v.Gia.Where(g => g.Eke).ToList();
            if (khung.Count > 0) Dat(doc, khung, boi);
            if (eke.Count == 0) return;
            using (var st = new SubTransaction(doc))
            {
                st.Start();
                try
                {
                    Dat(doc, eke, boi);
                    st.Commit();
                }
                catch (Exception ex) when (GiaoDich.LaLoiMotPhanTu(ex))
                {
                    if (st.HasStarted() && !st.HasEnded()) st.RollBack();
                    foreach (var g in eke) g.Moi = null;
                    v.KhongLamEke = "Không đặt được ê ke: " + (string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message);
                    if (khung.Count == 0) { v.KhongLamEke = null; throw; }   // chỉ có ê ke mà hỏng → cả ống đứng "Không làm được" (khung GiaoDich ghi lý do)
                }
            }
        }

        /// <summary>Chữ giá trong dòng báo cáo: family X-MEP đúng loại → ": Type"; family khác → tên gọn.</summary>
        static string NhanType(string gia, string hoXMEP)
        {
            var p = gia.Split(new[] { " : " }, StringSplitOptions.None);
            return p.Length > 1 && p[0].StartsWith(hoXMEP, StringComparison.Ordinal) ? ": " + p[1] : Gon(gia);
        }

        /// <summary>
        /// Mặt sàn dọc CẢ ống đứng ở 2 đầu thanh (giữa phần thò, ngoài lỗ xuyên); ống phải xuyên mặt sàn ≥ <see cref="XuyenSanMm"/> mỗi phía. Gộp mặt
        /// gần nhau, khung tì mặt CAO NHẤT → <see cref="ViecDung.SanCot"/> (mốc ê ke); sàn trong phần anh chọn (±<see cref="GomSanMm"/>) → trạm khung.
        /// Một đầu không có sàn / 2 đầu lệch → Cần kiểm. Vòng ngoài thấy sàn mà 2 đầu không → lỗ rộng.
        /// </summary>
        static void TimTram(ViecDung v, KhoKetCau kho, List<double> mucLevel = null, KhoKetCau khoTi = null)
        {
            var c = v.C;
            double zLoCot = c.Z0 + XuyenSanMm * MM, zHiCot = c.Z1 - XuyenSanMm * MM;
            if (zHiCot <= zLoCot) return;
            double zLo = Math.Max(zLoCot, c.ZChon0 - GomSanMm * MM), zHi = Math.Min(zHiCot, c.ZChon1 + GomSanMm * MM);
            // khung chỉ ở sàn gần đoạn anh chọn (± 300) — chọn cách quãng thì phần giữa không chọn không có khung
            var tam = c.TamTai((c.ZChon0 + c.ZChon1) / 2, out _);
            // dò mặt sàn ở 2 đầu thanh theo CẢ 2 phương (anh 23/11: khung đặt theo phương thanh ngắn nhất — sàn có thể chỉ tì được theo cạnh ngắn)
            var vg = new XYZ(-c.U.Y, c.U.X, 0);
            double nuaU = (c.RongKhungMm / 2 + BuLongCachDauMm) * MM, nuaV = (c.SauKhungMm / 2 + BuLongCachDauMm) * MM;
            // mặt ƯU TIÊN KẾT CẤU (anh 23/11 "bám theo kết cấu"): sàn kết cấu + lớp hoàn thiện vẽ chồng → lấy mặt kết cấu
            List<double> Mat(XYZ h, double nua) => kho?.CacMatLenKetCau(tam.X + h.X * nua, tam.Y + h.Y * nua, zLoCot, zHiCot, GomSanMm * MM) ?? new List<double>();
            var l1 = Mat(c.U, nuaU);
            var l2 = Mat(c.U, -nuaU);
            var l3 = Mat(vg, nuaV);
            var l4 = Mat(vg, -nuaV);
            var tatCa = l1.Concat(l2).Concat(l3).Concat(l4).OrderByDescending(z => z).ToList();
            var khoDo = khoTi ?? kho;
            int i = 0;
            while (i < tatCa.Count)
            {
                double dinh = tatCa[i], day = dinh - GomSanMm * MM;
                double? Lay(List<double> l) => l.Where(z => z <= dinh + 1e-9 && z > day).Select(z => (double?)z).FirstOrDefault();
                double? e1 = Lay(l1), e2 = Lay(l2), e3 = Lay(l3), e4 = Lay(l4);
                double san = new[] { e1, e2, e3, e4 }.Where(x => x != null).Max(x => x.Value);
                v.SanCot.Add(san);
                if (san >= zLo - 1e-9 && san <= zHi + 1e-9 && c.TrongChon(san, GomSanMm * MM))
                {
                    var p = c.TamTai(san, out var doan);
                    var t = new TramDung { SanZ = san, Tam = p, Doan = doan };
                    if (ChonHuongKhung(khoDo, c, t)) v.SanCot[v.SanCot.Count - 1] = t.SanZ;
                    else t.KhongTi = true;
                    v.Tram.Add(t);
                }
                while (i < tatCa.Count && tatCa[i] > day) i++;
            }
            // LEVEL ống xuyên (≥ 50 mỗi phía) mà không có mặt sàn dò được ở 2 đầu khung trong ± 300 (sàn mở lỗ / hộp kỹ thuật, sàn ở link không đọc
            // được…) → trạm tại cao độ LEVEL, tâm = TIM ống (anh 23/11). Level "Building Story", level sát nhau đã gộp (MucLevel)
            // - mặt sàn đã dò ở 2 đầu khung cách level ≤ 1000 (sàn hạ cốt WC, lớp cán dày…) → khung tì sàn thật đã có, KHÔNG thêm khung theo level
            //   (soát 23/11: cảnh thử sàn +4000 dưới level +4500 ra khung thứ 3 lơ lửng);
            // - đọc được kết cấu: có sàn quanh ống ở level (vòng 8 điểm cách tâm nửa khung + 1000 / + 2000, ± 300 — sàn mở lỗ cho ống) → đặt êm;
            //   không có sàn nào quanh (thông tầng, level tham chiếu) → KHÔNG đặt, Cần kiểm theo ống đứng;
            // - không đọc được kết cấu: giữ level để tìm ê ke và báo vị trí chưa xác nhận được mặt tì.
            bool docDuocSan = kho != null && kho.SoPhanTu > 0;
            foreach (var z in mucLevel ?? new List<double>())
            {
                if (z <= zLoCot || z >= zHiCot) continue;
                if (tatCa.Any(s => Math.Abs(s - z) <= LevelCachSanMm * MM) || v.SanCot.Any(s => Math.Abs(s - z) <= GomSanMm * MM)) continue;
                var p = c.TamTai(z, out var doan);
                double? sanVong = docDuocSan ? SanVongTai(kho, c, p, z) : null;
                if (docDuocSan && sanVong == null)
                {
                    if (z >= zLo - 1e-9 && z <= zHi + 1e-9 && c.TrongChon(z, GomSanMm * MM)) v.LevelKhongSan++;
                    continue;
                }
                // sàn mở lỗ rộng hơn khung (anh 23/11 "L ngắn nhất giữa 2 kết cấu"): thử VƯƠN thanh tới mép sàn thật (phương ngắn nhất, thò ≤ 1000) —
                // Tì được thì đặt trên mặt kết cấu. Nếu thiếu điểm tì, giữ cốt kết cấu để dò ê ke và báo đúng vị trí.
                if (sanVong != null)
                {
                    double zs = sanVong.Value;
                    bool trongChon = zs >= zLo - 1e-9 && zs <= zHi + 1e-9 && c.TrongChon(zs, GomSanMm * MM);
                    var ps = c.TamTai(zs, out var doanS);
                    var ts = new TramDung { SanZ = zs, Tam = ps, Doan = doanS };
                    if (trongChon && ChonHuongKhung(khoDo, c, ts))
                    {
                        ts.VuonLo = true;
                        v.SanCot.Add(ts.SanZ);
                        v.Tram.Add(ts);
                        continue;
                    }
                    v.SanCot.Add(zs);
                    if (trongChon)
                    {
                        MacDinhKhung(c, ts);
                        ts.KhongTi = true;
                        v.Tram.Add(ts);
                    }
                    continue;
                }
                // không đọc được kết cấu (link kết cấu chưa nạp): chỉ còn cao độ level
                v.SanCot.Add(z);
                if (z >= zLo - 1e-9 && z <= zHi + 1e-9 && c.TrongChon(z, GomSanMm * MM))
                {
                    var t = new TramDung
                    {
                        SanZ = z, Tam = p, Doan = doan, TheoLevel = true, KhongTi = true,
                    };
                    MacDinhKhung(c, t);   // theo level: không có mặt sàn để dò phương ngắn nhất → bản cũ
                    v.Tram.Add(t);
                }
            }
            // vòng ngoài (8 điểm, phần anh chọn): sàn không gần sàn nào đã dò ở 2 đầu → 2 đầu khung rơi vào lỗ sàn / hộp kỹ thuật rộng.
            // Anh 23/11 ("chiều dài L ngắn nhất giữa 2 kết cấu"): thử VƯƠN thanh tới kết cấu (phần thò ≤ 1000, phương ngắn nhất) — tì đủ thì đặt
            // khung ở sàn đó (là mốc ê ke); không tì được mới là lỗ rộng (Cần kiểm như cũ)
            if (zHi <= zLo || kho == null) return;
            double r = (Math.Max(c.RongKhungMm, c.SauKhungMm) / 2 + VongDoMm) * MM;
            var vong = new List<double>();
            for (int k = 0; k < 8; k++)
            {
                double a = k * Math.PI / 4;
                foreach (var z in kho.CacMatLenKetCau(tam.X + r * Math.Cos(a), tam.Y + r * Math.Sin(a), zLo, zHi, GomSanMm * MM))
                    if (!v.SanCot.Any(s => Math.Abs(s - z) <= GomSanMm * MM) && !vong.Any(s => Math.Abs(s - z) <= GomSanMm * MM)) vong.Add(z);
            }
            foreach (var z in vong.OrderByDescending(z => z))
            {
                if (c.TrongChon(z, GomSanMm * MM))
                {
                    var p = c.TamTai(z, out var doan);
                    var t = new TramDung { SanZ = z, Tam = p, Doan = doan };
                    if (ChonHuongKhung(khoDo, c, t))
                    {
                        t.VuonLo = true;
                        v.SanCot.Add(t.SanZ);
                        v.Tram.Add(t);
                        continue;
                    }
                }
                v.LoRong = true;
                if (!v.SanVong.Any(s => Math.Abs(s - z) <= GomSanMm * MM)) v.SanVong.Add(z);
            }
        }

        /// <summary>
        /// Anh 23/11 12:40 ("sp đặt sàn tool tự tính chiều dài L ngắn nhất giữa 2 kết cấu để tiết kiệm vật tư"): thử 2 phương thanh — dọc cạnh DÀI
        /// (U, bản cũ) và dọc cạnh NGẮN — mỗi phương tìm phần thò NGẮN NHẤT (150 → <see cref="LeKhungToiDaMm"/>, bước 25) để cả 4 bu lông nở + 4 đầu
        /// thanh tì mặt kết cấu thật (sàn / mái / đỉnh dầm, cả link) cùng sàn của trạm; chọn phương có thanh ngắn nhất L = ô theo phương thanh + 2·thò
        /// (bằng nhau giữ cạnh dài). Không phương nào tì đủ → giữ bản cũ (cạnh dài, thò 150, Cần kiểm của TimTram), trả false.
        /// </summary>
        static bool ChonHuongKhung(KhoKetCau kho, CotDung c, TramDung t)
        {
            MacDinhKhung(c, t);
            if (kho == null || kho.SoPhanTu == 0 || t.TheoLevel) return false;
            var vg = new XYZ(-c.U.Y, c.U.X, 0);
            double tot = double.MaxValue, lechTot = 0, leCanhDai = -1, matTot = t.SanZ;
            bool co = false;
            // ô xoay: khe DỌC thanh / GIỮA 2 thanh giữ nguyên theo phương thanh (ống nước 60 / 40, ống gió 20 / 10) — chỉ đổi cạnh ống; ống tròn 2 phương
            // bằng nhau → giữ cạnh dài (bản cũ)
            double kheDoc = c.RongKhungMm - c.RongMm, kheGiua = c.SauKhungMm - c.SauMm;
            foreach (var (d, doc, ngang, xoay) in new[] { (c.U, c.RongKhungMm, c.SauKhungMm, false), (vg, Math.Round(c.SauMm + kheDoc), Math.Round(c.RongMm + kheGiua), true) })
            {
                if (!LeNganNhat(kho, t.Tam, t.SanZ, d, doc, ngang, xoay, out double le, out double lech, out double matTi)) continue;
                if (!xoay) leCanhDai = le;
                double l = doc + 2 * le;
                if (l >= tot - 1) continue;
                tot = l;
                lechTot = lech;
                matTot = matTi;
                co = true;
                t.Huong = d;
                t.RongMm = doc;
                t.SauMm = ngang;
                t.LeMm = le;
                t.Xoay = xoay;
            }
            if (!co) return false;
            // khung tì MẶT CAO NHẤT trong 8 điểm tì thật (soát 23/11: trước giữ cao độ trạm — có thể là mặt khác cao hơn chỗ thanh tì tới 300 → lơ lửng)
            t.SanZ = matTot;
            t.Tam = c.TamTai(matTot, out var doanTi);
            t.Doan = doanTi ?? t.Doan;
            // bớt so với bản cũ (cạnh dài, thò 150) — chỉ khi bản cũ cũng tì đủ (so được)
            if (Math.Abs(leCanhDai - LeKhungMm) < 0.5) t.BotMm = Math.Max(0, c.RongKhungMm + 2 * LeKhungMm - tot);
            t.CanKiem = lechTot > LechHaiDauMm ? "Mặt sàn 2 đầu khung lệch " + Math.Round(lechTot) + " mm — kê đệm"
                      : tot > ThanhKhungDaiMm ? "Thanh khung dài " + Math.Round(tot) + " mm (vươn qua lỗ / hộp kỹ thuật rộng) — anh xem cỡ thép"
                      : null;
            return true;
        }

        /// <summary>Khung theo bản cũ: thanh dọc cạnh dài, ô theo cạnh dài, thò 150.</summary>
        static void MacDinhKhung(CotDung c, TramDung t)
        {
            t.Huong = c.U;
            t.RongMm = c.RongKhungMm;
            t.SauMm = c.SauKhungMm;
            t.LeMm = LeKhungMm;
            t.Xoay = false;
            t.BotMm = 0;
        }

        /// <summary>
        /// Phần thò ngắn nhất (mm) cho khung thanh theo <paramref name="d"/> (ô <paramref name="docMm"/> dọc thanh, <paramref name="ngangMm"/> giữa
        /// 2 thanh): mỗi thanh (tim cách tim ống nửa ô + 20) có bu lông nở cách đầu 75 và đầu thanh — cả 8 điểm có mặt kết cấu hướng lên trong
        /// [sàn − 300, sàn + 50] (ưu tiên mặt kết cấu chịu lực hơn lớp hoàn thiện). Khung VƯƠN (thò &gt; 150) hoặc XOAY (<paramref name="xoay"/>): thêm
        /// điểm cách bu lông <see cref="MepBuLongMm"/> về phía ống — bu lông nằm sâu trong bê tông, không sát mép (soát 23/11).
        /// <paramref name="lechMm"/> = chênh cao lớn nhất giữa các điểm (kê đệm); <paramref name="matTi"/> = mặt tì cao nhất (feet — cao độ đặt
        /// khung). false = không tì đủ trong 1000.
        /// </summary>
        static bool LeNganNhat(KhoKetCau kho, XYZ tam, double sanZ, XYZ d, double docMm, double ngangMm, bool xoay, out double le, out double lechMm, out double matTi)
        {
            var n = new XYZ(-d.Y, d.X, 0);
            double s = (ngangMm / 2 + 20) * MM;
            for (le = LeKhungMm; le <= LeKhungToiDaMm + 1e-6; le += BuocLeKhungMm)
            {
                double lo = double.MaxValue, hi = double.MinValue;
                bool du = true;
                var diem = new List<double> { docMm / 2 + le - BuLongCachDauMm, docMm / 2 + le - 10 };
                if (xoay || le > LeKhungMm + 1e-6) diem.Add(docMm / 2 + le - BuLongCachDauMm - MepBuLongMm);
                foreach (var x in diem)
                {
                    foreach (var dau in new[] { 1.0, -1.0 })
                    {
                        foreach (var ben in new[] { 1.0, -1.0 })
                        {
                            var p = tam + d * (dau * x * MM) + n * (ben * s);
                            var m = kho.CacMatLenKetCau(p.X, p.Y, sanZ - GomSanMm * MM, sanZ + 50 * MM, GomSanMm * MM);
                            if (m.Count == 0) { du = false; break; }
                            lo = Math.Min(lo, m[0]);
                            hi = Math.Max(hi, m[0]);
                        }
                        if (!du) break;
                    }
                    if (!du) break;
                }
                if (!du) continue;
                lechMm = (hi - lo) / MM;
                matTi = hi;
                return true;
            }
            le = 0;
            lechMm = 0;
            matTi = sanZ;
            return false;
        }

        /// <summary>
        /// Cao độ ê ke của một ống đứng: dòng Ê ke (khoá DN + vật liệu / bề rộng ô) → khoảng đứng K; mốc = khung sàn (bảng có dòng khung cho ống
        /// này; sàn lỗ rộng không phải mốc) + giá đã có trên trục (≤ 100 mm); <see cref="LuatEkeTuong.CaoDo"/> trên CẢ ống đứng → giữ phần anh chọn
        /// → né phụ kiện (mối nối, van, tê, tap) trong khoảng của nó, cách mốc ≥ 300.
        /// </summary>
        static void KeHoachEke(ViecDung v, BangGiaDo bang, List<XYZ> daCo, Func<MEPCurve, Tuple<double, string>> coEke, bool coLoaiEke,
            Func<MEPCurve, double> khoangNgang = null, BangGiaDo macDinh = null)
        {
            var c = v.C;
            double coKhoa = c.RongKhungMm;
            string vl = null;
            if (coEke != null)
            {
                var t = coEke(c.DoanLon?.E ?? c.DaiDien);
                coKhoa = t.Item1;
                vl = t.Item2;
            }
            v.CoEkeChu = coEke != null ? "DN" + Math.Round(coKhoa) : "ô " + Math.Round(coKhoa) + " mm";
            v.DongEke = bang.DongCho(LoaiGiaDo.EkeTuong, coKhoa, vl);
            // bảng CÓ dòng Ê ke nhưng không phủ cỡ này (bảng dự án anh chỉ còn 0–1000) → dòng mặc định X-MEP của vùng + Cần kiểm
            if (v.DongEke == null && coLoaiEke && macDinh != null)
            {
                v.DongEke = macDinh.DongCho(LoaiGiaDo.EkeTuong, coKhoa, vl);
                v.EkeMacDinh = v.DongEke != null;
            }
            var moc = new List<double>();
            // mốc = mặt sàn có khung; sàn đặt ê ke thay khung → mốc ở mặt tay ê ke (sàn + 500) — khoảng ê ke tính theo chỗ đỡ THẬT
            if (v.DongKhung != null) moc.AddRange(v.SanCot.Select(z => (v.MocDoi.FirstOrDefault(m => Math.Abs(m.Item1 - z) < 1 * MM)?.Item2 ?? z) / MM));
            foreach (var q in daCo)
            {
                if (q.Z <= c.Z0 || q.Z >= c.Z1) continue;
                var p = c.TamTai(q.Z, out _);
                if (Math.Abs(q.X - p.X) > 100 * MM || Math.Abs(q.Y - p.Y) > 100 * MM) continue;
                moc.Add(q.Z / MM);
                v.GiaTruc.Add(q.Z);
                v.GiaTrenTruc++;
            }
            double k = v.DongEke?.KhoangMaxMm ?? 0;
            if (k <= 0) k = 3000;
            // ống đứng không thưa hơn giá ngang cùng hệ + cỡ (ống nhựa: bảng ê ke không còn dòng theo vật liệu — anh 23/11 bỏ cột vật liệu)
            if (khoangNgang != null)
            {
                double kn = khoangNgang(c.DoanLon?.E ?? c.DaiDien);
                if (kn > 0) k = Math.Min(k, kn);
            }
            var tatCa = LuatEkeTuong.CaoDo(c.Z0 / MM, c.Z1 / MM, moc, k, LuatGiaDoHe.NganDungXienToiDaMm);
            // chỉ ê ke nằm trên đoạn anh chọn (chọn cách quãng: phần giữa không chọn thì không đặt); ê ke cần ở phần chưa chọn mà khoảng của nó
            // chạm phần chọn → đếm để báo (không báo nhầm "đủ giá")
            var cao = tatCa.Where(x => c.TrongChon(x.Item1 * MM, 1 * MM)).ToList();
            v.EkeNgoaiChon = tatCa.Count(x => !c.TrongChon(x.Item1 * MM, 1 * MM) && x.Item3 * MM > c.ZChon0 && x.Item2 * MM < c.ZChon1);
            if (cao.Count == 0) return;
            if (v.DongEke == null)
            {
                v.KhongLamEke = coLoaiEke ? "Bảng chưa có dòng Ê ke tường cho " + v.CoEkeChu + " — chưa đặt ê ke"
                              : "Bảng không có dòng Ê ke tường — không đặt ê ke (thêm dòng ở hộp thoại)";
                return;
            }
            var cam = VungCamDung(c);
            // mặt sàn (kể cả sàn không làm mốc: bảng không có dòng khung, sàn lỗ rộng) cũng là vùng cấm — ê ke không nằm trong bản sàn
            foreach (var s in v.SanCot.Concat(v.SanVong)) cam.Add(Tuple.Create(s / MM - 400, s / MM + 300));
            foreach (var x in cao)
            {
                // né phụ kiện nhưng KHÔNG để khoảng giữa 2 giá vượt K: dời tối đa (K − s) / 2, s = khoảng đều của khoảng đó (soát 22/11: dời tự do →
                // khoảng > K, chạy lại thêm ê ke)
                int n = tatCa.Count(y => y.Item2 == x.Item2 && y.Item3 == x.Item3);
                double s = (x.Item3 - x.Item2) / (n + 1), lech = Math.Max(0, (k - s) / 2);
                double lo = Math.Max(x.Item2 + EkeCachMocMm, x.Item1 - lech), hi = Math.Min(x.Item3 - EkeCachMocMm, x.Item1 + lech);
                double z = NeCam(x.Item1, lo, hi, cam, out bool trung);
                v.EkeCao.Add(Tuple.Create(z * MM, trung));
            }
        }

        /// <summary>Vùng cao độ (mm) KHÔNG đặt ê ke trên ống đứng: phụ kiện ở đầu các đoạn (hộp bao ± 100) + tap gắn thân ống (± nửa cỡ nhánh + 150).</summary>
        static List<Tuple<double, double>> VungCamDung(CotDung c)
        {
            var cam = new List<Tuple<double, double>>();
            foreach (var d in c.Doan)
                foreach (Connector k in d.E.ConnectorManager.Connectors)
                {
                    if (!k.IsConnected) continue;
                    if (k.ConnectorType == ConnectorType.Curve)
                    {
                        double co = 0;
                        foreach (Connector r in k.AllRefs)
                        {
                            // bỏ đầu nối logic / bảo ôn, lớp lót (dự án thử 21/11: có trong AllRefs); đọc cỡ có bắt lỗi (Revit ném khi hỏi Radius / Width sai hình)
                            if (r.Owner == null || r.Owner.Id.Equals(d.E.Id) || r.ConnectorType == ConnectorType.Logical || r.Owner is InsulationLiningBase) continue;
                            co = Math.Max(co, TuyenThang.CoDau(r));
                        }
                        double z = k.Origin.Z / MM, nua = (co > 0 ? co / MM : 300) / 2 + 150;
                        cam.Add(Tuple.Create(z - nua, z + nua));
                    }
                    else if (k.ConnectorType == ConnectorType.End)
                        foreach (Connector r in k.AllRefs)
                            if (r.ConnectorType != ConnectorType.Logical && r.Owner is FamilyInstance fi)
                            {
                                var bb = fi.get_BoundingBox(null);
                                if (bb != null) cam.Add(Tuple.Create(bb.Min.Z / MM - 100, bb.Max.Z / MM + 100));
                            }
                }
            return cam;
        }

        /// <summary>Cao độ <paramref name="z"/> (mm) dời khỏi vùng cấm, bước 50, trong [lo, hi]; không còn chỗ → giữ z, <paramref name="trung"/> = true.</summary>
        static double NeCam(double z, double lo, double hi, List<Tuple<double, double>> cam, out bool trung)
        {
            bool Cam(double x) => cam.Any(k => x > k.Item1 && x < k.Item2);
            trung = false;
            if (!Cam(z)) return z;
            for (double d = 50; d <= Math.Max(0, hi - lo); d += 50)
                foreach (var x in new[] { z + d, z - d })
                    if (x >= lo && x <= hi && !Cam(x)) return x;
            trung = true;
            return z;
        }

        /// <summary>
        /// Mặt tường / cột cho MỘT ê ke tại cao độ <paramref name="z"/>: mặt sau ống, mặt ngoài ống cách mặt ≤ <see cref="TimTuongMm"/>, đủ rộng cho 2
        /// bản mã ở mặt thanh và đáy bản mã; ô ê ke theo trục của ê ke (dọc / vuông góc tường — cỡ đoạn TẠI chỗ đó); nhiều mặt → tay ngắn nhất.
        /// Cach_tuong làm tròn 5 mm (ít bộ số đo — Revit dựng hình riêng mỗi bộ). null = không có.
        /// </summary>
        static EkeDung TimTuong(CotDung c, double z, KhoTuong kho, double kheRong, double kheSau, string ten, double beMm, double dayMm, double zChan, out string lyDo)
        {
            bool coMat = false, sat = false, hep = false;
            var p = c.TamTai(z, out var doan);
            var d = doan ?? c.DoanLon;
            double rong = d?.RongMm ?? c.RongMm, sau = d?.SauMm ?? c.SauMm;
            var u = d?.U ?? c.U;
            bool tron = d?.Tron ?? c.Tron;
            var vg = new XYZ(-u.Y, u.X, 0);
            EkeDung tot = null;
            double tayMin = double.MaxValue;
            // tìm tới nửa ĐƯỜNG CHÉO tiết diện + 600 (tiết diện vuông xoay chéo tường: nửa bề theo pháp tuyến > nửa cạnh dài — soát 22/11)
            double nuaCheo = tron ? rong / 2 : Math.Sqrt(rong * rong + sau * sau) / 2;
            foreach (var m in kho.CacMat(p, (nuaCheo + TimTuongMm) * MM))
            {
                var n = m.N;
                var t = new XYZ(-n.Y, n.X, 0);
                double eT = tron ? rong : Math.Abs(u.DotProduct(t)) * rong + Math.Abs(vg.DotProduct(t)) * sau;
                double eN = tron ? rong : Math.Abs(u.DotProduct(n)) * rong + Math.Abs(vg.DotProduct(n)) * sau;
                double kc = m.KcFt / MM, khe = kc - eN / 2;
                if (khe > TimTuongMm) continue;   // xa quá
                coMat = true;
                if (khe < 0) { sat = true; continue; }   // ống chạm / lấn / âm vào mặt này
                double rE = Math.Round(eT + kheRong), sE = Math.Round(eN + kheSau);
                double nua = (rE / 2 + EkeBienMm) * MM;
                // đỉnh cột (mặt thanh) + 100 dưới: mặt phải có thật
                if (!kho.Phu(m, p, z, nua) || !kho.Phu(m, p, z - 100 * MM, nua)) { hep = true; continue; }
                double ct = Math.Round(kc / 5) * 5;
                double tay = ct + sE / 2;
                // mặt đã chọn không vướng gì mà tay ngắn hơn → bỏ mặt này (mặt chọn có Cần kiểm thì vẫn xét tiếp: mặt xa hơn mà sạch thì lấy — soát 23:55)
                if (tot != null && tot.CanKiem == null && tay >= tayMin) continue;
                // ê ke V2: cột + bu lông dưới thòng xuống theo bộ xiên R — mặt tường phải có thật tới bu lông dưới + chân cột (cửa, lỗ, hết tường);
                // chân cột không cắm sàn / chồng ê ke dưới (zChan). Bộ lớn không vừa thì hạ bộ; bộ 0 (cột 150) cũng không vừa → mặt này hỏng
                double rTay = LuatEkeTuong.TamXien(tay + beMm), rDat = -1;
                foreach (var r in LuatEkeTuong.CacTamXien.Where(x => x <= rTay + 1e-6).OrderByDescending(x => x))
                {
                    double chan = LuatEkeTuong.ChanCotMm(r, dayMm), bl = LuatEkeTuong.BuLongDuoiMm(r);
                    if (z - chan * MM < zChan) continue;
                    if (!kho.Phu(m, p, z - bl * MM, nua) || !kho.Phu(m, p, z - chan * MM, nua)) continue;
                    rDat = r;
                    break;
                }
                if (rDat < 0) { hep = true; continue; }
                // bộ xiên bị HẠ (tường thấp / cửa / sàn / ê ke dưới) mà phần tay hẫng ngoài chỗ xiên đỡ > 600 → Cần kiểm, nêu bộ đã chọn (soát 23:55)
                double hang = tay - (rDat > 0 ? rDat + LuatEkeTuong.XienQuaCotMm : 0);
                string ck = sE / 2 > ct ? "Ống sát tường (khe " + Math.Round(khe) + " mm) — ô ê ke lấn tường, anh xem"
                          : rDat < rTay && hang > EkeTayDaiMm ? "Tay ê ke dài " + Math.Round(tay) + " mm, chỉ đủ chỗ " + (rDat > 0 ? "thanh xiên R" + rDat : "cột không xiên")
                                                               + " (tường thấp / cửa / sàn / ê ke dưới) — xem thép"
                          : null;
                bool hon = tot == null || (tot.CanKiem != null && ck == null) || ((tot.CanKiem == null) == (ck == null) && tay < tayMin);
                if (!hon) continue;
                tayMin = tay;
                tot = new EkeDung { Z = z, Tam = p, N = n, Doan = doan, CachTuongMm = ct, RongMm = rE, SauMm = sE, XienToiDaMm = rDat, CanKiem = ck, KheMm = khe };
            }
            lyDo = tot != null ? null
                 : hep ? "Mặt tường / cột sau " + ten + " hẹp, thấp hoặc có cửa, lỗ — không đủ chỗ cột ê ke"
                 : sat ? ten.Substring(0, 1).ToUpperInvariant() + ten.Substring(1) + " sát / âm tường — không đặt được ê ke"
                 : !coMat ? "Không thấy tường / cột trong " + TimTuongMm + " mm sau " + ten + " — chưa đặt ê ke"
                 : "Không có mặt tường phù hợp — chưa đặt ê ke";
            return tot;
        }

        /// <summary>Cỡ thép ê ke từ tên giá trong bảng ("… : V50x5") — không đọc được → V63x6 (cột dài nhất, dò tường chặt nhất).</summary>
        static void CoThep(string gia, out double beMm, out double dayMm)
        {
            var k = System.Text.RegularExpressions.Regex.Match(gia ?? "", @"V(\d+)x(\d+)");
            if (k.Success)
            {
                beMm = double.Parse(k.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                dayMm = double.Parse(k.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            else { beMm = 63; dayMm = 6; }
        }

        /// <summary>Ống đứng khác (cùng lần chạy) có thân lọt vào ê ke (2 tay + thanh trước + vùng tới tường) tại cao độ ê ke.</summary>
        static bool EkeCham(CotDung c, EkeDung ek, List<CotDung> cots)
        {
            var n = ek.N;
            var t = new XYZ(-n.Y, n.X, 0);
            foreach (var c2 in cots)
            {
                if (ReferenceEquals(c2, c) || ek.Z <= c2.Z0 || ek.Z >= c2.Z1) continue;
                var p2 = c2.TamTai(ek.Z, out _);
                var d = new XYZ(p2.X - ek.Tam.X, p2.Y - ek.Tam.Y, 0);
                double r2 = Math.Max(c2.RongMm, c2.SauMm) / 2 * MM;
                double dt = d.DotProduct(t), dn = d.DotProduct(n);
                if (Math.Abs(dt) < (ek.RongMm / 2 + 70) * MM + r2 && dn > -ek.CachTuongMm * MM - r2 && dn < (ek.SauMm / 2 + 70) * MM + r2) return true;
            }
            return false;
        }

        /// <summary>Ống đứng khác (cùng lần chạy) có tâm trong khung (ô + phần thò, bề thanh — theo phương thanh đã chọn) tại sàn của trạm.</summary>
        static bool ChamBenCanh(CotDung c, TramDung t, List<CotDung> cots)
        {
            var h = t.Huong ?? c.U;
            var vg = new XYZ(-h.Y, h.X, 0);
            double rong = t.RongMm > 0 ? t.RongMm : c.RongKhungMm, sau = t.SauMm > 0 ? t.SauMm : c.SauKhungMm, le = t.LeMm > 0 ? t.LeMm : LeKhungMm;
            foreach (var c2 in cots)
            {
                if (ReferenceEquals(c2, c) || t.SanZ <= c2.Z0 || t.SanZ >= c2.Z1) continue;
                var p2 = c2.TamTai(t.SanZ, out _);
                var d = new XYZ(p2.X - t.Tam.X, p2.Y - t.Tam.Y, 0);
                double r2 = Math.Max(c2.RongMm, c2.SauMm) / 2 * MM;
                if (Math.Abs(d.DotProduct(h)) < (rong / 2 + le) * MM + r2 && Math.Abs(d.DotProduct(vg)) < (sau / 2 + 70) * MM + r2) return true;
            }
            return false;
        }

        /// <summary>Level có cao độ gần mặt sàn nhất (khung thuộc level của sàn đặt khung — v1 CmdRiser).</summary>
        static Level LevelGan(List<Level> lvs, double z)
        {
            Level tot = null;
            double kc = double.MaxValue;
            foreach (var l in lvs.OrderBy(l => Compat.Id(l.Id)))
            {
                double d = Math.Abs(l.ProjectElevation - z);
                if (d < kc) { kc = d; tot = l; }
            }
            return tot;
        }

        /// <summary>Level CAO NHẤT không cao hơn <paramref name="z"/> (ê ke thuộc tầng nó nằm — v1 LevelBelow); dưới mọi level → level gần nhất.</summary>
        static Level LevelDuoi(List<Level> lvs, double z)
            => lvs.Where(l => l.ProjectElevation <= z + MM).OrderByDescending(l => l.ProjectElevation).ThenBy(l => Compat.Id(l.Id)).FirstOrDefault() ?? LevelGan(lvs, z);

        /// <summary>
        /// Gộp các đoạn đứng anh chọn thành ống đứng: sắp theo đáy, đoạn sau nối đoạn trên cùng của ống đứng khi tâm lệch ≤ 5 mm và khe ≤ 600 mm.
        /// Rồi nối thêm 2 đầu qua phụ kiện (đoạn ngoài phạm vi), đọc cỡ từng đoạn; cỡ ống đứng = đoạn trong phạm vi lớn nhất.
        /// </summary>
        static List<CotDung> GomCot(Document doc, IList<MEPCurve> ds, Func<MEPCurve, double> baoOnMm)
        {
            var doan = new List<TrucDoan>();
            foreach (var e in ds)
            {
                if (!(e.Location is LocationCurve lc) || !(lc.Curve is Line ln)) continue;
                XYZ a = ln.GetEndPoint(0), b = ln.GetEndPoint(1);
                if (a.Z > b.Z) { var t = a; a = b; b = t; }
                doan.Add(new TrucDoan { E = e, A = a, B = b, TrongPhamVi = true });
            }
            var cots = new List<CotDung>();
            var theoO = new Dictionary<long, List<CotDung>>();
            double o = 20 * MM;
            long Khoa(XYZ p, int dx, int dy) => ((long)((int)Math.Floor(p.X / o) + dx) << 32) ^ (uint)((int)Math.Floor(p.Y / o) + dy);
            foreach (var d in doan.OrderBy(x => x.A.Z))
            {
                CotDung chon = null;
                for (int dx = -1; dx <= 1 && chon == null; dx++)
                    for (int dy = -1; dy <= 1 && chon == null; dy++)
                        if (theoO.TryGetValue(Khoa(d.A, dx, dy), out var ls))
                            chon = ls.FirstOrDefault(c =>
                            {
                                var dinh = c.Doan[c.Doan.Count - 1];
                                return Math.Abs(dinh.B.X - d.A.X) <= DongTrucMm * MM && Math.Abs(dinh.B.Y - d.A.Y) <= DongTrucMm * MM && d.A.Z - dinh.B.Z <= KheDungMm * MM;
                            });
                if (chon == null) { chon = new CotDung(); cots.Add(chon); }
                chon.Doan.Add(d);
                var k = Khoa(d.B, 0, 0);
                if (!theoO.TryGetValue(k, out var ds2)) theoO[k] = ds2 = new List<CotDung>();
                if (!ds2.Contains(chon)) ds2.Add(chon);
            }
            var daDung = new HashSet<long>(doan.Select(d => Compat.Id(d.E.Id)));
            var doanChon = doan.ToDictionary(d => Compat.Id(d.E.Id));
            var cotCua = new Dictionary<TrucDoan, CotDung>();
            foreach (var c in cots)
                foreach (var d in c.Doan) cotCua[d] = c;
            foreach (var c in cots)
            {
                if (c.Doan.Count == 0) continue;   // đã gộp vào ống đứng khác
                // nối thêm qua phụ kiện ở 2 đầu (đoạn ngoài phạm vi); gặp đoạn ANH CHỌN của ống đứng khác (chọn cách quãng) → GỘP thành một ống đứng
                // (soát 22/11: tách đôi thì chỗ nối giả làm mốc đỡ, khoảng giữa 2 sàn mất ê ke)
                foreach (bool xuong in new[] { true, false })
                {
                    var cuoi = xuong ? c.Doan.OrderBy(d => d.A.Z).First() : c.Doan.OrderByDescending(d => d.B.Z).First();
                    for (int buoc = 0; buoc < 60 && cuoi != null; buoc++)
                    {
                        var ke = DoanKe(cuoi, xuong, daDung, doanChon);
                        if (ke == null) break;
                        if (ke.TrongPhamVi)
                        {
                            if (!cotCua.TryGetValue(ke, out var c2) || ReferenceEquals(c2, c)) break;
                            foreach (var d in c2.Doan) { c.Doan.Add(d); cotCua[d] = c; }
                            c2.Doan.Clear();
                            cuoi = xuong ? c.Doan.OrderBy(d => d.A.Z).First() : c.Doan.OrderByDescending(d => d.B.Z).First();
                            continue;
                        }
                        c.Doan.Add(ke);
                        cuoi = ke;
                    }
                }
            }
            cots.RemoveAll(c => c.Doan.Count == 0);
            foreach (var c in cots)
            {
                c.Doan.Sort((x, y) => x.A.Z.CompareTo(y.A.Z));
                var trong = c.Doan.Where(d => d.TrongPhamVi).ToList();
                c.Ong.AddRange(trong.Select(d => Compat.Id(d.E.Id)));
                c.DaiDien = trong[0].E;
                c.ZChon0 = trong.Min(d => d.A.Z);
                c.ZChon1 = trong.Max(d => d.B.Z);
                c.Z0 = c.Doan.Min(d => d.A.Z);
                c.Z1 = c.Doan.Max(d => d.B.Z);
                // cỡ từng đoạn (ê ke dùng cỡ TẠI chỗ — côn đổi cỡ); ống đứng: đoạn trong phạm vi lớn nhất (v1: côn giữa ống đứng → lấy cỡ lớn)
                foreach (var d in c.Doan)
                {
                    DocCoDung(d.E, baoOnMm(d.E), out var rong, out var sau, out var u, out var co, out var tron);
                    d.RongMm = rong;
                    d.SauMm = sau;
                    d.U = u;
                    d.Co = co;
                    d.Tron = tron;
                }
                var lon = c.Doan.Where(x => x.TrongPhamVi).OrderByDescending(x => x.RongMm).First();
                c.DoanLon = lon;
                c.RongMm = lon.RongMm;
                c.SauMm = lon.SauMm;
                c.U = lon.U;
                c.Co = lon.Co;
                c.Tron = lon.Tron;
            }
            return cots;
        }

        /// <summary>
        /// Đoạn đứng đồng trục kế tiếp phía dưới (<paramref name="xuong"/>) / trên của <paramref name="cuoi"/> qua đầu nối: nối thẳng ống – ống, hoặc qua
        /// MỘT phụ kiện (mối nối, van, côn…) có đầu nối phía bên kia cách ≤ 600 mm. Đoạn đã thuộc ống đứng nào đó thì dừng.
        /// </summary>
        static TrucDoan DoanKe(TrucDoan cuoi, bool xuong, HashSet<long> daDung, Dictionary<long, TrucDoan> chon)
        {
            var e = cuoi.E;
            var mut = xuong ? cuoi.A : cuoi.B;
            Connector dau = null;
            foreach (Connector k in e.ConnectorManager.Connectors)
                if (k.ConnectorType == ConnectorType.End && k.Origin.DistanceTo(mut) < 0.05) { dau = k; break; }
            if (dau == null || !dau.IsConnected) return null;
            foreach (Connector r in dau.AllRefs)
            {
                if (r.ConnectorType != ConnectorType.End && r.ConnectorType != ConnectorType.Curve) continue;
                var o = r.Owner;
                if (o == null || o.Id.Equals(e.Id)) continue;
                if (o is MEPCurve m)
                {
                    var t = DoanDongTruc(m, mut, xuong, daDung, chon);
                    if (t != null) return t;
                    continue;
                }
                var cm = (o as FamilyInstance)?.MEPModel?.ConnectorManager;
                if (cm == null) continue;
                foreach (Connector k in cm.Connectors)
                {
                    // đầu nối phía bên kia của phụ kiện (mối nối dài 0 cũng được: chỉ bỏ chính đầu nối vừa vào); nhánh tê ngang → đoạn ngang, bị loại
                    if (k.Id == r.Id || k.ConnectorType != ConnectorType.End || !k.IsConnected) continue;
                    double dz = k.Origin.Z - r.Origin.Z;
                    if (xuong ? dz > 1 * MM : dz < -1 * MM) continue;
                    if (Math.Abs(dz) > QuaPhuKienMm * MM) continue;
                    // so với đầu nối PHÍA BÊN KIA của phụ kiện (côn lệch tâm, van dài: ống đứng tiếp tục lệch trục — soát 22/11: so với đầu ống này thì
                    // ống đứng bị cắt đôi, chỗ cắt thành mốc giả)
                    foreach (Connector r2 in k.AllRefs)
                        if (r2.Owner is MEPCurve m2 && !m2.Id.Equals(e.Id))
                        {
                            var t = DoanDongTruc(m2, k.Origin, xuong, daDung, chon);
                            if (t != null) return t;
                        }
                }
            }
            return null;
        }

        /// <summary>
        /// Đoạn <paramref name="m"/> đứng, đồng trục với điểm <paramref name="mut"/> (tâm lệch ≤ 5 mm), ở đúng phía: đoạn ANH CHỌN → trả chính đoạn đó
        /// (người gọi gộp ống đứng); đoạn ngoài phạm vi chưa thuộc ống đứng nào → đoạn nối thêm.
        /// </summary>
        static TrucDoan DoanDongTruc(MEPCurve m, XYZ mut, bool xuong, HashSet<long> daDung, Dictionary<long, TrucDoan> chon)
        {
            if (!(m.Location is LocationCurve lc) || !(lc.Curve is Line ln) || Math.Abs(ln.Direction.Z) <= 0.98) return null;
            XYZ a = ln.GetEndPoint(0), b = ln.GetEndPoint(1);
            if (a.Z > b.Z) { var t = a; a = b; b = t; }
            var gan = xuong ? b : a;
            if (Math.Abs(gan.X - mut.X) > DongTrucMm * MM || Math.Abs(gan.Y - mut.Y) > DongTrucMm * MM) return null;
            if (xuong ? gan.Z > mut.Z + 1e-6 : gan.Z < mut.Z - 1e-6) return null;
            long id = Compat.Id(m.Id);
            if (chon.TryGetValue(id, out var daChon)) return daChon;
            if (!daDung.Add(id)) return null;
            return new TrucDoan { E = m, A = a, B = b, TrongPhamVi = false };
        }

        /// <summary>
        /// Cỡ NGOÀI của đoạn đứng (gồm 2 lớp bảo ôn, mm): Rong = cạnh dài (hướng thanh khung <paramref name="u"/>), Sau = cạnh ngắn; tròn / ống nước:
        /// Rong = Sau = đường kính ngoài, thanh theo trục X dự án. Hướng cạnh rộng ống gió đo HÌNH THẬT (mặt bên lớn nhất); máng / đọc hình lỗi →
        /// trục đầu nối (BasisX = phương bề rộng).
        /// </summary>
        static void DocCoDung(MEPCurve e, double bo, out double rongMm, out double sauMm, out XYZ u, out string co, out bool tron)
        {
            u = XYZ.BasisX;
            tron = true;
            if (e is Pipe)
            {
                double od = (e.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() ?? 0) / MM;
                double dn = (e.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)?.AsDouble() ?? 0) / MM;
                if (od <= 0) od = dn;
                rongMm = sauMm = od + 2 * bo;
                co = "DN" + Math.Round(dn);
                return;
            }
            ConnectorProfileType hinh = ConnectorProfileType.Invalid;
            foreach (Connector k in e.ConnectorManager.Connectors) { hinh = k.Shape; break; }
            if (hinh == ConnectorProfileType.Round)
            {
                double d = (e.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM)?.AsDouble() ?? 0) / MM;
                rongMm = sauMm = d + 2 * bo;
                co = "Ø" + Math.Round(d);
                return;
            }
            tron = false;
            double w, h;
            if (e is CableTray)
            {
                w = (e.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)?.AsDouble() ?? 0) / MM;
                h = (e.get_Parameter(BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM)?.AsDouble() ?? 0) / MM;
            }
            else
            {
                w = (e.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM)?.AsDouble() ?? 0) / MM;
                h = (e.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM)?.AsDouble() ?? 0) / MM;
            }
            co = Math.Round(w) + "x" + Math.Round(h);
            rongMm = Math.Max(w, h) + 2 * bo;
            sauMm = Math.Min(w, h) + 2 * bo;
            XYZ huong = e is Duct ? HuongMatLon(e) : null;
            if (huong == null)
            {
                XYZ bx = null;
                foreach (Connector k in e.ConnectorManager.Connectors)
                {
                    if (k.ConnectorType != ConnectorType.End) continue;
                    var x = k.CoordinateSystem.BasisX;
                    var ngang = new XYZ(x.X, x.Y, 0);
                    if (ngang.GetLength() > 0.5) { bx = ngang.Normalize(); break; }
                }
                if (bx != null) huong = h > w + 1e-6 ? new XYZ(-bx.Y, bx.X, 0) : bx;
            }
            if (huong != null) u = huong;
            // hướng chuẩn (chạy lại cùng góc): X dương, hoặc Y dương khi thanh theo Y
            if (u.X < -1e-9 || (Math.Abs(u.X) <= 1e-9 && u.Y < 0)) u = u.Negate();
        }

        /// <summary>Hướng ngang của mặt bên LỚN NHẤT (cạnh dài tiết diện) của ống gió đứng — đọc hình Coarse; null nếu không đọc được.</summary>
        static XYZ HuongMatLon(Element e)
        {
            XYZ tot = null;
            double dt = 0;
            try
            {
                using (var g = e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Coarse, ComputeReferences = false }))
                {
                    if (g == null) return null;
                    foreach (var o in g.ToList())
                        using (o)
                        {
                            if (!(o is Solid s) || s.Faces.Size == 0) continue;
                            foreach (var f in s.Faces.Cast<Face>().ToList())
                                using (f)
                                {
                                    if (!(f is PlanarFace pf) || Math.Abs(pf.FaceNormal.Z) > 0.1) continue;
                                    if (f.Area <= dt + 1e-9) continue;
                                    dt = f.Area;
                                    tot = new XYZ(-pf.FaceNormal.Y, pf.FaceNormal.X, 0).Normalize();
                                }
                        }
                }
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
            return tot;
        }

        /// <summary>Bề dày bảo ôn lớn nhất (mm) của một ống / ống gió (ống đứng ít — hỏi từng ống).</summary>
        static double BaoOnDungMm(Document doc, ElementId id)
        {
            double m = 0;
            foreach (var iid in InsulationLiningBase.GetInsulationIds(doc, id))
            {
                var el = doc.GetElement(iid);
                if (el is DuctInsulation di) m = Math.Max(m, di.Thickness / MM);
                else if (el is PipeInsulation pi) m = Math.Max(m, pi.Thickness / MM);
            }
            return m;
        }
    }
}
