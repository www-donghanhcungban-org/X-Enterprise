using System.Runtime.CompilerServices;
using Avalonia.Media.Imaging;

namespace XEnterprise.Services;

// Only virtual names leave this service. A changed vault requires a new session.
internal sealed class VaultBrowser(XDataRoot store) : IFiles
{
    internal const string Name = XDataRoot.RootName;
    readonly object sync = new();
    XDataRoot.Location? location;
    static FileProblem Unavailable() => new("Không thể truy cập mục này. Hãy kiểm tra x-workspaces trong Cài đặt.");
    static FileProblem Unsupported() => new("Thao tác này chưa được hỗ trợ trong x-workspaces.");

    public static VaultBrowser Create() => new(new XDataRoot(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "X-Enterprise", "XData")));

    T Guard<T>(Func<XDataRoot.Location, T> work)
    {
        try
        {
            XDataRoot.Location current;
            lock (sync) current = location ??= store.Load();
            if (current != store.Load()) throw Unavailable();
            var result = work(current);
            if (current != store.Load()) throw Unavailable();
            return result;
        }
        catch (IOException ex) when (XDataRoot.IsTaken(ex))
        { throw new FileProblem("Đã có mục trùng tên trong thư mục này. Hãy chọn tên khác."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { throw Unavailable(); }
    }

    internal static bool IsVirtual(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 32767) return false;
        try { return Parts(path).Length > 0; }
        catch (FileProblem) { return false; }
    }

    /// <summary>Tab và ghim lưu trước khi đổi tên kho vẫn mở được.</summary>
    internal static string Renamed(string path) => path.StartsWith(@"X-Data\", StringComparison.Ordinal) ? Name + path[6..] : path;

    /// <summary>Thư mục này hoặc nằm trong nó. So theo từng tên, không so tiền tố chữ.</summary>
    internal static bool IsIn(string path, string folder) => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
        && (path.Length == folder.Length || path[folder.Length] == '\\');

    static string[] Parts(string path)
    {
        if (path == "") return [];
        string[] parts = path.Split('\\');
        if (parts.Length < 2 || parts[0] != Name || parts.Any(p => p.Length == 0 || p is "." or ".." ||
            p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) throw Unavailable();
        return parts[1..];
    }

    IReadOnlyList<FileItem> List(XDataRoot.Location root, string path)
    {
        var entries = store.List(root, Parts(path));
        return entries.Select(entry =>
        {
            var (kind, type) = entry.Folder ? (FileKind.Folder, "Thư mục") : FileText.Describe(entry.Name);
            return new FileItem(entry.Name, (path == "" ? Name : path) + "\\" + entry.Name,
                kind, type, null, null, false);
        }).ToArray();
    }

    public IReadOnlyList<FileItem> Drives() => Guard(root => List(root, ""));
    public Task<IReadOnlyList<FileItem>> ListAsync(string folder, CancellationToken cancel) =>
        Task.Run(() => Guard(root => List(root, folder)), cancel);

    public async IAsyncEnumerable<IReadOnlyList<FileItem>> FindAsync(string folder, string name, bool hidden,
        [EnumeratorCancellation] CancellationToken cancel)
    {
        var queue = new Queue<string>();
        queue.Enqueue(folder);
        string wanted = Vietnamese.Fold(name);
        int count = 0, unread = 0;
        while (queue.TryDequeue(out var path))
        {
            IReadOnlyList<FileItem> items;
            try { items = await ListAsync(path, cancel); }
            catch (FileProblem) when (path != folder)
            {
                // Chỉ thư mục này không đọc được thì bỏ qua. Kho đổi hoặc mất thì lượt đọc gốc này ném lỗi và dừng hẳn.
                await ListAsync("", cancel);
                unread++;
                continue;
            }
            cancel.ThrowIfCancellationRequested();
            foreach (var child in items.Where(i => i.IsFolder)) queue.Enqueue(child.Path);
            var batch = items.Where(i => Vietnamese.Fold(i.Name).Contains(wanted, StringComparison.Ordinal))
                .Take(IFiles.MostFound - count).Select(i => i with { Place = path }).ToArray();
            if (batch.Length > 0) yield return batch;
            count += batch.Length;
            if (count >= IFiles.MostFound) yield break;
        }
        if (unread > 0) throw new PartlySearched(unread);
    }

    bool Exists(string path, bool directory)
    {
        if (path == "") return directory;
        try { return Guard(root => store.Contains(root, Parts(path), directory)); }
        catch (FileProblem) { return false; }
    }

    public bool FolderExists(string path) => Exists(path, true);
    public bool FileExists(string path) => Exists(path, false);
    public Task<Preview> PreviewAsync(FileItem item, CancellationToken cancel) =>
        Task.Run(() => Guard(root =>
        {
            if (Path.GetExtension(item.Name).ToLowerInvariant() is not (".txt" or ".md" or ".csv"))
                return new Preview(Note: "Chưa hỗ trợ xem trước định dạng này trong x-workspaces.");
            var parent = Path.GetDirectoryName(item.Path) ?? throw Unavailable();
            var file = store.SelectFile(store.SelectFolder(root, Parts(parent)), item.Name);
            var (head, cut) = store.ReadHead(file, PreviewText.MostBytes);
            cancel.ThrowIfCancellationRequested();
            return PreviewText.Read(head, cut) switch
            {
                null => new Preview(Note: "Nội dung tệp này không phải văn bản."),
                "" => new Preview(Note: "Tệp này trống."),
                var text => new Preview(Text: text),
            };
        }), cancel);
    public Task<Bitmap?> ThumbAsync(FileItem item, CancellationToken cancel) => Task.FromResult<Bitmap?>(null);
    public Task<FolderSize> MeasureAsync(string folder, CancellationToken cancel) => Task.FromException<FolderSize>(Unsupported());
    public void Open(string path) => throw Unsupported();
    public string CreateFolder(string parent) => throw Unsupported();
    public bool HasBin(string path) => false;
    public Task<bool> RecycleAsync(IReadOnlyList<string> paths, nint owner) => throw Unsupported();
    public string Rename(string path, string name) => Guard(root =>
    {
        string parent = Path.GetDirectoryName(path) ?? throw Unavailable();
        var folder = store.SelectFolder(root, Parts(parent));
        store.Move(store.SelectFile(folder, Path.GetFileName(path)), folder, name);
        return Path.Combine(parent, name);
    });
    public Task<bool> TransferAsync(IReadOnlyList<string> paths, string folder, bool move, nint owner)
    {
        if (paths.Count != 1) throw Unsupported();
        return Task.Run(() => Guard(root =>
        {
            var parent = Path.GetDirectoryName(paths[0]) ?? throw Unavailable();
            var name = Path.GetFileName(paths[0]);
            var source = store.SelectFile(store.SelectFolder(root, Parts(parent)), name);
            var target = store.SelectFolder(root, Parts(folder));
            if (move) store.Move(source, target, name);
            else store.Copy(source, target, name);
            return true;
        }));
    }
}
