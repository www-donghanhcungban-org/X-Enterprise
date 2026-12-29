using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using XEnterprise.Mep.AutoCAD.Core;

namespace XEnterprise.Mep.AutoCAD.Modules
{
    /// <summary>
    /// Hệ PCCC: rải đầu phun sprinkler, đầu báo cháy, vòng bán kính bảo vệ, thiết bị PCCC, ống chữa cháy,
    /// tính lưu lượng đầu phun và thống kê thiết bị. Mọi ký hiệu tự vẽ bằng code (mm giấy, tâm tại 0,0).
    /// </summary>
    public static class Pccc
    {
        // ================================================================== danh mục ký hiệu

        /// <summary>1 loại ký hiệu: từ khoá, tên block, tên đọc được, layer, hàm vẽ block.</summary>
        sealed class Sym
        {
            public readonly string Key, Block, Name;
            public readonly LayerDef Layer;
            /// <summary>Đối xứng tâm (xoay 180° không đổi hình) -> được đưa góc về hướng chữ đọc xuôi.</summary>
            public readonly bool Symmetric;
            public readonly Action<Transaction, Database, BlockTableRecord> Build;

            public Sym(string key, string block, string name, LayerDef layer, Action<Transaction, Database, BlockTableRecord> build, bool symmetric = true)
            {
                Key = key; Block = block; Name = name; Layer = layer; Build = build; Symmetric = symmetric;
            }
        }

        static readonly Sym[] Spks =
        {
            new Sym("Xuong", "XE_PCCC_SPK_XUONG", "Đầu phun sprinkler hướng xuống", Layers.PcccDauPhun, BuildSpkXuong),
            new Sym("Len", "XE_PCCC_SPK_LEN", "Đầu phun sprinkler hướng lên", Layers.PcccDauPhun, BuildSpkLen),
            new Sym("Ngang", "XE_PCCC_SPK_NGANG", "Đầu phun sprinkler gắn tường", Layers.PcccDauPhun, BuildSpkNgang, false),
        };

        static readonly Sym[] Baos =
        {
            new Sym("Khoi", "XE_PCCC_BAO_KHOI", "Đầu báo khói", Layers.PcccBaoChay, (tr, db, b) => BuildDetector(tr, db, b, "S")),
            new Sym("Nhiet", "XE_PCCC_BAO_NHIET", "Đầu báo nhiệt", Layers.PcccBaoChay, (tr, db, b) => BuildDetector(tr, db, b, "H")),
        };

        // từ khoá: chữ đầu khác nhau từng đôi (gõ tắt 1 chữ không nhầm loại)
        static readonly Sym[] Devs =
        {
            new Sym("HopCC", "XE_PCCC_HOPCC", "Hộp chữa cháy vách tường", Layers.PcccThietBi, BuildHopCC),
            new Sym("BinhCC", "XE_PCCC_BINHCC", "Bình chữa cháy xách tay", Layers.PcccThietBi, BuildBinhCC, false),
            new Sym("NutAn", "XE_PCCC_NUTAN", "Nút ấn báo cháy", Layers.PcccBaoChay, BuildNutAn),
            new Sym("ChuongDen", "XE_PCCC_CHUONGDEN", "Chuông đèn báo cháy", Layers.PcccBaoChay, BuildChuongDen),
            new Sym("TuTrungTam", "XE_PCCC_TUTRUNGTAM", "Tủ trung tâm báo cháy", Layers.PcccBaoChay, BuildTuTrungTam),
            new Sym("VanBaoDong", "XE_PCCC_VANBAODONG", "Van báo động", Layers.PcccThietBi, BuildVanBaoDong),
            new Sym("DongChay", "XE_PCCC_DONGCHAY", "Công tắc dòng chảy", Layers.PcccThietBi, BuildDongChay),
            new Sym("Exit", "XE_PCCC_DENEXIT", "Đèn chỉ dẫn thoát nạn (EXIT)", Layers.PcccThietBi, BuildDenExit),
        };

        static IEnumerable<Sym> AllSyms => Spks.Concat(Baos).Concat(Devs);

        /// <summary>Cỡ ống thép chữa cháy thông dụng (DN, mm).</summary>
        static readonly int[] StdDn = { 15, 20, 25, 32, 40, 50, 65, 80, 100, 125, 150, 200, 250, 300, 350, 400, 450, 500, 600 };

        /// <summary>Giới hạn số điểm lưới (chặn trường hợp nhập nhầm mm / đơn vị bản vẽ).</summary>
        const int MaxGridPoints = 20000;

        /// <summary>Khoảng cách tối thiểu từ đầu phun / đầu báo tới mép vùng (tường), mm thật.</summary>
        const double MepToiThieuDauPhun = 100, MepToiThieuDauBao = 500;

        /// <summary>Số cấp lồng tối đa khi bung mảng ARRAY / block lồng.</summary>
        const int MaxNest = 8;

        // ================================================================== NHÓM ĐẦU PHUN (100-199)

        [CommandMethod("XE_RAISPK", CommandFlags.Modal)]
        [MepMenu(Menus.PCCC, 110, "DauPhun", "Rải đầu phun sprinkler",
            Help = "Bấm 2 góc vùng (hoặc C chọn polyline kín, kể cả vùng lõm, có cung), chọn kiểu đầu phun Xuong/Len/Ngang (Ngang = gắn tường, phun theo +X của UCS), nhập khoảng cách TỐI ĐA giữa 2 đầu theo X và Y (m) theo TCVN 7336 / yêu cầu thiết kế. "
                 + "Lưới chia đều theo UCS: vùng chữ nhật thì hàng ngoài cùng cách mép ½ khoảng cách; vùng lõm/xiên/cong thì đầu sát mép được dời vào trong (cách mép ≥ 0.1 m), lệnh kiểm tra vùng phủ và hỏi thêm đầu bù chỗ hở. "
                 + "Báo số đầu, khoảng cách thực dx × dy, khoảng cách tới mép, điểm xa đầu nhất, diện tích bảo vệ/đầu.")]
        public static void RaiSpk() => Cad.Run("XE_RAISPK", () =>
        {
            var region = Ask.Region("Vùng rải đầu phun");
            var kieu = AskKw("Kiểu đầu phun (Xuong = hướng xuống, Len = hướng lên, Ngang = gắn tường)", "pccc.spk.kieu", "Xuong", "Xuong", "Len", "Ngang");
            double sx = AskMeters("Khoảng cách TỐI ĐA giữa 2 đầu phun theo X (m)", 3.0, 50, "pccc.spk.sx");
            double sy = AskMeters("Khoảng cách TỐI ĐA giữa 2 đầu phun theo Y (m)", 3.0, 50, "pccc.spk.sy");
            var sym = Find(Spks, kieu);
            RaiLuoi(region, sx, sy, sym, MepToiThieuDauPhun);
        });

        [CommandMethod("XE_BANKINH", CommandFlags.Modal)]
        [MepMenu(Menus.PCCC, 120, "DauPhun", "Vẽ vòng bán kính bảo vệ",
            Help = "Chọn các đầu phun / đầu báo (block, kể cả nằm trong mảng ARRAY, block lồng, MINSERT; Enter = tất cả block trong không gian hiện hành), nhập bán kính bảo vệ R (m) → vẽ vòng tròn tâm tại điểm chèn, layer XE-PCCC-BANKINH. "
                 + "Nếu vùng chọn lẫn block khác, lệnh hỏi có chỉ vẽ cho đầu phun/đầu báo X-MEP không. Vòng đã có (cùng tâm, cùng R) thì bỏ qua.")]
        public static void BanKinh() => Cad.Run("XE_BANKINH", () =>
        {
            var ids = Ask.SelectOrAll("Chọn đầu phun / đầu báo (block)", Ask.TypeFilter("INSERT"));
            List<Hit> list;
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                list = CollectInserts(tr, ids);
                tr.Commit();
            }
            if (list.Count == 0) throw new UserException("Không có block nào trong vùng chọn.");

            int nNested = list.Count(x => x.Nested);
            if (nNested > 0)
                Cad.Msg("Tìm thấy " + list.Count + " block, trong đó " + nNested + " block nằm trong mảng ARRAY / block lồng / MINSERT.");
            int nCover = list.Count(x => IsCoverBlock(x.Name));
            if (nCover > 0 && nCover < list.Count)
            {
                if (Ask.YesNo("Chỉ vẽ cho " + nCover + " đầu phun/đầu báo X-MEP (bỏ qua " + (list.Count - nCover) + " block khác)?", true))
                    list = list.Where(x => IsCoverBlock(x.Name)).ToList();
            }

            double rM = AskMeters("Bán kính bảo vệ R (m)", 2.0, 100, "pccc.bankinh.r");
            double r = Settings.Mm(rM * 1000.0);
            double tol = Settings.Mm(1.0);
            int made = 0, skipped = 0;
            string layerName = Layers.PcccBanKinh.Name;
            Cad.Tx((tr, db, space) =>
            {
                var layer = Layers.PcccBanKinh.Ensure(tr, db);
                // vòng đã có trên layer bán kính (cùng tâm, cùng R) -> không vẽ trùng
                var seen = new HashSet<string>();
                foreach (ObjectId id in space)
                {
                    if (id.ObjectClass.DxfName != "CIRCLE") continue;
                    var c = (Circle)tr.GetObject(id, OpenMode.ForRead);
                    if (string.Equals(c.Layer, layer, StringComparison.OrdinalIgnoreCase)) seen.Add(CircleKey(c.Center, c.Radius, tol));
                }
                foreach (var it in list)
                {
                    if (!seen.Add(CircleKey(it.Pos, r, tol))) { skipped++; continue; }
                    Draw.AddCircle(tr, db, space, it.Pos, r, layer);
                    made++;
                }
            });
            Cad.Msg("Đã vẽ " + made + " vòng bán kính R = " + F(rM) + " m (layer " + layerName + ")."
                    + (skipped > 0 ? " Bỏ qua " + skipped + " vòng đã có." : ""));
        });

