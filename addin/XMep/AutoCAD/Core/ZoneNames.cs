using System;
using System.Collections.Generic;

namespace XEnterprise.Mep.AutoCAD.Core
{
    internal sealed class ZoneNames
    {
        readonly HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "STT", "Hạng mục", "Đơn vị", "Ngoài vùng", "Tổng"
        };
        readonly Dictionary<string, int> next = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        internal string Add(string name)
        {
            name = name.Trim();
            if (used.Add(name)) return name;
            if (!next.TryGetValue(name, out int suffix)) suffix = 2;
            string candidate;
            do { candidate = name + " (" + suffix++ + ")"; } while (!used.Add(candidate));
            next[name] = suffix;
            return candidate;
        }
    }
}
