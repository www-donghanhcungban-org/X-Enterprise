using System.Text.RegularExpressions;
using XEnterprise.Services;

namespace XEnterprise.Launch;

/// <summary>Một thứ trên máy mà không thuộc dự án nào: máy chủ, trợ lý.</summary>
public sealed record LocalTool(string Id, string Group, string Name, string Detail, string Program, IReadOnlyList<string> Arguments, string Folder)
{
    public string About { get; init; } = "";
    /// <summary>Các tệp còn thiếu nên chưa mở được.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];
    public bool IsReady => Missing.Count == 0;
    public bool IsServer => Group == LocalTools.Servers;
    /// <summary>Trợ lý hồ sơ có trang riêng, không chạy trong terminal.</summary>
    public bool IsRecords => Id == LocalTools.Records;
}

/// <summary>
/// Tìm máy chủ và công cụ có sẵn trên máy. Chỉ xem tệp có tồn tại không và đọc tên Host trong ~/.ssh/config,
/// không đọc khoá, mật khẩu hay nội dung .env.
/// </summary>
public static partial class LocalTools
{
    internal const string Servers = "Máy chủ", Records = "ho-so", Qwen = "qwen";
    /// <summary>Tên AI.ps1 đặt cho model khi nạp.</summary>
    internal const string QwenModel = "xe-qwen35-9b";
    internal const string QwenScript = "AI.ps1";
    /// <summary>AI.ps1 chỉ mở máy chủ ở 127.0.0.1:1234. Đang đặt địa chỉ khác thì chạy nó cũng không nối được.</summary>
    internal static bool IsQwenServer(string server) => LmStudioClient.ParseServer(server) is { Port: 1234, Host: "127.0.0.1" or "localhost" };
    const string Tools = "Công cụ trên máy", Vps = @"C:\VPS";
    static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static readonly string PowerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
    static readonly string Ssh = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");

    public static string SshConfig => Path.Combine(Home, ".ssh", "config");

    // Tên bắt đầu bằng chữ hoặc số nên không thể thành một tuỳ chọn của ssh. Host có dấu * hay ? là khuôn mẫu, không phải máy chủ.
    // Chỉ chữ Host không phân biệt hoa thường: bật cho cả tên thì vài chữ Unicode giống k, i cũng lọt.
    [GeneratedRegex(@"\A\s*(?i:Host)\s+([A-Za-z0-9][A-Za-z0-9._-]{0,79})\s*(?:#.*)?\z")]
    private static partial Regex HostLine { get; }

    public static IReadOnlyList<LocalTool> Find()
    {
        if (!OperatingSystem.IsWindows()) return [];
        string[] lines = [];
        try { if (File.Exists(SshConfig)) lines = File.ReadAllLines(SshConfig); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return Find(path => path == Vps ? Directory.Exists(path) : File.Exists(path), lines, LocalStudio.Root);
    }

    /// <summary>Máy chủ và Qwen thiếu tệp vẫn có trong kết quả, kèm tên tệp thiếu để giao diện nói rõ lý do.</summary>
    internal static IReadOnlyList<LocalTool> Find(Func<string, bool> exists, IReadOnlyList<string> sshLines, string? root)
    {
        var found = new List<LocalTool>();
        string[] Lacking(params string[] paths) => [.. paths.Where(path => !exists(path))];
        // Ba máy chủ có tập lệnh kết nối riêng, giống bản X-Launch cũ. Máy không có thư mục này thì không liên quan tới chúng.
        foreach (var (id, name, folder, script, argument) in new[]
        {
            ("dhcb", "DHCB", "4CPUx24GB", Path.Combine(Vps, "Connect-Vps.ps1"), "dhcb"),
            ("vps-cu", "VPS cũ", "3CPUx3GB", Path.Combine(Vps, "Connect-Vps.ps1"), "vps-cu"),
            ("instabox", "Instabox", "INSTABOX.SH", Path.Combine(Vps, "INSTABOX.SH", "XAgent.ps1"), "Shell"),
        })
            if (exists(Vps))
                found.Add(new(id, Servers, name, folder, PowerShell, ["-NoProfile", "-NoExit", "-File", script, argument], Path.GetDirectoryName(script)!)
                {
                    About = "Kết nối bằng tập lệnh " + script + ".",
                    Missing = Lacking(Ssh, PowerShell, script, Path.Combine(Vps, folder, ".env")),
                });
        if (exists(Ssh))
            foreach (string alias in sshLines.Select(line => HostLine.Match(line)).Where(match => match.Success).Select(match => match.Groups[1].Value)
                .Except(found.Where(tool => tool.IsReady).Select(tool => tool.Id), StringComparer.OrdinalIgnoreCase).ToArray())
                found.Add(new("ssh:" + alias, Servers, alias, "SSH", Ssh, ["-o", "ForwardAgent=no", "-o", "ClearAllForwardings=yes", alias], Home)
                    { About = "Kết nối bằng OpenSSH, theo mục Host " + alias + " trong " + SshConfig + "." });

        string qwen = Path.Combine(Home, "LocalAI9B"), chat = Path.Combine(qwen, QwenScript);
        string data = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), pwsh = Path.Combine(data, "Microsoft", "WindowsApps", "pwsh.exe");
        // AI.ps1 khởi động LM Studio và đổi tuỳ chọn GPU trước khi nạp model, nên phải đủ model và công tắc 9B đang bật mới cho mở.
        found.Add(new(Qwen, Tools, "Qwen", "Nạp model và trò chuyện", pwsh, ["-NoProfile", "-File", chat, "Max", "-Interactive"], qwen)
        {
            Missing = Lacking(pwsh, chat, Path.Combine(qwen, "chat.py"), Path.Combine(data, "XMCP", "offline-ai", "lmstudio-9b.enabled"),
                Path.Combine(Home, ".lmstudio", "models", "unsloth", "Qwen3.5-9B-GGUF", "Qwen3.5-9B-Q5_K_M.gguf")),
        });
        if (root is not null && exists(Path.Combine(root, ".venv", "Scripts", "python.exe")) && exists(Path.Combine(root, "launcher", "records.py")))
            found.Add(new(Records, Tools, "Trợ lý hồ sơ", "Hỏi hồ sơ, bộ nhớ, tệp", "", [], root));
        return found;
    }
}
