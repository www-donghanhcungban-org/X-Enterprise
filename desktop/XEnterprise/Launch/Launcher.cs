using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using XEnterprise.Cleanup;
using XEnterprise.Services;

namespace XEnterprise.Launch;

public interface ILauncher
{
    /// <summary>Mở terminal ở thư mục dự án. Có lệnh thì chạy lệnh đó, null thì để trống cho người dùng gõ.</summary>
    Task TerminalAsync(Project project, ProjectCommand? command, LaunchOptions options);
    Task EditorAsync(Project project);
    /// <summary>Đường dẫn Windows của thư mục dự án, để mở trong trang Tệp.</summary>
    Task<string> FolderAsync(Project project);
    /// <summary>Mã các lệnh mà chương trình của nó chưa có trong Linux. Không chạy lệnh nào. Ném lỗi khi không vào được thư mục.</summary>
    Task<IReadOnlyList<string>> MissingAsync(Project project);
    /// <summary>Tải kho mã về đúng thư mục của dự án. Trả về tên bản Linux đã dùng.</summary>
    Task<string> CloneAsync(Project project, string url);
    void CreateShortcut(Project project, ProjectCommand command);
    /// <summary>Một dòng, dán vào PowerShell là chạy lệnh ở đúng thư mục.</summary>
    Task<string> LineAsync(Project project, ProjectCommand command);
    IReadOnlyList<LocalTool> Tools();
    void OpenTool(LocalTool tool, LaunchOptions options);
    /// <summary>Bật LM Studio và nạp Qwen 9B, không hiện cửa sổ. Xong khi model đã sẵn sàng, ném lỗi kèm lý do khi không được.</summary>
    Task StartQwenAsync(LocalTool qwen);
    /// <summary>Những nơi có kho mã: Windows và Ubuntu.</summary>
    Task<IReadOnlyList<IGitHost>> HostsAsync();
    /// <summary>Các PR đã merge của một kho GitHub, null khi không hỏi được.</summary>
    Task<IReadOnlyList<MergedPull>?> PullsAsync(string repository);
    /// <summary>Mở tệp khai báo máy chủ SSH để người dùng tự sửa.</summary>
    void EditServers();
}

/// <summary>Đường dẫn dự án được lưu theo kiểu Linux. Ổ đĩa Windows nằm dưới /mnt, nên nhập kiểu nào cũng lưu được.</summary>
public static partial class ProjectPath
{
    [GeneratedRegex(@"\A([A-Za-z]):(?:[\\/]+(.*))?\z", RegexOptions.Singleline)]
    private static partial Regex Drive { get; }
    [GeneratedRegex(@"\A/mnt/([a-z])(?:/(.*))?\z", RegexOptions.Singleline)]
    private static partial Regex Mounted { get; }
    [GeneratedRegex(@"\A[\\/]{2}wsl(?:\.localhost|\$)[\\/]+([^\\/]+)(.*)\z", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Share { get; }

    /// <summary>Đường dẫn để lưu, và tên bản Linux nếu nó nằm ngay trong đường dẫn vừa dán.</summary>
    public static (string Path, string? Distro) Parse(string text)
    {
        string path = text.Trim().Trim('"').Trim();
        if (Share.Match(path) is { Success: true } share)
            return (Tidy("/" + Slashes(share.Groups[2].Value)), share.Groups[1].Value.Trim());
        if (Drive.Match(path) is { Success: true } drive)
            return (Tidy("/mnt/" + drive.Groups[1].Value.ToLowerInvariant() + "/" + Slashes(drive.Groups[2].Value)), null);
        return (Tidy(path), null);
    }

    /// <summary>Bỏ dấu / thừa ở giữa và ở cuối. Thứ không phải đường dẫn Linux thì để nguyên cho bước kiểm báo lỗi.</summary>
    static string Tidy(string path) => path is not (['/', ..] or ['~', '/', ..]) ? path :
        (path[0] == '/' ? "/" : "") + string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries));

    static string Slashes(string path) => path.Replace('\\', '/').TrimEnd('/', ' ');

    /// <summary>C:\… khi dự án nằm trên ổ Windows, null khi nằm trong Linux.</summary>
    public static string? Windows(string path) => Mounted.Match(path) is { Success: true } mounted
        ? char.ToUpperInvariant(mounted.Groups[1].Value[0]) + @":\" + mounted.Groups[2].Value.Replace('/', '\\') : null;

