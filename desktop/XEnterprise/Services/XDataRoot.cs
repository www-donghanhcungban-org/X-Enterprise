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
    /// <summary>Adopt là dùng nguyên thư mục đang có hồ sơ. InRepo là nằm trong một kho mã Git.</summary>
    internal sealed record Selection(string Path, string ParentId, string? ExistingId, Location? Previous, long FreeBytes, bool Adopt = false, bool InRepo = false);
    static readonly JsonSerializerOptions ReadOptions = new() { AllowDuplicateProperties = false };
    internal sealed record Entry(string Name, bool Folder, string Identity);
    internal const string RootName = "x-workspaces";
    // Kho tạo trước khi đổi tên vẫn nằm trong thư mục tên này.
    const string OldName = "X-Data";
    static bool IsRootName(string? name) => RootName.Equals(name, StringComparison.OrdinalIgnoreCase) || OldName.Equals(name, StringComparison.OrdinalIgnoreCase);
    static readonly string[] Areas = ["Projects", "Office", "Library", "Exports"];
    // Thư mục đã có từ trước có thể viết thường (projects, office). Windows coi là cùng một tên.
    static bool IsArea(string name) => Areas.Contains(name, StringComparer.OrdinalIgnoreCase);
    readonly string config = Path.Combine(profile, "xdata-location.json");
    internal bool Configured => Exists(config);
    static bool Exists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }
    static IOException Blocked() => new("Không xác minh được vị trí x-workspaces. Hãy kiểm tra ổ đĩa và quyền truy cập.");

    internal static string Target(string selected)
    {
        if (string.IsNullOrEmpty(selected) || !Path.IsPathFullyQualified(selected)) throw Blocked();
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(selected));
        return IsRootName(Path.GetFileName(path)) ? path : Path.Combine(path, RootName);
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

    // Gọi thẳng Windows thì đường dẫn từ 260 ký tự bị từ chối, trừ khi tệp chạy khai nhận đường dẫn dài.
    // Tiền tố này bỏ giới hạn đó và tắt việc Windows tự sửa đường dẫn. Chỉ gọi sau khi đã kiểm từng tên.
    static string Long(string path) => path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1..3] == @":\"
        ? @"\\?\" + path : throw Blocked();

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
            held.Push(Check(path, folder, access, out var id));
            return id;
        }

        static SafeFileHandle Check(string path, bool folder, uint access, out string id)
        {
            // Thư mục vẫn cho ghi để thêm được tệp khác vào trong.
            var share = folder ? FileShare.Read | FileShare.Write : FileShare.Read;
            // OPEN_EXISTING, BACKUP_SEMANTICS | OPEN_REPARSE_POINT
            var handle = CreateFileW(Long(path), access, share, 0, 3, 0x02200000, 0);
            if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info)
                || info.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || info.Attributes.HasFlag(FileAttributes.Directory) != folder
                || (!folder && info.Links != 1))
            {
                handle.Dispose();
                throw Blocked();
            }
            id = Id(info);
            return handle;
        }

        public SafeFileHandle Last => held.Peek();

        /// <summary>Định danh của một mục, null khi mục không được hiện.</summary>
        public static string? Peek(string path, bool folder)
        {
            // Chỉ liệt kê, không giữ: tệp đang mở ở chương trình khác vẫn phải hiện.
            try
            {
                using var handle = Check(path, folder, 0x80, out var id);
                return id;
            }
            catch (IOException) { return null; }
        }

        public void Dispose()
        {
            while (held.TryPop(out var file)) file.Dispose();
        }
    }

    internal static bool Valid(string name) => name.Length > 0 && name[^1] is not (' ' or '.')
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
        string target = Target(selected);
        // Nối lại kho cũ bằng thư mục cha thì tìm đúng tên cũ của nó.
        if (expected is not null && !Exists(target) && Path.GetDirectoryName(target) is { } parent && Exists(Path.Combine(parent, OldName)))
            target = Path.Combine(parent, OldName);
        return Inspect(chain, target, expected);
    }

    Selection Inspect(Chain chain, string target, Location? expected)
    {
        if (Target(target) != target || (expected is null ? Configured : Load() != expected)) throw Blocked();
        // Kho mới luôn mang tên mới. Tên cũ chỉ để mở kho đã đăng ký.
        if (expected is null && !RootName.Equals(Path.GetFileName(target), StringComparison.OrdinalIgnoreCase)) throw Blocked();
        var parentId = chain.Enter(Path.GetDirectoryName(target) ?? throw Blocked());
        bool repo = false;
        for (var parent = Directory.GetParent(target); parent != null; parent = parent.Parent)
        {
            if (IsRootName(parent.Name)
                || parent.FullName.Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase))
                throw Blocked();
            repo |= Exists(Path.Combine(parent.FullName, ".git"));
        }
        string? existing = Exists(target) ? chain.Descend(Path.GetFileName(target)) : null;
        if (expected is not null && existing != expected.Identity) throw Blocked();
        bool adopt = expected is null && existing is not null
            && (Chain.Peek(Path.Combine(target, "Projects"), true) ?? Chain.Peek(Path.Combine(target, "Office"), true)) is not null;
        // Không tạo kho mới trong kho mã. Thư mục hồ sơ đã nằm sẵn ở đó thì dùng được, hub sẽ từ chối đọc kho mã ấy (ADR-0013).
        if (repo && !adopt && expected is null) throw Blocked();
        if (existing is not null && !adopt && expected is null && Directory.EnumerateFileSystemEntries(target).Any())
            throw new IOException("Cần một thư mục x-workspaces trống, hoặc đã có projects hay office.");
        return new(target, parentId, existing, expected, new DriveInfo(target[..3]).AvailableFreeSpace, adopt, repo);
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
                if (!CreateDirectoryW(Long(target), 0)) throw Blocked();
                identity = chain.Descend(Path.GetFileName(target));
            }
            location = new Location(target, identity, Guid.NewGuid());
            string[] wanted = [.. Areas.Concat(["Models", "Knowledge", "Temp", "Backups"]).Select(name => Path.Combine(target, name))];
            string[] missing = current.Adopt ? [.. wanted.Where(path => !Exists(path))] : wanted;
            // Mục đang có phải là thư mục thật. Kiểm hết rồi mới tạo thêm.
            if (wanted.Except(missing).Any(path => Chain.Peek(path, true) is null)) throw Blocked();
            foreach (string path in missing)
                if (!CreateDirectoryW(Long(path), 0)) throw Blocked();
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

    const FileAttributes Unlisted = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint;

    internal Entry[] List(Location expected, IReadOnlyList<string> parts) => Browse(expected, parts).Entries;

    /// <summary>Danh sách cùng thư mục đã xác minh trong một lượt giữ. Ở gốc kho thì không có thư mục để chọn.</summary>
    internal (FolderRef? Folder, Entry[] Entries) Browse(Location expected, IReadOnlyList<string> parts)
    {
        if (Load() != expected) throw Blocked();
        using var chain = new Chain();
        if (chain.Enter(expected.Path) != expected.Identity) throw Blocked();
        if (parts.Count != 0 && !IsArea(parts[0])) throw Blocked();
        string id = expected.Identity;
        foreach (var part in parts) id = chain.Descend(part);
        var entries = new DirectoryInfo(chain.Current).EnumerateFileSystemInfos()
            .Where(i => parts.Count != 0 || (i is DirectoryInfo && IsArea(i.Name)))
            .Where(i => Valid(i.Name) && (i.Attributes & Unlisted) == 0)
            .Select(i => Chain.Peek(i.FullName, i is DirectoryInfo) is { } own ? new Entry(i.Name, i is DirectoryInfo, own) : null).OfType<Entry>()
            .OrderByDescending(i => i.Folder).ThenBy(i => i.Name).ToArray();
        if (Load() != expected) throw Blocked();
        return (parts.Count == 0 ? null : new(expected, [.. parts], id), entries);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Found
    {
        public FileAttributes Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint High, Low, Reserved0, Reserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Short;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern nint FindFirstFileW(string path, out Found found);

    [DllImport("kernel32.dll")]
    static extern bool FindClose(nint search);

    // Hỏi đúng một tên trong thư mục, vẫn cần quyền xem danh sách như khi liệt kê.
    // So đúng chữ hoa thường và tên dài: Windows coi tên ngắn kiểu cũ là cùng một mục, danh sách thì không có tên đó.
    static bool Listed(string folder, string name, bool directory, StringComparison how = StringComparison.Ordinal)
    {
        if (!Valid(name)) return false;
        nint search = FindFirstFileW(Long(Path.Combine(folder, name)), out var found);
        if (search == -1) return false;
        FindClose(search);
        return found.Name.Equals(name, how) && (found.Attributes & Unlisted) == 0
            && found.Attributes.HasFlag(FileAttributes.Directory) == directory;
    }

    /// <summary>Mục này có trong danh sách của thư mục cha hay không. Đi thẳng từng cấp, cùng điều kiện với Browse.</summary>
    internal bool Contains(Location expected, IReadOnlyList<string> parts, bool directory)
    {
        if (Load() != expected) throw Blocked();
        using var chain = new Chain();
        if (chain.Enter(expected.Path) != expected.Identity) throw Blocked();
        bool found = parts.Count > 0 && IsArea(parts[0]);
        for (int n = 0; found && n < parts.Count; n++)
        {
            bool last = n == parts.Count - 1, folder = !last || directory;
            // Trợ lý hồ sơ luôn gọi Projects, kể cả khi thư mục đang tên projects.
            found = Listed(chain.Current, parts[n], folder, n == 0 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            if (!found) break;
            if (last) found = Chain.Peek(Path.Combine(chain.Current, parts[n]), folder) is not null;
            else chain.Descend(parts[n]);
        }
        if (Load() != expected) throw Blocked();
        return found;
    }
}
