using System.IO.Enumeration;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace XEnterprise.Services;

public sealed partial class LocalFiles
{
    /// <summary>Tìm theo tên trong cả cây thư mục, không phân biệt dấu. Kết quả ra dần từng đợt để hiện ngay.</summary>
    public async IAsyncEnumerable<IReadOnlyList<FileItem>> FindAsync(string folder, string name, bool hidden,
        [EnumeratorCancellation] CancellationToken cancel)
    {
        var found = Channel.CreateUnbounded<FileItem>(new() { SingleReader = true, SingleWriter = true });
        _ = Task.Run(() => Walk(folder, Vietnamese.Fold(name), hidden, found.Writer, cancel), CancellationToken.None);
        while (await found.Reader.WaitToReadAsync(cancel))
        {
            var batch = new List<FileItem>();
            while (found.Reader.TryRead(out var item)) batch.Add(item);
            yield return batch;
            // Kết quả đầu hiện ngay; sau đó vẽ lại nhiều nhất tám lần mỗi giây.
            await Task.Delay(120, cancel);
        }
    }

    static void Walk(string folder, string wanted, bool hidden, ChannelWriter<FileItem> found, CancellationToken cancel)
    {
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = hidden ? 0 : FileAttributes.Hidden | FileAttributes.System,
            };
            var rows = new FileSystemEnumerable<FileItem>(folder, (ref FileSystemEntry entry) => Row(ref entry, folder), options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                {
                    cancel.ThrowIfCancellationRequested();
                    return Vietnamese.Fold(entry.FileName.ToString()).Contains(wanted, StringComparison.Ordinal);
                },
                // Lối tắt thư mục có thể trỏ ngược lên trên và lặp mãi. Thư mục OneDrive cũng mang cờ này nhưng không có đích.
                ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                    (entry.Attributes & FileAttributes.ReparsePoint) == 0 || entry.ToFileSystemInfo().LinkTarget is null,
            };
            foreach (var item in rows.Take(IFiles.MostFound)) found.TryWrite(item);
            found.Complete();
        }
        catch (OperationCanceledException) { found.Complete(); }
        catch (Exception ex) when (Expected(ex)) { found.Complete(new FileProblem(Explain(ex, folder))); }
        catch (Exception ex) { found.Complete(ex); }
    }

    static FileItem Row(ref FileSystemEntry entry, string root)
    {
        string name = entry.FileName.ToString(), place = Path.GetRelativePath(root, entry.Directory.ToString());
        var (kind, type) = entry.IsDirectory ? (FileKind.Folder, "Thư mục") : FileText.Describe(name);
        return new FileItem(name, entry.ToFullPath(), kind, type, entry.IsDirectory ? null : entry.Length, entry.LastWriteTimeUtc.LocalDateTime,
            (entry.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0, place == "." ? "" : place);
    }

    /// <summary>Đếm mọi thứ bên trong một thư mục. Mục không có quyền xem thì bỏ qua.</summary>
    public Task<FolderSize> MeasureAsync(string folder, CancellationToken cancel) => Task.Run(() =>
    {
        int files = 0, folders = 0;
        long bytes = 0;
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
            var sizes = new FileSystemEnumerable<long>(folder, (ref FileSystemEntry entry) => entry.IsDirectory ? -1 : entry.Length, options)
            {
                ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                    (entry.Attributes & FileAttributes.ReparsePoint) == 0 || entry.ToFileSystemInfo().LinkTarget is null,
            };
            foreach (long size in sizes)
            {
                cancel.ThrowIfCancellationRequested();
                if (size < 0) folders++;
                else { files++; bytes += size; }
            }
        }
        catch (Exception ex) when (Expected(ex)) { throw new FileProblem(Explain(ex, folder)); }
        return new FolderSize(files, folders, bytes);
    }, cancel);
}
