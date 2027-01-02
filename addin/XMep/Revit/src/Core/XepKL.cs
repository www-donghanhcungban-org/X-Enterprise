using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using XMEP.Core.HinhHoc;

namespace XMEP.Core.KhoiLuong
{
    /// <summary>Tuỳ chọn bốc KL (số mặc định = luật anh).</summary>
    public sealed class TuyChonKL
    {
        /// <summary>Mặc định đi theo vị trí dọc trục, từ gốc đến cuối.</summary>
        public bool NhanhLonTruoc { get; set; }
        /// <summary>Dài đốt tối đa theo cạnh lớn (bảng kiểu ống của dự án) — null = không soát "ống chưa chia".</summary>
        public Func<double, double?> DaiDotTheoCanh { get; set; }
        public double DaiDotOngTron { get; set; } = 3000;
        /// <summary>Các dài đốt chuẩn của dự án (1110, 1180…): J lẻ đúng 5 làm tròn LÊN khi chạm mốc (1105 → 1110).</summary>
        public List<double> MocChuan { get; set; } = new List<double> { 1110, 1180 };
        /// <summary>Miệng G1 = cạnh nhánh (song song trục ống chính) + mức này.</summary>
        public double MiengG1Mm { get; set; } = 200;
        /// <summary>G3: D = Ø + mức này, J cố định.</summary>
        public double MiengG3Mm { get; set; } = 200;
        public double JG3Mm { get; set; } = 150;
        /// <summary>Cổ nhánh vẽ dừng sát mặt ống / hộp (không tap): G1 L mức này, ống cổ trừ đúng mức này.</summary>
        public double JTapAoMm { get; set; } = 200;
        /// <summary>Đầu hở cách mặt ống ≤ mức này (hoặc lấn vào trong) → coi là cổ nhánh dừng sát mặt ống.</summary>
        public double NoiAoToiDaMm { get; set; } = 30;
        /// <summary>Đoạn ống ngắn hơn mức này: Cần kiểm (không bỏ dòng).</summary>
        public double OngNganMm { get; set; } = 50;
        /// <summary>Ghi chú nguồn dài đốt khi KHÔNG dùng bảng Chia đốt của dự án (bảng hỏng / chưa lưu) — hiện ở báo cáo lệnh; null = bảng dự án.</summary>
        public string GhiChuBang { get; set; }
    }

    /// <summary>
    /// XẾP KL ỐNG GIÓ 2 CẤP (anh 23/11): mỗi mạng một mục; CẤP 1 = trục chính đi trọn từ gốc (đầu nối thiết bị, không có thì đầu hở lớn nhất) —
    /// mỗi chỗ rẽ đi theo đầu ra LỚN nhất (bằng nhau → thẳng nhất); CẤP 2 = các nhánh rẽ khỏi trục, dọc trục (có thể chọn nhánh lớn trước), mỗi nhánh
    /// một khối liền: đầu nhánh (G1) → ống / phụ kiện của nhánh → các nhánh con nằm LUÔN trong khối. Dòng gom cuối mục: nối ống tròn – ống mềm,
    /// rồi G3 cùng cỡ. Mỗi ống Revit một dòng (theo mô hình, không chia lại).
    /// </summary>
    public static class XepKL
    {
        public static KetQuaKL Chay(IList<NutKL> nut, TuyChonKL tc = null) => new BoXep(nut, tc ?? new TuyChonKL()).Chay();

        /// <inheritdoc cref="BoXep.NoiAoVoi"/>
        public static List<NutKL> NoiAoVoi(IList<NutKL> daDoc, IList<NutKL> ungVien, TuyChonKL tc = null) => BoXep.NoiAoVoi(daDoc, ungVien, tc);
    }

    internal sealed class BoXep
    {
        enum DauNhanh { TapThat, TeNhanh, Ao, KhongDau }

        sealed class NhanhCho
        {
            public CongKL Cong;
            public double ViTri;
            public double DienTich;
            public DauNhanh Dau;
            public int ThuTu;
        }

        sealed class PhanMuc
        {
            public string Ten, Khoa;
            public double DienTichGoc;
            public readonly List<DongKL> Dong = new List<DongKL>();
            public int SoDuongDi;
            public readonly List<KhoiKL> Khoi = new List<KhoiKL>();
            public readonly HashSet<long> IdTuyen = new HashSet<long>();
            public readonly Dictionary<string, DongKL> G3 = new Dictionary<string, DongKL>(StringComparer.Ordinal);
            /// <summary>Số ống tròn cứng cắm thẳng miệng gió (không ống mềm) — báo ở thông tin mục.</summary>
            public int TronVaoMieng;
            public readonly Dictionary<double, DongKL> Mem = new Dictionary<double, DongKL>();
            public int SoKhoi;
            /// <summary>Dòng cuối của TRỤC CHÍNH (trước mọi khối nhánh) — khối "Trục chính" của cây; −1 = trục không ra dòng nào.</summary>
            public int TrucCuoi = -1;
            /// <summary>Id ống cổ tròn ngắn dừng sát mặt ống tính TRONG G3 (QĐ D++ ý 5) — ghi số vị trí vào U dòng G3 gom.</summary>
            public readonly HashSet<long> CoTronNgan = new HashSet<long>();
        }

        readonly IList<NutKL> _nut;
        readonly TuyChonKL _tc;
        readonly HashSet<NutKL> _daDi = new HashSet<NutKL>();
        /// <summary>Ống cổ tròn ngắn tính trong G3 (không dòng ống tròn) — G3 cấp thẳng ống mềm: không thêm dòng nối ống tròn – ống mềm (QĐ F.4).</summary>
        readonly HashSet<NutKL> _coTrongG3 = new HashSet<NutKL>();
        readonly KetQuaKL _kq = new KetQuaKL();
        int _thuTu;
        MucKL _khongDauNoi;

        public BoXep(IList<NutKL> nut, TuyChonKL tc)
        {
            _nut = nut;
            _tc = tc;
        }

        static bool DiDuoc(NutKL n) => n != null && !n.LaDung;

        public KetQuaKL Chay()
        {
            NoiAo();
            // các mạng (chỉ qua phần tử đi được — ống mềm / miệng gió / thiết bị là điểm dừng: SAD / RAD chung AHU không dính nhau)
            var daXet = new HashSet<NutKL>();
            var phan = new List<PhanMuc>();
            KhongDauNoi(daXet);
            foreach (var n in _nut.Where(DiDuoc).OrderBy(n => n.Id))
            {
                if (daXet.Contains(n)) continue;
                var mang = new List<NutKL>();
                var hang = new Queue<NutKL>();
                hang.Enqueue(n);
                daXet.Add(n);
                while (hang.Count > 0)
                {
                    var x = hang.Dequeue();
                    mang.Add(x);
                    foreach (var c in x.Cong)
                    {
                        var o = c.Doi?.Chu;
                        if (DiDuoc(o) && daXet.Add(o)) hang.Enqueue(o);
                    }
                }
                if (mang.All(x => x.Loai == LoaiNutKL.Nap || x.Loai == LoaiNutKL.Bich)) continue;
                phan.AddRange(XepMang(mang));
            }
            // mỗi mạng một mục; mạng cùng tên hệ nhưng TÁCH RỜI (đứt nối / khung view cắt) → mục riêng "(phần k)": nối tiếp vào cùng mục thì dòng
            // đầu phần sau bị luật "lệch size" của file tổng so với dòng cuối phần trước (soát thật 23/11: TỔNG DỰ ÁN báo 2 chỗ lệch size)
            foreach (var g in phan.GroupBy(p => p.Ten).OrderBy(g => g.Key, SoSanhTen.Instance))
            {
                int so = 0;
                foreach (var p in g.OrderByDescending(p => p.DienTichGoc).ThenBy(p => p.Khoa, StringComparer.Ordinal))
                {
                    var muc = new MucKL { Khoa = p.Khoa };
                    muc.Dong.AddRange(p.Dong);
                    muc.Khoi.AddRange(p.Khoi);
                    muc.IdTuyen.AddRange(p.IdTuyen);
                    // dòng gom cuối mục: nối ống tròn – ống mềm (theo Ø) rồi G3 cùng cỡ (anh: Đơn 17 r171–172)
                    var mem = p.Mem.Values.OrderByDescending(d => d.K).ToList();
                    // G3 gom theo Ø VÀ lớp bọc (soát 23/11: trước đây cả dòng lấy R của spud gặp đầu tiên)
                    var g3 = p.G3.Values.OrderByDescending(d => d.K).ThenBy(d => d.R ?? "", StringComparer.Ordinal).ToList();
                    foreach (var d in mem.Concat(g3))
                    {
                        if (d.Ma == "D") d.U = "Nối ống tròn - ống mềm (" + d.N.ToString(CultureInfo.InvariantCulture) + " vị trí cuối ống tròn cứng)";
                        else
                        {
                            d.U = d.N.ToString(CultureInfo.InvariantCulture) + " vị trí chân rẽ tròn (mổ gót) D" + MoTaKL.So(d.E) + " ra ống mềm";
                            int coNgan = d.Ids.Count(id => p.CoTronNgan.Contains(id));
                            if (coNgan > 0) d.U += "; " + coNgan + " vị trí cổ tròn ngắn vẽ dừng sát mặt ống tính trong G3 (QĐ D++5)";
                        }
                        muc.Dong.Add(d);
                    }
                    // phần KHÔNG ra dòng nào (vd. chỉ có van / phụ kiện ống) không giữ số: phần có dòng đầu tiên mang tên hệ, sau mới "(phần 2)"
                    // (thử thật T7 23/11: "128 (phần 2)" đứng một mình — phần lớn nhất của 128 không ra dòng nào nhưng vẫn chiếm số 1)
                    if (muc.Dong.Count == 0) continue;
                    so++;
                    muc.Ten = so == 1 ? g.Key : g.Key + " (phần " + so + ")";
                    if (so > 1) _kq.ThongTin.Add(g.Key + ": mạng tách rời (đứt nối / ngoài khung view) — mục riêng \"" + muc.Ten + "\" (" + muc.Dong.Count + " dòng)");
                    if (p.TronVaoMieng > 0)
                        _kq.ThongTin.Add(muc.Ten + ": " + p.TronVaoMieng + " ống tròn cứng cắm thẳng miệng gió (mô hình không vẽ ống mềm) — chưa tính dòng nối ống tròn – ống mềm, anh xem");
                    for (int i = 0; i < muc.Dong.Count; i++) muc.Dong[i].Stt = i + 1;
                    _kq.Muc.Add(muc);
                }
            }
            if (_khongDauNoi != null) _kq.Muc.Add(_khongDauNoi);
            // kích thước mm NGUYÊN (luật anh) — cỡ lẻ của mô hình (500,11) làm tròn; J / góc / E đã tròn theo luật riêng
            foreach (var d in _kq.Muc.SelectMany(m => m.Dong))
            {
                d.D = MmNguyen(d.D); d.E = MmNguyen(d.E); d.F = MmNguyen(d.F); d.G = MmNguyen(d.G);
                d.H = MmNguyen(d.H); d.I = MmNguyen(d.I); d.K = MmNguyen(d.K);
                if (d.Ma == "D2" || d.Ma == "D3") d.L = MmNguyen(d.L);
            }
            return _kq;
        }

        /// <summary>
        /// Phụ kiện không có đầu nối gió nào (family thiếu connector, khối vẽ tay): không thuộc mạng nào, đi tuyến không tới. Gom vào một mục riêng,
        /// mỗi cái một dòng Cần kiểm, không bỏ im lặng.
        /// </summary>
        void KhongDauNoi(HashSet<NutKL> daXet)
        {
            var muc = new MucKL { Ten = "Phụ kiện không có đầu nối", Khoa = "khong-dau-noi" };
            foreach (var n in _nut.Where(n => DiDuoc(n) && n.Cong.Count == 0).OrderBy(n => n.Id))
            {
                daXet.Add(n);
                if (n.NgoaiPhamViVatTu || n.Loai == LoaiNutKL.Nap || n.Loai == LoaiNutKL.Bich) continue;
                var d = Moi("?", n).CanKiemThem("Không có đầu nối gió nên không xếp được vào tuyến: " + n.Ho + " : " + n.Kieu + " — anh xem");
                d.ThemGhiChu(n.TenHe);
                d.Stt = muc.Dong.Count + 1;
                muc.Dong.Add(d);
                muc.IdTuyen.Add(n.Id);
            }
            if (muc.Dong.Count > 0) _khongDauNoi = muc;
        }

