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

/// <summary>Một nơi có kho mã: Windows, hoặc một bản Linux trong WSL.</summary>
public interface IGitHost
{
    string Name { get; }
    /// <summary>Tìm các kho mã. Thư mục làm việc phụ không tính là kho.</summary>
    Task<IReadOnlyList<string>> FindAsync();
    Task<GitResult> GitAsync(string folder, params IReadOnlyList<string> arguments);
    Task<long?> SizeAsync(string folder);
    /// <summary>Có chương trình đang mở hoặc đang đứng trong thư mục này.</summary>
    Task<bool> InUseAsync(string folder);
    /// <summary>Sau khi Git gỡ thư mục: dọn phần vỏ còn lại và cho biết nó đã biến mất thật chưa.</summary>
    Task<bool> GoneAsync(string folder);
    /// <summary>Một câu về chỗ trống ổ đĩa.</summary>
    Task<string?> DiskAsync();
    string Show(string path);
}

static class GitHosts
{
    // Không chạy hook hay chương trình theo dõi mà một kho lạ khai báo, và không giành khoá với phiên Git khác.
    internal static readonly string[] Quiet = ["-c", "core.fsmonitor=false", "-c", "core.hooksPath=/dev/null", "-c", "core.quotePath=false", "-c", "core.longPaths=true"];
    internal const int Seconds = 120;

    public static async Task<IReadOnlyList<IGitHost>> FindAsync()
    {
        var hosts = new List<IGitHost>();
        if (Git is { } git) hosts.Add(new LocalGit(git));
        if (OperatingSystem.IsWindows() && await SystemLauncher.UbuntuAsync() is { Length: > 0 } distro) hosts.Add(new WslGit(distro));
        return hosts;
    }

    /// <summary>Git\cmd\git.exe chỉ là vỏ gọi thêm một tiến trình, nên ưu tiên bản thật.</summary>
    internal static string? Git => Program("git", @"Git\mingw64\bin\git.exe");

    /// <summary>Tìm trong Program Files rồi tới PATH. Không tìm ở thư mục hiện tại.</summary>
    internal static string? Program(string name, string installed) =>
        (OperatingSystem.IsWindows() ? new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), installed) } : [])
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
            // Thiếu đầu ra thì coi là hỏng: “git status” không in gì nghĩa là sạch, không được đoán.
            return output is null ? new(-1, "", "Không đọc được kết quả.") : new(code, Encoding.UTF8.GetString(output), Encoding.UTF8.GetString(error ?? []).Trim());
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
    public string Show(string path) => OperatingSystem.IsWindows() ? path.Replace('/', '\\') : path;

    public Task<GitResult> GitAsync(string folder, params IReadOnlyList<string> arguments) =>
        GitHosts.RunAsync(git, [.. GitHosts.Quiet, "-C", folder, .. arguments]);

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

    public Task<long?> SizeAsync(string folder) => Task.Run<long?>(() =>
    {
        try
        {
            return new FileSystemEnumerable<long>(folder, (ref FileSystemEntry entry) => entry.Length, new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
            { ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory }.Sum();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    });

    public Task<bool> InUseAsync(string folder) => Task.Run(() =>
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
        try { return Sweep(new DirectoryInfo(folder)); }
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

    Task<GitResult> BashAsync(string script) =>
        GitHosts.RunAsync(SystemLauncher.Wsl, SystemLauncher.Arguments(distro, "export GIT_OPTIONAL_LOCKS=0 GIT_TERMINAL_PROMPT=0 LC_ALL=C.UTF-8\n" + script + "\n", login: false));

    public Task<GitResult> GitAsync(string folder, params IReadOnlyList<string> arguments) => BashAsync("git " + Join([.. GitHosts.Quiet, "-C", folder, .. arguments]));

    public async Task<IReadOnlyList<string>> FindAsync()
    {
        string root = start == "~" ? "\"$HOME\"" : SystemLauncher.Quote(start);
        var found = await BashAsync("find " + root + @" -maxdepth 6 \( -name node_modules -o -name .venv -o -name .cache -o -name .local -o -name .npm -o -name .cargo \) -prune -o -name .git -type d -printf '%h\0' -prune 2>/dev/null; true");
        return found.Ok ? found.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries) : throw new LaunchProblem("Chưa quét được " + distro + ". " + found.Error);
    }

    public async Task<long?> SizeAsync(string folder) =>
        await BashAsync("du -s -B1 -- " + SystemLauncher.Quote(folder) + " 2>/dev/null | cut -f1") is { Ok: true } said && long.TryParse(said.Output.Trim(), out long size) ? size : null;

    // Linux cho xoá cả thư mục đang có chương trình đứng trong đó, nên phải tự hỏi.
    public async Task<bool> InUseAsync(string folder) => await BashAsync("folder=" + SystemLauncher.Quote(folder) + "\n" + """
        find /proc -maxdepth 3 -type l \( -path '/proc/[0-9]*/cwd' -o -path '/proc/[0-9]*/fd/*' \) -printf '%l\n' 2>/dev/null | while IFS= read -r target; do
          case $target/ in "$folder"/*) exit 7 ;; esac
        done
        """) is not { Ok: true };

    public async Task<bool> GoneAsync(string folder) => (await BashAsync("[ ! -e " + SystemLauncher.Quote(folder) + " ]")).Ok;

    public async Task<string?> DiskAsync()
    {
        if (WslDisks.Find().FirstOrDefault(one => one.Name == distro).Disk is not { Exists: true, Length: var file }) return null;
        if (await BashAsync("df -B1 --output=used / | tail -1") is not { Ok: true } said || !long.TryParse(said.Output.Trim(), out long used)) return null;
        return distro + " chiếm " + FileText.Bytes(file) + " trên Windows, bên trong đang dùng " + FileText.Bytes(used) + ". Chỗ xoá trong " + distro + " chỉ về lại Windows sau khi thu gọn ổ ảo.";
    }
}
