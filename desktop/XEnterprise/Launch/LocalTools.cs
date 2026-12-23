using System.Text.RegularExpressions;
using XEnterprise.Services;

namespace XEnterprise.Launch;

/// <summary>Một thứ mở được trong terminal mà không thuộc dự án nào: máy chủ, trợ lý trên máy.</summary>
public sealed record LocalTool(string Id, string Group, string Name, string Detail, string Program, IReadOnlyList<string> Arguments, string Folder);

/// <summary>
/// Tìm máy chủ và công cụ có sẵn trên máy. Chỉ xem tệp có tồn tại không và đọc tên Host trong ~/.ssh/config,
/// không đọc khoá, mật khẩu hay nội dung .env. Thứ thiếu tệp thì không hiện.
/// </summary>
public static partial class LocalTools
{
    const string Servers = "Máy chủ", Tools = "Công cụ trên máy", Vps = @"C:\VPS";
    static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static readonly string PowerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
    static readonly string Ssh = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");

    public static string SshConfig => Path.Combine(Home, ".ssh", "config");

    // Tên bắt đầu bằng chữ hoặc số nên không thể thành một tuỳ chọn của ssh. Host có dấu * hay ? là khuôn mẫu, không phải máy chủ.
    [GeneratedRegex(@"\A\s*Host\s+([a-z0-9][a-z0-9._-]{0,79})\s*(?:#.*)?\z", RegexOptions.IgnoreCase)]
    private static partial Regex HostLine { get; }

    public static IReadOnlyList<LocalTool> Find()
    {
        if (!OperatingSystem.IsWindows()) return [];
        string[] lines = [];
        try { if (File.Exists(SshConfig)) lines = File.ReadAllLines(SshConfig); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return Find(File.Exists, lines, LocalStudio.Root);
    }

    internal static IReadOnlyList<LocalTool> Find(Func<string, bool> exists, IReadOnlyList<string> sshLines, string? root)
    {
        var found = new List<LocalTool>();
        // Ba máy chủ có tập lệnh kết nối riêng, giống bản X-Launch cũ.
        foreach (var (id, name, folder, script, argument) in new[]
        {
            ("dhcb", "DHCB", "4CPUx24GB", Path.Combine(Vps, "Connect-Vps.ps1"), "dhcb"),
            ("vps-cu", "VPS cũ", "3CPUx3GB", Path.Combine(Vps, "Connect-Vps.ps1"), "vps-cu"),
            ("instabox", "Instabox", "INSTABOX.SH", Path.Combine(Vps, "INSTABOX.SH", "XAgent.ps1"), "Shell"),
        })
            if (exists(Ssh) && exists(PowerShell) && exists(script) && exists(Path.Combine(Vps, folder, ".env")))
                found.Add(new(id, Servers, name, folder, PowerShell, ["-NoProfile", "-NoExit", "-File", script, argument], Path.GetDirectoryName(script)!));
        if (exists(Ssh))
            foreach (string alias in sshLines.Select(line => HostLine.Match(line)).Where(match => match.Success).Select(match => match.Groups[1].Value)
                .Except(found.Select(tool => tool.Id), StringComparer.OrdinalIgnoreCase).ToArray())
                found.Add(new("ssh:" + alias, Servers, alias, "SSH", Ssh, ["-o", "ForwardAgent=no", "-o", "ClearAllForwardings=yes", alias], Home));

        string qwen = Path.Combine(Home, "LocalAI9B"), chat = Path.Combine(qwen, "AI.ps1");
        string data = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), pwsh = Path.Combine(data, "Microsoft", "WindowsApps", "pwsh.exe");
        // AI.ps1 khởi động LM Studio và đổi tuỳ chọn GPU trước khi nạp model, nên phải đủ model và công tắc 9B đang bật mới cho mở.
        if (exists(pwsh) && exists(chat) && exists(Path.Combine(qwen, "chat.py")) && exists(Path.Combine(data, "XMCP", "offline-ai", "lmstudio-9b.enabled")) &&
            exists(Path.Combine(Home, ".lmstudio", "models", "unsloth", "Qwen3.5-9B-GGUF", "Qwen3.5-9B-Q5_K_M.gguf")))
            found.Add(new("qwen", Tools, "Qwen", "Nạp model và trò chuyện", pwsh, ["-NoProfile", "-File", chat, "Max", "-Interactive"], qwen));
        if (root is not null && Path.Combine(root, ".venv", "Scripts", "python.exe") is var python && exists(python) && exists(Path.Combine(root, "launcher", "knowledge.py")))
            found.Add(new("ho-so", Tools, "Trợ lý hồ sơ", "Hỏi hồ sơ dự án", python, ["-X", "utf8", "-m", "launcher.knowledge"], root));
        return found;
    }
}
