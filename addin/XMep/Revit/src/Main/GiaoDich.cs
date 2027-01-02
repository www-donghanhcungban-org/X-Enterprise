using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.Revit.DB;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// Gom thông báo của Revit lúc lưu giao dịch: cảnh báo → xoá (không bật hộp thoại) nhưng GHI LẠI;
    /// lỗi → hoàn tác giao dịch (không bật hộp thoại) và ghi lại kèm phần tử gây lỗi.
    /// </summary>
    internal sealed class BatLoiRevit : IFailuresPreprocessor
    {
        public sealed class ThongBao
        {
            public string NoiDung;
            public bool LaLoi;
            public List<long> Ids = new List<long>();
        }

        public readonly List<ThongBao> Ds = new List<ThongBao>();
        readonly Func<string, bool> _canhBaoLaLoi;

        /// <param name="canhBaoLaLoi">Cảnh báo nào phải coi là LỖI (hoàn tác + tách phần tử gây ra), vd "The Tap must be attached to duct":
        /// đổi cút làm ống ngắn lại, tap rời ống — không được giữ thay đổi đó chỉ kèm một dòng Cần kiểm (thấy thật 21/11).</param>
        public BatLoiRevit(Func<string, bool> canhBaoLaLoi = null) { _canhBaoLaLoi = canhBaoLaLoi; }

        public FailureProcessingResult PreprocessFailures(FailuresAccessor fa)
        {
            bool coLoi = false;
            foreach (var f in fa.GetFailureMessages())
            {
                var noiDung = f.GetDescriptionText();
                var tb = new ThongBao { NoiDung = noiDung, LaLoi = f.GetSeverity() != FailureSeverity.Warning || (_canhBaoLaLoi != null && _canhBaoLaLoi(noiDung ?? "")) };
                tb.Ids.AddRange(f.GetFailingElementIds().Select(Compat.Id));
                Ds.Add(tb);
                if (tb.LaLoi) coLoi = true;
                else fa.DeleteWarning(f);
            }
            return coLoi ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
        }

        /// <summary>Gắn vào giao dịch. Phải gọi SAU <c>Start()</c> vì Start đặt lại tuỳ chọn xử lý lỗi.</summary>
        public void Gan(Transaction t)
        {
            var opt = t.GetFailureHandlingOptions();
            opt.SetFailuresPreprocessor(this);
            opt.SetClearAfterRollback(true);
            t.SetFailureHandlingOptions(opt);
        }

        /// <summary>Câu Revit báo kèm ID khi từ chối lưu.</summary>
        public string MoTaLoi()
        {
            var ids = Loi.SelectMany(x => x.Ids).Distinct().ToArray();
            return CauRevit.Dau + CauRevit.Ngan(Loi.Select(x => x.NoiDung)) +
                (ids.Length == 0 ? "" : " (ID " + string.Join(", ", ids.Take(5)) + (ids.Length > 5 ? "…" : "") + ")");
        }

        /// <summary>Cảnh báo đã gom trong nhiều giao dịch, mỗi câu một dòng kèm ID.</summary>
        public static IEnumerable<string> DongCanhBao(IEnumerable<BatLoiRevit> ds)
            => ds.SelectMany(b => b.CanhBao).GroupBy(c => CauRevit.Ngan(c.NoiDung)).Select(g =>
            {
                var ids = g.SelectMany(c => c.Ids).Distinct().ToArray();
                return "Revit cảnh báo · " + g.Key + (ids.Length == 0 ? "" : " · ID " + string.Join(", ", ids.Take(10)) + (ids.Length > 10 ? "…" : ""));
            });

        public IEnumerable<ThongBao> Loi => Ds.Where(d => d.LaLoi);
        public IEnumerable<ThongBao> CanhBao => Ds.Where(d => !d.LaLoi);
    }

    /// <summary>
    /// Câu Revit (tiếng Anh, dài) → vài chữ cho bảng kết quả (anh 21/11: "chỉ ghi vài chữ đúng trọng tâm lỗi"). Câu lạ giữ nguyên.
    /// Chỉ dùng lúc GHI báo cáo — dò lỗi (canhBaoLaLoi) vẫn khớp câu gốc của Revit.
    /// </summary>
    internal static class CauRevit
    {
        /// <summary>Đầu lý do khi Revit từ chối lưu.</summary>
        public const string Dau = "Revit báo: ";
        public const string TapRoi = "tap rời ống";

        static readonly string[][] Bang =
        {
            new[] { "Tap must be attached", TapRoi },
            new[] { "can no longer keep the connectivity", "mất kết nối mạng ống" },
            new[] { "opposite direction", "ống bị đảo chiều" },
            new[] { "Changing the family for a MEP fitting", "đổi family làm hỏng nối" },
            new[] { "slightly off axis", "ống hơi lệch trục" },
            new[] { "identical instances in the same place", "trùng phần tử cùng chỗ" },
            new[] { "Can't edit the element until", "cần Reload Latest" },
        };

        public static string Ngan(string cau)
        {
            if (string.IsNullOrWhiteSpace(cau)) return "không rõ lỗi";
            foreach (var d in Bang) if (cau.IndexOf(d[0], StringComparison.OrdinalIgnoreCase) >= 0) return d[1];
            return cau.Trim().TrimEnd('.');
        }

        public static string Ngan(IEnumerable<string> cau)
        {
            var ds = cau.Select(Ngan).Distinct().ToList();
            return ds.Count > 0 ? string.Join("; ", ds) : "không rõ lỗi";
        }
    }

    /// <summary>Lưu thay đổi theo lô, tách phần tử hỏng thay vì để một phần tử làm hỏng cả lệnh (lỗi của v1).</summary>
    public static class GiaoDich
    {
        /// <summary>
        /// Làm <paramref name="lamMot"/> cho mọi phần tử trong MỘT giao dịch (nhanh: 1 lần lưu khi không có lỗi), trong nhóm giao dịch của lệnh
        /// (tự mở nếu lệnh chưa mở → cả lệnh vẫn là 1 bước Undo, Esc / lỗi hoàn tác được hết).
        /// Phần tử ném ngoại lệ, hoặc làm Revit báo lỗi lúc lưu, được tách ra (theo Id Revit báo, không quy được thì chia đôi lô)
        /// và ghi "Không làm được" kèm thông báo (gộp theo thông báo); phần còn lại vẫn được lưu. Cảnh báo của Revit thành dòng "Cần kiểm".
        /// </summary>
        /// <param name="sauDungLai">Tuỳ chọn: chạy cho từng phần tử SAU MỘT lần dựng lại mô hình của cả lô (vd kiểm / trả lại kích thước)
        /// — thay cho dựng lại sau từng phần tử (chậm, lỗi của v1). Ném ngoại lệ = phần tử đó không đạt, bị tách ra.</param>
        /// <returns>Các phần tử đã lưu thành công.</returns>
        public static List<ElementId> TungPhanTu(NguCanh nc, string tenGiaoDich, IList<ElementId> ids,
            Action<ElementId> lamMot, Func<ElementId, string> moTa, Action<ElementId> sauDungLai = null, Func<string, bool> canhBaoLaLoi = null)
            => Chay(nc, tenGiaoDich, ids, canhBaoLaLoi, (lo, loiMot, loiRieng) =>
            {
                foreach (var id in lo)
                {
                    try { lamMot(id); }
                    catch (Exception ex) when (LaLoiMotPhanTu(ex)) { loiMot[id] = ex.Message; }
                }
                return null;
            }, moTa, sauDungLai);

        /// <summary>
        /// Như <see cref="TungPhanTu"/> nhưng MỖI phần tử làm trong một SubTransaction riêng: phần tử ném lỗi chỉ hoàn tác phần của nó, các phần tử
        /// khác trong lô làm tiếp và lưu luôn — không hoàn tác / làm lại cả lô (anh 21/11: chia cả view lâu, máy yếu giật: dự án thử 32 lần lưu thì 29 lần
        /// hỏng, mỗi lần làm lại cả lô 10 tuyến). Revit từ chối LÚC LƯU: <paramref name="veLo"/> quy phần tử Revit nêu (tap, ống mới, nhánh…) về
        /// phần tử của lô để tách đúng chỗ thay vì chia đôi lô; <paramref name="khiTuChoi"/> cho lệnh biết Revit nói gì (vd học family tap hỏng).
        /// </summary>
        internal static List<ElementId> TungPhanTuRieng(NguCanh nc, string tenGiaoDich, IList<ElementId> ids, Action<ElementId> lamMot, Func<ElementId, string> moTa,
            Action<ElementId> sauDungLai = null, Func<string, bool> canhBaoLaLoi = null, int loToiDa = 0, Func<long, ElementId> veLo = null,
            Action<BatLoiRevit> khiTuChoi = null, bool lamLai = false)
            => Chay(nc, tenGiaoDich, ids, canhBaoLaLoi, (lo, loiMot, loiRieng) =>
            {
                foreach (var id in lo)
                {
                    nc.KiemHuy();
                    using (var st = new SubTransaction(nc.Doc))
                    {
                        st.Start();
                        try
                        {
                            lamMot(id);
                            st.Commit();
                        }
                        catch (Exception ex) when (LaLoiMotPhanTu(ex))
                        {
                            if (st.HasStarted() && !st.HasEnded()) st.RollBack();
                            loiRieng[id] = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
                        }
                    }
                }
                return null;
            }, moTa, sauDungLai, loToiDa, veLo, khiTuChoi, lamLai);

        /// <summary>
        /// Như <see cref="TungPhanTu"/> nhưng làm CẢ LÔ một lần — vd <c>Element.ChangeTypeId(doc, nhóm, type)</c>: Revit dựng lại mô hình
        /// MỘT lần cho cả nhóm thay vì mỗi phần tử một lần (21/11: "cả view" 920 ống + phụ kiện mất 29 s vì đổi từng cái).
        /// <paramref name="lamLo"/> ném lỗi: lô 1 phần tử → phần tử đó "Không làm được"; lô nhiều phần tử → hoàn tác, chia đôi để khoanh.
        /// </summary>
        /// <param name="loToiDa">Số phần tử tối đa mỗi lần lưu (0 = cả danh sách một lần). Việc nặng / dễ lỗi (vd chia đốt) nên chia lô nhỏ:
        /// một phần tử lỗi chỉ làm lại lô của nó, không làm lại cả trăm phần tử.</param>
        internal static List<ElementId> TheoLo(NguCanh nc, string tenGiaoDich, IList<ElementId> ids,
            Action<IList<ElementId>> lamLo, Func<ElementId, string> moTa, Action<ElementId> sauDungLai = null, Func<string, bool> canhBaoLaLoi = null,
            int loToiDa = 0, Func<ElementId,string> kiemSauLuu = null, Action<ElementId,BatLoiRevit,int> thatBai = null)
            => Chay(nc, tenGiaoDich, ids, canhBaoLaLoi, (lo, loiMot, loiRieng) =>
            {
                try { lamLo(lo); return null; }
                catch (Exception ex) when (LaLoiMotPhanTu(ex))
                {
                    if (lo.Count == 1) { loiMot[lo[0]] = ex.Message; return null; }
                    return string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;   // lỗi cả lô → chia đôi
                }
            }, moTa, sauDungLai, loToiDa, kiemSauLuu: kiemSauLuu, thatBai: thatBai);

        /// <summary>Máy chạy chung: <paramref name="lam"/> làm một lô, ghi lỗi từng phần tử vào loiMot; trả câu lỗi khi CẢ LÔ hỏng (cần chia đôi), null nếu không.</summary>
        static List<ElementId> Chay(NguCanh nc, string tenGiaoDich, IList<ElementId> ids, Func<string, bool> canhBaoLaLoi,
            Func<List<ElementId>, Dictionary<ElementId, string>, Dictionary<ElementId, string>, string> lam, Func<ElementId, string> moTa,
            Action<ElementId> sauDungLai, int loToiDa = 0, Func<long, ElementId> veLo = null, Action<BatLoiRevit> khiTuChoi = null, bool lamLai = false, Func<ElementId,string> kiemSauLuu = null, Action<ElementId,BatLoiRevit,int> thatBai = null)
        {
            if (!nc.DangSua) nc.BatDauSua();
            // tiến độ THẬT (anh 21/11): đếm phần tử ĐÃ CÓ KẾT CỤC (lưu xong / ghi không làm được) = tổng − phần còn chờ − lô đang làm;
            // trước lời gọi chặn lâu (dựng lại mô hình, lưu) báo đúng "Revit đang lưu…" — không báo 100 % lúc lô đầu mới bắt đầu.
            // Số hiện là của CẢ LỆNH (NguCanh), chữ không nêu lô / nhóm (anh 23:20: "đừng tính theo nhóm làm")
            nc.BatDauChang(ids.Count, lamLai);
            bool daHong = false;
            var xong = new List<ElementId>();
            var hang = new Stack<List<ElementId>>();
            // lô gốc (chia lô nhỏ): mỗi lô gốc có ngân sách hỏng RIÊNG — lô trước nhiều phần tử lỗi không làm lô sau bị bỏ cả nhóm
            // (dự án thử 21/11: 136 ống "đã thôi chia nhỏ" chỉ vì lỗi dồn liên tiếp từ các lô trước)
            HashSet<List<ElementId>> loGoc = null;
            if (loToiDa > 0 && ids.Count > loToiDa)
            {
                // lô nhỏ, làm theo thứ tự danh sách (đẩy lô cuối vào trước)
                for (int i = (ids.Count - 1) / loToiDa * loToiDa; i >= 0; i -= loToiDa) hang.Push(ids.Skip(i).Take(loToiDa).ToList());
                loGoc = new HashSet<List<ElementId>>(hang);
            }
            else if (ids.Count > 0) hang.Push(ids.ToList());
            int soLanLuu = 0, hongLienTiep = 0, hongTong = 0;
            // chặn chia đôi vô hạn khi lỗi không phụ thuộc phần tử nào: đếm số lần hỏng LIÊN TIẾP (lưu được thì về 0).
            // Chạm ngưỡng thì chỉ NGỪNG CHIA: các lô còn lại vẫn được thử nguyên khối một lần (lưu được = Xong), không bỏ oan lô lành.
            int hongToiDa = 12 + 2 * (int)Math.Ceiling(Math.Log(Math.Max(2, loGoc != null ? loToiDa : ids.Count), 2));
            while (hang.Count > 0)
            {
                nc.KiemHuy();
                var lo = hang.Pop();
                if (loGoc != null && loGoc.Contains(lo)) hongLienTiep = 0;
                int daQuyet = ids.Count - lo.Count - hang.Sum(l => l.Count);
                nc.TienDoChang(tenGiaoDich + (daHong ? " — tách phần tử Revit báo lỗi" : ""), daQuyet);
                var bat = new BatLoiRevit(canhBaoLaLoi);
                var loiMot = new Dictionary<ElementId, string>();
                var loiRieng = new Dictionary<ElementId, string>();
                TransactionStatus st;
                using (var guard = kiemSauLuu == null ? null : new TransactionGroup(nc.Doc, tenGiaoDich))
                {
                if (guard != null && guard.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Không mở được nhóm kiểm tra sau lưu.");
                using (var t = new Transaction(nc.Doc, tenGiaoDich))
                {
                    // Start() ĐẶT LẠI FailureHandlingOptions về mặc định (RevitAPI 2024, Transaction.Start) → gắn bộ bắt lỗi SAU Start.
                    // Gắn trước Start (bản c6ab934) thì lúc Commit không có bộ bắt: Revit bật hộp lỗi giữa lệnh, chọn "Delete Element(s)"
                    // thì phần tử bị XOÁ mà báo cáo vẫn ghi Xong.
                    t.Start();
                    var opt = t.GetFailureHandlingOptions();
                    opt.SetFailuresPreprocessor(bat);
                    opt.SetClearAfterRollback(true);
                    t.SetFailureHandlingOptions(opt);
                    var dhLam = Stopwatch.StartNew();
                    var loiCaLo = lam(lo, loiMot, loiRieng);
                    nc.DoGio.Cong("làm", dhLam.Elapsed);
                    if (loiRieng.Count > 0)
                    {
                        // phần tử hỏng đã hoàn tác RIÊNG (SubTransaction) → ghi không làm được, phần còn lại của lô làm tiếp, không hoàn tác cả lô
                        foreach (var g in loiRieng.GroupBy(kv => kv.Value))
                            GhiKhongLam(nc, g.Select(kv => kv.Key).ToList(), g.Key, moTa);
                        lo = lo.Where(i => !loiRieng.ContainsKey(i)).ToList();
                        daHong = true;
                    }
                    if (loiCaLo != null)
                    {
                        // làm cả lô ném lỗi (vd 1 phần tử không nhận type) → hoàn tác, chia đôi khoanh phần tử gây ra (như Revit từ chối lưu)
                        t.RollBack();
                        daHong = true;
                        hongLienTiep++;
                        hongTong++;
                        if (hongLienTiep >= hongToiDa)
                            GhiKhongLam(nc, lo, CauRevit.Ngan(loiCaLo) + " — đã thôi chia nhỏ, giữ nguyên cả nhóm", moTa);
                        else
                        {
                            int nua = lo.Count / 2;
                            hang.Push(lo.GetRange(nua, lo.Count - nua));
                            hang.Push(lo.GetRange(0, nua));
                        }
                        continue;
                    }
                    if (sauDungLai != null && loiMot.Count == 0 && lo.Count > 0)
                    {
                        nc.TienDoChang(tenGiaoDich + ": Revit đang dựng lại mô hình…", daQuyet, sapChan: true);
                        var dhKiem = Stopwatch.StartNew();
                        nc.Doc.Regenerate();   // RegenerationFailedException thoát ra: tài liệu hỏng, không được đọc tiếp — using hoàn tác
                        foreach (var id in lo)
                        {
                            try { sauDungLai(id); }
                            catch (Exception ex) when (LaLoiMotPhanTu(ex)) { loiMot[id] = ex.Message; }
                        }
                        nc.DoGio.Cong("dựng lại + kiểm", dhKiem.Elapsed);
                    }
                    if (loiMot.Count > 0)
                    {
                        // phần tử hỏng có thể đã bị sửa dở → hoàn tác cả lô rồi chạy lại phần còn lại
                        t.RollBack();
                        daHong = true;
                        foreach (var g in loiMot.GroupBy(kv => kv.Value))
                            GhiKhongLam(nc, g.Select(kv => kv.Key).ToList(), g.Key, moTa);
                        var con = lo.Where(i => !loiMot.ContainsKey(i)).ToList();
                        if (con.Count > 0) hang.Push(con);
                        continue;
                    }
                    nc.TienDoChang(tenGiaoDich + ": Revit đang lưu…", daQuyet, sapChan: true);
                    var dhLuu = Stopwatch.StartNew();
                    st = t.Commit();
                    nc.DoGio.Cong("lưu", dhLuu.Elapsed);
                    soLanLuu++;
                }
                if (st == TransactionStatus.Committed)
                {
                    if (guard != null)
                    {
                        foreach (var id in lo)
                        {
                            var reason = kiemSauLuu(id);
                            if (reason != null) loiMot[id] = reason;
                        }
                        if (loiMot.Count != 0)
                        {
                            if (guard.RollBack() != TransactionStatus.RolledBack)
                                throw new InvalidOperationException("Không hoàn tác được lô đổi kiểu.");
                            daHong = true;
                            foreach (var g in loiMot.GroupBy(kv => kv.Value))
                                GhiKhongLam(nc, g.Select(kv => kv.Key).ToList(), g.Key, moTa);
                            var retry = lo.Where(id => !loiMot.ContainsKey(id)).ToList();
                            if (retry.Count > 0) hang.Push(retry);
                            continue;
                        }
                        if (guard.Assimilate() != TransactionStatus.Committed)
                            throw new InvalidOperationException("Không xác nhận được lô đổi kiểu.");
                    }
                    xong.AddRange(lo);
                    hongLienTiep = 0;
                    GhiCanhBao(nc, bat);
                    continue;
                }
                }
                // Revit từ chối lưu: tìm phần tử gây lỗi (phần tử Revit nêu → phần tử của lô qua veLo: tap / ống mới / nhánh thuộc tuyến nào)
                daHong = true;
                hongLienTiep++;
                hongTong++;
                try { khiTuChoi?.Invoke(bat); }
                catch (Exception ex) { NhatKy.Loi(tenGiaoDich + " (học lỗi lúc lưu)", ex); }
                if(thatBai!=null)
                {
                    if(lo.Count>1)
                    {
                        for(int i=lo.Count-1;i>=0;i--)hang.Push(new List<ElementId>{lo[i]});
                        continue;
                    }
                    thatBai(lo[0],bat,xong.Count);
                }
                var loTap = new HashSet<long>(lo.Select(Compat.Id));
                long VeLo(long i) => veLo?.Invoke(i) is ElementId v ? Compat.Id(v) : i;
                var loiIds = new HashSet<long>(bat.Loi.SelectMany(l => l.Ids).Select(VeLo).Where(loTap.Contains));
                if (loiIds.Count == 0 && lo.Count > 1 && hongLienTiep < hongToiDa)
                {
                    // Revit báo lỗi ở phần tử NGOÀI lô (vd cút / tê nối với ống vừa đổi, thấy thật 21/11) → tách các phần tử trong lô NỐI TRỰC TIẾP
                    // với nó thành lô nhỏ riêng, phần còn lại lưu luôn — thay cho chia đôi lô lớn nhiều lần (mỗi lần lưu hỏng tốn cả giây)
                    var ke = new HashSet<long>();
                    var ngoaiLo = bat.Loi.SelectMany(l => l.Ids).Distinct().Where(i => !loTap.Contains(i)).ToList();
                    foreach (var ngoai in ngoaiLo)
                        foreach (var lan in NoiTrucTiep(nc.Doc, ngoai)) if (loTap.Contains(lan)) ke.Add(lan);
                    if (ke.Count == 0)   // cách 2 bước: vd tap → ống nó gắn → cút / côn trong lô làm ống ngắn lại
                        foreach (var ngoai in ngoaiLo)
                            foreach (var lan1 in NoiTrucTiep(nc.Doc, ngoai).ToList())
                                foreach (var lan2 in NoiTrucTiep(nc.Doc, lan1)) if (loTap.Contains(lan2)) ke.Add(lan2);
                    if (ke.Count > 0 && ke.Count < lo.Count)
                    {
                        hang.Push(lo.Where(i => ke.Contains(Compat.Id(i))).ToList());   // lô nghi vấn: hỏng tiếp thì tự chia nhỏ / báo lỗi
                        hang.Push(lo.Where(i => !ke.Contains(Compat.Id(i))).ToList());  // phần lành: lấy ra trước
                        continue;
                    }
                }
                if (loiIds.Count > 0)
                {
                    foreach (var g in lo.Where(i => loiIds.Contains(Compat.Id(i))).GroupBy(i => LoiCua(bat, Compat.Id(i), VeLo)))
                        GhiKhongLam(nc, g.ToList(), CauRevit.Dau + g.Key, moTa);
                    var con = lo.Where(i => !loiIds.Contains(Compat.Id(i))).ToList();
                    if (con.Count > 0) hang.Push(con);
                }
                else if (lo.Count == 1)
                {
                    GhiKhongLam(nc, lo, CauRevit.Dau + TatCaLoi(bat), moTa);
                }
                else if (hongLienTiep >= hongToiDa)
                {
                    GhiKhongLam(nc, lo, CauRevit.Dau + TatCaLoi(bat) + " — đã thôi chia nhỏ, giữ nguyên cả nhóm", moTa);
                }
                else
                {
                    // lỗi nằm ở phần tử liên quan (vd phụ kiện đang nối) → chia đôi lô để khoanh phần tử gây ra
                    int nua = lo.Count / 2;
                    hang.Push(lo.GetRange(nua, lo.Count - nua));
                    hang.Push(lo.GetRange(0, nua));
                }
            }
            nc.TienDoChang(tenGiaoDich, ids.Count);
            nc.DoGio.Ghi("số lần lưu", soLanLuu);
            if (hongTong > 0) nc.DoGio.Ghi("lần lưu bị Revit từ chối", hongTong);
            return xong;
        }

        /// <summary>Id các phần tử nối TRỰC TIẾP (qua đầu nối MEP) với phần tử <paramref name="id"/>; rỗng nếu không phải phần tử MEP.</summary>
        static IEnumerable<long> NoiTrucTiep(Document doc, long id)
        {
            var e = doc.GetElement(Compat.Id(id));
            var cm = (e as MEPCurve)?.ConnectorManager ?? (e as FamilyInstance)?.MEPModel?.ConnectorManager;
            if (cm == null) yield break;
            foreach (Connector k in cm.Connectors)
            {
                // đầu nối logic (thiết bị, miệng gió) hỏi IsConnected là Revit ném lỗi
                if ((k.ConnectorType & ConnectorType.Physical) == 0 || !k.IsConnected) continue;
                foreach (Connector r in k.AllRefs)
                    if (r.Owner != null && !r.Owner.Id.Equals(e.Id)) yield return Compat.Id(r.Owner.Id);
            }
        }

        /// <summary>Ngoại lệ chỉ của MỘT phần tử (tách phần tử đó ra). Huỷ lệnh, hết bộ nhớ, tài liệu hỏng sau regenerate → thoát ra ngoài.</summary>
        internal static bool LaLoiMotPhanTu(Exception ex)
            => !(ex is HuyLenhException) && !(ex is OutOfMemoryException) && !(ex is Autodesk.Revit.Exceptions.RegenerationFailedException);

        static void GhiKhongLam(NguCanh nc, IList<ElementId> ds, string lyDo, Func<ElementId, string> moTa)
            => nc.BaoCao.KhongLam(ds.Count == 1 ? moTa(ds[0]) : ds.Count + " phần tử", lyDo, ds.Select(Compat.Id));

        static void GhiCanhBao(NguCanh nc, BatLoiRevit bat)
        {
            // cảnh báo chỉ đúng khi thay đổi được GIỮ → hoàn tác cả lệnh thì dòng này bị bỏ
            foreach (var g in bat.CanhBao.GroupBy(c => CauRevit.Ngan(c.NoiDung)))
                nc.BaoCao.CanKiem("Revit cảnh báo", g.Key, g.SelectMany(c => c.Ids), null, chiKhiGiuThayDoi: true);
        }

        static string LoiCua(BatLoiRevit bat, long id, Func<long, long> veLo = null)
        {
            var ds = bat.Loi.Where(l => l.Ids.Any(x => x == id || (veLo != null && veLo(x) == id))).Select(l => l.NoiDung).ToList();
            return ds.Count > 0 ? CauRevit.Ngan(ds) : TatCaLoi(bat);
        }

        static string TatCaLoi(BatLoiRevit bat) => CauRevit.Ngan(bat.Loi.Select(l => l.NoiDung));
    }
}
