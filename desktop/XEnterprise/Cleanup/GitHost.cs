using System.ComponentModel;
using System.Diagnostics;
using System.IO.Enumeration;
using System.Text;
using XEnterprise.Launch;
using XEnterprise.Services;

namespace XEnterprise.Cleanup;

public sealed record GitResult(int Code, string Output, string Error)
{
    public bool Ok => Code == 0;
}

/// <summary>Dấu vết của mọi tệp trong một thư mục, để biết có gì đổi giữa lúc quét và lúc xoá.</summary>
/// <param name="Count">Số tệp.</param>
/// <param name="Nested">Một kho Git khác nằm bên trong, nếu có.</param>
public sealed record Walk(long Size, long Count, string Print, string? Nested);

/// <summary>Một nơi có kho mã: Windows, hoặc một bản Linux trong WSL.</summary>
public interface IGitHost
{
    string Name { get; }
    /// <summary>Tìm các kho mã. Thư mục làm việc phụ không tính là kho.</summary>
    Task<IReadOnlyList<string>> FindAsync();
    Task<GitResult> GitAsync(string folder, IReadOnlyList<string> arguments, int seconds);
    /// <summary>Đi hết thư mục, không vào các liên kết. Trả về null khi có chỗ không đọc được.</summary>
    Task<Walk?> WalkAsync(string folder);
    /// <summary>Có ít nhất một trong các tên này trong thư mục, hoặc không xem được.</summary>
    Task<bool> HasAnyAsync(string folder, IReadOnlyList<string> names);
    /// <summary>Có chương trình đang mở hoặc đang đứng trong thư mục này, hoặc không hỏi được.</summary>
    Task<bool> InUseAsync(string folder);
    /// <summary>Sau khi Git gỡ thư mục: dọn phần vỏ còn lại và cho biết nó đã biến mất thật chưa.</summary>
    Task<bool> GoneAsync(string folder);
    /// <summary>Một câu về chỗ trống ổ đĩa.</summary>
    Task<string?> DiskAsync();
    string Show(string path);
}

static class GitHosts
{
    // Không chạy hook, chương trình theo dõi hay chương trình xem chữ ký mà một kho lạ khai báo, và không giành khoá với phiên Git khác.
    internal static readonly string[] Quiet = ["-c", "core.fsmonitor=false", "-c", "core.hooksPath=/dev/null", "-c", "log.showSignature=false", "-c", "core.quotePath=false", "-c", "core.longPaths=true"];
    const int Seconds = 120;

    public static Task<GitResult> GitAsync(this IGitHost host, string folder, params string[] arguments) => host.GitAsync(folder, arguments, Seconds);

    public static async Task<IReadOnlyList<IGitHost>> FindAsync()
    {
        var hosts = new List<IGitHost>();
        // WSL bận thì không trả lời kịp. Vẫn lấy tên từ đăng ký, để lượt quét báo lỗi thay vì lặng lẽ bỏ qua Ubuntu.
        string distro = await SystemLauncher.UbuntuAsync() is { Length: > 0 } name ? name : WslDisks.Find().Select(one => one.Name).FirstOrDefault(one => one.StartsWith("Ubuntu", StringComparison.OrdinalIgnoreCase)) ?? "";
        var linux = distro.Length > 0 ? new WslGit(distro) : null;
        if (Git is { } git) hosts.Add(new LocalGit(git) { Linux = linux });
        if (linux is not null) hosts.Add(linux);
        return hosts;
    }

    /// <summary>Git\cmd\git.exe chỉ là vỏ gọi thêm một tiến trình, nên ưu tiên bản thật.</summary>
    internal static string? Git => Program("git", @"Git\ucrt64\bin\git.exe", @"Git\mingw64\bin\git.exe");

