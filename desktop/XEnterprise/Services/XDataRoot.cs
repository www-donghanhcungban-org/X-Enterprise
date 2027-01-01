using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace XEnterprise.Services;

// Local, single-owner preview. A path alone never identifies an existing vault.
internal sealed class XDataRoot(string profile)
{
    internal sealed record Location(string Path, string Identity, Guid Id, int Generation = 1);
    internal sealed record Entry(string Name, bool Folder);
    static readonly string[] Areas = ["Projects", "Office", "Library", "Exports"];
    readonly string config = Path.Combine(profile, "xdata-location.json");
    internal bool Configured => Path.Exists(config);
    static IOException Blocked() => new("Không xác minh được vị trí X-Data. Hãy kiểm tra ổ đĩa và quyền truy cập.");

    internal static string Target(string selected)
    {
        if (!Path.IsPathFullyQualified(selected)) throw Blocked();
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

        string Pin(string path, bool folder)
        {
            // OPEN_EXISTING, BACKUP_SEMANTICS | OPEN_REPARSE_POINT
            var handle = CreateFileW(path, 0x80, FileShare.Read, 0, 3, 0x02200000, 0);
            held.Push(handle);
            if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info)
                || info.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || info.Attributes.HasFlag(FileAttributes.Directory) != folder
                || (!folder && info.Links != 1)) throw Blocked();
            return $"{info.Volume:X8}-{info.IdHigh:X8}{info.IdLow:X8}";
        }

        public bool Accessible(FileSystemInfo item)
        {
            try { Pin(item.FullName, item is DirectoryInfo); return true; }
            catch (IOException) { return false; }
            finally { held.Pop().Dispose(); }
        }

        public void Dispose()
        {
            while (held.TryPop(out var file)) file.Dispose();
        }
    }

    static bool Valid(string name) => name.Length > 0 && name[^1] is not (' ' or '.')
        && !System.Text.RegularExpressions.Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³]) *(\.|$)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
        && !name.EndsWith(".url", StringComparison.OrdinalIgnoreCase);

    internal Location Load()
    {
        var location = JsonSerializer.Deserialize<Location>(File.ReadAllText(config));
        if (location is null || string.IsNullOrEmpty(location.Path) || location.Id == Guid.Empty
            || location.Generation != 1 || Target(location.Path) != location.Path) throw Blocked();
        return location;
    }

    internal Location Create(string target)
    {
        if (Target(target) != target) throw Blocked();
        Directory.CreateDirectory(profile);
        using var writer = File.Open(config + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (Configured) throw Blocked();
        using var chain = new Chain();
        chain.Enter(Path.GetDirectoryName(target) ?? throw Blocked());
        for (var parent = Directory.GetParent(target); parent != null; parent = parent.Parent)
            if (parent.Name.Equals("X-Data", StringComparison.OrdinalIgnoreCase)
                || Path.Exists(Path.Combine(parent.FullName, ".git"))
                || parent.FullName.Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase))
                throw Blocked();
        if (!Path.Exists(target)) Directory.CreateDirectory(target);
        var location = new Location(target, chain.Descend(Path.GetFileName(target)), Guid.NewGuid());
        if (Directory.EnumerateFileSystemEntries(target).Any()) throw new IOException("Cần một thư mục X-Data trống.");
        foreach (var name in Areas.Concat(["Models", "Knowledge", "Temp", "Backups"]))
            Directory.CreateDirectory(Path.Combine(target, name));
        string temp = config + "." + location.Id;
        using (var output = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(output, location);
            output.Flush(true);
        }
        File.Move(temp, config);
        return location;
    }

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
