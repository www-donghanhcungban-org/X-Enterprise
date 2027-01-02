using Avalonia.Controls;
using XEnterprise.Services;

namespace XEnterprise.Views;

// Khi đã có kho x-workspaces, tệp đưa vào ứng dụng chỉ lấy từ kho. Chương trình ngoài nhận bản sao riêng, không nhận đường dẫn kho.
internal static class VaultPick
{
    const int Limit = 64 * 1024 * 1024;

    internal static string Staging => StagingOf(Program.DataFolder);
    internal static string StagingOf(string data) => Path.Combine(data, "xdata-imports");

    internal static async Task<string?> CopyAsync(Window owner, XDataRoot store, string title, string[] extensions, Action<string> say)
    {
        var picker = new XDataWindow(store) { Title = title, Extensions = extensions };
        if (await picker.ShowDialog<XDataRoot.FileRef?>(owner) is not { } file) return null;
        try { return Stage(store, file, Staging); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            say("Không đọc được tệp trong x-workspaces. Tệp đã đổi, quá 64 MB hoặc không còn quyền.");
            return null;
        }
    }

    internal static string Stage(XDataRoot store, XDataRoot.FileRef file, string staging)
    {
        var bytes = store.Read(file, Limit);
        Sweep(staging);
        string name = Guid.NewGuid().ToString("N");
        Held.TryAdd(name, true);
        var folder = Directory.CreateDirectory(Path.Combine(staging, name)).FullName;
        var path = Path.Combine(folder, file.Name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    // Bản sao phiên này đã nhận hoặc nháp đã nhắc tới. Trình soạn, nhạc, mẫu giọng và nút Hoàn tác có thể còn dùng, nên giữ tới khi thoát.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Held = new();

    /// <summary>
    /// Xóa bản sao cũ hơn một ngày mà không phiên hay nháp nào còn dùng. Mỗi thư mục dữ liệu chỉ một cửa sổ mở, nên phiên khác không có phần ở đây.
    /// Nháp nằm cạnh thư mục bản sao. Chỉ tìm tên trong chữ của nó, để nháp hỏng được cất lại cũng giữ được ảnh.
    /// </summary>
    internal static void Sweep(string staging)
    {
        try
        {
            if (!Directory.Exists(staging)) return;
            // Nháp chưa đọc được thì chưa biết nó cần gì, nên lượt này không xóa.
            string[] drafts = [.. Directory.EnumerateFiles(Path.GetDirectoryName(staging)!, Storage.Drafts).Select(File.ReadAllText)];
            foreach (var folder in Directory.GetDirectories(staging))
            {
                string name = Path.GetFileName(folder);
                if (drafts.Any(draft => draft.Contains(name, StringComparison.OrdinalIgnoreCase))) Held.TryAdd(name, true);
                if (Held.ContainsKey(name) || Directory.GetCreationTimeUtc(folder) >= DateTime.UtcNow.AddDays(-1)) continue;
                try { Directory.Delete(folder, true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