        static double? MmNguyen(double? x) => x == null ? (double?)null : Math.Round(x.Value, MidpointRounding.AwayFromZero);

        // ===================== cổ nhánh vẽ dừng sát mặt ống (không tap) =====================

        /// <summary>
        /// Đầu hở chữ nhật / tròn nằm SÁT mặt bên (hoặc lấn vào trong) một ống chữ nhật khác, vuông góc trục ống đó → nối ẢO (luật anh: cổ dừng sát
        /// mặt ống / hộp là cách làm đã chốt — vẫn ra G1 L200 và trừ 200 ở ống cổ; tròn → G3).
        /// </summary>
        void NoiAo()
        {
            var ongCn = _nut.Where(n => n.Loai == LoaiNutKL.Ong && n.HinhOng == HinhCong.ChuNhat && n.Cong.Count(c => !c.LaThan) >= 2).ToList();
            foreach (var x in _nut.Where(n => DiDuoc(n) && n.Loai != LoaiNutKL.Nap && n.Loai != LoaiNutKL.Bich).OrderBy(n => n.Id))
                foreach (var p in x.Cong.Where(c => !c.LaThan && c.Doi == null && !c.NgoaiPhamVi).ToList())
                {
                    CongKL tot = null;
                    double totSurf = double.MaxValue;
                    NutKL totY = null;
                    foreach (var y in ongCn)
                    {
                        if (y == x || y.Cong.Any(k => k.Doi?.Chu == x)) continue;
                        if (!SatMatOng(p, y, _tc.NoiAoToiDaMm, out double surf)) continue;
                        if (Math.Abs(surf) < Math.Abs(totSurf)) { totSurf = surf; totY = y; tot = p; }
                    }
                    if (totY == null) continue;
                    // TAP rời ống nhưng còn nằm trên mặt ống: nối lại như tap thật (tap tự ra G1) — KHÔNG thêm G1 cổ ảo (soát 23/11: ra 2 dòng G1).
                    // Cờ tap rời ghi TRÊN đầu nối (mạng dùng chung với cửa sổ): xếp lại lần 2 không nối lại nữa nhưng vẫn còn Cần kiểm (soát 23/11 #14)
                    bool tapRoi = x.Loai == LoaiNutKL.Tap;
                    if (tapRoi) tot.TapRoi = true;
                    var q = new CongKL
                    {
                        Goc = tot.Goc + tot.Huong * totSurf, Huong = -tot.Huong, TrucRong = tot.TrucRong, Hinh = tot.Hinh,
                        RongMm = tot.RongMm, CaoMm = tot.CaoMm, DuongKinhMm = tot.DuongKinhMm, LaThan = true, Ao = !tapRoi,
                    };
                    totY.Them(q);
                    NoiKL.Noi(tot, q);
                    tot.Ao = !tapRoi;
                    tot.LanMm = Math.Max(0, -totSurf);
                }
        }

        static bool LaOngChuNhatDu(NutKL n) => n.Loai == LoaiNutKL.Ong && n.HinhOng == HinhCong.ChuNhat && n.Cong.Count(c => !c.LaThan) >= 2;

        /// <summary>
        /// Đầu hở <paramref name="p"/> nằm SÁT mặt bên ống chữ nhật <paramref name="y"/>: vuông góc trục ống, trong dải ống, lọt bề ngang;
        /// <paramref name="surf"/> = khoảng từ đầu hở tới mặt ống theo hướng đầu hở (âm = vẽ lấn vào trong, tối đa 2 nửa cạnh).
        /// </summary>
        static bool SatMatOng(CongKL p, NutKL y, double toiDaMm, out double surf)
        {
            surf = double.MaxValue;
            var e = y.Cong.Where(k => !k.LaThan).Take(2).ToList();
            if (e.Count < 2) return false;
            var a0 = e[0].Goc;
            var a = (e[1].Goc - a0).DonVi();
            double ly = e[1].Goc.Cach(a0);
            if (Math.Abs(a.Dot(p.Huong)) > 0.05) return false;
            double t = (p.Goc - a0).Dot(a);
            if (t < -10 || t > ly + 10) return false;
            var wY = e[0].TrucRong.VuongGoc(a).DonVi();
            double hp = Math.Abs(wY.Dot(p.Huong)) > 0.7 ? y.RongMm / 2 : y.CaoMm / 2;
            var w = a.Cross(p.Huong).DonVi();
            double hw = Math.Abs(wY.Dot(w)) > 0.7 ? y.RongMm / 2 : y.CaoMm / 2;
            var tamTruc = a0 + a * t;
            double s = (tamTruc - p.Goc).Dot(p.Huong) - hp;
            if (s > toiDaMm || s < -2 * hp) return false;
            double nuaP = p.Hinh == HinhCong.Tron ? p.DuongKinhMm / 2 : Math.Abs(p.TrucRong.Dot(w)) > 0.7 ? p.RongMm / 2 : p.CaoMm / 2;
            if (Math.Abs((p.Goc - tamTruc).Dot(w)) + nuaP > hw + 10) return false;
            surf = s;
            return true;
        }

        /// <summary>
        /// Nút trong <paramref name="ungVien"/> nối ẢO (cổ dừng sát mặt ống, không đầu nối) với <paramref name="daDoc"/> theo một trong 2 chiều: đầu
        /// hở của ứng viên sát mặt một ống chữ nhật đã đọc, hoặc đầu hở đã đọc sát mặt một ống chữ nhật ứng viên. Chế độ "đang chọn" dùng để đọc
        /// THÊM phần chỉ gắn với mạng qua cổ dừng sát mặt ống (soát 23/11: trước đây mất cổ + G1 hoặc mất trọn khối nhánh, không báo).
        /// </summary>
        public static List<NutKL> NoiAoVoi(IList<NutKL> daDoc, IList<NutKL> ungVien, TuyChonKL tc = null)
        {
            double toiDa = (tc ?? new TuyChonKL()).NoiAoToiDaMm;
            IEnumerable<CongKL> DauHo(NutKL n) => DiDuoc(n) && n.Loai != LoaiNutKL.Nap && n.Loai != LoaiNutKL.Bich
                ? n.Cong.Where(c => !c.LaThan && c.Doi == null && !c.NgoaiPhamVi)
                : Enumerable.Empty<CongKL>();
            var ongDa = daDoc.Where(LaOngChuNhatDu).ToList();
            var dauDa = daDoc.SelectMany(DauHo).ToList();
            var kq = new List<NutKL>();
            foreach (var u in ungVien)
            {
                bool noi = DauHo(u).Any(p => ongDa.Any(y => SatMatOng(p, y, toiDa, out _)))
                           || LaOngChuNhatDu(u) && dauDa.Any(p => SatMatOng(p, u, toiDa, out _));
                if (noi) kq.Add(u);
            }
            return kq;
        }

        // ===================== một mạng =====================

        IEnumerable<PhanMuc> XepMang(List<NutKL> mang)
        {
            var conLai = new HashSet<NutKL>(mang);
            bool dau = true;
            while (conLai.Count > 0)
            {
                var goc = ChonGoc(conLai.OrderBy(n => n.Id).ToList(), out int lop, out string canKiemGoc);
                if (goc == null) break;
                var pm = new PhanMuc { Ten = TenMuc(goc, lop), Khoa = goc.Chu.UniqueId ?? goc.Chu.Id.ToString(CultureInfo.InvariantCulture), DienTichGoc = goc.DienTich };
                int truoc = pm.Dong.Count;
                var cho = new List<NhanhCho>();
                if (lop == 9)
                {
                    pm.Dong.Add(new DongKL { Ma = "?", CanKiem = "Mạng khép kín (mạch vòng) — không tìm được đầu gốc, anh xem" }.Them(goc.Chu.Id));
                }
                DiTuyen(goc.Chu, goc, 1, 0, pm, cho, null);
                // khối "Trục chính" chỉ tới dòng trục cuối (DiTuyen cấp 1 đã thêm cả các khối nhánh vào pm.Dong — soát 23/11 #19); trục rỗng → không khối
                if (pm.TrucCuoi >= truoc) pm.Khoi.Insert(0, new KhoiKL { So = 0, Cap = 1, Ten = "Trục chính", DongDau = truoc, DongCuoi = pm.TrucCuoi });
                if (canKiemGoc != null && pm.Dong.Count > 0) pm.Dong[0].ThemCanKiem(canKiemGoc);
                if (!dau && pm.Dong.Count > 0) pm.Dong[0].ThemGhiChu("phần mạng không đi tới từ gốc");
                foreach (var n in mang) if (_daDi.Contains(n)) conLai.Remove(n);
                conLai.RemoveWhere(n => n.Loai == LoaiNutKL.Nap || n.Loai == LoaiNutKL.Bich || n.Loai == LoaiNutKL.PhuKienOng && n.Cong.All(c => c.Doi == null || _daDi.Contains(c.Doi.Chu)));
                dau = false;
                yield return pm;
            }
        }

        /// <summary>Gốc: đầu nối với THIẾT BỊ (lớn nhất) → đầu HỞ / ngoài phạm vi lớn nhất → đầu bịt → đầu ra ống mềm / miệng gió; không có → mạch vòng (lop 9).</summary>
        /// <summary>Đầu hở phải lớn hơn cổ thiết bị quá hệ số này mới thay thiết bị làm gốc mạng.</summary>
        const double HeSoDauHoThang = 1.5;