    public static string Show(string path) => Windows(path) ?? path;
}

/// <summary>Bốn cách mở của X-Launch, chạy đúng như bản X-Launch riêng trước đây.</summary>
public sealed partial class SystemLauncher : ILauncher
{
    // ---- Lệnh bash. Giữ đúng hành vi của bản riêng để lệnh cũ của người dùng chạy như trước ----

    internal static string Quote(string text) => "'" + text.Replace("'", "'\"'\"'") + "'";

    const string Hold = "if [ -t 0 ]; then read -r -p 'Nhan Enter de dong cua so... ' _ailaunch_reply; fi";

    /// <summary>Cấu hình cũ có thể ghi lặp HOME. Chỉ sửa khi thư mục đã ghi không có mà thư mục bỏ phần lặp thì có.</summary>
    internal static string Enter(string path, bool hold) => $$"""
        _ailaunch_dir={{Quote(path)}}
        case "$_ailaunch_dir" in
          '~') _ailaunch_dir="$HOME" ;;
          '~/'*) _ailaunch_dir="$HOME/${_ailaunch_dir:2}" ;;
        esac
        if [ -n "$HOME" ] && [ "$HOME" != / ] && [ ! -e "$_ailaunch_dir" ]; then
          _ailaunch_home=${HOME%/}
          case "$_ailaunch_dir" in
            "$_ailaunch_home$_ailaunch_home"|"$_ailaunch_home$_ailaunch_home/"*)
              _ailaunch_corrected=${_ailaunch_dir#"$_ailaunch_home"}
              if [ -d "$_ailaunch_corrected" ]; then
                printf '[X-Launch] Duong dan bi lap HOME; dang dung: %s\n' "$_ailaunch_corrected" >&2
                _ailaunch_dir="$_ailaunch_corrected"
              fi ;;
          esac
        fi
        if ! builtin cd -- "$_ailaunch_dir"; then
          printf '\n[X-Launch] Khong mo duoc thu muc: %s\nKiem tra lai duong dan trong X-Launch.\n' "$_ailaunch_dir" >&2
          {{(hold ? Hold : ":")}}
          exit 44
        fi

        """;

    internal static string Shell(Project project) => Enter(project.Path, hold: true) + "exec bash -i\n";

    internal static string Run(Project project, ProjectCommand command, bool keepOpen) => Enter(project.Path, hold: true) + $$"""
        printf '\033[38;2;121;230;181m[X-Launch] %s\033[0m\n\n' {{Quote(project.Name + " / " + command.Label)}}
        _ailaunch_command=$(printf '%s' {{Base64(command.Command)}} | base64 --decode)
        set +e
        (
          eval -- "$_ailaunch_command"
        )
        _ailaunch_status=$?

        """ + (keepOpen ? """
        printf '\n[X-Launch] Lenh da ket thuc (ma thoat: %s).\n' "$_ailaunch_status"
        exec bash -i

        """ : $$"""
        if [ "$_ailaunch_status" -ne 0 ]; then
          printf '\n[X-Launch] Lenh ket thuc voi ma loi %s.\n' "$_ailaunch_status" >&2
          {{Hold}}
        fi
        exit "$_ailaunch_status"

        """);

    static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n")));

    /// <summary>Cả đoạn lệnh nằm trong base64, nên không có dấu chấm phẩy hay nháy nào lọt vào bộ đọc lệnh của Windows Terminal.</summary>
    internal static string[] Arguments(string distro, string script, bool login = true) =>
        [.. distro.Length > 0 ? ["--distribution", distro] : Array.Empty<string>(),
            "--exec", "bash", login ? "-lic" : "-c", "source <(printf %s " + Base64(script) + " | base64 --decode)"];

