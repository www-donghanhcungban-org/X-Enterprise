using System;
using System.Collections.Generic;
using System.Linq;

namespace XMEP.Core.Luat
{
    /// <summary>Vùng KHÔNG được đặt mối nối, tính từ đầu chia (mm) — vd miệng tap ± đệm.</summary>
    public sealed class VungCam
    {
        public VungCam(double tuMm, double denMm)
        {
            TuMm = Math.Min(tuMm, denMm);
            DenMm = Math.Max(tuMm, denMm);
        }

        public double TuMm { get; }
        public double DenMm { get; }

        /// <summary>Mối nối tâm <paramref name="tamMm"/>, dày <paramref name="dayMm"/> có chạm vùng này không.</summary>
        public bool Cham(double tamMm, double dayMm) => tamMm + dayMm / 2 > TuMm && tamMm - dayMm / 2 < DenMm;
    }

    /// <summary>Tham số chia đốt của một tuyến (lấy từ bảng kiểu nối + luật anh chốt).</summary>
    public sealed class LuatChia
    {
        /// <summary>Dài đốt tối đa (cột "Dài đốt" của bảng: C 1180, TDC 1110, V 1180) — chiều dài ống thật, KHÔNG tính mặt bích.</summary>
        public double LMaxMm { get; set; }

        /// <summary>Dài hơn L max không quá số này thì không chia (anh chốt 23/10: 10).</summary>
        public double DungSaiMm { get; set; } = 10;

        /// <summary>Phần dư nhỏ hơn số này → cộng đốt bên rồi chia đôi (anh chốt 23/10, nhắc 15/11: 300).</summary>
        public double DuToiThieuMm { get; set; } = 300;

        /// <summary>Bề dày mặt bích (union) dọc ống — đo từ family thật; mối nối nằm GIỮA hai đốt.</summary>
        public double BeDayMoiNoiMm { get; set; }
    }

    public enum CachChia
    {
        /// <summary>Đủ ngắn (≤ L max + dung sai), không chia.</summary>
        KhongChia,
        /// <summary>n đốt L max + 1 đốt dư ≥ 300 ở cuối (hoặc chia vừa đủ).</summary>
        Chuan,
        /// <summary>Dư ≤ dung sai: dồn vào đốt cuối, không thêm mối.</summary>
        DonCuoi,
        /// <summary>Dư &lt; 300: cộng đốt bên rồi chia đôi.</summary>
        ChiaDoi,
        /// <summary>Né tap: đưa phần dư lên trước.</summary>
        DuLenTruoc,
        /// <summary>Né tap: chia đều.</summary>
        ChiaDeu,
        /// <summary>Né tap: dời mối ra khỏi thân tap (đốt lệch mẫu chuẩn).</summary>
        DoiMoi,
    }

    /// <summary>Kết quả chia một tuyến.</summary>
    public sealed class KetQuaChia
    {
        internal KetQuaChia(List<double> dot, double t, CachChia cach, string canKiem)
        {
            DotMm = dot;
            Cach = cach;
            CanKiem = canKiem;
            var moi = new List<double>();
            double x = 0;
            for (int i = 0; i < dot.Count - 1; i++)
            {
                x += dot[i];
                moi.Add(x + t / 2);
                x += t;
            }
            MoiNoiMm = moi;
        }

        /// <summary>Chiều dài thật từng đốt (không tính mặt bích), theo thứ tự từ đầu chia.</summary>
        public IReadOnlyList<double> DotMm { get; }

        /// <summary>TÂM từng mối nối, tính từ đầu chia (mm).</summary>
        public IReadOnlyList<double> MoiNoiMm { get; }

        public CachChia Cach { get; }

        /// <summary>null = ổn; có = câu ngắn cho dòng Cần kiểm (vd mối chia đôi trúng tap — giữ theo luật).</summary>
        public string CanKiem { get; }

        public int SoMoi => MoiNoiMm.Count;

