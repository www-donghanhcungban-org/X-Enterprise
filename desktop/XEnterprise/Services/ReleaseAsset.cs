using System.Text.Json;

namespace XEnterprise.Services;

internal sealed record ReleaseAsset(string Name, long Size, string Digest)
{
    internal static ReleaseAsset Select(JsonElement assets, Version version)
    {
        if (assets.ValueKind != JsonValueKind.Array || version.Build < 0 || version.Revision >= 0)
            throw new InvalidDataException();

        string current = $"X-Enterprise-Setup-{version}.exe";
        string legacy = $"XMCP-Setup-{version}.exe";
        var found = new Dictionary<string, ReleaseAsset>(StringComparer.Ordinal);
        foreach (var item in assets.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("name", out var label) || label.ValueKind != JsonValueKind.String)
                throw new InvalidDataException();

            string name = label.GetString()!;
            if (name != current && name != legacy)
            {
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                    (name.StartsWith("X-Enterprise-Setup-", StringComparison.OrdinalIgnoreCase) ||
                     name.StartsWith("XMCP-Setup-", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException();
                continue;
            }

            if (!item.TryGetProperty("size", out var length) || length.ValueKind != JsonValueKind.Number ||
                !length.TryGetInt64(out long size) || size is <= 0 or > 256 * 1024 * 1024 ||
                !item.TryGetProperty("digest", out var hash) || hash.ValueKind != JsonValueKind.String ||
                hash.GetString() is not { Length: 71 } digest ||
                !digest.StartsWith("sha256:", StringComparison.Ordinal) || !digest[7..].All(char.IsAsciiHexDigit) ||
                !found.TryAdd(name, new(name, size, digest[7..].ToLowerInvariant())))
                throw new InvalidDataException();
        }

        if (!found.TryGetValue(current, out var primary))
            return found.GetValueOrDefault(legacy) ?? throw new InvalidDataException();
        if (found.TryGetValue(legacy, out var copy) && (copy.Size != primary.Size || copy.Digest != primary.Digest))
            throw new InvalidDataException();
        return primary;
    }
}
