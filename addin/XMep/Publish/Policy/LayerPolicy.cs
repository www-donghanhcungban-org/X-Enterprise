using System;
using System.Collections.Generic;
using System.Linq;

internal static class LayerPolicy
{
    // AutoCAD resolves layer names case-insensitively. Never clone using a
    // conflicting destination definition, even for incremental title edits.
    internal static void Check(Dictionary<string,string> basis,
        Dictionary<string,string> incoming, string sheet, bool exact = false)
    {
        if (basis.Count == 0 || incoming.Count == 0)
            throw new InvalidOperationException(sheet + " · Bảng Layer rỗng.");
        foreach (var pair in incoming)
        {
            if (!basis.TryGetValue(pair.Key, out var expected))
            {
                if (!exact) continue;
                throw new InvalidOperationException(sheet + " · Phát sinh Layer " + pair.Key);
            }
            if (expected != pair.Value)
                throw new InvalidOperationException(sheet + " · Layer " + pair.Key +
                    " khác thuộc tính (" + expected + " / " + pair.Value +
                    "). Kiểm tra mẫu DWG hoặc xuất riêng từng Sheet.");
        }
        if (exact)
            foreach (var name in basis.Keys.Where(k => !incoming.ContainsKey(k)))
                throw new InvalidOperationException(sheet + " · Thiếu Layer " + name);
    }
}
