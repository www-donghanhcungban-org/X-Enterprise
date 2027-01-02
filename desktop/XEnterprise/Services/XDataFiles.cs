using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;

namespace XEnterprise.Services;

internal sealed partial class XDataRoot
{
    internal sealed record FolderRef(Location Root, string[] Parts, string Identity);
    internal sealed record FileRef(FolderRef Parent, string Name, string Identity);

    static string EnterArea(Chain chain, Location root, string[] parts)
    {
        if (chain.Enter(root.Path) != root.Identity || parts.Length == 0 ||
            !IsArea(parts[0])) throw Blocked();
        string id = root.Identity;
        foreach (string part in parts) id = chain.Descend(part);
        return id;
    }

    internal FolderRef SelectFolder(Location root, params string[] parts)
    {
        using var chain = new Chain();
        string[] copy = [.. parts];
        var id = EnterArea(chain, root, copy);
        if (Load() != root) throw Blocked();
        return new(root, copy, id);
    }

    void Hold(Chain chain, FolderRef folder)
    {
        chain.Pin(config, false);
        if (Load() != folder.Root || EnterArea(chain, folder.Root, [.. folder.Parts]) != folder.Identity)
            throw Blocked();
    }

    static string Child(Chain chain, string name) =>
        Valid(name) ? Path.Combine(chain.Current, name) : throw Blocked();

    internal FileRef SelectFile(FolderRef folder, string name)
    {
        using var chain = new Chain();
        Hold(chain, folder);
        return new(folder, name, chain.Identify(Child(chain, name)));
    }

    SafeFileHandle OpenChecked(Chain chain, FileRef file, uint access)
    {
        Hold(chain, file.Parent);
        if ((access & 0x10000) != 0) LocalFiles.Writable(Child(chain, file.Name));
        if (chain.Pin(Child(chain, file.Name), false, access | 0x80) != file.Identity) throw Blocked();
        return chain.Last;
    }