    [GeneratedRegex(@"^\s*\*?\s*(Ubuntu(?:[-_][A-Za-z0-9._-]+)?)\s{2,}\S+\s+2\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Ubuntu { get; }

    /// <summary>Dự án không ghi bản Linux thì dùng Ubuntu trên WSL 2. Không thấy thì để WSL tự chọn.</summary>
    internal static string PickUbuntu(string list)
    {
        string[] names = [.. Ubuntu.Matches(list.ReplaceLineEndings("\n")).Select(match => match.Groups[1].Value)];
        return names.FirstOrDefault(name => name.Equals("Ubuntu", StringComparison.OrdinalIgnoreCase)) ?? names.FirstOrDefault() ?? "";
    }

    // ---- Mở thật ----

    internal static string Wsl => Path.Combine(Environment.SystemDirectory, "wsl.exe") is var path && File.Exists(path) ? path
        : throw new LaunchProblem("Máy chưa có WSL. Cài Ubuntu cho WSL rồi thử lại.");

    static string? WindowsTerminal => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Select(folder => folder.Trim('"'))
        .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps"))
        .Where(Path.IsPathFullyQualified).Select(folder => Path.Combine(folder, "wt.exe")).FirstOrDefault(File.Exists);

    static Task<string> DistroAsync(Project project) => project.Distro.Length > 0 ? Task.FromResult(project.Distro) : UbuntuAsync();

    /// <summary>Tên bản Ubuntu trên máy, rỗng khi không tìm được.</summary>
    internal static async Task<string> UbuntuAsync()
    {
        try
        {
            var (code, output, _) = await HiddenAsync(["--list", "--verbose"], 5);
            return code == 0 ? PickUbuntu(output) : "";
        }
        // WSL đang khởi động thì trả lời chậm. Để nó tự chọn bản mặc định.
        catch (LaunchProblem) { return ""; }
    }

    public async Task TerminalAsync(Project project, ProjectCommand? command, LaunchOptions options)
    {
        if (ProjectPath.Windows(project.Path) is { } folder) { WindowsTerminalRun(project, folder, command, options); return; }
        string script = command is null ? Shell(project) : Run(project, command, options.KeepOpen);
        Show(options, project.Name + " · " + (command?.Label ?? "Terminal"), Wsl, Arguments(await DistroAsync(project), script), null);
    }

    public IReadOnlyList<LocalTool> Tools() => LocalTools.Find();

    public void OpenTool(LocalTool tool, LaunchOptions options) => Show(options, tool.Name, tool.Program, tool.Arguments, tool.Folder);

    [GeneratedRegex(@"\x1B\[[0-9;?]*[@-~]")]
    private static partial Regex Colour { get; }
    /// <summary>PowerShell báo thiếu lệnh bằng hai dòng, tên lệnh chỉ có ở dòng đầu.</summary>
    [GeneratedRegex(@"^The term '(.+)' is not recognized.*\nCheck the spelling.*\z", RegexOptions.Multiline)]
    private static partial Regex MissingCommand { get; }

    public async Task StartQwenAsync(LocalTool qwen)
    {
        string script = Path.Combine(qwen.Folder, LocalTools.QwenScript);
        LocalFiles.Writable(script);
        // Chạy bằng -File thì PowerShell in theo bảng mã cũ của Windows và chữ tiếng Việt thành dấu hỏi.
        string command = "[Console]::OutputEncoding=[Text.Encoding]::UTF8; try{& " + PowerShellText(script) + " Max; if($?){exit 0}}catch{Write-Host $_}; exit 1";
        try
        {
            // Không có hạn chờ: dừng giữa lúc nạp thì thiết lập GPU mà AI.ps1 đã đổi không được trả lại.
            var (code, output, error) = await HiddenProcess.FinishAsync(new(qwen.Program, ["-NoProfile", "-Command", command])
                { WorkingDirectory = qwen.Folder, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 });
            // Lý do ở cuối đầu ra thường, do AI.ps1 hoặc đoạn catch ở trên in. Luồng lỗi chỉ dùng khi PowerShell không in được gì.
            if (code != 0) throw new LaunchProblem(Reason(output) ?? Reason(error) ?? LocalTools.QwenScript + " dừng với mã " + code + ".");
        }
        catch (Win32Exception ex) { throw new LaunchProblem("Chưa chạy được PowerShell 7. " + ex.Message); }

        static string? Reason(string[] lines)
        {
            string[] said = [.. lines.Select(line => Colour.Replace(line, "").Trim()).Where(line => line.Length > 0)];
            return MissingCommand.Match(string.Join('\n', said)) is { Success: true } missing ? "Máy chưa có " + missing.Groups[1].Value + "." : said.LastOrDefault();
        }
    }

    public void EditServers()
    {
        try
        {
            LocalFiles.Writable(LocalTools.SshConfig);
            Directory.CreateDirectory(Path.GetDirectoryName(LocalTools.SshConfig)!);
            if (!File.Exists(LocalTools.SshConfig)) using (File.Open(LocalTools.SshConfig, FileMode.CreateNew)) { }
            Start(Path.Combine(Environment.SystemDirectory, "notepad.exe"), [LocalTools.SshConfig]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception) { throw new LaunchProblem("Chưa mở được " + LocalTools.SshConfig + ". " + ex.Message); }
    }

    static void Show(LaunchOptions options, string title, string program, IReadOnlyList<string> arguments, string? folder)
    {
        bool splits = Splits(program, arguments, folder);
        string? terminal = options.Terminal == "console" || splits ? null : WindowsTerminal;
        if (options.Terminal == "windows-terminal" && terminal is null && !splits) throw new LaunchProblem("Máy chưa có Windows Terminal.");
        try
        {
            if (terminal is not null) { Start(terminal, [.. TabArguments(title, folder), program, .. arguments]); return; }
        }
        catch (Win32Exception) when (options.Terminal != "windows-terminal") { }
        catch (Win32Exception ex) { throw new LaunchProblem("Chưa mở được Windows Terminal. " + ex.Message); }
        try { Start(program, arguments, folder); }
        catch (Win32Exception ex) { throw new LaunchProblem("Chưa mở được " + Path.GetFileName(program) + ". " + ex.Message); }
    }

    /// <summary>Windows Terminal coi dấu chấm phẩy là hết một lệnh, kể cả khi nằm trong nháy. Có nó thì mở bằng console.</summary>
    internal static bool Splits(string program, IEnumerable<string> arguments, string? folder) => arguments.Append(program).Append(folder ?? "").Any(text => text.Contains(';'));

    internal static string[] TabArguments(string title, string? folder) =>
        ["-w", "new", "new-tab", "--title", string.Concat(title.Where(c => !char.IsControl(c))).Replace(';', '·'), "--suppressApplicationTitle", .. folder is null ? Array.Empty<string>() : ["-d", folder]];

    public async Task EditorAsync(Project project)
    {
        if (ProjectPath.Windows(project.Path) is { } folder) { WindowsEditor(project, folder); return; }
        var (code, _, error) = await HiddenAsync(Arguments(await DistroAsync(project), Enter(project.Path, hold: false) + "code .\n"), 20);
        if (code == 44) throw Missing(project);
        if (code != 0) throw new LaunchProblem("Chưa mở được VS Code. Kiểm tra lệnh code trong Ubuntu. " + error);
    }

    public async Task<string> FolderAsync(Project project)
    {
        if (ProjectPath.Windows(project.Path) is { } windows) return windows;
        var (code, output, error) = await HiddenAsync(Arguments(await DistroAsync(project), Enter(project.Path, hold: false) + "wslpath -w \"$PWD\"\n", login: false), 20);
        if (code == 44) throw Missing(project);
        return code == 0 && output.Trim() is { Length: > 0 } path ? path : throw new LaunchProblem("Chưa mở được thư mục. " + error);
    }

    [GeneratedRegex(@"\A\s*([A-Za-z0-9_./+][A-Za-z0-9_./+-]*)(?:\s|\z)")]
    private static partial Regex Program { get; }

    /// <summary>In ra mã lệnh có chương trình chưa cài. Lệnh mở đầu bằng cú pháp shell thì bỏ qua, vì không đoán chắc được.</summary>
    internal static string Probe(Project project) => Enter(project.Path, hold: false) + string.Concat(project.Commands
        .Select(command => (command.Id, Name: Program.Match(command.Command).Groups[1].Value)).Where(command => command.Name.Length > 0)
        .Select(command => "command -v -- " + Quote(command.Name) + " >/dev/null 2>&1 || printf '\\n" + Mark + "%s\\n' " + Quote(command.Id) + "\n")) + "exit 0\n";

    const string Mark = "xe-thieu:";

    public async Task<IReadOnlyList<string>> MissingAsync(Project project)
    {
        if (ProjectPath.Windows(project.Path) is { } folder) return await WindowsMissingAsync(project, folder);
        var (code, output, error) = await HiddenAsync(Arguments(await DistroAsync(project), Probe(project)), 20);
        if (code == 44) throw Missing(project);
        if (code != 0) throw new LaunchProblem("Chưa kiểm tra được. " + error);
        return [.. output.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith(Mark, StringComparison.Ordinal)).Select(line => line[Mark.Length..])];
    }

    public async Task<string> CloneAsync(Project project, string url)
    {
        RepoClone.Check(url, project.Path);
        string[] arguments = Arguments(await DistroAsync(project), RepoClone.Script(url, project.Path));
        int bash = Array.IndexOf(arguments, "bash");
        // Môi trường sạch: không nạp .bashrc, và tự dừng khi quá lâu.
        var (code, output, _) = await HiddenAsync([.. arguments[..bash], "/usr/bin/env", "-u", "BASH_ENV", "-u", "ENV", "/usr/bin/timeout", "--kill-after=5s", "600s", "/bin/bash", "--noprofile", "--norc", "-c", arguments[^1]], 615);
        return code == 0 ? output.Trim() : throw new LaunchProblem(RepoClone.Explain(code));
    }

    public void CreateShortcut(Project project, ProjectCommand command) => Shortcut.Create(project, command);

    public async Task<string> LineAsync(Project project, ProjectCommand command) => ProjectPath.Windows(project.Path) is { } folder
        ? WindowsLine(folder, command.Command) : Line(await DistroAsync(project), project.Path, command.Command);

    /// <summary>PowerShell coi cả nháy cong là nháy đơn.</summary>
    [GeneratedRegex("['\u2018\u2019\u201A\u201B]")]
    private static partial Regex PowerShellQuote { get; }
    static string PowerShellText(string text) => "'" + PowerShellQuote.Replace(text, "$0$0") + "'";
    [GeneratedRegex(@"\A[A-Za-z0-9._-]+\z")]
    private static partial Regex Plain { get; }

    internal static string Line(string distro, string path, string command)
    {
        static string Single(string text) => "'" + text.Replace("'", @"'\''") + "'";
        string folder = path == "~" ? path : path.StartsWith("~/", StringComparison.Ordinal) ? "~/" + Single(path[2..]) : Single(path);
        string script = "cd -- " + folder + " && eval -- " + Single(command);
        string[] arguments = Arguments(distro, script);
        // Để người dùng đọc được lệnh. PowerShell 5 làm mất nháy kép, còn tab và ký tự xuống dòng bị ô nhập lệnh nuốt
        // hoặc tách thành hai lệnh khi dán, nên các trường hợp đó giữ base64.
        if (!script.Any(c => c == '"' || char.IsControl(c))) arguments[^1] = script;
        return "wsl.exe " + string.Join(' ', arguments.Select(argument => Plain.IsMatch(argument) ? argument : PowerShellText(argument)));
    }

    static LaunchProblem Missing(Project project) => new("Không thấy thư mục " + ProjectPath.Show(project.Path) + ". Kiểm tra lại đường dẫn của dự án.");

    static void Start(string program, IEnumerable<string> arguments, string? folder = null)
    {
        LocalFiles.Writable(program);
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false, WorkingDirectory = folder ?? "" });
    }

