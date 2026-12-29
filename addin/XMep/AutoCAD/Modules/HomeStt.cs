using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using XEnterprise.Mep.AutoCAD.Core;

namespace XEnterprise.Mep.AutoCAD.Modules
{
    /// <summary>
    /// X-MEP - STT tuyến ống phục vụ bốc khối lượng: đánh STT + dim theo thứ tự bấm (XE_STT),
    /// cập nhật lại bảng sau khi sửa/xoá/chèn STT (XE_CAPNHATSTT), kiểm số trùng / thiếu (XE_STTKIEM).
    /// Mỗi STT là 1 TEXT mang XData "XMEP_STT": handle đường + chỉ số đoạn + nhãn kích thước + handle dim (+ vòng tròn).
    /// </summary>
    public static class HomeStt
    {
        public static readonly LayerDef LayerStt = new LayerDef("XE-STT", 2, null, "Số thứ tự đoạn ống (XE_STT)");
        public static readonly LayerDef LayerSttDim = new LayerDef("XE-STT-DIM", 1, null, "Dim chiều dài đoạn ống (XE_STT)");

        /// <summary>Tên RegApp của XData gắn trên chữ STT.</summary>
        public const string XApp = "XMEP_STT";

        /// <summary>Kiểu dim chuẩn của người dùng; bản vẽ không có thì dùng DIMSTYLE hiện hành.</summary>
        const string DimStyleChuan = "PL-DIM-50";

        /// <summary>Gõ ký tự này ở câu hỏi chuỗi để lấy chuỗi rỗng (Enter = giữ giá trị cũ).</summary>
        const string BlankMark = "~";

        const int SoMax = 999999;

        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // ================================================================== XE_STT

        [CommandMethod("XE_STT", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 310, "STT", "Đánh STT + dim tuyến ống",
            Help = "Nhập số bắt đầu (tự nhớ số tiếp theo), tiền tố (~ = bỏ trống), kiểu Chu/Tron (số trong vòng tròn) và có ghi dim không; "
                 + "rồi bấm lần lượt từng đoạn Line/Polyline/Arc theo thứ tự muốn đánh (trục chính trước, rồi từng nhánh). "
                 + "STT đặt giữa đoạn, dim dọc đoạn ở phía đối diện (kiểu PL-DIM-50 nếu bản vẽ có, không thì kiểu dim hiện hành); "
                 + "Undo = gỡ STT vừa đặt, Enter = xong. Mỗi STT nhớ đoạn ống + nhãn kích thước gần nhất để XE_CAPNHATSTT xuất bảng.")]
        public static void DanhStt() => Cad.Run("XE_STT", () =>
        {
            int start = Ask.Int("Số bắt đầu", 1, 0, SoMax, "home.stt.so");
            string prefix = AskOpt("Tiền tố", "home.stt.tien");
            bool tron = Kw("Kiểu STT", "home.stt.kieu", "Chu", "Chu", "Tron") == "Tron";
            bool withDim = Kw("Ghi dim chiều dài", "home.stt.dim", "Co", "Co", "Khong") == "Co";

            // dữ liệu đọc 1 lần: chữ kích thước quanh ống, các đoạn đã có STT, tên kiểu dim
            List<SizeText> sizes = null;
            Dictionary<string, string> existing = null;
            string dimStyleName = null;
            Cad.Tx((tr, db, space) =>
            {
                sizes = CollectSizeTexts(tr, db);
                existing = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var it in ScanStt(tr, db))
                    if (!string.IsNullOrEmpty(it.Link.Curve)) existing[SegKey(it.Link.Curve, it.Link.Index)] = it.Label;
                if (withDim) DimStyleId(tr, db, out dimStyleName);
            });
            if (withDim)
                Cad.Msg("Dim dùng kiểu " + dimStyleName + (string.Equals(dimStyleName, DimStyleChuan, StringComparison.OrdinalIgnoreCase)
                    ? "." : " (bản vẽ chưa có kiểu " + DimStyleChuan + ")."));

            double findDist = Settings.Paper(10);
            var placed = new List<Placed>();
            long cur = start;
            try
            {
                while (true)
                {
                    string label = prefix + cur.ToString(IC);
                    ObjectId curveId; int index;
                    var k = PickSegment("Chọn đoạn ống cho STT \"" + label + "\" (Enter = xong)", placed.Count > 0, out curveId, out index);
                    if (k == PickKind.Enter) break;
                    if (k == PickKind.Undo)
                    {
                        var last = placed[placed.Count - 1];
                        placed.RemoveAt(placed.Count - 1);
                        Cad.Tx((tr, db, space) =>
                        {
                            foreach (var id in new[] { last.Text, last.Circle, last.Dim })
                            {
                                if (id.IsNull || id.IsErased) continue;
                                var o = tr.GetObject(id, OpenMode.ForWrite, false, true);
                                o.Erase();
                            }
                        });
                        existing.Remove(last.Key);
                        cur = last.Num;
                        Settings.Set("nho.home.stt.so", (int)cur);
                        Cad.Msg("Đã gỡ STT \"" + last.Label + "\".");
                        continue;
                    }

                    Placed p = null;
                    string note = null;
                    Cad.Tx((tr, db, space) =>
                    {
                        var c = tr.GetObject(curveId, OpenMode.ForRead) as Curve;
                        var s = c == null ? null : SegOf(c, index);
                        if (s == null || s.Length < 1e-9) { note = "Đoạn dài bằng 0 - bỏ qua, chọn đoạn khác."; return; }
                        string key = SegKey(c.Handle.ToString(), s.Index);
                        string had;
                        if (existing.TryGetValue(key, out had)) note = "Lưu ý: đoạn này đã có STT \"" + had + "\" - chiều dài sẽ bị tính 2 lần (gõ Undo để gỡ).";
                        string size = FindSize(sizes, s, findDist);
                        p = Place(tr, db, space, s, label, prefix, tron, withDim, size);
                        p.Num = cur;
                        p.Key = key;
                        Cad.Msg("STT " + label + ": dài " + Settings.ToMeter(s.Length).ToString("0.000", IC) + " m"
                                + (size.Length > 0 ? ", kích thước " + size : ", chưa thấy nhãn kích thước gần đoạn")
                                + (withDim && p.Dim.IsNull ? " (không ghi được dim cho đoạn này)" : "") + ".");
                    });
                    if (note != null) Cad.Msg(note);
                    if (p == null) continue;
                    placed.Add(p);
                    existing[p.Key] = label;
                    cur++;
                    Settings.Set("nho.home.stt.so", (int)Math.Min(SoMax, cur));
                }
            }
            catch (CancelException)
            {
                Cad.Msg("Đã đánh " + placed.Count + " STT (giữ nguyên). Số tiếp theo: " + prefix + cur.ToString(IC) + ".");
                throw;
            }
            Cad.Msg("Đã đánh " + placed.Count + " STT. Số tiếp theo: " + prefix + cur.ToString(IC) + ".");
        });

