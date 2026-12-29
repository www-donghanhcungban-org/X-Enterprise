using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.Revit.DB;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// Làm việc trên file central (worksharing). Lỗi thật của v1 (log 09/11): một ống do đồng nghiệp đang giữ làm CẢ lệnh
    /// "Đổi kiểu ống" hỏng ("Can't edit the element until ... resaves ... Reload Latest").
    /// Ở v2: lọc trước — phần tử không sửa được thì bỏ qua kèm lý do cụ thể (ai giữ / cần Reload Latest), phần còn lại vẫn chạy.
    /// PHẢI gọi trước khi lệnh bắt đầu sửa (trước <see cref="NguCanh.BatDauSua"/>): mượn phần tử không làm được giữa giao dịch.
    /// </summary>
    public static class KhoaChung
    {
        /// <summary>Chờ khoá central tối đa (giây). Bản CheckoutElements 2 tham số chờ VÔ HẠN khi người khác đang Synchronize → Revit đứng.</summary>
        public const int ChoKhoaToiDaGiay = 10;

        /// <param name="muonTruoc">Mượn (checkout) trước các phần tử sẽ sửa: biết ngay ai vừa giành mất, không để hỏng lúc lưu.</param>
        public static List<ElementId> LocSuaDuoc(NguCanh nc, ICollection<ElementId> ids, Func<ElementId, string> moTa, bool muonTruoc = true)
        {
            var doc = nc.Doc;
            if (!doc.IsWorkshared || ids.Count == 0) return ids.ToList();
            if (nc.DangSua) throw new InvalidOperationException("KhoaChung.LocSuaDuoc phải gọi TRƯỚC khi lệnh bắt đầu sửa mô hình.");

            var gom = new GomLyDo(nc, moTa);
            var ok = new List<ElementId>();
            // chỉ phần tử CHƯA AI GIỮ mới cần central; phần tử anh đang giữ sẵn / mới tạo chưa lên central sửa được ngay
            var canMuon = new List<ElementId>();
            int nguoiKhac = 0, canReload = 0;
            foreach (var id in ids)
            {
                var st = WorksharingUtils.GetCheckoutStatus(doc, id, out string chu);
                if (st == CheckoutStatus.OwnedByOtherUser) { nguoiKhac++; gom.KhongLam(id, NguoiKhacGiu(chu)); continue; }
                var cn = WorksharingUtils.GetModelUpdatesStatus(doc, id);
                if (CanReload(cn)) { canReload++; gom.KhongLam(id, LyDoReload(cn)); continue; }
                if (st == CheckoutStatus.NotOwned) canMuon.Add(id);
                ok.Add(id);
            }
            // Runner kiểm trạng thái THẬT của các phần tử này lúc kết thúc (kể cả khi Revit tự mượn lúc lưu) → báo "đang giữ" nếu không sửa được
            foreach (var id in canMuon) nc.ChuaAiGiu.Add(Compat.Id(id));
            if (!muonTruoc || canMuon.Count == 0)
            {
                GhiDem(nc, nguoiKhac, canReload, 0);
                gom.Ghi();
                return ok;
            }

            nc.DoGio.Buoc("mượn phần tử trên central");
            // cửa sổ tiến trình + nút Dừng hiện NGAY (không chờ 0,7 s): chờ khoá central có thể tới 10 s + thời gian mạng
            nc.HienTienTrinhNgay("Mượn " + canMuon.Count + " phần tử trên file central…");
            var canMuonTap = new HashSet<long>(canMuon.Select(Compat.Id));
            var cho = new ChoKhoaCentral(nc, ChoKhoaToiDaGiay);
            var opt = new TransactWithCentralOptions();
            opt.SetLockCallback(cho);
            ICollection<ElementId> muon;
            try
            {
                muon = WorksharingUtils.CheckoutElements(doc, new HashSet<ElementId>(canMuon), opt);
            }
            catch (Autodesk.Revit.Exceptions.CentralModelContentionException)
            {
                GhiDem(nc, nguoiKhac, canReload, 0);
                if (cho.DaHuy) { gom.Ghi(); throw new HuyLenhException("Anh bấm Dừng / Esc khi đang chờ file central."); }
                foreach (var id in canMuon) gom.KhongLam(id, "Central đang khoá (có người Sync) — chạy lại sau");
                gom.Ghi();
                return ok.Where(id => !canMuonTap.Contains(Compat.Id(id))).ToList();   // phần tử anh đang giữ sẵn vẫn sửa được
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.CentralModelException
                                       || ex is Autodesk.Revit.Exceptions.RevitServerException
                                       || ex is Autodesk.Revit.Exceptions.ArgumentException)
            {
                // RevitServerCommunication / Internal KHÔNG kế thừa CentralModelException (kiểm bằng reflection RevitAPI 2024)
                nc.BaoCao.CanKiem("Mượn phần tử trên central", "Không mượn được (" + CauRevit.Ngan(ex.Message) + ") — vẫn thử sửa");
                GhiDem(nc, nguoiKhac, canReload, 0);
                gom.Ghi();
                return ok;
            }
            var da = new HashSet<long>(muon.Select(Compat.Id));
            foreach (var v in da) if (canMuonTap.Contains(v)) nc.DaMuon.Add(v);   // ĐÃ mượn — kể cả phần tử lát nữa không sửa được
            if (cho.DaHuy) { gom.Ghi(); throw new HuyLenhException("Anh bấm Dừng / Esc khi đang chờ file central."); }

            // Bộ đệm trạng thái vừa được làm mới khi mượn → kiểm LẠI (tài liệu: phần tử mượn được vẫn có thể đã cũ so với central)
            var duoc = new List<ElementId>();
            foreach (var id in ok)
            {
                long v = Compat.Id(id);
                if (!canMuonTap.Contains(v)) { duoc.Add(id); continue; }   // đang giữ sẵn: không qua central
                if (da.Contains(v))
                {
                    var cn = WorksharingUtils.GetModelUpdatesStatus(doc, id);
                    if (CanReload(cn))
                    {
                        canReload++;
                        gom.KhongLam(id, LyDoReload(cn));
                        continue;
                    }
                    duoc.Add(id);
                    continue;
                }
                var st = WorksharingUtils.GetCheckoutStatus(doc, id, out string chu);
                if (st == CheckoutStatus.OwnedByOtherUser) { nguoiKhac++; gom.KhongLam(id, NguoiKhacGiu(chu)); continue; }
                var cn2 = WorksharingUtils.GetModelUpdatesStatus(doc, id);
                if (CanReload(cn2)) { canReload++; gom.KhongLam(id, LyDoReload(cn2)); continue; }
                gom.KhongLam(id, "Không mượn được trên central — Reload Latest rồi chạy lại");
            }
            GhiDem(nc, nguoiKhac, canReload, nc.DaMuon.Count);
            gom.Ghi();
            return duoc;
        }

        static bool CanReload(ModelUpdatesStatus cn) => cn == ModelUpdatesStatus.UpdatedInCentral || cn == ModelUpdatesStatus.DeletedInCentral;

        static string LyDoReload(ModelUpdatesStatus cn) => cn == ModelUpdatesStatus.DeletedInCentral
            ? "Đã bị xoá trên central — Reload Latest"
            : "Người khác vừa sửa — Reload Latest rồi chạy lại";

        static string NguoiKhacGiu(string chu) => (string.IsNullOrEmpty(chu) ? "Người khác" : "\"" + chu + "\"") + " đang giữ trên central";

        static void GhiDem(NguCanh nc, int nguoiKhac, int canReload, int daMuon)
        {
            nc.DoGio.Ghi("central: người khác giữ", nguoiKhac);
            nc.DoGio.Ghi("central: cần Reload", canReload);
            nc.DoGio.Ghi("central: đã mượn", daMuon);
        }

        /// <summary>Chờ khoá central có hạn + nghe nút Dừng / Esc. KHÔNG ném ngoại lệ (Revit gọi vào từ mã gốc).</summary>
        sealed class ChoKhoaCentral : ICentralLockedCallback
        {
            readonly NguCanh _nc;
            readonly Stopwatch _sw = Stopwatch.StartNew();
            readonly int _toiDaGiay;

            public ChoKhoaCentral(NguCanh nc, int toiDaGiay) { _nc = nc; _toiDaGiay = toiDaGiay; }

            /// <summary>Người dùng đã bấm Dừng / Esc trong lúc chờ (đọc phím tiêu cờ nên phải nhớ lại ở đây).</summary>
            public bool DaHuy { get; private set; }

            public bool ShouldWaitForLockAvailability()
            {
                if (!DaHuy && _nc.YeuCauHuy) DaHuy = true;
                return !DaHuy && _sw.Elapsed.TotalSeconds < _toiDaGiay;
            }
        }

        /// <summary>Gom phần tử theo lý do → một dòng "Không làm được" mỗi lý do (không một dòng mỗi phần tử).</summary>
        sealed class GomLyDo
        {
            readonly NguCanh _nc;
            readonly Func<ElementId, string> _moTa;
            readonly Dictionary<string, List<ElementId>> _ds = new Dictionary<string, List<ElementId>>();

            public GomLyDo(NguCanh nc, Func<ElementId, string> moTa) { _nc = nc; _moTa = moTa; }

            public void KhongLam(ElementId id, string lyDo)
            {
                if (!_ds.TryGetValue(lyDo, out var l)) _ds[lyDo] = l = new List<ElementId>();
                l.Add(id);
            }

            public void Ghi()
            {
                foreach (var kv in _ds)
                    _nc.BaoCao.KhongLam(kv.Value.Count == 1 ? _moTa(kv.Value[0]) : kv.Value.Count + " phần tử", kv.Key, kv.Value.Select(Compat.Id));
                _ds.Clear();
            }
        }
    }
}