    static async Task<(int Code, string Output, string Error)> HiddenAsync(string[] arguments, int seconds)
    {
        LocalFiles.Writable(Wsl);
        try
        {
            var (code, output, error) = await HiddenProcess.RunAsync(new(Wsl, arguments), seconds);
            string said = Text(output), problem = Text(error).Trim();
            // wsl.exe báo lỗi của chính nó qua đầu ra thường, ví dụ sai tên bản Linux.
            if (problem.Length == 0) problem = said.Trim();
            return (code, said, problem.Length > 300 ? problem[..300] + "…" : problem);
        }
        catch (Win32Exception ex) { throw new LaunchProblem("Chưa chạy được WSL. " + ex.Message); }
        catch (TimeoutException) { throw new LaunchProblem("WSL phản hồi quá lâu. Mở Ubuntu một lần rồi thử lại."); }
    }

    /// <summary>wsl.exe tự in bằng UTF-16, còn chương trình Linux chạy trong nó in UTF-8.</summary>
    static string Text(byte[]? said) => said is null ? "" : (said.Contains((byte)0) ? Encoding.Unicode : Encoding.UTF8).GetString(said);

    // ---- Dọn nhánh ----

    public Task<IReadOnlyList<IGitHost>> HostsAsync() => GitHosts.FindAsync();
    public Task<IReadOnlyList<MergedPull>?> PullsAsync(string repository) => MergedWork.AskGitHubAsync(repository);
}
