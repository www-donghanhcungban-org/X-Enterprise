using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XMEP.Core.KetQua
{
    /// <summary>Mức của một dòng kết quả lệnh (số lớn hơn = nặng hơn).</summary>
    public enum Muc
    {
        /// <summary>Đã làm xong.</summary>
        Xong = 0,
        /// <summary>Đã làm hoặc bỏ qua nhưng người dùng cần xem lại. Luôn có lý do.</summary>
        CanKiem = 1,
        /// <summary>Không làm được. Luôn có lý do.</summary>
        KhongLam = 2,
    }

    /// <summary>Một dòng kết quả: việc gì, mức nào, vì sao, nói tới những phần tử nào.</summary>
    public sealed class Dong
    {
        static readonly long[] Rong = new long[0];

        internal Dong(Muc muc, string noiDung, string lyDo, IEnumerable<long> ids, IEnumerable<long> idsLienQuan, bool chiKhiGiu)
        {
            Muc = muc;
            NoiDung = noiDung;
            LyDo = lyDo;
            Ids = ids == null ? Rong : ids.Distinct().ToArray();
            IdsLienQuan = idsLienQuan == null ? Rong : idsLienQuan.Distinct().ToArray();
            ChiKhiGiuThayDoi = chiKhiGiu;
        }

        public Muc Muc { get; }

        /// <summary>Việc / đối tượng (vd "Ống 500x300 → C").</summary>
        public string NoiDung { get; }

        /// <summary>Lý do: bắt buộc với Cần kiểm / Không làm được, null với Xong.</summary>
        public string LyDo { get; }

        /// <summary>Id các phần tử ĐẦU VÀO mà dòng này nói tới (dùng để đối chiếu vào = ra).</summary>
        public IReadOnlyList<long> Ids { get; }

        /// <summary>Id các phần tử LIÊN QUAN: mới tạo, hoặc cần xem cùng (vd phụ kiện đang nối) — để chọn / zoom tới.</summary>
        public IReadOnlyList<long> IdsLienQuan { get; }

        /// <summary>Dòng chỉ đúng khi thay đổi được GIỮ (vd cảnh báo Revit sau khi lưu, phụ kiện của ống vừa đổi) — bị bỏ khi hoàn tác.</summary>
        public bool ChiKhiGiuThayDoi { get; }

        /// <summary>
        /// Mã cách SỬA TỰ ĐỘNG của dòng (lệnh gắn qua <see cref="BaoCao.DatMaSua"/>) — cửa sổ kết quả hiện nút "Sửa" khi có cách sửa đăng ký
        /// cho mã này. null = tool không có cách sửa an toàn → chỉ "Bỏ qua" (anh 21/11: Chọn → Sửa / Bỏ qua).
        /// </summary>
        public string MaSua { get; internal set; }

        /// <summary>Anh bấm "Bỏ qua" trên cửa sổ kết quả: đã xem, không tính vào "còn N việc cần xem" (bấm "Hoàn lại" để bỏ đánh dấu).</summary>
        public bool DaBoQua { get; internal set; }

        public override string ToString() => LyDo == null ? NoiDung : NoiDung + " — " + LyDo;
    }

    /// <summary>
    /// Báo cáo của MỘT lần chạy lệnh. Luật cứng (sinh ra từ lỗi "Xong 0" im lặng của XMep v1):
    /// 1) dòng Cần kiểm / Không làm được bắt buộc có lý do (thiếu → ArgumentException, lỗi lập trình);
    /// 2) mỗi phần tử đăng ký bằng <see cref="DauVao"/> phải có ít nhất một dòng nói tới nó —
    ///    <see cref="DongLai"/> tự thêm dòng "lỗi tool" cho phần tử bị bỏ sót;
    /// 3) lệnh không ra dòng nào thì phải gọi <see cref="KhongCoGiDeLam"/> kèm lý do —
    ///    không thì <see cref="DongLai"/> thêm dòng "lỗi tool";
    /// 4) số đếm theo PHẦN TỬ ĐẦU VÀO: mỗi phần tử tính đúng MỘT mức (mức nặng nhất các dòng nói tới nó),
    ///    nên Xong + Cần kiểm + Không làm được = số nhận vào; phần tử liên quan và ghi chú chung đếm riêng.
    /// </summary>
    public sealed class BaoCao
    {
        public const string LoiToolBoSot = "Lỗi tool: phần tử đã nhận vào nhưng lệnh không ghi kết quả cho nó.";
        public const string LoiToolRong = "Lỗi tool: lệnh kết thúc không có kết quả và không nêu lý do.";
        public const string DaHoanTac = "Mô hình giữ nguyên (đã hoàn tác toàn bộ)";

        readonly List<Dong> _dongs = new List<Dong>();
        readonly HashSet<long> _dauVao = new HashSet<long>();
        readonly List<string> _loiTool = new List<string>();
        readonly List<string> _thongTin = new List<string>();
        readonly List<string> _chiNhatKy = new List<string>();

        public BaoCao(string tenLenh)
        {
            if (string.IsNullOrWhiteSpace(tenLenh)) throw new ArgumentException("Thiếu tên lệnh.", nameof(tenLenh));
            TenLenh = tenLenh;
        }

        public string TenLenh { get; private set; }
        public IReadOnlyList<Dong> Dongs => _dongs;

        /// <summary>Lệnh một nút nhiều vùng (vd Đổi kiểu | Chia đốt) đặt lại tên theo việc anh chọn — trước khi đóng báo cáo.</summary>
        public void DoiTenLenh(string ten)
        {
            KiemChuaDong();
            TenLenh = BatBuoc(ten, nameof(ten));
        }

        /// <summary>Số phần tử lệnh nhận vào để xử lý.</summary>
        public int SoDauVao => _dauVao.Count;

        public bool DaHuy { get; private set; }
        public string LyDoHuy { get; private set; }

        /// <summary>Lý do khi lệnh không có gì để làm (vd "Không có ống gió nào trong vùng chọn").</summary>
        public string LyDoRong { get; private set; }

        public TimeSpan ThoiGian { get; set; }
        public bool DaDong { get; private set; }

        /// <summary>Các vi phạm luật báo cáo phát hiện lúc đóng (lỗi của tool, cần sửa mã).</summary>
        public IReadOnlyList<string> LoiTool => _loiTool;

        /// <summary>Thông tin chung không tính mức (vd "Bảng kiểu ống: dự án ..."), hiện dưới dòng tóm tắt + ghi nhật ký.</summary>
        public IReadOnlyList<string> ThongTin => _thongTin;

        /// <summary>
        /// Lỗi GHI NHẬT KÝ của chính lần chạy này (khung chụp lại sau khi ghi nhật ký) — gắn với báo cáo để nút "Kết quả lần trước"
        /// hiện đúng lỗi của lần đó, không đọc danh sách chung đang thay đổi.
        /// </summary>
        public List<string> LoiNhatKy { get; } = new List<string>();

        /// <summary>Đăng ký phần tử đầu vào: cuối lệnh mỗi phần tử phải có kết cục.</summary>
        public void DauVao(IEnumerable<long> ids)
        {
            KiemChuaDong();
            if (ids == null) return;
            foreach (var id in ids) _dauVao.Add(id);
        }

        public void GhiThongTin(string thongTin)
        {
            KiemChuaDong();
            _thongTin.Add(BatBuoc(thongTin, nameof(thongTin)));
        }

        /// <summary>Phạm vi ngắn của lần chạy (vd "Cả view "TẦNG 7" · có phụ kiện") — cửa sổ kết quả hiện ngay dưới tên lệnh.</summary>
        public string PhamVi { get; set; }

        /// <summary>Thông tin CHỈ ghi nhật ký, không hiện trên cửa sổ (vd tên tệp bảng kiểu nối — để dò lỗi; anh 21/11: chữ kỹ thuật không cần hiện).</summary>
        public IReadOnlyList<string> ChiNhatKy => _chiNhatKy;

        public void GhiChiNhatKy(string thongTin)
        {
            KiemChuaDong();
            _chiNhatKy.Add(BatBuoc(thongTin, nameof(thongTin)));
        }

        /// <summary>Gắn mã cách sửa tự động cho dòng (null / rỗng = bỏ). Gọi được cả sau <see cref="DongLai"/>.</summary>
        public void DatMaSua(Dong d, string ma)
        {
            if (d == null || !_dongs.Contains(d)) return;
            d.MaSua = string.IsNullOrWhiteSpace(ma) ? null : ma.Trim();
        }

        /// <summary>Bỏ qua / hoàn lại một dòng cần xử lý (cửa sổ kết quả, sau khi báo cáo đã đóng). Dòng Xong không bỏ qua được.</summary>
        public void BoQua(Dong d, bool boQua)
        {
            if (d == null || !_dongs.Contains(d) || d.Muc == Muc.Xong) return;
            d.DaBoQua = boQua;
        }

        /// <summary>Số dòng anh đã bỏ qua.</summary>
        public int SoBoQua => _dongs.Count(d => d.DaBoQua);

        /// <summary>
        /// Số việc CÒN cần anh xem: có đầu vào → số phần tử đầu vào mà mức nặng nhất trên các dòng CHƯA bỏ qua là Cần kiểm / Không làm được;
        /// không có đầu vào → số dòng cần xử lý chưa bỏ qua. Giảm dần khi anh Sửa / Bỏ qua từng dòng.
        /// </summary>
        public int SoViecConLai()
        {
            if (_dauVao.Count == 0) return _dongs.Count(d => !d.DaBoQua && d.Muc != Muc.Xong);
            var kq = new Dictionary<long, Muc>();
            foreach (var d in _dongs)
            {
                if (d.DaBoQua) continue;
                foreach (var id in d.Ids)
                {
                    if (!_dauVao.Contains(id)) continue;
                    if (!kq.TryGetValue(id, out var cu) || d.Muc > cu) kq[id] = d.Muc;
                }
            }
            return kq.Count(kv => kv.Value != Muc.Xong);
        }

        /// <summary>
        /// Áp kết quả "Sửa" của cửa sổ kết quả (SAU khi báo cáo đã đóng): phần tử sửa được → MỘT dòng Xong mới (<paramref name="noiDungDaSua"/>);
        /// phần tử chưa sửa được giữ mức cũ, gộp theo lý do mới ("Sửa không được: …"), KHÔNG còn mã sửa (đã thử). Các dòng mới nằm đúng chỗ
        /// dòng gốc. Trả các dòng mới (rỗng nếu dòng gốc không còn trong báo cáo).
        /// </summary>
        /// <param name="tienTo">Đặt trước lý do mới (mặc định "Sửa không được: "; lệnh tự thử lại + chẩn đoán cuối lượt dùng "").</param>
        /// <param name="tieuDe">Tiêu đề cho nhóm còn lại khi tách khỏi dòng gốc (vd "2 côn"); null = "N phần tử".</param>
        public List<Dong> ApKetQuaSua(Dong goc, IEnumerable<long> daSua, string noiDungDaSua, IDictionary<long, string> lyDoChuaSua, string tienTo = "Sửa không được: ",
                                      Func<IReadOnlyList<long>, string> tieuDe = null)
        {
            int i = goc == null ? -1 : _dongs.IndexOf(goc);
            var moi = new List<Dong>();
            if (i < 0) return moi;
            var sua = new HashSet<long>(daSua ?? Enumerable.Empty<long>());
            var idsSua = goc.Ids.Where(sua.Contains).ToList();
            if (idsSua.Count > 0) moi.Add(new Dong(Muc.Xong, BatBuoc(noiDungDaSua, nameof(noiDungDaSua)), null, idsSua, goc.IdsLienQuan, false));
            var con = goc.Ids.Where(id => !sua.Contains(id)).ToList();
            foreach (var g in con.GroupBy(id => lyDoChuaSua != null && lyDoChuaSua.TryGetValue(id, out var l) && !string.IsNullOrWhiteSpace(l)
                                                  ? (tienTo ?? "") + l.Trim() : goc.LyDo))
            {
                var ids = g.ToList();
                moi.Add(new Dong(goc.Muc, ids.Count == goc.Ids.Count ? goc.NoiDung : TieuDeHoac(tieuDe, ids, ids.Count + " phần tử"), g.Key, ids,
                                 idsSua.Count > 0 ? null : goc.IdsLienQuan, goc.ChiKhiGiuThayDoi));
            }
            if (moi.Count == 0) return moi;   // dòng chung (không phần tử) không sửa được gì: giữ nguyên dòng gốc
            _dongs.RemoveAt(i);
            _dongs.InsertRange(i, moi);
            return moi;
        }

        /// <summary>
        /// Gộp các dòng (qua <paramref name="loc"/>, có phần tử) CÙNG mức + lý do + mã sửa thành MỘT dòng ở chỗ dòng đầu; tiêu đề MỌI dòng được
        /// lọc tính lại theo phần tử (vd "3 côn, 2 cút") — anh 21/11: bảng kết quả ngắn, không Id, một lý do một dòng. Gọi trước <see cref="DongLai"/>.
        /// </summary>
        public void GopDong(Func<Dong, bool> loc, Func<IReadOnlyList<long>, string> tieuDe)
        {
            KiemChuaDong();
            if (loc == null) return;
            var nhom = new Dictionary<string, List<Dong>>(StringComparer.Ordinal);
            var thuTu = new List<string>();
            foreach (var d in _dongs)
            {
                if (d.Ids.Count == 0 || !loc(d)) continue;
                var khoa = (int)d.Muc + "\u0001" + d.LyDo + "\u0001" + d.MaSua + "\u0001" + d.ChiKhiGiuThayDoi + "\u0001" + d.DaBoQua;
                if (!nhom.TryGetValue(khoa, out var ds)) { nhom[khoa] = ds = new List<Dong>(); thuTu.Add(khoa); }
                ds.Add(d);
            }
            foreach (var khoa in thuTu)
            {
                var ds = nhom[khoa];
                var dau = ds[0];
                var ids = ds.SelectMany(d => d.Ids).Distinct().ToList();
                var moi = new Dong(dau.Muc, TieuDeHoac(tieuDe, ids, dau.NoiDung), dau.LyDo, ids, ds.SelectMany(d => d.IdsLienQuan), dau.ChiKhiGiuThayDoi)
                {
                    MaSua = dau.MaSua,
                    DaBoQua = dau.DaBoQua,
                };
                _dongs[_dongs.IndexOf(dau)] = moi;
                foreach (var d in ds.Skip(1)) _dongs.Remove(d);
            }
        }

        /// <summary>
        /// Ghi lại kết cục của <paramref name="ids"/>: gỡ chúng khỏi mọi dòng Cần kiểm / Không làm được đang có (dòng hết phần tử thì bỏ) rồi thêm
        /// MỘT dòng mới — khi lệnh biết rõ nguyên nhân hơn câu chung đã ghi (vd tap hỏng family thay cho "Revit báo: tap rời ống").
        /// </summary>
        public Dong GhiLaiKetCuc(IEnumerable<long> ids, Muc muc, string noiDung, string lyDo)
        {
            var bo = new HashSet<long>(ids ?? new long[0]);
            if (bo.Count == 0) return null;
            BoKetCuc(bo);
            return Them(muc, noiDung, muc == Muc.Xong ? null : BatBuoc(lyDo, nameof(lyDo)), bo, null, false);
        }

        /// <summary>Gỡ <paramref name="ids"/> khỏi mọi dòng Cần kiểm / Không làm được (dòng hết phần tử thì bỏ) — vd lệnh làm lại các phần tử đó ở lượt sau.</summary>
        public void BoKetCuc(IEnumerable<long> ids)
        {
            KiemChuaDong();
            var bo = new HashSet<long>(ids ?? new long[0]);
            if (bo.Count == 0) return;
            for (int i = _dongs.Count - 1; i >= 0; i--)
            {
                var d = _dongs[i];
                if (d.Muc == Muc.Xong || !d.Ids.Any(bo.Contains)) continue;
                var con = d.Ids.Where(x => !bo.Contains(x)).ToList();
                if (con.Count == 0) { _dongs.RemoveAt(i); continue; }
                _dongs[i] = new Dong(d.Muc, d.NoiDung, d.LyDo, con, d.IdsLienQuan, d.ChiKhiGiuThayDoi) { MaSua = d.MaSua, DaBoQua = d.DaBoQua };
            }
        }

        static string TieuDeHoac(Func<IReadOnlyList<long>, string> tieuDe, IReadOnlyList<long> ids, string macDinh)
        {
            var t = tieuDe?.Invoke(ids);
            return string.IsNullOrWhiteSpace(t) ? macDinh : t.Trim();
        }

        public bool LaXemTruoc { get; set; }

        public Dong Xong(string noiDung, IEnumerable<long> ids = null, IEnumerable<long> idsLienQuan = null)
            => Them(Muc.Xong, noiDung, null, ids, idsLienQuan, false);

        public Dong CanKiem(string noiDung, string lyDo, IEnumerable<long> ids = null, IEnumerable<long> idsLienQuan = null, bool chiKhiGiuThayDoi = false)
            => Them(Muc.CanKiem, noiDung, BatBuoc(lyDo, nameof(lyDo)), ids, idsLienQuan, chiKhiGiuThayDoi);

        public Dong KhongLam(string noiDung, string lyDo, IEnumerable<long> ids = null)
            => Them(Muc.KhongLam, noiDung, BatBuoc(lyDo, nameof(lyDo)), ids, null, false);

        /// <summary>Lệnh không có việc gì để làm — bắt buộc nói vì sao.</summary>
        public void KhongCoGiDeLam(string lyDo)
        {
            KiemChuaDong();
            LyDoRong = BatBuoc(lyDo, nameof(lyDo));
        }

        /// <summary>
        /// Toàn bộ thay đổi đã bị hoàn tác (người dùng huỷ hoặc lỗi giữa chừng): bỏ các dòng Xong và các dòng chỉ đúng khi giữ thay đổi,
        /// giữ dòng Cần kiểm / Không làm được còn đúng, thêm 1 dòng giải thích nói tới mọi phần tử đầu vào.
        /// </summary>
        public void HoanTacToanBo(string lyDo)
        {
            KiemChuaDong();
            DaHuy = true;
            LyDoHuy = BatBuoc(lyDo, nameof(lyDo));
            _dongs.RemoveAll(d => d.Muc == Muc.Xong || d.ChiKhiGiuThayDoi);
            _dongs.Add(new Dong(Muc.CanKiem, DaHoanTac, LyDoHuy, _dauVao, null, false));
        }

        /// <summary>Đóng báo cáo: tự thêm dòng "lỗi tool" cho phần tử bị bỏ sót / báo cáo rỗng không lý do.</summary>
        public void DongLai()
        {
            if (DaDong) return;
            var daNoi = new HashSet<long>(_dongs.SelectMany(d => d.Ids));
            var boSot = _dauVao.Where(id => !daNoi.Contains(id)).ToList();
            if (boSot.Count > 0)
            {
                _dongs.Add(new Dong(Muc.KhongLam, boSot.Count + " phần tử chưa có kết quả", LoiToolBoSot, boSot, null, false));
                _loiTool.Add(LoiToolBoSot + " (" + boSot.Count + " phần tử)");
            }
            if (_dongs.Count == 0 && LyDoRong == null)
            {
                _dongs.Add(new Dong(Muc.KhongLam, "Không có kết quả", LoiToolRong, null, null, false));
                _loiTool.Add(LoiToolRong);
            }
            DaDong = true;
        }

        /// <summary>Số dòng theo mức.</summary>
        public int SoDong(Muc muc) => _dongs.Count(d => d.Muc == muc);

        /// <summary>Mức của từng phần tử đầu vào = mức NẶNG nhất trong các dòng nói tới nó.</summary>
        public IReadOnlyDictionary<long, Muc> MucTheoDauVao()
        {
            var kq = new Dictionary<long, Muc>();
            foreach (var d in _dongs)
                foreach (var id in d.Ids)
                {
                    if (!_dauVao.Contains(id)) continue;
                    if (!kq.TryGetValue(id, out var cu) || d.Muc > cu) kq[id] = d.Muc;
                }
            return kq;
        }

        /// <summary>
        /// Số lượng hiển thị theo mức: có đầu vào → số PHẦN TỬ ĐẦU VÀO ở mức đó (mỗi phần tử một mức, tổng = số nhận vào);
        /// lệnh không đăng ký đầu vào → số dòng.
        /// </summary>
        public int SoLuong(Muc muc) => _dauVao.Count > 0 ? MucTheoDauVao().Count(kv => kv.Value == muc) : SoDong(muc);

        /// <summary>Dòng không nói tới phần tử đầu vào nào (ghi chú chung, vd vấn đề của bảng) ở mức này.</summary>
        public int SoDongChung(Muc muc) => _dongs.Count(d => d.Muc == muc && !d.Ids.Any(_dauVao.Contains));

        /// <summary>Số phần tử LIÊN QUAN (không phải đầu vào) được các dòng nhắc tới.</summary>
        public int SoLienQuan => _dongs.SelectMany(d => d.IdsLienQuan.Concat(d.Ids)).Where(id => !_dauVao.Contains(id)).Distinct().Count();

        /// <summary>Một dòng tóm tắt, vd "Xong 12 · Cần kiểm 3 · Không làm được 1 · 2 ghi chú chung cần xem · 0,42 s".</summary>
        public string TomTat()
        {
            string s;
            if (_dongs.Count == 0 && LyDoRong != null) s = "Không có gì để làm: " + LyDoRong;
            else
            {
                s = "Xong " + SoLuong(Muc.Xong) + " · Cần kiểm " + SoLuong(Muc.CanKiem) + " · Không làm được " + SoLuong(Muc.KhongLam);
                if (_dauVao.Count > 0)
                {
                    int chung = SoDongChung(Muc.CanKiem) + SoDongChung(Muc.KhongLam);
                    if (chung > 0) s += " · " + chung + " ghi chú chung cần xem";
                    if (SoLienQuan > 0) s += " · " + SoLienQuan + " phần tử liên quan";
                }
            }
            if (DaHuy) s += " · đã hoàn tác";
            return s + " · " + Giay(ThoiGian);
        }

        public static string Giay(TimeSpan t)
            => t.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',') + " s";

        Dong Them(Muc muc, string noiDung, string lyDo, IEnumerable<long> ids, IEnumerable<long> idsLienQuan, bool chiKhiGiu)
        {
            KiemChuaDong();
            var d = new Dong(muc, BatBuoc(noiDung, nameof(noiDung)), lyDo, ids, idsLienQuan, chiKhiGiu);
            _dongs.Add(d);
            return d;
        }

        void KiemChuaDong()
        {
            if (DaDong) throw new InvalidOperationException("Báo cáo đã đóng, không ghi thêm được.");
        }

        static string BatBuoc(string s, string ten)
        {
            if (string.IsNullOrWhiteSpace(s)) throw new ArgumentException("Bắt buộc có nội dung / lý do.", ten);
            return s.Trim();
        }
    }
}
