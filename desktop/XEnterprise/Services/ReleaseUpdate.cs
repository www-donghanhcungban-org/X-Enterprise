using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace XEnterprise.Services;

internal sealed record ReleaseUpdate(Version Version, string Path, string Digest)
{
    const string Repo = "www-donghanhcungban-org/X-Enterprise";
    internal static readonly Version Current = new(typeof(ReleaseUpdate).Assembly.GetName().Version!.ToString(3));
    internal static readonly HttpClient Client = new(new HttpClientHandler { UseCookies = false })
    {
        Timeout = TimeSpan.FromMinutes(10),
        MaxResponseContentBufferSize = 1024 * 1024,
        DefaultRequestHeaders = { { "User-Agent", "X-Enterprise-Desktop" } }
    };

    internal static async Task<ReleaseUpdate?> DownloadAsync(HttpClient client, string folder, CancellationToken token)
    {
        var bytes = await client.GetByteArrayAsync($"https://api.github.com/repos/{Repo}/releases/latest", token);
        using var json = JsonDocument.Parse(bytes);
        var release = json.RootElement;
        string? tag = release.GetProperty("tag_name").GetString();
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean() ||
            tag is not ['v', ..] || !System.Version.TryParse(tag.AsSpan(1), out var version) ||
            version.Build < 0 || version.Revision >= 0 || tag != "v" + version)
            throw new InvalidDataException();
        if (version <= Current) return null;
        var (name, size, digest) = ReleaseAsset.Select(release.GetProperty("assets"), version);
        var update = new ReleaseUpdate(version, System.IO.Path.Combine(folder, name), digest);
        if (File.Exists(update.Path) && !File.GetAttributes(update.Path).HasFlag(FileAttributes.ReparsePoint))
        {
            await using var cached = new FileStream(update.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
            if (cached.Length == size && Convert.ToHexString(await SHA256.HashDataAsync(cached, token))
                    .Equals(digest, StringComparison.OrdinalIgnoreCase))
            {
                token.ThrowIfCancellationRequested();
                return update;
            }
        }

        // Chỉ dựng URL từ phiên bản đã kiểm. Không chạy đường dẫn trong nội dung phát hành.
        string url = $"https://github.com/{Repo}/releases/download/{tag}/{name}";
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength != size) throw new InvalidDataException();
        Directory.CreateDirectory(folder);
        string temp = System.IO.Path.Combine(folder, Guid.NewGuid().ToString("N") + ".part");
        try
        {
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, true))
            {
                await response.Content.CopyToAsync(file, token);
                if (file.Length != size) throw new InvalidDataException();
                file.Position = 0;
                update.Verify(await SHA256.HashDataAsync(file, token));
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp, update.Path, true);
            return update;
        }
        finally { File.Delete(temp); }
    }

    void Verify(byte[] hash)
    {
        if (!Convert.ToHexString(hash).Equals(Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }

    internal void Start()
    {
        using var file = File.OpenRead(Path);
        Verify(SHA256.HashData(file));
        var start = new ProcessStartInfo(Path) { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory };
        start.ArgumentList.Add("/NORESTART");
        start.ArgumentList.Add("/WAITFOREXIT=1");
        // Bản chạy từ thư mục nguồn chưa cài đặt. Cho người dùng chọn thư mục trong trình cài.
        var root = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(System.IO.Path.DirectorySeparatorChar))!;
        if (File.Exists(System.IO.Path.Combine(root.FullName, "chay_hub.pyw")) &&
            Directory.Exists(System.IO.Path.Combine(root.FullName, "uninstall")))
        {
            start.ArgumentList.Add("/SILENT");
            start.ArgumentList.Add("/DIR=" + root.FullName);
        }
        Process.Start(start)?.Dispose();
    }
}
