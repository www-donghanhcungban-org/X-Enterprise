using Avalonia.Controls;
using XEnterprise.Services;

namespace XEnterprise.Views;

// Khi đã có kho X-Data, tệp đưa vào ứng dụng chỉ lấy từ kho. Chương trình ngoài nhận bản sao riêng, không nhận đường dẫn kho.
internal static class VaultPick
{
    const int Limit = 64 * 1024 * 1024;

    internal static string Staging => Path.Combine(Program.DataFolder, "xdata-imports");

    internal static async Task<string?> CopyAsync(Window owner, XDataRoot store, string title, string[] extensions, Action<string> say)
    {
        var picker = new XDataWindow(store) { Title = title, Extensions = extensions };
        if (await picker.ShowDialog<XDataRoot.FileRef?>(owner) is not { } file) return null;
        try { return Stage(store, file, Staging); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            say("Không đọc được tệp trong X-Data. Tệp đã đổi, quá 64 MB hoặc không còn quyền.");
            return null;
        }
    }

    internal static string Stage(XDataRoot store, XDataRoot.FileRef file, string staging)
    {
        var bytes = store.Read(file, Limit);
        Sweep(staging);
        var folder = Directory.CreateDirectory(Path.Combine(staging, Guid.NewGuid().ToString("N"))).FullName;
        var path = Path.Combine(folder, file.Name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    // Bản sao cũ hơn một ngày không còn phiên nào cần.
    static void Sweep(string staging)
    {
        if (!Directory.Exists(staging)) return;
        foreach (var folder in Directory.EnumerateDirectories(staging))
        {
            try
            {
                if (Directory.GetCreationTimeUtc(folder) < DateTime.UtcNow.AddDays(-1)) Directory.Delete(folder, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
