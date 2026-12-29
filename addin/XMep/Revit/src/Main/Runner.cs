using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using XMEP.Core.KetQua;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// KHUNG CHẠY LỆNH DUY NHẤT của X-MEP (v1 có 2 khung song song). Mọi lệnh đi qua đây:
    ///  - một lần chạy = một bước Undo "XMEP - tên lệnh" (nhóm giao dịch mở muộn, xem <see cref="NguCanh.BatDauSua"/>);
    ///  - Esc / Dừng / ngoại lệ → hoàn tác toàn bộ, báo rõ "mô hình giữ nguyên" + lý do;
    ///  - phần tử đã MƯỢN trên central mà bị hoàn tác / không sửa được → báo "đang giữ, Synchronize để trả";
    ///  - báo cáo luôn được đóng theo luật (phần tử bị bỏ sót / ra 0 không lý do → dòng "lỗi tool");
    ///  - ghi MỘT dòng nhật ký, hiện cửa sổ kết quả (bấm đúp dòng → chọn + zoom phần tử);
    ///  - Execute không bao giờ ném ra Revit.
    /// </summary>
    public static class Runner
    {
        public static bool DangChay { get; private set; }

        /// <summary>Bộ thử (XMEP.Revit.Thu) tắt cửa sổ kết quả để chạy không giao diện.</summary>
        internal static bool HienKetQua { get; set; } = true;

        /// <summary>Báo cáo của lần chạy gần nhất (nút "Kết quả lần trước" mở lại).</summary>
        public static BaoCao LanTruoc { get; private set; }
        internal static Document DocLanTruoc { get; private set; }

        public static Result Chay(UIApplication app, string tenLenh, Action<NguCanh> viec) => ChayKhung(app, tenLenh, viec, false, out _);

        /// <summary>
        /// Chạy một việc SỬA bấm từ cửa sổ kết quả qua ĐÚNG khung (1 bước Undo, Esc / lỗi hoàn tác, central, nhật ký, tiến trình) nhưng
        /// KHÔNG mở cửa sổ kết quả mới và KHÔNG thay "Kết quả lần trước" — trả báo cáo của lần sửa để cửa sổ đang mở cập nhật dòng tại chỗ.
        /// null = không chạy được (lệnh khác đang chạy / không có dự án) — <paramref name="lyDoKhong"/> nói vì sao.
        /// </summary>
        internal static BaoCao ChayNgam(UIApplication app, string tenLenh, Action<NguCanh> viec, out string lyDoKhong)
        {
            lyDoKhong = null;
            if (DangChay) { lyDoKhong = "Một lệnh X-MEP khác đang chạy — chờ lệnh đó xong rồi bấm lại."; return null; }
            var uidoc = app.ActiveUIDocument;
            if (uidoc == null || uidoc.Document.IsFamilyDocument) { lyDoKhong = "Không có dự án đang mở."; return null; }
            ChayKhung(app, tenLenh, viec, true, out var bc);
            if (bc == null) lyDoKhong = "Không khởi động được việc sửa (chi tiết: " + NhatKy.TepLoi + ").";
            return bc;
        }

        static Result ChayKhung(UIApplication app, string tenLenh, Action<NguCanh> viec, bool ngam, out BaoCao bcRa)
        {
            bcRa = null;
            if (DangChay)
            {
                if (!ngam) TaskDialog.Show("X-MEP", "Một lệnh X-MEP khác đang chạy — chờ lệnh đó xong.");
                return Result.Cancelled;
            }
            var uidoc = app.ActiveUIDocument;
            if (uidoc == null || uidoc.Document.IsFamilyDocument)
            {
                if (!ngam) TaskDialog.Show("X-MEP", uidoc == null ? "Hãy mở một dự án Revit trước." : "Lệnh này dùng trong dự án, không dùng trong môi trường Family.");
                return Result.Cancelled;
            }

            NguCanh nc;
            try { nc = new NguCanh(app, tenLenh); }
            catch (Exception ex)
            {
                NhatKy.Loi(tenLenh + " (khởi tạo)", ex);
                if (!ngam) TaskDialog.Show("X-MEP", "Không khởi động được lệnh \"" + tenLenh + "\": " + ex.Message + "\n\nChi tiết: " + NhatKy.TepLoi);
                return Result.Cancelled;
            }
            NhatKy.BatDauLanChay();
            PhimEsc.XoaCo();
            var sw = Stopwatch.StartNew();
            var bc = nc.BaoCao;
            string lyDoHuy = null;
            bool huyLucChon = false;
            DangChay = true;
            try
            {
                viec(nc);
            }
            catch (HuyLenhException ex)
            {
                lyDoHuy = ex.Message;
                if (ex.LucChon) huyLucChon = !nc.DangSua;   // bấm Huỷ ở cửa sổ chạy lệnh = như Esc lúc chọn
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                lyDoHuy = "Anh bấm Esc lúc chọn đối tượng.";
                huyLucChon = !nc.DangSua;
            }
            catch (Exception ex)
            {
                lyDoHuy = "Có lỗi giữa chừng (dòng trên) nên đã hoàn tác.";   // gán TRƯỚC: dòng dưới có lỗi cũng không Assimilate phần sửa dở
                NhatKy.Loi(tenLenh, ex);
                bc.KhongLam("Lệnh dừng giữa chừng vì lỗi", (string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message) + " (chi tiết: " + NhatKy.TepLoi + ")");
            }
            finally
            {
                // gộp 1 bước Undo / hoàn tác có thể mất vài giây trên mô hình lớn → cửa sổ tiến trình VẪN MỞ và nói đúng việc đang làm;
                // chỉ đóng (và chỉ báo "Xong rồi!") SAU khi xong hẳn (anh 21/11: "tiến trình báo xong mà tool vẫn còn làm việc")
                try
                {
                    if (nc.DangSua)
                        nc.BuocCuoiTienDo(lyDoHuy == null ? "Đang gộp thay đổi thành 1 bước Undo…" : "Đang hoàn tác — mô hình giữ nguyên như trước khi chạy lệnh…", lyDoHuy != null);
                }
                catch (Exception ex) { NhatKy.Loi(tenLenh + " (báo bước cuối)", ex); }
                KetThucNhom(nc, ref lyDoHuy);
                try { nc.DongTienTrinh(lyDoHuy == null); }
                catch (Exception ex) { NhatKy.Loi(tenLenh + " (đóng cửa sổ tiến trình)", ex); }
                DangChay = false;
            }

            try
            {
                GhiDangGiu(nc, lyDoHuy);
                if (lyDoHuy != null) bc.HoanTacToanBo(lyDoHuy);
                // "chạy … s" = máy làm, không tính lúc hộp thoại / quét chọn chờ anh (nhật ký ghi riêng "chờ anh")
                var cho = nc.ThoiGianCho;
                bc.ThoiGian = sw.Elapsed > cho ? sw.Elapsed - cho : TimeSpan.Zero;
                if (cho.TotalMilliseconds >= 1) nc.DoGio.Ghi("chờ anh", (long)cho.TotalMilliseconds + " ms");
                bc.DongLai();
                var doGio = nc.DoGio.TomTat();
                NhatKy.Lenh(bc, TenTep(nc.Doc), Compat.BanRevit(app.Application) + (doGio.Length > 0 ? " | " + doGio : ""));
                bc.LoiNhatKy.AddRange(NhatKy.LoiGhiTrongLan);   // chụp SAU khi ghi: gồm cả lỗi ghi dòng nhật ký của chính lần này
                // Esc ngay lúc chọn, chưa sửa gì: giữ báo cáo thật của lần trước cho nút "Kết quả lần trước", không bật cửa sổ.
                // Việc SỬA từ cửa sổ kết quả (ngầm): không đè "lần trước", không mở cửa sổ mới — cửa sổ đang mở tự cập nhật dòng.
                bool chiEscLucChon = huyLucChon && bc.LoiTool.Count == 0;
                if (!ngam && !chiEscLucChon) { LanTruoc = bc; DocLanTruoc = nc.Doc; }
                bool cuaSoRieng = nc.TuMoCuaSo && lyDoHuy == null && bc.LoiTool.Count == 0;
                if (!ngam && HienKetQua && !chiEscLucChon && !cuaSoRieng) CuaSoKetQua.Hien(bc, nc.Doc, app.MainWindowHandle, lyDoHuy == null ? nc.TiepTheo : null);
            }
            catch (Exception ex) { NhatKy.Loi(tenLenh + " (kết thúc / hiện kết quả)", ex); }
            bcRa = bc;
            return lyDoHuy == null ? Result.Succeeded : Result.Cancelled;
        }

        static void KetThucNhom(NguCanh nc, ref string lyDoHuy)
        {
            var g = nc.Nhom;
            if (g == null) return;
            try
            {
                if (g.HasStarted() && !g.HasEnded())
                {
                    if (lyDoHuy != null) g.RollBack();
                    else
                    {
                        var st = g.Assimilate();
                        if (st != TransactionStatus.Committed)
                        {
                            nc.BaoCao.KhongLam("Gộp các thay đổi thành một bước Undo", "Revit trả về " + st + ".");
                            lyDoHuy = "Revit không gộp được thay đổi.";
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // Dispose bên dưới tự hoàn tác nhóm → báo đúng "đã hoàn tác"; KHÔNG khuyên Undo (không có bước Undo X-MEP nào,
                // bấm Undo sẽ mất thao tác trước đó của người dùng)
                NhatKy.Loi(nc.BaoCao.TenLenh + " (kết thúc giao dịch)", ex);
                nc.BaoCao.KhongLam("Kết thúc giao dịch", "Revit không kết thúc được nhóm giao dịch: " + ex.Message);
                if (lyDoHuy == null) lyDoHuy = "Revit không kết thúc được nhóm giao dịch — đã hoàn tác.";
            }
            finally { g.Dispose(); }
        }

        /// <summary>
        /// Quyền MƯỢN trên central không nằm trong nhóm giao dịch: hoàn tác hay không sửa được thì phần tử VẪN do người dùng giữ
        /// → đồng nghiệp bị chặn mà không ai biết vì sao (đúng lỗi v1 log 09/11, giờ do chính X-MEP gây ra). Báo để trả.
        /// </summary>
        static void GhiDangGiu(NguCanh nc, string lyDoHuy)
        {
            // hỏi trạng thái THẬT: gồm phần tử KhoaChung đã mượn + phần tử chưa ai giữ mà Revit có thể đã tự mượn lúc lưu (nhánh mượn trước lỗi)
            var ungVien = new HashSet<long>(nc.DaMuon);
            ungVien.UnionWith(nc.ChuaAiGiu);
            if (ungVien.Count == 0 || !nc.Doc.IsWorkshared) return;
            var muc = nc.BaoCao.MucTheoDauVao();
            // phần tử đã sửa xong thì anh giữ là bình thường (như sửa tay); chỉ báo phần tử đang giữ mà KHÔNG được sửa
            var giuOan = ungVien.Where(v => (lyDoHuy != null || !muc.TryGetValue(v, out var m) || m != Muc.Xong) && DangGiu(nc.Doc, v)).ToList();
            if (giuOan.Count == 0) return;
            nc.BaoCao.CanKiem("Đang giữ " + giuOan.Count + " phần tử trên file central",
                "Mượn mà " + (lyDoHuy != null ? "đã hoàn tác" : "không sửa được") + " — Sync (tích Relinquish) để trả",
                null, giuOan);
        }

        static bool DangGiu(Document doc, long id)
        {
            try { return WorksharingUtils.GetCheckoutStatus(doc, Compat.Id(id)) == CheckoutStatus.OwnedByCurrentUser; }
            catch (Autodesk.Revit.Exceptions.ArgumentException) { return false; }   // phần tử không còn (bị xoá / hoàn tác)
        }

        static string TenTep(Document doc)
        {
            var p = doc.PathName;
            return string.IsNullOrEmpty(p) ? doc.Title : Path.GetFileName(p);
        }
    }

    /// <summary>
    /// Lớp cơ sở mọi lệnh X-MEP. Lệnh chỉ viết <see cref="Chay"/>; khung lo giao dịch, huỷ, báo cáo, nhật ký, cửa sổ kết quả.
    /// </summary>
    /// <remarks>
    /// MỖI LỆNH CON PHẢI TỰ GẮN [Transaction(TransactionMode.Manual)]: Revit đọc thuộc tính này ở ĐÚNG lớp được bấm, KHÔNG kế thừa
    /// (21/11 anh bấm "Đổi kiểu ống gió" bị "No Transaction Attribute" — bộ thử gọi thẳng nên không thấy; nay ThuGiaoDien kiểm mọi nút).
    /// </remarks>
    [Autodesk.Revit.Attributes.Transaction(Autodesk.Revit.Attributes.TransactionMode.Manual)]
    [Autodesk.Revit.Attributes.Regeneration(Autodesk.Revit.Attributes.RegenerationOption.Manual)]
    public abstract class LenhHT : IExternalCommand
    {
        /// <summary>Tên lệnh hiện trong báo cáo / Undo / nhật ký.</summary>
        public abstract string Ten { get; }

        protected abstract void Chay(NguCanh nc);

        public virtual Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
            => Runner.Chay(data.Application, Ten, Chay);

        /// <summary>Cho bộ thử gọi lệnh qua đúng khung (cùng đường chạy với người dùng).</summary>
        internal Result ChayTuBoThu(UIApplication app) => Runner.Chay(app, Ten, Chay);

        /// <summary>Chạy lệnh qua đúng khung từ ngữ cảnh API khác (vd bước tiếp sau bảng kết quả, qua ExternalEvent).</summary>
        internal Result ChayTu(UIApplication app) => Runner.Chay(app, Ten, Chay);
    }
}
