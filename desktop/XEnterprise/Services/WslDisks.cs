using Microsoft.Win32;

namespace XEnterprise.Services;

/// <summary>Các bản Linux đã cài, đọc từ nơi WSL ghi đăng ký nên không phải khởi động bản nào.</summary>
static class WslDisks
{
    public static IReadOnlyList<(string Name, FileInfo Disk)> Find()
    {
        var found = new List<(string, FileInfo)>();
        if (!OperatingSystem.IsWindows()) return found;
        try
        {
            using var all = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
            foreach (string id in all?.GetSubKeyNames() ?? [])
            {
                using var one = all!.OpenSubKey(id);
                // Docker tự quản hai bản của nó.
                if (one?.GetValue("DistributionName") is not string name || one.GetValue("BasePath") is not string folder || name.StartsWith("docker-desktop", StringComparison.OrdinalIgnoreCase)) continue;
                found.Add((name, new(Path.Combine(folder.Replace(@"\\?\", ""), one.GetValue("VhdFileName") as string ?? "ext4.vhdx"))));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { }
        return found;
    }
}