        // ================================================================== XE_CAPNHATSTT

        [CommandMethod("XE_CAPNHATSTT", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 320, "STT", "Cập nhật STT + xuất bảng",
            Help = "Quét mọi STT do XE_STT đặt trong không gian hiện hành: đọc số đang ghi (kể cả đã sửa tay), đo lại chiều dài đoạn ống, dò lại nhãn kích thước, "
                 + "tuỳ chọn sửa dim theo đường đã đổi. Báo STT trùng, thiếu số, đường đã bị xoá (khoanh đỏ trên layer XE-DANHDAU), "
                 + "rồi xuất bảng STT (sắp 1, 2, ... 10, 12, 12a) và bảng tổng chiều dài theo kích thước ra bảng AutoCAD hoặc Excel.")]
        public static void CapNhatStt() => Cad.Run("XE_CAPNHATSTT", () =>
        {
            bool updDim = Kw("Cập nhật dim theo đường hiện tại", "home.capnhatstt.dim", "Co", "Co", "Khong") == "Co";

            var items = new List<SttItem>();
            int dimMod = 0, dimLost = 0, sizeChg = 0;
            double tol = Math.Max(1e-6, Settings.Mm(0.5));
            var marker = new Marker();
            Cad.Tx((tr, db, space) =>
            {
                items = ScanStt(tr, db);
                if (items.Count == 0) return;
                var sizes = CollectSizeTexts(tr, db);
                string dimLayer = null;
                foreach (var it in items)
                {
                    var link = it.Link;
                    var cid = IdOf(db, link.Curve);
                    Seg s = null;
                    if (cid.IsNull) it.Lost = "đường đã bị xoá";
                    else
                    {
                        var c = tr.GetObject(cid, OpenMode.ForRead) as Curve;
                        s = c == null ? null : SegOf(c, link.Index);
                        if (s == null) it.Lost = "đoạn không còn (polyline đã bớt đỉnh)";
                    }
                    if (s == null)
                    {
                        marker.Mark(tr, db, space, it);
                        continue;
                    }
                    it.Length = s.Length;
                    it.Layer = s.Layer;
                    bool changed = false;
                    string size = FindSize(sizes, s, Settings.Paper(10));
                    if (size.Length == 0) size = link.Size ?? ""; // không dò thấy: giữ nhãn đã lưu
                    if (!string.Equals(size, link.Size ?? "", StringComparison.Ordinal)) { link.Size = size; changed = true; sizeChg++; }
                    it.Size = size;

                    if (updDim && !string.IsNullOrEmpty(link.Dim))
                    {
                        var did = IdOf(db, link.Dim);
                        if (did.IsNull) dimLost++;
                        else
                        {
                            if (dimLayer == null) dimLayer = LayerSttDim.Ensure(tr, db);
                            int r = UpdateDim(tr, db, space, did, s, link, dimLayer, tol);
                            if (r > 0) dimMod++;
                            if (r == 2) changed = true;
                        }
                    }
                    if (changed)
                    {
                        var e = tr.GetObject(it.Id, OpenMode.ForWrite, false, true);
                        e.XData = ToXData(link);
                    }
                }
            });
            if (items.Count == 0) { Cad.Msg("Không có STT nào do XE_STT đặt trong không gian hiện hành."); return; }

            Cad.Msg("Đã quét " + items.Count + " STT.");
            if (sizeChg > 0) Cad.Msg("Nhãn kích thước thay đổi: " + sizeChg + " STT.");
            if (updDim) Cad.Msg("Dim đã sửa theo đường: " + dimMod + "." + (dimLost > 0 ? " Dim đã bị xoá tay (không vẽ lại): " + dimLost + "." : ""));

            var lost = items.Where(i => i.Lost != null).ToList();
            if (lost.Count > 0)
            {
                Cad.Msg("CẢNH BÁO: " + lost.Count + " STT mất đường ống (đã khoanh đỏ, layer " + Layers.DanhDau.Name + "):");
                foreach (var i in lost.OrderBy(x => x, SttOrder.Instance).Take(50)) Cad.Msg("  STT \"" + i.Label + "\" - " + i.Lost + " - tại " + Xy(i.Pos));
            }

            // STT trùng (cùng tiền tố + số + hậu tố)
            var dups = items.GroupBy(i => i.Key, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
                            .OrderBy(g => g.First(), SttOrder.Instance).ToList();
            if (dups.Count > 0)
            {
                Cad.Msg("STT TRÙNG: " + dups.Count + " số (đã khoanh đỏ):");
                foreach (var g in dups.Take(50))
                    Cad.Msg("  \"" + g.First().Label + "\" x" + g.Count() + ": " + string.Join("  ", g.Select(i => Xy(i.Pos))));
                Cad.Tx((tr, db, space) =>
                {
                    foreach (var g in dups) foreach (var i in g) marker.Mark(tr, db, space, i);
                });
            }
            else Cad.Msg("Không có STT trùng.");

            // thiếu số trong từng nhóm tiền tố
            bool anyMissing = false;
            foreach (var g in items.Where(i => i.Num.HasValue).GroupBy(i => i.Pre.ToUpperInvariant()).OrderBy(g => g.Key, NaturalCmp.Instance))
            {
                var nums = new SortedSet<long>(g.Select(i => i.Num.Value));
                var gaps = Gaps(nums);
                if (gaps.Count == 0) continue;
                anyMissing = true;
                string pre = g.First().Pre;
                Cad.Msg("Thiếu số" + (pre.Length > 0 ? " (tiền tố \"" + pre + "\")" : "") + " trong khoảng " + nums.Min + ".." + nums.Max + ": " + FormatRanges(gaps));
            }
            if (!anyMissing) Cad.Msg("Không thiếu số nào.");
            int notNum = items.Count(i => !i.Num.HasValue);
            if (notNum > 0) Cad.Msg("Có " + notNum + " STT không đọc được số (chữ đã sửa thành: " + string.Join(", ", items.Where(i => !i.Num.HasValue).Take(10).Select(i => "\"" + i.Label + "\"")) + ").");

            // 1 đoạn ống mang nhiều STT -> chiều dài bị tính nhiều lần
            var multi = items.Where(i => i.Lost == null).GroupBy(i => SegKey(i.Link.Curve, i.Link.Index), StringComparer.OrdinalIgnoreCase)
                             .Where(g => g.Count() > 1).ToList();
            foreach (var g in multi.Take(30))
                Cad.Msg("Lưu ý: 1 đoạn ống có " + g.Count() + " STT (" + string.Join(", ", g.OrderBy(x => x, SttOrder.Instance).Select(i => "\"" + i.Label + "\"")) + ") - chiều dài bị tính " + g.Count() + " lần.");
            if (marker.Added > 0) Cad.Msg("Đã khoanh " + marker.Added + " vòng đỏ mới trên layer " + Layers.DanhDau.Name + " (xoá bằng XE_XOADAU hoặc xoá layer).");

            // bảng STT
            var sorted = items.OrderBy(i => i, SttOrder.Instance).ToList();
            var rows = new List<object[]>();
            foreach (var i in sorted)
            {
                if (i.Lost != null) rows.Add(new object[] { i.Label, i.Link.Size ?? "", "", "(" + i.Lost + ")" });
                else rows.Add(new object[] { i.Label, i.Size, Math.Round(Settings.ToMeter(i.Length), 3), i.Layer });
            }
            // tổng theo kích thước: nối ngay dưới bảng STT (1 bảng, chỉ hỏi xuất 1 lần)
            int nAll = 0; double lAll = 0; bool head = false;
            foreach (var g in sorted.Where(i => i.Lost == null).GroupBy(i => i.Size ?? "", StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key.Length == 0 ? 1 : 0).ThenBy(g => g.Key, NaturalCmp.Instance))
            {
                if (!head) { rows.Add(new object[] { "Σ", "TỔNG THEO KÍCH THƯỚC", "", "Số đoạn" }); head = true; }
                int n = g.Count();
                double l = g.Sum(i => i.Length);
                nAll += n; lAll += l;
                rows.Add(new object[] { "Σ", g.Key.Length > 0 ? g.Key : "(chưa rõ kích thước)", Math.Round(Settings.ToMeter(l), 3), n });
            }
            if (head) rows.Add(new object[] { "Σ", "TỔNG", Math.Round(Settings.ToMeter(lAll), 3), nAll });
            Report.Show("BẢNG STT ĐOẠN ỐNG", new[] { "STT", "Kích thước", "Chiều dài (m)", "Layer" }, rows, "BangSTT");
        });

        // ================================================================== XE_STTKIEM

        [CommandMethod("XE_STTKIEM", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 330, "STT", "Kiểm STT trùng / thiếu",
            Help = "Nhập tiền tố lọc (VD S- ; gõ ~ = không lọc, khi đó chỉ lấy chữ là số trơn như 12, 12a), chọn chữ (Enter = cả không gian hiện hành). "
                 + "In các số trùng kèm toạ độ và khoanh đỏ trên layer XE-DANHDAU, in các số còn thiếu trong khoảng nhỏ nhất..lớn nhất. "
                 + "Dùng được cho mọi chữ STT, không cần đặt bằng XE_STT.")]
        public static void KiemStt() => Cad.Run("XE_STTKIEM", () =>
        {
            string pre = AskOpt("Tiền tố lọc", "home.sttkiem.tien");
            var ids = Ask.SelectOrAll("Chọn chữ STT cần kiểm", Ask.TypeFilter("TEXT,MTEXT"));
            if (ids.Length == 0) { Cad.Msg("Không có chữ nào."); return; }

            var list = new List<SttItem>();
            int skip = 0;
            using (var tr = Cad.Db.TransactionManager.StartTransaction())
            {
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (!(e is DBText) && !(e is MText)) continue;
                    string text = CleanCodes(PlainText(e)).Trim();
                    long num; string suf;
                    if (!ParseKiem(text, pre, out num, out suf)) { skip++; continue; }
                    list.Add(new SttItem { Id = id, Label = text, Pre = pre, Num = num, Suf = suf, Pos = CenterOf(e), Height = HeightOf(e) });
                }
                tr.Commit();
            }
            if (list.Count == 0)
            {
                Cad.Msg("Không có chữ nào dạng STT" + (pre.Length > 0 ? " bắt đầu bằng \"" + pre + "\"" : " (số trơn, có thể kèm 1-2 chữ cái như 12a)")
                        + " trong " + ids.Length + " chữ đã chọn.");
                return;
            }
            var nums = new SortedSet<long>(list.Select(i => i.Num.Value));
            Cad.Msg("Đã đọc " + list.Count + " STT" + (pre.Length > 0 ? " tiền tố \"" + pre + "\"" : "") + ", từ " + nums.Min + " đến " + nums.Max
                    + (skip > 0 ? " (bỏ qua " + skip + " chữ không phải STT)" : "") + ".");

            var dups = list.GroupBy(i => i.Key, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
                           .OrderBy(g => g.First(), SttOrder.Instance).ToList();
            if (dups.Count > 0)
            {
                Cad.Msg("SỐ TRÙNG: " + dups.Count + " (đã khoanh đỏ, layer " + Layers.DanhDau.Name + "):");
                int shown = 0;
                foreach (var g in dups)
                {
                    if (shown++ >= 50) { Cad.Msg("  ... còn " + (dups.Count - 50) + " số trùng nữa."); break; }
                    Cad.Msg("  " + g.First().Label + " x" + g.Count() + ": " + string.Join("  ", g.Select(i => Xy(i.Pos))));
                }
                var marker = new Marker();
                Cad.Tx((tr, db, space) =>
                {
                    foreach (var g in dups) foreach (var i in g) marker.Mark(tr, db, space, i);
                });
            }
            else Cad.Msg("Không có số trùng.");

            var gaps = Gaps(nums);
            if (gaps.Count > 0)
            {
                long miss = gaps.Sum(r => r.Item2 - r.Item1 + 1);
                Cad.Msg("THIẾU " + miss + " số trong khoảng " + nums.Min + ".." + nums.Max + ": " + FormatRanges(gaps));
            }
            else Cad.Msg("Không thiếu số nào trong khoảng " + nums.Min + ".." + nums.Max + ".");
        });

        // ================================================================== DỮ LIỆU

        /// <summary>Liên kết lưu trong XData của chữ STT.</summary>
        sealed class Link
        {
            public string Curve;       // handle đường (hex)
            public int Index = -1;     // chỉ số đoạn polyline; -1 = Line/Arc
            public string Size = "";   // nhãn kích thước dò được lúc đặt / cập nhật
            public string Prefix = ""; // tiền tố lúc đặt
            public string Dim;         // handle dim (null = không có)
            public string Circle;      // handle vòng tròn (kiểu Tron)
        }

        sealed class SttItem
        {
            public ObjectId Id;
            public string Label;
            public Link Link;
            public Point3d Pos;
            public double Height;
            // số đọc từ chữ
            public string Pre = "", Suf = "";
            public long? Num;
            // kết quả cập nhật
            public string Lost, Size = "", Layer = "";
            public double Length;

            public string Key => Num.HasValue ? Pre.Trim().ToUpperInvariant() + "\u0001" + Num.Value.ToString(IC) + "\u0001" + Suf.Trim().ToUpperInvariant()
                                              : "\u0002" + (Label ?? "").ToUpperInvariant();
        }

        sealed class Placed
        {
            public ObjectId Text, Circle, Dim;
            public long Num;
            public string Label, Key;
        }

        /// <summary>1 đoạn đường đã chọn (WCS).</summary>
        sealed class Seg
        {
            public int Index = -1;
            public bool IsArc;
            public Point3d A, B, Mid, Center;
            public Vector3d Dir;
            public double Length;
            public string Layer, Handle;
            public List<Point2d> Poly = new List<Point2d>();
        }

        sealed class SizeText
        {
            public Point2d P;
            public string Size;
        }

        static string SegKey(string handle, int index) => (handle ?? "").ToUpperInvariant() + "#" + index.ToString(IC);

        // ------------------------------------------------------------------ chọn đoạn (có Undo, trả chỉ số đoạn)

        enum PickKind { Ok, Enter, Undo }

        /// <summary>
        /// Như Ask.SegmentOrEnter nhưng có từ khoá Undo và trả về chỉ số đoạn polyline (Core chưa có 2 thứ này).
        /// </summary>
        static PickKind PickSegment(string msg, bool allowUndo, out ObjectId id, out int index)
        {
            id = ObjectId.Null; index = -1;
            while (true)
            {
                // không lọc kiểu ngay ở câu hỏi: bấm trúng chữ STT / dim / nhãn nằm sát ống thì tự lấy đường gần nhất
                var o = new PromptEntityOptions("\n" + msg) { AllowNone = true };
                if (allowUndo) { o.Keywords.Add("Undo"); o.AppendKeywordsToMessage = true; }
                var r = Cad.Ed.GetEntity(o);
                if (r.Status == PromptStatus.None) return PickKind.Enter;
                if (r.Status == PromptStatus.Keyword) return allowUndo ? PickKind.Undo : PickKind.Enter;
                if (r.Status == PromptStatus.Cancel) throw new CancelException();
                if (r.Status != PromptStatus.OK) { Cad.Msg("Không trúng đối tượng nào, chọn lại."); continue; }
                var pick = Ask.ToWcs(r.PickedPoint);
                id = IsSegCurve(r.ObjectId) ? r.ObjectId : NearestCurve(pick, Settings.Paper(3));
                if (id.IsNull) { Cad.Msg("Chỉ chọn Line / Polyline / Arc (bấm gần đường ống hơn)."); continue; }
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    var pl = tr.GetObject(id, OpenMode.ForRead) as Polyline;
                    if (pl != null && pl.NumberOfVertices > 1)
                    {
                        var cp = pl.GetClosestPointTo(new Point3d(pick.X, pick.Y, pl.StartPoint.Z), false);
                        Point3d a, b;
                        index = Geo.NearestSegment(pl, cp, out a, out b);
                    }
                    tr.Commit();
                }
                return PickKind.Ok;
            }
        }