    /// <summary>Tìm trong Program Files rồi tới PATH. Không tìm ở thư mục hiện tại.</summary>
    internal static string? Program(string name, params string[] installed) =>
        (OperatingSystem.IsWindows() ? installed.Select(file => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), file)) : [])
        .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Select(folder => folder.Trim('"'))
            .Where(Path.IsPathFullyQualified).Select(folder => Path.Combine(folder, OperatingSystem.IsWindows() ? name + ".exe" : name)))
        .FirstOrDefault(File.Exists);

    internal static async Task<GitResult> RunAsync(string program, IEnumerable<string> arguments, int seconds = Seconds)
    {
        var start = new ProcessStartInfo(program, arguments);
        // Biến GIT_DIR thừa hưởng từ nơi mở ứng dụng sẽ khiến lệnh chạy nhầm kho.
        foreach (string name in start.Environment.Keys.Where(name => name.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray()) start.Environment.Remove(name);
        foreach (var (name, value) in new[] { ("GIT_OPTIONAL_LOCKS", "0"), ("GIT_TERMINAL_PROMPT", "0"), ("GH_PROMPT_DISABLED", "1"), ("WSL_UTF8", "1"), ("LC_ALL", "C") }) start.Environment[name] = value;
        try
        {
            var (code, output, error) = await HiddenProcess.RunAsync(start, seconds);
            // Thiếu đầu ra hoặc thiếu lời cảnh báo thì coi là hỏng: “git status” không in gì nghĩa là sạch, không được đoán.
            return output is null || error is null ? new(-1, "", "Không đọc được kết quả.") : new(code, Encoding.UTF8.GetString(output), Encoding.UTF8.GetString(error).Trim());
        }
        catch (TimeoutException) { return new(-1, "", "Quá lâu không trả lời."); }
        catch (Win32Exception ex) { return new(-1, "", ex.Message); }
    }
}

/// <summary>Git của chính máy đang chạy ứng dụng.</summary>
sealed class LocalGit(string git, params string[] roots) : IGitHost
{
    static readonly string[] Skipped = ["Windows", "Program Files", "Program Files (x86)", "ProgramData", "Recovery", "PerfLogs", "AppData", "node_modules", ".venv", ".cache"];

    public string Name => "Windows";
    /// <summary>Terminal Ubuntu có thể đang đứng trong một thư mục Windows mà Windows không hay biết.</summary>
    public IGitHost? Linux { get; init; }
    public string Show(string path) => OperatingSystem.IsWindows() ? path.Replace('/', '\\') : path;

    public Task<GitResult> GitAsync(string folder, IReadOnlyList<string> arguments, int seconds) =>
        GitHosts.RunAsync(git, [.. GitHosts.Quiet, "-C", folder, .. arguments], seconds);

