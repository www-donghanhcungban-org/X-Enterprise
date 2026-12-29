using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using Autodesk.AutoCAD.Runtime;
using XEnterprise.Mep.AutoCAD.Core;

namespace XEnterprise.Mep.AutoCAD.Modules
{
    /// <summary>Lệnh hệ thống của X-MEP (cài đặt, layer chuẩn, hướng dẫn, menu). Nằm trong phần xổ xuống của panel X-MEP.</summary>
    public static class ChungCore
    {
        [CommandMethod("XE_CAIDAT", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 900, "HeThong", "Cài đặt (tỷ lệ, cỡ chữ, đơn vị)...",
            Help = "Đặt tỷ lệ bản vẽ (1/100...), chiều cao chữ trên giấy (mm) và đơn vị bản vẽ (mm/cm/m). Ký hiệu và chữ của mọi lệnh X-MEP tự nhân theo tỷ lệ này.")]
        public static void CaiDat() => Cad.Run("XE_CAIDAT", () =>
        {
            while (true)
            {
                Cad.Msg("X-MEP - tỷ lệ 1/" + Report.Fmt(Settings.Scale) + ", chữ " + Report.Fmt(Settings.TextPaperHeight) + " mm giấy (= "
                        + Report.Fmt(Settings.TextHeight) + " đơn vị bản vẽ), đơn vị bản vẽ: " + Settings.Unit);
                var k = Ask.Keyword("Đổi mục nào", "Xong", "TyLe", "CaoChu", "DonVi", "Xong");
                if (k == "Xong") break;
                if (k == "TyLe") Settings.Scale = Ask.Double("Tỷ lệ bản vẽ 1/", Settings.Scale);
                else if (k == "CaoChu") Settings.TextPaperHeight = Ask.Double("Chiều cao chữ trên giấy (mm)", Settings.TextPaperHeight);
                else if (k == "DonVi")
                {
                    var cur = Settings.Unit == "m" ? "Met" : Settings.Unit == "cm" ? "Centimet" : "Milimet";
                    var u = Ask.Keyword("Đơn vị bản vẽ", cur, "Milimet", "Centimet", "Met");
                    Settings.Unit = u == "Met" ? "m" : u == "Centimet" ? "cm" : "mm";
                }
            }
        });

        [CommandMethod("XE_TAOLAYER", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 910, "HeThong", "Tạo bộ layer chuẩn XE",
            Help = "Tạo sẵn toàn bộ layer chuẩn của X-MEP cho 4 hệ (XE-DHKK-*, XE-CTN-*, XE-PCCC-*, XE-DIEN-*). Layer đã có thì giữ nguyên.")]
        public static void TaoLayer() => Cad.Run("XE_TAOLAYER", () =>
        {
            var all = LayerDef.All();
            int created = 0;
            Cad.Tx((tr, db, space) =>
            {
                var lt = (Autodesk.AutoCAD.DatabaseServices.LayerTable)tr.GetObject(db.LayerTableId, Autodesk.AutoCAD.DatabaseServices.OpenMode.ForRead);
                foreach (var d in all)
                {
                    if (!lt.Has(d.Name)) created++;
                    d.Ensure(tr, db);
                }
            });
            Cad.Msg("Đã tạo " + created + " layer mới (bộ chuẩn có " + all.Count + " layer).");
        });

        [CommandMethod("XE_HUONGDAN", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 920, "HeThong", "Hướng dẫn sử dụng",
            Help = "Mở trang hướng dẫn liệt kê mọi lệnh X-MEP theo từng menu.")]
        public static void HuongDan() => Cad.Run("XE_HUONGDAN", () =>
        {
            var path = Path.Combine(Env.DataDir, "HuongDan.html");
            File.WriteAllText(path, BuildHelpHtml(), new UTF8Encoding(false));
            Cad.Msg("Hướng dẫn: " + path);
            if (!Env.IsConsole)
            {
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
            }
        });

