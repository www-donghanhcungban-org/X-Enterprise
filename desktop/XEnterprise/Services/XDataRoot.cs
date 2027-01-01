using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace XEnterprise.Services;

// Local, single-owner preview. A path alone never identifies an existing vault.
internal sealed partial class XDataRoot(string profile)
{
    // Hồ sơ Windows của người dùng. Không chuyển theo thư mục dữ liệu thử.
    internal static XDataRoot ForUser() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "X-Enterprise", "XData"));

    internal sealed record Location(string Path, string Identity, Guid Id,
        [property: JsonRequired] int Generation = 1, int Schema = 1);
    internal sealed record Selection(string Path, string ParentId, string? ExistingId, Location? Previous, long FreeBytes);
    static readonly JsonSerializerOptions ReadOptions = new() { AllowDuplicateProperties = false };
    internal sealed record Entry(string Name, bool Folder);
    static readonly string[] Areas = ["Projects", "Office", "Library", "Exports"];
    readonly string config = Path.Combine(profile, "xdata-location.json");
    internal bool Configured => Exists(config);
    static bool Exists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }
    static IOException Blocked() => new("Không xác minh được vị trí X-Data. Hãy kiểm tra ổ đĩa và quyền truy cập.");

    internal static string Target(string selected)
    {
        if (string.IsNullOrEmpty(selected) || !Path.IsPathFullyQualified(selected)) throw Blocked();
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(selected));
        return Path.GetFileName(path).Equals("X-Data", StringComparison.OrdinalIgnoreCase)
            ? path : Path.Combine(path, "X-Data");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, nint security,
        uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle, out Info info);

    [StructLayout(LayoutKind.Sequential)]
    struct Info
    {
        public FileAttributes Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint Volume, High, Low, Links, IdHigh, IdLow;
    }

    static string Id(Info info) => $"{info.Volume:X8}-{info.IdHigh:X8}{info.IdLow:X8}";

    // Pin each ancestor, including the drive root, until enumeration finishes.
    sealed class Chain : IDisposable
    {
        readonly Stack<SafeFileHandle> held = new();
        public string Current { get; private set; } = "";

        public string Enter(string path)
        {
            if (!OperatingSystem.IsWindows() || path.Length < 3 || !char.IsAsciiLetter(path[0])
                || path[1..3] != @":\" || Path.GetFullPath(path) != path) throw Blocked();
            var drive = new DriveInfo(path[..3]);
            if (drive.DriveType != DriveType.Fixed || drive.DriveFormat != "NTFS") throw Blocked();
            Current = path[..3];
            var id = Pin(Current, true);
            if (path.Length > 3)
                foreach (var name in path[3..].Split('\\')) id = Descend(name);
            return id;
        }

        public string Descend(string name)
        {
            if (!Valid(name)) throw Blocked();
            Current = Path.Combine(Current, name);
            return Pin(Current, true);
        }

        // Handle chỉ đọc thuộc tính không được Windows xét share mode. Phải xin thêm quyền đọc tệp (0x1)
        // hoặc duyệt thư mục (0x20) thì tệp mới không bị ghi, đổi tên hay thay, và thư mục không bị dời đi.
        public string Pin(string path, bool folder, uint access = 0x80) => Open(path, folder, access | (folder ? 0x20u : 0x1u));

        // Chỉ hỏi định danh, không giữ: tệp đang mở ghi ở chương trình khác vẫn chọn được.
        // Đọc, chép, chuyển và xóa tự giữ tệp rồi đối chiếu lại định danh này.
        public string Identify(string path) => Open(path, false, 0x80);

        string Open(string path, bool folder, uint access)
        {
            // Thư mục vẫn cho ghi để thêm được tệp khác vào trong.
            var share = folder ? FileShare.Read | FileShare.Write : FileShare.Read;
            // OPEN_EXISTING, BACKUP_SEMANTICS | OPEN_REPARSE_POINT
            var handle = CreateFileW(path, access, share, 0, 3, 0x02200000, 0);
            held.Push(handle);
            if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info)
                || info.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || info.Attributes.HasFlag(FileAttributes.Directory) != folder
                || (!folder && info.Links != 1)) throw Blocked();
            return Id(info);
        }

        public SafeFileHandle Last => held.Peek();

        public bool Accessible(FileSystemInfo item)
        {
            // Chỉ liệt kê, không giữ: tệp đang mở ở chương trình khác vẫn phải hiện.
            try { Open(item.FullName, item is DirectoryInfo, 0x80); return true; }
            catch (IOException) { return false; }
            finally { held.Pop().Dispose(); }
        }

        public void Dispose()
        {
            while (held.TryPop(out var file)) file.Dispose();
        }
    }

    internal static bool Valid(string name) =>name.Length > 0 && name[^1] is not (' ' or '.')
        && !System.Text.RegularExpressions.Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³]) *(\.|$)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
        && !name.EndsWith(".url", StringComparison.OrdinalIgnoreCase);

    internal Location Load()
    {
        try
        {
            var item = new FileInfo(config);
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint) || item.Length is <= 0 or > 65536) throw Blocked();
            var location = JsonSerializer.Deserialize<Location>(File.ReadAllBytes(config), ReadOptions);
            if (location is null || string.IsNullOrEmpty(location.Path) || location.Id == Guid.Empty
                || location.Generation < 1 || location.Schema != 1 || Target(location.Path) != location.Path
                || string.IsNullOrEmpty(location.Identity)
                || !System.Text.RegularExpressions.Regex.IsMatch(location.Identity, @"\A[A-F0-9]{8}-[A-F0-9]{16}\z"))
                throw Blocked();
            return location;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or NotSupportedException) { throw Blocked(); }
    }

    internal Selection Preview(string selected, Location? expected = null)
    {
        using var chain = new Chain();
        return Inspect(chain, Target(selected), expected);
    }

    Selection Inspect(Chain chain, string target, Location? expected)
    {
        if (Target(target) != target || (expected is null ? Configured : Load() != expected)) throw Blocked();
        var parentId = chain.Enter(Path.GetDirectoryName(target) ?? throw Blocked());
        for (var parent = Directory.GetParent(target); parent != null; parent = parent.Parent)
            if (parent.Name.Equals("X-Data", StringComparison.OrdinalIgnoreCase)
                || Exists(Path.Combine(parent.FullName, ".git"))
                || parent.FullName.Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase))
                throw Blocked();
        string? existing = Exists(target) ? chain.Descend(Path.GetFileName(target)) : null;
        if (expected is not null && existing != expected.Identity) throw Blocked();
        if (existing is not null && Directory.EnumerateFileSystemEntries(target).Any() && expected is null)
            throw new IOException("Cần một thư mục X-Data trống.");
        return new(target, parentId, existing, expected, new DriveInfo(target[..3]).AvailableFreeSpace);
    }

    internal Location Create(string target)
    {
        if (Target(target) != target || Configured) throw Blocked();
        return Confirm(Preview(target));
    }

    internal Location Confirm(Selection selection)
    {
        Directory.CreateDirectory(profile);
        using var writer = File.Open(config + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        using var chain = new Chain();
        string target = selection.Path;
        var current = Inspect(chain, target, selection.Previous);
        if (current.ParentId != selection.ParentId || current.ExistingId != selection.ExistingId) throw Blocked();
        Location location;
        if (selection.Previous is { } old)
        {
            if (target == old.Path) return old;
            if (old.Generation == int.MaxValue) throw Blocked();
            location = old with { Path = target, Generation = old.Generation + 1 };
        }
        else
        {
            if (current.FreeBytes == 0) throw Blocked();
            string? identity = current.ExistingId;
            if (identity is null)
            {
                if (!CreateDirectoryW(target, 0)) throw Blocked();
                identity = chain.Descend(Path.GetFileName(target));
            }
            location = new Location(target, identity, Guid.NewGuid());
            foreach (var name in Areas.Concat(["Models", "Knowledge", "Temp", "Backups"]))
                if (!CreateDirectoryW(Path.Combine(target, name), 0)) throw Blocked();
        }
        string temp = config + "." + Guid.NewGuid().ToString("N");
        using (var output = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(output, location);
            output.Flush(true);
        }
        if (selection.Previous is { } previous)
        {
            if (Load() != previous) throw Blocked();
            File.Replace(temp, config, null);
        }
        else File.Move(temp, config);
        return location;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateDirectoryW(string path, nint security);

    internal Entry[] List(Location expected, IReadOnlyList<string> parts)
    {
        if (Load() != expected) throw Blocked();
        using var chain = new Chain();
        if (chain.Enter(expected.Path) != expected.Identity) throw Blocked();
        if (parts.Count != 0 && !Areas.Contains(parts[0], StringComparer.Ordinal)) throw Blocked();
        foreach (var part in parts) chain.Descend(part);
        var entries = new DirectoryInfo(chain.Current).EnumerateFileSystemInfos()
            .Where(i => parts.Count != 0 || (i is DirectoryInfo && Areas.Contains(i.Name)))
            .Where(i => Valid(i.Name) && (i.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) == 0)
            .Where(chain.Accessible).Select(i => new Entry(i.Name, i is DirectoryInfo))
            .OrderByDescending(i => i.Folder).ThenBy(i => i.Name).ToArray();
        if (Load() != expected) throw Blocked();
        return entries;
    }
}