        // ================================================================== NHÓM BÁO CHÁY (200-299)

        [CommandMethod("XE_RAIBAOCHAY", CommandFlags.Modal)]
        [MepMenu(Menus.PCCC, 210, "BaoChay", "Rải đầu báo cháy",
            Help = "Bấm 2 góc vùng (hoặc C chọn polyline kín), chọn loại đầu báo Khoi/Nhiet, nhập khoảng cách TỐI ĐA giữa 2 đầu báo (m; nhớ riêng từng loại, mặc định khói 9 m, nhiệt 7 m) - kiểm tra theo TCVN 5738 và chiều cao trần. "
                 + "Lưới chia đều theo UCS: vùng chữ nhật thì cách mép ½ khoảng cách; vùng lõm/xiên/cong thì đầu sát mép được dời vào trong (cách mép ≥ 0.5 m), lệnh kiểm tra vùng phủ và hỏi thêm đầu bù chỗ hở. "
                 + "Báo số đầu, khoảng cách thực, khoảng cách tới mép, điểm xa đầu nhất, diện tích bảo vệ/đầu.")]
        public static void RaiBaoChay() => Cad.Run("XE_RAIBAOCHAY", () =>
        {
            var region = Ask.Region("Vùng rải đầu báo cháy");
            var loai = AskKw("Loại đầu báo (Khoi = khói, Nhiet = nhiệt)", "pccc.bao.loai", "Khoi", "Khoi", "Nhiet");
            bool khoi = loai == "Khoi";
            double s = AskMeters("Khoảng cách TỐI ĐA giữa 2 đầu báo " + (khoi ? "khói" : "nhiệt") + " (m) - kiểm tra theo TCVN 5738 và chiều cao trần",
                khoi ? 9.0 : 7.0, 50, khoi ? "pccc.bao.khoi.s" : "pccc.bao.nhiet.s");
            RaiLuoi(region, s, s, Find(Baos, loai), MepToiThieuDauBao);
        });

        [CommandMethod("XE_THIETBIPCCC", CommandFlags.Modal)]
        [MepMenu(Menus.PCCC, 220, "BaoChay", "Chèn thiết bị PCCC",
            Help = "Chọn loại: HopCC (hộp chữa cháy), BinhCC (bình chữa cháy), NutAn (nút ấn báo cháy), ChuongDen (chuông đèn), TuTrungTam (tủ trung tâm báo cháy), "
                 + "VanBaoDong (van báo động), DongChay (công tắc dòng chảy), Exit (đèn EXIT). Nhập góc xoay 1 lần (theo UCS; ký hiệu đối xứng tự giữ chữ đọc xuôi, bình chữa cháy xoay đúng góc nhập) rồi bấm liên tiếp các điểm đặt; Enter để kết thúc.")]
        public static void ThietBi() => Cad.Run("XE_THIETBIPCCC", () =>
        {
            Cad.Msg("HopCC = hộp chữa cháy | BinhCC = bình chữa cháy | NutAn = nút ấn báo cháy | ChuongDen = chuông đèn báo cháy | TuTrungTam = tủ trung tâm báo cháy | "
                    + "VanBaoDong = van báo động | DongChay = công tắc dòng chảy | Exit = đèn EXIT");
            var kws = Devs.Select(d => d.Key).ToArray();
            var key = AskKw("Loại thiết bị", "pccc.tb.loai", "HopCC", kws);
            var sym = Find(Devs, key);

            double goc = Settings.GetDouble("nho.pccc.tb.goc", 0);
            goc = Ask.AngleDeg("Góc xoay thiết bị", goc);
            Settings.Set("nho.pccc.tb.goc", goc);
            // góc theo UCS. Ký hiệu đối xứng tâm: đưa về hướng chữ đọc xuôi (hình không đổi);
            // ký hiệu không đối xứng (bình chữa cháy - tam giác): giữ đúng góc đã nhập.
            double raw = UcsAngle(Cad.Ed.CurrentUserCoordinateSystem) + goc * Math.PI / 180.0;
            double rot = sym.Symmetric ? Geo.ReadableAngle(raw) : raw;

            int n = 0;
            try
            {
                while (true)
                {
                    var p = Ask.PointOrEnter("Điểm đặt " + Lc(sym.Name) + " (Enter = xong)");
                    if (!p.HasValue) break;
                    var pt = p.Value;
                    Cad.Tx((tr, db, space) =>
                    {
                        var layer = sym.Layer.Ensure(tr, db);
                        Blocks.Insert(tr, db, space, EnsureSym(tr, db, sym), pt, Settings.SymbolScale, rot, layer);
                    });
                    n++;
                }
            }
            finally
            {
                Cad.Msg(n > 0 ? "Đã đặt " + n + " " + Lc(sym.Name) + " (layer " + sym.Layer.Name + ")." : "Chưa đặt thiết bị nào.");
            }
        });

        // ================================================================== NHÓM ỐNG (300-399)

