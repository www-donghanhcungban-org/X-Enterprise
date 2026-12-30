using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using XMEP.Core.KetQua;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// Ngữ cảnh của MỘT lần chạy lệnh: tài liệu, báo cáo (có lý do), đo giờ, tiến trình + huỷ, chọn phần tử,
    /// và nhóm giao dịch mở MUỘN (chỉ khi lệnh thật sự bắt đầu sửa) để việc kiểm central / mượn phần tử chạy được trước đó.
    /// </summary>
    public sealed class NguCanh
    {
        string _tenLenh;
        readonly Stopwatch _dongHo = Stopwatch.StartNew();   // mốc 0,7 s của cửa sổ tiến trình tính từ ĐẦU LỆNH

        /// <summary>
        /// Lệnh một nút nhiều vùng đặt lại tên theo việc anh chọn (vd "Chia đốt ống gió") — gọi TRƯỚC khi sửa / báo tiến độ:
        /// tên dùng cho bước Undo, cửa sổ tiến trình, bảng kết quả, nhật ký.
        /// </summary>
        internal void DoiTenLenh(string ten)
        {
            if (DangSua || _tienTrinh != null) throw new InvalidOperationException("DoiTenLenh phải gọi trước khi lệnh sửa / báo tiến độ.");
            _tenLenh = ten;
            BaoCao.DoiTenLenh(ten);
        }
        TienTrinh _tienTrinh;

        internal NguCanh(UIApplication app, string tenLenh)
        {
            UiApp = app;
            UiDoc = app.ActiveUIDocument;
            Doc = UiDoc.Document;
            _tenLenh = tenLenh;
            BaoCao = new BaoCao(tenLenh);
        }

        public UIApplication UiApp { get; }
        public UIDocument UiDoc { get; }
        public Document Doc { get; }
        public BaoCao BaoCao { get; }

        /// <summary>Bước tiếp theo khi anh bấm "Xong" trên bảng kết quả (null = chỉ đóng). Khung bỏ qua nếu lệnh bị huỷ / hoàn tác.</summary>
        internal BuocTiep TiepTheo { get; set; }

        /// <summary>
        /// Lệnh tự mở cửa sổ riêng (vd danh sách Bốc KL) — chạy xong êm thì khung KHÔNG bật thêm bảng kết quả (vẫn ghi nhật ký, "Kết quả lần
        /// trước"). Lệnh lỗi / huỷ thì vẫn hiện bảng kết quả như thường.
        /// </summary>
        internal bool TuMoCuaSo { get; set; }
        public DoGio DoGio { get; } = new DoGio();

        /// <summary>
        /// Thời gian CHỜ ANH (hộp thoại chạy lệnh đang mở, đang quét chọn) — không tính vào "chạy … s" trên bảng kết quả
        /// (anh 21/11 22:30 bấm giờ chia cả view 40 s, nhật ký 42,65 s gồm ~8 s hộp thoại còn mở chờ bấm Chạy).
        /// </summary>
        public TimeSpan ThoiGianCho { get; private set; }

        /// <summary>Chạy <paramref name="viec"/> (hộp thoại / chọn phần tử) và cộng thời gian của nó vào <see cref="ThoiGianCho"/>.</summary>
        public T ChoAnh<T>(Func<T> viec)
        {
            var dh = Stopwatch.StartNew();
            try { return viec(); }
            finally
            {
                ThoiGianCho += dh.Elapsed;
                _dongHo.Restart();   // giây trên cửa sổ tiến trình (và mốc 0,7 s) tính từ lúc anh bấm Chạy / chọn xong
            }
        }

        internal TransactionGroup Nhom { get; private set; }

        /// <summary>
        /// Id phần tử lệnh vừa MƯỢN trên central trong lần chạy này (KhoaChung ghi). Quyền mượn KHÔNG nằm trong nhóm giao dịch:
        /// hoàn tác / không sửa được thì phần tử vẫn do người dùng giữ → Runner báo "đang giữ N phần tử, Synchronize để trả".
        /// </summary>
        public HashSet<long> DaMuon { get; } = new HashSet<long>();

        /// <summary>
        /// Id phần tử CHƯA AI GIỮ trên central mà lệnh định sửa (KhoaChung ghi). Lúc kết thúc, Runner hỏi trạng thái THẬT của chúng
        /// (Revit cũng tự mượn khi lưu, kể cả nhánh mượn trước bị lỗi) để báo "đang giữ" những phần tử không được sửa.
        /// </summary>
        public HashSet<long> ChuaAiGiu { get; } = new HashSet<long>();

        /// <summary>Lệnh đã bắt đầu sửa mô hình (nhóm giao dịch đang mở).</summary>
        public bool DangSua => Nhom != null && Nhom.HasStarted() && !Nhom.HasEnded();

        /// <summary>
        /// Mở nhóm giao dịch "XMEP - tên lệnh" (gọi nhiều lần cũng chỉ mở một). Cuối lệnh khung tự gộp thành MỘT bước Undo,
        /// hoặc hoàn tác hết nếu người dùng dừng / có lỗi giữa chừng.
        /// </summary>
        public void BatDauSua()
        {
            if (DangSua) return;
            Nhom = new TransactionGroup(Doc, "XMEP - " + _tenLenh);
            Nhom.Start();
        }

        // ---- tiến độ CẢ LỆNH (anh 21/11: "tiến trình báo xong mà tool vẫn còn làm việc") ----
        // Vòng chạy MỘT mạch qua các chặng lưu (ống → phụ kiện…), theo phần tử ĐÃ CÓ KẾT CỤC; tối đa 95 % lúc còn làm,
        // 100 % + "Xong rồi!" chỉ khi Runner báo lệnh xong thật (sau cả bước gộp 1 bước Undo).
        // đơn vị = phần tử × HỆ SỐ của chặng (vd chia đốt: 1 tuyến ≈ 7 lần một lần đổi type — đo thật 21/11)
        int _keHoach, _xongChangTruoc, _changHienTai, _heSo = 1, _heSoChang = 1;
        // số ĐỐI TƯỢNG cả lệnh hiện dưới vòng "xong / tổng" — anh 21/11 23:20: "tiến trình nên tính quá trình làm đến kết thúc, đừng tính theo
        // nhóm làm" (trước hiện số của chặng / lô đang làm: vòng 58 % mà chữ "2 / 95")
        int _tongDT, _xongDTTruoc, _xongDTCuoi, _tongDTCuoi;
        double _tiLeCuoi = -1;

        /// <summary>Bộ thử: nhận MỌI lần báo tiến độ (viec, xong, tong, tỉ lệ cả lệnh, sắp chặn) kể cả khi chạy không giao diện.</summary>
        internal static Action<string, int, int, double, bool> TheoDoiThu { get; set; }

        /// <summary>
        /// Lệnh khai TỔNG số phần tử sẽ qua các bước lưu (vd ống + phụ kiện) — vòng tiến trình tính chung cả lệnh, không về 0 giữa chặng.
        /// <paramref name="donViSau"/>: đơn vị của chặng NẶNG sẽ chạy sau (khai bằng <see cref="KeHoachChangSau"/>) — giữ chỗ trên vòng để chặng trước
        /// không đẩy vòng lên 95 % (anh 21/11: "tiến trình 95 % mà mới chia 60/111"). Không khai thì mỗi chặng tự tính trên số phần tử của nó.
        /// </summary>
        public void KeHoachTienDo(int tongPhanTu, int donViSau = 0)
        {
            _keHoach = Math.Max(0, tongPhanTu) + Math.Max(0, donViSau);
            _xongChangTruoc = 0;
            _changHienTai = 0;
            _heSo = _heSoChang = 1;
            _tongDT = Math.Max(0, tongPhanTu);
            _xongDTTruoc = 0;
        }

        /// <summary>
        /// Chặng sau của cùng lệnh (vd chia đốt sau đổi kiểu): phần đã xong GIỮ nguyên, kế hoạch còn lại = <paramref name="soPhanTu"/> × <paramref name="heSo"/>
        /// đơn vị — vòng đi tiếp từ chỗ đang đứng, không về 0, không kẹt ở 95 %. Chưa có kế hoạch trước thì như khai mới.
        /// </summary>
        public void KeHoachChangSau(int soPhanTu, int heSo = 1)
        {
            _xongChangTruoc += _changHienTai * _heSoChang;   // chặng đang dở coi như đã có kết cục
            _xongDTTruoc += _changHienTai;
            _changHienTai = 0;
            _heSo = Math.Max(1, heSo);
            _keHoach = _xongChangTruoc + Math.Max(0, soPhanTu) * _heSo;
            _tongDT = _xongDTTruoc + Math.Max(0, soPhanTu);
        }

        /// <summary>
        /// GiaoDich gọi khi bắt đầu một chặng lưu (một lần TungPhanTu / TheoLo). <paramref name="lamLai"/>: chặng LÀM LẠI phần tử của chặng
        /// trước (vd chia lượt 2) — các phần tử đó trở lại "chưa xong", tổng cả lệnh không tăng.
        /// </summary>
        internal void BatDauChang(int soPhanTu, bool lamLai = false)
        {
            int lui = lamLai ? Math.Min(Math.Max(0, soPhanTu), _changHienTai) : 0;
            _xongChangTruoc += (_changHienTai - lui) * _heSoChang;
            _xongDTTruoc += _changHienTai - lui;
            if (lamLai && lui < soPhanTu)
            {
                // làm lại phần tử của chặng xa hơn: lùi phần đã tính xong
                _xongChangTruoc = Math.Max(0, _xongChangTruoc - (soPhanTu - lui) * _heSoChang);
                _xongDTTruoc = Math.Max(0, _xongDTTruoc - (soPhanTu - lui));
            }
            _changHienTai = Math.Max(0, soPhanTu);
            _heSoChang = _heSo;
        }

        /// <summary>Tiến độ chặng theo phần tử ĐÃ CÓ KẾT CỤC (đã lưu xong / đã ghi không làm được) — không theo phần tử vừa bắt đầu thử.</summary>
        /// <param name="sapChan">Ngay sau đây là lời gọi Revit chặn lâu (lưu / dựng lại mô hình).</param>
        internal void TienDoChang(string viec, int daQuyet, bool sapChan = false)
        {
            int tongCa = _keHoach > 0 ? Math.Max(_keHoach, _xongChangTruoc + _changHienTai * _heSoChang) : _changHienTai;
            int xongCa = _keHoach > 0 ? _xongChangTruoc + daQuyet * _heSoChang : daQuyet;
            double tiLe = tongCa > 0 ? TienTrinh.TranKhiLam * Math.Min(1.0, xongCa / (double)tongCa) : -1;
            // số hiện dưới vòng: đối tượng CẢ LỆNH (cùng nhịp với vòng), không phải số của chặng / lô đang làm
            int tongDT = Math.Max(_tongDT, _xongDTTruoc + _changHienTai);
            int xongDT = Math.Min(tongDT, _xongDTTruoc + Math.Max(0, daQuyet));
            _tiLeCuoi = tiLe;
            _xongDTCuoi = xongDT;
            _tongDTCuoi = tongDT;
            BaoTienTrinh(viec, xongDT, tongDT, tiLe, sapChan, false);
        }

        /// <summary>
        /// Báo tiến độ một vòng lặp của lệnh (cửa sổ chỉ hiện khi lệnh chạy quá 0,7 s) và kiểm người dùng có dừng không. Lệnh đã khai kế hoạch
        /// cả lệnh mà bước này không có số (tong = 0, vd thử lại cuối lệnh): vòng + số GIỮ chỗ cả lệnh đang đứng, không quay về cung xoay.
        /// </summary>
        public void TienDo(string viec, int xong, int tong)
        {
            if (tong <= 0 && _keHoach > 0 && _tiLeCuoi >= 0) BaoTienTrinh(viec, _xongDTCuoi, _tongDTCuoi, _tiLeCuoi, false, false);
            else BaoTienTrinh(viec, xong, tong, tong > 0 ? TienTrinh.TranKhiLam * Math.Min(1.0, xong / (double)tong) : -1, false, false);
            KiemHuy();
        }

        void BaoTienTrinh(string viec, int xong, int tong, double tiLe, bool sapChan, bool hienNgay)
        {
            TheoDoiThu?.Invoke(viec, xong, tong, tiLe, sapChan);
            if (!Runner.HienKetQua) return;   // bộ thử chạy không giao diện: không bật cửa sổ nổi lên màn hình người dùng
            if (_tienTrinh == null) _tienTrinh = new TienTrinh(_tenLenh, _dongHo, BangMau.TheoRevit());
            _tienTrinh.Bao(viec, xong, tong, hienNgay, tiLe, sapChan);
        }

        /// <summary>
        /// Hiện cửa sổ tiến trình NGAY (bỏ mốc 0,7 s) trước một lời gọi chặn lâu không báo tiến độ được (vd mượn phần tử trên central),
        /// để nút Dừng có hiệu lực trong lúc chờ. Không ném ngoại lệ, không kiểm huỷ.
        /// </summary>
        public void HienTienTrinhNgay(string viec) => BaoTienTrinh(viec, 0, 0, -1, true, true);

        /// <summary>
        /// Bước cuối của khung (gộp 1 bước Undo / hoàn tác) — Revit có thể bận vài giây: chữ nói đúng việc đang làm, nút Dừng ẩn,
        /// vòng KHÔNG lên 100 %. Lệnh nhanh (chưa có cửa sổ, dưới 0,4 s) thì không dựng cửa sổ chỉ cho bước này.
        /// </summary>
        internal void BuocCuoiTienDo(string viec, bool hoanTac)
        {
            TheoDoiThu?.Invoke(viec, 0, 0, -1, true);
            if (!Runner.HienKetQua) return;
            if (_tienTrinh == null && _dongHo.ElapsedMilliseconds < 400) return;
            if (_tienTrinh == null) _tienTrinh = new TienTrinh(_tenLenh, _dongHo, BangMau.TheoRevit());
            _tienTrinh.BuocCuoi(viec, hoanTac);
        }

        /// <summary>
        /// Người dùng đã bấm Dừng / Esc chưa — KHÔNG ném (dùng trong callback Revit gọi vào, vd ICentralLockedCallback:
        /// ngoại lệ không được ném xuyên qua Revit). Đọc phím sẽ tiêu cờ Esc → nơi gọi phải tự nhớ kết quả rồi ném HuyLenhException sau.
        /// </summary>
        public bool YeuCauHuy => (_tienTrinh != null && _tienTrinh.BamDung) || PhimEsc.DangBam();

        /// <summary>Ném <see cref="HuyLenhException"/> nếu người dùng bấm Esc / Dừng. Gọi trong các vòng lặp dài.</summary>
        public void KiemHuy()
        {
            if ((_tienTrinh != null && _tienTrinh.BamDung) || PhimEsc.DangBam())
                throw new HuyLenhException("Anh bấm Dừng / Esc khi lệnh đang chạy.");
        }

        /// <param name="thanhCong">Lệnh xong thật (không dừng / hoàn tác) — chỉ khi đó cửa sổ mới lên 100 % + "Xong rồi!".</param>
        internal void DongTienTrinh(bool thanhCong)
        {
            TheoDoiThu?.Invoke(thanhCong ? "Xong rồi!" : "Đóng (không xong)", 0, 0, thanhCong ? 1.0 : -1, false);
            var tt = _tienTrinh;
            _tienTrinh = null;
            if (tt == null) return;
            tt.KetThucLenh(thanhCong);
            if (tt.Hong != null)
                BaoCao.GhiThongTin("Cửa sổ tiến trình gặp lỗi (" + tt.Hong + ") — trong lượt này nút Dừng có thể đã không hoạt động; chi tiết: " + NhatKy.TepLoi);
        }

        /// <summary>
        /// Phần tử đang chọn thoả <paramref name="loc"/>; KHÔNG có gì đang chọn thì cho người dùng quét chọn.
        /// Đang chọn mà không phần tử nào hợp lệ → trả danh sách RỖNG (không mở quét chọn, không bỏ vùng chọn im lặng):
        /// lệnh phải báo <paramref name="ngoaiPhamVi"/> rồi dừng với lý do "vùng chọn không có …".
        /// <paramref name="ngoaiPhamVi"/> = phần tử ĐANG CHỌN bị loại (không thuộc lệnh) — lệnh phải báo chúng (vd "ống tròn: giữ nguyên"),
        /// rỗng khi người dùng quét chọn mới (quét chọn đã lọc sẵn). Bộ lọc ném lỗi → dòng "Lỗi tool" trong báo cáo (không im lặng).
        /// Esc lúc quét chọn → Revit ném OperationCanceledException, khung coi là huỷ (không có gì thay đổi).
        /// </summary>
        public List<Element> DangChonHoacQuet(Func<Element, bool> loc, string nhac, out List<Element> ngoaiPhamVi)
        {
            ngoaiPhamVi = new List<Element>();
            var dangChon = UiDoc.Selection.GetElementIds();
            if (dangChon.Count > 0)
            {
                var ds = dangChon.Select(Doc.GetElement).Where(e => e != null).ToList();
                var hop = new List<Element>();
                var loiLoc = new List<Element>();
                foreach (var e in ds)
                {
                    var hopLe = LocAnToan(loc, e, out var loi);
                    if (loi != null) loiLoc.Add(e);
                    else if (hopLe) hop.Add(e);
                    else ngoaiPhamVi.Add(e);
                }
                if (loiLoc.Count > 0)
                    BaoCao.KhongLam(loiLoc.Count + " phần tử đang chọn không kiểm được", "Lỗi tool: bộ lọc chọn của lệnh ném lỗi (chi tiết: " + NhatKy.TepLoi + ") — các phần tử này giữ nguyên.",
                        loiLoc.Select(e => Compat.Id(e.Id)));
                DoGio.Ghi("đang chọn", ds.Count);
                DoGio.Ghi("đang chọn hợp lệ", hop.Count);
                if (hop.Count > 0 || ds.Count > 0) return hop;   // rỗng = vùng chọn không có phần tử của lệnh (lệnh báo ngoaiPhamVi + lý do)
            }
            var refs = ChoAnh(() => UiDoc.Selection.PickObjects(ObjectType.Element, new LocChon(loc), nhac + " — chọn xong bấm Finish hoặc Enter; Esc để huỷ."));
            PhimEsc.XoaCo();   // Esc gõ trong lúc chọn không được tính là "dừng lệnh" ở bước sau
            var kq = refs.Select(r => Doc.GetElement(r)).Where(e => e != null).GroupBy(e => Compat.Id(e.Id)).Select(g => g.First()).ToList();
            DoGio.Ghi("quét chọn", kq.Count);
            return kq;
        }

        static bool LocAnToan(Func<Element, bool> loc, Element e, out Exception loi)
        {
            loi = null;
            try { return loc(e); }
            catch (Exception ex) when (!(ex is HuyLenhException))
            {
                loi = ex;
                NhatKy.Loi("Bộ lọc chọn phần tử (" + Compat.Id(e.Id) + ")", ex);
                return false;
            }
        }

        sealed class LocChon : ISelectionFilter
        {
            readonly Func<Element, bool> _loc;
            public LocChon(Func<Element, bool> loc) { _loc = loc; }
            // lúc quét chọn: phần tử lọc lỗi không cho chọn (ghi loi.txt); Revit chỉ cho bấm phần tử hợp lệ
            public bool AllowElement(Element e) => e != null && LocAnToan(_loc, e, out _);
            public bool AllowReference(Reference r, XYZ p) => false;
        }
    }
}
