using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using XMEP.Core.KetQua;

namespace XMEP.Revit.Khung
{
    /// <summary>Một cách sửa tự động, đăng ký theo mã (lệnh đăng ký lúc khởi động).</summary>
    internal sealed class CachSua
    {
        /// <summary>Trùng <see cref="Dong.MaSua"/> của dòng báo cáo.</summary>
        public string Ma;

        /// <summary>Gợi ý của nút "Sửa": sẽ làm gì, kiểm gì.</summary>
        public string MoTa;

        /// <summary>Tên bước Undo / dòng nhật ký, bắt đầu bằng "Sửa: " (vd "Sửa: đổi type cổ lấy gió theo bảng").</summary>
        public string TenViec;

        /// <summary>
        /// Việc sửa, chạy TRONG khung (nhóm giao dịch, huỷ, central, tiến trình): đăng ký đầu vào = các phần tử của dòng, ghi Xong cho phần tử
        /// sửa được; phần tử không sửa được phải có dòng + lý do (GiaoDich tự ghi khi Revit từ chối lưu).
        /// </summary>
        public Action<NguCanh, IList<ElementId>> Lam;

        /// <summary>Tuỳ chọn: tiêu đề dòng cho nhóm phần tử chưa sửa được (vd "2 côn") — không có thì "N phần tử".</summary>
        public Func<Document, IReadOnlyList<long>, string> TieuDe;
    }

    /// <summary>Kết quả một lần bấm Sửa.</summary>
    internal sealed class KetQuaSua
    {
        public readonly List<long> DaSua = new List<long>();
        public readonly Dictionary<long, string> ChuaSua = new Dictionary<long, string>();
        /// <summary>false = không chạy được / đã dừng — báo cáo đang mở giữ nguyên, nút Sửa vẫn còn để bấm lại.</summary>
        public bool DaAp;
        public string TomTat;
    }

    /// <summary>
    /// SỬA NGAY TRÊN BẢNG KẾT QUẢ (anh 21/11: "bấm Chọn → tool đưa tới vị trí → nút đó thành Sửa; thấy cần sửa thì bấm, tool tự sửa, hoặc bỏ qua").
    /// Lệnh đăng ký cách sửa theo mã (<see cref="DangKy"/>); dòng có <see cref="Dong.MaSua"/> trùng mã thì cửa sổ kết quả hiện nút "Sửa".
    /// Bấm Sửa → ExternalEvent (cửa sổ kết quả không khoá Revit) → <see cref="Runner.ChayNgam"/>: mỗi lần sửa là MỘT bước Undo riêng,
    /// Esc / lỗi thì hoàn tác, phần tử người khác giữ trên central bỏ qua + báo → áp vào báo cáo đang mở: phần tử sửa được thành dòng Xong,
    /// phần tử chưa sửa được ở lại kèm lý do mới (<see cref="BaoCao.ApKetQuaSua"/>).
    /// </summary>
    internal static class SuaTuKetQua
    {
        static readonly Dictionary<string, CachSua> _cach = new Dictionary<string, CachSua>(StringComparer.Ordinal);
        static readonly XuLy _xuLy = new XuLy();
        static ExternalEvent _suKien;

        internal static void DangKy(CachSua c)
        {
            if (c?.Ma != null && c.Lam != null) _cach[c.Ma] = c;
        }

        /// <summary>Cách sửa cho mã (null = không có → chỉ Bỏ qua).</summary>
        internal static CachSua Cach(string ma) => ma != null && _cach.TryGetValue(ma, out var c) ? c : null;

        /// <summary>Gọi trong App.OnStartup (ExternalEvent phải tạo trong ngữ cảnh API).</summary>
        internal static void TaoSuKien() => _suKien = ExternalEvent.Create(_xuLy);

        internal static bool CoSuKien => _suKien != null;

        /// <summary>Gửi yêu cầu sửa từ cửa sổ kết quả; <paramref name="xong"/> chạy trên luồng Revit khi sửa xong / không chạy được.</summary>
        internal static void Yeu(Document doc, BaoCao bc, Dong dong, Action<KetQuaSua> xong)
        {
            if (Cach(dong?.MaSua) == null) { xong(new KetQuaSua { TomTat = "Dòng này không có cách sửa tự động." }); return; }
            if (_suKien == null) { xong(new KetQuaSua { TomTat = "X-MEP chưa khởi động đầy đủ (xem loi.txt)." }); return; }
            if (_xuLy.Xong != null)
            {
                xong(new KetQuaSua { TomTat = "Đang có yêu cầu sửa. Chờ yêu cầu đó kết thúc rồi thử lại." });
                return;
            }
            _xuLy.Doc = doc; _xuLy.Bc = bc; _xuLy.Dong = dong; _xuLy.Xong = xong;
            var kq = _suKien.Raise();
            if (kq == ExternalEventRequest.Denied || kq == ExternalEventRequest.TimedOut)
            {
                _xuLy.XoaYeuCau();
                xong(new KetQuaSua { TomTat = "Revit chưa nhận yêu cầu (" + kq + ") — bấm lại khi Revit rảnh." });
            }
        }