        static bool IsSegCurve(ObjectId id)
        {
            if (id.IsNull) return false;
            string dxf;
            try { dxf = id.ObjectClass.DxfName; } catch { return false; }
            return dxf == "LINE" || dxf == "LWPOLYLINE" || dxf == "ARC";
        }

        /// <summary>Line / Polyline / Arc trong không gian hiện hành gần điểm bấm nhất (mặt bằng XY), trong khoảng maxDist. Không có -> Null.</summary>
        static ObjectId NearestCurve(Point3d pick, double maxDist)
        {
            var best = ObjectId.Null;
            double bd = maxDist;
            var db = Cad.Db;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForRead);
                foreach (ObjectId cid in space)
                {
                    if (!IsSegCurve(cid)) continue;
                    var c = tr.GetObject(cid, OpenMode.ForRead) as Curve;
                    if (c == null) continue;
                    try
                    {
                        var cp = c.GetClosestPointTo(new Point3d(pick.X, pick.Y, c.StartPoint.Z), false);
                        double d = Math.Sqrt((cp.X - pick.X) * (cp.X - pick.X) + (cp.Y - pick.Y) * (cp.Y - pick.Y));
                        if (d <= bd) { bd = d; best = cid; }
                    }
                    catch (Autodesk.AutoCAD.Runtime.Exception) { }
                }
                tr.Commit();
            }
            return best;
        }

        /// <summary>Hình học 1 đoạn: Line / Arc nguyên (index bỏ qua) hoặc đoạn thứ index của polyline. Không hợp lệ -> null.</summary>
        static Seg SegOf(Curve c, int index)
        {
            var s = new Seg { Layer = c.Layer, Handle = c.Handle.ToString() };
            try
            {
                if (c is Line l)
                {
                    s.A = l.StartPoint; s.B = l.EndPoint; s.Length = l.Length;
                    s.Mid = Geo.Mid(s.A, s.B);
                    s.Dir = s.B - s.A;
                    s.Poly.Add(To2(s.A)); s.Poly.Add(To2(s.B));
                }
                else if (c is Arc a)
                {
                    s.IsArc = true;
                    s.A = a.StartPoint; s.B = a.EndPoint; s.Center = a.Center; s.Length = a.Length;
                    s.Mid = a.GetPointAtDist(a.Length / 2);
                    s.Dir = a.GetFirstDerivative(s.Mid);
                    for (int k = 0; k <= 16; k++) s.Poly.Add(To2(a.GetPointAtDist(a.Length * k / 16.0)));
                }
                else if (c is Polyline pl)
                {
                    int n = pl.NumberOfVertices;
                    int segs = pl.Closed ? n : n - 1;
                    if (n < 2 || index < 0 || index >= segs) return null;
                    s.Index = index;
                    s.A = pl.GetPoint3dAt(index);
                    s.B = pl.GetPoint3dAt((index + 1) % n);
                    double bulge = pl.GetBulgeAt(index);
                    double chord = s.A.DistanceTo(s.B);
                    if (Math.Abs(bulge) > 1e-9 && chord > 1e-12)
                    {
                        s.IsArc = true;
                        double sweep = 4 * Math.Atan(Math.Abs(bulge));
                        double rad = chord / (2 * Math.Sin(sweep / 2));
                        s.Length = rad * sweep;
                        s.Center = pl.GetArcSegmentAt(index).Center;
                        s.Mid = pl.GetPointAtParameter(index + 0.5);
                        s.Dir = pl.GetFirstDerivative(index + 0.5);
                        for (int k = 0; k <= 16; k++) s.Poly.Add(To2(pl.GetPointAtParameter(index + k / 16.0)));
                    }
                    else
                    {
                        s.Length = chord;
                        s.Mid = Geo.Mid(s.A, s.B);
                        s.Dir = s.B - s.A;
                        s.Poly.Add(To2(s.A)); s.Poly.Add(To2(s.B));
                    }
                }
                else return null;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception) { return null; }
            s.Dir = new Vector3d(s.Dir.X, s.Dir.Y, 0);
            s.Dir = s.Dir.Length < 1e-12 ? Vector3d.XAxis : s.Dir.GetNormal();
            return s;
        }

        static Point2d To2(Point3d p) => new Point2d(p.X, p.Y);

        // ------------------------------------------------------------------ đặt STT + dim

        static Placed Place(Transaction tr, Database db, BlockTableRecord space, Seg s, string label, string prefix, bool tron, bool withDim, string size)
        {
            string layer = LayerStt.Ensure(tr, db);
            EnsureRegApp(tr, db);
            double h = Settings.TextHeight;
            double off = Settings.Paper(1.5);
            double ang = Geo.ReadableAngle(Math.Atan2(s.Dir.Y, s.Dir.X));
            var up = new Vector3d(-Math.Sin(ang), Math.Cos(ang), 0);
            var p = new Placed { Label = label };
            DBText t;
            if (!tron)
            {
                t = Draw.AddText(tr, db, space, label, s.Mid + up * off, h, ang, layer, TextHorizontalMode.TextCenter, TextVerticalMode.TextBottom);
            }
            else
            {
                // đo bề rộng chữ khi chưa xoay rồi mới dời + xoay về chỗ
                t = Draw.AddText(tr, db, space, label, s.Mid, h, 0, layer, TextHorizontalMode.TextCenter, TextVerticalMode.TextVerticalMid);
                double w = 0;
                try { var ext = t.GeometricExtents; w = ext.MaxPoint.X - ext.MinPoint.X; } catch { w = 0; }
                if (w <= 1e-9) w = Math.Max(1, label.Length) * h * 0.6;
                double r = Math.Max(h * 0.85, w / 2 + h * 0.45);
                var center = s.Mid + up * (off + r);
                t.TransformBy(Matrix3d.Rotation(ang, Vector3d.ZAxis, center) * Matrix3d.Displacement(center - s.Mid));
                var circle = Draw.AddCircle(tr, db, space, center, r, layer);
                p.Circle = circle.ObjectId;
            }
            p.Text = t.ObjectId;
            if (withDim)
            {
                var d = MakeDim(tr, db, space, s, -up, LayerSttDim.Ensure(tr, db));
                if (d != null) p.Dim = d.ObjectId;
            }
            var link = new Link
            {
                Curve = s.Handle,
                Index = s.Index,
                Size = size ?? "",
                Prefix = prefix ?? "",
                Dim = p.Dim.IsNull ? null : tr.GetObject(p.Dim, OpenMode.ForRead).Handle.ToString(),
                Circle = p.Circle.IsNull ? null : tr.GetObject(p.Circle, OpenMode.ForRead).Handle.ToString(),
            };
            t.XData = ToXData(link);
            return p;
        }

        /// <summary>Dim thẳng hàng đoạn (AlignedDimension) / dim cung (ArcDimension), lệch Settings.Paper(6) về phía 'side'.</summary>
        static Dimension MakeDim(Transaction tr, Database db, BlockTableRecord space, Seg s, Vector3d side, string layer)
        {
            string styleName;
            var styleId = DimStyleId(tr, db, out styleName);
            double off = Settings.Paper(6);
            Dimension d;
            try
            {
                if (!s.IsArc)
                {
                    if (s.Length < 1e-9) return null;
                    d = new AlignedDimension(s.A, s.B, s.Mid + side * off, "", styleId);
                }
                else
                {
                    var radial = s.Mid - s.Center;
                    double rad = radial.Length;
                    if (rad < 1e-9) return null;
                    var outDir = radial.GetNormal();
                    bool outward = outDir.DotProduct(side) >= 0;
                    double rr = outward ? rad + off : rad - off;
                    if (rr < rad * 0.3) rr = rad + off; // cung nhỏ: dim ra phía ngoài
                    d = new ArcDimension(s.Center, s.A, s.B, s.Center + outDir * rr, "", styleId);
                }
                d.SetDatabaseDefaults(db);
                d.DimensionStyle = styleId;
                d.Layer = layer;
                Draw.Add(tr, space, d);
                try { d.RecomputeDimensionBlock(true); } catch { }
                return d;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex)
            {
                Log.Info("XE_STT: không tạo được dim (" + ex.ErrorStatus + ")");
                return null;
            }
        }

        static ObjectId DimStyleId(Transaction tr, Database db, out string name)
        {
            var dst = (DimStyleTable)tr.GetObject(db.DimStyleTableId, OpenMode.ForRead);
            if (dst.Has(DimStyleChuan))
            {
                var id = dst[DimStyleChuan];
                if (!id.IsErased) { name = ((DimStyleTableRecord)tr.GetObject(id, OpenMode.ForRead)).Name; return id; }
            }
            var cur = db.Dimstyle;
            name = ((DimStyleTableRecord)tr.GetObject(cur, OpenMode.ForRead)).Name;
            return cur;
        }

        /// <summary>
        /// Sửa dim theo đoạn hiện tại. 0 = không đổi; 1 = sửa tại chỗ; 2 = vẽ lại (handle mới đã ghi vào link).
        /// Dim thẳng: giữ phía + khoảng lệch người dùng đã chỉnh. Dim cung / đổi loại thẳng↔cung: vẽ lại cùng phía.
        /// </summary>
        static int UpdateDim(Transaction tr, Database db, BlockTableRecord space, ObjectId dimId, Seg s, Link link, string layer, double tol)
        {
            var d = tr.GetObject(dimId, OpenMode.ForRead) as Dimension;
            if (d == null) return 0;
            if (!s.IsArc && d is AlignedDimension ad)
            {
                Point3d a = s.A, b = s.B, o1 = ad.XLine1Point, o2 = ad.XLine2Point;
                if ((o1.DistanceTo(a) <= tol && o2.DistanceTo(b) <= tol) || (o1.DistanceTo(b) <= tol && o2.DistanceTo(a) <= tol)) return 0;
                if (o1.DistanceTo(b) + o2.DistanceTo(a) < o1.DistanceTo(a) + o2.DistanceTo(b)) { var tmp = a; a = b; b = tmp; }
                var oldPerp = Perp(o2 - o1);
                double signed = oldPerp.Length > 0 ? (ad.DimLinePoint - Geo.Mid(o1, o2)).DotProduct(oldPerp) : 0;
                var np = Perp(b - a);
                if (np.Length == 0) return 0;
                if (Math.Abs(signed) < 1e-9) signed = Settings.Paper(6);
                ad = (AlignedDimension)tr.GetObject(dimId, OpenMode.ForWrite, false, true);
                ad.XLine1Point = a;
                ad.XLine2Point = b;
                ad.DimLinePoint = Geo.Mid(a, b) + np * signed;
                try { ad.RecomputeDimensionBlock(true); } catch { }
                return 1;
            }
            Vector3d side;
            if (s.IsArc && d is ArcDimension arcd)
            {
                bool same = arcd.CenterPoint.DistanceTo(s.Center) <= tol
                            && ((arcd.XLine1Point.DistanceTo(s.A) <= tol && arcd.XLine2Point.DistanceTo(s.B) <= tol)
                                || (arcd.XLine1Point.DistanceTo(s.B) <= tol && arcd.XLine2Point.DistanceTo(s.A) <= tol));
                if (same) return 0;
                double oldR = arcd.XLine1Point.DistanceTo(arcd.CenterPoint);
                bool outward = arcd.ArcPoint.DistanceTo(arcd.CenterPoint) >= oldR;
                var outDir = (s.Mid - s.Center).GetNormal();
                side = outward ? outDir : -outDir;
            }
            else
            {
                // đổi loại đoạn (thẳng <-> cung): vẽ lại phía đối diện STT như lúc đặt
                double ang = Geo.ReadableAngle(Math.Atan2(s.Dir.Y, s.Dir.X));
                side = -new Vector3d(-Math.Sin(ang), Math.Cos(ang), 0);
            }
            var nd = MakeDim(tr, db, space, s, side, layer);
            if (nd == null) return 0;
            var old = tr.GetObject(dimId, OpenMode.ForWrite, false, true);
            old.Erase();
            link.Dim = nd.Handle.ToString();
            return 2;
        }

        static Vector3d Perp(Vector3d v)
        {
            var p = new Vector3d(-v.Y, v.X, 0);
            return p.Length < 1e-12 ? new Vector3d(0, 0, 0) : p.GetNormal();
        }

        // ------------------------------------------------------------------ XData

        static void EnsureRegApp(Transaction tr, Database db)
        {
            var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (rat.Has(XApp)) return;
            rat.UpgradeOpen();
            var rec = new RegAppTableRecord { Name = XApp };
            rat.Add(rec);
            tr.AddNewlyCreatedDBObject(rec, true);
        }

        /// <summary>XData dạng cặp (1000 tên trường, giá trị): PB 1 | DUONG h | DOAN i | KT s | TIEN s | DIM h | VONG h.</summary>
        static ResultBuffer ToXData(Link k)
        {
            var rb = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, XApp),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, "PB"),
                new TypedValue((int)DxfCode.ExtendedDataInteger16, (short)1),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, "DUONG"),
                new TypedValue((int)DxfCode.ExtendedDataHandle, k.Curve),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, "DOAN"),
                new TypedValue((int)DxfCode.ExtendedDataInteger32, k.Index),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, "KT"),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, k.Size ?? ""),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, "TIEN"),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, k.Prefix ?? ""));
            if (!string.IsNullOrEmpty(k.Dim))
            {
                rb.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, "DIM"));
                rb.Add(new TypedValue((int)DxfCode.ExtendedDataHandle, k.Dim));
            }
            if (!string.IsNullOrEmpty(k.Circle))
            {
                rb.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, "VONG"));
                rb.Add(new TypedValue((int)DxfCode.ExtendedDataHandle, k.Circle));
            }
            return rb;
        }

        static Link ReadLink(Entity e)
        {
            ResultBuffer rb;
            try { rb = e.GetXDataForApplication(XApp); } catch { return null; }
            if (rb == null) return null;
            using (rb)
            {
                var k = new Link();
                string key = null;
                foreach (TypedValue tv in rb)
                {
                    if (tv.TypeCode == (short)DxfCode.ExtendedDataRegAppName) continue;
                    if (key == null)
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString) key = Convert.ToString(tv.Value, IC);
                        continue;
                    }
                    string v = tv.Value == null ? "" : Convert.ToString(tv.Value, IC);
                    switch (key)
                    {
                        case "DUONG": k.Curve = v; break;
                        case "DOAN": int i; if (int.TryParse(v, NumberStyles.Integer, IC, out i)) k.Index = i; break;
                        case "KT": k.Size = v; break;
                        case "TIEN": k.Prefix = v; break;
                        case "DIM": k.Dim = v; break;
                        case "VONG": k.Circle = v; break;
                    }
                    key = null;
                }
                return string.IsNullOrEmpty(k.Curve) ? null : k;
            }
        }

        /// <summary>ObjectId từ handle hex; không có / đã xoá -> ObjectId.Null.</summary>
        static ObjectId IdOf(Database db, string h)
        {
            long v;
            if (string.IsNullOrEmpty(h) || !long.TryParse(h, NumberStyles.HexNumber, IC, out v) || v == 0) return ObjectId.Null;
            try
            {
                var id = db.GetObjectId(false, new Handle(v), 0);
                return id.IsNull || id.IsErased || !id.IsValid ? ObjectId.Null : id;
            }
            catch { return ObjectId.Null; }
        }

        /// <summary>Mọi chữ STT (có XData XMEP_STT) trong không gian hiện hành, đã đọc số.</summary>
        static List<SttItem> ScanStt(Transaction tr, Database db)
        {
            var res = new List<SttItem>();
            var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForRead);
            foreach (ObjectId id in space)
            {
                string dxf;
                try { dxf = id.ObjectClass.DxfName; } catch { continue; }
                if (dxf != "TEXT" && dxf != "MTEXT") continue;
                var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (e == null) continue;
                var link = ReadLink(e);
                if (link == null) continue;
                var it = new SttItem { Id = id, Link = link, Label = CleanCodes(PlainText(e)).Trim(), Pos = CenterOf(e), Height = HeightOf(e) };
                ParseLabel(it, link.Prefix);
                res.Add(it);
            }
            return res;
        }

        // ------------------------------------------------------------------ đọc số STT

        static readonly Regex RxRest = new Regex(@"^\s*(?<num>\d{1,15})\s*(?<suf>\D*?)\s*$", RegexOptions.CultureInvariant);
        static readonly Regex RxLast = new Regex(@"^(?<pre>.*?)(?<num>\d{1,15})(?<suf>\D*)$", RegexOptions.CultureInvariant | RegexOptions.Singleline);
        static readonly Regex RxKiem = new Regex(@"^\s*(?<num>\d{1,15})\s*(?<suf>[A-Za-z]{0,2})\s*$", RegexOptions.CultureInvariant);

        /// <summary>Tách tiền tố / số / hậu tố: ưu tiên tiền tố đã lưu, không khớp (đã sửa tay) thì lấy cụm số cuối cùng.</summary>
        static void ParseLabel(SttItem it, string storedPrefix)
        {
            string t = it.Label ?? "";
            it.Num = null; it.Pre = ""; it.Suf = "";
            long n;
            if (!string.IsNullOrEmpty(storedPrefix) && t.StartsWith(storedPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var m = RxRest.Match(t.Substring(storedPrefix.Length));
                if (m.Success && long.TryParse(m.Groups["num"].Value, NumberStyles.Integer, IC, out n))
                {
                    it.Pre = t.Substring(0, storedPrefix.Length); it.Num = n; it.Suf = m.Groups["suf"].Value.Trim();
                    return;
                }
            }
            var m2 = RxLast.Match(t);
            if (m2.Success && long.TryParse(m2.Groups["num"].Value, NumberStyles.Integer, IC, out n))
            {
                it.Pre = m2.Groups["pre"].Value.Trim(); it.Num = n; it.Suf = m2.Groups["suf"].Value.Trim();
            }
        }

        /// <summary>XE_STTKIEM: có tiền tố -> chữ phải bắt đầu bằng tiền tố; phần còn lại (hoặc cả chữ) phải là số + tối đa 2 chữ cái.</summary>
        static bool ParseKiem(string text, string pre, out long num, out string suf)
        {
            num = 0; suf = "";
            if (string.IsNullOrEmpty(text)) return false;
            string rest = text;
            if (!string.IsNullOrEmpty(pre))
            {
                if (!text.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) return false;
                rest = text.Substring(pre.Length);
            }
            var m = RxKiem.Match(rest);
            if (!m.Success || !long.TryParse(m.Groups["num"].Value, NumberStyles.Integer, IC, out num)) return false;
            suf = m.Groups["suf"].Value;
            return true;
        }

        /// <summary>Các khoảng số còn thiếu giữa nhỏ nhất và lớn nhất.</summary>
        static List<Tuple<long, long>> Gaps(SortedSet<long> nums)
        {
            var res = new List<Tuple<long, long>>();
            long? prev = null;
            foreach (var n in nums)
            {
                if (prev.HasValue && n > prev.Value + 1) res.Add(Tuple.Create(prev.Value + 1, n - 1));
                prev = n;
            }
            return res;
        }

        static string FormatRanges(List<Tuple<long, long>> gaps)
        {
            var parts = new List<string>();
            foreach (var g in gaps)
            {
                if (parts.Count >= 80) { parts.Add("..."); break; }
                parts.Add(g.Item1 == g.Item2 ? g.Item1.ToString(IC) : g.Item1.ToString(IC) + (g.Item2 == g.Item1 + 1 ? ", " : "-") + g.Item2.ToString(IC));
            }
            return string.Join(", ", parts);
        }

        /// <summary>Sắp STT: theo tiền tố (tự nhiên), rồi số, rồi hậu tố (12 &lt; 12a &lt; 12b &lt; 13); chữ không có số xếp cuối.</summary>
        sealed class SttOrder : IComparer<SttItem>
        {
            public static readonly SttOrder Instance = new SttOrder();

            public int Compare(SttItem a, SttItem b)
            {
                if (ReferenceEquals(a, b)) return 0;
                if (a == null) return -1;
                if (b == null) return 1;
                if (a.Num.HasValue != b.Num.HasValue) return a.Num.HasValue ? -1 : 1;
                if (!a.Num.HasValue) return NaturalCmp.Instance.Compare(a.Label, b.Label);
                int c = NaturalCmp.Instance.Compare(a.Pre.Trim(), b.Pre.Trim());
                if (c != 0) return c;
                c = a.Num.Value.CompareTo(b.Num.Value);
                if (c != 0) return c;
                c = NaturalCmp.Instance.Compare(a.Suf, b.Suf);
                if (c != 0) return c;
                return a.Pos.Y != b.Pos.Y ? b.Pos.Y.CompareTo(a.Pos.Y) : a.Pos.X.CompareTo(b.Pos.X);
            }
        }

        /// <summary>So sánh tự nhiên không phân biệt hoa thường: A2 &lt; A10.</summary>
        sealed class NaturalCmp : IComparer<string>
        {
            public static readonly NaturalCmp Instance = new NaturalCmp();

            static bool Dg(char c) => c >= '0' && c <= '9';

            public int Compare(string a, string b)
            {
                a = a ?? ""; b = b ?? "";
                int i = 0, j = 0;
                while (i < a.Length && j < b.Length)
                {
                    if (Dg(a[i]) && Dg(b[j]))
                    {
                        int si = i, sj = j;
                        while (i < a.Length && Dg(a[i])) i++;
                        while (j < b.Length && Dg(b[j])) j++;
                        string da = a.Substring(si, i - si).TrimStart('0'), dbs = b.Substring(sj, j - sj).TrimStart('0');
                        if (da.Length != dbs.Length) return da.Length.CompareTo(dbs.Length);
                        int c = string.CompareOrdinal(da, dbs);
                        if (c != 0) return c;
                    }
                    else
                    {
                        int c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                        if (c != 0) return c;
                        i++; j++;
                    }
                }
                return (a.Length - i).CompareTo(b.Length - j);
            }
        }

        // ------------------------------------------------------------------ nhãn kích thước

        static readonly Regex RxSym = new Regex(@"%%c|%%216|\\U\+(?:2205|00D8|00F8|2300)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex RxRect = new Regex(@"(?<![\d.,])(\d{2,4})\s*[xX×*]\s*(\d{2,4})(?!\d)", RegexOptions.CultureInvariant);
        static readonly Regex RxRound = new Regex(@"[ØøΦφ∅⌀]\s*(\d{2,4})(?!\d)", RegexOptions.CultureInvariant);
        static readonly Regex RxDn = new Regex(@"(?<![A-Za-z])DN\s*(\d{1,4})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Nhãn kích thước trong chữ: "500x300", "Ø250" (kể cả %%c250), "DN50". Không có -> "".</summary>
        static string SizeOf(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string s = RxSym.Replace(text, "Ø");
            var m = RxRect.Match(s);
            if (m.Success) return m.Groups[1].Value + "x" + m.Groups[2].Value;
            m = RxRound.Match(s);
            if (m.Success) return "Ø" + m.Groups[1].Value;
            m = RxDn.Match(s);
            if (m.Success) return "DN" + m.Groups[1].Value;
            return "";
        }

        static bool IsOurLayer(string layer)
            => string.Equals(layer, LayerStt.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(layer, LayerSttDim.Name, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Chữ kích thước trong không gian hiện hành: TEXT/MTEXT, thuộc tính block và chữ nằm trực tiếp trong block (1 cấp,
        /// nhớ theo định nghĩa block). Toạ độ là tâm khung chữ (WCS).
        /// </summary>
        static List<SizeText> CollectSizeTexts(Transaction tr, Database db)
        {
            var res = new List<SizeText>();
            var cache = new Dictionary<ObjectId, List<SizeText>>();
            var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForRead);
            foreach (ObjectId id in space)
            {
                string dxf;
                try { dxf = id.ObjectClass.DxfName; } catch { continue; }
                if (dxf == "TEXT" || dxf == "MTEXT")
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null || IsOurLayer(e.Layer)) continue;
                    AddSize(res, e, Matrix3d.Identity);
                }
                else if (dxf == "INSERT")
                {
                    var br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null) continue;
                    foreach (ObjectId aid in br.AttributeCollection)
                    {
                        var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                        if (ar != null && !ar.Invisible) AddSize(res, ar, Matrix3d.Identity);
                    }
                    List<SizeText> inner;
                    if (!cache.TryGetValue(br.BlockTableRecord, out inner))
                    {
                        inner = new List<SizeText>();
                        var btr = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                        if (btr != null && !btr.IsFromExternalReference && !btr.IsFromOverlayReference && !btr.IsLayout)
                        {
                            foreach (ObjectId eid in btr)
                            {
                                var e = tr.GetObject(eid, OpenMode.ForRead) as Entity;
                                if ((e is DBText && !(e is AttributeDefinition)) || e is MText) AddSize(inner, e, Matrix3d.Identity);
                            }
                        }
                        cache[br.BlockTableRecord] = inner;
                    }
                    if (inner.Count == 0) continue;
                    var mx = br.BlockTransform;
                    foreach (var st in inner)
                    {
                        var p = new Point3d(st.P.X, st.P.Y, 0).TransformBy(mx);
                        res.Add(new SizeText { P = new Point2d(p.X, p.Y), Size = st.Size });
                    }
                }
            }
            return res;
        }

        static void AddSize(List<SizeText> res, Entity e, Matrix3d mx)
        {
            string sz = SizeOf(PlainText(e));
            if (sz.Length == 0) return;
            var c = CenterOf(e).TransformBy(mx);
            res.Add(new SizeText { P = new Point2d(c.X, c.Y), Size = sz });
        }

        /// <summary>Nhãn kích thước gần đoạn nhất (khoảng cách từ tâm chữ tới đoạn ≤ maxDist). Không có -> "".</summary>
        static string FindSize(List<SizeText> list, Seg s, double maxDist)
        {
            string best = "";
            double bd = maxDist;
            if (list == null) return best;
            foreach (var t in list)
            {
                double d = DistToPoly(t.P, s.Poly);
                if (d <= bd) { bd = d; best = t.Size; }
            }
            return best;
        }

        static double DistToPoly(Point2d p, List<Point2d> poly)
        {
            double best = double.MaxValue;
            for (int i = 0; i + 1 < poly.Count; i++)
            {
                double ax = poly[i].X, ay = poly[i].Y, dx = poly[i + 1].X - ax, dy = poly[i + 1].Y - ay;
                double len2 = dx * dx + dy * dy;
                double t = len2 < 1e-18 ? 0 : ((p.X - ax) * dx + (p.Y - ay) * dy) / len2;
                if (t < 0) t = 0; else if (t > 1) t = 1;
                double qx = ax + t * dx - p.X, qy = ay + t * dy - p.Y;
                best = Math.Min(best, Math.Sqrt(qx * qx + qy * qy));
            }
            return best;
        }

        // ------------------------------------------------------------------ chữ

        static string PlainText(Entity e)
        {
            try
            {
                if (e is MText m) return m.Text ?? "";
                if (e is AttributeReference ar && ar.IsMTextAttribute)
                {
                    using (var mt = ar.MTextAttribute) return mt.Text ?? "";
                }
                if (e is DBText t) return t.TextString ?? "";
            }
            catch { }
            return "";
        }

        static readonly Regex RxPct = new Regex("%%(?<c>[cCdDpPuUoOkK%])");

        /// <summary>Mã %%c %%d %%p -> ký tự; bỏ mã gạch chân / gạch trên (%%u %%o %%k).</summary>
        static string CleanCodes(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf("%%", StringComparison.Ordinal) < 0) return s ?? "";
            return RxPct.Replace(s, m =>
            {
                switch (char.ToLowerInvariant(m.Groups["c"].Value[0]))
                {
                    case 'c': return "Ø";
                    case 'd': return "°";
                    case 'p': return "±";
                    case '%': return "%";
                    default: return "";
                }
            });
        }

        /// <summary>Tâm khung chữ (WCS); không tính được khung thì lấy điểm chèn.</summary>
        static Point3d CenterOf(Entity e)
        {
            try
            {
                var ext = e.GeometricExtents;
                return new Point3d((ext.MinPoint.X + ext.MaxPoint.X) / 2, (ext.MinPoint.Y + ext.MaxPoint.Y) / 2, (ext.MinPoint.Z + ext.MaxPoint.Z) / 2);
            }
            catch { }
            if (e is DBText t)
                return t.HorizontalMode == TextHorizontalMode.TextLeft && t.VerticalMode == TextVerticalMode.TextBase ? t.Position : t.AlignmentPoint;
            if (e is MText m) return m.Location;
            return Point3d.Origin;
        }

        static double HeightOf(Entity e)
        {
            if (e is DBText t) return t.Height;
            if (e is MText m) return m.TextHeight;
            return Settings.TextHeight;
        }

        /// <summary>Khoanh đỏ chữ trên layer đánh dấu; chỗ đã có vòng (chạy lệnh lại) thì không vẽ chồng.</summary>
        sealed class Marker
        {
            readonly List<Point3d> _have = new List<Point3d>();
            string _layer;
            public int Added;

            public void Mark(Transaction tr, Database db, BlockTableRecord space, SttItem it)
            {
                if (_layer == null)
                {
                    _layer = Layers.DanhDau.Ensure(tr, db);
                    foreach (ObjectId id in space)
                    {
                        string dxf;
                        try { dxf = id.ObjectClass.DxfName; } catch { continue; }
                        if (dxf != "CIRCLE") continue;
                        var c = tr.GetObject(id, OpenMode.ForRead) as Circle;
                        if (c != null && string.Equals(c.Layer, _layer, StringComparison.OrdinalIgnoreCase)) _have.Add(c.Center);
                    }
                }
                double tol = Settings.Paper(0.5);
                foreach (var p in _have) if (p.DistanceTo(it.Pos) <= tol) return;
                double h = it.Height > 1e-9 ? it.Height : Settings.TextHeight;
                double r = Math.Max(h * 1.6, Settings.Paper(2.5));
                if (!string.IsNullOrEmpty(it.Label)) r = Math.Max(r, it.Label.Length * h * 0.4 + h);
                Draw.AddCircle(tr, db, space, it.Pos, r, _layer);
                _have.Add(it.Pos);
                Added++;
            }
        }

        /// <summary>Toạ độ theo UCS hiện hành (để người dùng gõ / tra lại).</summary>
        static string Xy(Point3d wcs)
        {
            var p = Ask.ToUcs(wcs);
            return "(" + p.X.ToString("0.#", IC) + "," + p.Y.ToString("0.#", IC) + ")";
        }

        // ------------------------------------------------------------------ hỏi

        /// <summary>Hỏi từ khoá có nhớ lần trước (Settings "nho." + key).</summary>
        static string Kw(string msg, string key, string def, params string[] kws)
        {
            var d = Settings.Get("nho." + key, def);
            int i = Array.FindIndex(kws, x => string.Equals(x, d, StringComparison.OrdinalIgnoreCase));
            d = i >= 0 ? kws[i] : def;
            var v = Ask.Keyword(msg, d, kws);
            Settings.Set("nho." + key, v);
            return v;
        }

        /// <summary>Hỏi chuỗi có thể rỗng: Enter = giữ giá trị lần trước, gõ ~ = chuỗi rỗng.</summary>
        static string AskOpt(string msg, string key)
        {
            var def = Settings.Get("nho." + key, "");
            var v = Ask.Text(msg + " (" + BlankMark + " = bỏ trống)", def);
            if (v == BlankMark) v = "";
            v = v ?? "";
            Settings.Set("nho." + key, v);
            return v;
        }
    }
}