        [CommandMethod("XE_THONGTIN", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 930, "HeThong", "Thông tin X-MEP",
            Help = "Phiên bản, số lệnh, nơi lưu cài đặt và nhật ký lỗi.")]
        public static void ThongTin() => Cad.Run("XE_THONGTIN", () =>
        {
            var entries = MenuCatalog.Collect();
            Cad.Msg("X-MEP " + Env.Version + " - " + Env.Runtime);
            foreach (var t in Menus.Top)
                Cad.Msg("  " + t[1] + ": " + entries.Count(e => e.Menu == t[0]) + " lệnh");
            Cad.Msg("  DLL: " + typeof(ChungCore).Assembly.Location);
            Cad.Msg("  Cài đặt + nhật ký: " + Env.DataDir);
        });

        [CommandMethod("XE_NAPMENU", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 940, "HeThong", "Nạp lại giao diện X-MEP",
            Help = "Dựng lại tab ribbon X-MEP (và menu trên menubar nếu đang bật) - dùng khi tab/menu bị mất, sau khi đổi workspace.")]
        public static void NapMenu() => Cad.Run("XE_NAPMENU", () =>
        {
            if (Env.IsConsole) { Cad.Msg("Lệnh này chỉ dùng trong AutoCAD có giao diện."); return; }
            bool ok = UiApply(true);
            Cad.Msg(ok ? "Đã nạp lại giao diện X-MEP (" + UiModeName() + ")." : "Ribbon chưa sẵn sàng - thử lại sau vài giây.");
        });

        [CommandMethod("XE_GIAODIEN", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 950, "HeThong", "Chọn giao diện: Ribbon / Menubar",
            Help = "Ribbon = 2 tab X-MEP và X-MEP · Hệ thống trên ribbon (mặc định); Menu = 5 menu XE-... trên thanh menubar; CaHai = cả hai. Áp dụng ngay và nhớ cho lần sau.")]
        public static void GiaoDien() => Cad.Run("XE_GIAODIEN", () =>
        {
            if (Env.IsConsole) { Cad.Msg("Lệnh này chỉ dùng trong AutoCAD có giao diện."); return; }
            var k = Ask.Keyword("Giao diện X-MEP", UiModeName(), "Ribbon", "Menu", "CaHai");
            UiSetMode(k);
            bool ok = UiApply(false);
            Cad.Msg("Giao diện X-MEP: " + (k == "Ribbon" ? "tab ribbon" : k == "Menu" ? "menu trên thanh menubar" : "ribbon + menubar") + (ok ? "." : " (ribbon chưa sẵn sàng, sẽ tự thêm sau)."));
        });

        [CommandMethod("XE_TAB", CommandFlags.Modal)]
        [MepMenu(Menus.CHUNG, 935, "HeThong", "Mở tab X-MEP trên ribbon",
            Help = "Chuyển ribbon sang tab X-MEP (tạo lại tab X-MEP/X-MEP · Hệ thống nếu bị mất).")]
        public static void MoTab() => Cad.Run("XE_TAB", () =>
        {
            if (Env.IsConsole) { Cad.Msg("Lệnh này chỉ dùng trong AutoCAD có giao diện."); return; }
            var tabs = UiActivate();
            Log.Info("XE_TAB - các tab ribbon: " + tabs);
            Cad.Msg("Đã mở tab X-MEP. Các tab: " + tabs);
        });

        [MethodImpl(MethodImplOptions.NoInlining)]
        static string UiActivate() => Ui.RibbonBuilder.Activate();