    internal byte[] Read(FileRef file, int limit)
    {
        using var chain = new Chain();
        using var input = new FileStream(OpenChecked(chain, file, 0x80000000), FileAccess.Read);
        if (input.Length > limit) throw Blocked();
        var bytes = new byte[input.Length];
        input.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Phần đầu của tệp. Cut là tệp còn dài hơn phần đã đọc.</summary>
    internal (byte[] Head, bool Cut) ReadHead(FileRef file, int most)
    {
        using var chain = new Chain();
        using var input = new FileStream(OpenChecked(chain, file, 0x80000000), FileAccess.Read);
        var head = new byte[Math.Min(input.Length, most)];
        input.ReadExactly(head);
        return (head, input.Length > most);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, byte[] data, uint length);

    // FILE_DISPOSITION_INFO: Windows xóa tệp khi handle cuối đóng.
    static void MarkDelete(SafeFileHandle file, bool delete)
    {
        if (!SetFileInformationByHandle(file, 4, [delete ? (byte)1 : (byte)0, 0, 0, 0], 4)) throw Blocked();
    }

    internal static bool IsTaken(Exception e) => e is IOException && (e.HResult & 0xFFFF) is 80 or 183;

    // FILE_RENAME_INFO with ReplaceIfExists = FALSE. Keep the destination parent pinned.
    static void RenameHandle(SafeFileHandle file, string target)
    {
        var name = Encoding.Unicode.GetBytes(Long(target));
        int lengthOffset = 2 * IntPtr.Size;
        var data = new byte[lengthOffset + 4 + name.Length + 2];
        BitConverter.GetBytes(name.Length).CopyTo(data, lengthOffset);
        name.CopyTo(data, lengthOffset + 4);
        if (SetFileInformationByHandle(file, 3, data, (uint)data.Length)) return;
        // ERROR_FILE_EXISTS, ERROR_ALREADY_EXISTS
        int error = Marshal.GetLastPInvokeError();
        throw error is 80 or 183 ? new IOException("Đã có mục trùng tên.", unchecked((int)0x80070000) | error) : Blocked();
    }

    // Trả định danh của tệp vừa tạo, lấy từ chính handle đã ghi.
    string Publish(FolderRef folder, string name, Action<Stream> write)
    {
        using var chain = new Chain();
        Hold(chain, folder);
        string target = Child(chain, name);
        LocalFiles.Writable(target);
        var temp = Path.Combine(chain.Current, "." + Guid.NewGuid().ToString("N"));
        using var handle = CreateFileW(Long(temp), 0x40010000, FileShare.None, 0, 1, 0x00200000, 0);
        if (handle.IsInvalid) throw Blocked();
        using var output = new FileStream(handle, FileAccess.Write);
        try
        {
            // Ứng dụng bị tắt giữa chừng thì tệp dở tự mất.
            MarkDelete(handle, true);
            write(output);
            output.Flush(true);
            if (!GetFileInformationByHandle(handle, out var info)) throw Blocked();
            MarkDelete(handle, false);
            RenameHandle(handle, target);
            return Id(info);
        }
        catch
        {
            MarkDelete(handle, true);
            throw;
        }
    }

    internal void CreateFile(FolderRef folder, string name, byte[] bytes) =>
        Publish(folder, name, output => output.Write(bytes));

    /// <summary>Lưu một bài: tệp bài đứng cuối, trước nó là ảnh. Ảnh trùng tên với tệp đã có thì nhận tên còn trống
    /// và tệp bài trỏ theo. Tệp bài trùng tên thì từ chối như Import.</summary>
    internal string? ImportLesson(FolderRef folder, IReadOnlyList<string> sources, IReadOnlyList<string> names)
    {
        var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string[] final = [.. names];
        using (var chain = new Chain())
        {
            Hold(chain, folder);
            bool Taken(string name) => Exists(Child(chain, name));
            if (Taken(names[^1])) return names[^1];
            // Tên của mọi tệp trong bài cũng tính là đã dùng, để hai ảnh không nhận cùng một tên.
            var used = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            int number = 1;
            for (int i = 0; i < final.Length - 1; i++)
            {
                if (!Taken(names[i])) continue;
                string ending = Path.GetExtension(names[i]), name;
                do name = "anh-" + number++ + ending;
                while (used.Contains(name) || Taken(name));
                used.Add(name);
                renamed[names[i]] = final[i] = name;
            }
        }
        return Import(folder, sources, final, renamed.Count == 0 ? null : LessonFile.WithPictures(sources[^1], renamed));
    }

    // Chép tệp của ứng dụng vào kho, theo đúng thứ tự đưa vào. Không ghi đè: trả tên đã có.
    // Lỗi giữa chừng thì bỏ những tệp vừa ghi. Có last thì tệp cuối mang nội dung đó thay cho nội dung nguồn.
    internal string? Import(FolderRef folder, IReadOnlyList<string> sources, IReadOnlyList<string>? names = null, byte[]? last = null)
    {
        names ??= [.. sources.Select(source => Path.GetFileName(source))];
        var inputs = new List<Stream>();
        var made = new List<FileRef>();
        try
        {
            for (int i = 0; i < sources.Count; i++)
                inputs.Add(last is not null && i == sources.Count - 1 ? new MemoryStream(last) : new FileStream(sources[i], FileMode.Open, FileAccess.Read, FileShare.Read));
            using (var chain = new Chain())
            {
                Hold(chain, folder);
                foreach (string name in names)
                    if (Exists(Child(chain, name))) return name;
            }
            for (int i = 0; i < sources.Count; i++)
            {
                string name = names[i];
                made.Add(new(folder, name, Publish(folder, name, output => inputs[i].CopyTo(output))));
            }
            return null;
        }
        catch
        {
            foreach (var file in made)
                try { Delete(file); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
        finally { foreach (var input in inputs) input.Dispose(); }
    }

    internal void Copy(FileRef file, FolderRef folder, string name)
    {
        using var chain = new Chain();
        using var input = new FileStream(OpenChecked(chain, file, 0x80000000), FileAccess.Read);
        Publish(folder, name, output => input.CopyTo(output));
    }

    internal void Move(FileRef file, FolderRef folder, string name)
    {
        using var source = new Chain();
        using var destination = new Chain();
        var handle = OpenChecked(source, file, 0x10000);
        Hold(destination, folder);
        LocalFiles.Writable(Child(destination, name));
        RenameHandle(handle, Child(destination, name));
    }

    internal void Delete(FileRef file)
    {
        using var chain = new Chain();
        MarkDelete(OpenChecked(chain, file, 0x10000), true);
    }
}
