using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using XEnterprise.Mep.AutoCAD.Core;

namespace XEnterprise.Mep.AutoCAD.Modules
{
    /// <summary>
    /// Hệ ĐHKK - thông gió (panel HVAC): vẽ ống gió chữ nhật/tròn, ghi kích thước ống, đặt + thống kê miệng gió,
    /// ống đồng gas, ống nước ngưng, tính chọn kích thước ống gió, tính diện tích tôn ống gió.
    /// </summary>
    public static class Dhkk
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Tiền tố tên block miệng gió (XE_TKMG lọc theo tiền tố này).</summary>
        const string MgPrefix = "XE_DHKK_MG_";
        const string Phi = "Ø";       // Ø
        const string M3h = "m³/h";    // m³/h

        // Không khí ~20°C, ống tôn mạ kẽm.
        const double Rho = 1.2;            // kg/m³
        const double Nu = 1.5e-5;          // m²/s
        const double Roughness = 0.09e-3;  // m

        // =====================================================================================  ỐNG GIÓ (100)

        [CommandMethod("XE_OGCN", CommandFlags.Modal)]
        [MepMenu(Menus.DHKK, 110, "OngGio", "Vẽ ống gió chữ nhật",
            Help = "Nhập rộng W, cao H (mm), chọn có vẽ đường tâm không, rồi bấm các điểm đường tâm ống (C = chọn Line/Polyline/Arc có sẵn; "
                 + "có vẽ đường tâm thì chính đường đã chọn được chuyển sang layer đường tâm, không vẽ chồng). "
                 + "Lệnh vẽ 2 nét ống ±W/2, bịt 2 đầu ống và ghi nhãn WxH phía ngoài ống; đường tâm có cung vẫn vẽ đúng.")]
        public static void VeOngChuNhat() => Cad.Run("XE_OGCN", () =>
        {
            double w = Ask.Double("Chiều rộng ống W (mm)", 500, remember: "dhkk.og.w");
            double h = Ask.Double("Chiều cao ống H (mm)", 300, remember: "dhkk.og.h");
            bool tam = AskYesNo("Vẽ đường tâm ống", false, "dhkk.og.tam");
            ObjectId src;
            using (var path = PickPath("đường tâm ống", out src))
                VeOngHaiNet(path, src, Settings.Mm(w), tam, F(w) + "x" + F(h), "W/2");
        });

        [CommandMethod("XE_OGTRON", CommandFlags.Modal)]
        [MepMenu(Menus.DHKK, 120, "OngGio", "Vẽ ống gió tròn",
            Help = "Nhập đường kính D (mm), chọn có vẽ đường tâm không, rồi bấm các điểm đường tâm ống (C = chọn đường có sẵn; "
                 + "có vẽ đường tâm thì chính đường đã chọn được chuyển sang layer đường tâm). "
                 + "Lệnh vẽ 2 nét ống ±D/2, bịt 2 đầu ống và ghi nhãn ØD phía ngoài ống.")]
        public static void VeOngTron() => Cad.Run("XE_OGTRON", () =>
        {
            double d = Ask.Double("Đường kính ống D (mm)", 250, remember: "dhkk.ogtron.d");
            bool tam = AskYesNo("Vẽ đường tâm ống", false, "dhkk.og.tam");
            ObjectId src;
            using (var path = PickPath("đường tâm ống", out src))
                VeOngHaiNet(path, src, Settings.Mm(d), tam, Phi + F(d), "D/2");
        });

        [CommandMethod("XE_GHIOG", CommandFlags.Modal)]
        [MepMenu(Menus.DHKK, 130, "OngGio", "Ghi kích thước ống gió",
            Help = "Bấm vào nét ống hoặc đường tâm tại chỗ cần ghi, nhập nội dung (VD 500x300, Ø250; Enter = như lần trước). "
                 + "Chữ nằm dọc theo ống, cách nét 1 mm giấy và tự đặt ra phía ngoài ống (bấm nét nào cũng được). Enter để kết thúc.")]
        public static void GhiKichThuocOng() => Cad.Run("XE_GHIOG", () =>
        {
            string def = Settings.Get("nho.dhkk.ghiog",
                F(Settings.GetDouble("nho.dhkk.og.w", 500)) + "x" + F(Settings.GetDouble("nho.dhkk.og.h", 300)));
            int n = 0;
            var walls = new Dictionary<string, ObjectId[]>(StringComparer.OrdinalIgnoreCase); // nét theo layer, tìm 1 lần/lệnh
            while (true)
            {
                var pick = Ask.SegmentOrEnter("Chọn đoạn ống cần ghi kích thước");
                if (!pick.HasValue) break;
                var s = pick.Value;
                string text = (Ask.Text("Nội dung ghi", def) ?? "").Trim();
                if (text.Length == 0) text = def;
                def = text;
                Settings.Set("nho.dhkk.ghiog", text);

                double off = Settings.Paper(1);
                double sa, sb;
                bool hasSize = LabelSize(text, out sa, out sb);
                bool below = false;
                if (string.Equals(s.Layer, Layers.DhkkTamOng.Name, StringComparison.OrdinalIgnoreCase))
                {
                    // bấm vào đường tâm: đẩy chữ ra ngoài mép ống (nửa bề rộng / đường kính)
                    if (hasSize) off += Settings.Mm(sa) / 2;
                }
                else
                {
                    // bấm vào 1 nét ống: lòng ống nằm phía "trên" của chữ thì đặt chữ xuống dưới nét bấm
                    below = DuctOnUpSide(s, hasSize ? sa : 0, hasSize ? sb : 0, walls);
                }
                Cad.Tx((tr, db, space) =>
                {
                    var gc = Layers.DhkkGhiChu.Ensure(tr, db);
                    if (below) LabelBelow(tr, db, space, s.A, s.B, s.At, text, off, gc);
                    else Draw.LabelAtSegment(tr, db, space, s.A, s.B, s.At, text, off, gc);
                });
                n++;
            }
            Cad.Msg("Đã ghi " + n + " nhãn kích thước ống gió.");
        });

        // =====================================================================================  MIỆNG GIÓ (200)

        [CommandMethod("XE_MIENGGIO", CommandFlags.Modal)]
        [MepMenu(Menus.DHKK, 210, "MiengGio", "Đặt miệng gió",
            Help = "Chọn loại: Cap (cấp), Hoi (hồi), THai (thải, gõ TH) - chữ nhật A x B; TRon (gõ TR) - khuếch tán tròn D. Nhập kích thước thật (mm), "
                 + "lưu lượng (m³/h, 0 = không ghi), góc xoay, rồi bấm các điểm đặt (Enter = xong). Block có thuộc tính LOAI, KT, LL "
                 + "để thống kê bằng XE_TKMG; ghi chú (VD MGC 600x600 - 500 m³/h) nằm ngay dưới miệng gió.")]
        public static void DatMiengGio() => Cad.Run("XE_MIENGGIO", () =>
        {
            // THai / TRon: bắt gõ tối thiểu 2 chữ (TH / TR) - gõ "T" không lặng lẽ ra miệng gió thải nữa
            string loai = AskKeyword("Loại miệng gió", "Cap", "dhkk.mg.loai", "Cap", "Hoi", "THai", "TRon");
            bool tron = loai == "TRon";
            string code = loai.ToUpperInvariant();
            double a, b;
            if (tron) a = b = Ask.Double("Đường kính miệng gió tròn D (mm)", 250, remember: "dhkk.mg.d");
            else AskRectSize(loai, out a, out b);
            double ll = Ask.Double("Lưu lượng (" + M3h + ", 0 = không ghi)", 0, allowZero: true, remember: "dhkk.mg.ll." + loai.ToLowerInvariant());
            double angDeg = Ask.AngleDeg("Góc xoay miệng gió", 0);

            string kt = tron ? Phi + F(a) : F(a) + "x" + F(b);
            string blockName = MgPrefix + code + "_" + (tron ? "D" + F(a) : F(a) + "x" + F(b));
            string note = MgCode(code) + " " + kt + (ll > 0 ? " - " + F(ll) + " " + M3h : "");
            double ucsAng = UcsAngle();
            double th = angDeg * Math.PI / 180;
            double rot = ucsAng + th;
            // Ghi chú nằm ngang theo UCS nhưng góc luôn đọc được (lệch 180° khi UCS xoay trong (90°, 270°]).
            // "Dưới" lấy theo chiều đọc của chính ghi chú -> chữ căn đỉnh luôn nằm ngoài, ngay dưới ký hiệu, không đè lên miệng gió.
            double textRot = Geo.ReadableAngle(ucsAng);
            var down = new Vector3d(Math.Sin(textRot), -Math.Cos(textRot), 0);
            // nửa bề cao của miệng gió đã xoay, đo theo phương đứng của ghi chú (không đổi khi lệch 180°)
            double halfY = tron ? a / 2 : (Math.Abs(a * Math.Sin(th)) + Math.Abs(b * Math.Cos(th))) / 2;
            var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "LOAI", code }, { "KT", kt }, { "LL", F(ll) }, { "GHICHU", note },
            };