        public override string ToString() => string.Join(" + ", DotMm.Select(d => Math.Round(d, 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// CHIA ĐỐT một tuyến ống thẳng theo luật anh đã chốt (tai_lieu\dac_ta_v1\luat_chia_ong.md):
    ///  - dài ≤ L max + 10 → không chia (L05);
    ///  - n đốt L max từ đầu chia, phần dư r: r ≤ 10 dồn đốt cuối (L06); dư ≥ 300 thành đốt riêng (L08);
    ///    dư &lt; 300 cộng đốt bên rồi CHIA ĐÔI (L07, mọi ống kể cả ống đứng);
    ///  - mối nối không rơi vào tap: đưa phần dư lên trước hoặc dời mối để giảm số đốt và giữ đốt chuẩn;
    ///    không cách nào né được mới báo chia tay.
    /// Thuần C#, không Revit — lệnh Chia đốt và Bốc KL dùng chung.
    /// </summary>
    public static class ChiaDot
    {
        /// <summary>Đốt ngắn nhất cho phép khi buộc phải né tap mà đốt ≥ L nhỏ nhất không né được (mm).</summary>
        public const double DotNganNhatMm = 100;
        /// <summary>Phải để một đốt ngắn hơn L nhỏ nhất thì mối mới khỏi trúng tap — anh xem lại.</summary>
        public const string CAN_KIEM_DOT_NGAN = "Đốt ngắn hơn L nhỏ nhất (né tap)";
        /// <summary>Không có cách chia nào để mối không trúng tap → không chia tuyến này.</summary>
        public const string CAN_KIEM_TRUNG_TAP = "Mối nối trúng tap — chia tay";

        /// <param name="daiMm">Chiều dài tuyến (mm), giữa 2 đầu ngoài cùng.</param>
        /// <param name="cam">Vùng không đặt mối nối, tính từ đầu chia.</param>
        /// <param name="duODau">Phần dư nằm ở ĐẦU chia (nối tiếp đợt trước) thay vì ở cuối.</param>
        public static KetQuaChia Chia(double daiMm, LuatChia luat, IReadOnlyList<VungCam> cam = null, bool duODau = false)
            => Chia(daiMm, luat, cam, duODau, 0);

        static KetQuaChia Chia(double daiMm, LuatChia luat, IReadOnlyList<VungCam> cam, bool duODau, double buDauCuoiMm)
        {
            if (luat == null) throw new ArgumentNullException(nameof(luat));
            double t = Math.Max(0, luat.BeDayMoiNoiMm);
            if (!(daiMm > 0) || !(luat.LMaxMm > 0) || daiMm <= luat.LMaxMm + Math.Max(0, luat.DungSaiMm))
                return new KetQuaChia(new List<double> { Math.Max(0, daiMm) }, t, CachChia.KhongChia, null);

            // dư ở đầu = chia gương: lật vùng cấm, chia như thường rồi lật kết quả
            var vung = (cam ?? new VungCam[0]).Select(v => duODau ? new VungCam(daiMm - v.DenMm, daiMm - v.TuMm) : v).ToList();
            var kq = ChiaXuoi(daiMm, luat, t, vung, buDauCuoiMm);
            if (!duODau) return kq;
            var dao = kq.DotMm.Reverse().ToList();
            return new KetQuaChia(dao, t, kq.Cach, kq.CanKiem);
        }

        /// <summary>Chia theo bước phủ bì, mỗi đầu tại mối nối tính nửa bề dày bích.
        /// LMaxMm là chiều dài thân của đốt giữa hai mối. Bù phần nửa bích ở hai đầu ngoài cùng của tuyến.</summary>
        public static KetQuaChia ChiaTheoPhuBi(double daiMm, LuatChia luat, IReadOnlyList<VungCam> cam = null, bool duODau = false)
        {
            if (luat == null) throw new ArgumentNullException(nameof(luat));
            double t = Math.Max(0, luat.BeDayMoiNoiMm);
            if (t == 0) return Chia(daiMm, luat, cam, duODau);

            double nua = t / 2;
            // Kế hoạch thân đều chạy trên đoạn thu vào nửa mối ở mỗi đầu.
            // Sau khi chia, trả phần này cho hai đốt biên để giữ đủ chiều dài thực tế.
            var vungNoi = cam?.Select(vung => new VungCam(vung.TuMm - nua, vung.DenMm - nua)).ToList();
            var kq = Chia(daiMm - t, luat, vungNoi, duODau, nua);
            var dot = kq.DotMm.ToList();
            if (dot.Count == 1) dot[0] = Math.Max(0, daiMm);
            else
            {
                dot[0] += nua;
                dot[dot.Count - 1] += nua;
            }
            return new KetQuaChia(dot, t, kq.Cach, kq.CanKiem);
        }
        static KetQuaChia ChiaXuoi(double L, LuatChia luat, double t, List<VungCam> cam, double buDauCuoiMm)
        {
            double M = luat.LMaxMm, tol = Math.Max(0, luat.DungSaiMm), toiThieu = Math.Max(0, luat.DuToiThieuMm);
            int n = (int)Math.Floor((L + t) / (M + t) + 1e-9);
            double r = L - n * M - (n - 1) * t;   // còn lại sau n đốt + (n − 1) mối
            var day = Enumerable.Repeat(M, n).ToList();
            List<double> du;                     // nhóm phần dư (đặt cuối; né tap thì đưa lên trước)
            CachChia cach;
            if (r <= tol)
            {
                day[n - 1] += Math.Max(0, r);
                du = new List<double>();
                cach = r > 1e-6 ? CachChia.DonCuoi : CachChia.Chuan;
            }
            else if (r - t + buDauCuoiMm >= toiThieu - 1e-6)
            {
                du = new List<double> { r - t };
                cach = CachChia.Chuan;
            }
            else
            {
                // cộng đốt bên rồi chia đôi: L max + mối + dư = 2h + mối
                double h = (M + r - t) / 2;
                day.RemoveAt(n - 1);
                du = new List<double> { h, h };
                cach = CachChia.ChiaDoi;
            }
            var chuan = day.Concat(du).ToList();
            var kq = new KetQuaChia(chuan, t, cach, null);
            if (cam.Count == 0 || !Trung(kq, t, cam)) return kq;

            // Trong Revit mặt bích KHÔNG đặt được trên thân tap (Revit báo tap rời ống, cả tuyến không chia được — dự án thử 21/11).
            // Luật 16/11 "giữ chia đôi dù trúng gót" là của bốc KL trên CAD; ở đây: né trước (đưa cặp nửa lên trước), cuối cùng dời mối ra khỏi tap.
            // né tap 1: đưa nhóm dư lên trước (ngay trước đốt cuối trước, rồi lùi dần về đầu; chia đôi: cả cặp nửa đi cùng nhau)
            // Nếu đưa đốt dư vào giữa, đốt đó không còn phần bù nửa bích ở đầu ngoài.
            if (du.Count > 0 && du.All(d => d >= toiThieu - 1e-6))
                for (int p = day.Count - 1; p >= 0; p--)
                {
                    var thu = day.Take(p).Concat(du).Concat(day.Skip(p)).ToList();
                    var k = new KetQuaChia(thu, t, CachChia.DuLenTruoc, null);
                    if (!Trung(k, t, cam)) return k;
                }

            // Giữ phương án chia đều làm dự phòng nếu lưới dời mối cần nhiều đốt hơn.
            KetQuaChia chiaDeu = null;
            if (cach != CachChia.ChiaDoi)
            {
                int k0 = (int)Math.Ceiling((L + t) / (M + tol + t) - 1e-9);
                for (int k = Math.Max(2, k0); k <= k0 + 2; k++)
                {
                    double e = (L - (k - 1) * t) / k;
                    if (e > M + tol || e < toiThieu) continue;
                    var deu = new KetQuaChia(Enumerable.Repeat(e, k).ToList(), t, CachChia.ChiaDeu, null);
                    if (Trung(deu, t, cam)) continue;
                    chiaDeu = deu;
                    break;
                }
            }

            // Dời mối ra ngoài tap: ít mối nhất, nhiều đốt đủ dài nhất, gần chỗ chia chuẩn nhất.
            // Mọi đốt vẫn trong [L nhỏ nhất, L max] → đúng luật, KHÔNG báo (anh 21/11: "chia ống thôi, lỗi gì ở tap")
            var doi = DoiMoiNeTap(L, M, tol, toiThieu, t, cam, kq.MoiNoiMm, buDauCuoiMm);
            if (doi != null && (chiaDeu == null || doi.Count <= chiaDeu.DotMm.Count))
                return new KetQuaChia(doi, t, CachChia.DoiMoi, null);
            if (chiaDeu != null) return chiaDeu;
            // né tap 4: đốt ≥ L nhỏ nhất không né được → cho đốt ngắn tới 100 (ống dài hơn L max buộc phải chia; đốt ngắn vẫn hơn để nguyên) + báo
            if (toiThieu > DotNganNhatMm)
            {
                doi = DoiMoiNeTap(L, M, tol, DotNganNhatMm, t, cam, kq.MoiNoiMm, buDauCuoiMm);
                if (doi != null) return new KetQuaChia(doi, t, CachChia.DoiMoi, CAN_KIEM_DOT_NGAN);
            }
            // không cách nào: KHÔNG chia (chia trúng tap là Revit bỏ cả tuyến) — báo để anh chia tay
            return new KetQuaChia(new List<double> { L }, t, CachChia.KhongChia, CAN_KIEM_TRUNG_TAP);
        }

        static bool Trung(KetQuaChia kq, double t, List<VungCam> cam) => kq.MoiNoiMm.Any(m => cam.Any(v => v.Cham(m, t)));

        /// <summary>
        /// Chọn tâm mối (bước 5 mm) để mọi đốt trong [<paramref name="toiThieu"/>, M + dung sai] và không mối nào chạm vùng cấm.
        /// Ưu tiên ít mối, nhiều đốt chuẩn, đốt ngắn nhất dài hơn, rồi mới xét khoảng dời mối.
        /// </summary>
        static List<double> DoiMoiNeTap(double L, double M, double tol, double toiThieu, double t,
            List<VungCam> cam, IReadOnlyList<double> moiChuan, double buDauCuoiMm)
        {
            const double buoc = 5;
            double max = M + tol, min = Math.Max(1, toiThieu);
            var viTri = new HashSet<double>();
            void ThemMoc(double c)
            {
                if (c > 0 && c < L && !cam.Any(v => v.Cham(c, t))) viTri.Add(c);
            }
            for (double c = buoc; c < L; c += buoc) ThemMoc(c);
            // Giữ thêm các mốc đúng đốt chuẩn đo từ hai đầu. Lưới 5 mm có thể bỏ qua tâm bích lẻ.
            for (double c = M + t / 2; c < L; c += M + t)
            {
                ThemMoc(c);
                ThemMoc(L - c);
            }
            // Bắt cả hai biên đặt bích vừa ngoài chân rẽ, kể cả khe hẹp hơn bước lưới.
            foreach (var v in cam)
            {
                ThemMoc(v.TuMm - t / 2 - 0.001);
                ThemMoc(v.DenMm + t / 2 + 0.001);
            }
            var uv = viTri.OrderBy(c => c).ToArray();
            int n = uv.Length;
            if (n == 0) return null;
            var moi = new int[n];
            var thieu = new int[n];
            var nganNhat = new double[n];
            var lech = new double[n];
            var truoc = new int[n];
            var co = new bool[n];
            int NgoaiMocChuan(double d) => Math.Abs(d - M) > 0.5 ? 1 : 0;
            double Lech(int thuTu, double c) => thuTu < moiChuan.Count ? Math.Abs(c - moiChuan[thuTu]) : M;
            bool Tot(int m1, int t1, double n1, double l1, int m2, int t2, double n2, double l2)
            {
                if (m1 != m2) return m1 < m2;
                if (t1 != t2) return t1 < t2;
                if (Math.Abs(n1 - n2) > 1e-6) return n1 > n2;
                return l1 < l2 - 1e-9;
            }
            int dau = 0;
            for (int i = 0; i < n; i++)
            {
                double c = uv[i];
                double dauTien = c - t / 2;   // đốt đầu: từ đầu tuyến tới mối này
                if (dauTien >= min - 1e-9 && dauTien <= max + 1e-9)
                {
                    co[i] = true;
                    moi[i] = 1;
                    thieu[i] = NgoaiMocChuan(dauTien);
                    nganNhat[i] = dauTien + buDauCuoiMm + t / 2;
                    lech[i] = Lech(0, c);
                    truoc[i] = -1;
                }
                // đốt giữa: từ mối j tới mối i, dài c − uv[j] − t
                while (dau < i && c - uv[dau] - t > max + 1e-9) dau++;
                for (int j = dau; j < i; j++)
                {
                    double d = c - uv[j] - t;
                    if (d < min - 1e-9) break;
                    if (!co[j]) continue;
                    int m2 = moi[j] + 1, t2 = thieu[j] + NgoaiMocChuan(d);
                    double n2 = Math.Min(nganNhat[j], d + t);
                    double l2 = lech[j] + Lech(moi[j], c);
                    if (!co[i] || Tot(m2, t2, n2, l2, moi[i], thieu[i], nganNhat[i], lech[i]))
                    {
                        co[i] = true;
                        moi[i] = m2;
                        thieu[i] = t2;
                        nganNhat[i] = n2;
                        lech[i] = l2;
                        truoc[i] = j;
                    }
                }
            }
            int tot = -1;
            int mT = 0, tT = 0;
            double nT = 0, lT = 0;
            for (int i = 0; i < n; i++)
            {
                if (!co[i]) continue;
                double cuoi = L - uv[i] - t / 2;
                if (cuoi < min - 1e-9 || cuoi > max + 1e-9) continue;
                int t2 = thieu[i] + NgoaiMocChuan(cuoi);
                double n2 = Math.Min(nganNhat[i], cuoi + buDauCuoiMm + t / 2);
                if (tot >= 0 && !Tot(moi[i], t2, n2, lech[i], mT, tT, nT, lT)) continue;
                tot = i;
                mT = moi[i];
                tT = t2;
                nT = n2;
                lT = lech[i];
            }
            if (tot < 0) return null;
            var tam = new List<double>();
            for (int i = tot; i >= 0; i = truoc[i]) tam.Add(uv[i]);
            tam.Reverse();
            var dot = new List<double> { tam[0] - t / 2 };
            for (int i = 1; i < tam.Count; i++) dot.Add(tam[i] - tam[i - 1] - t);
            dot.Add(L - tam[tam.Count - 1] - t / 2);
            return dot;
        }

        /// <summary>
        /// Tuyến có NHIỀU mối cũ hơn kế hoạch (anh 21/11 "làm tiếp" gộp mối cũ): giữ <paramref name="dich"/>.Count mối cũ theo đúng thứ tự, gần chỗ
        /// kế hoạch nhất (tổng quãng dời nhỏ nhất — mối giữ được dời tới chỗ kế hoạch); trả chỉ số các mối cũ phải BỎ (gộp 2 ống hai bên).
        /// </summary>
        public static List<int> ChonMoiBo(IReadOnlyList<double> coSan, IReadOnlyList<double> dich)
        {
            int m = coSan?.Count ?? 0, k = dich?.Count ?? 0;
            var bo = new List<int>();
            if (k >= m) return bo;
            // f[i, j]: chi phí nhỏ nhất khi xét i mối cũ đầu và đã ghép j chỗ kế hoạch đầu (ghép theo thứ tự)
            var f = new double[m + 1, k + 1];
            var giu = new bool[m + 1, k + 1];
            for (int i = 0; i <= m; i++) for (int j = 0; j <= k; j++) f[i, j] = double.PositiveInfinity;
            f[0, 0] = 0;
            for (int i = 1; i <= m; i++)
                for (int j = 0; j <= Math.Min(i, k); j++)
                {
                    double boMoi = f[i - 1, j];
                    double giuMoi = j > 0 ? f[i - 1, j - 1] + Math.Abs(coSan[i - 1] - dich[j - 1]) : double.PositiveInfinity;
                    if (giuMoi < boMoi) { f[i, j] = giuMoi; giu[i, j] = true; }
                    else f[i, j] = boMoi;
                }
            for (int i = m, j = k; i > 0; i--)
            {
                if (j > 0 && giu[i, j]) j--;
                else bo.Add(i - 1);
            }
            bo.Reverse();
            return bo;
        }

        /// <summary>
        /// Mối nối CÓ SẴN (đúng kiểu bích) giữ được không (L19): mỗi đốt ≤ L max + dung sai, ≥ dư tối thiểu khi có nhiều đốt,
        /// mối không trúng tap. Sai → gộp rồi chia lại. <paramref name="lyDo"/> = câu ngắn vì sao không giữ.
        /// </summary>
        public static bool DotCoSanHopLe(IReadOnlyList<double> dotMm, IReadOnlyList<double> moiNoiMm, LuatChia luat, IReadOnlyList<VungCam> cam, out string lyDo)
        {
            lyDo = null;
            if (dotMm == null || dotMm.Count == 0) { lyDo = "Không có đốt"; return false; }
            double lon = dotMm.Max(), nho = dotMm.Min();
            if (lon > luat.LMaxMm + Math.Max(0, luat.DungSaiMm) + 0.5) { lyDo = "Đốt " + Math.Round(lon) + " > " + Math.Round(luat.LMaxMm); return false; }
            if (dotMm.Count > 1 && nho < luat.DuToiThieuMm - 0.5) { lyDo = "Đốt " + Math.Round(nho) + " < " + Math.Round(luat.DuToiThieuMm); return false; }
            double t = Math.Max(0, luat.BeDayMoiNoiMm);
            if (cam != null && moiNoiMm != null && moiNoiMm.Any(m => cam.Any(v => v.Cham(m, t)))) { lyDo = "Mối nối trúng tap"; return false; }
            return true;
        }
    }
}
