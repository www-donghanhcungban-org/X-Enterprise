using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Autodesk.AutoCAD.Customization;
using XEnterprise.Mep.AutoCAD.Core;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;
using AcCore = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace XEnterprise.Mep.AutoCAD.Ui
{
    /// <summary>
    /// Tạo menu X-MEP trên thanh menubar (KHÔNG cần gõ lệnh):
    ///  1. Đọc danh mục lệnh từ thuộc tính [MepMenu].
    ///  2. Sinh file menu riêng %APPDATA%\X-Enterprise\MEP\X-MEP.cuix (nhóm XMEP) - chỉ sinh lại khi danh mục đổi.
    ///  3. Nạp như menu phụ (partial), đưa từng menu lên thanh menubar, bật MENUBAR = 1.
    /// Chỉ chạy trong AutoCAD đầy đủ (không chạy trong accoreconsole).
    /// </summary>
    internal static class MenuBuilder
    {
        public const string GroupName = "XMEP";

        static string CuixPath => Path.Combine(Env.DataDir, "X-MEP.cuix");
        static string SigPath => Path.Combine(Env.DataDir, "X-MEP.menu.sig");

        static string Signature(List<MenuEntry> entries)
        {
            var sb = new StringBuilder(Env.Version);
            foreach (var t in Menus.Top) sb.Append('|').Append(t[0]).Append('=').Append(t[1]);
            foreach (var e in entries)
                sb.Append('\n').Append(e.Menu).Append(';').Append(e.Group).Append(';').Append(e.Order).Append(';').Append(e.Label).Append(';').Append(e.Command);
            return sb.ToString();
        }

        static string GuardPath => Path.Combine(Env.DataDir, DauTaoMenu.TenTep(Environment.ProcessId));
        const string ComModeKey = "menu.dungCOM";

        /// <summary>
        /// Tạo (nếu cần) + nạp menu + đưa lên thanh menubar. force = tạo lại file menu.
        /// Cách chính: file .cuix riêng (AcCui). Nếu lỗi - hoặc lần trước bị dừng bất thường giữa lúc tạo
        /// (còn dấu của phiên đã chết) - thì chuyển hẳn sang cách dự phòng: tạo menu trực tiếp bằng COM.
        /// </summary>
        public static void Ensure(bool force)
        {
            var entries = MenuCatalog.Collect();
            dynamic acad = AcApp.AcadApplication;

            foreach (var dau in Directory.GetFiles(Env.DataDir, DauTaoMenu.TienTo + "*"))
            {
                // phiên kia vừa gỡ dấu, hoặc đang chạy với quyền khác nên không xem được: không phải dấu sót
                try { if (!DauTaoMenu.BiDungNgang(File.ReadAllText(dau), GioKhoiDong)) continue; }
                catch (Exception ex) when (ex is IOException || ex is System.ComponentModel.Win32Exception) { continue; }
                Log.Info("Lần trước tạo menu .cuix bị dừng bất thường -> dùng cách dự phòng (COM) từ nay.");
                Settings.Set(ComModeKey, true);
                TryDelete(dau);
            }

            if (!Settings.GetBool(ComModeKey, false))
            {
                try
                {
                    TrongKhoaMenu(() =>
                    {
                        using (var p = Process.GetCurrentProcess()) GhiDau(DauTaoMenu.NoiDung(p.Id, p.StartTime.ToUniversalTime()));
                        EnsureViaCuix(acad, entries, force);
                    });
                    TryDelete(GuardPath);
                    return;
                }
                catch (Exception ex)
                {
                    TryDelete(GuardPath);
                    Log.Error("Menu .cuix", ex);
                    Log.Info("Chuyển sang cách dự phòng (COM).");
                }
            }
            EnsureViaCom(acad, entries);
        }

        /// <summary>Ghi tệp tạm rồi đổi tên để phiên khác không đọc thấy dấu rỗng.</summary>
        static void GhiDau(string noiDung)
        {
            string tam = Path.Combine(Env.DataDir, "tam." + DauTaoMenu.TenTep(Environment.ProcessId));
            File.WriteAllText(tam, noiDung);
            File.Move(tam, GuardPath, true);
        }

        /// <summary>Giờ khởi động (UTC) của tiến trình đang chạy; null = không còn.</summary>
        static DateTime? GioKhoiDong(int pid)
        {
            try { using (var p = Process.GetProcessById(pid)) return p.StartTime.ToUniversalTime(); }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException) { return null; }
        }

        /// <summary>Mỗi lúc một phiên tạo và nạp X-MEP.cuix, phiên sau thấy tệp đã đúng thì chỉ nạp.</summary>
        static void TrongKhoaMenu(Action viec)
        {
            using (var khoa = new Mutex(false, "Local\\XEnterprise.MEP.Menu"))
            {
                bool giu;
                try { giu = khoa.WaitOne(TimeSpan.FromSeconds(10)); }
                catch (AbandonedMutexException) { giu = true; }
                if (!giu) throw new IOException("Phiên AutoCAD khác đang tạo menu X-MEP.");
                try { viec(); }
                finally { khoa.ReleaseMutex(); }
            }
        }

        static void TryDelete(string p)
        {
            try { if (File.Exists(p)) File.Delete(p); } catch { }
        }

        static void EnsureViaCuix(dynamic acad, List<MenuEntry> entries, bool force)
        {
            var sig = Signature(entries);
            dynamic groups = acad.MenuGroups;
            dynamic grp = FindGroup(groups);

            bool fileOk = File.Exists(CuixPath) && File.Exists(SigPath) && File.ReadAllText(SigPath, Encoding.UTF8) == sig;
            if (force || !fileOk)
            {
                if (grp != null)
                {
                    try { grp.Unload(); } catch (Exception ex) { Log.Error("Menu.Unload", ex); }
                    grp = null;
                }
                BuildCuix(entries, CuixPath);
                File.WriteAllText(SigPath, sig, new UTF8Encoding(false));
                Log.Info("Đã tạo menu " + CuixPath + " (" + entries.Count + " lệnh)");
            }

            if (grp == null)
            {
                try
                {
                    grp = groups.Load(CuixPath, false);
                }
                catch (Exception ex)
                {
                    // có thể AutoCAD đã tự nạp lại trong lúc này
                    grp = FindGroup(groups);
                    if (grp == null) throw new InvalidOperationException("Không nạp được menu " + CuixPath, ex);
                }
                Log.Info("Đã nạp nhóm menu " + GroupName);
            }
            ShowOnMenuBar(acad, grp);
        }

        /// <summary>
        /// Cách dự phòng: tạo các menu XE-... thẳng trong nhóm menu chính (ACAD) bằng COM.
        /// Menu đã có (cùng tên) thì xoá mục cũ rồi điền lại -> không bị nhân đôi.
        /// </summary>
        static void EnsureViaCom(dynamic acad, List<MenuEntry> entries)
        {
            dynamic menus = acad.MenuGroups.Item(0).Menus;
            foreach (var top in Menus.Top)
            {
                var items = entries.Where(e => e.Menu == top[0]).ToList();
                if (items.Count == 0) continue;
                dynamic pm = null;
                try { pm = menus.Item(top[1]); } catch { pm = null; }
                if (pm == null) pm = menus.Add(top[1]);
                else
                {
                    for (int i = (int)pm.Count - 1; i >= 0; i--)
                    {
                        try { pm.Item(i).Delete(); } catch { }
                    }
                }
                string lastGroup = null;
                int idx = 0;
                foreach (var e in items)
                {
                    if (lastGroup != null && e.Group != lastGroup) pm.AddSeparator(idx++);
                    lastGroup = e.Group;
                    // macro COM: Ctrl+C Ctrl+C huỷ lệnh đang chạy, dấu cách cuối = Enter để chạy lệnh
                    pm.AddMenuItem(idx++, e.Label, "\u0003\u0003_" + e.Command + " ");
                }
                bool on = false;
                try { on = (bool)pm.OnMenuBar; } catch { }
                if (!on) pm.InsertInMenuBar((int)acad.MenuBar.Count);
            }
            MenuBarOn();
            Log.Info("Đã tạo menu X-MEP bằng COM (cách dự phòng).");
        }

        /// <summary>Đảm bảo menu X-MEP đang nằm trên thanh menubar và thanh menu đang bật.</summary>
        public static void EnsureOnBar()
        {
            dynamic acad = AcApp.AcadApplication;
            if (Settings.GetBool(ComModeKey, false)) { EnsureViaCom(acad, MenuCatalog.Collect()); return; }
            dynamic grp = FindGroup(acad.MenuGroups);
            if (grp == null) { Ensure(false); return; }
            ShowOnMenuBar(acad, grp);
        }

        /// <summary>Gỡ menu X-MEP khỏi AutoCAD (dùng trước khi gỡ cài đặt).</summary>
        public static bool Remove()
        {
            dynamic acad = AcApp.AcadApplication;
            bool done = false;
            dynamic grp = FindGroup(acad.MenuGroups);
            if (grp != null) { grp.Unload(); done = true; }
            // menu tạo bằng cách dự phòng (COM) trong nhóm chính: gỡ khỏi thanh menu
            var labels = new HashSet<string>(Menus.Top.Select(t => t[1]));
            dynamic bar = acad.MenuBar;
            for (int i = (int)bar.Count - 1; i >= 0; i--)
            {
                dynamic m = bar.Item(i);
                string name = m.NameNoMnemonic;
                if (labels.Contains(name)) { try { m.RemoveFromMenuBar(); done = true; } catch { } }
            }
            return done;
        }

        /// <summary>Danh sách nhãn đang có trên thanh menubar (để kiểm tra).</summary>
        public static List<string> MenuBarLabels()
        {
            var res = new List<string>();
            dynamic acad = AcApp.AcadApplication;
            dynamic bar = acad.MenuBar;
            int n = (int)bar.Count;
            for (int i = 0; i < n; i++)
            {
                dynamic m = bar.Item(i);
                string name = m.NameNoMnemonic;
                res.Add(name);
            }
            return res;
        }

        static void ShowOnMenuBar(dynamic acad, dynamic grp)
        {
            dynamic menus = grp.Menus;
            int n = (int)menus.Count;
            for (int i = 0; i < n; i++)
            {
                dynamic pm = menus.Item(i);
                bool on = false;
                try { on = (bool)pm.OnMenuBar; } catch { }
                if (!on)
                {
                    dynamic bar = acad.MenuBar;
                    pm.InsertInMenuBar((int)bar.Count);
                }
            }
            MenuBarOn();
        }

        static bool _menuBarHinted;

        /// <summary>
        /// KHÔNG tự đổi cài đặt AutoCAD (user 05/11: "để mặc định, không làm gì phần mềm").
        /// Thanh menu đang tắt thì chỉ nhắc 1 lần trong phiên: gõ MENUBAR 1 nếu muốn xem menu XE-...
        /// </summary>
        public static void MenuBarOn()
        {
            if (_menuBarHinted) return;
            try
            {
                if (Convert.ToInt32(AcCore.GetSystemVariable("MENUBAR")) == 1) return;
                _menuBarHinted = true;
                var doc = AcCore.DocumentManager.MdiActiveDocument;
                if (doc != null) doc.Editor.WriteMessage("\n[X-MEP] Menu XE-... đã thêm vào thanh menu, nhưng thanh menu đang tắt - gõ MENUBAR rồi 1 nếu muốn xem.");
            }
            catch { }
        }

        static dynamic FindGroup(dynamic groups)
        {
            int n = (int)groups.Count;
            for (int i = 0; i < n; i++)
            {
                dynamic g = groups.Item(i);
                string name = g.Name;
                if (string.Equals(name, GroupName, StringComparison.OrdinalIgnoreCase)) return g;
            }
            return null;
        }

        /// <summary>Chỉ để kiểm thử: sinh file .cuix ra đường dẫn chỉ định, trả về số lệnh.</summary>
        internal static int BuildCuixTo(string path)
        {
            var entries = MenuCatalog.Collect();
            BuildCuix(entries, path);
            return entries.Count;
        }

        static void BuildCuix(List<MenuEntry> entries, string path)
        {
            if (File.Exists(path)) File.Delete(path);
            var cs = new CustomizationSection();
            cs.MenuGroupName = GroupName;
            var macros = new MacroGroup("XMEP_LENH", cs.MenuGroup);
            int idx = 0;
            foreach (var top in Menus.Top)
            {
                var items = entries.Where(e => e.Menu == top[0]).ToList();
                if (items.Count == 0) continue;
                idx++;
                var aliases = new StringCollection();
                aliases.Add("XMEPPOP" + idx);
                aliases.Add("XE_" + top[0]);
                var pm = new PopMenu(top[1], aliases, "ID_XE_" + top[0], cs.MenuGroup);
                string lastGroup = null;
                foreach (var e in items)
                {
                    if (lastGroup != null && e.Group != lastGroup) new PopMenuItem(pm, -1); // đường kẻ ngăn nhóm
                    lastGroup = e.Group;
                    // Không thêm dấu cách cuối macro (sẽ thành Enter, nhận luôn giá trị mặc định ở câu hỏi đầu tiên)
                    var mm = new MenuMacro(macros, e.Label, "^C^C_" + e.Command, "ID_" + e.Command);
                    new PopMenuItem(mm, e.Label, pm, -1);
                }
            }
            cs.SaveAs(path);
        }
    }

    /// <summary>
    /// Chế độ giao diện (Settings "giaodien"): Ribbon (mặc định) | Menu (thanh menubar) | CaHai.
    /// Apply() đưa giao diện về đúng chế độ: thêm/gỡ tab ribbon, thêm/gỡ menu trên menubar.
    /// </summary>
    internal static class UiMode
    {
        public const string Key = "giaodien";

        public static string Mode
        {
            get
            {
                var m = Settings.Get(Key, "Ribbon");
                return m == "Menu" || m == "CaHai" ? m : "Ribbon";
            }
            set { Settings.Set(Key, value); }
        }

        public static bool UseRibbon => Mode != "Menu";
        public static bool UseMenu => Mode != "Ribbon";

        static bool _menuBuilt;

        /// <summary>Trả về false nếu AutoCAD chưa sẵn sàng (ribbon chưa có) -> gọi lại sau.</summary>
        public static bool Apply(bool force = false)
        {
            bool ok = true;
            if (UseRibbon)
            {
                if (force) RibbonBuilder.Remove();
                ok &= RibbonBuilder.Ensure();
            }
            else RibbonBuilder.Remove();

            if (UseMenu)
            {
                if (!_menuBuilt || force) { MenuBuilder.Ensure(force); _menuBuilt = true; }
                else MenuBuilder.EnsureOnBar();
            }
            else
            {
                // chế độ Ribbon: gỡ menu X-MEP khỏi thanh menubar (kể cả bản AutoCAD tự nạp lại từ phiên trước).
                // Ở trang Start (chưa mở bản vẽ) COM menu báo "not available in current state" -> bỏ qua,
                // KHÔNG coi cả lượt là lỗi (tab ribbon đã có); khi mở bản vẽ (DocumentCreated) sẽ dọn lại.
                if (AcCore.DocumentManager.MdiActiveDocument != null)
                {
                    try { MenuBuilder.Remove(); } catch { }
                }
            }
            return ok;
        }
    }

    /// <summary>
    /// Gắn sự kiện giao diện: dựng ribbon/menu khi AutoCAD rảnh; lúc mới khởi động AutoCAD có thể chưa sẵn sàng
    /// (COM báo "not available in current state", ribbon chưa có) -> tự thử lại mỗi ~1.5 s, tối đa 60 lần.
    /// Dựng lại khi mở bản vẽ mới hoặc đổi workspace (ribbon bị nạp lại).
    /// </summary>
    internal static class UiHooks
    {
        static bool _pending;
        static bool _okLogged;
        static int _tries;
        static DateTime _last = DateTime.MinValue;
        /// <summary>
        /// Sau khi dựng xong vẫn canh thêm đến mốc này: lúc khởi động AutoCAD nạp workspace SAU khi X-MEP tạo tab
        /// và dựng lại ribbon theo CUI (tab bị mất) -> phải thêm lại.
        /// </summary>
        static DateTime _watchUntil = DateTime.MinValue;
        static System.Windows.Threading.DispatcherTimer _poke;

        public static void Start()
        {
            AcCore.DocumentManager.DocumentCreated += (s, e) => Request();
            AcCore.SystemVariableChanged += (s, e) =>
            {
                if (string.Equals(e.Name, "WSCURRENT", StringComparison.OrdinalIgnoreCase)) Request();
            };
            RibbonBuilder.HookRibbonEvents(Request);
            _watchUntil = DateTime.Now.AddSeconds(45);
            Request();
        }

        public static void Request()
        {
            _tries = 0;
            _okLogged = false;
            if (_watchUntil < DateTime.Now.AddSeconds(8)) _watchUntil = DateTime.Now.AddSeconds(8);
            if (_pending) return;
            _pending = true;
            AcCore.Idle += OnIdle;
            // "chọc" vòng lặp thông điệp định kỳ để Idle chạy lại khi cần thử lại
            if (_poke == null)
            {
                _poke = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
                _poke.Tick += (s, e) => { if (!_pending) _poke.Stop(); };
            }
            _poke.Start();
        }

        static void OnIdle(object sender, EventArgs e)
        {
            if ((DateTime.Now - _last).TotalMilliseconds < 1200) return;
            _last = DateTime.Now;
            _tries++;
            bool ok;
            try { ok = UiMode.Apply(); }
            catch (Exception ex)
            {
                ok = false;
                if (_tries <= 3 || _tries % 10 == 0) Log.Info("Giao diện chưa sẵn sàng (lần " + _tries + "): " + ex.Message);
            }
            if (ok && !_okLogged)
            {
                _okLogged = true;
                Log.Info("Giao diện X-MEP (" + UiMode.Mode + ") sẵn sàng sau " + _tries + " lần.");
            }
            bool stop = ok ? DateTime.Now >= _watchUntil : _tries >= 60;
            if (stop)
            {
                AcCore.Idle -= OnIdle;
                _pending = false;
                if (_poke != null) _poke.Stop();
                if (!ok) Log.Info("Bỏ cuộc dựng giao diện sau " + _tries + " lần - gõ XE_NAPMENU hoặc XE_TAB để thử lại.");
            }
        }
    }
}