        /// <param name="canKiemGoc">Đầu hở thắng thiết bị KHÔNG phải hộp cuối nhánh (AHU qua đoạn ống ngắn rồi côn mở…): lý do Cần kiểm dòng đầu mục.</param>
        CongKL ChonGoc(List<NutKL> mang, out int lop, out string canKiemGoc)
        {
            canKiemGoc = null;
            CongKL tot = null;
            int totLop = int.MaxValue;
            double totDt = -1;
            // thiết bị: ứng viên riêng — cổ thiết bị tính qua các phần tử đi xuyên (nối mềm / van / bích) tới hết phụ kiện đầu tiên (côn mở sau
            // miệng AHU vẫn thắng — soát 23/11 #15: trước đây chỉ tính phần tử nối NGAY vào thiết bị, chèn nối mềm là đảo gốc)
            CongKL tb = null;
            double tbDt = -1, tbDtNgay = -1;
            foreach (var n in mang)
            {
                if (n.Loai == LoaiNutKL.Nap) continue;
                // mặt bích: chỉ xét làm cổ thiết bị (bích lắp ngay miệng AHU) — đầu hở / bịt của bích không làm gốc
                bool bich = n.Loai == LoaiNutKL.Bich;
                foreach (var c in n.Cong)
                {
                    if (c.LaThan) continue;
                    int l;
                    if (c.Doi == null)
                    {
                        if (bich) continue;
                        l = 1;
                    }
                    else
                    {
                        var o = c.Doi.Chu;
                        if (o.Loai == LoaiNutKL.ThietBi)
                        {
                            // hộp cuối nhánh (VAV / FCU…) giữ cách tính cũ (chỉ phần tử nối ngay vào hộp): VAV → nối mềm → côn → trục hở vẫn để đầu hở thắng
                            double dNgay = Math.Round(Math.Max(c.DienTich, n.Cong.Where(k => !k.LaThan).Max(k => k.DienTich)) / 100);
                            double d = LaHopCuoiNhanh(o) ? dNgay : Math.Round(CoThietBi(c) / 100);
                            if (d > tbDt || d == tbDt && SoToaDo(c, tb) < 0) { tb = c; tbDt = d; tbDtNgay = dNgay; }
                            continue;
                        }
                        if (bich) continue;
                        if (o.Loai == LoaiNutKL.Nap) l = 2;
                        else if (o.Loai == LoaiNutKL.OngMem || o.Loai == LoaiNutKL.MiengGio) l = 3;
                        else continue;
                    }
                    double dt = Math.Round(c.DienTich);
                    if (l < totLop || l == totLop && (dt > totDt || dt == totDt && SoToaDo(c, tot) < 0))
                    {
                        tot = c;
                        totLop = l;
                        totDt = dt;
                    }
                }
            }
            if (tb != null)
            {
                // thiết bị làm gốc trừ khi đầu hở lớn nhất RÕ lớn hơn (> 1,5 lần): VAV / FCU cuối nhánh (cổ Ø250 so trục 1400x600 hở ra ngoài view)
                // không đảo cả mạng nhỏ → lớn (soát 23/11); quạt / thiết bị cỡ ngang ống đầu (thử thật T7: Ø315 so 400x200) vẫn là gốc
                if (tot == null || totLop != 1 || Math.Round(totDt / 100) <= tbDt * HeSoDauHoThang)
                {
                    // thiết bị thắng NHỜ tính cổ xuyên nối mềm / bích tới côn (cách tính phần tử nối ngay thì đầu hở thắng): AHU / PAU / quạt là đúng,
                    // thiết bị tên lạ có thể là hộp cuối nhánh đặt tên khác ("SB-2.05", họ Single Duct Terminal) → cả mục đi ngược, côn ghi "côn mở" —
                    // không đổi gốc nhưng Cần kiểm dòng đầu mục, không lặng lẽ (soát 23/11 chiều #3)
                    var tbi = tb.Doi.Chu;
                    if (tot != null && totLop == 1 && Math.Round(totDt / 100) > tbDtNgay * HeSoDauHoThang && !LaHopCuoiNhanh(tbi) && !LaThietBiNguon(tbi))
                        canKiemGoc = "Gốc lấy thiết bị " + (string.IsNullOrWhiteSpace(tbi.TenThietBi) ? tbi.Id.ToString(CultureInfo.InvariantCulture) : tbi.TenThietBi)
                                     + " (cổ tính qua nối mềm / bích tới côn) thay đầu hở " + TenCo(tot) + " — hộp cuối nhánh thì anh xem chiều";
                    lop = 0;
                    return tb;
                }
                var thietBi = tb.Doi.Chu;
                _kq.ThongTin.Add("Gốc mạng lấy ĐẦU HỞ " + TenCo(tot) + " (lớn hơn cổ thiết bị " + (thietBi.TenThietBi ?? "") + " " + TenCo(tb) + " — thiết bị cuối nhánh)");
                // thiết bị KHÔNG giống hộp cuối nhánh (AHU → đoạn ống → côn mở…): không đảo lặng lẽ — Cần kiểm dòng đầu mục (soát 23/11 #15)
                if (!LaHopCuoiNhanh(thietBi))
                    canKiemGoc = "Gốc lấy đầu hở " + TenCo(tot) + " thay thiết bị " + (string.IsNullOrWhiteSpace(thietBi.TenThietBi) ? thietBi.Id.ToString(CultureInfo.InvariantCulture) : thietBi.TenThietBi) + " — anh xem";
            }
            if (tot == null)
            {
                var n = mang.Where(x => x.Loai != LoaiNutKL.Nap && x.Loai != LoaiNutKL.Bich && x.Cong.Count > 0)
                    .OrderByDescending(x => x.Cong.Max(c => c.DienTich)).ThenBy(x => x.Id).FirstOrDefault();
                lop = 9;
                return n?.Cong.OrderByDescending(c => c.DienTich).First();
            }
            lop = totLop;
            return tot;
        }

        /// <summary>
        /// Cỡ CỔ THIẾT BỊ (mm², lớn nhất) từ đầu nối <paramref name="c"/> của phần tử nối vào thiết bị: đi xuyên mặt bích / phụ kiện ống (nối mềm, VCD,
        /// tiêu âm) qua đầu đối diện, tới hết phần tử khác đầu tiên (côn mở…) — tính mọi đầu của các phần tử đã qua. KHÔNG đi qua ống thẳng (VAV →
        /// ống → côn → trục hở vẫn để đầu hở thắng).
        /// </summary>
        static double CoThietBi(CongKL c)
        {
            var n = c.Chu;
            var vao = c;
            double max = c.DienTich;
            for (int i = 0; i < 10 && n != null; i++)
            {
                var dau = n.Cong.Where(k => !k.LaThan).ToList();
                foreach (var k in dau) max = Math.Max(max, k.DienTich);
                if (n.Loai != LoaiNutKL.PhuKienOng && n.Loai != LoaiNutKL.Bich || dau.Count != 2) break;
                var ra = dau[0] == vao ? dau[1] : dau[1] == vao ? dau[0] : null;
                if (ra?.Doi == null || ra.Doi.Chu.LaDung) break;
                vao = ra.Doi;
                n = vao.Chu;
            }
            return max;
        }

        /// <summary>Thiết bị là hộp cuối nhánh (VAV / SVAV / CAV / FCU) theo tên / họ / kiểu — đầu hở trục lớn hơn làm gốc là bình thường.</summary>
        static bool LaHopCuoiNhanh(NutKL tb)
        {
            string s = ((tb.TenThietBi ?? "") + " " + (tb.Ho ?? "") + " " + (tb.Kieu ?? "")).ToLowerInvariant();
            return s.Contains("vav") || s.Contains("cav") || s.Contains("fcu") || s.Contains("fan coil");
        }

        static readonly string[] TienToNguon = { "ahu", "pau", "mau", "doas", "rtu", "hrv", "erv", "fan", "quạt" };

        /// <summary>
        /// Thiết bị ĐẦU NGUỒN (AHU / PAU / MAU / DOAS / RTU / HRV / ERV / quạt…) theo tên / họ / kiểu — so ĐẦU từng chữ ("AHU1.1.1", "Inline Fan";
        /// không bắt "server"). Chỉ để khỏi Cần kiểm thừa khi thiết bị thắng đầu hở nhờ cổ tính xuyên nối mềm / bích — KHÔNG đổi gốc.
        /// </summary>
        static bool LaThietBiNguon(NutKL tb)
        {
            string s = ((tb.TenThietBi ?? "") + " " + (tb.Ho ?? "") + " " + (tb.Kieu ?? "")).ToLowerInvariant();
            return RxTachTu.Split(s).Any(t => t.Length > 0 && TienToNguon.Any(p => t.StartsWith(p, StringComparison.Ordinal)));
        }

        static int SoToaDo(CongKL a, CongKL b)
        {
            if (b == null) return -1;
            int c = a.Goc.X.CompareTo(b.Goc.X);
            if (c != 0) return c;
            c = a.Goc.Y.CompareTo(b.Goc.Y);
            return c != 0 ? c : a.Goc.Z.CompareTo(b.Goc.Z);
        }

        string TenMuc(CongKL goc, int lop)
        {
            var n = goc.Chu;
            string ten = lop == 0 ? goc.Doi?.Chu.TenThietBi : null;
            if (string.IsNullOrWhiteSpace(ten)) ten = n.TenHe;
            if (string.IsNullOrWhiteSpace(ten)) ten = "Tuyến " + n.Id.ToString(CultureInfo.InvariantCulture);
            string vt = n.VietTatHe;
            if (!string.IsNullOrWhiteSpace(vt) && ten.IndexOf(vt, StringComparison.OrdinalIgnoreCase) < 0) ten += "_ " + vt;
            return ten.Trim();
        }

        // ===================== đi một tuyến (trục hoặc nhánh) =====================

        /// <summary>Đi từ <paramref name="dau"/> (vào qua <paramref name="vao"/>) tới hết tuyến; rồi xử lý các nhánh rẽ (khối cấp 2, nhánh con nằm trong khối).</summary>
        void DiTuyen(NutKL dau, CongKL vao, int cap, int khoi, PhanMuc pm, List<NhanhCho> choNgoai, List<DongKL> dauKhoi)
        {
            var dong = new List<DongKL>();
            if (dauKhoi != null) dong.AddRange(dauKhoi);
            var cho = new List<NhanhCho>();
            NutKL cur = dau;
            CongKL v = vao;
            double s = 0;
            // ống tròn cứng mở đầu ở ống mềm (gốc là đầu ống mềm) — cổ tròn ngắn tính trong G3 thì không (G3 cấp thẳng ống mềm, QĐ F.4)
            if (cur.Loai == LoaiNutKL.Ong && cur.HinhOng == HinhCong.Tron && v?.Doi?.Chu.Loai == LoaiNutKL.OngMem && !CoTronTrongG3(cur, out _))
                DemMem(pm, cur, v.Doi.Chu);
            while (cur != null)
            {
                // vào ống qua THÂN (cổ dừng sát mặt ống / tap đi ngược): dải ống thẳng có đầu CỤT → đi lại cả dải từ đầu cụt (hộp B,T,B liền mạch,
                // nhánh 2 nửa cùng cấp — quy-dinh D++; soát 23/11: trước đây nửa kia thành khối cấp 2 không G1, thứ tự hộp / nhánh sai)
                if (cur.Loai == LoaiNutKL.Ong && v != null && v.LaThan && !_daDi.Contains(cur))
                {
                    var dc = DauCutCuaDai(cur);
                    if (dc != null) { cur = dc.Item1; v = dc.Item2; }
                }
                if (!_daDi.Add(cur))
                {
                    BaoKhepVong(cur, dong, pm);
                    break;
                }
                pm.IdTuyen.Add(cur.Id);
                var ra = ChonRa(cur, v, cho, s);
                DongCua(cur, v, ra, dong, cho, pm);
                if (ra != null && v != null) s += v.Goc.Cach(ra.Goc);
                if (ra == null || ra.Doi == null) break;
                var next = ra.Doi.Chu;
                if (next.LaDung)
                {
                    // cổ tròn ngắn tính trong G3 (QĐ D++ ý 5): G3 cấp thẳng ống mềm — không dòng nối, không đếm "ống tròn cắm miệng gió" (soát 23/11 #12)
                    bool trongG3 = _coTrongG3.Contains(cur);
                    if (next.Loai == LoaiNutKL.OngMem && cur.Loai == LoaiNutKL.Ong && cur.HinhOng == HinhCong.Tron) { if (!trongG3) DemMem(pm, cur, next); }
                    // ống tròn cứng cắm THẲNG miệng gió (mô hình không vẽ ống mềm): không tự thêm dòng nối ống mềm — báo để anh quyết (soát 23/11)
                    else if (next.Loai == LoaiNutKL.MiengGio && cur.Loai == LoaiNutKL.Ong && cur.HinhOng == HinhCong.Tron && !trongG3) pm.TronVaoMieng++;
                    break;
                }
                if (_daDi.Contains(next))
                {
                    // rời qua cổ ẢO sang phần đã đi (mạch vòng): vẫn đếm miệng phía này (G1 / G3) trước khi dừng — mỗi ống cổ chỉ đi một lần, nhánh chờ
                    // phía bên kia bị bỏ vì cổ đã đi → không đếm đôi (soát 23/11 chiều #2: trước đây thiếu G3 / G1 phía thứ hai)
                    if (ra.Ao)
                    {
                        var g1 = G1Ao(ra, next, pm);
                        if (g1 != null) dong.Add(g1);
                    }
                    BaoKhepVong(cur, dong, pm);
                    break;
                }
                // cổ nhánh ảo: rời phần tử này sang mặt ống khác (không tap) → G1 L200 giữa 2 dòng (cổ tròn → gom G3)
                if (ra.Ao)
                {
                    var g1 = G1Ao(ra, next, pm);
                    if (g1 != null) dong.Add(g1);
                }
                // 2 phụ kiện tròn nối thẳng nhau → 1 dòng "Nối ống tròn D−5 L100" (quy-dinh F.3)
                if (LaPhuKienTron(cur) && LaPhuKienTron(next))
                {
                    double dk = ra.DuongKinhMm;
                    dong.Add(new DongKL { Ma = "D", K = dk - 5, J = 100, Cap = cap, Khoi = khoi, U = "Nối ống tròn giữa 2 phụ kiện" }.Them(cur.Id).Them(next.Id));
                }
                v = ra.Doi;
                cur = next;
            }
            foreach (var d in dong)
            {
                d.Cap = cap;
                d.Khoi = khoi;
            }
            GopZet(dong);
            int duongDi = ++pm.SoDuongDi;
            foreach (var d in dong) d.DuongDi = duongDi;
            pm.Dong.AddRange(dong);
            // cấp 1 chỉ gọi từ XepMang (trục chính): chốt dòng trục cuối TRƯỚC khi các khối nhánh nối tiếp vào pm.Dong (soát 23/11 #19)
            if (cap == 1) pm.TrucCuoi = pm.Dong.Count - 1;

            // nhánh: lớn trước (bằng nhau → gần gốc trước) hoặc dọc trục
            var thuTu = _tc.NhanhLonTruoc
                ? cho.OrderByDescending(b => Math.Round(b.DienTich)).ThenBy(b => b.ViTri).ThenBy(b => b.ThuTu)
                : cho.OrderBy(b => b.ViTri).ThenBy(b => b.Cong.Doi?.Chu?.Id ?? long.MaxValue).ThenBy(b => b.ThuTu);
            foreach (var b in thuTu.ToList())
            {
                var o = b.Cong.Doi?.Chu;
                if (o == null || _daDi.Contains(o)) continue;
                int k = cap == 1 ? ++pm.SoKhoi : khoi;
                int dongDau = pm.Dong.Count;
                List<DongKL> dk = null;
                if (b.Dau == DauNhanh.TeNhanh) dk = new List<DongKL> { G1Te(b.Cong) };
                else if (b.Dau == DauNhanh.Ao)
                {
                    var g1 = G1Ao(b.Cong, o, pm);
                    if (g1 != null) dk = new List<DongKL> { g1 };
                }
                if (o.LaDung)
                {
                    if (dk != null)
                    {
                        int duongNhanh = ++pm.SoDuongDi;
                        foreach (var d in dk)
                        {
                            d.Cap = 2;
                            d.Khoi = k;
                            d.DuongDi = duongNhanh;
                            pm.Dong.Add(d);
                        }
                    }
                }
                else DiTuyen(o, b.Cong.Doi, 2, k, pm, cho, dk);
                if (cap == 1 && pm.Dong.Count > dongDau)
                    pm.Khoi.Add(new KhoiKL { So = k, Cap = 2, Ten = "Nhánh " + k.ToString(CultureInfo.InvariantCulture) + " · " + TenCo(b.Cong), DongDau = dongDau, DongCuoi = pm.Dong.Count - 1 });
            }
        }