            int n = 0;
            while (true)
            {
                var p = Ask.PointOrEnter("Điểm đặt miệng gió (Enter = xong)");
                if (!p.HasValue) break;
                var pos = p.Value;
                Cad.Tx((tr, db, space) =>
                {
                    var lay = Layers.DhkkMiengGio.Ensure(tr, db);
                    var gc = Layers.DhkkGhiChu.Ensure(tr, db);
                    var id = EnsureMgBlock(tr, db, blockName, code, a, b);
                    var br = Blocks.Insert(tr, db, space, id, pos, Settings.Mm(1), rot, lay, attrs);
                    var notePos = pos + down * (Settings.Mm(halfY) + Settings.Paper(1));
                    FixMgAttributes(tr, db, br, lay, gc, notePos, textRot);
                });
                n++;
            }
            Cad.Msg("Đã đặt " + n + " miệng gió " + note + ".");
        });

        [CommandMethod("XE_TKMG", CommandFlags.Modal)]
        [MepMenu(Menus.DHKK, 220, "MiengGio", "Thống kê miệng gió",
            Help = "Chọn vùng có miệng gió (Enter = cả bản vẽ). Lệnh đếm các miệng gió đặt bằng XE_MIENGGIO (block XE_DHKK_MG_*) "
                 + "theo loại, kích thước, lưu lượng, cộng tổng lưu lượng; xuất bảng lên bản vẽ hoặc Excel.")]
        public static void ThongKeMiengGio() => Cad.Run("XE_TKMG", () =>
        {
            var ids = Ask.SelectOrAll("Chọn miệng gió cần thống kê", Ask.TypeFilter("INSERT"));
            var groups = new Dictionary<string, MgGroup>(StringComparer.OrdinalIgnoreCase);
            int other = 0;
            using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var id in ids)
                {
                    var br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null) continue;
                    string name = Blocks.EffectiveName(tr, br);
                    if (!name.StartsWith(MgPrefix, StringComparison.OrdinalIgnoreCase)) { other++; continue; }
                    string code, kt; double ll;
                    ReadMg(name, Blocks.ReadAttributes(tr, br), out code, out kt, out ll);
                    string key = code + "|" + kt + "|" + F(ll);
                    MgGroup g;
                    if (!groups.TryGetValue(key, out g))
                    {
                        g = new MgGroup { Code = code, Kt = kt, Ll = ll, Area = SizeArea(kt) };
                        groups[key] = g;
                    }
                    g.Count += Blocks.SoLuong(br);
                }
                tr.Commit();
            }
            if (other > 0) Cad.Msg("Bỏ qua " + other + " block không phải miệng gió X-MEP.");
            if (groups.Count == 0)
            {
                Cad.Msg("Không có miệng gió X-MEP (block " + MgPrefix + "*) trong vùng chọn.");
                return;
            }

            var rows = new List<object[]>();
            int stt = 0, sumN = 0;
            double sumQ = 0;
            bool anyQ = false;
            foreach (var g in groups.Values.OrderBy(x => TypeOrder(x.Code)).ThenByDescending(x => x.Area).ThenBy(x => x.Kt, StringComparer.Ordinal).ThenBy(x => x.Ll))
            {
                bool hasQ = g.Ll > 0;
                rows.Add(new object[]
                {
                    ++stt, LoaiName(g.Code), g.Kt,
                    hasQ ? (object)g.Ll : null,
                    g.Count,
                    hasQ ? (object)(g.Ll * g.Count) : null,
                });
                sumN += g.Count;
                if (hasQ) { sumQ += g.Ll * g.Count; anyQ = true; }
            }
            rows.Add(new object[] { "", "TỔNG", "", "", sumN, anyQ ? (object)sumQ : null });
            Report.Show("THỐNG KÊ MIỆNG GIÓ",
                new[] { "STT", "Loại", "Kích thước", "Lưu lượng (" + M3h + ")", "Số lượng", "Tổng lưu lượng (" + M3h + ")" },
                rows, "ThongKeMiengGio");
        });

        // =====================================================================================  ỐNG ĐỒNG, NƯỚC NGƯNG (300)

        [CommandMethod("XE_ONGDONG", CommandFlags.Modal)]
        [MepMenu(Menus.DHKK, 310, "OngKhac", "Vẽ ống đồng gas (cặp lỏng/hơi)",
            Help = "Nhập Ø ống lỏng, Ø ống hơi (mm) và khoảng cách 2 ống trên giấy (mm), rồi bấm các điểm tuyến ống (C = chọn đường có sẵn). "
                 + "Lệnh vẽ cặp 2 đường song song (layer XE-DHKK-ONGDONG) và ghi nhãn ØLỏng/ØHơi, VD Ø6.35/Ø12.7.")]
        public static void VeOngDong() => Cad.Run("XE_ONGDONG", () =>
        {
            double dl = Ask.Double("Đường kính ống lỏng (mm)", 6.35, remember: "dhkk.od.long");
            double dh = Ask.Double("Đường kính ống hơi (mm)", 12.7, remember: "dhkk.od.hoi");
            double gap = Ask.Double("Khoảng cách 2 ống trên giấy (mm)", 1.5, remember: "dhkk.od.kc");
            string label = Phi + F(dl) + "/" + Phi + F(dh);
            using (var path = Ask.Path("tuyến ống đồng"))
            {
                Normalize(path);
                double half = Settings.Paper(gap) / 2;
                CheckRadius(path, half, "nửa khoảng cách 2 ống");
                Cad.Tx((tr, db, space) =>
                {
                    var lay = Layers.DhkkOngDong.Ensure(tr, db);
                    var sides = Draw.AddOffsets(tr, db, space, path, half, lay);
                    CheckOffsets(path, sides, half);
                    LabelPath(tr, db, space, path, label, half + Settings.Paper(1), Layers.DhkkGhiChu.Ensure(tr, db));
                });
                Cad.Msg("Đã vẽ cặp ống đồng " + label + " dài " + F2(Settings.ToMeter(path.Length)) + " m.");
            }
        });

        [CommandMethod("XE_NUOCNGUNG", CommandFlags.Modal)]
        [MepMenu(Menus.DHKK, 320, "OngKhac", "Vẽ ống nước ngưng",
            Help = "Nhập Ø ống (mm) và độ dốc (%), rồi bấm các điểm tuyến ống THEO CHIỀU NƯỚC CHẢY (C = chọn đường có sẵn: chính đường đó "
                 + "được chuyển thành ống nước ngưng, chiều chảy theo chiều vẽ đường). "
                 + "Lệnh vẽ ống (layer XE-DHKK-NUOCNGUNG), ghi nhãn VD Ø27 i=1% và mũi tên chiều chảy ở giữa đoạn thẳng dài nhất.")]
        public static void VeNuocNgung() => Cad.Run("XE_NUOCNGUNG", () =>
        {
            double d = Ask.Double("Đường kính ống nước ngưng (mm)", 27, remember: "dhkk.nn.d");
            double slope = Ask.Double("Độ dốc (%)", 1, remember: "dhkk.nn.i");
            string label = Phi + F(d) + " i=" + F(slope) + "%";
            ObjectId src;
            using (var path = PickPath("ống nước ngưng (theo chiều nước chảy)", out src))
            {
                Normalize(path);
                if (path.Length < 1e-9) throw new UserException("Đường ống có chiều dài bằng 0.");
                Cad.Tx((tr, db, space) =>
                {
                    var lay = Layers.DhkkNuocNgung.Ensure(tr, db);
                    PutRoute(tr, db, space, path, src, lay);
                    LabelPath(tr, db, space, path, label, Settings.Paper(1), Layers.DhkkGhiChu.Ensure(tr, db));
                    Point3d at; Vector3d dir; bool straight;
                    if (BestSpot(path, out at, out dir, out straight)) AddArrow(tr, db, space, at, dir, lay);
                });
                Cad.Msg("Đã vẽ ống nước ngưng " + label + " dài " + F2(Settings.ToMeter(path.Length)) + " m.");
            }
        });

        // =====================================================================================  TÍNH TOÁN (400)

        [CommandMethod("XE_CHONOG", CommandFlags.Modal)]
        [MepMenu(Menus.DHKK, 410, "TinhToan", "Tính chọn kích thước ống gió",
            Help = "Nhập lưu lượng (m³/h; gõ L để nhập theo L/s), chọn phương pháp: VanToc (A = Q/v) hoặc MaSat (ma sát đều, Darcy-Weisbach + Colebrook, ρ = 1.2 kg/m³, "
                 + "tôn mạ kẽm ε = 0.09 mm), chiều cao cố định H nếu có (0 = tự chọn). Lệnh in 3-6 phương án WxH (bội 50 mm, tỷ lệ cạnh ≤ 4) "
                 + "kèm De, v, ΔP/L, đề xuất 1 phương án và cho ghi kích thước lên bản vẽ.")]
        public static void ChonOngGio() => Cad.Run("XE_CHONOG", () =>
        {
            double q = AskFlow();
            string pp = AskKeyword("Phương pháp chọn ống", "VanToc", "dhkk.chonog.pp", "VanToc", "MaSat");
            double v = 0, dpL = 0;
            if (pp == "VanToc") v = Ask.Double("Vận tốc gió thiết kế (m/s)", 5, remember: "dhkk.chonog.v");
            else dpL = Ask.Double("Tổn thất ma sát thiết kế (Pa/m)", 1.0, remember: "dhkk.chonog.dp");
            double hFix = Ask.Double("Chiều cao ống cố định H (mm, 0 = tự chọn)", 0, allowZero: true, remember: "dhkk.chonog.h");
            if (hFix > 0 && hFix < 100)
            {
                Settings.Set("nho.dhkk.chonog.h", 0); // không nhớ giá trị sai
                throw new UserException("Chiều cao ống H phải ≥ 100 mm (hoặc 0 = tự chọn).");
            }
            if (v > 15) Cad.Msg("Lưu ý: vận tốc > 15 m/s là quá cao cho ống gió thông thường (ồn, tổn thất lớn).");
            if (dpL > 5) Cad.Msg("Lưu ý: ΔP/L > 5 Pa/m là rất lớn; ống gió thường chọn khoảng 0.6-1.5 Pa/m.");

            double qs = q / 3600.0; // m³/s
            double dReq;            // đường kính ống tròn cần (mm)
            Func<double, double, bool> ok;
            Cad.Msg("Q = " + F(q) + " " + M3h + " = " + F2(q / 3.6) + " L/s.");
            if (pp == "VanToc")
            {
                double aReq = qs / v; // m²
                dReq = Math.Sqrt(4 * aReq / Math.PI) * 1000;
                ok = (w, h) => w * h / 1e6 >= aReq * (1 - 1e-9);
                Cad.Msg("Phương pháp vận tốc: v = " + F(v) + " m/s -> tiết diện cần A = Q/v = " + aReq.ToString("0.0000", Inv)
                        + " m² (ống tròn cùng tiết diện D = " + F1(dReq) + " mm).");
            }
            else
            {
                dReq = SolveRoundD(qs, dpL) * 1000;
                ok = (w, h) => Huebscher(w, h) >= dReq * (1 - 1e-9);
                Cad.Msg("Phương pháp ma sát đều: ΔP/L = " + F(dpL) + " Pa/m -> ống tròn D = " + F1(dReq) + " mm (v = "
                        + F2(qs / (Math.PI * dReq * dReq / 4e6)) + " m/s). Darcy-Weisbach + Colebrook, ρ = 1.2 kg/m³, ν = 1.5e-5 m²/s, ε = 0.09 mm.");
            }

            var list = BuildOptions(ok, hFix);
            if (list.Count == 0)
                throw new UserException("Không tìm được tiết diện chữ nhật phù hợp (H ≤ 2000, tỷ lệ cạnh ≤ 4) - lưu lượng quá lớn cho 1 ống, nên chia nhánh.");
            if (ok(100, 100) && hFix <= 0)
                Cad.Msg("Lưu ý: lưu lượng nhỏ - cỡ nhỏ nhất 100x100 đã đủ (tốc độ/ma sát thực thấp hơn giá trị thiết kế).");
            foreach (var pa in list)
            {
                pa.De = Huebscher(pa.W, pa.H);
                pa.V = qs / (pa.W * pa.H / 1e6);
                pa.Dp = FrictionPerM(qs, pa.De / 1000);
            }
            int rec = 0;
            if (hFix <= 0)
            {
                rec = list.FindIndex(x => x.Ratio <= 2 + 1e-9);
                if (rec < 0)
                {
                    rec = 0;
                    for (int i = 1; i < list.Count; i++) if (list[i].Ratio < list[rec].Ratio) rec = i;
                }
            }

            Cad.Msg("PA   | W x H (mm)  | W/H  | De (mm) | v (m/s) | ΔP/L (Pa/m)");
            for (int i = 0; i < list.Count; i++)
            {
                var pa = list[i];
                Cad.Msg(string.Format(Inv, "{0,-4} | {1,-11} | {2,4:0.00} | {3,7:0} | {4,7:0.00} | {5,8:0.000}",
                    (i + 1) + (i == rec ? "*" : ""), pa.Text, pa.Ratio, pa.De, pa.V, pa.Dp));
            }
            Cad.Msg("Đề xuất (*): PA " + (rec + 1) + " = " + list[rec].Text
                    + (hFix > 0 ? " (W nhỏ nhất với H cố định)." : " (H thấp nhất có tỷ lệ cạnh ≤ 2)."));
            if (hFix > 0 && list[0].Ratio > 4 + 1e-9)
                Cad.Msg("Lưu ý: tỷ lệ cạnh > 4 - nên tăng H hoặc chia thành 2 ống.");
            double dr = Math.Max(100, Geo.RoundUp(dReq, 50));
            Cad.Msg("Nếu dùng ống tròn: " + Phi + F(dr) + " (v = " + F2(qs / (Math.PI * dr * dr / 4e6)) + " m/s, ΔP/L = "
                    + FrictionPerM(qs, dr / 1000).ToString("0.000", Inv) + " Pa/m).");

            if (!Ask.YesNo("Ghi kích thước lên bản vẽ", false)) return;
            int k = list.Count > 1 ? Ask.Int("Ghi phương án số", rec + 1, 1, list.Count) : 1;
            string text = list[k - 1].Text;
            var pt = Ask.Point("Điểm đặt chữ " + text);
            Cad.Tx((tr, db, space) =>
                Draw.AddText(tr, db, space, text, pt, Settings.TextHeight, Geo.ReadableAngle(UcsAngle()), Layers.DhkkGhiChu.Ensure(tr, db),
                    TextHorizontalMode.TextCenter, TextVerticalMode.TextVerticalMid));
            Settings.Set("nho.dhkk.ghiog", text); // XE_GHIOG lấy làm nội dung mặc định
        });

        [CommandMethod("XE_DTONG", CommandFlags.Modal)]
        [MepMenu(Menus.DHKK, 420, "TinhToan", "Tính diện tích tôn ống gió",
            Help = "Chọn các đường tâm ống CÙNG CỠ (Line/Polyline/Arc), nhập cỡ: 500x300 cho ống chữ nhật, D250 hoặc Ø250 cho ống tròn; "
                 + "lặp lại cho cỡ khác, Enter không chọn để kết thúc (Esc giữa chừng vẫn xuất phần đã cộng). "
                 + "Diện tích tôn = chiều dài × chu vi (chữ nhật 2(W+H), tròn πD); xuất bảng hoặc Excel.")]
        public static void DienTichTon() => Cad.Run("XE_DTONG", () =>
        {
            var groups = new Dictionary<string, DtGroup>(StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<ObjectId>();
            string def = Settings.Get("nho.dhkk.dt.kt", "500x300");
            var filter = Ask.TypeFilter("LINE,ARC,LWPOLYLINE,POLYLINE");
            while (true)
            {
                try
                {
                    var ids = Ask.Select("Chọn các đường tâm ống CÙNG CỠ (Enter không chọn = kết thúc)", filter);
                    if (ids.Length == 0) break;

                    double len = 0;
                    int cnt = 0, dup = 0;
                    using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                    {
                        foreach (var id in ids)
                        {
                            if (seen.Contains(id)) { dup++; continue; }
                            var c = tr.GetObject(id, OpenMode.ForRead) as Curve;
                            if (c == null) continue;
                            double l;
                            try { l = Math.Abs(c.GetDistanceAtParameter(c.EndParam) - c.GetDistanceAtParameter(c.StartParam)); }
                            catch (System.Exception) { continue; }
                            seen.Add(id);
                            len += l;
                            cnt++;
                        }
                        tr.Commit();
                    }
                    if (dup > 0) Cad.Msg(dup + " đường đã tính ở lượt trước - bỏ qua.");
                    if (cnt == 0) { Cad.Msg("Lượt này không có đường mới để tính."); continue; }

                    bool round; double a, b;
                    while (true)
                    {
                        string s = Ask.Text("Cỡ ống: WxH (mm) cho ống chữ nhật, VD 500x300; D250 hoặc Ø250 cho ống tròn", def);                        if (TryParseSize(s, false, out round, out a, out b)) break;
                        Cad.Msg("Không hiểu cỡ ống \"" + s + "\" - nhập lại, VD 500x300 hoặc D250.");
                    }
                    string kt = round ? Phi + F(a) : F(a) + "x" + F(b);
                    def = round ? "D" + F(a) : kt;
                    Settings.Set("nho.dhkk.dt.kt", def);

                    double lenM = Settings.ToMeter(len);
                    DtGroup g;
                    if (!groups.TryGetValue(kt, out g))
                    {
                        g = new DtGroup { Kt = kt, Round = round, A = a, B = b };
                        groups[kt] = g;
                    }
                    g.Len += lenM;
                    Cad.Msg("+ " + F(lenM) + " m ống " + kt + " (" + cnt + " đường); cỡ này cộng dồn " + F(g.Len) + " m.");
                }
                catch (CancelException)
                {
                    // Esc sau nhiều lượt: không bỏ công cộng dồn - dừng và xuất phần đã tính (lượt đang dở không tính)
                    if (groups.Count == 0) throw;
                    Cad.Msg("Esc - dừng chọn, xuất kết quả đã cộng dồn (lượt đang dở không tính).");
                    break;
                }
            }
            if (groups.Count == 0)
            {
                Cad.Msg("Chưa chọn đường nào - không có gì để tính.");
                return;
            }

            var rows = new List<object[]>();
            int stt = 0;
            double sumLen = 0, sumArea = 0;
            foreach (var g in groups.Values.OrderBy(x => x.Round ? 1 : 0).ThenByDescending(x => x.Perimeter).ThenByDescending(x => x.A))
            {
                double len = Math.Round(g.Len, 3);
                double area = Math.Round(g.Len * g.Perimeter, 3);
                rows.Add(new object[] { ++stt, g.Kt, len, Math.Round(g.Perimeter, 3), area });
                sumLen += len;
                sumArea += area;
            }
            rows.Add(new object[] { "", "TỔNG", Math.Round(sumLen, 3), "", Math.Round(sumArea, 3) });
            Report.Show("DIỆN TÍCH TÔN ỐNG GIÓ",
                new[] { "STT", "Kích thước", "Chiều dài (m)", "Chu vi (m)", "Diện tích (m²)" },
                rows, "DienTichTonOngGio");
        });

        // =====================================================================================  HÀM RIÊNG - VẼ ỐNG

        /// <summary>
        /// Vẽ ống 2 nét ±width/2 theo đường tâm (layer ống gió), bịt 2 đầu, đường tâm tuỳ chọn, nhãn phía ngoài ống.
        /// src = đường có sẵn người dùng chọn (C) hoặc ObjectId.Null: có đường gốc thì đường tâm là chính nó (đổi layer), không vẽ chồng.
        /// </summary>
        static void VeOngHaiNet(Polyline path, ObjectId src, double width, bool tam, string label, string halfName)
        {
            double half = width / 2;
            Normalize(path);
            CheckRadius(path, half, halfName);
            Cad.Tx((tr, db, space) =>
            {
                var lay = Layers.DhkkOngGio.Ensure(tr, db);
                var sides = Draw.AddOffsets(tr, db, space, path, half, lay);
                CheckOffsets(path, sides, half); // lỗi -> huỷ transaction, không để lại nét dở
                if (!path.Closed)
                {
                    AddCap(tr, db, space, path, path.StartParam, half, lay);
                    AddCap(tr, db, space, path, path.EndParam, half, lay);
                }
                if (tam) PutRoute(tr, db, space, path, src, Layers.DhkkTamOng.Ensure(tr, db));
                LabelPath(tr, db, space, path, label, half + Settings.Paper(1), Layers.DhkkGhiChu.Ensure(tr, db));
            });
            Cad.Msg("Đã vẽ ống " + label + " dài " + F2(Settings.ToMeter(path.Length)) + " m.");
        }

        /// <summary>
        /// Như Ask.Path (bấm các điểm, Enter = xong, U lùi 1 điểm; hoặc C chọn Line/Polyline/Arc có sẵn), trả Polyline TẠM (WCS)
        /// kèm src = ObjectId của đường có sẵn khi chọn bằng C (bấm điểm -> ObjectId.Null) để lệnh dùng lại chính đường đó.
        /// </summary>
        static Polyline PickPath(string what, out ObjectId src)
        {
            src = ObjectId.Null;
            var ed = Cad.Ed;
            var o = new PromptPointOptions("\nĐiểm đầu " + what);
            o.Keywords.Add("Chon");
            o.AppendKeywordsToMessage = true;
            var r = ed.GetPoint(o);
            if (r.Status == PromptStatus.Keyword)
            {
                var id = Ask.Entity("Chọn đường có sẵn (Line/Polyline/Arc)", typeof(Line), typeof(Polyline), typeof(Arc));
                Polyline pl;
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    pl = Geo.ToPolyline((Curve)tr.GetObject(id, OpenMode.ForRead));
                    tr.Commit();
                }
                if (pl == null) throw new UserException("Không đọc được đường đã chọn.");
                src = id;
                return pl;
            }
            if (r.Status != PromptStatus.OK) throw new CancelException();

            var pts = new List<Point3d> { r.Value }; // toạ độ UCS
            while (true)
            {
                var last = pts[pts.Count - 1];
                var po = new PromptPointOptions("\nĐiểm tiếp theo (Enter = xong)") { UseBasePoint = true, BasePoint = last, AllowNone = true };
                if (pts.Count > 1) { po.Keywords.Add("Undo"); po.AppendKeywordsToMessage = true; }
                var pr = ed.GetPoint(po);
                if (pr.Status == PromptStatus.None) break;
                if (pr.Status == PromptStatus.Keyword)
                {
                    if (pts.Count > 1)
                    {
                        ed.DrawVector(pts[pts.Count - 2], last, -1, false); // xoá nét nháp
                        pts.RemoveAt(pts.Count - 1);
                    }
                    continue;
                }
                if (pr.Status != PromptStatus.OK) throw new CancelException();
                if (pr.Value.DistanceTo(last) < 1e-6) continue;
                ed.DrawVector(last, pr.Value, -1, false); // nét nháp, mất khi REDRAW
                pts.Add(pr.Value);
            }
            if (pts.Count < 2) throw new UserException("Cần ít nhất 2 điểm.");
            var wcs = new List<Point3d>();
            foreach (var p in pts) wcs.Add(Ask.ToWcs(p));
            return Draw.Pline(wcs);
        }

        /// <summary>Đường tuyến (đường tâm ống gió / ống nước ngưng) trên layer của lệnh: dùng lại đường gốc nếu có, không thì thêm bản sao.</summary>
        static void PutRoute(Transaction tr, Database db, BlockTableRecord space, Polyline path, ObjectId src, string layer)
        {
            if (!AdoptSource(tr, src, layer)) AddCopy(tr, db, space, path, layer);
        }

        /// <summary>
        /// Chuyển chính đường người dùng đã chọn sang layer của lệnh (màu/nét/độ dày theo layer, bỏ bề rộng) thay vì thêm bản sao
        /// chồng khít lên (bóc chiều dài bằng cửa sổ sẽ bị gấp đôi). Không có đường gốc / đường gốc trên layer khoá -> false.
        /// </summary>
        static bool AdoptSource(Transaction tr, ObjectId src, string layer)
        {
            if (src.IsNull || src.IsErased) return false;
            var ent = tr.GetObject(src, OpenMode.ForRead) as Entity;
            if (ent == null) return false;
            var lr = tr.GetObject(ent.LayerId, OpenMode.ForRead) as LayerTableRecord;
            if (lr != null && lr.IsLocked)
            {
                Cad.Msg("Đường đã chọn nằm trên layer khoá \"" + ent.Layer + "\": giữ nguyên, vẽ thêm 1 đường trên layer " + layer
                        + " (lưu ý 2 đường trùng nhau khi bóc khối lượng).");
                return false;
            }
            string old = ent.Layer;
            ent.UpgradeOpen();
            ent.Layer = layer;
            ent.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
            try { ent.Linetype = "BYLAYER"; } catch (System.Exception) { }
            ent.LineWeight = LineWeight.ByLayer;
            if (ent is Polyline pl) Normalize(pl);
            else if (ent is Line ln) ln.Thickness = 0;
            else if (ent is Arc arc) arc.Thickness = 0;
            if (!string.Equals(old, layer, StringComparison.OrdinalIgnoreCase))
                Cad.Msg("Đường đã chọn được chuyển sang layer " + layer + " (dùng lại, không vẽ chồng).");
            return true;
        }

        /// <summary>Bỏ bề rộng/độ dày của polyline tạm (khi chọn polyline có sẵn) để nét vẽ ra sạch.</summary>
        static void Normalize(Polyline pl)
        {
            try { pl.ConstantWidth = 0; } catch (System.Exception) { }
            try { pl.Thickness = 0; } catch (System.Exception) { }
        }

        /// <summary>Đoạn cong có bán kính ≤ nửa bề rộng thì nét trong không tồn tại -> báo lỗi trước khi vẽ.</summary>
        static void CheckRadius(Polyline path, double half, string halfName)
        {
            if (path.Length < 1e-9) throw new UserException("Đường tâm có chiều dài bằng 0.");
            int n = path.NumberOfVertices;
            int segs = path.Closed ? n : n - 1;
            for (int i = 0; i < segs; i++)
            {
                double bulge = Math.Abs(path.GetBulgeAt(i));
                if (bulge < 1e-9) continue;
                double chord = path.GetPoint3dAt(i).DistanceTo(path.GetPoint3dAt((i + 1) % n));
                double r = chord * (1 + bulge * bulge) / (4 * bulge);
                if (r <= half * (1 + 1e-9))
                    throw new UserException("Đoạn cong của đường tâm có bán kính R = " + F1(r / Settings.Mm(1)) + " mm, không lớn hơn "
                        + halfName + " = " + F1(half / Settings.Mm(1)) + " mm: không vẽ được 2 nét. Tăng bán kính cong hoặc giảm kích thước.");
            }
        }

        /// <summary>Kiểm 2 nét offset: đúng 2 đường, đầu/cuối đúng vị trí ±half vuông góc với đường tâm.</summary>
        static void CheckOffsets(Polyline path, List<Entity> sides, double half)
        {
            const string msg = "Không vẽ được 2 nét theo đường này (có đoạn quá ngắn so với kích thước ống, hoặc đường tự cắt).";
            if (sides.Count != 2) throw new UserException(msg);
            if (path.Closed) return;
            double tol = Math.Max(1e-6, half * 1e-5);
            var s = path.GetPointAtParameter(path.StartParam);
            var e = path.GetPointAtParameter(path.EndParam);
            var ns = LeftNormal(path, path.StartParam) * half;
            var ne = LeftNormal(path, path.EndParam) * half;
            int plus = 0, minus = 0;
            foreach (var ent in sides)
            {
                var c = ent as Curve;
                if (c == null) throw new UserException(msg);
                if (SameEnds(c, s + ns, e + ne, tol)) plus++;
                else if (SameEnds(c, s - ns, e - ne, tol)) minus++;
            }
            if (plus != 1 || minus != 1) throw new UserException(msg);
        }

        static bool SameEnds(Curve c, Point3d a, Point3d b, double tol) =>
            (c.StartPoint.DistanceTo(a) <= tol && c.EndPoint.DistanceTo(b) <= tol) ||
            (c.StartPoint.DistanceTo(b) <= tol && c.EndPoint.DistanceTo(a) <= tol);

        /// <summary>Hướng tiếp tuyến (đơn vị, trên mặt XY) của polyline tại tham số param.</summary>
        static Vector3d Dir(Polyline pl, double param)
        {
            var t = pl.GetFirstDerivative(param);
            var v = new Vector3d(t.X, t.Y, 0);
            if (v.Length < 1e-12) throw new UserException("Đường có đoạn dài bằng 0.");
            return v.GetNormal();
        }

        static Vector3d LeftNormal(Polyline pl, double param)
        {
            var d = Dir(pl, param);
            return new Vector3d(-d.Y, d.X, 0);
        }

        /// <summary>Nét bịt đầu ống: đoạn vuông góc đường tâm, dài 2*half, tâm tại điểm đầu/cuối.</summary>
        static void AddCap(Transaction tr, Database db, BlockTableRecord space, Polyline path, double param, double half, string layer)
        {
            var p = path.GetPointAtParameter(param);
            var n = LeftNormal(path, param) * half;
            Draw.AddLine(tr, db, space, p + n, p - n, layer);
        }

        /// <summary>Thêm bản sao của polyline tạm vào bản vẽ.</summary>
        static Polyline AddCopy(Transaction tr, Database db, BlockTableRecord space, Polyline path, string layer)
        {
            var c = (Polyline)path.Clone();
            c.SetDatabaseDefaults(db);
            c.Layer = layer;
            Draw.Add(tr, space, c);
            return c;
        }

        /// <summary>
        /// Vị trí đặt nhãn/mũi tên: giữa đoạn THẲNG dài nhất (như Draw.LabelOnPath); nếu đường chỉ toàn cung thì giữa cung dài nhất.
        /// dir = hướng vẽ (tiếp tuyến) tại điểm đó.
        /// </summary>
        static bool BestSpot(Polyline path, out Point3d at, out Vector3d dir, out bool straight)
        {
            at = Point3d.Origin; dir = Vector3d.XAxis; straight = false;
            int n = path.NumberOfVertices;
            int segs = path.Closed ? n : n - 1;
            int best = -1;
            double bestLen = -1;
            for (int i = 0; i < segs; i++)
            {
                bool st = Math.Abs(path.GetBulgeAt(i)) < 1e-9;
                double len = path.GetPoint3dAt(i).DistanceTo(path.GetPoint3dAt((i + 1) % n));
                if ((st && !straight) || (st == straight && len > bestLen)) { best = i; bestLen = len; straight = st; }
            }
            if (best < 0 || bestLen < 1e-9) return false;
            at = path.GetPointAtParameter(best + 0.5);
            dir = Dir(path, best + 0.5);
            return true;
        }

        /// <summary>Nhãn dọc đường: có đoạn thẳng -> Draw.LabelOnPath; toàn cung -> ghi tiếp tuyến tại giữa cung dài nhất.</summary>
        static DBText LabelPath(Transaction tr, Database db, BlockTableRecord space, Polyline path, string text, double offset, string layer)
        {
            Point3d at; Vector3d dir; bool straight;
            if (!BestSpot(path, out at, out dir, out straight)) return null;
            if (straight) return Draw.LabelOnPath(tr, db, space, path, text, offset, layer);
            return Draw.LabelAtSegment(tr, db, space, at - dir, at + dir, at, text, offset, layer);
        }

        /// <summary>Mũi tên tam giác đặc (Solid) theo kích thước giấy 2 x 1.2 mm, tâm tại 'at', mũi theo 'dir'.</summary>
        static void AddArrow(Transaction tr, Database db, BlockTableRecord space, Point3d at, Vector3d dir, string layer)
        {
            double len = Settings.Paper(2.0), hw = Settings.Paper(0.6);
            var perp = new Vector3d(-dir.Y, dir.X, 0);
            var tip = at + dir * (len / 2);
            var b0 = at - dir * (len / 2);
            var s = new Solid(tip, b0 + perp * hw, b0 - perp * hw);
            s.SetDatabaseDefaults(db);
            s.Layer = layer;
            Draw.Add(tr, space, s);
        }

        // =====================================================================================  HÀM RIÊNG - GHI KÍCH THƯỚC ỐNG

        /// <summary>Như Draw.LabelAtSegment nhưng đặt chữ phía DƯỚI đoạn a-b (căn đỉnh chữ, cách đoạn 'offset').</summary>
        static DBText LabelBelow(Transaction tr, Database db, BlockTableRecord space, Point3d a, Point3d b, Point3d at, string text, double offset, string layer)
        {
            double ang = Geo.ReadableAngle(Geo.AngleXY(a, b));
            var up = new Vector3d(-Math.Sin(ang), Math.Cos(ang), 0);
            return Draw.AddText(tr, db, space, text, at - up * offset, Settings.TextHeight, ang, layer,
                TextHorizontalMode.TextCenter, TextVerticalMode.TextTop);
        }

        /// <summary>
        /// Bấm vào 1 nét ống (không phải đường tâm): tìm nét song song CÙNG LAYER gần nhất về 2 phía của chữ (trong 2 m thật,
        /// hoặc 1.1 lần cỡ ghi nếu lớn hơn). Trả true (= lòng ống ở phía "trên" của chữ, phải đặt chữ xuống dưới) khi chỉ nét phía trên
        /// cách đúng 1 cạnh của cỡ ghi (xét W trước, H sau); không khớp cỡ thì khi chỉ phía trên có nét song song. Không rõ -> false (như cũ).
        /// </summary>
        static bool DuctOnUpSide(Ask.SegmentPick s, double sa, double sb, Dictionary<string, ObjectId[]> cache)
        {
            try
            {
                string layer = s.Layer ?? "";
                ObjectId[] ids;
                if (!cache.TryGetValue(layer, out ids)) { ids = CurvesOnLayer(layer); cache[layer] = ids; }
                if (ids.Length == 0) return false;

                double ang = Geo.ReadableAngle(Geo.AngleXY(s.A, s.B));
                var dir = new Vector3d(Math.Cos(ang), Math.Sin(ang), 0);
                var up = new Vector3d(-Math.Sin(ang), Math.Cos(ang), 0);
                double reach = Math.Max(Settings.Mm(2000), Settings.Mm(Math.Max(sa, sb)) * 1.1);
                double tol = Settings.Mm(1);
                var at = s.At;
                double dUp = double.MaxValue, dDn = double.MaxValue;
                var plane = new Plane(Point3d.Origin, Vector3d.ZAxis);
                using (var ray = new Line(at - up * reach, at + up * reach))
                using (var tr = Cad.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    var spaceId = Cad.Db.CurrentSpaceId;
                    foreach (var id in ids)
                    {
                        var c = tr.GetObject(id, OpenMode.ForRead) as Curve;
                        if (c == null || c.OwnerId != spaceId) continue;
                        var pts = new Point3dCollection();
                        try { c.IntersectWith(ray, Intersect.OnBothOperands, plane, pts, IntPtr.Zero, IntPtr.Zero); }
                        catch (System.Exception) { continue; }
                        foreach (Point3d p in pts)
                        {
                            double d = (p.X - at.X) * up.X + (p.Y - at.Y) * up.Y;
                            if (Math.Abs(d) < tol || !ParallelAt(c, p, dir)) continue;
                            if (d > 0) dUp = Math.Min(dUp, d); else dDn = Math.Min(dDn, -d);
                        }
                    }
                    tr.Commit();
                }
                bool hasUp = dUp < double.MaxValue, hasDn = dDn < double.MaxValue;
                // xét cạnh thứ nhất (W, bề rộng trên mặt bằng) trước, rồi cạnh thứ hai; chỉ 1 phía khớp mới quyết định
                foreach (double v in new[] { sa, sb })
                {
                    if (v <= 0) continue;
                    bool fu = hasUp && FitsSize(dUp, v), fd = hasDn && FitsSize(dDn, v);
                    if (fu != fd) return fu;
                }
                return hasUp && !hasDn;
            }
            catch (System.Exception ex) when (!(ex is CancelException))
            {
                return false; // không xác định được -> để chữ phía trên nét như mặc định
            }
        }

        /// <summary>Mọi Line/Polyline/Arc trên 1 layer (lọc sẵn bằng SelectAll, không phụ thuộc vùng nhìn).</summary>
        static ObjectId[] CurvesOnLayer(string layer)
        {
            if (string.IsNullOrEmpty(layer)) return new ObjectId[0];
            var f = new SelectionFilter(new[]
            {
                new TypedValue((int)DxfCode.Start, "LINE,LWPOLYLINE,ARC"),
                new TypedValue((int)DxfCode.LayerName, EscapeWild(layer)),
            });
            var r = Cad.Ed.SelectAll(f);
            return r.Status == PromptStatus.OK && r.Value != null ? r.Value.GetObjectIds() : new ObjectId[0];
        }

        /// <summary>Thoát ký tự đại diện (wildcard) trong tên layer để lọc đúng tên.</summary>
        static string EscapeWild(string s)
        {
            var sb = new System.Text.StringBuilder(s.Length + 4);
            foreach (char ch in s)
            {
                if ("#@.*?~[]-,`".IndexOf(ch) >= 0) sb.Append('`');
                sb.Append(ch);
            }
            return sb.ToString();
        }

        /// <summary>Tiếp tuyến của đường c tại điểm p (mặt XY) song song với dir (lệch ≤ ~11°).</summary>
        static bool ParallelAt(Curve c, Point3d p, Vector3d dir)
        {
            try
            {
                var q = c.GetClosestPointTo(p, Vector3d.ZAxis, false);
                var t = c.GetFirstDerivative(c.GetParameterAtPoint(q));
                var t2 = new Vector3d(t.X, t.Y, 0);
                if (t2.Length < 1e-12) return false;
                t2 = t2.GetNormal();
                return Math.Abs(t2.X * dir.Y - t2.Y * dir.X) <= 0.2;
            }
            catch (System.Exception) { return false; }
        }

        /// <summary>Khoảng cách (đơn vị bản vẽ) khớp cạnh ống sizeMm (mm) - sai số ±2 mm hoặc 2%.</summary>
        static bool FitsSize(double dist, double sizeMm)
        {
            double w = Settings.Mm(sizeMm);
            return Math.Abs(dist - w) <= Math.Max(Settings.Mm(2), 0.02 * w);
        }

        static readonly Regex RxRect = new Regex(@"(\d+(?:[.,]\d+)?)\s*[x×*]\s*(\d+(?:[.,]\d+)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex RxRound = new Regex(@"(?:%%c|phi|[dø∅⌀φ])\s*(\d+(?:[.,]\d+)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Cỡ ống (mm) đọc từ nội dung nhãn: đúng dạng TryParseSize ("500x300", "Ø250", "600"), hoặc tìm "WxH" / "D250", "Ø250"
        /// nằm trong chữ dài hơn (VD "OG cấp 500x300"). Ống tròn: a = b = D.
        /// </summary>
        static bool LabelSize(string text, out double a, out double b)
        {
            bool round;
            if (TryParseSize(text, true, out round, out a, out b)) return true;
            a = b = 0;
            if (string.IsNullOrEmpty(text)) return false;
            var m = RxRect.Match(text);
            if (m.Success && Num(m.Groups[1].Value.Replace(',', '.'), out a) && Num(m.Groups[2].Value.Replace(',', '.'), out b)) return true;
            m = RxRound.Match(text);
            if (m.Success && Num(m.Groups[1].Value.Replace(',', '.'), out a)) { b = a; return true; }
            a = b = 0;
            return false;
        }

        // =====================================================================================  HÀM RIÊNG - MIỆNG GIÓ

        static void AskRectSize(string loai, out double a, out double b)
        {
            string key = "nho.dhkk.mg.kt." + loai.ToLowerInvariant();
            string def = Settings.Get(key, loai == "Cap" ? "600x600" : loai == "Hoi" ? "600x300" : "300x300");
            while (true)
            {
                string s = Ask.Text("Kích thước miệng gió A x B (mm), VD 600x300", def);
                bool round;
                if (TryParseSize(s, true, out round, out a, out b) && !round)
                {
                    Settings.Set(key, F(a) + "x" + F(b));
                    return;
                }
                Cad.Msg("Kích thước không hợp lệ - nhập dạng 600x300 (hoặc 600 cho miệng vuông).");
            }
        }

        static string MgCode(string code) =>
            code == "CAP" ? "MGC" : code == "HOI" ? "MGH" : code == "THAI" ? "MGT" : code == "TRON" ? "MGKT" : code;

        static string LoaiName(string code) =>
            code == "CAP" ? "Miệng gió cấp" : code == "HOI" ? "Miệng gió hồi" : code == "THAI" ? "Miệng gió thải"
            : code == "TRON" ? "Miệng gió khuếch tán tròn" : code;

        static int TypeOrder(string code) =>
            code == "CAP" ? 0 : code == "HOI" ? 1 : code == "THAI" ? 2 : code == "TRON" ? 3 : 9;

        /// <summary>
        /// Block miệng gió vẽ theo kích thước THẬT tính bằng mm (chèn với hệ số Settings.Mm(1) = 1 khi bản vẽ đơn vị mm).
        /// Ký hiệu: Cấp = khung + 2 đường chéo; Hồi = khung + 1 đường chéo; Thải = khung + 1 chéo + khung trong; Tròn = 2 vòng đồng tâm.
        /// </summary>
        static ObjectId EnsureMgBlock(Transaction tr, Database db, string name, string code, double a, double b)
        {
            return Blocks.Ensure(tr, db, name, (btr, t) =>
            {
                double ha = a / 2, hb = b / 2;
                if (code == "TRON")
                {
                    PutInBlock(t, db, btr, new Circle(Point3d.Origin, Vector3d.ZAxis, ha));
                    PutInBlock(t, db, btr, new Circle(Point3d.Origin, Vector3d.ZAxis, ha * 0.5));
                }
                else
                {
                    PutInBlock(t, db, btr, Rect(ha, hb));
                    PutInBlock(t, db, btr, new Line(new Point3d(-ha, -hb, 0), new Point3d(ha, hb, 0)));
                    if (code == "CAP") PutInBlock(t, db, btr, new Line(new Point3d(-ha, hb, 0), new Point3d(ha, -hb, 0)));
                    if (code == "THAI")
                    {
                        double k = 0.2 * Math.Min(a, b);
                        PutInBlock(t, db, btr, Rect(ha - k, hb - k));
                    }
                }
                double th = Settings.TextHeight / Settings.Mm(1); // chữ theo đơn vị block (mm)
                PutAttDef(t, db, btr, "LOAI", "Loại miệng gió", code, Point3d.Origin, th, true, TextVerticalMode.TextVerticalMid);
                PutAttDef(t, db, btr, "KT", "Kích thước", "", Point3d.Origin, th, true, TextVerticalMode.TextVerticalMid);
                PutAttDef(t, db, btr, "LL", "Lưu lượng (m3/h)", "0", Point3d.Origin, th, true, TextVerticalMode.TextVerticalMid);
                PutAttDef(t, db, btr, "GHICHU", "Ghi chú", "", new Point3d(0, -hb - th * 0.4, 0), th, false, TextVerticalMode.TextTop);
            });
        }

        /// <summary>
        /// Thêm hình vào định nghĩa block: layer 0, màu/nét/độ dày ByBlock.
        /// (Thay cho Blocks.Put của Core: hàm đó gán LinetypeId = ObjectId.Null nên luôn ném eNullObjectId.)
        /// </summary>
        static void PutInBlock(Transaction tr, Database db, BlockTableRecord btr, Entity e)
        {
            e.SetDatabaseDefaults(db);
            e.Layer = "0";
            e.Color = Color.FromColorIndex(ColorMethod.ByBlock, 0);
            try { e.Linetype = "BYBLOCK"; } catch (System.Exception) { }
            e.LineWeight = LineWeight.ByBlock;
            btr.AppendEntity(e);
            tr.AddNewlyCreatedDBObject(e, true);
        }

        /// <summary>Thuộc tính trong định nghĩa block, căn giữa theo chiều ngang (thay Blocks.PutAttribute - cùng lỗi Blocks.Put).</summary>
        static void PutAttDef(Transaction tr, Database db, BlockTableRecord btr, string tag, string prompt, string defValue, Point3d pos, double height,
            bool invisible, TextVerticalMode vm)
        {
            var ad = new AttributeDefinition();
            ad.SetDatabaseDefaults(db);
            ad.Tag = tag;
            ad.Prompt = prompt;
            ad.TextString = defValue ?? "";
            ad.TextStyleId = Draw.EnsureTextStyle(tr, db);
            ad.Height = height;
            ad.Position = pos;
            ad.Invisible = invisible;
            ad.HorizontalMode = TextHorizontalMode.TextCenter;
            ad.VerticalMode = vm;
            ad.AlignmentPoint = pos;
            PutInBlock(tr, db, btr, ad);
            try { ad.AdjustAlignment(db); } catch (System.Exception) { }
        }

        static Polyline Rect(double ha, double hb)
        {
            var pl = new Polyline(4);
            pl.AddVertexAt(0, new Point2d(-ha, -hb), 0, 0, 0);
            pl.AddVertexAt(1, new Point2d(ha, -hb), 0, 0, 0);
            pl.AddVertexAt(2, new Point2d(ha, hb), 0, 0, 0);
            pl.AddVertexAt(3, new Point2d(-ha, hb), 0, 0, 0);
            pl.Closed = true;
            return pl;
        }

        /// <summary>
        /// Ghi chú (GHICHU) nằm ngang theo UCS (góc đọc được textRot), căn giữa-đỉnh tại notePos = ngay dưới miệng gió theo chiều đọc chữ,
        /// layer ghi chú; thuộc tính ẩn theo layer miệng gió.
        /// </summary>
        static void FixMgAttributes(Transaction tr, Database db, BlockReference br, string mgLayer, string noteLayer, Point3d notePos, double textRot)
        {
            foreach (ObjectId aid in br.AttributeCollection)
            {
                var ar = tr.GetObject(aid, OpenMode.ForWrite) as AttributeReference;
                if (ar == null) continue;
                if (!string.Equals(ar.Tag, "GHICHU", StringComparison.OrdinalIgnoreCase))
                {
                    ar.Layer = mgLayer;
                    continue;
                }
                ar.Layer = noteLayer;
                ar.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                ar.Height = Settings.TextHeight;
                ar.Rotation = textRot;
                ar.HorizontalMode = TextHorizontalMode.TextCenter;
                ar.VerticalMode = TextVerticalMode.TextTop;
                ar.AlignmentPoint = notePos;
                try { ar.AdjustAlignment(db); } catch (System.Exception) { }
            }
        }

        /// <summary>Đọc loại / kích thước / lưu lượng của 1 miệng gió: ưu tiên thuộc tính, thiếu thì suy từ tên block.</summary>
        static void ReadMg(string blockName, Dictionary<string, string> at, out string code, out string kt, out double ll)
        {
            string rest = blockName.Substring(MgPrefix.Length);       // VD CAP_600x600 / TRON_D250
            int us = rest.IndexOf('_');
            string nameCode = (us > 0 ? rest.Substring(0, us) : rest).ToUpperInvariant();
            string nameKt = us > 0 ? rest.Substring(us + 1) : "";
            if (nameKt.StartsWith("D", StringComparison.OrdinalIgnoreCase)) nameKt = Phi + nameKt.Substring(1);

            string v;
            code = at.TryGetValue("LOAI", out v) && !string.IsNullOrWhiteSpace(v) ? v.Trim().ToUpperInvariant() : nameCode;
            kt = at.TryGetValue("KT", out v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : nameKt;
            ll = 0;
            if (at.TryGetValue("LL", out v) && !string.IsNullOrWhiteSpace(v))
            {
                double d;
                if (double.TryParse(v.Trim().Replace(',', '.'), NumberStyles.Float, Inv, out d) && d > 0) ll = d;
            }
        }

        static double SizeArea(string kt)
        {
            bool round; double a, b;
            if (!TryParseSize(kt, true, out round, out a, out b)) return 0;
            return round ? Math.PI * a * a / 4 : a * b;
        }

        sealed class MgGroup
        {
            public string Code, Kt;
            public double Ll, Area;
            public int Count;
        }

        sealed class DtGroup
        {
            public string Kt;
            public bool Round;
            public double A, B, Len;
            /// <summary>Chu vi (m): chữ nhật 2(W+H), tròn πD.</summary>
            public double Perimeter => Round ? Math.PI * A / 1000 : 2 * (A + B) / 1000;
        }

        // =====================================================================================  HÀM RIÊNG - TÍNH ỐNG GIÓ

        sealed class PhuongAn
        {
            public double W, H, De, V, Dp;
            public double Ratio => Math.Max(W, H) / Math.Min(W, H);
            public string Text => F(W) + "x" + F(H);
        }

        /// <summary>Lưu lượng (m³/h); từ khoá LitGiay để nhập theo L/s.</summary>
        static double AskFlow()
        {
            const string key = "nho.dhkk.chonog.q";
            double def = Settings.GetDouble(key, 1000);
            var o = new PromptDoubleOptions("\nLưu lượng gió Q (" + M3h + ")")
            {
                DefaultValue = def,
                UseDefaultValue = true,
                AllowNone = true,
                AllowZero = false,
                AllowNegative = false,
                AppendKeywordsToMessage = true,
            };
            o.Keywords.Add("LitGiay");
            var r = Cad.Ed.GetDouble(o);
            double q;
            if (r.Status == PromptStatus.Keyword) q = Ask.Double("Lưu lượng gió Q (L/s)", Math.Round(def / 3.6, 1)) * 3.6;
            else if (r.Status == PromptStatus.None) q = def;
            else if (r.Status == PromptStatus.OK) q = r.Value;
            else throw new CancelException();
            Settings.Set(key, q);
            return q;
        }

        /// <summary>
        /// Phương án WxH (bội 50 mm, W ≥ 100): H cố định -> W nhỏ nhất + 2 cỡ lớn hơn; tự chọn -> H = 200, 250... (W ≥ H, W/H ≤ 4, tối đa 6),
        /// thiếu (lưu lượng nhỏ) thì thêm H = 150, 100 (ống vuông nếu W nhỏ nhất &lt; H), rồi ống vuông H = 200, 250... cho đủ 3 phương án.
        /// Kết quả xếp theo H tăng dần.
        /// </summary>
        static List<PhuongAn> BuildOptions(Func<double, double, bool> ok, double hFix)
        {
            var res = new List<PhuongAn>();
            if (hFix > 0)
            {
                double w = MinW(hFix, ok);
                if (w < 0) throw new UserException("Với H = " + F(hFix) + " mm cần W > 10000 mm - tăng H hoặc chia thành nhiều ống.");
                for (int k = 0; k < 3; k++) res.Add(new PhuongAn { W = w + 50 * k, H = hFix });
                return res;
            }
            for (double h = 200; h <= 2000 + 1e-9 && res.Count < 6; h += 50)
            {
                double w = MinW(h, ok);
                if (w < 0) continue;
                if (w < h) break;
                if (w / h > 4 + 1e-9) continue;
                res.Add(new PhuongAn { W = w, H = h });
            }
            if (res.Count < 3)
            {
                foreach (double h in new[] { 150.0, 100.0 })
                {
                    double w = MinW(h, ok);
                    if (w < 0) continue;
                    if (w < h) w = h; // ống vuông h x h đã dư tiết diện
                    if (w / h <= 4 + 1e-9) res.Insert(0, new PhuongAn { W = w, H = h });
                    if (res.Count >= 3) break;
                }
            }
            // lưu lượng nhỏ: từ H = 200 chỉ còn ống vuông (đều đủ tiết diện) -> thêm cho đủ 3 phương án
            for (double h = 200; res.Count < 3 && h <= 2000 + 1e-9; h += 50)
            {
                double hh = h;
                if (ok(hh, hh) && !res.Exists(x => x.W == hh && x.H == hh)) res.Add(new PhuongAn { W = hh, H = hh });
            }
            res.Sort((x, y) => x.H != y.H ? x.H.CompareTo(y.H) : x.W.CompareTo(y.W));
            return res;
        }

        static double MinW(double h, Func<double, double, bool> ok)
        {
            for (double w = 100; w <= 10000 + 1e-9; w += 50)
                if (ok(w, h)) return w;
            return -1;
        }

        /// <summary>Đường kính tương đương (Huebscher), mm: De = 1.30·(ab)^0.625/(a+b)^0.25.</summary>
        static double Huebscher(double a, double b) => 1.30 * Math.Pow(a * b, 0.625) / Math.Pow(a + b, 0.25);

        /// <summary>Hệ số ma sát Darcy theo Colebrook (lặp, khởi đầu Swamee-Jain); chảy tầng f = 64/Re.</summary>
        static double FrictionFactor(double re, double relRough)
        {
            if (re < 2300) return 64.0 / Math.Max(re, 1e-9);
            double x = -2 * Math.Log10(relRough / 3.7 + 5.74 / Math.Pow(re, 0.9)); // x = 1/sqrt(f)
            for (int i = 0; i < 100; i++)
            {
                double nx = -2 * Math.Log10(relRough / 3.7 + 2.51 * x / re);
                if (Math.Abs(nx - x) < 1e-12) { x = nx; break; }
                x = nx;
            }
            return 1 / (x * x);
        }

        /// <summary>Tổn thất ma sát (Pa/m) ống tròn đường kính dM (m) với lưu lượng qs (m³/s) - Darcy-Weisbach.</summary>
        static double FrictionPerM(double qs, double dM)
        {
            double v = qs / (Math.PI * dM * dM / 4);
            double re = v * dM / Nu;
            double f = FrictionFactor(re, Roughness / dM);
            return f / dM * Rho * v * v / 2;
        }

        /// <summary>Đường kính ống tròn (m) cho tổn thất ma sát bằng target (Pa/m) - chia đôi (ma sát giảm khi D tăng).</summary>
        static double SolveRoundD(double qs, double target)
        {
            double lo = 0.02, hi = 10;
            if (FrictionPerM(qs, lo) < target) throw new UserException("ΔP/L quá lớn so với lưu lượng (ống < 20 mm) - kiểm tra lại số liệu.");
            if (FrictionPerM(qs, hi) > target) throw new UserException("ΔP/L quá nhỏ so với lưu lượng (ống > 10 m) - kiểm tra lại số liệu.");
            for (int i = 0; i < 200; i++)
            {
                double mid = Math.Sqrt(lo * hi);
                if (FrictionPerM(qs, mid) > target) lo = mid; else hi = mid;
                if (hi / lo < 1 + 1e-12) break;
            }
            return Math.Sqrt(lo * hi);
        }

        // =====================================================================================  HÀM RIÊNG - CHUNG

        static string F(double v) => v.ToString("0.###", Inv);
        static string F1(double v) => v.ToString("0.#", Inv);
        static string F2(double v) => v.ToString("0.##", Inv);

        static bool AskYesNo(string msg, bool def, string remember)
        {
            bool v = Ask.YesNo(msg, Settings.GetBool("nho." + remember, def));
            Settings.Set("nho." + remember, v);
            return v;
        }

        static string AskKeyword(string msg, string def, string remember, params string[] keywords)
        {
            // giá trị nhớ so không phân biệt hoa thường (VD đã nhớ "Thai" từ bản cũ -> từ khoá "THai")
            string saved = Settings.Get("nho." + remember, def), d = def;
            foreach (var k in keywords)
                if (string.Equals(k, saved, StringComparison.OrdinalIgnoreCase)) { d = k; break; }
            string v = Ask.Keyword(msg, d, keywords);
            Settings.Set("nho." + remember, v);
            return v;
        }

        /// <summary>Góc trục X của UCS hiện hành so với WCS (radian, trên mặt XY).</summary>
        static double UcsAngle()
        {
            var x = Cad.Ed.CurrentUserCoordinateSystem.CoordinateSystem3d.Xaxis;
            return Math.Atan2(x.Y, x.X);
        }

        /// <summary>
        /// Đọc cỡ ống/miệng gió (mm): "500x300" / "500X300" / "500*300" / "500×300" -> chữ nhật (a = W, b = H);
        /// "D250" / "Ø250" / "%%c250" / "phi250" -> tròn (a = b = D); số trơn "600" -> vuông nếu plainIsSquare.
        /// </summary>
        static bool TryParseSize(string s, bool plainIsSquare, out bool round, out double a, out double b)
        {
            round = false; a = b = 0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            string t = s.Trim().Replace(" ", "").Replace(',', '.').ToLowerInvariant();
            foreach (var pre in new[] { "%%c", "phi", "d", "ø", "∅", "⌀", "φ" }) // d, ø, ∅, ⌀, φ
            {
                if (!t.StartsWith(pre, StringComparison.Ordinal)) continue;
                double d;
                if (!Num(t.Substring(pre.Length), out d)) return false;
                round = true; a = b = d;
                return true;
            }
            t = t.Replace('×', 'x').Replace('*', 'x');
            int k = t.IndexOf('x');
            if (k < 0)
            {
                double v;
                if (!plainIsSquare || !Num(t, out v)) return false;
                a = b = v;
                return true;
            }
            double w, h;
            if (!Num(t.Substring(0, k), out w) || !Num(t.Substring(k + 1), out h)) return false;
            a = w; b = h;
            return true;
        }

        static bool Num(string s, out double v) =>
            double.TryParse(s, NumberStyles.Float, Inv, out v) && !double.IsNaN(v) && v > 0 && v <= 20000;
    }
}