        [CommandMethod("XE_ONGCC", CommandFlags.Modal)]
        [MepMenu(Menus.PCCC, 310, "Ong", "Vẽ ống chữa cháy",
            Help = "Nhập đường kính DN (mm), bấm lần lượt các điểm theo tuyến ống (Enter = xong, U = lùi 1 điểm) hoặc C để chọn Line/Polyline/Arc có sẵn (lệnh hỏi xoá đường gốc; đường đã nằm trên layer XE-PCCC-ONG thì không vẽ lại, chỉ ghi lại nhãn). "
                 + "Vẽ polyline trên layer XE-PCCC-ONG và ghi nhãn \"DN..\" cạnh đoạn thẳng dài nhất (tuyến toàn cung thì ghi ở giữa cung).")]
        public static void OngCC() => Cad.Run("XE_ONGCC", () =>
        {
            int dn = Ask.Int("Đường kính ống DN (mm)", 65, 15, 1000, "pccc.ong.dn");
            if (Array.IndexOf(StdDn, dn) < 0) Cad.Msg("Lưu ý: DN" + dn + " không phải cỡ ống tiêu chuẩn.");
            ObjectId src;
            var temp = AskPipePath("ống chữa cháy", out src);
            Polyline pipe;
            try { pipe = Fresh(temp); }
            finally { temp.Dispose(); }
            if (pipe.Length < 1e-6) { pipe.Dispose(); throw new UserException("Tuyến ống có chiều dài bằng 0."); }

            // đường chọn có sẵn: đã là ống (layer XE-PCCC-ONG) -> chỉ ghi lại nhãn; layer khác -> hỏi xoá đường gốc
            string ongLayer = Layers.PcccOng.Name;
            bool daLaOng = false, xoaGoc = false;
            string srcLayer = null;
            if (!src.IsNull)
            {
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    srcLayer = ((Entity)tr.GetObject(src, OpenMode.ForRead)).Layer;
                    tr.Commit();
                }
                daLaOng = string.Equals(srcLayer, ongLayer, StringComparison.OrdinalIgnoreCase);
                if (!daLaOng) xoaGoc = Ask.YesNo("Xoá đường gốc (layer " + srcLayer + ") sau khi vẽ ống?", true);
            }

            string text = "DN" + dn;
            double lenM = Settings.ToMeter(pipe.Length);
            int replaced = 0;
            bool erased = false, locked = false;
            try
            {
                Cad.Tx((tr, db, space) =>
                {
                    var lbLayer = Layers.PcccGhiChu.Ensure(tr, db);
                    if (daLaOng)
                    {
                        // ống đã có: không vẽ chồng; nhãn DN cũ đúng vị trí nhãn mới thì thay
                        var t = LabelPipe(tr, db, space, pipe, text, lbLayer);
                        replaced = ReplaceOldLabels(tr, space, t, lbLayer);
                        return;
                    }
                    pipe.SetDatabaseDefaults(db);
                    pipe.Layer = Layers.PcccOng.Ensure(tr, db);
                    Draw.Add(tr, space, pipe);
                    LabelPipe(tr, db, space, pipe, text, lbLayer);
                    if (xoaGoc)
                    {
                        var e = (Entity)tr.GetObject(src, OpenMode.ForRead);
                        if (!e.IsErased)
                        {
                            var ltr = (LayerTableRecord)tr.GetObject(e.LayerId, OpenMode.ForRead);
                            if (ltr.IsLocked) locked = true;
                            else { e.UpgradeOpen(); e.Erase(); erased = true; }
                        }
                    }
                });
            }
            finally
            {
                if (pipe.ObjectId.IsNull) pipe.Dispose();
            }
            if (daLaOng)
            {
                Cad.Msg("Đường đã chọn đã là ống chữa cháy (layer " + ongLayer + ", dài " + F(lenM) + " m): không vẽ lại, chỉ ghi nhãn " + text
                        + (replaced > 0 ? " (thay " + replaced + " nhãn cũ)." : "."));
                return;
            }
            Cad.Msg("Đã vẽ ống " + text + " dài " + F(lenM) + " m (layer " + ongLayer + ")."
                    + (erased ? " Đã xoá đường gốc." : locked ? " Đường gốc nằm trên layer bị khoá - giữ nguyên." : !src.IsNull ? " Giữ đường gốc (layer " + srcLayer + ")." : ""));
        });

        [CommandMethod("XE_GHIDNCC", CommandFlags.Modal)]
        [MepMenu(Menus.PCCC, 320, "Ong", "Ghi DN ống chữa cháy",
            Help = "Bấm lần lượt vào các đoạn ống (Line/Polyline/Arc) rồi nhập nội dung (Enter = như lần trước; gõ số, VD 100, tự thành DN100). "
                 + "Nhãn ghi song song với ống, layer XE-PCCC-GHICHU. Enter khi chọn đoạn để kết thúc.")]
        public static void GhiDN() => Cad.Run("XE_GHIDNCC", () =>
        {
            int n = 0;
            try
            {
                while (true)
                {
                    var s = Ask.SegmentOrEnter("Chọn đoạn ống cần ghi DN");
                    if (!s.HasValue) break;
                    string def = Settings.Get("nho.pccc.ghidn", "DN" + Settings.GetInt("nho.pccc.ong.dn", 65));
                    string text = (Ask.Text("Nội dung ghi", def) ?? "").Trim();
                    if (text.Length > 0 && text.All(char.IsDigit)) text = "DN" + text;
                    if (text.Length == 0) { Cad.Msg("Nội dung trống - bỏ qua đoạn này."); continue; }
                    Settings.Set("nho.pccc.ghidn", text);

                    var seg = s.Value;
                    Cad.Tx((tr, db, space) =>
                    {
                        Point3d a = seg.A, b = seg.B;
                        TangentAt(tr, seg.Id, seg.At, ref a, ref b);
                        Draw.LabelAtSegment(tr, db, space, a, b, seg.At, text, Settings.Paper(1), Layers.PcccGhiChu.Ensure(tr, db));
                    });
                    n++;
                }
            }
            finally
            {
                Cad.Msg("Đã ghi " + n + " nhãn DN.");
            }
        });

        // ================================================================== NHÓM TÍNH TOÁN (400-499)

        [CommandMethod("XE_TINHSPK", CommandFlags.Modal)]
        [MepMenu(Menus.PCCC, 410, "TinhToan", "Tính lưu lượng đầu phun",
            Help = "Công thức q = K·√P. LuuLuong: biết áp lực P (bar) → q (L/min, L/s); ApLuc: biết lưu lượng q (L/min) → P = (q/K)² (bar). "
                 + "K theo L/min/bar^0.5 (K80 ≈ K5.6 hệ Mỹ, K115 ≈ K8.0; K hệ Mỹ × 14.4 = K hệ mét). Nhập số đầu phun hoạt động đồng thời N (mặc định 1) → tổng lưu lượng Q (L/s, m³/h). "
                 + "Lệnh cảnh báo khi K < 20 (có thể nhập K hệ Mỹ) hoặc P < 0.5 bar / > 12 bar (kiểm tra đơn vị).")]
        public static void TinhSpk() => Cad.Run("XE_TINHSPK", () =>
        {
            var mode = AskKw("Cần tính (LuuLuong = biết áp lực tính lưu lượng, ApLuc = biết lưu lượng tính áp lực)", "pccc.tinh.chedo", "LuuLuong", "LuuLuong", "ApLuc");
            double k = Ask.Double("Hệ số K của đầu phun (L/min/bar^0.5)", 80, remember: "pccc.k");
            double q, p;
            if (mode == "LuuLuong")
            {
                p = Ask.Double("Áp lực tại đầu phun P (bar)", 1.0, remember: "pccc.p");
                q = k * Math.Sqrt(p);
            }
            else
            {
                q = Ask.Double("Lưu lượng 1 đầu phun q (L/min)", 80, remember: "pccc.q");
                p = (q / k) * (q / k);
            }
            int n = Ask.Int("Số đầu phun hoạt động đồng thời N", 1, 1, 100000); // mặc định luôn 1 (không nhớ lần trước)
            double qTong = n * q; // L/min

            Cad.Msg("=== TÍNH ĐẦU PHUN SPRINKLER (q = K·√P) ===");
            Cad.Msg("Hệ số K = " + F(k) + " L/min/bar^0.5");
            if (mode == "LuuLuong")
            {
                Cad.Msg("Áp lực tại đầu phun P = " + F(p) + " bar (= " + F(p * 100) + " kPa ≈ " + F(p * 10.197) + " mH2O)");
                Cad.Msg("Lưu lượng 1 đầu q = K·√P = " + F(k) + " × √" + F(p) + " = " + F(q) + " L/min = " + F(q / 60.0) + " L/s");
            }
            else
            {
                Cad.Msg("Lưu lượng 1 đầu q = " + F(q) + " L/min = " + F(q / 60.0) + " L/s");
                Cad.Msg("Áp lực cần tại đầu phun P = (q/K)² = (" + F(q) + "/" + F(k) + ")² = " + F(p) + " bar (= " + F(p * 100) + " kPa ≈ " + F(p * 10.197) + " mH2O)");
            }
            Cad.Msg("Số đầu phun hoạt động đồng thời N = " + n);
            Cad.Msg("Tổng lưu lượng Q = N·q = " + F(qTong) + " L/min = " + F(qTong / 60.0) + " L/s = " + F(qTong * 0.06) + " m³/h");
            if (k < 20)
                Cad.Msg("Lưu ý: K = " + F(k) + " nhỏ bất thường - có thể là K hệ Mỹ (gpm/psi^0.5): K (L/min/bar^0.5) ≈ 14.4 × K(Mỹ) = " + F(k * 14.4) + ". Nếu đúng vậy, chạy lại với K hệ mét.");
            if (p < 0.5)
                Cad.Msg(mode == "LuuLuong"
                    ? "Lưu ý: P < 0.5 bar - dưới áp lực tối thiểu thường dùng tại đầu phun; kiểm tra đơn vị (nhập theo bar, 1 MPa = 10 bar)."
                    : "Lưu ý: P tính ra < 0.5 bar - thấp hơn áp lực tối thiểu thường dùng tại đầu phun; lấy theo áp lực tối thiểu của đầu phun / thiết kế.");
            if (p > 12) Cad.Msg("Lưu ý: áp lực > 12 bar - kiểm tra lại đơn vị (bar) và hệ số K.");
        });

        // ================================================================== NHÓM THỐNG KÊ (500-599)

        [CommandMethod("XE_TKPCCC", CommandFlags.Modal)]
        [MepMenu(Menus.PCCC, 510, "ThongKe", "Thống kê thiết bị PCCC",
            Help = "Chọn vùng (Enter = toàn bộ không gian hiện hành) → đếm block XE_PCCC_* (kể cả nằm trong mảng ARRAY, block lồng, MINSERT) và block khác nằm trên layer XE-PCCC-*, gộp theo tên thiết bị (block X-MEP hiện tên tiếng Việt). "
                 + "In kết quả rồi cho đặt bảng AutoCAD và/hoặc xuất Excel.")]
        public static void ThongKe() => Cad.Run("XE_TKPCCC", () =>
        {
            var ids = Ask.SelectOrAll("Chọn vùng thống kê thiết bị PCCC", Ask.TypeFilter("INSERT"));
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int nested = 0;
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var h in CollectInserts(tr, ids))
                {
                    bool ok = IsHtPccc(h.Name) || h.Layer.StartsWith("XE-PCCC-", StringComparison.OrdinalIgnoreCase);
                    if (!ok) continue;
                    int c;
                    counts.TryGetValue(h.Name, out c);
                    counts[h.Name] = c + 1;
                    if (h.Nested) nested++;
                }
                tr.Commit();
            }
            if (counts.Count == 0) { Cad.Msg("Không có thiết bị PCCC nào trong vùng chọn (block XE_PCCC_* hoặc block trên layer XE-PCCC-*)."); return; }
            if (nested > 0) Cad.Msg("Trong đó " + nested + " thiết bị nằm trong mảng ARRAY / block lồng / MINSERT (đã bung ra để đếm).");

            var known = AllSyms.ToList();
            int Rank(string blk)
            {
                for (int i = 0; i < known.Count; i++)
                    if (string.Equals(known[i].Block, blk, StringComparison.OrdinalIgnoreCase)) return i;
                return int.MaxValue;
            }
            string Ten(string blk)
            {
                foreach (var s in known)
                    if (string.Equals(s.Block, blk, StringComparison.OrdinalIgnoreCase)) return s.Name;
                return blk;
            }

            var rows = new List<object[]>();
            int stt = 0, tong = 0;
            foreach (var kv in counts.OrderBy(k => Rank(k.Key)).ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                rows.Add(new object[] { ++stt, Ten(kv.Key), kv.Value });
                tong += kv.Value;
            }
            rows.Add(new object[] { "", "TỔNG", tong });
            Report.Show("THỐNG KÊ THIẾT BỊ PCCC", new[] { "STT", "Thiết bị", "Số lượng" }, rows, "ThongKePCCC");
        });

        // ================================================================== rải lưới (dùng chung)

        /// <summary>
        /// Rải ký hiệu theo lưới đều (Geo.EvenGrid) trong vùng (WCS), dàn theo UCS hiện hành, khoảng cách tối đa sxM × syM (m).
        /// Vùng chữ nhật theo UCS: lưới chuẩn (cách mép ½ khoảng cách). Vùng khác: dời đầu sát mép vào trong (≥ mepMm),
        /// kiểm tra vùng phủ bằng điểm mẫu (bên trong + trên mép), hỏi thêm đầu bù chỗ hở; báo số liệu thật.
        /// </summary>
        static void RaiLuoi(List<Point3d> region, double sxM, double syM, Sym sym, double mepMm)
        {
            var ucs = Cad.Ed.CurrentUserCoordinateSystem;
            var toUcs = ucs.Inverse();
            bool ucsWorld = ucs.IsEqualTo(Matrix3d.Identity);
            var loc = new List<Point2d>();
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, z = 0;
            foreach (var p in region)
            {
                var q = p.TransformBy(toUcs);
                z = q.Z;
                loc.Add(new Point2d(q.X, q.Y));
                minX = Math.Min(minX, q.X); maxX = Math.Max(maxX, q.X);
                minY = Math.Min(minY, q.Y); maxY = Math.Max(maxY, q.Y);
            }
            double lx = maxX - minX, ly = maxY - minY;
            double signedArea = PolyArea(loc), area = Math.Abs(signedArea);
            if (lx < 1e-9 || ly < 1e-9 || area < 1e-9) throw new UserException("Vùng chọn có diện tích bằng 0.");

            double sx = Settings.Mm(sxM * 1000.0), sy = Settings.Mm(syM * 1000.0);
            double est = Math.Ceiling(lx / sx - 1e-9) * Math.Ceiling(ly / sy - 1e-9);
            if (est > MaxGridPoints)
                throw new UserException("Lưới quá dày (~" + F(est) + " điểm). Khoảng cách nhập theo MÉT; đơn vị bản vẽ hiện là " + Settings.Unit + " (đổi ở XE_CAIDAT).");

            int nx, ny;
            var grid = Geo.EvenGrid(region, sx, sy, ucs, out nx, out ny);
            double dx = lx / nx, dy = ly / ny;
            double dxM = Settings.ToMeter(dx), dyM = Settings.ToMeter(dy);
            double mep = Settings.Mm(mepMm), mepM = mepMm / 1000.0;
            bool rect = area >= lx * ly * 0.995;

            var heads = new List<Point2d>(grid.Count);
            foreach (var p in grid)
            {
                var q = p.TransformBy(toUcs);
                heads.Add(new Point2d(q.X, q.Y));
            }

            // bán kính phủ giới hạn: nửa đường chéo ô Sx × Sy (mọi điểm trong ô cách đầu ở tâm ô không quá giá trị này)
            double rLim = Math.Sqrt(sx * sx + sy * sy) / 2, rLimM = Settings.ToMeter(rLim);
            int moved = 0, dropped = 0, tight = 0;
            var extra = new List<Point2d>();
            KiemPhu kp = null;
            if (!rect)
            {
                bool ccw = signedArea > 0;
                // nút lưới nằm đúng trên mép (thuật toán tia có thể xếp vào "ngoài"): cũng lấy, rồi kéo vào trong như các đầu sát mép
                double onEdge = Settings.Mm(1);
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++)
                    {
                        var p = new Point2d(minX + dx * (i + 0.5), minY + dy * (j + 0.5));
                        if (!Geo.Inside(p, loc) && EdgeDist(p, loc) < onEdge) heads.Add(p);
                    }
                heads = PullFromEdges(heads, loc, ccw, mep, Math.Min(dx, dy) * 0.25, out moved, out dropped, out tight);
                kp = new KiemPhu(loc, ccw, minX, minY, nx, ny, dx, dy, rLim, mep, Settings.Mm(5));
                extra = kp.Fill(heads, Math.Min(dx, dy) * 0.5, 5000);
            }
            if (heads.Count == 0 && extra.Count == 0)
            {
                Cad.Msg("Không đặt được đầu nào trong vùng (vùng quá hẹp/lõm, đầu phải cách mép ≥ " + F(mepM) + " m) - giảm khoảng cách hoặc chia nhỏ vùng.");
                return;
            }
            if (extra.Count > 0)
            {
                if (heads.Count == 0) Cad.Msg("Lưới đều không có điểm nào nằm trong vùng.");
                else
                {
                    Point2d at; int nOver;
                    double far = kp.Far(heads, out at, out nOver);
                    Cad.Msg("Lưới đều để hở vùng phủ: điểm xa nhất cách đầu gần nhất " + F2(Settings.ToMeter(far)) + " m tại " + Xy(at, ucsWorld)
                            + " (giới hạn ½√(Sx² + Sy²) = " + F2(rLimM) + " m).");
                }
                if (!Ask.YesNo("Thêm " + extra.Count + " đầu bù chỗ hở?", true)) extra.Clear();
            }
            var all = new List<Point2d>(heads);
            all.AddRange(extra);
            if (all.Count == 0) { Cad.Msg("Không đặt đầu nào."); return; }

            // ký hiệu đối xứng (đầu báo có chữ S/H...): chữ luôn đọc xuôi; đầu phun gắn tường giữ đúng hướng phun +X của UCS
            double rot = sym.Symmetric ? Geo.ReadableAngle(UcsAngle(ucs)) : UcsAngle(ucs);
            Cad.Tx((tr, db, space) =>
            {
                var layer = sym.Layer.Ensure(tr, db);
                var bid = EnsureSym(tr, db, sym);
                foreach (var p in all) Blocks.Insert(tr, db, space, bid, new Point3d(p.X, p.Y, z).TransformBy(ucs), Settings.SymbolScale, rot, layer);
            });

            double areaM2 = Settings.ToMeter(Settings.ToMeter(area));
            Cad.Msg("Đã rải " + all.Count + " " + Lc(sym.Name) + " (lưới " + nx + " × " + ny + " theo UCS"
                    + (extra.Count > 0 ? ": " + heads.Count + " đầu lưới + " + extra.Count + " đầu bù chỗ hở" : "") + ", layer " + sym.Layer.Name + ").");
            Cad.Msg("Khoảng cách thực giữa 2 đầu của lưới: dx = " + F(dxM) + " m × dy = " + F(dyM) + " m (tối đa " + F(sxM) + " × " + F(syM) + " m).");
            if (rect)
            {
                Cad.Msg("Khoảng cách tới mép vùng: " + F(dxM / 2) + " m (theo X), " + F(dyM / 2) + " m (theo Y).");
                if (Math.Min(dx, dy) / 2 < mep * 0.999)
                    Cad.Msg("Lưu ý: vùng hẹp - đầu cách mép chỉ " + F(Math.Min(dxM, dyM) / 2) + " m (< " + F(mepM) + " m).");
                Cad.Msg("Diện tích bảo vệ/đầu: " + F(dxM) + " × " + F(dyM) + " = " + F(dxM * dyM) + " m² (diện tích vùng " + F(areaM2) + " m² / " + all.Count + " = " + F(areaM2 / all.Count) + " m²).");
                return;
            }

            double minEdge = double.MaxValue;
            foreach (var p in all) minEdge = Math.Min(minEdge, EdgeDist(p, loc));
            var notes = new List<string>();
            if (moved > 0) notes.Add("đã dời " + moved + " đầu sát mép vào trong, cách mép ≥ " + F(mepM) + " m");
            if (dropped > 0) notes.Add("bỏ " + dropped + " đầu nằm trên mép / trùng chỗ");
            Cad.Msg("Vùng không phải hình chữ nhật theo UCS: hàng ngoài cùng KHÔNG cách đều mép. Đầu gần mép nhất cách " + F(Settings.ToMeter(minEdge)) + " m"
                    + (notes.Count > 0 ? " (" + string.Join("; ", notes) + ")." : "."));
            if (tight > 0) Cad.Msg("Lưu ý: " + tight + " đầu ở chỗ hẹp vẫn cách mép < " + F(mepM) + " m - kiểm tra lại.");
            {
                Point2d at; int nOver;
                double far = kp.Far(all, out at, out nOver);
                Cad.Msg("Điểm xa đầu nhất trong vùng: cách đầu gần nhất " + F2(Settings.ToMeter(far)) + " m tại " + Xy(at, ucsWorld)
                        + "; giới hạn ½√(Sx² + Sy²) = " + F2(rLimM) + " m → " + (nOver == 0 ? "phủ kín." : "CÒN HỞ - cần thêm đầu."));
                if (moved > 0 || extra.Count > 0 || nOver > 0)
                    Cad.Msg("Mẹo: phòng có cạnh xiên thì xoay UCS theo cạnh phòng, phòng lõm thì chia thành các hình chữ nhật - lưới sẽ thẳng hàng và cách đều mép.");
            }
            double per = areaM2 / all.Count;
            Cad.Msg("Diện tích bảo vệ/đầu: diện tích vùng " + F(areaM2) + " m² / " + all.Count + " = " + F(per) + " m² (ô lưới dx × dy = " + F(dxM * dyM)
                    + " m², tối đa Sx × Sy = " + F(sxM * syM) + " m²).");
            if (per > sxM * syM * 1.0001) Cad.Msg("Lưu ý: diện tích bảo vệ/đầu vượt Sx × Sy - thiếu đầu.");
        }

        /// <summary>
        /// Dời các đầu cách mép &lt; mep vào trong theo pháp tuyến cạnh gần nhất (giữ vị trí dọc theo cạnh).
        /// Không dời được: đầu nằm trên mép (&lt; 1 mm) thì bỏ, còn lại giữ nguyên và đếm "tight". Đầu đã dời mà sát đầu khác (&lt; minSep) thì bỏ.
        /// </summary>
        static List<Point2d> PullFromEdges(List<Point2d> heads, List<Point2d> poly, bool ccw, double mep, double minSep, out int moved, out int dropped, out int tight)
        {
            moved = 0; dropped = 0; tight = 0;
            var res = new List<Point2d>(heads.Count);
            var shifted = new List<Point2d>();
            foreach (var p in heads)
            {
                int e; Point2d cp;
                double d = EdgeDist(p, poly, out e, out cp);
                if (d >= mep * 0.999) { res.Add(p); continue; }
                var q = p;
                bool ok = false;
                for (int it = 0; it < 4 && e >= 0; it++)
                {
                    var nv = InwardNormal(poly, e, ccw);
                    q = q + nv * (mep - (q - cp).DotProduct(nv));
                    if (!Geo.Inside(q, poly)) break;
                    if (EdgeDist(q, poly, out e, out cp) >= mep * 0.999) { ok = true; break; }
                }
                if (ok) shifted.Add(q);
                else if (d >= Settings.Mm(1) && Geo.Inside(p, poly)) { res.Add(p); tight++; }
                else dropped++;
            }
            foreach (var q in shifted)
            {
                bool near = false;
                foreach (var o in res) if (o.GetDistanceTo(q) < minSep) { near = true; break; }
                if (near) dropped++;
                else { res.Add(q); moved++; }
            }
            return res;
        }

        /// <summary>
        /// Kiểm tra vùng phủ trong đa giác (toạ độ UCS 2D): điểm mẫu bên trong (lưới ¼ ô) + trên mép (bước ⅛ ô),
        /// tìm điểm mẫu cách đầu gần nhất &gt; r, chọn đầu bù (tham lam: phủ nhiều điểm hở nhất, ưu tiên thẳng hàng/cột lưới, xa mép).
        /// </summary>
        sealed class KiemPhu
        {
            readonly double r, tol, half;
            readonly List<Point2d> samples = new List<Point2d>();
            readonly List<Point2d> cands = new List<Point2d>();
            readonly List<double> bonus = new List<double>();
            readonly List<double> wall = new List<double>();

            public KiemPhu(List<Point2d> poly, bool ccw, double minX, double minY, int nx, int ny, double dx, double dy, double r, double mep, double tol)
            {
                this.r = r; this.tol = tol;
                half = Math.Min(dx, dy) / 2;
                int sub = 4;
                while (sub > 1 && (double)(sub * nx + 1) * (sub * ny + 1) > 60000) sub /= 2;
                double hx = dx / sub, hy = dy / sub;
                for (int i = 0; i <= sub * nx; i++)
                {
                    for (int j = 0; j <= sub * ny; j++)
                    {
                        var p = new Point2d(minX + i * hx, minY + j * hy);
                        if (!Geo.Inside(p, poly)) continue;
                        samples.Add(p);
                        double dw = EdgeDist(p, poly);
                        if (dw < mep * 0.999) continue;
                        int align = (sub >= 2 && i % sub == sub / 2 ? 1 : 0) + (sub >= 2 && j % sub == sub / 2 ? 1 : 0);
                        AddCand(p, align, dw, half);
                    }
                }
                double perim = 0;
                for (int e = 0; e < poly.Count; e++) perim += poly[e].GetDistanceTo(poly[(e + 1) % poly.Count]);
                double hb = Math.Max(Math.Min(dx, dy) / 8, perim / 20000);
                for (int e = 0; e < poly.Count; e++)
                {
                    var a = poly[e];
                    var b = poly[(e + 1) % poly.Count];
                    double len = a.GetDistanceTo(b);
                    if (len < 1e-12) continue;
                    var nv = InwardNormal(poly, e, ccw);
                    int k = Math.Max(1, (int)Math.Ceiling(len / hb));
                    for (int t = 0; t < k; t++)
                    {
                        var p = a + (b - a) * ((double)t / k);
                        samples.Add(p);
                        foreach (var off in new[] { half, mep })
                        {
                            var c = p + nv * off;
                            if (!Geo.Inside(c, poly)) continue;
                            double dw = EdgeDist(c, poly);
                            if (dw >= mep * 0.999) AddCand(c, 0, dw, half);
                        }
                    }
                }
            }

            void AddCand(Point2d c, int align, double dw, double half)
            {
                cands.Add(c);
                wall.Add(dw);
                bonus.Add(0.45 * align + 0.09 * Math.Min(dw, half) / half);
            }

            /// <summary>Khoảng cách lớn nhất từ điểm mẫu tới đầu gần nhất (vị trí at), số điểm mẫu vượt r.</summary>
            public double Far(List<Point2d> heads, out Point2d at, out int nOver)
            {
                var idx = new PtIndex(r);
                foreach (var h in heads) idx.Add(h);
                double far = 0;
                at = samples.Count > 0 ? samples[0] : Point2d.Origin;
                nOver = 0;
                foreach (var s in samples)
                {
                    double d = idx.Nearest(s);
                    if (d > r + tol) nOver++;
                    if (d > far) { far = d; at = s; }
                }
                return far;
            }

            /// <summary>
            /// Chọn đầu bù cho các điểm mẫu chưa phủ (tham lam lười, tối đa maxAdd đầu, cách đầu khác ≥ minSep).
            /// Lượt 1 chỉ dùng vị trí cách mép ≥ ¼ ô lưới; lượt 2 (chỗ hẹp còn hở) mới dùng vị trí sát mép (≥ khoảng cách mép tối thiểu).
            /// </summary>
            public List<Point2d> Fill(List<Point2d> heads, double minSep, int maxAdd)
            {
                var res = new List<Point2d>();
                var hIdx = new PtIndex(r);
                foreach (var h in heads) hIdx.Add(h);
                var uIdx = new PtIndex(r);
                foreach (var s in samples) if (hIdx.Nearest(s) > r + tol) uIdx.Add(s);
                if (uIdx.Count == 0) return res;
                var done = new bool[uIdx.Count];
                int left = uIdx.Count;
                foreach (double wallMin in new[] { half * 0.5, 0.0 })
                {
                    if (left <= 0 || res.Count >= maxAdd) break;
                    var heap = new MaxHeap();
                    for (int i = 0; i < cands.Count; i++)
                    {
                        if (wall[i] < wallMin || hIdx.Nearest(cands[i]) < minSep) continue;
                        int cnt = uIdx.CountWithin(cands[i], r, done);
                        if (cnt > 0) heap.Push(cnt + bonus[i], i);
                    }
                    while (left > 0 && heap.Count > 0 && res.Count < maxAdd)
                    {
                        int ci = heap.Pop();
                        var c = cands[ci];
                        if (hIdx.Nearest(c) < minSep) continue;
                        int cnt = uIdx.CountWithin(c, r, done);
                        if (cnt == 0) continue;
                        double now = cnt + bonus[ci];
                        if (heap.Count > 0 && now < heap.Top - 1e-9) { heap.Push(now, ci); continue; }
                        res.Add(c);
                        hIdx.Add(c);
                        left -= uIdx.MarkWithin(c, r, done);
                    }
                }
                return res;
            }
        }

        /// <summary>Lưới băm điểm 2D (ô vuông cạnh cs) để tìm điểm gần nhất / đếm điểm trong bán kính nhanh.</summary>
        sealed class PtIndex
        {
            readonly double cs;
            readonly Dictionary<long, List<int>> map = new Dictionary<long, List<int>>();
            readonly List<Point2d> pts = new List<Point2d>();
            int minI = int.MaxValue, maxI = int.MinValue, minJ = int.MaxValue, maxJ = int.MinValue;

            public PtIndex(double cellSize) { cs = cellSize > 1e-12 ? cellSize : 1.0; }

            public int Count => pts.Count;

            static long Key(int i, int j) => ((long)i << 32) | (uint)j;

            int C(double v) => (int)Math.Floor(v / cs);

            public void Add(Point2d p)
            {
                int id = pts.Count;
                pts.Add(p);
                int i = C(p.X), j = C(p.Y);
                List<int> l;
                if (!map.TryGetValue(Key(i, j), out l)) { l = new List<int>(); map[Key(i, j)] = l; }
                l.Add(id);
                minI = Math.Min(minI, i); maxI = Math.Max(maxI, i);
                minJ = Math.Min(minJ, j); maxJ = Math.Max(maxJ, j);
            }

            /// <summary>Khoảng cách tới điểm gần nhất (không có điểm -> double.MaxValue). Tìm theo vành ô lan dần.</summary>
            public double Nearest(Point2d p)
            {
                if (pts.Count == 0) return double.MaxValue;
                int ci = C(p.X), cj = C(p.Y);
                int kMax = Math.Max(Math.Max(Math.Abs(ci - minI), Math.Abs(maxI - ci)), Math.Max(Math.Abs(cj - minJ), Math.Abs(maxJ - cj)));
                double best = double.MaxValue;
                for (int k = 0; k <= kMax; k++)
                {
                    if (k > 0 && best <= (k - 1) * cs) break;
                    if (k == 0) { Visit(ci, cj, p, ref best); continue; }
                    for (int d = -k; d <= k; d++) { Visit(ci + d, cj - k, p, ref best); Visit(ci + d, cj + k, p, ref best); }
                    for (int d = -k + 1; d <= k - 1; d++) { Visit(ci - k, cj + d, p, ref best); Visit(ci + k, cj + d, p, ref best); }
                }
                return best;
            }

            void Visit(int i, int j, Point2d p, ref double best)
            {
                List<int> l;
                if (!map.TryGetValue(Key(i, j), out l)) return;
                foreach (int id in l)
                {
                    double d = pts[id].GetDistanceTo(p);
                    if (d < best) best = d;
                }
            }

            public int CountWithin(Point2d p, double rad, bool[] done)
            {
                int n = 0;
                Scan(p, rad, id => { if (!done[id]) n++; });
                return n;
            }

            public int MarkWithin(Point2d p, double rad, bool[] done)
            {
                int n = 0;
                Scan(p, rad, id => { if (!done[id]) { done[id] = true; n++; } });
                return n;
            }

            void Scan(Point2d p, double rad, Action<int> f)
            {
                int i0 = C(p.X - rad), i1 = C(p.X + rad), j0 = C(p.Y - rad), j1 = C(p.Y + rad);
                double r2 = rad * rad;
                for (int i = i0; i <= i1; i++)
                {
                    for (int j = j0; j <= j1; j++)
                    {
                        List<int> l;
                        if (!map.TryGetValue(Key(i, j), out l)) continue;
                        foreach (int id in l)
                        {
                            double ex = pts[id].X - p.X, ey = pts[id].Y - p.Y;
                            if (ex * ex + ey * ey <= r2) f(id);
                        }
                    }
                }
            }
        }

        /// <summary>Đống nhị phân lấy phần tử ưu tiên lớn nhất (net48 không có PriorityQueue).</summary>
        sealed class MaxHeap
        {
            readonly List<double> pr = new List<double>();
            readonly List<int> ids = new List<int>();

            public int Count => pr.Count;
            public double Top => pr[0];

            public void Push(double p, int id)
            {
                pr.Add(p); ids.Add(id);
                int c = pr.Count - 1;
                while (c > 0)
                {
                    int par = (c - 1) / 2;
                    if (pr[par] >= pr[c]) break;
                    Swap(c, par);
                    c = par;
                }
            }

            public int Pop()
            {
                int res = ids[0];
                int last = pr.Count - 1;
                pr[0] = pr[last]; ids[0] = ids[last];
                pr.RemoveAt(last); ids.RemoveAt(last);
                int c = 0;
                while (true)
                {
                    int l = 2 * c + 1, rr = l + 1, m = c;
                    if (l < pr.Count && pr[l] > pr[m]) m = l;
                    if (rr < pr.Count && pr[rr] > pr[m]) m = rr;
                    if (m == c) break;
                    Swap(c, m);
                    c = m;
                }
                return res;
            }

            void Swap(int a, int b)
            {
                double tp = pr[a]; pr[a] = pr[b]; pr[b] = tp;
                int ti = ids[a]; ids[a] = ids[b]; ids[b] = ti;
            }
        }

        /// <summary>Khoảng cách từ p tới cạnh gần nhất của đa giác kín (thuần số học, không tạo đối tượng AcGe); trả chỉ số cạnh (i → i+1) và điểm gần nhất.</summary>
        static double EdgeDist(Point2d p, IList<Point2d> poly, out int edge, out Point2d cp)
        {
            double best = double.MaxValue;
            edge = -1; cp = p;
            int n = poly.Count;
            for (int i = 0; i < n; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % n];
                double ex = b.X - a.X, ey = b.Y - a.Y, l2 = ex * ex + ey * ey;
                if (l2 < 1e-18) continue;
                double t = ((p.X - a.X) * ex + (p.Y - a.Y) * ey) / l2;
                if (t < 0) t = 0; else if (t > 1) t = 1;
                double qx = a.X + t * ex, qy = a.Y + t * ey;
                double d = Math.Sqrt((p.X - qx) * (p.X - qx) + (p.Y - qy) * (p.Y - qy));
                if (d < best) { best = d; edge = i; cp = new Point2d(qx, qy); }
            }
            return best;
        }

        static double EdgeDist(Point2d p, IList<Point2d> poly)
        {
            int e; Point2d cp;
            return EdgeDist(p, poly, out e, out cp);
        }

        /// <summary>Pháp tuyến đơn vị hướng vào trong của cạnh i → i+1 (đa giác ngược chiều kim đồng hồ: bên trái).</summary>
        static Vector2d InwardNormal(IList<Point2d> poly, int edge, bool ccw)
        {
            var t = poly[(edge + 1) % poly.Count] - poly[edge];
            double l = t.Length;
            if (l < 1e-12) return new Vector2d(0, 0);
            t = t * (1.0 / l);
            return ccw ? new Vector2d(-t.Y, t.X) : new Vector2d(t.Y, -t.X);
        }

        static string Xy(Point2d p, bool ucsWorld) => "(" + F(p.X) + ", " + F(p.Y) + ")" + (ucsWorld ? "" : " theo UCS");

        // ================================================================== bung block lồng / mảng ARRAY / MINSERT

        /// <summary>1 block tìm thấy khi duyệt vùng chọn (đã bung mảng ARRAY, block lồng, MINSERT).</summary>
        struct Hit
        {
            /// <summary>Tên thật (block động -> tên gốc). Không bao giờ là tên ẩn danh *U.</summary>
            public string Name;
            /// <summary>Điểm chèn (WCS).</summary>
            public Point3d Pos;
            /// <summary>Layer hiệu dụng (đối tượng layer 0 trong block ăn theo block chứa).</summary>
            public string Layer;
            /// <summary>Nằm trong mảng / block lồng / ô MINSERT.</summary>
            public bool Nested;
        }

        static RXClass _brClass;
        static RXClass BrClass => _brClass ?? (_brClass = RXObject.GetClass(typeof(BlockReference)));

        /// <summary>
        /// Duyệt các INSERT đã chọn: block XE_PCCC_* lấy ngay (kể cả lồng sâu); block ẩn danh (mảng ARRAY...) luôn bung ra;
        /// block có tên khác: nếu bên trong có XE_PCCC_* thì lấy các block đó, không thì lấy chính nó (cấp ngoài cùng hoặc trong mảng).
        /// </summary>
        static List<Hit> CollectInserts(Transaction tr, IEnumerable<ObjectId> ids)
        {
            var res = new List<Hit>();
            var cache = new Dictionary<ObjectId, bool>();
            foreach (var id in ids)
            {
                var br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                if (br != null) Walk(tr, br, Matrix3d.Identity, null, 0, false, cache, res);
            }
            return res;
        }

        static void Walk(Transaction tr, BlockReference br, Matrix3d xf, string inhLayer, int depth, bool insideNamed, Dictionary<ObjectId, bool> cache, List<Hit> res)
        {
            if (br is Table) return;
            var geom = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
            if (geom == null || geom.IsFromExternalReference || geom.IsLayout) return;
            string name = EffName(tr, br, geom);
            string layer = inhLayer != null && br.Layer == "0" ? inhLayer : br.Layer;
            var cells = Cells(br);
            bool isHt = IsHtPccc(name);
            bool anon = name.StartsWith("*", StringComparison.Ordinal);
            bool open = !isHt && depth < MaxNest && (anon || HasHt(tr, br.BlockTableRecord, cache, depth + 1));
            if (!open)
            {
                if (isHt || (!anon && !insideNamed)) AddHits(br, xf, cells, name, layer, depth, res);
                return;
            }
            int before = res.Count;
            foreach (var c in cells)
            {
                var inner = xf * c * br.BlockTransform;
                foreach (ObjectId cid in geom)
                {
                    if (!cid.ObjectClass.IsDerivedFrom(BrClass)) continue;
                    var child = tr.GetObject(cid, OpenMode.ForRead) as BlockReference;
                    if (child != null) Walk(tr, child, inner, layer, depth + 1, insideNamed || !anon, cache, res);
                }
            }
            // block có tên mà không tìm thấy gì bên trong (VD vượt độ sâu) -> tính chính nó
            if (res.Count == before && !anon && !insideNamed) AddHits(br, xf, cells, name, layer, depth, res);
        }

        static void AddHits(BlockReference br, Matrix3d xf, List<Matrix3d> cells, string name, string layer, int depth, List<Hit> res)
        {
            foreach (var c in cells)
                res.Add(new Hit { Name = name, Pos = br.Position.TransformBy(xf * c), Layer = layer, Nested = depth > 0 || cells.Count > 1 });
        }

        /// <summary>Trong định nghĩa block (đệ quy, có nhớ kết quả) có block XE_PCCC_* nào không.</summary>
        static bool HasHt(Transaction tr, ObjectId btrId, Dictionary<ObjectId, bool> cache, int depth)
        {
            bool v;
            if (cache.TryGetValue(btrId, out v)) return v;
            cache[btrId] = false; // chặn vòng lặp
            bool found = false;
            var btr = tr.GetObject(btrId, OpenMode.ForRead) as BlockTableRecord;
            if (depth < MaxNest && btr != null && !btr.IsFromExternalReference && !btr.IsLayout)
            {
                foreach (ObjectId cid in btr)
                {
                    if (!cid.ObjectClass.IsDerivedFrom(BrClass)) continue;
                    var child = tr.GetObject(cid, OpenMode.ForRead) as BlockReference;
                    if (child == null || child is Table) continue;
                    var g = tr.GetObject(child.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (g == null || g.IsFromExternalReference || g.IsLayout) continue;
                    if (IsHtPccc(EffName(tr, child, g)) || HasHt(tr, child.BlockTableRecord, cache, depth + 1)) { found = true; break; }
                }
            }
            cache[btrId] = found;
            return found;
        }

        static string EffName(Transaction tr, BlockReference br, BlockTableRecord geom)
        {
            if (br.IsDynamicBlock)
            {
                var dyn = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                if (dyn != null) return dyn.Name;
            }
            return geom.Name;
        }

        /// <summary>Dời của từng ô MINSERT (hệ toạ độ cha); block thường: 1 ô đơn vị.</summary>
        static List<Matrix3d> Cells(BlockReference br)
        {
            var res = new List<Matrix3d>();
            var mi = br as MInsertBlock;
            int rows = mi == null ? 1 : Math.Max(1, (int)mi.Rows), cols = mi == null ? 1 : Math.Max(1, (int)mi.Columns);
            if (mi == null || (long)rows * cols <= 1 || (long)rows * cols > 100000)
            {
                res.Add(Matrix3d.Identity);
                return res;
            }
            var ocs = Matrix3d.PlaneToWorld(br.Normal);
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    var v = new Vector3d(c * mi.ColumnSpacing, r * mi.RowSpacing, 0).RotateBy(br.Rotation, Vector3d.ZAxis).TransformBy(ocs);
                    res.Add(Matrix3d.Displacement(v));
                }
            return res;
        }

        static bool IsHtPccc(string name) => name != null && name.StartsWith("XE_PCCC_", StringComparison.OrdinalIgnoreCase);

        // ================================================================== ký hiệu (mm giấy, tâm 0,0)

        static void BuildSpkXuong(Transaction tr, Database db, BlockTableRecord btr)
        {
            PCircle(tr, db, btr, 0, 0, 1.25);
            PDot(tr, db, btr, 0, 0, 0.5);
        }

        static void BuildSpkLen(Transaction tr, Database db, BlockTableRecord btr)
        {
            PCircle(tr, db, btr, 0, 0, 1.25);
            PLine(tr, db, btr, -1.25, 0, 1.25, 0);
            PLine(tr, db, btr, 0, -1.25, 0, 1.25);
        }

        /// <summary>Đầu phun gắn tường: nửa vòng tròn, cạnh thẳng nằm ở điểm chèn (phía tường), phun về +X.</summary>
        static void BuildSpkNgang(Transaction tr, Database db, BlockTableRecord btr)
        {
            var arc = new Arc(Point3d.Origin, Vector3d.ZAxis, 1.25, -Math.PI / 2, Math.PI / 2);
            arc.SetDatabaseDefaults(db);
            Put(tr, btr, arc);
            PLine(tr, db, btr, 0, -1.25, 0, 1.25);
            PDot(tr, db, btr, 0.5, 0, 0.3);
        }

        static void BuildDetector(Transaction tr, Database db, BlockTableRecord btr, string letter)
        {
            PCircle(tr, db, btr, 0, 0, 2.0);
            PText(tr, db, btr, letter, 0, 0, 1.8);
        }

        static void BuildHopCC(Transaction tr, Database db, BlockTableRecord btr)
        {
            PPoly(tr, db, btr, -3, -1.75, 3, -1.75, 3, 1.75, -3, 1.75);
            PText(tr, db, btr, "HCC", 0, 0, 1.5);
        }

        static void BuildBinhCC(Transaction tr, Database db, BlockTableRecord btr)
        {
            PPoly(tr, db, btr, -3, -1.7, 3, -1.7, 0, 3.5);
            PText(tr, db, btr, "BCC", 0, -0.55, 1.1);
        }

        static void BuildNutAn(Transaction tr, Database db, BlockTableRecord btr)
        {
            PPoly(tr, db, btr, -2, -2, 2, -2, 2, 2, -2, 2);
            PText(tr, db, btr, "NA", 0, 0, 1.6);
        }

        static void BuildChuongDen(Transaction tr, Database db, BlockTableRecord btr)
        {
            PCircle(tr, db, btr, 0, 0, 2.5);
            PText(tr, db, btr, "CĐ", 0, 0, 1.6);
        }

        static void BuildTuTrungTam(Transaction tr, Database db, BlockTableRecord btr)
        {
            PPoly(tr, db, btr, -3, -2, 3, -2, 3, 2, -3, 2);
            PPoly(tr, db, btr, -2.6, -1.6, 2.6, -1.6, 2.6, 1.6, -2.6, 1.6);
            PText(tr, db, btr, "TTBC", 0, 0, 1.2);
        }

        static void BuildVanBaoDong(Transaction tr, Database db, BlockTableRecord btr)
        {
            PPoly(tr, db, btr, -3, 0, 0, -2, 3, 0, 0, 2);
            PText(tr, db, btr, "VBĐ", 0, 0, 1.0);
        }

        static void BuildDongChay(Transaction tr, Database db, BlockTableRecord btr)
        {
            PPoly(tr, db, btr, 3, 0, 1.5, 2.6, -1.5, 2.6, -3, 0, -1.5, -2.6, 1.5, -2.6);
            PText(tr, db, btr, "CTDC", 0, 0, 1.0);
        }

        static void BuildDenExit(Transaction tr, Database db, BlockTableRecord btr)
        {
            PPoly(tr, db, btr, -3, -1.5, 3, -1.5, 3, 1.5, -3, 1.5);
            PText(tr, db, btr, "EXIT", 0, 0, 1.4);
        }

        static void PCircle(Transaction tr, Database db, BlockTableRecord btr, double x, double y, double r)
        {
            var c = new Circle(new Point3d(x, y, 0), Vector3d.ZAxis, r);
            c.SetDatabaseDefaults(db);
            Put(tr, btr, c);
        }

        static void PLine(Transaction tr, Database db, BlockTableRecord btr, double x1, double y1, double x2, double y2)
        {
            var l = new Line(new Point3d(x1, y1, 0), new Point3d(x2, y2, 0));
            l.SetDatabaseDefaults(db);
            Put(tr, btr, l);
        }

        /// <summary>Đa giác kín từ cặp toạ độ x,y.</summary>
        static void PPoly(Transaction tr, Database db, BlockTableRecord btr, params double[] xy)
        {
            var pl = new Polyline(xy.Length / 2);
            for (int i = 0; i < xy.Length / 2; i++) pl.AddVertexAt(i, new Point2d(xy[2 * i], xy[2 * i + 1]), 0, 0, 0);
            pl.Closed = true;
            pl.SetDatabaseDefaults(db);
            Put(tr, btr, pl);
        }

        /// <summary>Chấm đặc bán kính r (polyline 2 cung có bề rộng).</summary>
        static void PDot(Transaction tr, Database db, BlockTableRecord btr, double x, double y, double r)
        {
            var pl = new Polyline(2);
            pl.AddVertexAt(0, new Point2d(x - r / 2, y), 1, 0, 0);
            pl.AddVertexAt(1, new Point2d(x + r / 2, y), 1, 0, 0);
            pl.Closed = true;
            pl.SetDatabaseDefaults(db);
            pl.ConstantWidth = r;
            Put(tr, btr, pl);
        }

        /// <summary>Chữ viết tắt căn giữa (ngang + dọc) tại x,y.</summary>
        static void PText(Transaction tr, Database db, BlockTableRecord btr, string s, double x, double y, double h)
        {
            var t = new DBText();
            t.SetDatabaseDefaults(db);
            t.TextStyleId = Draw.EnsureTextStyle(tr, db);
            t.TextString = s;
            t.Height = h;
            t.Position = new Point3d(x, y, 0);
            t.HorizontalMode = TextHorizontalMode.TextCenter;
            t.VerticalMode = TextVerticalMode.TextVerticalMid;
            t.AlignmentPoint = new Point3d(x, y, 0);
            Put(tr, btr, t);
            t.AdjustAlignment(db);
        }

        /// <summary>
        /// Thêm hình vào định nghĩa block: layer 0, màu/nét/độ dày ByBlock.
        /// (Thay Blocks.Put của Core: dòng e.LinetypeId = ObjectId.Null ném eNullObjectId.)
        /// </summary>
        static void Put(Transaction tr, BlockTableRecord btr, Entity e)
        {
            e.Layer = "0";
            e.Color = Color.FromColorIndex(ColorMethod.ByBlock, 0);
            try { e.Linetype = "BYBLOCK"; } catch (Autodesk.AutoCAD.Runtime.Exception) { }
            e.LineWeight = LineWeight.ByBlock;
            btr.AppendEntity(e);
            tr.AddNewlyCreatedDBObject(e, true);
        }

        static ObjectId EnsureSym(Transaction tr, Database db, Sym sym) => Blocks.Ensure(tr, db, sym.Block, (btr, t) => sym.Build(t, db, btr));

        // ================================================================== tiện ích

        static string F(double v) => (Math.Abs(v) < 5e-4 ? 0.0 : v).ToString("0.###", CultureInfo.InvariantCulture);

        static string F2(double v) => (Math.Abs(v) < 5e-3 ? 0.0 : v).ToString("0.##", CultureInfo.InvariantCulture);

        static string Lc(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);

        static Sym Find(Sym[] list, string key)
        {
            foreach (var s in list) if (s.Key == key) return s;
            return list[0];
        }

        /// <summary>Hỏi từ khoá, nhớ lựa chọn lần trước (khoá "nho." + key).</summary>
        static string AskKw(string msg, string key, string def, params string[] kws)
        {
            var d = Settings.Get("nho." + key, def);
            if (Array.IndexOf(kws, d) < 0) d = def;
            var v = Ask.Keyword(msg, d, kws);
            if (Array.IndexOf(kws, v) < 0) v = d;
            Settings.Set("nho." + key, v);
            return v;
        }

        /// <summary>Hỏi 1 khoảng cách theo mét (&gt; 0, ≤ max), nhập sai (VD gõ mm) thì hỏi lại; nhớ giá trị hợp lệ.</summary>
        static double AskMeters(string msg, double def, double max, string key)
        {
            double d = Settings.GetDouble("nho." + key, def);
            if (!(d > 0 && d <= max)) d = def;
            while (true)
            {
                double v = Ask.Double(msg, d);
                if (v > 0 && v <= max)
                {
                    Settings.Set("nho." + key, v);
                    return v;
                }
                Cad.Msg("Nhập theo MÉT (VD 3.0), tối đa " + F(max) + " m. Nhập lại.");
            }
        }

        /// <summary>Góc trục X của UCS trên mặt phẳng XY (radian).</summary>
        static double UcsAngle(Matrix3d ucs)
        {
            var x = Vector3d.XAxis.TransformBy(ucs);
            return Math.Atan2(x.Y, x.X);
        }

        /// <summary>Diện tích có dấu (công thức Gauss; dương = ngược chiều kim đồng hồ).</summary>
        static double PolyArea(IList<Point2d> pts)
        {
            double s = 0;
            for (int i = 0, j = pts.Count - 1; i < pts.Count; j = i++) s += (pts[j].X * pts[i].Y) - (pts[i].X * pts[j].Y);
            return s / 2;
        }

        static bool IsCoverBlock(string name) =>
            name.StartsWith("XE_PCCC_SPK_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("XE_PCCC_BAO_", StringComparison.OrdinalIgnoreCase);

        static string CircleKey(Point3d c, double r, double tol) =>
            Math.Round(c.X / tol).ToString(CultureInfo.InvariantCulture) + "|" + Math.Round(c.Y / tol).ToString(CultureInfo.InvariantCulture) + "|"
            + Math.Round(r / tol).ToString(CultureInfo.InvariantCulture);

        /// <summary>Polyline mới (không mang theo thuộc tính/từ điển của đường gốc) cùng đỉnh, cung, cao độ.</summary>
        static Polyline Fresh(Polyline src)
        {
            var pl = new Polyline(src.NumberOfVertices);
            for (int i = 0; i < src.NumberOfVertices; i++) pl.AddVertexAt(i, src.GetPoint2dAt(i), src.GetBulgeAt(i), 0, 0);
            pl.Closed = src.Closed;
            pl.Normal = src.Normal;
            pl.Elevation = src.Elevation;
            return pl;
        }

        /// <summary>
        /// Như Ask.Path (bấm điểm, U lùi 1 điểm, Enter xong; C = chọn Line/Polyline/Arc có sẵn) nhưng trả thêm ObjectId đường gốc khi chọn C
        /// (Ask.Path của Core không trả id) để lệnh xử lý đường gốc, tránh vẽ chồng. Trả Polyline TẠM (WCS).
        /// </summary>
        static Polyline AskPipePath(string what, out ObjectId src)
        {
            src = ObjectId.Null;
            var ed = Cad.Ed;
            var o = new PromptPointOptions("\nĐiểm đầu " + what);
            o.Keywords.Add("Chon");
            o.AppendKeywordsToMessage = true;
            var r = ed.GetPoint(o);
            if (r.Status == PromptStatus.Keyword)
            {
                src = Ask.Entity("Chọn đường có sẵn (Line/Polyline/Arc)", typeof(Line), typeof(Polyline), typeof(Arc));
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    var pl = Geo.ToPolyline((Curve)tr.GetObject(src, OpenMode.ForRead));
                    tr.Commit();
                    if (pl == null) throw new UserException("Không đọc được đường đã chọn.");
                    return pl;
                }
            }
            if (r.Status != PromptStatus.OK) throw new CancelException();

            var ucsPts = new List<Point3d> { r.Value };
            while (true)
            {
                var last = ucsPts[ucsPts.Count - 1];
                var po = new PromptPointOptions("\nĐiểm tiếp theo (Enter = xong)") { UseBasePoint = true, BasePoint = last, AllowNone = true };
                if (ucsPts.Count > 1) { po.Keywords.Add("Undo"); po.AppendKeywordsToMessage = true; }
                var pr = ed.GetPoint(po);
                if (pr.Status == PromptStatus.None) break;
                if (pr.Status == PromptStatus.Keyword)
                {
                    if (ucsPts.Count > 1)
                    {
                        ed.DrawVector(ucsPts[ucsPts.Count - 2], last, -1, false); // xoá nét nháp
                        ucsPts.RemoveAt(ucsPts.Count - 1);
                    }
                    continue;
                }
                if (pr.Status != PromptStatus.OK) throw new CancelException();
                if (pr.Value.DistanceTo(last) < 1e-6) continue;
                ed.DrawVector(last, pr.Value, -1, false); // nét nháp (XOR), mất khi REDRAW
                ucsPts.Add(pr.Value);
            }
            if (ucsPts.Count < 2) throw new UserException("Cần ít nhất 2 điểm.");
            var wcs = new List<Point3d>();
            foreach (var p in ucsPts) wcs.Add(Ask.ToWcs(p));
            return Draw.Pline(wcs);
        }

        /// <summary>Xoá các nhãn "DN..." cũ (cùng layer) trùng vị trí căn với nhãn mới vừa ghi; trả số nhãn đã xoá.</summary>
        static int ReplaceOldLabels(Transaction tr, BlockTableRecord space, DBText fresh, string layer)
        {
            if (fresh == null) return 0;
            double tol = Settings.Paper(0.5);
            int n = 0;
            foreach (ObjectId id in space)
            {
                if (id == fresh.ObjectId || id.ObjectClass.DxfName != "TEXT") continue;
                var t = tr.GetObject(id, OpenMode.ForRead) as DBText;
                if (t == null || !string.Equals(t.Layer, layer, StringComparison.OrdinalIgnoreCase)) continue;
                if (!t.TextString.StartsWith("DN", StringComparison.OrdinalIgnoreCase)) continue;
                if (t.AlignmentPoint.DistanceTo(fresh.AlignmentPoint) > tol) continue;
                t.UpgradeOpen();
                t.Erase();
                n++;
            }
            return n;
        }

        /// <summary>
        /// Ghi nhãn ống: đoạn thẳng dài nhất (Draw.LabelOnPath) nếu nó đủ dài so với cung dài nhất;
        /// tuyến chủ yếu là cung thì ghi tại điểm giữa cung, theo tiếp tuyến (LabelOnPath ghi ở trung điểm dây cung - lệch khỏi ống).
        /// </summary>
        static DBText LabelPipe(Transaction tr, Database db, BlockTableRecord space, Polyline pl, string text, string layer)
        {
            double off = Settings.Paper(1);
            int n = pl.NumberOfVertices;
            int segs = pl.Closed ? n : n - 1;
            double bestStraight = 0, bestArc = 0; int arcIdx = -1;
            for (int i = 0; i < segs; i++)
            {
                if (Math.Abs(pl.GetBulgeAt(i)) < 1e-9)
                    bestStraight = Math.Max(bestStraight, pl.GetPoint3dAt(i).DistanceTo(pl.GetPoint3dAt((i + 1) % n)));
                else
                {
                    double len = pl.GetDistanceAtParameter(i + 1) - pl.GetDistanceAtParameter(i);
                    if (len > bestArc) { bestArc = len; arcIdx = i; }
                }
            }
            if (bestStraight > 1e-9 && bestStraight >= 0.5 * bestArc)
                return Draw.LabelOnPath(tr, db, space, pl, text, off, layer);
            if (arcIdx < 0) return null;
            var mid = pl.GetPointAtParameter(arcIdx + 0.5);
            var d = pl.GetFirstDerivative(arcIdx + 0.5);
            if (d.Length < 1e-12) return null;
            d = d.GetNormal();
            return Draw.LabelAtSegment(tr, db, space, mid - d, mid + d, mid, text, off, layer);
        }

        /// <summary>Hướng tiếp tuyến tại điểm 'at' trên đường (đúng cả với cung và đoạn cung của polyline).</summary>
        static void TangentAt(Transaction tr, ObjectId id, Point3d at, ref Point3d a, ref Point3d b)
        {
            try
            {
                var c = tr.GetObject(id, OpenMode.ForRead) as Curve;
                if (c == null) return;
                var d = c.GetFirstDerivative(c.GetParameterAtPoint(c.GetClosestPointTo(at, false)));
                if (d.Length < 1e-12) return;
                d = d.GetNormal();
                a = at - d; b = at + d;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception) { /* giữ a, b của Ask */ }
        }
    }
}