        static string TenCo(CongKL c) => c.Hinh == HinhCong.Tron ? "Ø" + MoTaKL.So(c.DuongKinhMm) : MoTaKL.So(c.RongMm) + "x" + MoTaKL.So(c.CaoMm);

        /// <summary>
        /// Báo MẠCH VÒNG, không bao giờ lặng lẽ: tuyến có dòng → Cần kiểm dòng cuối; tuyến không ra dòng nào (cổ tròn ngắn tính trong G3, chỉ phụ kiện
        /// ống…) → Cần kiểm dòng G3 gom chứa <paramref name="n"/> (U của dòng gom bị ghi lại ở cuối mục, Cần kiểm giữ); không có → thông tin chung
        /// (soát 23/11 chiều #2: trước đây dong rỗng thì mất cảnh báo).
        /// </summary>
        void BaoKhepVong(NutKL n, List<DongKL> dong, PhanMuc pm)
        {
            if (dong.Count > 0)
            {
                dong[dong.Count - 1].ThemCanKiem("Mạng khép vòng tại đây — anh xem");
                return;
            }
            string id = n.Id.ToString(CultureInfo.InvariantCulture);
            var g3 = pm.G3.Values.FirstOrDefault(d => d.Ids.Contains(n.Id));
            if (g3 != null) g3.ThemCanKiem("Mạng khép vòng tại cổ tròn " + id + " — anh xem");
            else _kq.ThongTin.Add("Mạng khép vòng tại phần tử " + id + " (không ra dòng riêng) — anh xem");
        }

        /// <summary>
        /// Dải ống thẳng chứa <paramref name="n"/> (nối đầu – đầu qua mặt bích, cùng cỡ, thẳng hàng, chưa đi): có đầu CỤT (bịt, hoặc hở trong phạm vi)
        /// → (đốt cuối, đầu cụt) để đi lại cả dải từ đó. Hai đầu cụt (hộp bịt 2 đầu) → đầu có toạ độ nhỏ hơn. Không đầu nào cụt (ống chạy 2 phía) → null.
        /// </summary>
        Tuple<NutKL, CongKL> DauCutCuaDai(NutKL n)
        {
            var e = n.Cong.Where(c => !c.LaThan).ToList();
            if (e.Count != 2) return null;
            var mut = e.Select(c => DiDai(n, c)).ToList();
            var cut = mut.Where(m => m.Item3).ToList();
            if (cut.Count == 0) return null;
            if (cut.Count == 1) return Tuple.Create(cut[0].Item1, cut[0].Item2);
            var chon = SoToaDo(cut[0].Item2, cut[1].Item2) <= 0 ? cut[0] : cut[1];
            return Tuple.Create(chon.Item1, chon.Item2);
        }

        /// <summary>Đi dọc dải ống thẳng từ đầu <paramref name="c"/> của <paramref name="n"/> qua mặt bích: (đốt cuối, đầu ngoài cùng, đầu đó cụt?).</summary>
        Tuple<NutKL, CongKL, bool> DiDai(NutKL n, CongKL c)
        {
            var cur = n;
            var ra = c;
            for (int i = 0; i < 10000; i++)
            {
                var doi = ra.Doi;
                if (doi == null) return Tuple.Create(cur, ra, !ra.NgoaiPhamVi);
                if (doi.Chu.Loai == LoaiNutKL.Nap) return Tuple.Create(cur, ra, true);
                if (doi.Chu.Loai != LoaiNutKL.Bich) return Tuple.Create(cur, ra, false);
                var sau = doi.Chu.Cong.FirstOrDefault(k => k != doi);
                if (sau == null) return Tuple.Create(cur, ra, true);
                if (sau.Doi == null) return Tuple.Create(cur, ra, !sau.NgoaiPhamVi);
                var ke = sau.Doi.Chu;
                if (ke.Loai == LoaiNutKL.Nap) return Tuple.Create(cur, ra, true);
                if (ke.Loai != LoaiNutKL.Ong || _daDi.Contains(ke) || ke.HinhOng != cur.HinhOng) return Tuple.Create(cur, ra, false);
                var raKe = ke.Cong.FirstOrDefault(k => !k.LaThan && k != sau.Doi);
                if (raKe == null || !CungCo(ra, raKe) || Math.Abs(raKe.Huong.DonVi().Dot(ra.Huong.DonVi())) < 0.999) return Tuple.Create(cur, ra, false);
                cur = ke;
                ra = raKe;
            }
            return Tuple.Create(cur, ra, false);
        }

        static bool LaPhuKienTron(NutKL n)
            => (n.Loai == LoaiNutKL.Cut || n.Loai == LoaiNutKL.Con || n.Loai == LoaiNutKL.Te || n.Loai == LoaiNutKL.LechTam) && n.Cong.Count > 0 && n.Cong.All(c => c.Hinh == HinhCong.Tron);

        void DemMem(PhanMuc pm, NutKL ong, NutKL mem)
        {
            double dk = ong.DuongKinhMm;
            if (!pm.Mem.TryGetValue(dk, out var d)) pm.Mem[dk] = d = new DongKL { Ma = "D", K = dk - 5, J = 100, N = 0, Gom = true, Cap = 1 };
            d.N += 1;
            d.Them(ong.Id).Them(mem.Id);
        }

        /// <summary>
        /// Đầu ra đi tiếp của phần tử; các đầu còn lại thành NHÁNH chờ (vị trí dọc tuyến, tiết diện). Ống: đi qua đầu cuối đối diện, tap trên thân là
        /// nhánh. Phụ kiện: đầu ra LỚN nhất (bằng nhau → thẳng nhất), đầu tới phần tử đã đi thì bỏ.
        /// </summary>
        CongKL ChonRa(NutKL n, CongKL v, List<NhanhCho> cho, double s)
        {
            var ra0 = n.Cong.Where(c => c != v).ToList();
            CongKL ra;
            if (n.Loai == LoaiNutKL.Ong)
            {
                var cuoi = ra0.Where(c => !c.LaThan).ToList();
                if (v != null && v.LaThan)
                {
                    // vào ống từ thân (đi ngược qua tap / cổ ảo): đi về đầu lớn hơn, đầu kia là nhánh — đầu kia là cổ dừng sát mặt ống (ảo) thì nhánh
                    // vẫn mở bằng G1 L200: số dòng G1 = số miệng ống cổ đã trừ (soát 23/11 #13)
                    ra = cuoi.OrderByDescending(c => c.Doi != null && !_daDi.Contains(c.Doi.Chu) ? 1 : 0).ThenByDescending(c => Math.Round(c.DienTich)).ThenBy(c => c.So).FirstOrDefault();
                    foreach (var c in cuoi.Where(c => c != ra && c.Doi != null))
                        cho.Add(new NhanhCho { Cong = c, ViTri = s, DienTich = c.DienTich, Dau = c.Ao ? DauNhanh.Ao : DauNhanh.KhongDau, ThuTu = _thuTu++ });
                }
                else ra = cuoi.FirstOrDefault();
                var goc = v ?? ra;
                var truc = ra != null && goc != null && ra != goc ? (ra.Goc - goc.Goc).DonVi() : Diem3.O;
                foreach (var c in ra0.Where(c => c.LaThan && c.Doi != null && c != ra).OrderBy(c => goc == null ? 0 : (c.Goc - goc.Goc).Dot(truc)))
                    cho.Add(new NhanhCho
                    {
                        Cong = c, ViTri = s + (goc == null ? 0 : Math.Abs((c.Goc - goc.Goc).Dot(truc))), DienTich = c.DienTich,
                        Dau = c.Ao ? DauNhanh.Ao : DauNhanh.TapThat, ThuTu = _thuTu++,
                    });
                return ra;
            }
            var ung = ra0.Where(c => c.Doi == null || !_daDi.Contains(c.Doi.Chu)).ToList();
            if (ung.Count == 0) return ra0.OrderByDescending(c => c.DienTich).FirstOrDefault();
            Diem3 dongVao = v != null ? -v.Huong : Diem3.O;
            ra = ung.OrderByDescending(c => c.Doi != null ? 1 : 0)
                .ThenByDescending(c => Math.Round(c.DienTich / 100))   // bằng nhau trong 100 mm² → thẳng nhất
                .ThenByDescending(c => c.Huong.Dot(dongVao)).ThenBy(c => c.So).First();
            foreach (var c in ung.Where(c => c != ra && c.Doi != null))
            {
                var dau = n.Loai == LoaiNutKL.Te || n.Loai == LoaiNutKL.Thap ? (LaNhanhTe(n, c) ? DauNhanh.TeNhanh : DauNhanh.KhongDau) : DauNhanh.KhongDau;
                cho.Add(new NhanhCho { Cong = c, ViTri = s + (v == null ? 0 : v.Goc.Cach(c.Goc) / 2), DienTich = c.DienTich, Dau = dau, ThuTu = _thuTu++ });
            }
            return ra;
        }

        /// <summary>Đầu nối là NHÁNH của tê / thập (không thuộc cặp đầu thẳng hàng đối nhau nhất).</summary>
        static bool LaNhanhTe(NutKL te, CongKL c)
        {
            var chay = CapChay(te);
            return chay != null && c != chay.Item1 && c != chay.Item2;
        }

        /// <summary>Cặp đầu "chạy thẳng" của tê / thập: 2 đầu hướng ngược nhau nhất.</summary>
        static Tuple<CongKL, CongKL> CapChay(NutKL te)
        {
            Tuple<CongKL, CongKL> tot = null;
            double min = 2;
            for (int i = 0; i < te.Cong.Count; i++)
                for (int j = i + 1; j < te.Cong.Count; j++)
                {
                    double d = te.Cong[i].Huong.Dot(te.Cong[j].Huong);
                    if (d < min) { min = d; tot = Tuple.Create(te.Cong[i], te.Cong[j]); }
                }
            return min < -0.9 ? tot : null;
        }

