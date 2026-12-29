using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Windows;
using XEnterprise.Mep.AutoCAD.Core;
using AcCore = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace XEnterprise.Mep.AutoCAD.Ui
{
    /// <summary>
    /// Giao diện ribbon X-MEP - 2 tab, trình bày theo VIỆC (giống cách các tool MEP quen thuộc chia Draw/Edit/Measure/Export):
    ///   X-MEP : Bốc khối lượng | STT tuyến | Truy tìm | Sửa nhanh | Chữ &amp; số | Xuất | Tiện ích
    ///   X-MEP · Hệ thống  : HVAC | CTN | PCCC | Điện
    /// - Nút nhỏ luôn CÓ CHỮ (ResizeStyle = NoResize): thiếu chỗ thì AutoCAD gộp cả panel thành 1 nút có tên panel,
    ///   không bao giờ thu thành icon trơn khó hiểu.
    /// - Icon = hình biểu tượng của Windows (font Segoe Fluent Icons / Segoe MDL2 Assets), tô màu theo panel.
    /// - Rê chuột: tên đầy đủ + cách dùng (Help của [MepMenu]).
    /// Bố cục khai báo ở bảng Layout bên dưới; lệnh [MepMenu] chưa có trong bảng tự vào panel "Khác" của tab tương ứng.
    /// </summary>
    internal static class RibbonBuilder
    {
        public const string TabHomeId = "XMEP_TAB_HOME";
        public const string TabMepId = "XMEP_TAB_MEP";
        const string OldTabId = "XMEP_TAB"; // bản 1.0-1.2 (1 tab) - gỡ nếu còn

        // ------------------------------------------------------------------ bố cục

        sealed class PanelDef
        {
            public string Title;
            public Color Color;
            public string[] Commands;
            public string[] SlideOut = new string[0];
        }

        sealed class TabDef
        {
            public string Id, Title;
            public PanelDef[] Panels;
            /// <summary>Lệnh của các menu này mà chưa có trong bảng -> panel "Khác".</summary>
            public string[] MenuKeys;
        }

        static Color C(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

        static readonly TabDef[] Layout =
        {
            new TabDef
            {
                Id = TabHomeId, Title = "X-MEP", MenuKeys = new[] { Menus.CHUNG },
                Panels = new[]
                {
                    new PanelDef { Title = "Bốc khối lượng", Color = C(45, 140, 255),
                        Commands = new[] { "XE_KLNHAN", "XE_KLVUNG", "XE_DEMBLOCK", "XE_TONGDAI", "XE_TONGDT", "XE_TKDIM" } },
                    new PanelDef { Title = "STT tuyến", Color = C(160, 100, 220),
                        Commands = new[] { "XE_STT", "XE_CAPNHATSTT", "XE_STTKIEM", "XE_GHIDAI" } },
                    new PanelDef { Title = "Truy tìm", Color = C(23, 170, 190),
                        Commands = new[] { "XE_TIMCHU", "XE_TIMBLOCK", "XE_CHONLOC", "XE_DAUHO", "XE_TRUNG", "XE_ZOOMBANG", "XE_XOADAU" } },
                    new PanelDef { Title = "Sửa nhanh", Color = C(240, 140, 36),
                        Commands = new[] { "XE_CHEPCHU", "XE_DOIBLOCK", "XE_CHEPXOAY", "XE_DOIXOAY", "XE_DOIGIUA", "XE_NOIPLINE", "XE_CHUYENLAYER" } },
                    new PanelDef { Title = "Chữ & số", Color = C(46, 173, 91),
                        Commands = new[] { "XE_DANHSO", "XE_CONGSO", "XE_THAYCHU", "XE_XUATTEXT" } },
                    new PanelDef { Title = "Xuất", Color = C(224, 69, 58),
                        Commands = new[] { "XE_XUATKL", "XE_INTUDONG", "XE_DMBV" } },
                    new PanelDef { Title = "Tiện ích", Color = C(122, 138, 154),
                        Commands = new[] { "XE_THUVIEN", "XE_TAOLAYER", "XE_CAIDAT" },
                        SlideOut = new[] { "XE_HUONGDAN", "XE_THONGTIN", "XE_GIAODIEN", "XE_NAPMENU", "XE_TAB" } },
                },
            },
            new TabDef
            {
                Id = TabMepId, Title = "X-MEP · Hệ thống", MenuKeys = new[] { Menus.DHKK, Menus.CTN, Menus.PCCC, Menus.DIEN },
                Panels = new[]
                {
                    new PanelDef { Title = "HVAC", Color = C(23, 160, 200),
                        Commands = new[] { "XE_SHOPOG", "XE_OGCN", "XE_OGTRON", "XE_GHIOG", "XE_MIENGGIO", "XE_TKMG", "XE_ONGDONG", "XE_NUOCNGUNG", "XE_CHONOG", "XE_DTONG" } },
                    new PanelDef { Title = "CTN", Color = C(45, 120, 230),
                        Commands = new[] { "XE_ONGCTN", "XE_GHIONG", "XE_CAODO", "XE_ONGDUNG", "XE_KYHIEUCTN", "XE_CHONONG", "XE_TKONGCTN", "XE_TKTBCTN" } },
                    new PanelDef { Title = "PCCC", Color = C(224, 69, 58),
                        Commands = new[] { "XE_RAISPK", "XE_BANKINH", "XE_RAIBAOCHAY", "XE_THIETBIPCCC", "XE_ONGCC", "XE_GHIDNCC", "XE_TINHSPK", "XE_TKPCCC" } },
                    new PanelDef { Title = "Điện", Color = C(230, 160, 20),
                        Commands = new[] { "XE_RAIDEN", "XE_DIDAY", "XE_GHIMACH", "XE_MANGCAP", "XE_KYHIEUDIEN", "XE_TINHDONG", "XE_TKDIEN" } },
                },
            },
        };

        /// <summary>Chữ trên nút (ngắn, rõ nghĩa) + mã icon (ký tự Segoe Fluent Icons). Thiếu -> rút gọn nhãn menu + icon mặc định.</summary>
        static readonly Dictionary<string, Tuple<string, int>> Btn = new Dictionary<string, Tuple<string, int>>(StringComparer.OrdinalIgnoreCase)
        {
            // X-MEP - Bốc khối lượng
            { "XE_KLNHAN", T("Bóc theo nhãn cỡ", 0xE8EC) },        // nhãn
            { "XE_KLVUNG", T("KL theo phòng/khu", 0xE8B3) },      // vùng chọn
            { "XE_DEMBLOCK", T("Đếm block", 0xE8A9) },            // 4 ô
            { "XE_TONGDAI", T("Tổng chiều dài", 0xED5E) },        // thước
            { "XE_TONGDT", T("Tổng diện tích", 0xE7A8) },          // khung cắt
            { "XE_TKDIM", T("Thống kê dim", 0xE9F9) },            // biểu đồ
            // STT tuyến
            { "XE_STT", T("Đánh STT + dim", 0xE8FD) },            // danh sách
            { "XE_CAPNHATSTT", T("Cập nhật STT", 0xE895) },       // đồng bộ
            { "XE_STTKIEM", T("Kiểm STT", 0xE9D5) },              // checklist
            { "XE_GHIDAI", T("Ghi chiều dài", 0xE8AC) },          // ô chữ
            // Truy tìm
            { "XE_TIMCHU", T("Tìm chữ", 0xE721) },
            { "XE_TIMBLOCK", T("Tìm block", 0xE773) },
            { "XE_CHONLOC", T("Chọn lọc", 0xE71C) },
            { "XE_DAUHO", T("Đầu ống hở", 0xE7BA) },
            { "XE_TRUNG", T("Trùng / chồng", 0xE8C8) },
            { "XE_ZOOMBANG", T("Zoom từ bảng", 0xE8A3) },
            { "XE_XOADAU", T("Xoá dấu kiểm", 0xE75C) },
            // Sửa nhanh
            { "XE_CHEPCHU", T("Chép chữ", 0xE8D2) },
            { "XE_DOIBLOCK", T("Đổi block", 0xE8AB) },
            { "XE_CHEPXOAY", T("Chép + xoay", 0xE7AD) },
            { "XE_DOIXOAY", T("Dời + xoay", 0xE72C) },
            { "XE_DOIGIUA", T("Dời trung điểm", 0xE759) },
            { "XE_NOIPLINE", T("Line → Pline", 0xE71B) },
            { "XE_CHUYENLAYER", T("Đổi layer XE", 0xE81E) },
            // Chữ & số
            { "XE_DANHSO", T("Đánh số", 0xE707) },
            { "XE_CONGSO", T("Cộng số", 0xE8EF) },
            { "XE_THAYCHU", T("Thay chữ", 0xE70F) },
            { "XE_XUATTEXT", T("Chữ ra Excel", 0xEDE1) },
            // Xuất
            { "XE_XUATKL", T("Xuất KL Excel", 0xE80A) },
            { "XE_INTUDONG", T("In tự động", 0xE749) },
            { "XE_DMBV", T("Danh mục BV", 0xE8A1) },
            // Tiện ích
            { "XE_THUVIEN", T("Thư viện block", 0xE8F1) },
            { "XE_TAOLAYER", T("Tạo layer chuẩn", 0xE710) },
            { "XE_CAIDAT", T("Cài đặt", 0xE713) },
            { "XE_HUONGDAN", T("Hướng dẫn", 0xE897) },
            { "XE_THONGTIN", T("Thông tin", 0xE946) },
            { "XE_GIAODIEN", T("Ribbon / Menubar", 0xE9E9) },
            { "XE_NAPMENU", T("Nạp lại giao diện", 0xE72C) },
            { "XE_TAB", T("Mở tab X-MEP", 0xE80F) },
            // HVAC
            { "XE_SHOPOG", T("Shop ống gió", 0xE8A1) },          // bản vẽ shop drawing từ Revit
            { "XE_OGCN", T("Ống gió chữ nhật", 0xE799) },
            { "XE_OGTRON", T("Ống gió tròn", 0xE81D) },
            { "XE_GHIOG", T("Ghi cỡ ống gió", 0xE8AC) },
            { "XE_MIENGGIO", T("Miệng gió", 0xE80A) },
            { "XE_TKMG", T("Thống kê MG", 0xE9F9) },
            { "XE_ONGDONG", T("Ống đồng gas", 0xE8AB) },
            { "XE_NUOCNGUNG", T("Ống nước ngưng", 0xE9D2) },
            { "XE_CHONOG", T("Chọn cỡ ống gió", 0xE8EF) },
            { "XE_DTONG", T("Diện tích tôn", 0xE7A8) },
            // CTN
            { "XE_ONGCTN", T("Vẽ ống", 0xEA37) },
            { "XE_GHIONG", T("Ghi chú ống", 0xE8AC) },
            { "XE_CAODO", T("Cao độ theo dốc", 0xE7C1) },
            { "XE_ONGDUNG", T("Ống đứng", 0xE81D) },
            { "XE_KYHIEUCTN", T("Ký hiệu CTN", 0xE8FC) },
            { "XE_CHONONG", T("Chọn DN ống", 0xE8EF) },
            { "XE_TKONGCTN", T("TK chiều dài", 0xED5E) },
            { "XE_TKTBCTN", T("TK thiết bị", 0xE9F9) },
            // PCCC
            { "XE_RAISPK", T("Rải sprinkler", 0xE8B3) },
            { "XE_BANKINH", T("Bán kính BV", 0xE81D) },
            { "XE_RAIBAOCHAY", T("Rải đầu báo", 0xE8A9) },
            { "XE_THIETBIPCCC", T("Thiết bị PCCC", 0xE8FC) },
            { "XE_ONGCC", T("Ống chữa cháy", 0xEA37) },
            { "XE_GHIDNCC", T("Ghi DN ống", 0xE8AC) },
            { "XE_TINHSPK", T("Tính đầu phun", 0xE8EF) },
            { "XE_TKPCCC", T("Thống kê PCCC", 0xE9F9) },
            // Điện
            { "XE_RAIDEN", T("Rải đèn", 0xE8B3) },
            { "XE_DIDAY", T("Đi dây", 0xE71B) },
            { "XE_GHIMACH", T("Ghi mạch", 0xE8AC) },
            { "XE_MANGCAP", T("Máng / thang cáp", 0xE8CE) },
            { "XE_KYHIEUDIEN", T("Ký hiệu điện", 0xE8FC) },
            { "XE_TINHDONG", T("Dòng & CB", 0xE8EF) },
            { "XE_TKDIEN", T("Thống kê điện", 0xE9F9) },
        };

        static Tuple<string, int> T(string text, int glyph) => Tuple.Create(text, glyph);

        static readonly RibbonCommandHandler Handler = new RibbonCommandHandler();

        // ------------------------------------------------------------------ tạo / gỡ

        /// <summary>Ribbon đã sẵn sàng chưa (lúc AutoCAD mới khởi động có thể chưa).</summary>
        public static bool Ready => ComponentManager.Ribbon != null;

        /// <summary>Có đủ tab chưa thì tạo (đang ẩn thì cho hiện). Trả về false nếu ribbon chưa sẵn sàng.</summary>
        public static bool Ensure()
        {
            var rc = ComponentManager.Ribbon;
            if (rc == null) return false;

            var old = rc.Tabs.FirstOrDefault(t => t.Id == OldTabId);
            if (old != null) rc.Tabs.Remove(old);

            List<MenuEntry> entries = null;
            foreach (var td in Layout)
            {
                var have = rc.Tabs.FirstOrDefault(t => t.Id == td.Id);
                if (have != null)
                {
                    if (!have.IsVisible) { have.IsVisible = true; Log.Info("Tab " + td.Title + " đang bị ẩn -> cho hiện lại."); }
                    continue;
                }
                if (entries == null) entries = MenuCatalog.Collect();
                int nBtn;
                var tab = BuildTab(td, entries, out nBtn);
                rc.Tabs.Add(tab);
                Log.Info("Đã tạo tab ribbon " + td.Title + ": " + tab.Panels.Count + " panel, " + nBtn + " nút.");
            }
            return true;
        }

        /// <summary>Chuyển sang tab X-MEP (tạo nếu chưa có). Trả về danh sách tab hiện có (ghi nhật ký kiểm tra).</summary>
        public static string Activate()
        {
            var rc = ComponentManager.Ribbon;
            if (rc == null) return "ribbon chưa sẵn sàng";
            Ensure();
            var tab = rc.Tabs.FirstOrDefault(t => t.Id == TabHomeId);
            if (tab != null) { tab.IsVisible = true; tab.IsActive = true; }
            return string.Join(" | ", rc.Tabs.Where(t => t.IsVisible).Select(t => t.Title + (t.IsActive ? "*" : "")));
        }

        /// <summary>Gỡ các tab X-MEP khỏi ribbon.</summary>
        public static bool Remove()
        {
            var rc = ComponentManager.Ribbon;
            if (rc == null) return false;
            bool any = false;
            foreach (var id in new[] { TabHomeId, TabMepId, OldTabId })
            {
                var tab = rc.Tabs.FirstOrDefault(t => t.Id == id);
                if (tab != null) { rc.Tabs.Remove(tab); any = true; }
            }
            return any;
        }

        /// <summary>Theo dõi ribbon: khi AutoCAD tạo lại bảng ribbon / nạp workspace (dựng lại tab theo CUI) -> thêm lại tab.</summary>
        public static void HookRibbonEvents(Action onReload)
        {
            try
            {
                Autodesk.AutoCAD.Ribbon.RibbonServices.RibbonPaletteSetCreated += (s, e) =>
                {
                    Log.Info("Ribbon vừa được tạo.");
                    HookWorkspaceLoaded(onReload);
                    onReload();
                };
                HookWorkspaceLoaded(onReload);
            }
            catch (Exception ex) { Log.Error("Ribbon events", ex); }
        }

        static bool _wsHooked;

        static void HookWorkspaceLoaded(Action onReload)
        {
            if (_wsHooked) return;
            var ps = Autodesk.AutoCAD.Ribbon.RibbonServices.RibbonPaletteSet;
            if (ps == null) return;
            ps.WorkspaceLoaded += (s, e) =>
            {
                Log.Info("Workspace nạp xong -> kiểm lại tab X-MEP.");
                onReload();
            };
            _wsHooked = true;
        }

        // ------------------------------------------------------------------ dựng tab / panel / nút

        static RibbonTab BuildTab(TabDef td, List<MenuEntry> entries, out int nBtn)
        {
            nBtn = 0;
            var byCmd = new Dictionary<string, MenuEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries) byCmd[e.Command] = e;
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var tab = new RibbonTab { Title = td.Title, Id = td.Id };
            foreach (var pd in td.Panels)
            {
                var main = pd.Commands.Where(byCmd.ContainsKey).Select(c => byCmd[c]).ToList();
                var extra = pd.SlideOut.Where(byCmd.ContainsKey).Select(c => byCmd[c]).ToList();
                foreach (var e in main.Concat(extra)) used.Add(e.Command);
                if (main.Count + extra.Count == 0) continue;
                tab.Panels.Add(BuildPanel(td.Id, pd.Title, pd.Color, main, extra, ref nBtn));
            }

            // lệnh mới chưa xếp vào bảng -> panel "Khác"
            var rest = entries.Where(e => td.MenuKeys.Contains(e.Menu) && !used.Contains(e.Command)).ToList();
            if (rest.Count > 0) tab.Panels.Add(BuildPanel(td.Id, "Khác", Color.FromRgb(122, 138, 154), rest, new List<MenuEntry>(), ref nBtn));
            return tab;
        }

        static RibbonPanel BuildPanel(string tabId, string title, Color color, List<MenuEntry> main, List<MenuEntry> extra, ref int nBtn)
        {
            var src = new RibbonPanelSource { Title = title, Id = tabId + "_" + title };
            AddColumns(src.Items, main, color, ref nBtn);
            if (extra.Count > 0)
            {
                src.Items.Add(new RibbonPanelBreak()); // phần xổ xuống (mũi tên dưới tên panel)
                AddColumns(src.Items, extra, color, ref nBtn);
            }
            return new RibbonPanel { Source = src };
        }

        /// <summary>Xếp nút nhỏ (icon + chữ) thành các cột 3 hàng.</summary>
        static void AddColumns(RibbonItemCollection target, List<MenuEntry> items, Color color, ref int nBtn)
        {
            for (int i = 0; i < items.Count; i += 3)
            {
                var col = new RibbonRowPanel { ResizeStyle = RibbonItemResizeStyles.NoResize };
                for (int k = i; k < Math.Min(i + 3, items.Count); k++)
                {
                    if (k > i) col.Items.Add(new RibbonRowBreak());
                    col.Items.Add(Button(items[k], color));
                    nBtn++;
                }
                target.Add(col);
            }
        }

        static RibbonButton Button(MenuEntry e, Color color)
        {
            Tuple<string, int> b;
            string text = Btn.TryGetValue(e.Command, out b) ? b.Item1 : AutoShort(e.Label);
            int glyph = b != null ? b.Item2 : 0xE8A5;
            return new RibbonButton
            {
                Id = "XMEP_B_" + e.Command,
                Text = text,
                ShowText = true,
                ShowImage = true,
                Size = RibbonItemSize.Standard,
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                ResizeStyle = RibbonItemResizeStyles.NoResize, // không bao giờ ẩn chữ
                Image = Icon(glyph, color, 16),
                LargeImage = Icon(glyph, color, 32),
                CommandParameter = e.Command,
                CommandHandler = Handler,
                ToolTip = new RibbonToolTip { Title = e.Label, Content = e.Help, Command = e.Command },
            };
        }

        static string AutoShort(string label)
        {
            var t = label;
            foreach (var p in new[] { "Vẽ ", "Tính ", "Ghi " }) if (t.StartsWith(p, StringComparison.Ordinal) && t.Length > 16) t = t.Substring(p.Length);
            t = t.TrimEnd('.', ' ');
            return t.Length > 18 ? t.Substring(0, 17) + "…" : t;
        }

        // ------------------------------------------------------------------ icon

        static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        static readonly Dictionary<string, ImageSource> IconCache = new Dictionary<string, ImageSource>();

        /// <summary>Icon = ký tự biểu tượng của Windows, tô màu theo panel, nền trong suốt (hợp cả giao diện sáng và tối).
        /// Vẽ ở độ phân giải gấp đôi cho màn hình 150-200%.</summary>
        static ImageSource Icon(int glyph, Color color, int sizeDip)
        {
            var key = glyph + "|" + color + "|" + sizeDip;
            ImageSource cached;
            if (IconCache.TryGetValue(key, out cached)) return cached;

            const double scale = 2.0;
            int px = (int)(sizeDip * scale);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var brush = new SolidColorBrush(color); brush.Freeze();
                var ft = new FormattedText(((char)glyph).ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(IconFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), sizeDip * 0.92, brush, scale);
                dc.DrawText(ft, new Point((sizeDip - ft.Width) / 2, (sizeDip - ft.Height) / 2));
            }
            var bmp = new RenderTargetBitmap(px, px, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bmp.Render(dv);
            bmp.Freeze();
            IconCache[key] = bmp;
            return bmp;
        }

        /// <summary>Bấm nút: huỷ lệnh đang chạy rồi gọi lệnh X-MEP.</summary>
        sealed class RibbonCommandHandler : System.Windows.Input.ICommand
        {
            public event EventHandler CanExecuteChanged { add { } remove { } }

            public bool CanExecute(object parameter) => true;

            public void Execute(object parameter)
            {
                try
                {
                    var b = parameter as RibbonButton;
                    var cmd = b != null ? b.CommandParameter as string : parameter as string;
                    var doc = AcCore.DocumentManager.MdiActiveDocument;
                    if (doc == null || string.IsNullOrEmpty(cmd)) return;
                    doc.SendStringToExecute("\u0003\u0003_" + cmd + " ", true, false, true);
                }
                catch (Exception ex) { Log.Error("Ribbon", ex); }
            }
        }
    }
}
