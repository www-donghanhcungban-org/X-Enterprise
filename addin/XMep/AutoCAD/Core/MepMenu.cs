using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Autodesk.AutoCAD.Runtime;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>Khoá các menu trên thanh menubar.</summary>
    public static class Menus
    {
        public const string DHKK = "DHKK";
        public const string CTN = "CTN";
        public const string PCCC = "PCCC";
        public const string DIEN = "DIEN";
        public const string CHUNG = "CHUNG";

        /// <summary>
        /// Thứ tự + nhãn hiển thị (menubar, trang hướng dẫn; ribbon dùng cùng thứ tự).
        /// 05/11: user yêu cầu nhóm Chung đổi tên X-MEP và đứng ĐẦU; ĐHKK đổi thành HVAC.
        /// </summary>
        public static readonly string[][] Top =
        {
            new[] { CHUNG, "X-MEP" },
            new[] { DHKK, "XE-HVAC" },
            new[] { CTN, "XE-Cấp thoát nước" },
            new[] { PCCC, "XE-PCCC" },
            new[] { DIEN, "XE-Điện" },
        };

        public static string LabelOf(string key)
        {
            foreach (var t in Top) if (t[0] == key) return t[1];
            return key;
        }
    }

    /// <summary>
    /// Gắn lên lệnh [CommandMethod] để lệnh tự hiện trên menu.
    /// menu: Menus.DHKK/CTN/PCCC/DIEN/CHUNG; order: thứ tự (nhóm khác nhau cách nhau bằng đường kẻ);
    /// group: tên nhóm; label: chữ hiện trên menu.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class MepMenuAttribute : Attribute
    {
        public MepMenuAttribute(string menu, int order, string group, string label)
        {
            Menu = menu; Order = order; Group = group; Label = label;
        }

        public string Menu { get; }
        public int Order { get; }
        public string Group { get; }
        public string Label { get; }

        /// <summary>Mô tả cách dùng (hiện trong trang hướng dẫn XE_HUONGDAN).</summary>
        public string Help { get; set; }
    }

    public sealed class MenuEntry
    {
        public string Menu, Group, Label, Command, Help;
        public int Order;
    }

    /// <summary>Danh mục lệnh lấy từ thuộc tính [MepMenu] (không phụ thuộc giao diện).</summary>
    public static class MenuCatalog
    {
        public static List<MenuEntry> Collect()
        {
            var list = new List<MenuEntry>();
            Type[] types;
            try { types = typeof(MenuCatalog).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }

            foreach (var t in types)
            {
                MethodInfo[] methods;
                try { methods = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly); }
                catch { continue; }
                foreach (var m in methods)
                {
                    CommandMethodAttribute cm; MepMenuAttribute hm;
                    try
                    {
                        cm = m.GetCustomAttribute<CommandMethodAttribute>();
                        hm = m.GetCustomAttribute<MepMenuAttribute>();
                    }
                    catch { continue; }
                    if (cm == null || hm == null) continue;
                    list.Add(new MenuEntry { Menu = hm.Menu, Group = hm.Group ?? "", Label = hm.Label, Order = hm.Order, Command = cm.GlobalName, Help = hm.Help ?? "" });
                }
            }

            int MenuIndex(string key)
            {
                for (int i = 0; i < Menus.Top.Length; i++) if (Menus.Top[i][0] == key) return i;
                return 99;
            }

            return list.OrderBy(e => MenuIndex(e.Menu)).ThenBy(e => e.Order).ThenBy(e => e.Command, StringComparer.Ordinal).ToList();
        }
    }
}