        static DongKL Moi(string ma, NutKL n) => new DongKL { Ma = ma, R = n.LopBoc, NguonLoai = n.Loai }.Them(n.Id);

        static bool CungCo(CongKL a, CongKL b)
        {
            if (a.Hinh != b.Hinh) return false;
            if (a.Hinh == HinhCong.Tron) return Math.Abs(a.DuongKinhMm - b.DuongKinhMm) <= 1;
            return Math.Abs(Math.Min(a.RongMm, a.CaoMm) - Math.Min(b.RongMm, b.CaoMm)) <= 1 && Math.Abs(Math.Max(a.RongMm, a.CaoMm) - Math.Max(b.RongMm, b.CaoMm)) <= 1;
        }

        /// <summary>
        /// 2 đầu cùng cỡ VÀ cùng hướng theo khung chiều đi của <paramref name="v"/>: chữ nhật so ngang với ngang, cao với cao (<see cref="CungCo"/> chỉ
        /// so cạnh nhỏ / cạnh lớn — 600x300 → 300x600 vẫn "cùng cỡ"). Family đặt hệ trục đầu ra xoay 90° mà cỡ thật không đổi vẫn là cùng cỡ.
        /// </summary>
        static bool CungCoTheoKhung(CongKL v, CongKL ra)
        {
            if (!CungCo(v, ra)) return false;
            if (v.Hinh != HinhCong.ChuNhat) return true;
            LuatKL.Khung((-v.Huong).DonVi(), v.TrucRong, out var len, out _);
            LuatKL.CoTheoKhung(v, len, out double ng1, out double ca1);
            LuatKL.CoTheoKhung(ra, len, out double ng2, out double ca2);
            return Math.Abs(ng1 - ng2) <= 1 && Math.Abs(ca1 - ca2) <= 1;
        }

        static double R0(double x) => Math.Round(x, MidpointRounding.AwayFromZero);

        // ===================== dòng của từng loại phần tử =====================

        void DongCua(NutKL n, CongKL v, CongKL ra, List<DongKL> dong, List<NhanhCho> cho, PhanMuc pm)
        {
            switch (n.Loai)
            {
                case LoaiNutKL.Ong: DongOng(n, v, ra, dong, pm); return;
                case LoaiNutKL.Bich:
                case LoaiNutKL.Nap:
                case LoaiNutKL.PhuKienOng:
                    return;
                case LoaiNutKL.Cut: DongCut(n, v, ra, dong); return;
                case LoaiNutKL.Con: DongCon(n, v, ra, dong); return;
                case LoaiNutKL.LechTam: DongLech(n, v, ra, dong); return;
                case LoaiNutKL.Tap: DongTap(n, v, ra, dong, pm); return;
                case LoaiNutKL.Te:
                case LoaiNutKL.Thap: DongTe(n, v, ra, dong, cho); return;
                case LoaiNutKL.Chac: DongChac(n, v, ra, dong); return;
                default:
                    dong.Add(Moi("?", n).CanKiemThem("Phụ kiện chưa nhận diện: " + n.Ho + " : " + n.Kieu + " — anh xem"));
                    return;
            }
        }

        /// <summary>Các đầu cuối của ống nối ẢO (cổ dừng sát mặt ống / hộp) — mỗi đầu là một miệng G1 (chữ nhật) / G3 (tròn).</summary>
        static List<CongKL> DauAo(NutKL n) => n.Cong.Where(c => !c.LaThan && c.Ao).ToList();

        /// <summary>
        /// Ống cổ TRÒN dừng sát mặt ống ngắn hơn miệng G3 (+10): tính TRONG G3, không ra dòng ống tròn (QĐ D++ ý 5: ống mềm cắm thẳng mặt ống qua
        /// cổ tròn ngắn, không khối gót vuông tròn, vẫn là 1 G3). <paramref name="con"/> = dài Revit − phần lấn − mỗi miệng G3 (không đầu ảo: = dài).
        /// </summary>
        bool CoTronTrongG3(NutKL n, out double con)
        {
            con = 0;
            if (n.Loai != LoaiNutKL.Ong || n.HinhOng != HinhCong.Tron) return false;
            var cuoi = n.Cong.Where(c => !c.LaThan).ToList();
            double L = cuoi.Count >= 2 ? cuoi[0].Goc.Cach(cuoi[1].Goc) : 0;
            var aoDs = DauAo(n);
            con = L - aoDs.Sum(c => c.LanMm) - aoDs.Count * _tc.JG3Mm;
            return aoDs.Count > 0 && con <= 10;
        }

        /// <summary>
        /// Ghi chú trừ miệng của ống cổ dừng sát mặt ống: "trừ 200 miệng G1 (ống Revit 1110)"; vẽ lấn → "Ống Revit 1210 vẽ lấn 100 vào hộp: tính từ
        /// mặt hộp 1110, trừ 200 miệng G1"; 2 đầu cổ → "trừ 2×200 miệng G1 (2 đầu cổ dừng sát mặt ống / hộp, ống Revit 1000)".
        /// </summary>
        static string GhiTruMieng(double L, List<CongKL> aoDs, double mieng, string ma)
        {
            double lan = aoDs.Sum(c => c.LanMm);
            string tru = (aoDs.Count > 1 ? aoDs.Count + "×" : "") + MoTaKL.So(mieng) + " miệng " + ma;
            if (lan > 0.5)
                return "Ống Revit " + R0(L) + " vẽ lấn " + string.Join(" + ", aoDs.Where(c => c.LanMm > 0.5).Select(c => MoTaKL.So(R0(c.LanMm))))
                       + " vào hộp: tính từ mặt hộp " + R0(L - lan) + ", trừ " + tru;
            return "trừ " + tru + " (" + (aoDs.Count > 1 ? aoDs.Count + " đầu cổ dừng sát mặt ống / hộp, " : "") + "ống Revit " + R0(L) + ")";
        }

        void DongOng(NutKL n, CongKL v, CongKL ra, List<DongKL> dong, PhanMuc pm)
        {
            var cuoi = n.Cong.Where(c => !c.LaThan).ToList();
            double L = cuoi.Count >= 2 ? cuoi[0].Goc.Cach(cuoi[1].Goc) : 0;
            int soNap = cuoi.Count(c => c.Doi?.Chu.Loai == LoaiNutKL.Nap);
            // MỌI đầu cổ ảo (ống có cả 2 đầu dừng sát mặt hộp → 2 dòng G1 / G3 → trừ 2 miệng; soát 23/11 #13: trước đây chỉ trừ đầu thứ nhất)
            var aoDs = cuoi.Where(c => c.Ao).ToList();
            double lanTong = aoDs.Sum(c => c.LanMm);
            if (n.HinhOng == HinhCong.Tron)
            {
                // cổ tròn dừng sát mặt ống → G3 L150 mỗi miệng: ngắn hơn miệng G3 thì tính TRONG G3 (Id ống cổ đã ở dòng G3 gom); dài hơn thì trừ 150
                // mỗi miệng như cổ chữ nhật trừ 200 miệng G1 (soát 23/11 #12: trước đây ra thêm dòng ống tròn + nối ống mềm, J không trừ G3)
                if (CoTronTrongG3(n, out double con))
                {
                    _coTrongG3.Add(n);
                    pm.CoTronNgan.Add(n.Id);
                    return;
                }
                var d = Moi("D", n);
                d.K = n.DuongKinhMm;
                d.DaiThatMm = L;
                if (aoDs.Count > 0)
                {
                    d.J = LuatKL.LamTronJ(con);
                    d.SoMiengAo = aoDs.Count;
                    d.ThemGhiChu("cổ tròn dừng sát mặt ống: " + GhiTruMieng(L, aoDs, _tc.JG3Mm, "G3"));
                    if (con < _tc.OngNganMm) d.ThemCanKiem("Ống cổ tròn sau G3 còn " + R0(con) + " mm");
                }
                else d.J = LuatKL.JDot(L, _tc.DaiDotOngTron, _tc.MocChuan);
                if (L > _tc.DaiDotOngTron + 10.5) d.ThemCanKiem("Ống tròn dài " + R0(L) + " mm (> " + _tc.DaiDotOngTron + ") chưa chia");
                if (L < _tc.OngNganMm) d.ThemCanKiem("Đoạn ống ngắn " + R0(L) + " mm");
                if (soNap > 0) d.ThemGhiChu("bịt đầu");
                dong.Add(d);
                return;
            }
            if (n.HinhOng == HinhCong.Oval)
            {
                dong.Add(Moi("?", n).CanKiemThem("Ống oval — mẫu KL chưa có mã, anh xem"));
                return;
            }
            // Count the real end only after virtual taps have been resolved.
            int ho = cuoi.Count==2 ? cuoi.Count(c=>c.HoVatLy==true && c.Doi==null && !c.NgoaiPhamVi && !c.Ao) : 0;
            soNap += cuoi.Count(c=>c.NapNgoaiPhamVi && c.Doi==null);
            int soBit=ho+soNap;
            var t = Moi(soBit > 0 ? "B" : "T", n);
            t.D = n.RongMm;
            t.E = n.CaoMm;
            t.DaiThatMm = L;
            t.CoTap = n.Cong.Any(c => c.LaThan && c.Doi != null);
            double? lMax = _tc.DaiDotTheoCanh?.Invoke(Math.Max(n.RongMm, n.CaoMm));
            // mỗi đầu cổ ảo một miệng G1 L200 (+ phần vẽ lấn vào hộp): G1 + ống + G1 = đúng khe thật giữa 2 mặt hộp
            double tru = aoDs.Count * _tc.JTapAoMm + lanTong;
            if (aoDs.Count > 0)
            {
                t.J = LuatKL.LamTronJ(L - tru);
                t.SoMiengAo = aoDs.Count;
                t.ThemGhiChu(GhiTruMieng(L, aoDs, _tc.JTapAoMm, "G1"));
                if (L - tru < _tc.OngNganMm) t.ThemCanKiem("Ống cổ sau khi trừ miệng G1 còn " + R0(L - tru) + " mm");
            }
            else t.J = LuatKL.JDot(L + n.BuMatBichMm, lMax, _tc.MocChuan);
            if (soNap == 1) t.ThemGhiChu("bịt đầu (endcap)");
            if (ho>0) t.ThemGhiChu("Bịt cuối ống (đầu tự do)");
            if (soBit >= 2) t.ThemCanKiem("Ống bịt 2 đầu — công thức chỉ cộng 1 mặt bịt, anh xem");
            double daiKiem = aoDs.Count == 0 ? L + n.BuMatBichMm : L;
            if (lMax != null && daiKiem > lMax.Value + 10.5)
                t.ThemCanKiem("Ống dài " + R0(daiKiem) + " mm chưa chia đốt (đốt " + lMax.Value + ")");
            if (L < _tc.OngNganMm) t.ThemCanKiem(BaoOngNgan(L));
            if (v != null && v.Doi != null && !v.Doi.Ao && v.Doi.Hinh == HinhCong.ChuNhat && !CungCo(v, v.Doi) && v.Doi.Chu.Loai != LoaiNutKL.Tap)
                t.ThemCanKiem("Nối thẳng ống khác cỡ (thiếu côn)");
            // QĐ G.2: VCD / FD ngay sau gót giày lắp THẲNG vào gót — đoạn ống ngắn Revit vẽ giữa tap, nhánh tê (G1Te) hoặc cổ ảo G1 và van KHÔNG
            // tính, kể cả vẽ 130/140 (anh xoá STT 58/68 ngày 18/10 vì lý do này; soát 23/11; nhánh tê #17). Id đoạn ống gắn vào dòng G1 để bấm vẫn tới.
            var sauOng = ra?.Doi?.Chu;
            double lGot = aoDs.Count > 0 ? L - tru : L;
            var dongGot = dong.Count > 0 ? dong[dong.Count - 1] : null;
            var truoc = v?.Doi?.Chu;
            // chỉ khi vào đoạn ống qua ĐẦU CUỐI của chính nó (tap xuôi, nhánh tê, cổ ảo): vào qua THÂN là đang ở ống chủ (cổ ảo / tap đi ngược vào
            // ống chủ ≤ 160 đứng trước VCD) — ống chủ không phải đoạn giữa gót và van, vẫn ra dòng (soát 23/11 chiều #1: trước đây vế "v.Ao" nhận cả
            // đầu nối ảo trên thân ống chủ → mất dòng ống chủ, G1 ghi "bỏ đoạn ống" lặng lẽ)
            bool tuGot = v != null && !v.LaThan && dongGot != null && dongGot.Ma == "G1" && (
                truoc != null && dongGot.Ids.Contains(truoc.Id)
                    && (truoc.Loai == LoaiNutKL.Tap || (truoc.Loai == LoaiNutKL.Te || truoc.Loai == LoaiNutKL.Thap) && LaNhanhTe(truoc, v.Doi))
                || v.Ao && dongGot.Ids.Contains(n.Id));
            if (tuGot && sauOng != null && sauOng.Loai == LoaiNutKL.PhuKienOng && LaVanGio(sauOng) && lGot <= DoanGotVanToiDaMm)
            {
                dongGot.Them(n.Id);
                dongGot.ThemGhiChu("van lắp thẳng gót — bỏ đoạn ống Revit L" + MoTaKL.So(R0(lGot)) + " (QĐ G.2)");
                return;
            }
            dong.Add(t);
        }

