using System.ComponentModel;
using System.Text;
using XEnterprise.Services;

namespace XEnterprise.Launch;

/// <summary>Dự án nằm trên ổ Windows thì mở bằng công cụ của Windows. Dự án nằm trong Linux mới đi qua WSL.</summary>
public sealed partial class SystemLauncher
{
    static string? OnPath(string file) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Select(folder => folder.Trim('"')).Where(Path.IsPathFullyQualified).Select(folder => Path.Combine(folder, file)).FirstOrDefault(File.Exists);

    static string Pwsh => OnPath("pwsh.exe") ?? Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    static string Enter(string folder) =>
        "$ErrorActionPreference = 'Stop'; Set-Location -LiteralPath " + PowerShellText(folder) + "; $ErrorActionPreference = 'Continue'\n";

    internal static string WindowsShell(string folder) => Enter(folder);

    /// <summary>Environment.Exit vì lệnh exit trong prompt bị bỏ qua ở lần đầu.</summary>
    static string WaitEnter(string why) =>
        "Write-Host '" + why + " Nhan Enter de dong cua so.'; Read-Host | Out-Null; [Environment]::Exit(1)";

    /// <summary>Giữ cửa sổ khi người dùng muốn, hoặc khi lệnh lỗi để còn đọc được.
    /// Lệnh được đọc riêng bằng Invoke-Expression: viết sai cú pháp thì chỉ lệnh bị bỏ, phần vào thư mục và giữ cửa sổ vẫn chạy.
    /// Luôn chạy với -NoExit: throw hoặc $ErrorActionPreference = 'Stop' bỏ dở cả kịch bản, PowerShell in lỗi rồi gọi prompt.
    /// Ctrl+C cũng dẫn tới prompt nhưng không ghi vào $Error: chưa có lỗi nào thì đóng luôn, có lỗi trước đó thì không rõ vì sao dừng nên chỉ nói là dừng.
    /// Không bọc try/finally vì khi đó lỗi của một dòng làm bỏ các dòng sau.</summary>
    internal static string WindowsRun(string folder, string command, bool keepOpen)
    {
        command = command.Replace("\r\n", "\n");
        if (keepOpen) return Enter(folder) + "Invoke-Expression " + PowerShellText(command) + "\n";
        // Kết quả lấy ngay sau lệnh. Lệnh sai cú pháp hoặc tự return thì dòng đó không chạy, lúc đó lấy theo Invoke-Expression.
        return "$Error.Clear()\nfunction prompt { if ($Error.Count -eq 0) { [Environment]::Exit(1) }; " + WaitEnter("Lenh dung giua chung.") + " }\n" + Enter(folder) + "$ailaunchOk = $null\nInvoke-Expression " + PowerShellText(command + "\n$ailaunchOk = $?") + "\n" + """
            $ailaunchRan = $?
            if ($null -eq $ailaunchOk) { $ailaunchOk = $ailaunchRan }
            if (-not $ailaunchOk) {
            """ + " " + WaitEnter("Lenh bi loi.") + " }\nexit 0\n";
    }

    /// <summary>Kịch bản đi dưới dạng base64 nên dấu nháy và chấm phẩy không lọt vào bộ đọc lệnh của Windows Terminal.</summary>
    internal static string[] WindowsArguments(string script, bool stay) =>
        ["-NoLogo", .. stay ? ["-NoExit"] : Array.Empty<string>(), "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script))];

    internal static string WindowsLine(string folder, string command) => "Set-Location -LiteralPath " + PowerShellText(folder) + "; " + command;

    static string Existing(Project project, string folder) => Directory.Exists(folder) ? folder : throw Missing(project);

    static void WindowsTerminalRun(Project project, string folder, ProjectCommand? command, LaunchOptions options)
    {
        Existing(project, folder);
        string script = command is null ? WindowsShell(folder) : WindowsRun(folder, command.Command, options.KeepOpen);
        Show(options, project.Name + " · " + (command?.Label ?? "Terminal"), Pwsh,
            WindowsArguments(script, stay: true), folder);
    }

    static void WindowsEditor(Project project, string folder)
    {
        Existing(project, folder);
        // Mở thẳng Code.exe, không qua code.cmd, để tên thư mục không bị cmd.exe diễn giải.
        string? code = OnPath("code.cmd") is { } script ? Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(script))!, "Code.exe") : OnPath("code.exe");
        if (code is null || !File.Exists(code)) throw new LaunchProblem("Máy chưa có VS Code cho Windows.");
        try { Start(code, [folder]); }
        catch (Win32Exception ex) { throw new LaunchProblem("Chưa mở được VS Code. " + ex.Message); }
    }

    static async Task<IReadOnlyList<string>> WindowsMissingAsync(Project project, string folder)
    {
        Existing(project, folder);
        string script = Enter(folder) + string.Concat(project.Commands
            .Select(command => (command.Id, Name: Program.Match(command.Command).Groups[1].Value)).Where(command => command.Name.Length > 0)
            .Select(command => "if (-not (Get-Command " + PowerShellText(command.Name) + " -ErrorAction SilentlyContinue)) { "
                + PowerShellText(Mark + command.Id) + " }\n")) + "exit 0\n";
        try
        {
            var (code, output, _) = await HiddenProcess.RunAsync(new(Pwsh, WindowsArguments(script, stay: false)), 20);
            if (code != 0 || output is null) throw new LaunchProblem("Chưa kiểm tra được.");
            return [.. Encoding.UTF8.GetString(output).Split('\n').Select(line => line.Trim())
                .Where(line => line.StartsWith(Mark, StringComparison.Ordinal)).Select(line => line[Mark.Length..])];
        }
        catch (Win32Exception ex) { throw new LaunchProblem("Chưa chạy được PowerShell. " + ex.Message); }
        catch (TimeoutException) { throw new LaunchProblem("PowerShell phản hồi quá lâu."); }
    }
}
