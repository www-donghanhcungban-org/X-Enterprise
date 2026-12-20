using System.Text.RegularExpressions;

namespace Xmcp;

internal static class MepPlan
{
    internal record Item(string Owner, string Layer, string Name, string Type, string Handle, string Definition);
    private static readonly Regex Background = new(@"^(?:8$|XREF[._-])|\$\d+\$", RegexOptions.IgnoreCase);
    private static readonly Regex Equipment = new(
        @"(?:^|[^A-Z0-9])(?:MEP|HVAC|PCCC|FHR|FHC|BINH BOT|SPRINKLER|SPRN|DUCT|PIPE|UPVC|ODU|FCU|AHU|DAN NONG|TU[ _]DIEN|TỦ ĐIỆN|PHEU[ _]THU|FDRAIN|SHOWER|WC|LVB|BASIN|URINAL|TOILET|VOI XIT|MAY_GIAT|LOUVER|FC PLAN|CHUA CHAY|MÁNG ĐIỆN|ĐIỀU HÒA|THÔNG GIÓ)(?:$|[^A-Z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private static bool IsBackground(Item row) => Background.IsMatch(row.Layer) || Regex.IsMatch(row.Name, @"\$\d+\$");

    private static bool Match(string layer, string name)
    {
        var local = Regex.Split(layer, @"\$\d+\$")[^1];
        var block = Regex.Split(name, @"\$\d+\$")[^1];
        return Equipment.IsMatch(block) || (Equipment.IsMatch(local) && !local.StartsWith("ID-", StringComparison.OrdinalIgnoreCase))
            || Regex.IsMatch(local, @"^(?:[MEP]-|F-Symbol$)", RegexOptions.IgnoreCase);
    }

    internal static List<Item> Select(IEnumerable<Item> items)
    {
        var byOwner = items.ToLookup(x => x.Owner, StringComparer.OrdinalIgnoreCase);
        var result = new List<Item>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>();
        void Follow(Item row)
        {
            if (row.Definition.Length > 0) pending.Enqueue(row.Definition);
            if (row.Name.Length > 0 && row.Name != row.Definition) pending.Enqueue(row.Name);
        }

        // Bảo vệ toàn bộ cây định nghĩa cũng được dùng bởi bản chính hoặc layout.
        const string model = "*Model_Space";
        foreach (var group in byOwner)
            if (group.Key.StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase))
                foreach (var row in group) Follow(row);
        foreach (var row in byOwner[model])
            if (!IsBackground(row)) Follow(row);
        while (pending.TryDequeue(out var key))
            if (visited.Add(key))
                foreach (var row in byOwner[key]) Follow(row);

        void Visit(Item row)
        {
            if (Match(row.Layer, row.Name)) result.Add(row);
            else Follow(row);
        }
        foreach (var row in byOwner[model])
            if (IsBackground(row)) Visit(row);
        while (pending.TryDequeue(out var key))
            if (visited.Add(key))
                foreach (var row in byOwner[key]) Visit(row);
        return result;
    }
}