        /// <summary>Đoạn ống Revit dài tối đa giữa gót giày và van (VCD / FD) coi là "lắp thẳng gót" (QĐ G.2: vẽ 130/140 vẫn không tính).</summary>
        const double DoanGotVanToiDaMm = 160;

        static readonly Regex RxTachTu = new Regex(@"[^\p{L}\p{N}]+", RegexOptions.CultureInvariant);

        /// <summary>Van gió điều chỉnh / chặn lửa (VCD, FD, damper, van gió…) theo tên họ / kiểu — không gồm tiêu âm, nối mềm.</summary>
        static bool LaVanGio(NutKL n)
        {
            string s = ((n.Ho ?? "") + " " + (n.Kieu ?? "")).ToLowerInvariant();
            if (s.Contains("damper") || s.Contains("van gió") || s.Contains("van gio") || s.Contains("van chặn lửa") || s.Contains("van ngăn cháy")) return true;
            var tu = RxTachTu.Split(s);
            return tu.Contains("vcd") || tu.Contains("fd") || tu.Contains("mfd") || tu.Contains("fsd");
        }

        void DongCut(NutKL n, CongKL v, CongKL ra, List<DongKL> dong)
        {
            if (v == null || ra == null) { dong.Add(Moi("?", n).CanKiemThem("Cút thiếu đầu nối — anh xem")); return; }
            Diem3 dongVao = -v.Huong, dongRa = ra.Huong;
            double goc = R0(LuatKL.GocUon(dongVao, dongRa));
            if (v.Hinh == HinhCong.Tron)
            {
                var d = Moi("D1", n);
                d.D = v.DuongKinhMm - 5;
                d.K = 100;
                d.L = goc;
                GhiHinh(d, v, ra, goc, Diem3.O);
                dong.Add(d);
                return;
            }
            var mat = v.Huong.Cross(ra.Huong).DonVi();
            bool rongVuong = Math.Abs(v.TrucRong.DonVi().Dot(mat)) > 0.7;
            double din = rongVuong ? v.CaoMm : v.RongMm, eo = rongVuong ? v.RongMm : v.CaoMm;
            double rTam = LuatKL.BanKinhTam(v.Goc, v.Huong, ra.Goc, ra.Huong);
            double k = R0(rTam - din / 2);
            bool vuong = k <= 5 || TenCoVuong(n);
            bool thu = ra.Hinh == HinhCong.ChuNhat && !CungCo(v, ra);
            double fRa = 0, gRa = 0;
            if (ra.Hinh == HinhCong.ChuNhat)
            {
                bool rv2 = Math.Abs(ra.TrucRong.DonVi().Dot(mat)) > 0.7;
                fRa = rv2 ? ra.CaoMm : ra.RongMm;
                gRa = rv2 ? ra.RongMm : ra.CaoMm;
            }
            if (vuong)
            {
                var c1 = Moi("C1", n);
                c1.D = din; c1.E = eo; c1.F = ra.Hinh == HinhCong.ChuNhat ? fRa : din; c1.G = ra.Hinh == HinhCong.ChuNhat ? gRa : eo; c1.L = goc;
                c1.H = c1.I = 0;
                if (LuatKL.TiepTuyenCut(v.Goc, v.Huong, ra.Goc, ra.Huong, out double t1, out double t2, out double theta))
                {
                    // R của C1 là cổ thẳng từ mặt bích tới góc trong, đo riêng từng đầu.
                    double w1 = c1.D.Value / 2, w2 = c1.F.Value / 2;
                    double sin = Math.Sin(theta), cos = Math.Cos(theta);
                    c1.H = Math.Max(0, R0(t1 - (w2 + cos * w1) / sin));
                    c1.I = Math.Max(0, R0(t2 - (w1 + cos * w2) / sin));
                }
                c1.T = LuatKL.DongTam;
                if (thu) c1.ThemCanKiem("Co vuông 2 đầu khác cỡ — anh xem kiểu lệch");
                GhiHinh(c1, v, ra, goc, mat);
                dong.Add(c1);
                return;
            }
            int so = Math.Abs(goc - 90) < 0.5 && din >= LuatKL.Cut90TachMm ? 2 : 1;
            for (int i = 0; i < so; i++)
            {
                var c = Moi("C", n);
                c.D = din; c.E = eo; c.K = Math.Max(0, k); c.L = so == 2 ? 45 : goc;
                if (k < 0) c.ThemCanKiem("Bán kính trong đo ra < 0 — anh xem cút");
                if (thu) { c.F = fRa; c.G = gRa; c.T = LuatKL.DongTam; c.ThemCanKiem("Cút thu — anh xem kiểu lệch"); }
                if (so == 2 && i == 0) c.U = "Cút 90 W" + MoTaKL.So(din) + " ≥" + MoTaKL.So(LuatKL.Cut90TachMm) + " tách 2 cút 45";
                if (so == 1) GhiHinh(c, v, ra, goc, mat);
                dong.Add(c);
            }
        }

        /// <summary>
        /// Tên họ / kiểu nói rõ co vuông: "miter", "square bend", "co vuông", "cút vuông" — KHÔNG lấy chữ "vuông" trơn / "square" ("góc vuông"
        /// = 90°, "Square Throat" vẫn có bán kính) (soát 23/11: trước đây cút bán kính tên có "vuông" bị ép thành C1).
        /// </summary>
        static bool TenCoVuong(NutKL n)
        {
            string s = ((n.Ho ?? "") + " " + (n.Kieu ?? "")).ToLowerInvariant();
            if (s.Contains("miter") || s.Contains("square bend")) return true;
            return (s.Contains("co vuông") || s.Contains("cút vuông")) && !s.Contains("vuông góc");
        }

        static bool TenCo(NutKL n, params string[] chu)
        {
            string s = ((n.Ho ?? "") + " " + (n.Kieu ?? "")).ToLowerInvariant();
            return chu.Any(c => s.Contains(c));
        }

        static void GhiHinh(DongKL d, CongKL v, CongKL ra, double goc, Diem3 mat)
        {
            d.VaoGoc = v.Goc;
            d.VaoDong = (-v.Huong).DonVi();
            d.RaGoc = ra.Goc;
            d.RaHuong = ra.Huong.DonVi();
            d.PhapMatUon = mat;
            d.GocDo = goc;
        }

        void DongCon(NutKL n, CongKL v, CongKL ra, List<DongKL> dong)
        {
            if (v == null || ra == null) { dong.Add(Moi("?", n).CanKiemThem("Côn thiếu đầu nối — anh xem")); return; }
            // cùng cỡ THEO KHUNG chiều đi (ngang ≈ ngang, cao ≈ cao): côn xoay hướng 600x300 → 300x600 là côn G, không phải Zét / ống thẳng
            // (soát 23/11 #16 — quy-dinh B.6: xét kích thước trước rồi mới kết luận côn hay Z)
            if (CungCoTheoKhung(v, ra)) { DongLech(n, v, ra, dong); return; }
            var f = (-v.Huong).DonVi();
            double j = LuatKL.LamTronJ(Math.Abs((ra.Goc - v.Goc).Dot(f)));
            if (v.Hinh == HinhCong.ChuNhat && ra.Hinh == HinhCong.ChuNhat)
            {
                LuatKL.Khung(f, v.TrucRong, out var len, out var phai);
                LuatKL.CoTheoKhung(v, len, out double ng1, out double ca1);
                LuatKL.CoTheoKhung(ra, len, out double ng2, out double ca2);
                var g = Moi("G", n);
                g.D = ng1; g.E = ca1; g.F = ng2; g.G = ca2; g.J = j;
                g.T = LuatKL.KieuLech(v.Goc, ng1, ca1, ra.Goc, ng2, ca2, len, phai, out bool lechKhac, out double lechTam);
                if (lechKhac) g.ThemCanKiem("Côn lệch tim theo phương không đổi cỡ — anh xem");
                if (lechTam > 0) g.ThemCanKiem("Côn lệch tâm E" + MoTaKL.So(R0(lechTam)) + " (không đồng tâm, không bằng mép) — côn + Z, anh xem");
                if (Math.Abs(f.Z) > 0.9 && g.T != LuatKL.DongTam) g.ThemCanKiem("Côn ống đứng: Đỉnh / Đáy tính theo cạnh H, Phải / Trái theo cạnh W — anh xem");
                if (ng2 * ca2 > ng1 * ca1 + 1) g.ThemGhiChu("côn mở");
                dong.Add(g);
                return;
            }
            if (v.Hinh != ra.Hinh && (v.Hinh == HinhCong.Tron || ra.Hinh == HinhCong.Tron) && (v.Hinh == HinhCong.ChuNhat || ra.Hinh == HinhCong.ChuNhat))
            {
                var cn = v.Hinh == HinhCong.ChuNhat ? v : ra;
                var tr = v.Hinh == HinhCong.Tron ? v : ra;
                LuatKL.Khung(f, cn.TrucRong, out var len, out _);
                LuatKL.CoTheoKhung(cn, len, out double ng, out double ca);
                var g2 = Moi("G2", n);
                g2.D = ng; g2.E = ca; g2.K = tr.DuongKinhMm - 5; g2.J = n.DaiThanConMm ?? j;
                if (v.Hinh == HinhCong.Tron) g2.ThemGhiChu("chiều tròn → vuông");
                dong.Add(g2);
                return;
            }
            if (v.Hinh == HinhCong.Tron && ra.Hinh == HinhCong.Tron)
            {
                var d2 = Moi("D2", n);
                d2.K = Math.Max(v.DuongKinhMm, ra.DuongKinhMm);
                d2.L = Math.Min(v.DuongKinhMm, ra.DuongKinhMm);
                d2.J = j;
                dong.Add(d2);
                return;
            }
            dong.Add(Moi("?", n).CanKiemThem("Côn oval — mẫu KL chưa có mã"));
        }