        [CommandMethod("XE_GOMENU", CommandFlags.Modal)]
        public static void GoMenu() => Cad.Run("XE_GOMENU", () =>
        {
            if (Env.IsConsole) { Cad.Msg("Lệnh này chỉ dùng trong AutoCAD có giao diện."); return; }
            Cad.Msg(UiGoMenu() ? "Đã gỡ tab/menu X-MEP (lần mở AutoCAD sau sẽ tự nạp lại nếu còn cài X-MEP)." : "Giao diện X-MEP chưa được nạp.");
        });

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool UiApply(bool force) => Ui.UiMode.Apply(force);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static string UiModeName() => Ui.UiMode.Mode;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void UiSetMode(string m) => Ui.UiMode.Mode = m;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool UiGoMenu()
        {
            bool a = Ui.RibbonBuilder.Remove();
            bool b = Ui.MenuBuilder.Remove();
            return a || b;
        }

        static string BuildHelpHtml()
        {
            var entries = MenuCatalog.Collect();
            var sb = new StringBuilder();
            sb.Append("<!doctype html><html lang=\"vi\"><head><meta charset=\"utf-8\"><title>X-MEP - Hướng dẫn</title>");
            sb.Append("<style>body{font-family:Segoe UI,Arial,sans-serif;margin:24px;max-width:1100px;color:#222}h1{color:#0b5394}h2{margin-top:28px;color:#0b5394;border-bottom:2px solid #0b5394}"
                    + "table{border-collapse:collapse;width:100%}td,th{border:1px solid #ccc;padding:6px 8px;vertical-align:top}th{background:#e8f0fb;text-align:left}code{background:#f3f3f3;padding:1px 4px}</style></head><body>");
            sb.Append("<h1>X-MEP " + Env.Version + "</h1>");
            sb.Append("<p>Bộ công cụ MEP cho AutoCAD. Lệnh nằm trên 2 tab ribbon: <b>X-MEP</b> (Bốc khối lượng, STT tuyến, Truy tìm, Sửa nhanh, Chữ &amp; số, Xuất, Tiện ích) và <b>X-MEP · Hệ thống</b> (HVAC, CTN, PCCC, Điện); rê chuột vào nút để xem cách dùng. Muốn dùng menu trên thanh menubar: gõ <code>XE_GIAODIEN</code>. "
                    + "Có thể gõ tên lệnh trực tiếp. Bấm <code>Esc</code> để huỷ; <code>Ctrl+Z</code> để hoàn tác.</p>");
            sb.Append("<p><b>Quy ước:</b> bản vẽ vẽ tỷ lệ 1:1 (mặc định đơn vị mm). Ký hiệu và chữ vẽ theo mm trên giấy rồi nhân tỷ lệ đặt ở <code>XE_CAIDAT</code> "
                    + "(hiện tại 1/" + Report.Fmt(Settings.Scale) + ", chữ " + Report.Fmt(Settings.TextPaperHeight) + " mm, đơn vị " + Settings.Unit + "). "
                    + "Layer theo dạng <code>XE-&lt;HỆ&gt;-&lt;THÀNH PHẦN&gt;</code>, kiểu chữ <code>XE_TEXT</code> (Arial).</p>");
            foreach (var t in Menus.Top)
            {
                var items = entries.Where(e => e.Menu == t[0]).ToList();
                if (items.Count == 0) continue;
                sb.Append("<h2>" + WebUtility.HtmlEncode(t[1]) + "</h2><table><tr><th style=\"width:26%\">Mục menu</th><th style=\"width:16%\">Lệnh</th><th>Cách dùng</th></tr>");
                foreach (var e in items)
                    sb.Append("<tr><td>" + WebUtility.HtmlEncode(e.Label) + "</td><td><code>" + e.Command + "</code></td><td>" + WebUtility.HtmlEncode(e.Help) + "</td></tr>");
                sb.Append("</table>");
            }
            sb.Append("<h2>Cài đặt</h2><p>X-MEP đi cùng bộ cài X-Enterprise. Gõ <code>XE_GOMENU</code> để ẩn giao diện trong phiên này.</p>");
            sb.Append("<p>Cài đặt + nhật ký lỗi: <code>" + WebUtility.HtmlEncode(Env.DataDir) + "</code></p></body></html>");
            return sb.ToString();
        }
    }
}