    public Task<IReadOnlyList<string>> FindAsync() => Task.Run<IReadOnlyList<string>>(() =>
    {
        var found = new List<string>();
        var starts = roots.Length > 0 ? roots : [.. DriveInfo.GetDrives().Where(drive => drive is { DriveType: DriveType.Fixed, IsReady: true }).Select(drive => drive.RootDirectory.FullName)];
        foreach (string root in starts)
            try
            {
                found.AddRange(new FileSystemEnumerable<string>(root, (ref FileSystemEntry entry) => entry.Directory.ToString(), new() { RecurseSubdirectories = true, MaxRecursionDepth = 5, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                {
                    ShouldIncludePredicate = (ref FileSystemEntry entry) => entry.IsDirectory && entry.FileName.Equals(".git", StringComparison.OrdinalIgnoreCase),
                    ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                    {
                        if (entry.FileName.StartsWith("$") || entry.FileName.Equals(".git", StringComparison.OrdinalIgnoreCase)) return false;
                        foreach (string name in Skipped) if (entry.FileName.Equals(name, StringComparison.OrdinalIgnoreCase)) return false;
                        return true;
                    },
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return found;
    });

    public Task<Walk?> WalkAsync(string folder) => Task.Run(() =>
    {
        try
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            var all = new FileSystemEnumerable<(string Path, bool Folder, long Size, long Time)>(root, (ref FileSystemEntry entry) => (entry.ToFullPath(), entry.IsDirectory, entry.IsDirectory ? 0 : entry.Length, entry.IsDirectory ? 0 : entry.LastWriteTimeUtc.UtcTicks),
                new() { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = 0 }) { ShouldRecursePredicate = (ref FileSystemEntry entry) => (entry.Attributes & FileAttributes.ReparsePoint) == 0 };
            long size = 0, print = 0, count = 0;
            string? nested = null;
            foreach (var entry in all)
            {
                size += entry.Size;
                if (!entry.Folder) (print, count) = (unchecked(print + HashCode.Combine(entry.Path, entry.Size, entry.Time) * 31L), count + 1);
                if (Path.GetFileName(entry.Path) is var name && (name == ".git" ? Path.GetDirectoryName(entry.Path) != root : entry.Folder && name.EndsWith(".git", StringComparison.OrdinalIgnoreCase))) nested ??= entry.Path[(root.Length + 1)..];
            }
            return new Walk(size, count, print.ToString("x"), nested);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    });

    public Task<bool> HasAnyAsync(string folder, IReadOnlyList<string> names) => Task.Run(() => !Directory.Exists(folder) || names.Any(name => Path.Exists(Path.Combine(folder, name))));

    public async Task<bool> InUseAsync(string folder) =>
        Linux is { } linux && ProjectPath.Parse(folder).Path is var path && path.StartsWith("/mnt/", StringComparison.Ordinal) && await linux.InUseAsync(path) || await HeldAsync(folder);

    static Task<bool> HeldAsync(string folder) => Task.Run(() =>
    {
        // Windows không cho đổi tên thư mục khi bên trong còn tệp đang mở hoặc có chương trình đang đứng ở đó.
        // Thử trước, vì Git xoá dở dang rồi mới báo lỗi.
        LocalFiles.Writable(folder);
        string aside = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + ".xe-" + Guid.NewGuid().ToString("N")[..8];
        try { Directory.Move(folder, aside); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
        for (int tries = 0; ; tries++)
            try { Directory.Move(aside, folder); return false; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (tries == 20) throw new LaunchProblem("Chưa trả lại được tên thư mục. Thư mục đang nằm ở " + aside + ".");
                Thread.Sleep(100);
            }
    });

    public Task<bool> GoneAsync(string folder) => Task.Run(() =>
    {
        if (!Directory.Exists(folder)) return true;
        LocalFiles.Writable(folder);
        // Chính nó là liên kết thì không phải thư mục làm việc vừa gỡ.
        try { return new DirectoryInfo(folder) is { LinkTarget: null } left && Sweep(left); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    });

    /// <summary>Git chừa lại liên kết thư mục (junction). Gỡ chính liên kết, không bao giờ đi vào trong nó, và chỉ xoá thư mục đã rỗng.</summary>
    static bool Sweep(DirectoryInfo folder)
    {
        bool empty = true;
        foreach (var entry in folder.EnumerateFileSystemInfos())
            if (entry is not DirectoryInfo inner) empty = false;
            else if (inner.LinkTarget is not null) inner.Delete();
            else if ((inner.Attributes & FileAttributes.ReparsePoint) != 0 || !Sweep(inner)) empty = false;
        if (empty) folder.Delete();
        return empty;
    }

    public Task<string?> DiskAsync() => Task.Run<string?>(() =>
    {
        if (Path.GetPathRoot(Environment.SystemDirectory) is not { Length: > 0 } root) return null;
        try { return "Ổ " + root[..2] + " còn trống " + FileText.Bytes(new DriveInfo(root).AvailableFreeSpace) + "."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    });
}

/// <summary>Git trong một bản Linux. Mỗi lệnh là một đoạn bash gửi qua wsl.exe, giống các lệnh khác của X-Launch.</summary>
sealed class WslGit(string distro, string start = "~") : IGitHost
{
    public string Name => distro;
    public string Show(string path) => path;

    static string Join(IEnumerable<string> arguments) => string.Join(' ', arguments.Select(SystemLauncher.Quote));

    const string End = "\nxe-het:";

    /// <summary>Đoạn bash phải tự in dấu kết thúc kèm mã thoát. Không thấy dấu thì coi là hỏng, để đầu ra rỗng không bị hiểu là “sạch”.</summary>
    async Task<GitResult> BashAsync(string script, int seconds = 120)
    {
        var said = await GitHosts.RunAsync(SystemLauncher.Wsl, SystemLauncher.Arguments(distro,
            "export GIT_OPTIONAL_LOCKS=0 GIT_TERMINAL_PROMPT=0 LC_ALL=C.UTF-8\n(\n" + script + "\n)\ncode=$?\nprintf '\\nxe-het:%s' \"$code\"\n", login: false), seconds);
        int end = said.Output.LastIndexOf(End, StringComparison.Ordinal);
        return said.Ok && end >= 0 && int.TryParse(said.Output[(end + End.Length)..], out int code) ? new(code, said.Output[..end], said.Error)
            : new(-1, "", said.Error.Length > 0 ? said.Error : "Ubuntu không trả lời đầy đủ.");
    }

    public Task<GitResult> GitAsync(string folder, IReadOnlyList<string> arguments, int seconds) => BashAsync("git " + Join([.. GitHosts.Quiet, "-C", folder, .. arguments]), seconds);

    public async Task<IReadOnlyList<string>> FindAsync()
    {
        string root = start == "~" ? "\"$HOME\"" : SystemLauncher.Quote(start);
        var found = await BashAsync("find " + root + @" -maxdepth 6 \( -name node_modules -o -name .venv -o -name .cache -o -name .local -o -name .npm -o -name .cargo \) -prune -o -name .git -type d -printf '%h\0' -prune 2>/dev/null; true");
        return found.Ok ? found.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries) : throw new LaunchProblem("Chưa quét được " + distro + ". " + found.Error);
    }

    public async Task<Walk?> WalkAsync(string folder)
    {
        var said = await BashAsync("set -o pipefail\ncd -- " + SystemLauncher.Quote(folder) + " || exit 3\n" + """
            find . ! -type d -printf '%s %T@ %P\0' | sort -z | sha256sum || exit 4
            du -s -B1 . | cut -f1 || exit 5
            find . ! -type d -printf x | wc -c || exit 5
            find . -mindepth 1 \( -path ./.git -prune -o \( -name .git -o -type d -name '*.git' \) -printf '%P' -quit \) || exit 6
            """);
        string[] lines = said.Output.Split('\n', 4);
        return said.Ok && lines.Length == 4 && long.TryParse(lines[1], out long size) && long.TryParse(lines[2], out long count) ? new(size, count, lines[0], lines[3].Length > 0 ? lines[3] : null) : null;
    }

    public async Task<bool> HasAnyAsync(string folder, IReadOnlyList<string> names) =>
        !(await BashAsync("cd -- " + SystemLauncher.Quote(folder) + " || exit 3\nfor name in " + Join(names) + "; do if [ -e \"$name\" ]; then exit 7; fi; done")).Ok;

    // Linux cho xoá cả thư mục đang có chương trình đứng trong đó, nên phải tự hỏi. Ổ Windows không phân biệt chữ hoa.
    // Phải thấy ít nhất một tiến trình, nếu không thì chính câu hỏi đã hỏng.
    public async Task<bool> InUseAsync(string folder) => !(await BashAsync("folder=" + SystemLauncher.Quote(folder) + "\n" + """
        shopt -s nocasematch
        find /proc -maxdepth 3 -type l \( -path '/proc/[0-9]*/cwd' -o -path '/proc/[0-9]*/fd/*' \) -printf '%l\n' 2>/dev/null | {
          seen=0
          while IFS= read -r target; do
            seen=1
            case $target/ in "$folder"/*) exit 7 ;; esac
          done
          [ "$seen" = 1 ]
        }
        """)).Ok;

    public async Task<bool> GoneAsync(string folder) => (await BashAsync("[ ! -e " + SystemLauncher.Quote(folder) + " ]")).Ok;

    public async Task<string?> DiskAsync()
    {
        if (WslDisks.Find().FirstOrDefault(one => one.Name == distro).Disk is not { Exists: true } disk || WslDisks.SizeOnDisk(disk.FullName) is not { } file) return null;
        if (await BashAsync("df -B1 --output=used / | tail -1") is not { Ok: true } said || !long.TryParse(said.Output.Trim(), out long used)) return null;
        return distro + " chiếm " + FileText.Bytes(file) + " trên Windows, bên trong đang dùng " + FileText.Bytes(used) + ". Chỗ xoá trong " + distro + " có thể chưa về lại Windows ngay.";
    }
}