        /// <summary>
        /// Khúc lệch (phụ kiện Offset, hoặc côn 2 đầu cùng cỡ): lệch 0 → ống thẳng; E &lt; 500 → Zét (tròn: D4); E ≥ 500 → 2 cút 45 + ống bù nghiêng
        /// s = (E − 2R(1 − cos45)) / sin45, R tâm = cạnh trong mặt lệch (tròn: Ø), ống bù làm tròn XUỐNG chục — ống bù tự tính: Cần kiểm.
        /// </summary>
        void DongLech(NutKL n, CongKL v, CongKL ra, List<DongKL> dong)
        {
            if (v == null || ra == null) { dong.Add(Moi("?", n).CanKiemThem("Khúc lệch thiếu đầu nối — anh xem")); return; }
            var f = (-v.Huong).DonVi();
            var d = ra.Goc - v.Goc;
            double doc = Math.Abs(d.Dot(f));
            var vg = d.VuongGoc(f);
            double e = vg.Dai;
            bool tron = v.Hinh == HinhCong.Tron;
            if (e < 1)
            {
                var t = Moi(tron ? "D" : "T", n);
                if (tron) t.K = v.DuongKinhMm; else { t.D = v.RongMm; t.E = v.CaoMm; }
                t.J = LuatKL.LamTronJ(doc);
                t.ThemGhiChu("khúc nối thẳng (phụ kiện 2 đầu cùng cỡ)");
                dong.Add(t);
                return;
            }
            var mat = f.Cross(vg.DonVi()).DonVi();
            bool rongVuong = Math.Abs(v.TrucRong.DonVi().Dot(mat)) > 0.7;
            double din = tron ? v.DuongKinhMm : rongVuong ? v.CaoMm : v.RongMm, eo = tron ? v.DuongKinhMm : rongVuong ? v.RongMm : v.CaoMm;
            if (e < LuatKL.ZetToiDaMm)
            {
                var z = Moi(tron ? "D4" : "Z", n);
                if (tron) { z.K = v.DuongKinhMm; } else { z.D = din; z.E = eo; }
                z.J = LuatKL.LamTronJ(doc);
                z.L = LuatKL.LamTronJ(e);
                if (e < 60) z.ThemCanKiem("Lệch E" + R0(e) + " < 60 — sai số mô hình?");
                dong.Add(z);
                return;
            }
            double rT = din, s = LuatKL.OngBu45(e, rT);
            string ghi = "Ống bù nghiêng s = (E - 2R(1-cos45))/sin45, R = " + MoTaKL.So(rT) + ", E" + MoTaKL.So(R0(e));
            for (int i = 0; i < 2; i++)
            {
                if (tron)
                {
                    var c = Moi("D1", n);
                    c.D = v.DuongKinhMm - 5; c.K = 100; c.L = 45;
                    dong.Add(c);
                }
                else
                {
                    var c = Moi("C", n);
                    c.D = din; c.E = eo; c.K = R0(rT - din / 2); c.L = 45;
                    if (i == 0) c.U = "Khúc lệch E" + MoTaKL.So(R0(e)) + " (≥ " + MoTaKL.So(LuatKL.ZetToiDaMm) + "): 2 cút 45 + ống bù";
                    dong.Add(c);
                }
                if (i == 0)
                {
                    var b = Moi(tron ? "D" : "T", n);
                    if (tron) b.K = v.DuongKinhMm; else { b.D = v.RongMm; b.E = v.CaoMm; }
                    b.J = LuatKL.XuongChuc(s);
                    b.U = ghi;
                    b.ThemCanKiem("Ống bù tự tính (khúc lệch E" + MoTaKL.So(R0(e)) + " vẽ bằng 1 phụ kiện)");
                    dong.Add(b);
                }
            }
            // quy-dinh E.4: phần MẶT BẰNG còn dư (dài khúc lệch − hình chiếu 2 cút 45 + bù) thành đoạn thẳng riêng (soát 23/11: trước đây bỏ mất)
            double chieu = 2 * rT * Math.Sin(Math.PI / 4) + s * Math.Cos(Math.PI / 4), du = doc - chieu;
            if (du > 10)
            {
                var t = Moi(tron ? "D" : "T", n);
                if (tron) t.K = v.DuongKinhMm; else { t.D = v.RongMm; t.E = v.CaoMm; }
                t.J = LuatKL.LamTronJ(du);
                t.U = "Phần mặt bằng còn dư của khúc lệch (dài " + MoTaKL.So(R0(doc)) + " − hình chiếu 2 cút 45 + bù " + MoTaKL.So(R0(chieu)) + ")";
                dong.Add(t);
            }
            else if (du < -10)
                dong[dong.Count - 1].ThemCanKiem("Khúc lệch dài " + MoTaKL.So(R0(doc)) + " < hình chiếu 2 cút 45 + bù " + MoTaKL.So(R0(chieu)) + " — anh xem");
        }

        /// <summary>Chân rẽ (tap): chữ nhật trên ống chữ nhật → G1 (miệng = cạnh song song trục ống chính + 200); tròn trên ống chữ nhật → gom G3 cuối mục.</summary>
        void DongTap(NutKL n, CongKL v, CongKL ra, List<DongKL> dong, PhanMuc pm)
        {
            if (v == null || ra == null) { dong.Add(Moi("?", n).CanKiemThem("Chân rẽ thiếu đầu nối — anh xem")); return; }
            CongKL chinh = v, nhanh = ra;
            bool nguoc = false;
            if (!(v.Doi?.LaThan == true || v.HinhOngChinh.HasValue) && (ra.Doi?.LaThan == true || ra.HinhOngChinh.HasValue))
            {
                chinh = ra;
                nhanh = v;
                nguoc = true;
            }
            var host = chinh.Doi?.Chu;
            var e = host?.Cong.Where(c => !c.LaThan).Take(2).ToList();
            Diem3 truc = e != null && e.Count == 2 ? (e[1].Goc - e[0].Goc).DonVi() : nhanh.Huong.Cross(nhanh.TrucRong).DonVi();
            var hinhHost = chinh.HinhOngChinh ?? (chinh.Doi?.LaThan == true ? host.HinhOng : (HinhCong?)null);
            if (!hinhHost.HasValue || hinhHost == HinhCong.Oval)
            {
                dong.Add(Moi("?", n).CanKiemThem(hinhHost == HinhCong.Oval
                    ? "Chân rẽ trên ống oval — mẫu KL chưa có mã"
                    : "Chân rẽ chưa xác định được ống chính — kiểm tra kết nối"));
                return;
            }
            bool hostTron = hinhHost == HinhCong.Tron;
            double co = Math.Abs((nhanh.Goc - chinh.Goc).Dot(nhanh.Huong.DonVi()));
            if (!hostTron && nhanh.Hinh == HinhCong.ChuNhat)
            {
                var g1 = Moi("G1", n);
                bool rongDoc = Math.Abs(nhanh.TrucRong.DonVi().Dot(truc)) > 0.7;
                double fF = rongDoc ? nhanh.RongMm : nhanh.CaoMm, gG = rongDoc ? nhanh.CaoMm : nhanh.RongMm;
                g1.F = fF; g1.G = gG; g1.D = fF + _tc.MiengG1Mm; g1.E = gG;
                g1.J = LuatKL.JTap(co, out string ghi, out string ck);
                g1.ThemGhiChu(ghi);
                g1.ThemCanKiem(ck);
                if (nguoc) g1.ThemCanKiem("Đi ngược qua chân rẽ (gốc nằm phía nhánh) — anh xem");
                if (n.Cong.Any(c => c.TapRoi)) g1.ThemCanKiem("Tap chưa nối vào ống (nằm sát mặt ống) — anh xem nối lại");
                dong.Add(g1);
                return;
            }
            if (!hostTron && nhanh.Hinh == HinhCong.Tron)
            {
                DemG3(pm, nhanh.DuongKinhMm, n.Id, n.LopBoc);
                if (n.Cong.Any(c => c.TapRoi)) _kq.ThongTin.Add("Spud " + n.Id.ToString(CultureInfo.InvariantCulture) + " chưa nối vào ống (nằm sát mặt ống) — đã gom G3, anh xem nối lại");
                return;
            }
            if (hostTron && nhanh.Hinh == HinhCong.Tron)
            {
                var d3 = Moi("D3", n);
                d3.K = chinh.DuongKinhOngChinhMm > 0 ? chinh.DuongKinhOngChinhMm : host?.DuongKinhMm ?? 0;
                d3.L = nhanh.DuongKinhMm;
                d3.J = LuatKL.JTap(co, out string ghi, out _);
                d3.ThemGhiChu(ghi);
                d3.ThemCanKiem("Chân rẽ tròn trên ống tròn — chưa có luật bốc, anh xem");
                dong.Add(d3);
                return;
            }
            dong.Add(Moi("?", n).CanKiemThem("Chân rẽ chữ nhật trên ống tròn — mẫu KL chưa có mã"));
        }

        void DemG3(PhanMuc pm, double dk, long id, string lopBoc)
        {
            string khoa = dk.ToString("R", CultureInfo.InvariantCulture) + "|" + (lopBoc ?? "");
            if (!pm.G3.TryGetValue(khoa, out var d))
                pm.G3[khoa] = d = new DongKL { Ma = "G3", D = dk + _tc.MiengG3Mm, E = dk, K = dk - 5, J = _tc.JG3Mm, N = 0, Gom = true, Cap = 1, R = lopBoc };
            d.N += 1;
            d.Them(id);
        }

        /// <summary>
        /// Tê / chữ thập trên tuyến: thân chạy thẳng = 1 dòng ống thẳng (T; 2 đầu khác cỡ → G); nhánh tê thành khối nhánh mở bằng G1 (lúc xử lý nhánh).
        /// Đi vào tê từ NHÁNH (chia 2 ngả) → chạc ba CB + Cần kiểm; tuyến rẽ theo nhánh tê → G1 tại chỗ + Cần kiểm.
        /// </summary>
        void DongTe(NutKL n, CongKL v, CongKL ra, List<DongKL> dong, List<NhanhCho> cho)
        {
            var chay = CapChay(n);
            if (v == null || ra == null || chay == null) { dong.Add(Moi("?", n).CanKiemThem("Tê / chữ thập không rõ đầu chạy — anh xem")); return; }
            bool vaoChay = v == chay.Item1 || v == chay.Item2;
            var chay2 = v == chay.Item1 ? chay.Item2 : chay.Item1;
            if (!vaoChay)
            {
                // vào từ nhánh: chia 2 ngả
                var a = chay.Item1.DienTich >= chay.Item2.DienTich ? chay.Item1 : chay.Item2;
                var b = a == chay.Item1 ? chay.Item2 : chay.Item1;
                var cb = Moi("CB", n);
                var f = (-v.Huong).DonVi();
                LuatKL.Khung(f, v.TrucRong, out var len, out _);
                LuatKL.CoTheoKhung(v, len, out double d0, out double e0);
                LuatKL.CoTheoKhung(a, len, out double d1, out double e1);
                LuatKL.CoTheoKhung(b, len, out double d2, out double e2);
                cb.D = d0; cb.E = e0; cb.F = d1; cb.G = e1; cb.H = d2; cb.I = e2;
                cb.J = LuatKL.LamTronJ(a.Goc.Cach(b.Goc));
                cb.ThemCanKiem("Đi vào tê từ nhánh (chia 2 ngả) — ghi chạc ba, anh xem");
                dong.Add(cb);
                return;
            }
            double dai = chay.Item1.Goc.Cach(chay.Item2.Goc);
            if (v.Hinh == HinhCong.Tron)
            {
                var nh = n.Cong.FirstOrDefault(c => c != chay.Item1 && c != chay.Item2);
                var d3 = Moi("D3", n);
                d3.K = v.DuongKinhMm;
                d3.L = nh?.DuongKinhMm ?? 0;
                d3.J = LuatKL.LamTronJ(dai);
                if (nh == null || nh.Hinh != HinhCong.Tron) d3.ThemCanKiem("Tê tròn nhánh không tròn — anh xem");
                dong.Add(d3);
            }
            else if (CungCo(v, chay2))
            {
                var t = Moi("T", n);
                t.D = v.RongMm; t.E = v.CaoMm; t.J = LuatKL.LamTronJ(dai);
                t.ThemGhiChu("thân tê");
                t.CoTap = true;
                dong.Add(t);
            }
            else
            {
                var f = (-v.Huong).DonVi();
                LuatKL.Khung(f, v.TrucRong, out var len, out var phai);
                LuatKL.CoTheoKhung(v, len, out double ng1, out double ca1);
                LuatKL.CoTheoKhung(chay2, len, out double ng2, out double ca2);
                var g = Moi("G", n);
                g.D = ng1; g.E = ca1; g.F = ng2; g.G = ca2; g.J = LuatKL.LamTronJ(dai);
                g.T = LuatKL.KieuLech(v.Goc, ng1, ca1, chay2.Goc, ng2, ca2, len, phai, out _, out double lechTamTe);
                if (lechTamTe > 0) g.ThemCanKiem("Thân tê lệch tâm E" + MoTaKL.So(R0(lechTamTe)) + " — anh xem");
                g.ThemGhiChu("thân tê thu");
                g.ThemCanKiem("Tê 2 đầu chạy khác cỡ — anh xem");
                dong.Add(g);
            }
            if (n.Loai == LoaiNutKL.Thap) dong[dong.Count - 1].ThemCanKiem("Chữ thập — 2 nhánh, anh xem thứ tự");
            if (ra != chay2)
            {
                // tuyến đi theo nhánh tê (nhánh lớn hơn thân): G1 tại chỗ, đầu chạy còn lại thành nhánh không mở đầu
                dong.Add(G1Te(ra));
                dong[dong.Count - 1].ThemCanKiem("Tê: ống chính rẽ theo nhánh (nhánh lớn hơn thân) — anh xem");
                foreach (var nc in cho.Where(x => x.Cong == chay2)) nc.Dau = DauNhanh.KhongDau;
            }
        }