        /// <summary>
        /// Sửa NGAY (đang trong ngữ cảnh API — ExternalEvent hoặc bộ thử): chạy cách sửa của dòng qua khung, rồi áp kết quả vào báo cáo.
        /// Bị dừng / hoàn tác / không chạy được thì KHÔNG áp (dòng giữ nguyên, bấm Sửa lại được).
        /// </summary>
        internal static KetQuaSua ChayNgay(UIApplication app, Document doc, BaoCao bc, Dong dong)
        {
            var c = Cach(dong?.MaSua);
            if (c == null) return new KetQuaSua { TomTat = "Dòng này không có cách sửa tự động." };
            var uidoc = app.ActiveUIDocument;
            if (!Compat.CungTaiLieu(uidoc?.Document, doc))
                return new KetQuaSua { TomTat = "Dự án của kết quả này không còn là dự án đang mở — chuyển về đúng dự án rồi bấm lại." };
            var ids = dong.Ids.Select(i => Compat.Id(i)).ToList();
            var bcSua = Runner.ChayNgam(app, c.TenViec, nc => c.Lam(nc, ids), out var lyDoKhong);
            if (bcSua == null) return new KetQuaSua { TomTat = lyDoKhong };
            if (bcSua.DaHuy) return new KetQuaSua { TomTat = "Chưa sửa gì — " + (bcSua.LyDoHuy ?? "đã hoàn tác") };
            var kq = new KetQuaSua { DaAp = true };
            var muc = bcSua.MucTheoDauVao();
            foreach (var id in dong.Ids)
            {
                if (muc.TryGetValue(id, out var m) && m == Muc.Xong) { kq.DaSua.Add(id); continue; }
                var ly = bcSua.Dongs.Where(d => d.Muc != Muc.Xong && d.Ids.Contains(id)).OrderByDescending(d => d.Muc).Select(d => d.LyDo).FirstOrDefault() ?? "không rõ lỗi";
                // "Sửa không được: Revit báo: …" → một dấu hai chấm
                kq.ChuaSua[id] = ly.StartsWith(CauRevit.Dau, StringComparison.Ordinal) ? "Revit báo " + ly.Substring(CauRevit.Dau.Length) : ly;
            }
            var tenXong = c.TenViec.StartsWith("Sửa: ", StringComparison.Ordinal) ? "Đã sửa: " + c.TenViec.Substring(5) : "Đã sửa: " + c.TenViec;
            bc.ApKetQuaSua(dong, kq.DaSua, tenXong + " (" + kq.DaSua.Count + ")", kq.ChuaSua,
                           tieuDe: c.TieuDe == null ? null : (Func<IReadOnlyList<long>, string>)(ids2 => c.TieuDe(doc, ids2)));
            kq.TomTat = kq.DaSua.Count == dong.Ids.Count ? "Đã sửa " + kq.DaSua.Count + " phần tử — Ctrl+Z để hoàn tác"
                      : kq.DaSua.Count > 0 ? "Đã sửa " + kq.DaSua.Count + "/" + dong.Ids.Count + " — phần còn lại ghi lý do"
                      : "Chưa sửa được — lý do ghi trên dòng";
            return kq;
        }

        sealed class XuLy : IExternalEventHandler
        {
            public Document Doc;
            public BaoCao Bc;
            public Dong Dong;
            public Action<KetQuaSua> Xong;

            internal void XoaYeuCau()
            {
                Doc = null;
                Bc = null;
                Dong = null;
                Xong = null;
            }

            public void Execute(UIApplication app)
            {
                var doc = Doc;
                var bc = Bc;
                var dong = Dong;
                var xong = Xong;
                XoaYeuCau();
                if (xong == null) return;
                KetQuaSua kq;
                try { kq = ChayNgay(app, doc, bc, dong); }
                catch (Exception ex)
                {
                    NhatKy.Loi("Sửa từ bảng kết quả", ex);
                    kq = new KetQuaSua { TomTat = "Lỗi khi sửa: " + ex.Message + " (chi tiết: " + NhatKy.TepLoi + ")" };
                }
                try { xong(kq); }
                catch (Exception ex) { NhatKy.Loi("Sửa từ bảng kết quả: cập nhật cửa sổ", ex); }
            }

            public string GetName() => "X-MEP – sửa từ bảng kết quả";
        }
    }
}
