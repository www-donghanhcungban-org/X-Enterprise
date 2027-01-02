using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;
using Autodesk.AutoCAD.Runtime;
using XEnterprise.Mep.AutoCAD.Core;
using AcCore = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace XEnterprise.Mep.AutoCAD.Modules
{
    /// <summary>
    /// Panel X-MEP - nhóm THỐNG KÊ + XUẤT: thống kê dim, zoom từ bảng thống kê, xuất khối lượng sang Excel,
    /// in tự động theo khung tên (1 file PDF nhiều trang), danh mục bản vẽ.
    /// </summary>
    public static class HomeXuat
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Gõ ký tự này ở câu hỏi chuỗi để bỏ trống / không dùng.</summary>
        const string BlankMark = "~";

        /// <summary>Bộ lọc mọi loại dim (DIMENSION, ARC_DIMENSION, LARGE_RADIAL_DIMENSION).</summary>
        const string DimFilter = "*DIMENSION";

        // ================================================================== XE_TKDIM

        [CommandMethod("XE_TKDIM", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 240, "DoDai", "Thống kê dim",
            Help = "Chọn dim (Enter = cả bản vẽ), chọn nhóm theo Layer / KieuDim (kiểu kích thước) / NoiDung (chữ hiển thị, kể cả chữ ghi đè). "
                 + "Mỗi nhóm: số lượng + tổng số đo (dim thẳng/aligned/cung ra mét; bán kính, đường kính, góc, toạ độ tách dòng riêng). "
                 + "Bảng đặt vào bản vẽ nhớ dim của từng dòng: dùng XE_ZOOMBANG bấm vào ô để chọn + zoom tới.")]
        public static void ThongKeDim() => Cad.Run("XE_TKDIM", () =>
        {
            var ids = Ask.SelectOrAll("Chọn dim cần thống kê", Ask.TypeFilter(DimFilter));
            if (ids.Length == 0) { Cad.Msg("Không có dim nào."); return; }
            string mode = Kw("Nhóm theo", "home.tkdim.nhom", "Layer", "Layer", "KieuDim", "NoiDung");

            var dims = ReadDims(ids);
            if (dims.Count == 0) { Cad.Msg("Không có dim nào đọc được."); return; }

            Func<DimInfo, string> keyOf = mode == "KieuDim" ? (Func<DimInfo, string>)(d => d.Style) : mode == "NoiDung" ? (d => d.Text) : (d => d.Layer);
            var groups = GroupDims(dims, keyOf);
            var rows = new List<object[]>();
            var links = new List<ObjectId[]>();
            int stt = 0;
            foreach (var g in groups)
            {
                rows.Add(new object[] { ++stt, g.Key, KindName(g.Kind), g.Ids.Count, KindTotal(g), KindUnit(g.Kind) });
                links.Add(g.Ids.ToArray());
            }
            double linM = dims.Where(d => d.Kind == KThang).Sum(d => d.Value);
            rows.Add(new object[] { "", "TỔNG", "", dims.Count, dims.Any(d => d.Kind == KThang) ? (object)Math.Round(linM, 3) : "", "m (dim thẳng)" });
            links.Add(null);

            string col = mode == "KieuDim" ? "Kiểu dim" : mode == "NoiDung" ? "Nội dung dim" : "Layer";
            Cad.Msg("Đã đọc " + dims.Count + " dim, " + groups.Count + " nhóm.");
            Report.Show("THỐNG KÊ DIM", new[] { "STT", col, "Loại", "Số lượng", "Tổng số đo", "Đơn vị" }, rows, "ThongKeDim", links);
        });

        // ================================================================== XE_ZOOMBANG

        [CommandMethod("XE_ZOOMBANG", CommandFlags.Modal | CommandFlags.Redraw)]
        [MepMenu(Menus.CHUNG, 470, "TruyTim", "Zoom từ bảng thống kê",
            Help = "Bấm vào 1 ô của bảng thống kê X-MEP (bảng tạo từ XE_TKDIM, XE_DMBV...): chọn + zoom tới các đối tượng của dòng đó; "
                 + "bấm tiếp ô khác, QuayLai = về khung nhìn lúc đầu, Enter = xong (đối tượng dòng cuối vẫn được chọn). "
                 + "Tuỳ chọn khoanh vòng đỏ trên layer XE-DANHDAU (xoá bằng XE_XOADAU).")]
        public static void ZoomBang() => Cad.Run("XE_ZOOMBANG", () =>
        {
            bool ring = Kw("Khoanh vòng đánh dấu (layer XE-DANHDAU)", "home.zoombang.vong", "Khong", "Co", "Khong") == "Co";
            var ed = Cad.Ed;
            ViewTableRecord home = null;
            try { home = ed.GetCurrentView(); } catch { home = null; }
            var lit = new List<ObjectId>();
            ObjectId[] last = null;
            int nOk = 0;
            try
            {
                while (true)
                {
                    var o = new PromptPointOptions("\nBấm vào 1 ô của bảng thống kê (Enter = xong)") { AllowNone = true };
                    if (home != null) { o.Keywords.Add("QuayLai"); o.AppendKeywordsToMessage = true; }
                    var r = ed.GetPoint(o);
                    if (r.Status == PromptStatus.None) break;
                    if (r.Status == PromptStatus.Keyword)
                    {
                        if (home != null) { try { ed.SetCurrentView(home); } catch { } }
                        continue;
                    }
                    if (r.Status != PromptStatus.OK) throw new CancelException();

                    var ids = RowObjectsAt(Ask.ToWcs(r.Value));
                    if (ids == null || ids.Length == 0) continue;
                    Highlight(lit, false);
                    lit.Clear();
                    var ext = ExtentsOf(ids);
                    if (ext.HasValue) ZoomTo(ext.Value);
                    if (ring) DrawRings(ids);
                    lit.AddRange(ids);
                    Highlight(lit, true);
                    try { ed.SetImpliedSelection(ids); } catch { }
                    last = ids;
                    nOk++;
                }
            }
            finally
            {
                Highlight(lit, false);
                if (home != null) home.Dispose();
            }
            if (last != null)
            {
                try { ed.SetImpliedSelection(last); } catch { }
                Cad.Msg("Đang chọn " + last.Length + " đối tượng của dòng bấm cuối (" + nOk + " lần zoom).");
            }
        });

        // ================================================================== XE_XUATKL

        [CommandMethod("XE_XUATKL", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 810, "Xuat", "Xuất khối lượng sang Excel",
            Help = "Chọn vùng (Enter = cả bản vẽ) → 1 file Excel 5 sheet: Block (tên gốc block động, layer, số lượng), ChieuDai (Line/Polyline/Arc/Spline/MLine theo layer, m), "
                 + "DienTich (polyline kín/hatch theo layer, m²; đường bao của hatch liên kết không cộng riêng), Dim (layer, loại, nội dung, số lượng, tổng), Chu (nội dung, layer, X, Y). "
                 + "File lưu cạnh bản vẽ (chưa lưu thì Documents\\X-MEP); đơn vị theo XE_CAIDAT.")]
        public static void XuatKhoiLuong() => Cad.Run("XE_XUATKL", () =>
        {
            var ids = Ask.SelectOrAll("Chọn vùng cần xuất khối lượng",
                Ask.TypeFilter("INSERT,LINE,LWPOLYLINE,POLYLINE,ARC,SPLINE,MLINE,HATCH," + DimFilter + ",TEXT,MTEXT"));
            if (ids.Length == 0) { Cad.Msg("Không có đối tượng nào."); return; }

            var blocks = new Dictionary<string, Acc>(StringComparer.OrdinalIgnoreCase);
            var lens = new Dictionary<string, Acc>(StringComparer.OrdinalIgnoreCase);
            var areas = new Dictionary<string, Acc>(StringComparer.OrdinalIgnoreCase);
            var vung = new List<VungKin<ObjectId>>();
            var texts = new List<TextItem>();
            var dimIds = new List<ObjectId>();
            int xref = 0;
            var brClass = RXObject.GetClass(typeof(BlockReference));
            using (var tr = Cad.Db.TransactionManager.StartTransaction())
            {
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null) continue;
                    if (e is Dimension) { dimIds.Add(id); continue; }
                    if (e is BlockReference br)
                    {
                        if (br is Table) continue;
                        CountBlock(tr, br, 1, null, blocks, ref xref, 0, brClass);
                        continue;
                    }
                    if (e is MText mt) { AddText(texts, MTextPlain(mt), mt.Layer, mt.Location); continue; }
                    if (e is DBText t) { AddText(texts, CleanDbText(t.TextString), t.Layer, TextPoint(t)); continue; }
                    if (e is Hatch h)
                    {
                        double? a = null;
                        try { if (IsNum(h.Area)) a = h.Area; } catch { }
                        vung.Add(new VungKin<ObjectId> { Ma = id, Layer = h.Layer, Loai = "Hatch", DienTich = a, DuongBao = Chung.DuongBaoHatch(h) });
                        continue;
                    }
                    double len;
                    if (TryLength(e, out len)) AddAcc(lens, e.Layer, null, 1, len);
                    double ar;
                    if (TryClosedArea(e, out ar) == 0) vung.Add(new VungKin<ObjectId> { Ma = id, Layer = e.Layer, Loai = "Polyline kín", DienTich = ar });
                }
                tr.Commit();
            }
            var tinh = CongVung.Loc(vung, out int soDuongBao, out int soHong);
            foreach (var v in tinh) AddAcc(areas, v.Layer, v.Loai, 1, v.DienTich.Value);
            if (soDuongBao > 0) Cad.Msg("Không cộng diện tích " + soDuongBao + " đường bao của hatch liên kết (đã tính qua hatch, có trừ lỗ); chiều dài vẫn tính.");
            if (soHong > 0) Cad.Msg("Bỏ qua " + soHong + " hatch không tính được diện tích.");
            var dims = ReadDims(dimIds.ToArray());
            if (blocks.Count == 0 && lens.Count == 0 && areas.Count == 0 && dims.Count == 0 && texts.Count == 0)
            {
                Cad.Msg("Không có gì để xuất (không có block, đường, vùng kín, dim hay chữ).");
                return;
            }

            double k = Settings.ToMeter(1.0);
            var sheets = new List<XlsxSheet>();

            // Block
            var sb = new XlsxSheet { Name = "Block", HeaderRows = 1 };
            sb.Rows.Add(new object[] { "STT", "Tên block", "Layer", "Số lượng" });
            int stt = 0, nBlk = 0;
            foreach (var g in blocks.Values.OrderBy(x => x.Name, Natural.Instance).ThenBy(x => x.Layer, Natural.Instance))
            {
                sb.Rows.Add(new object[] { ++stt, g.Name, g.Layer, g.Count });
                nBlk += g.Count;
            }
            if (stt == 0) sb.Rows.Add(new object[] { "", "(không có block)" });
            else sb.Rows.Add(new object[] { "", "TỔNG", "", nBlk });
            sheets.Add(sb);

            // ChieuDai
            var sl = new XlsxSheet { Name = "ChieuDai", HeaderRows = 1 };
            sl.Rows.Add(new object[] { "STT", "Layer", "Số đối tượng", "Chiều dài (m)" });
            stt = 0;
            int nLen = 0; double sumLen = 0;
            foreach (var g in lens.Values.OrderBy(x => x.Layer, Natural.Instance))
            {
                sl.Rows.Add(new object[] { ++stt, g.Layer, g.Count, Math.Round(g.Sum * k, 3) });
                nLen += g.Count; sumLen += g.Sum;
            }
            if (stt == 0) sl.Rows.Add(new object[] { "", "(không có đường)" });
            else sl.Rows.Add(new object[] { "", "TỔNG", nLen, Math.Round(sumLen * k, 3) });
            sheets.Add(sl);

            // DienTich
            var sa = new XlsxSheet { Name = "DienTich", HeaderRows = 1 };
            sa.Rows.Add(new object[] { "STT", "Layer", "Loại", "Số đối tượng", "Diện tích (m²)" });
            stt = 0;
            int nAr = 0; double sumAr = 0;
            foreach (var g in areas.Values.OrderBy(x => x.Layer, Natural.Instance).ThenBy(x => x.Name, Natural.Instance))
            {
                sa.Rows.Add(new object[] { ++stt, g.Layer, g.Name, g.Count, Math.Round(g.Sum * k * k, 3) });
                nAr += g.Count; sumAr += g.Sum;
            }
            if (stt == 0) sa.Rows.Add(new object[] { "", "(không có vùng kín)" });
            else sa.Rows.Add(new object[] { "", "TỔNG", "", nAr, Math.Round(sumAr * k * k, 3) });
            sheets.Add(sa);

            // Dim: nhóm chi tiết nhất (layer + loại + nội dung) - lọc/gộp tiếp trong Excel
            var sd = new XlsxSheet { Name = "Dim", HeaderRows = 1 };
            sd.Rows.Add(new object[] { "STT", "Layer", "Loại", "Nội dung", "Số lượng", "Tổng số đo", "Đơn vị" });
            stt = 0;
            foreach (var g in GroupDims(dims, d => d.Layer + "\u0001" + d.Text))
            {
                var parts = g.Key.Split('\u0001');
                sd.Rows.Add(new object[] { ++stt, parts[0], KindName(g.Kind), parts.Length > 1 ? parts[1] : "", g.Ids.Count, KindTotal(g), KindUnit(g.Kind) });
            }
            double dimLin = dims.Where(d => d.Kind == KThang).Sum(d => d.Value);
            if (stt == 0) sd.Rows.Add(new object[] { "", "(không có dim)" });
            else sd.Rows.Add(new object[] { "", "TỔNG", "", "", dims.Count, Math.Round(dimLin, 3), "m (dim thẳng)" });
            sheets.Add(sd);

            // Chu
            var sc = new XlsxSheet { Name = "Chu", HeaderRows = 1 };
            sc.Rows.Add(new object[] { "STT", "Nội dung", "Layer", "X", "Y" });
            stt = 0;
            foreach (var t in texts.OrderByDescending(t => Math.Round(t.Pos.Y, 6)).ThenBy(t => Math.Round(t.Pos.X, 6)))
                sc.Rows.Add(new object[] { ++stt, t.Text, t.Layer, Math.Round(t.Pos.X, 3), Math.Round(t.Pos.Y, 3) });
            if (stt == 0) sc.Rows.Add(new object[] { "", "(không có chữ)" });
            sheets.Add(sc);

            var path = Cad.OutputPath("XuatKL", ".xlsx");
            Xlsx.Write(path, sheets);
            Cad.Msg("=== XUẤT KHỐI LƯỢNG ===");
            Cad.Msg("Block    : " + blocks.Count + " loại, " + nBlk + " cái" + (xref > 0 ? " (bỏ qua " + xref + " xref)" : ""));
            Cad.Msg("Chiều dài: " + lens.Count + " layer, " + nLen + " đường, " + Fmt3(sumLen * k) + " m");
            Cad.Msg("Diện tích: " + nAr + " vùng kín, " + Fmt3(sumAr * k * k) + " m²");
            Cad.Msg("Dim      : " + dims.Count + " cái, tổng dim thẳng " + Fmt3(dimLin) + " m");
            Cad.Msg("Chữ      : " + texts.Count + " chữ");
            Cad.Msg("Đã xuất Excel: " + path);
            if (!Env.IsConsole)
            {
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
            }
        });

        // ================================================================== XE_INTUDONG

        [CommandMethod("XE_INTUDONG", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 820, "Xuat", "In tự động theo khung tên",
            Help = "Nhận khung trong Model bằng Block (bấm 1 khung tên mẫu → mọi block cùng tên) hoặc Layer (polyline chữ nhật kín trên layer bấm chọn); "
                 + "sắp trang TheoHang (trái→phải, trên→dưới), TheoCot hoặc SoBanVe (thuộc tính). Chọn máy in (mặc định DWG To PDF.pc3), lọc + chọn khổ giấy, bảng nét; "
                 + "mỗi khung 1 trang, tự xoay theo chiều khung, vừa khổ, căn giữa → 1 file PDF nhiều trang cạnh bản vẽ "
                 + "(1 file chỉ có 1 chiều trang: khung ngang lẫn dọc thì chọn thu nhỏ vừa trang hoặc tách 2 file).")]
        public static void InTuDong() => Cad.Run("XE_INTUDONG", () =>
        {
            var db = Cad.Db;
            if (!db.TileMode) throw new UserException("Khung tên nằm trong Model: chuyển sang tab Model rồi chạy lại lệnh.");
            if (PlotFactory.ProcessPlotState != ProcessPlotState.NotPlotting)
                throw new UserException("AutoCAD đang in dở một bản in khác - chờ in xong rồi chạy lại.");

            string mode = Kw("Nhận khung bằng", "home.intudong.khung", "Block", "Block", "Layer");
            var frames = mode == "Block" ? FramesByBlock("Chọn 1 block khung tên mẫu") : FramesByLayer();
            if (frames.Count == 0) throw new UserException("Không tìm thấy khung nào.");
            int nested = RemoveNested(frames);
            if (nested > 0) Cad.Msg("Bỏ " + nested + " khung nằm trong khung khác (hoặc trùng).");
            Cad.Msg("Tìm thấy " + frames.Count + " khung.");

            var tags = CollectTags(frames);
            var orderKws = tags.Count > 0 ? new[] { "TheoHang", "TheoCot", "SoBanVe" } : new[] { "TheoHang", "TheoCot" };
            string order = Kw("Thứ tự trang", "home.intudong.thutu", "TheoHang", orderKws);
            string sortTag = null;
            if (order == "SoBanVe")
            {
                PrintTags(tags);
                sortTag = AskTags("TAG số bản vẽ", tags, "home.intudong.tag", GuessTag(tags, null, "SO", "NO", "DWG", "SH"), false, false)[0];
            }
            frames = OrderFrames(frames, order, sortTag);

            // ---- chiều trang: 1 tài liệu in (PlotEngine) chỉ chứa được 1 chiều trang (ngang HOẶC dọc)
            int nLand = frames.Count(f => IsLandscape(f));
            int nPort = frames.Count - nLand;
            bool split = false;
            if (nLand > 0 && nPort > 0)
            {
                Cad.Msg("Có " + nLand + " khung ngang và " + nPort + " khung dọc - 1 file in chỉ có 1 chiều trang.");
                split = Kw("In khung khác chiều (MotFile: thu nhỏ vừa trang; HaiFile: tách file ngang + file dọc)", "home.intudong.tron", "MotFile", "MotFile", "HaiFile") == "HaiFile";
            }
            bool docLand = nLand >= nPort;

            // ---- máy in, khổ giấy, bảng nét (hỏi hết trước khi in)
            var psv = PlotSettingsValidator.Current;
            var devices = ToList(psv.GetPlotDeviceList()).Where(d => !d.Equals("None", StringComparison.OrdinalIgnoreCase)).ToList();
            if (devices.Count == 0) throw new UserException("Máy này chưa cài máy in / máy in ảo nào.");
            string device = AskDevice(devices);
            string fileExt = PlotFileExt(device);

            List<string[]> media;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var lo = ModelLayout(tr, db);
                using (var ps = new PlotSettings(true))
                {
                    ps.CopyFrom(lo);
                    try { psv.SetPlotConfigurationName(ps, device, null); }
                    catch (System.Exception ex) { throw new UserException("Không dùng được máy in \"" + device + "\": " + ex.Message); }
                    try { psv.RefreshLists(ps); } catch { }
                    var canon = ToList(psv.GetCanonicalMediaNameList(ps));
                    media = new List<string[]>();
                    for (int i = 0; i < canon.Count; i++)
                    {
                        string loc;
                        try { loc = psv.GetLocaleMediaName(ps, i); } catch { loc = canon[i]; }
                        media.Add(new[] { canon[i], string.IsNullOrEmpty(loc) ? canon[i] : loc });
                    }
                }
                tr.Commit();
            }
            if (media.Count == 0) throw new UserException("Máy in \"" + device + "\" không có khổ giấy nào.");
            string mediaName = AskMedia(device, media, docLand);

            var sheetsAvail = ToList(psv.GetPlotStyleSheetList());
            string ctb = AskStyleSheet(sheetsAvail);

            // ---- in
            var jobs = new List<KeyValuePair<bool, List<Frame>>>();
            if (split)
            {
                jobs.Add(new KeyValuePair<bool, List<Frame>>(true, frames.Where(f => IsLandscape(f)).ToList()));
                jobs.Add(new KeyValuePair<bool, List<Frame>>(false, frames.Where(f => !IsLandscape(f)).ToList()));
            }
            else jobs.Add(new KeyValuePair<bool, List<Frame>>(docLand, frames));
            int total = 0, files = 0;
            foreach (var job in jobs)
            {
                string tag = split ? (job.Key ? "InTuDong_Ngang" : "InTuDong_Doc") : "InTuDong";
                string outPath = fileExt == null ? null : Cad.OutputPath(tag, fileExt);
                if (split) Cad.Msg("--- " + (job.Key ? "Khung ngang" : "Khung dọc") + ":");
                int pages = PlotFrames(job.Value, device, mediaName, ctb, outPath, job.Key);
                total += pages;
                if (outPath != null)
                {
                    if (File.Exists(outPath)) { files++; Cad.Msg("Đã in " + pages + " trang (" + (job.Key ? "ngang" : "dọc") + ") vào file: " + outPath); }
                    else Cad.Msg("Đã gửi " + pages + " trang nhưng chưa thấy file " + outPath + " (máy in có thể ghi chỗ khác).");
                }
                else Cad.Msg("Đã gửi " + pages + " trang tới máy in " + device + ".");
            }
            if (!split && nLand > 0 && nPort > 0)
                Cad.Msg((docLand ? nPort + " khung dọc" : nLand + " khung ngang") + " in thu nhỏ vừa trang " + (docLand ? "ngang" : "dọc") + ".");
            if (jobs.Count > 1) Cad.Msg("Tổng: " + total + " trang, " + files + " file.");
        });

        static bool IsLandscape(Frame f) => f.W >= f.H;

        // ================================================================== XE_DMBV

        [CommandMethod("XE_DMBV", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 830, "Xuat", "Danh mục bản vẽ",
            Help = "Nguồn Layout: mọi layout (bỏ Model) theo thứ tự tab, đọc thuộc tính khung tên trong layout; nguồn KhungTen: các block khung tên trong Model (bấm 1 khung mẫu). "
                 + "Chọn TAG số hiệu và TAG tên bản vẽ từ danh sách in ra (tên ghép nhiều TAG bằng +). Kết quả: STT, Số hiệu, Tên bản vẽ, Layout/Vị trí ra bảng hoặc Excel.")]
        public static void DanhMucBanVe() => Cad.Run("XE_DMBV", () =>
        {
            string src = Kw("Lấy danh mục từ", "home.dmbv.nguon", "Layout", "Layout", "KhungTen");
            var rows = new List<object[]>();
            List<ObjectId[]> links = null;
            if (src == "Layout") DmbvFromLayouts(rows);
            else links = DmbvFromFrames(rows);
            if (rows.Count == 0) { Cad.Msg("Không có bản vẽ nào."); return; }
            Report.Show("DANH MỤC BẢN VẼ", new[] { "STT", "Số hiệu", "Tên bản vẽ", src == "Layout" ? "Layout" : "Vị trí" }, rows, "DanhMucBanVe", links);
        });

        // ================================================================== HÀM PHỤ: chung

        sealed class Acc
        {
            public string Name, Layer;
            public int Count;
            public double Sum;
        }

        sealed class TextItem
        {
            public string Text, Layer;
            public Point3d Pos;
        }

        /// <summary>Hỏi từ khoá có nhớ lần trước (Settings "nho." + key).</summary>
        static string Kw(string msg, string key, string def, params string[] kws)
        {
            var d = Settings.Get("nho." + key, def);
            int i = IndexOfIgnoreCase(kws, d);
            d = i >= 0 ? kws[i] : (IndexOfIgnoreCase(kws, def) >= 0 ? def : kws[0]);
            var v = Ask.Keyword(msg, d, kws);
            Settings.Set("nho." + key, v);
            return v;
        }

        static int IndexOfIgnoreCase(IList<string> list, string s)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], s, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        static List<string> ToList(StringCollection sc)
        {
            var res = new List<string>();
            if (sc != null) foreach (string s in sc) res.Add(s);
            return res;
        }

        static bool IsNum(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        static string Fmt3(double v) => Math.Round(v, 3).ToString("0.###", IC);

        static void AddAcc(Dictionary<string, Acc> map, string layer, string name, int n, double sum)
        {
            string key = layer + "\u0001" + (name ?? "");
            Acc a;
            if (!map.TryGetValue(key, out a)) map[key] = a = new Acc { Layer = layer, Name = name };
            a.Count += n;
            a.Sum += sum;
        }

        // ------------------------------------------------------------------ chiều dài, diện tích

        static bool TryLength(Entity e, out double len)
        {
            len = 0;
            try
            {
                if (e is Line l) len = l.Length;
                else if (e is Arc a) len = a.Length;
                else if (e is Polyline p) len = p.Length;
                else if (e is Polyline2d || e is Polyline3d || e is Spline)
                {
                    var c = (Curve)e;
                    len = Math.Abs(c.GetDistanceAtParameter(c.EndParam) - c.GetDistanceAtParameter(c.StartParam));
                }
                else if (e is Mline ml)
                {
                    int n = ml.NumberOfVertices;
                    for (int i = 1; i < n; i++) len += ml.VertexAt(i - 1).DistanceTo(ml.VertexAt(i));
                    if (ml.IsClosed && n > 2) len += ml.VertexAt(n - 1).DistanceTo(ml.VertexAt(0));
                }
                else return false;
                return IsNum(len);
            }
            catch { return false; }
        }

        /// <summary>0 = polyline kín có diện tích; 1 = polyline hở; 2 = không phải polyline / lỗi.</summary>
        static int TryClosedArea(Entity e, out double area)
        {
            area = 0;
            try
            {
                if (e is Polyline pl)
                {
                    int n = pl.NumberOfVertices;
                    bool closed = pl.Closed || (n > 2 && pl.GetPoint2dAt(0).GetDistanceTo(pl.GetPoint2dAt(n - 1)) < 1e-6);
                    if (!closed) return 1;
                    area = pl.Area;
                }
                else if (e is Polyline2d p2)
                {
                    bool closed = p2.Closed || p2.StartPoint.DistanceTo(p2.EndPoint) < 1e-6;
                    if (!closed) return 1;
                    area = p2.Area;
                }
                else return 2;
                return IsNum(area) ? 0 : 2;
            }
            catch { return 2; }
        }

        // ------------------------------------------------------------------ đếm block

        static int InsertFactor(BlockReference br)
        {
            var mi = br as MInsertBlock;
            return mi == null ? 1 : Math.Max(1, (int)mi.Rows) * Math.Max(1, (int)mi.Columns);
        }

        /// <summary>
        /// Đếm 1 block (MINSERT = hàng × cột). Block vô danh không phải block động (mảng ARRAY liên kết...) được tách đếm
        /// các block bên trong (đệ quy tối đa 16 cấp); block con nằm layer 0 thì ăn theo layer của block cha.
        /// </summary>
        static void CountBlock(Transaction tr, BlockReference br, int mult, string parentLayer, Dictionary<string, Acc> map, ref int xref, int depth, RXClass brClass)
        {
            var btr = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
            if (btr.IsFromExternalReference || btr.IsFromOverlayReference) { if (depth == 0) xref++; return; }
            int n = mult * InsertFactor(br);
            string layer = parentLayer != null && string.Equals(br.Layer, "0", StringComparison.OrdinalIgnoreCase) ? parentLayer : br.Layer;
            if (btr.IsAnonymous && !br.IsDynamicBlock && !btr.IsLayout && depth < 16)
            {
                bool any = false;
                foreach (ObjectId id in btr)
                {
                    if (!id.ObjectClass.IsDerivedFrom(brClass)) continue;
                    var sub = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (sub == null || sub is Table) continue;
                    any = true;
                    CountBlock(tr, sub, n, layer, map, ref xref, depth + 1, brClass);
                }
                if (any) return;
            }
            string name = Blocks.EffectiveName(tr, br);
            string key = name + "\u0001" + layer;
            Acc a;
            if (!map.TryGetValue(key, out a)) map[key] = a = new Acc { Name = name, Layer = layer };
            a.Count += n;
        }

        // ------------------------------------------------------------------ chữ

        static void AddText(List<TextItem> list, string text, string layer, Point3d pos)
        {
            text = OneLine(text);
            if (string.IsNullOrWhiteSpace(text)) return;
            list.Add(new TextItem { Text = text, Layer = layer, Pos = pos });
        }

        static Point3d TextPoint(DBText t)
        {
            bool basic = t.HorizontalMode == TextHorizontalMode.TextLeft && t.VerticalMode == TextVerticalMode.TextBase;
            if (basic || t.HorizontalMode == TextHorizontalMode.TextAlign || t.HorizontalMode == TextHorizontalMode.TextFit) return t.Position;
            return t.AlignmentPoint;
        }

        static string MTextPlain(MText m)
        {
            try { return m.Text; } catch { return StripMText(m.Contents); }
        }

        static readonly Regex MtCodeRx = new Regex(@"\\[ACcFfHQTWp][^;]*;|\\S[^;]*;|\\[LlOoKkNX~]");

        /// <summary>Bỏ mã định dạng MText (\H2.5; \C1; {...} ...), \P thành xuống dòng.</summary>
        static string StripMText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\\\\", "\u0001").Replace("\\{", "\u0002").Replace("\\}", "\u0003");
            s = s.Replace("\\P", "\n");
            s = MtCodeRx.Replace(s, "");
            s = s.Replace("{", "").Replace("}", "");
            return s.Replace("\u0001", "\\").Replace("\u0002", "{").Replace("\u0003", "}");
        }

        static readonly Regex PctRx = new Regex("%%(\\d{3}|[cCdDpPuUoOkK%])");

        /// <summary>Đổi mã %%c %%d %%p %%nnn của Text thành ký tự; bỏ mã gạch chân/gạch trên.</summary>
        static string CleanDbText(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf("%%", StringComparison.Ordinal) < 0) return s ?? "";
            return PctRx.Replace(s, mm =>
            {
                string g = mm.Groups[1].Value;
                switch (char.ToLowerInvariant(g[0]))
                {
                    case 'c': return "Ø";
                    case 'd': return "°";
                    case 'p': return "±";
                    case '%': return "%";
                    case 'u':
                    case 'o':
                    case 'k': return "";
                }
                int code;
                return int.TryParse(g, NumberStyles.Integer, IC, out code) && code > 0 && code < 65536 ? ((char)code).ToString() : mm.Value;
            });
        }

        static string OneLine(string s)
        {
            if (s == null) return "";
            var parts = s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            return string.Join(" ", parts.Select(x => x.Trim()).Where(x => x.Length > 0));
        }

        // ================================================================== HÀM PHỤ: dim

        const int KThang = 0, KCung = 1, KBanKinh = 2, KDuongKinh = 3, KGoc = 4, KToaDo = 5, KKhac = 6;

        sealed class DimInfo
        {
            public ObjectId Id;
            public string Layer, Style, Text;
            public int Kind;
            /// <summary>Số đo: mét (dim chiều dài) hoặc độ (dim góc); NaN = không cộng.</summary>
            public double Value;
        }

        sealed class DimGroup
        {
            public string Key;
            public int Kind;
            public double Sum;
            public bool HasSum;
            public readonly List<ObjectId> Ids = new List<ObjectId>();
        }

        static string KindName(int k)
        {
            switch (k)
            {
                case KThang: return "Thẳng";
                case KCung: return "Chiều dài cung";
                case KBanKinh: return "Bán kính";
                case KDuongKinh: return "Đường kính";
                case KGoc: return "Góc";
                case KToaDo: return "Toạ độ";
                default: return "Khác";
            }
        }

        static string KindUnit(int k) => k == KGoc ? "độ" : (k == KToaDo || k == KKhac) ? "" : "m";

        static object KindTotal(DimGroup g) => g.HasSum ? (object)Math.Round(g.Sum, 3) : "";

        static int DimKind(Dimension d)
        {
            if (d is ArcDimension) return KCung;
            if (d is RotatedDimension || d is AlignedDimension) return KThang;
            if (d is RadialDimension || d is RadialDimensionLarge) return KBanKinh;
            if (d is DiametricDimension) return KDuongKinh;
            if (d is LineAngularDimension2 || d is Point3AngularDimension) return KGoc;
            if (d is OrdinateDimension) return KToaDo;
            return KKhac;
        }

        static List<DimInfo> ReadDims(ObjectId[] ids)
        {
            var res = new List<DimInfo>();
            if (ids == null || ids.Length == 0) return res;
            using (var tr = Cad.Db.TransactionManager.StartTransaction())
            {
                foreach (var id in ids)
                {
                    var d = tr.GetObject(id, OpenMode.ForRead) as Dimension;
                    if (d == null) continue;
                    var info = new DimInfo { Id = id, Layer = d.Layer, Kind = DimKind(d), Value = double.NaN };
                    try { info.Style = d.DimensionStyleName; } catch { info.Style = ""; }
                    if (string.IsNullOrEmpty(info.Style)) info.Style = "(không rõ)";
                    double m = double.NaN;
                    try { m = d.Measurement; } catch { }
                    if (IsNum(m))
                    {
                        if (info.Kind == KGoc) info.Value = m * 180.0 / Math.PI;
                        else if (info.Kind != KToaDo && info.Kind != KKhac) info.Value = Settings.ToMeter(m);
                    }
                    info.Text = DimDisplayText(tr, d, m);
                    res.Add(info);
                }
                tr.Commit();
            }
            return res;
        }

        /// <summary>
        /// Chữ dim đang hiển thị: lấy chữ trong block hình của dim (đúng như trên màn hình, kể cả chữ ghi đè);
        /// không có block thì định dạng số đo theo kiểu dim (thay "&lt;&gt;" trong chữ ghi đè).
        /// </summary>
        static string DimDisplayText(Transaction tr, Dimension d, double measurement)
        {
            string s = null;
            try
            {
                if (!d.DimBlockId.IsNull)
                {
                    var btr = tr.GetObject(d.DimBlockId, OpenMode.ForRead) as BlockTableRecord;
                    if (btr != null)
                    {
                        var parts = new List<string>();
                        foreach (ObjectId id in btr)
                        {
                            var o = tr.GetObject(id, OpenMode.ForRead);
                            if (o is MText m) parts.Add(MTextPlain(m));
                            else if (o is DBText t) parts.Add(CleanDbText(t.TextString));
                        }
                        if (parts.Count > 0) s = string.Join(" ", parts);
                    }
                }
            }
            catch { s = null; }
            if (string.IsNullOrWhiteSpace(s))
            {
                string ov = d.DimensionText ?? "";
                if (ov.Length > 0 && string.IsNullOrWhiteSpace(ov)) return "(ẩn chữ)";
                try { s = StripMText(d.FormatMeasurement(measurement, ov)); } catch { s = null; }
                if (string.IsNullOrWhiteSpace(s))
                {
                    string num = IsNum(measurement)
                        ? (DimKind(d) == KGoc ? Math.Round(measurement * 180 / Math.PI, 2).ToString("0.##", IC) + "°" : Math.Round(measurement, 2).ToString("0.##", IC))
                        : "";
                    s = ov.Length == 0 ? num : StripMText(ov.Replace("<>", num));
                }
            }
            s = OneLine(s);
            return s.Length == 0 ? "(ẩn chữ)" : s;
        }

        /// <summary>Nhóm dim theo khoá + loại; sắp theo khoá (tự nhiên) rồi theo loại.</summary>
        static List<DimGroup> GroupDims(List<DimInfo> dims, Func<DimInfo, string> keyOf)
        {
            var map = new Dictionary<string, DimGroup>(StringComparer.Ordinal);
            foreach (var d in dims)
            {
                string key = keyOf(d) ?? "";
                string mk = key + "\u0002" + d.Kind;
                DimGroup g;
                if (!map.TryGetValue(mk, out g)) map[mk] = g = new DimGroup { Key = key, Kind = d.Kind };
                g.Ids.Add(d.Id);
                if (IsNum(d.Value)) { g.Sum += d.Value; g.HasSum = true; }
            }
            return map.Values.OrderBy(g => g.Key, Natural.Instance).ThenBy(g => g.Kind).ToList();
        }

        // ================================================================== HÀM PHỤ: zoom từ bảng

        /// <summary>Tìm bảng tại điểm bấm, xác định dòng, trả về đối tượng của dòng (trong không gian hiện hành). Báo lỗi gọn -> null.</summary>
        static ObjectId[] RowObjectsAt(Point3d p)
        {
            var db = Cad.Db;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForRead);
                var tbClass = RXObject.GetClass(typeof(Table));
                Table best = null;
                double bestArea = double.MaxValue;
                foreach (ObjectId id in space)
                {
                    if (!id.ObjectClass.IsDerivedFrom(tbClass)) continue;
                    var tb = tr.GetObject(id, OpenMode.ForRead) as Table;
                    if (tb == null) continue;
                    Extents3d ext;
                    try { ext = tb.GeometricExtents; } catch { continue; }
                    double w = ext.MaxPoint.X - ext.MinPoint.X, h = ext.MaxPoint.Y - ext.MinPoint.Y;
                    double tol = Math.Max(w, h) * 1e-6;
                    if (p.X < ext.MinPoint.X - tol || p.X > ext.MaxPoint.X + tol || p.Y < ext.MinPoint.Y - tol || p.Y > ext.MaxPoint.Y + tol) continue;
                    if (w * h < bestArea) { best = tb; bestArea = w * h; }
                }
                if (best == null) { Cad.Msg("Không có bảng nào tại điểm bấm."); tr.Commit(); return null; }

                var links = Report.ReadRowObjects(tr, best);
                if (links.Count == 0)
                {
                    Cad.Msg("Bảng này không có liên kết đối tượng (không phải bảng thống kê X-MEP có nhớ dòng → đối tượng).");
                    tr.Commit();
                    return null;
                }
                int row = RowAt(best, p);
                if (row < 0) { Cad.Msg("Không xác định được dòng tại điểm bấm."); tr.Commit(); return null; }
                string label = RowLabel(best, row);
                List<ObjectId> ids;
                if (!links.TryGetValue(row, out ids))
                {
                    Cad.Msg("Dòng \"" + label + "\" không gắn đối tượng (tiêu đề / đầu cột / dòng TỔNG).");
                    tr.Commit();
                    return null;
                }
                var here = new List<ObjectId>();
                int other = 0;
                foreach (var id in ids)
                {
                    if (id.IsNull || id.IsErased || id.Database != db) continue;
                    var e = tr.GetObject(id, OpenMode.ForRead, true) as Entity;
                    if (e == null || e.IsErased) continue;
                    if (e.OwnerId == db.CurrentSpaceId) here.Add(id); else other++;
                }
                tr.Commit();
                if (here.Count == 0)
                {
                    Cad.Msg("Dòng \"" + label + "\": " + (other > 0 ? other + " đối tượng nằm ở không gian khác (Model/layout) - chuyển sang đó rồi bấm lại." : "các đối tượng đã bị xoá."));
                    return null;
                }
                Cad.Msg("Dòng \"" + label + "\": " + here.Count + " đối tượng" + (other > 0 ? " (+" + other + " ở không gian khác)" : "") + ".");
                return here.ToArray();
            }
        }

        /// <summary>Dòng của bảng chứa điểm p: theo khung ô (GetCellExtents) chiếu lên trục dòng của bảng; không được thì HitTest.</summary>
        static int RowAt(Table tb, Point3d p)
        {
            var x = tb.Direction.GetNormal();
            var y = tb.Normal.CrossProduct(x).GetNormal();
            double py = (p - Point3d.Origin).DotProduct(y);
            for (int r = 0; r < tb.Rows.Count; r++)
            {
                Point3dCollection pts;
                try { pts = tb.Cells[r, 0].GetExtents(); } catch { continue; }
                if (pts.Count == 0) continue;
                double lo = double.MaxValue, hi = double.MinValue;
                foreach (Point3d q in pts)
                {
                    double v = (q - Point3d.Origin).DotProduct(y);
                    lo = Math.Min(lo, v); hi = Math.Max(hi, v);
                }
                double tol = Math.Max(hi - lo, 1e-9) * 1e-6;
                if (py >= lo - tol && py <= hi + tol) return r;
            }
            try
            {
                var hit = tb.HitTest(p, tb.Normal);
                if (hit.Row >= 0 && hit.Row < tb.Rows.Count) return hit.Row;
            }
            catch { }
            return -1;
        }

        static string RowLabel(Table tb, int row)
        {
            var cells = new List<string>();
            for (int c = 0; c < Math.Min(tb.Columns.Count, 4); c++)
            {
                string s;
                try { s = tb.Cells[row, c].TextString; } catch { s = ""; }
                if (!string.IsNullOrWhiteSpace(s)) cells.Add(OneLine(s));
            }
            return cells.Count == 0 ? "dòng " + row : string.Join(" | ", cells);
        }

        static Extents3d? ExtentsOf(IEnumerable<ObjectId> ids)
        {
            Extents3d? all = null;
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null) continue;
                    try
                    {
                        var ext = e.GeometricExtents;
                        if (all.HasValue) { var a = all.Value; a.AddExtents(ext); all = a; }
                        else all = ext;
                    }
                    catch { }
                }
                tr.Commit();
            }
            return all;
        }

        /// <summary>Zoom khung nhìn hiện hành tới khung bao (WCS), chừa lề, giữ tỷ lệ khung nhìn (Editor.SetCurrentView).</summary>
        static void ZoomTo(Extents3d ext)
        {
            var ed = Cad.Ed;
            using (var view = ed.GetCurrentView())
            {
                var toDcs = WcsToDcs(view);
                double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                foreach (var c in Corners(ext))
                {
                    var q = c.TransformBy(toDcs);
                    minX = Math.Min(minX, q.X); maxX = Math.Max(maxX, q.X);
                    minY = Math.Min(minY, q.Y); maxY = Math.Max(maxY, q.Y);
                }
                double minSize = Settings.Paper(40);
                double w = Math.Max((maxX - minX) * 1.3, minSize), h = Math.Max((maxY - minY) * 1.3, minSize);
                double ratio = view.Height > 1e-12 ? view.Width / view.Height : 1.5;
                if (ratio <= 1e-9) ratio = 1.5;
                if (w / h > ratio) h = w / ratio; else w = h * ratio;
                view.CenterPoint = new Point2d((minX + maxX) / 2, (minY + maxY) / 2);
                view.Width = w;
                view.Height = h;
                ed.SetCurrentView(view);
            }
        }

        static Matrix3d WcsToDcs(ViewTableRecord v)
        {
            return (Matrix3d.Rotation(-v.ViewTwist, v.ViewDirection, v.Target)
                    * Matrix3d.Displacement(v.Target - Point3d.Origin)
                    * Matrix3d.PlaneToWorld(v.ViewDirection)).Inverse();
        }

        static IEnumerable<Point3d> Corners(Extents3d e)
        {
            var a = e.MinPoint; var b = e.MaxPoint;
            yield return new Point3d(a.X, a.Y, a.Z);
            yield return new Point3d(b.X, a.Y, a.Z);
            yield return new Point3d(b.X, b.Y, a.Z);
            yield return new Point3d(a.X, b.Y, a.Z);
            yield return new Point3d(a.X, a.Y, b.Z);
            yield return new Point3d(b.X, a.Y, b.Z);
            yield return new Point3d(b.X, b.Y, b.Z);
            yield return new Point3d(a.X, b.Y, b.Z);
        }

        static void Highlight(List<ObjectId> ids, bool on)
        {
            if (ids.Count == 0) return;
            try
            {
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    foreach (var id in ids)
                    {
                        if (id.IsErased) continue;
                        var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (e == null) continue;
                        try { if (on) e.Highlight(); else e.Unhighlight(); } catch { }
                    }
                    tr.Commit();
                }
            }
            catch { }
        }

        /// <summary>Khoanh vòng (layer XE-DANHDAU) quanh từng đối tượng - tối đa 500 vòng mỗi lần.</summary>
        static void DrawRings(ObjectId[] ids)
        {
            int n = 0;
            Cad.Tx((tr, db, space) =>
            {
                string layer = Layers.DanhDau.Ensure(tr, db);
                double rMin = Settings.Paper(3);
                foreach (var id in ids)
                {
                    if (n >= 500) break;
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null) continue;
                    Extents3d ext;
                    try { ext = e.GeometricExtents; } catch { continue; }
                    var c = new Point3d((ext.MinPoint.X + ext.MaxPoint.X) / 2, (ext.MinPoint.Y + ext.MaxPoint.Y) / 2, (ext.MinPoint.Z + ext.MaxPoint.Z) / 2);
                    double r = Math.Max(rMin, new Point2d(ext.MinPoint.X, ext.MinPoint.Y).GetDistanceTo(new Point2d(ext.MaxPoint.X, ext.MaxPoint.Y)) / 2 * 1.15);
                    Draw.AddCircle(tr, db, space, c, r, layer);
                    n++;
                }
            });
            if (ids.Length > 500) Cad.Msg("Chỉ khoanh 500/" + ids.Length + " đối tượng.");
        }

        // ================================================================== HÀM PHỤ: khung tên

        sealed class Frame
        {
            public ObjectId Id;
            public double MinX, MinY, MaxX, MaxY, Z;
            public string Name;
            public Dictionary<string, string> Attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public double W => MaxX - MinX;
            public double H => MaxY - MinY;
        }

        sealed class TagInfo
        {
            public string Tag, Sample;
            public int Count;
        }

        static Frame FrameOf(ObjectId id, Extents3d ext, string name)
        {
            return new Frame
            {
                Id = id, Name = name, Z = ext.MinPoint.Z,
                MinX = ext.MinPoint.X, MinY = ext.MinPoint.Y, MaxX = ext.MaxPoint.X, MaxY = ext.MaxPoint.Y,
            };
        }

        /// <summary>Bấm 1 block khung tên mẫu → mọi block cùng tên gốc trong Model (bỏ xref).</summary>
        static List<Frame> FramesByBlock(string msg)
        {
            var pk = Ask.Entity(msg, typeof(BlockReference));
            var res = new List<Frame>();
            var db = Cad.Db;
            string name;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var sample = (BlockReference)tr.GetObject(pk, OpenMode.ForRead);
                if (sample is Table) throw new UserException("Đó là bảng, không phải block khung tên.");
                name = Blocks.EffectiveName(tr, sample);
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                var brClass = RXObject.GetClass(typeof(BlockReference));
                var match = new Dictionary<ObjectId, bool>(); // định nghĩa block (kể cả biến thể *U của block động) -> đúng tên khung?
                foreach (ObjectId id in ms)
                {
                    if (!id.ObjectClass.IsDerivedFrom(brClass)) continue;
                    var br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null || br is Table) continue;
                    bool ok;
                    if (!match.TryGetValue(br.BlockTableRecord, out ok))
                    {
                        var btr = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                        ok = !btr.IsFromExternalReference && !btr.IsFromOverlayReference
                             && string.Equals(Blocks.EffectiveName(tr, br), name, StringComparison.OrdinalIgnoreCase);
                        match[br.BlockTableRecord] = ok;
                    }
                    if (!ok) continue;
                    Extents3d ext;
                    try { ext = br.GeometricExtents; } catch { continue; }
                    var f = FrameOf(id, ext, name);
                    ReadAttrs(tr, br, f.Attrs);
                    res.Add(f);
                }
                tr.Commit();
            }
            if (res.Count == 0) throw new UserException("Trong Model không có block \"" + name + "\" nào (khung mẫu phải nằm trong Model).");
            Cad.Msg("Khung tên: block \"" + name + "\".");
            return res;
        }

        /// <summary>Bấm 1 polyline chữ nhật kín → mọi polyline chữ nhật kín cùng layer trong Model.</summary>
        static List<Frame> FramesByLayer()
        {
            var pk = Ask.Entity("Chọn 1 khung (polyline chữ nhật kín) trên layer khung", typeof(Polyline));
            var res = new List<Frame>();
            var db = Cad.Db;
            string layer;
            int notRect = 0;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var sample = (Polyline)tr.GetObject(pk, OpenMode.ForRead);
                if (!IsRectangle(sample)) throw new UserException("Đối tượng chọn không phải polyline chữ nhật kín.");
                layer = sample.Layer;
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                var plClass = RXObject.GetClass(typeof(Polyline));
                foreach (ObjectId id in ms)
                {
                    if (!id.ObjectClass.IsDerivedFrom(plClass)) continue;
                    var pl = tr.GetObject(id, OpenMode.ForRead) as Polyline;
                    if (pl == null || !string.Equals(pl.Layer, layer, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!IsRectangle(pl)) { notRect++; continue; }
                    Extents3d ext;
                    try { ext = pl.GeometricExtents; } catch { continue; }
                    res.Add(FrameOf(id, ext, layer));
                }
                tr.Commit();
            }
            if (notRect > 0) Cad.Msg("Bỏ qua " + notRect + " polyline trên layer \"" + layer + "\" không phải chữ nhật kín.");
            Cad.Msg("Khung: polyline chữ nhật trên layer \"" + layer + "\".");
            return res;
        }

        static bool IsRectangle(Polyline pl)
        {
            var pts = new List<Point2d>();
            for (int i = 0; i < pl.NumberOfVertices; i++)
            {
                var v = pl.GetPoint2dAt(i);
                if (pts.Count > 0 && pts[pts.Count - 1].GetDistanceTo(v) < 1e-9) continue;
                if (Math.Abs(pl.GetBulgeAt(i)) > 1e-9 && (pl.Closed || i < pl.NumberOfVertices - 1)) return false;
                pts.Add(v);
            }
            bool closed = pl.Closed;
            if (pts.Count == 5 && pts[0].GetDistanceTo(pts[4]) < 1e-6 * Math.Max(1, pts[0].GetDistanceTo(pts[2]))) { pts.RemoveAt(4); closed = true; }
            if (!closed || pts.Count != 4) return false;
            for (int k = 0; k < 4; k++)
            {
                var v1 = pts[(k + 1) % 4] - pts[k];
                var v2 = pts[(k + 2) % 4] - pts[(k + 1) % 4];
                if (v1.Length < 1e-9 || v2.Length < 1e-9) return false;
                if (Math.Abs(v1.DotProduct(v2)) > 1e-3 * v1.Length * v2.Length) return false;
            }
            return true;
        }

        /// <summary>Bỏ khung nằm trọn trong khung khác (khung viền trong) và khung trùng. Trả về số khung đã bỏ.</summary>
        static int RemoveNested(List<Frame> frames)
        {
            var drop = new HashSet<int>();
            for (int i = 0; i < frames.Count; i++)
            {
                var a = frames[i];
                double tol = Math.Max(a.W, a.H) * 1e-6;
                for (int j = 0; j < frames.Count && !drop.Contains(i); j++)
                {
                    if (i == j || drop.Contains(j)) continue;
                    var b = frames[j];
                    bool inside = a.MinX >= b.MinX - tol && a.MaxX <= b.MaxX + tol && a.MinY >= b.MinY - tol && a.MaxY <= b.MaxY + tol;
                    if (!inside) continue;
                    bool same = Math.Abs(a.W * a.H - b.W * b.H) <= Math.Max(a.W * a.H, 1e-9) * 1e-6;
                    if (!same || j < i) drop.Add(i); // trùng hệt nhau: giữ cái đầu
                }
            }
            if (drop.Count == 0) return 0;
            var keep = new List<Frame>();
            for (int i = 0; i < frames.Count; i++) if (!drop.Contains(i)) keep.Add(frames[i]);
            frames.Clear();
            frames.AddRange(keep);
            return drop.Count;
        }

        /// <summary>
        /// Sắp khung: TheoHang = gom thành hàng (trên → dưới), trong hàng trái → phải; TheoCot = gom thành cột (trái → phải), trong cột trên → dưới;
        /// SoBanVe/SoHieu = theo giá trị thuộc tính tag (so tự nhiên), khung thiếu giá trị xếp cuối theo hàng.
        /// </summary>
        static List<Frame> OrderFrames(List<Frame> frames, string order, string tag)
        {
            List<Frame> res;
            if (order == "TheoCot")
            {
                res = new List<Frame>();
                foreach (var col in Cluster(frames.OrderBy(f => (f.MinX + f.MaxX) / 2).ToList(), f => f.MinX, f => f.MaxX))
                    res.AddRange(col.OrderByDescending(f => f.MaxY).ThenBy(f => f.MinX));
            }
            else
            {
                res = new List<Frame>();
                foreach (var row in Cluster(frames.OrderByDescending(f => (f.MinY + f.MaxY) / 2).ToList(), f => f.MinY, f => f.MaxY))
                    res.AddRange(row.OrderBy(f => f.MinX).ThenByDescending(f => f.MaxY));
            }
            if (!string.IsNullOrEmpty(tag) && (order == "SoBanVe" || order == "SoHieu"))
            {
                var pos = new Dictionary<Frame, int>();
                for (int i = 0; i < res.Count; i++) pos[res[i]] = i;
                res = res.OrderBy(f => string.IsNullOrWhiteSpace(Attr(f, tag)) ? 1 : 0)
                         .ThenBy(f => Attr(f, tag), Natural.Instance)
                         .ThenBy(f => pos[f]).ToList();
            }
            return res;
        }

        /// <summary>Gom các khung đã sắp theo trục thành nhóm: khung chồng ≥ 50% (theo trục) với khung đầu nhóm thì cùng nhóm.</summary>
        static List<List<Frame>> Cluster(List<Frame> sorted, Func<Frame, double> lo, Func<Frame, double> hi)
        {
            var groups = new List<List<Frame>>();
            List<Frame> cur = null;
            Frame head = null;
            foreach (var f in sorted)
            {
                if (cur != null)
                {
                    double ov = Math.Min(hi(f), hi(head)) - Math.Max(lo(f), lo(head));
                    double minLen = Math.Min(hi(f) - lo(f), hi(head) - lo(head));
                    if (ov >= 0.5 * minLen) { cur.Add(f); continue; }
                }
                cur = new List<Frame> { f };
                head = f;
                groups.Add(cur);
            }
            return groups;
        }

        static string Attr(Frame f, string tag)
        {
            string v;
            return tag != null && f.Attrs.TryGetValue(tag, out v) ? (v ?? "") : "";
        }

        static void ReadAttrs(Transaction tr, BlockReference br, Dictionary<string, string> into)
        {
            foreach (ObjectId aid in br.AttributeCollection)
            {
                var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                if (ar == null || into.ContainsKey(ar.Tag)) continue;
                into[ar.Tag] = AttrText(ar);
            }
        }

        static string AttrText(AttributeReference ar)
        {
            if (ar.IsMTextAttribute)
            {
                try
                {
                    using (var m = ar.MTextAttribute) return OneLine(m.Text);
                }
                catch { }
            }
            return OneLine(CleanDbText(ar.TextString));
        }

        static List<TagInfo> CollectTags(IEnumerable<Frame> frames) => CollectTags(frames.Select(f => f.Attrs));

        static List<TagInfo> CollectTags(IEnumerable<Dictionary<string, string>> attrSets)
        {
            var map = new Dictionary<string, TagInfo>(StringComparer.OrdinalIgnoreCase);
            var order = new List<TagInfo>();
            foreach (var a in attrSets)
            {
                foreach (var kv in a)
                {
                    TagInfo t;
                    if (!map.TryGetValue(kv.Key, out t)) { map[kv.Key] = t = new TagInfo { Tag = kv.Key }; order.Add(t); }
                    t.Count++;
                    if (string.IsNullOrWhiteSpace(t.Sample) && !string.IsNullOrWhiteSpace(kv.Value)) t.Sample = kv.Value;
                }
            }
            return order;
        }

        static void PrintTags(List<TagInfo> tags)
        {
            Cad.Msg("Các TAG thuộc tính có trong khung tên:");
            for (int i = 0; i < tags.Count; i++)
            {
                string s = tags[i].Sample ?? "";
                if (s.Length > 40) s = s.Substring(0, 39) + "…";
                Cad.Msg("  " + (i + 1).ToString(IC).PadLeft(2) + ". " + tags[i].Tag.PadRight(16) + " (" + tags[i].Count + " khung)" + (s.Length > 0 ? "  VD: " + s : ""));
            }
        }

        /// <summary>Đoán TAG mặc định: TAG đầu tiên có tên chứa 1 trong các từ gợi ý (khác TAG except); không có thì TAG đầu.</summary>
        static string GuessTag(List<TagInfo> tags, string except, params string[] hints)
        {
            foreach (var h in hints)
                foreach (var t in tags)
                    if (!string.Equals(t.Tag, except, StringComparison.OrdinalIgnoreCase) && t.Tag.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0) return t.Tag;
            foreach (var t in tags)
                if (!string.Equals(t.Tag, except, StringComparison.OrdinalIgnoreCase)) return t.Tag;
            return tags.Count > 0 ? tags[0].Tag : "";
        }

        /// <summary>
        /// Hỏi TAG: gõ số thứ tự (theo danh sách vừa in) hoặc tên TAG; multi: nối nhiều TAG bằng '+'; allowNone: '~' = không lấy.
        /// Nhớ lựa chọn theo tên TAG.
        /// </summary>
        static List<string> AskTags(string msg, List<TagInfo> tags, string key, string guess, bool multi, bool allowNone)
        {
            var names = tags.Select(t => t.Tag).ToList();
            string def = Settings.Get("nho." + key, "");
            bool defOk = (allowNone && def == BlankMark) || (!string.IsNullOrEmpty(def) && ParseTags(def, names) != null);
            if (!defOk) def = guess;
            string hint = " (số thứ tự hoặc tên TAG" + (multi ? "; ghép nhiều TAG bằng +" : "") + (allowNone ? "; " + BlankMark + " = bỏ trống" : "") + ")";
            var s = (Ask.Text(msg + hint, def) ?? "").Trim();
            if (allowNone && s == BlankMark) { Settings.Set("nho." + key, BlankMark); return new List<string>(); }
            var res = ParseTags(s, names);
            if (res == null || res.Count == 0) throw new UserException("Không có TAG \"" + s + "\". Các TAG có: " + string.Join(", ", names));
            if (!multi && res.Count > 1) throw new UserException("Chỉ chọn 1 TAG cho câu hỏi \"" + msg + "\".");
            Settings.Set("nho." + key, string.Join("+", res));
            return res;
        }

        static List<string> ParseTags(string s, List<string> names)
        {
            var res = new List<string>();
            foreach (var raw in s.Split(new[] { '+', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = raw.Trim();
                if (p.Length == 0) continue;
                int idx;
                if (int.TryParse(p, NumberStyles.Integer, IC, out idx) && idx >= 1 && idx <= names.Count) { res.Add(names[idx - 1]); continue; }
                int k = IndexOfIgnoreCase(names, p);
                if (k < 0) return null;
                res.Add(names[k]);
            }
            return res;
        }

        // ================================================================== HÀM PHỤ: in

        static Layout ModelLayout(Transaction tr, Database db)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            return (Layout)tr.GetObject(ms.LayoutId, OpenMode.ForRead);
        }

        static string AskDevice(List<string> devices)
        {
            string key = "nho.home.intudong.mayin";
            string def = Settings.Get(key, "DWG To PDF.pc3");
            while (true)
            {
                var s = (Ask.Text("Máy in (tên .pc3 hoặc số thứ tự; ? = xem danh sách)", def) ?? "").Trim();
                if (s == "?")
                {
                    Cad.Msg("Máy in có trên máy:");
                    for (int i = 0; i < devices.Count; i++) Cad.Msg("  " + (i + 1).ToString(IC).PadLeft(2) + ". " + devices[i]);
                    continue;
                }
                string found = null;
                int idx;
                if (int.TryParse(s, NumberStyles.Integer, IC, out idx) && idx >= 1 && idx <= devices.Count) found = devices[idx - 1];
                else
                {
                    int k = IndexOfIgnoreCase(devices, s);
                    if (k < 0) k = IndexOfIgnoreCase(devices, s + ".pc3");
                    if (k >= 0) found = devices[k];
                }
                if (found == null)
                    throw new UserException("Không có máy in \"" + s + "\" trên máy này (gõ ? ở câu hỏi máy in để xem danh sách).");
                Settings.Set(key, found);
                return found;
            }
        }

        /// <summary>Đuôi file khi máy in ghi ra file (PDF/DWF); null = gửi thẳng máy in. Máy in ảnh (1 trang) -> báo lỗi.</summary>
        static string PlotFileExt(string device)
        {
            string d = device.ToUpperInvariant();
            if (d.IndexOf("PDF", StringComparison.Ordinal) >= 0) return ".pdf";
            if (d.IndexOf("DWFX", StringComparison.Ordinal) >= 0) return ".dwfx";
            if (d.IndexOf("DWF", StringComparison.Ordinal) >= 0) return ".dwf";
            foreach (var r in new[] { "PNG", "JPG", "JPEG", "TIF", "BMP", "TGA", "PUBLISHTOWEB", "RASTER" })
                if (d.IndexOf(r, StringComparison.Ordinal) >= 0)
                    throw new UserException("Máy in \"" + device + "\" xuất ảnh 1 trang - chọn máy in PDF (VD DWG To PDF.pc3) để in nhiều trang.");
            return null;
        }

        static readonly Regex MediaSizeRx = new Regex(@"(\d+(?:\.\d+)?)[ _]*x[ _]*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);

        /// <summary>Khổ giấy nằm ngang theo tên (VD "(420.00_x_297.00_MM)"); không đọc được -> null.</summary>
        static bool? MediaIsLandscape(string name)
        {
            var m = MediaSizeRx.Match(name ?? "");
            double a, b;
            if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, IC, out a) || !double.TryParse(m.Groups[2].Value, NumberStyles.Float, IC, out b)) return null;
            return a >= b;
        }

        static string AskMedia(string device, List<string[]> media, bool wantLand)
        {
            string fKey = "nho.home.intudong.loc";
            string f = (Ask.Text("Lọc khổ giấy theo tên (VD A3, A1; * = tất cả)", Settings.Get(fKey, "A3")) ?? "").Trim();
            var list = new List<string[]>();
            foreach (var m in media)
            {
                if (f.Length == 0 || f == "*" || m[0].IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0 || m[1].IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0)
                    list.Add(m);
            }
            if (list.Count == 0) throw new UserException("Máy in \"" + device + "\" không có khổ giấy nào chứa \"" + f + "\" (gõ * để xem mọi khổ).");
            Settings.Set(fKey, f); // chỉ nhớ bộ lọc dùng được
            Cad.Msg("Khổ giấy của " + device + (f.Length == 0 || f == "*" ? "" : " có \"" + f + "\"") + ":");
            for (int i = 0; i < list.Count; i++) Cad.Msg("  " + (i + 1).ToString(IC).PadLeft(2) + ". " + list[i][1]);

            string key = "nho.home.intudong.kho";
            string remembered = Settings.Get(key, "");
            int def = -1;
            for (int i = 0; i < list.Count && def < 0; i++) if (string.Equals(list[i][0], remembered, StringComparison.OrdinalIgnoreCase)) def = i;
            // chưa nhớ: ưu tiên khổ "full bleed" cùng chiều với đa số khung, rồi khổ cùng chiều, rồi full bleed bất kỳ
            for (int i = 0; i < list.Count && def < 0; i++)
                if (list[i][0].IndexOf("full_bleed", StringComparison.OrdinalIgnoreCase) >= 0 && MediaIsLandscape(list[i][0]) == wantLand) def = i;
            for (int i = 0; i < list.Count && def < 0; i++) if (MediaIsLandscape(list[i][0]) == wantLand) def = i;
            for (int i = 0; i < list.Count && def < 0; i++) if (list[i][0].IndexOf("full_bleed", StringComparison.OrdinalIgnoreCase) >= 0) def = i;
            if (def < 0) def = 0;
            int k = Ask.Int("Chọn khổ giấy (số thứ tự)", def + 1, 1, list.Count);
            Settings.Set(key, list[k - 1][0]);
            Cad.Msg("Khổ giấy: " + list[k - 1][1]);
            return list[k - 1][0];
        }

        static string AskStyleSheet(List<string> avail)
        {
            string key = "nho.home.intudong.ctb";
            string def = Settings.Get(key, "monochrome.ctb");
            var s = (Ask.Text("Bảng nét in (.ctb/.stb; " + BlankMark + " = không dùng)", def) ?? "").Trim();
            if (s == BlankMark || s.Length == 0) { Settings.Set(key, BlankMark); return null; }
            int k = IndexOfIgnoreCase(avail, s);
            if (k < 0) k = IndexOfIgnoreCase(avail, s + ".ctb");
            if (k < 0)
            {
                Cad.Msg("Không có bảng nét \"" + s + "\" - in theo bảng nét đang gán cho Model.");
                return null;
            }
            Settings.Set(key, avail[k]);
            return avail[k];
        }

        /// <summary>
        /// In các khung vào 1 tài liệu nhiều trang (PlotEngine). docLand = chiều trang của cả tài liệu (PlotEngine chỉ ghép được
        /// các trang cùng chiều hiển thị: khổ ngang xoay 0° ≡ khổ dọc xoay 90°). Khung khác chiều được thu nhỏ vừa trang.
        /// Trả về số trang đã in.
        /// </summary>
        static int PlotFrames(List<Frame> frames, string device, string mediaName, string ctb, string outPath, bool docLand)
        {
            var db = Cad.Db;
            var psv = PlotSettingsValidator.Current;
            object oldBg = null;
            try { oldBg = AcCore.GetSystemVariable("BACKGROUNDPLOT"); AcCore.SetSystemVariable("BACKGROUNDPLOT", (short)0); } catch { oldBg = null; }
            var toDispose = new List<PlotSettings>();
            int pages = 0;
            bool ctbWarned = false;
            try
            {
                Matrix3d toDcs = Matrix3d.Identity;
                try { using (var v = Cad.Ed.GetCurrentView()) toDcs = WcsToDcs(v); } catch { toDcs = Matrix3d.Identity; }

                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var lo = ModelLayout(tr, db);

                    // 1) dựng + kiểm mọi trang trước (để biết đúng trang cuối, bỏ trang máy in không ghép được)
                    var plan = new List<KeyValuePair<PlotInfo, string>>();
                    PlotInfo first = null;
                    foreach (var f in frames)
                    {
                        var ps = new PlotSettings(true);
                        toDispose.Add(ps);
                        ps.CopyFrom(lo);
                        try { psv.SetPlotConfigurationName(ps, device, mediaName); }
                        catch (System.Exception ex) { throw new UserException("Khổ giấy không hợp lệ với máy in \"" + device + "\": " + ex.Message); }

                        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                        foreach (var c in new[] { new Point3d(f.MinX, f.MinY, f.Z), new Point3d(f.MaxX, f.MinY, f.Z), new Point3d(f.MaxX, f.MaxY, f.Z), new Point3d(f.MinX, f.MaxY, f.Z) })
                        {
                            var q = c.TransformBy(toDcs);
                            minX = Math.Min(minX, q.X); maxX = Math.Max(maxX, q.X);
                            minY = Math.Min(minY, q.Y); maxY = Math.Max(maxY, q.Y);
                        }
                        if (maxX - minX < 1e-9 || maxY - minY < 1e-9) continue;
                        psv.SetPlotWindowArea(ps, new Extents2d(minX, minY, maxX, maxY));
                        psv.SetPlotType(ps, Autodesk.AutoCAD.DatabaseServices.PlotType.Window);
                        psv.SetUseStandardScale(ps, true);
                        psv.SetStdScaleType(ps, StdScaleType.ScaleToFit);
                        psv.SetPlotCentered(ps, true);
                        var paper = ps.PlotPaperSize;
                        bool paperLand = paper.X >= paper.Y;
                        bool frameLand = (maxX - minX) >= (maxY - minY);
                        bool rotate = paperLand != docLand;
                        psv.SetPlotRotation(ps, rotate ? PlotRotation.Degrees090 : PlotRotation.Degrees000);
                        if (ctb != null)
                        {
                            try { psv.SetCurrentStyleSheet(ps, ctb); }
                            catch
                            {
                                if (!ctbWarned) Cad.Msg("Không gán được bảng nét \"" + ctb + "\" (bản vẽ dùng kiểu nét khác loại?) - in theo bảng nét của Model.");
                                ctbWarned = true;
                            }
                        }
                        var pi = new PlotInfo { Layout = lo.ObjectId, OverrideSettings = ps };
                        new PlotInfoValidator { MediaMatchingPolicy = MatchingPolicy.MatchEnabled }.Validate(pi);
                        if (first == null) first = pi;
                        else if (!first.IsCompatibleDocument(pi))
                        {
                            Cad.Msg("  Bỏ khung tại (" + Fmt0(f.MinX) + ", " + Fmt0(f.MinY) + "): máy in không ghép được trang này vào cùng tài liệu.");
                            continue;
                        }
                        string lab = string.IsNullOrEmpty(f.Name) ? "" : " " + f.Name;
                        plan.Add(new KeyValuePair<PlotInfo, string>(pi, lab + " tại (" + Fmt0(f.MinX) + ", " + Fmt0(f.MinY) + ") " + Fmt0(f.W) + "×" + Fmt0(f.H)
                            + (rotate ? " (xoay 90°)" : "") + (frameLand != docLand ? " (khác chiều - thu nhỏ vừa trang)" : "")));
                    }

                    // 2) in
                    if (plan.Count > 0)
                    {
                        using (var pe = PlotFactory.CreatePublishEngine())
                        {
                            var ppi = new PlotPageInfo();
                            pe.BeginPlot(null, null);
                            pe.BeginDocument(plan[0].Key, Cad.Doc.Name, null, 1, outPath != null, outPath);
                            for (int i = 0; i < plan.Count; i++)
                            {
                                pe.BeginPage(ppi, plan[i].Key, i == plan.Count - 1, null);
                                pe.BeginGenerateGraphics(null);
                                pe.EndGenerateGraphics(null);
                                pe.EndPage(null);
                                pages++;
                                Cad.Msg("  Trang " + pages + ":" + plan[i].Value);
                            }
                            pe.EndDocument(null);
                            pe.EndPlot(null);
                        }
                    }
                    tr.Commit();
                }
            }
            finally
            {
                foreach (var ps in toDispose) { try { ps.Dispose(); } catch { } }
                if (oldBg != null) { try { AcCore.SetSystemVariable("BACKGROUNDPLOT", oldBg); } catch { } }
            }
            if (pages == 0) throw new UserException("Không in được trang nào (khung có kích thước 0?).");
            return pages;
        }

        static string Fmt0(double v) => Math.Round(v).ToString("0", IC);

        // ================================================================== HÀM PHỤ: danh mục bản vẽ

        sealed class AttBlock
        {
            public ObjectId Id;
            public Dictionary<string, string> Attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        sealed class LayoutInfo
        {
            public string Name;
            public int Tab;
            public readonly List<AttBlock> Blocks = new List<AttBlock>();
        }

        static void DmbvFromLayouts(List<object[]> rows)
        {
            var db = Cad.Db;
            var los = new List<LayoutInfo>();
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var dict = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                var brClass = RXObject.GetClass(typeof(BlockReference));
                foreach (DBDictionaryEntry de in dict)
                {
                    var lo = tr.GetObject(de.Value, OpenMode.ForRead) as Layout;
                    if (lo == null || lo.ModelType) continue;
                    var li = new LayoutInfo { Name = lo.LayoutName, Tab = lo.TabOrder };
                    var btr = (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForRead);
                    foreach (ObjectId id in btr)
                    {
                        if (!id.ObjectClass.IsDerivedFrom(brClass)) continue;
                        var br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                        if (br == null || br is Table || br.AttributeCollection.Count == 0) continue;
                        var ab = new AttBlock { Id = id };
                        ReadAttrs(tr, br, ab.Attrs);
                        li.Blocks.Add(ab);
                    }
                    los.Add(li);
                }
                tr.Commit();
            }
            if (los.Count == 0) throw new UserException("Bản vẽ chưa có layout nào (ngoài Model).");
            los = los.OrderBy(l => l.Tab).ToList();
            var tags = CollectTags(los.SelectMany(l => l.Blocks).Select(b => b.Attrs));
            if (tags.Count == 0) throw new UserException("Không có block thuộc tính (khung tên) nào trong " + los.Count + " layout.");
            PrintTags(tags);
            string so = AskTags("TAG số hiệu bản vẽ", tags, "home.dmbv.sohieu", GuessTag(tags, null, "SOHIEU", "SO_HIEU", "SOBV", "SO", "NO", "DWG"), false, false)[0];
            var ten = AskTags("TAG tên bản vẽ", tags, "home.dmbv.ten", GuessTag(tags, so, "TENBV", "TEN", "TITLE", "NAME"), true, true);
            var want = new List<string> { so };
            want.AddRange(ten);

            int stt = 0, missing = 0;
            foreach (var l in los)
            {
                AttBlock best = null;
                int bestN = 0;
                foreach (var b in l.Blocks)
                {
                    int n = want.Count(t => b.Attrs.ContainsKey(t));
                    if (n > bestN) { best = b; bestN = n; }
                }
                if (best == null) missing++;
                rows.Add(new object[] { ++stt, best == null ? "" : Get(best.Attrs, so), best == null ? "" : JoinTags(best.Attrs, ten), l.Name });
            }
            if (missing > 0) Cad.Msg(missing + " layout không có khung tên chứa các TAG đã chọn (để trống số hiệu/tên).");
        }

        static List<ObjectId[]> DmbvFromFrames(List<object[]> rows)
        {
            var frames = FramesByBlock("Chọn 1 block khung tên mẫu (trong Model)");
            var tags = CollectTags(frames);
            if (tags.Count == 0) throw new UserException("Block khung tên không có thuộc tính - không đọc được số hiệu / tên bản vẽ.");
            PrintTags(tags);
            string so = AskTags("TAG số hiệu bản vẽ", tags, "home.dmbv.sohieu", GuessTag(tags, null, "SOHIEU", "SO_HIEU", "SOBV", "SO", "NO", "DWG"), false, false)[0];
            var ten = AskTags("TAG tên bản vẽ", tags, "home.dmbv.ten", GuessTag(tags, so, "TENBV", "TEN", "TITLE", "NAME"), true, true);
            string order = Kw("Thứ tự", "home.dmbv.thutu", "SoHieu", "SoHieu", "TheoHang", "TheoCot");
            frames = OrderFrames(frames, order, so);

            var links = new List<ObjectId[]>();
            int stt = 0;
            foreach (var f in frames)
            {
                rows.Add(new object[] { ++stt, Get(f.Attrs, so), JoinTags(f.Attrs, ten), "X=" + Fmt0(f.MinX) + ", Y=" + Fmt0(f.MinY) });
                links.Add(new[] { f.Id });
            }
            return links;
        }

        static string Get(Dictionary<string, string> a, string tag)
        {
            string v;
            return a.TryGetValue(tag, out v) ? (v ?? "") : "";
        }

        static string JoinTags(Dictionary<string, string> a, List<string> tags)
        {
            return string.Join(" ", tags.Select(t => Get(a, t).Trim()).Where(s => s.Length > 0));
        }

        // ------------------------------------------------------------------ so sánh tự nhiên

        /// <summary>So sánh tự nhiên: M-2 &lt; M-10, không phân biệt hoa thường.</summary>
        sealed class Natural : IComparer<string>
        {
            public static readonly Natural Instance = new Natural();

            static bool Dg(char c) => c >= '0' && c <= '9';

            public int Compare(string a, string b)
            {
                if (a == null) return b == null ? 0 : -1;
                if (b == null) return 1;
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
                int r = (a.Length - i).CompareTo(b.Length - j);
                return r != 0 ? r : string.CompareOrdinal(a, b);
            }
        }
    }
}