        /// <summary>G1 đầu nhánh tê: miệng = cạnh nhánh song song trục chạy + 200; J = cổ (từ mặt thân tê tới đầu nhánh).</summary>
        DongKL G1Te(CongKL nhanh)
        {
            var te = nhanh.Chu;
            var chay = CapChay(te);
            var g1 = Moi("G1", te);
            if (chay == null || nhanh.Hinh != HinhCong.ChuNhat)
            {
                g1.Ma = nhanh.Hinh == HinhCong.Tron ? "G3" : "?";
                if (nhanh.Hinh == HinhCong.Tron) { g1.D = nhanh.DuongKinhMm + _tc.MiengG3Mm; g1.E = nhanh.DuongKinhMm; g1.K = nhanh.DuongKinhMm - 5; g1.J = _tc.JG3Mm; }
                g1.ThemCanKiem("Nhánh tê không phải chữ nhật / không rõ thân — anh xem");
                return g1;
            }
            var truc = (chay.Item2.Goc - chay.Item1.Goc).DonVi();
            bool rongDoc = Math.Abs(nhanh.TrucRong.DonVi().Dot(truc)) > 0.7;
            double fF = rongDoc ? nhanh.RongMm : nhanh.CaoMm, gG = rongDoc ? nhanh.CaoMm : nhanh.RongMm;
            g1.F = fF; g1.G = gG; g1.D = fF + _tc.MiengG1Mm; g1.E = gG;
            var tam = (chay.Item1.Goc + chay.Item2.Goc) / 2;
            var h = nhanh.Huong.DonVi();
            double nuaThan = Math.Abs(chay.Item1.TrucRong.DonVi().Dot(h)) > 0.7 ? chay.Item1.RongMm / 2 : chay.Item1.CaoMm / 2;
            double co = Math.Abs((nhanh.Goc - tam).Dot(h)) - nuaThan;
            g1.J = LuatKL.JTap(co, out string ghi, out string ck);
            g1.ThemGhiChu(ghi);
            g1.ThemCanKiem(ck);
            g1.ThemGhiChu("đầu nhánh tê");
            return g1;
        }

        /// <summary>
        /// G1 cổ nhánh ẢO (cổ dừng sát mặt ống / hộp, không tap): luật anh — G1 L200, không Cần kiểm. Cổ TRÒN → gom G3 cuối mục (trả null).
        /// </summary>
        DongKL G1Ao(CongKL c, NutKL ben, PhanMuc pm)
        {
            var p = c.LaThan ? c.Doi : c;   // đầu hở của cổ nhánh
            var than = c.LaThan ? c : c.Doi;
            var y = than.Chu;
            var x = p.Chu;
            var e = y.Cong.Where(k => !k.LaThan).Take(2).ToList();
            var truc = e.Count == 2 ? (e[1].Goc - e[0].Goc).DonVi() : Diem3.TrucZ;
            if (p.Hinh == HinhCong.Tron)
            {
                DemG3(pm, p.DuongKinhMm, x.Id, x.LopBoc ?? y.LopBoc);
                return null;
            }
            bool rongDoc = Math.Abs(p.TrucRong.DonVi().Dot(truc)) > 0.7;
            double fF = rongDoc ? p.RongMm : p.CaoMm, gG = rongDoc ? p.CaoMm : p.RongMm;
            var g1 = new DongKL { Ma = "G1", F = fF, G = gG, D = fF + _tc.MiengG1Mm, E = gG, J = _tc.JTapAoMm, R = x.LopBoc ?? y.LopBoc };
            g1.ThemGhiChu("cổ nhánh dừng sát mặt ống " + TenCo(e.Count > 0 ? e[0] : than) + " (không có tap) — mổ gót G1 L" + MoTaKL.So(_tc.JTapAoMm));
            g1.Them(x.Id);
            if (ben != null && ben != x) g1.Them(ben.Id);
            return g1;
        }

        void DongChac(NutKL n, CongKL v, CongKL ra, List<DongKL> dong)
        {
            if (v == null || ra == null) { dong.Add(Moi("?", n).CanKiemThem("Chạc thiếu đầu nối — anh xem")); return; }
            var khac = n.Cong.Where(c => c != v && c != ra).OrderByDescending(c => c.DienTich).FirstOrDefault();
            if (v.Hinh != HinhCong.ChuNhat || ra.Hinh != HinhCong.ChuNhat)
            {
                dong.Add(Moi("?", n).CanKiemThem("Chạc tròn — mẫu KL chưa có mã, anh xem"));
                return;
            }
            var f = (-v.Huong).DonVi();
            LuatKL.Khung(f, v.TrucRong, out var len, out _);
            LuatKL.CoTheoKhung(v, len, out double d0, out double e0);
            LuatKL.CoTheoKhung(ra, len, out double d1, out double e1);
            var cb = Moi("CB", n);
            cb.D = d0; cb.E = e0; cb.F = d1; cb.G = e1;
            if (khac != null && khac.Hinh == HinhCong.ChuNhat)
            {
                LuatKL.CoTheoKhung(khac, len, out double d2, out double e2);
                cb.H = d2; cb.I = e2;
            }
            cb.J = LuatKL.LamTronJ(n.Cong.Where(c => c != v).Max(c => Math.Abs((c.Goc - v.Goc).Dot(f))));
            cb.ThemCanKiem("Chạc ba — chưa có luật bốc, anh xem");
            if (n.Cong.Count > 3) cb.ThemCanKiem("Chạc > 3 đầu");
            dong.Add(cb);
        }

        // ===================== hậu xử lý: cặp cút → Zét / ống bù =====================

        static string BaoOngNgan(double daiMm) => "Đoạn ống ngắn " + R0(daiMm) + " mm";

        /// <summary>
        /// Cặp cút CÙNG góc, ngược chiều, trong mặt phẳng ĐỨNG (+ một ống thẳng không tap ở giữa): lệch E &lt; 500 → gộp 1 dòng Zét (J = hình chiếu
        /// bích tới bích cả cụm, L = E); E ≥ 500 với cút &lt; 90° → giữ đúng mô hình, ống giữa là ống bù nghiêng: J làm tròn XUỐNG chục.
        /// Lệch trên MẶT BẰNG không gộp (C + T + C).
        /// </summary>
        static void GopZet(List<DongKL> dong)
        {
            for (int i = 0; i < dong.Count; i++)
            {
                var a = dong[i];
                if (a.Ma != "C" || a.NguonLoai != LoaiNutKL.Cut || a.F != null || a.GocDo <= 0) continue;
                int j = i + 1;
                DongKL giua = null;
                // Cảnh báo ống ngắn chỉ dùng khi đoạn giữa còn được tính như một ống độc lập.
                if (j < dong.Count && dong[j].NguonLoai == LoaiNutKL.Ong && dong[j].Ma == "T" && !dong[j].CoTap &&
                    dong[j].U == null && (dong[j].CanKiem == null || dong[j].CanKiem == BaoOngNgan(dong[j].DaiThatMm)))
                {
                    giua = dong[j];
                    j++;
                }
                if (j >= dong.Count) continue;
                var b = dong[j];
                if (b.Ma != "C" || b.NguonLoai != LoaiNutKL.Cut || b.F != null || b.GocDo <= 0) continue;
                if (a.Ids.SequenceEqual(b.Ids)) continue;
                if (a.D != b.D || a.E != b.E || Math.Abs(a.GocDo - b.GocDo) > 0.5) continue;
                if (Math.Abs(a.PhapMatUon.Z) > 0.1 || Math.Abs(b.PhapMatUon.Z) > 0.1) continue;   // mặt uốn đứng (pháp tuyến nằm ngang)
                if (b.RaHuong.Dot(a.VaoDong) < 0.999) continue;                                    // ra cùng chiều vào
                // Zét / ống bù chỉ cho tuyến NGANG đổi cao độ (quy-dinh E): ống ĐỨNG lệch tuyến, cặp cút giữa 2 lần hạ cao độ liền nhau (vào xiên)
                // giữ C + T + C (soát 23/11 — Đơn 21 TF_02 r93–95 của anh ghi 2 cút 20 + ống xiên, không Zét)
                if (Math.Abs(a.VaoDong.Z) > 0.1) continue;
                var v = b.RaGoc - a.VaoGoc;
                double doc = v.Dot(a.VaoDong), e = v.VuongGoc(a.VaoDong).Dai;
                if (e < 1) continue;
                // 2 cút 90 (+ ống đứng ngắn) là đổi cao độ bằng cút 90 / ống đứng, không phải Zét (quy-dinh E.7)
                if (e < LuatKL.ZetToiDaMm && a.GocDo < 89.5)
                {
                    var z = new DongKL { Ma = "Z", D = a.D, E = a.E, J = LuatKL.LamTronJ(Math.Abs(doc)), L = LuatKL.LamTronJ(e), R = a.R, Cap = a.Cap, Khoi = a.Khoi };
                    foreach (var x in dong.Skip(i).Take(j - i + 1)) foreach (var id in x.Ids) z.Them(id);
                    z.U = "Zét: 2 cút " + MoTaKL.So(a.GocDo) + "°" + (giua != null ? " + ống " + MoTaKL.So(giua.J) : "") + ", E" + MoTaKL.So(Math.Round(e));
                    if (e < 60) z.ThemCanKiem("Lệch E" + Math.Round(e) + " < 60 — sai số mô hình?");
                    foreach (var x in dong.Skip(i).Take(j - i + 1))
                        if (x.CanKiem != null && x != giua) z.ThemCanKiem(x.CanKiem);
                    dong.RemoveRange(i, j - i + 1);
                    dong.Insert(i, z);
                }
                else if (giua != null && a.GocDo < 89.5)
                {
                    giua.J = LuatKL.XuongChuc(giua.DaiThatMm);
                    giua.U = "Ống bù nghiêng (2 cút " + MoTaKL.So(a.GocDo) + "°, E" + MoTaKL.So(Math.Round(e)) + ") — làm tròn xuống chục";
                }
            }
        }
    }

    internal static class DongKLMoRong
    {
        public static DongKL CanKiemThem(this DongKL d, string lyDo)
        {
            d.ThemCanKiem(lyDo);
            return d;
        }
    }

    /// <summary>So tên mục kiểu tự nhiên (AHU 2 &lt; AHU 10).</summary>
    internal sealed class SoSanhTen : IComparer<string>
    {
        public static readonly SoSanhTen Instance = new SoSanhTen();

        public int Compare(string a, string b)
        {
            a = a ?? "";
            b = b ?? "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int i0 = i, j0 = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    var sa = a.Substring(i0, i - i0).TrimStart('0');
                    var sb = b.Substring(j0, j - j0).TrimStart('0');
                    int c = sa.Length.CompareTo(sb.Length);
                    if (c != 0) return c;
                    c = string.CompareOrdinal(sa, sb);
                    if (c != 0) return c;
                }
                else
                {
                    int c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                    if (c != 0) return c;
                    i++;
                    j++;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }
    }
}
