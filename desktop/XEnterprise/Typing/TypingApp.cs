using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;

namespace XEnterprise.Typing;

internal static class TypingApp
{
    internal const string FileName = "X-Typing.exe";

    internal static bool ValidPath(string? path) =>
        path is not null && Path.IsPathFullyQualified(path) &&
        (!OperatingSystem.IsWindows() || path is [var drive, ':', ..] && char.IsAsciiLetter(drive)) &&
        string.Equals(Path.GetFileName(path), FileName, StringComparison.OrdinalIgnoreCase);

    internal static ProcessStartInfo StartInfo(string path)
    {
        if (!ValidPath(path)) throw new InvalidDataException();
        var start = new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path)! };
        // Ứng dụng ngoài chỉ cần môi trường Windows và hồ sơ. Không truyền khóa của hub, CAD hoặc AI.
        start.Environment.Clear();
        foreach (var name in new[] { "SystemRoot", "WINDIR", "TEMP", "TMP", "USERPROFILE", "USERNAME",
            "APPDATA", "LOCALAPPDATA", "ProgramData", "ProgramFiles", "ProgramFiles(x86)", "CommonProgramFiles" })
            if (Environment.GetEnvironmentVariable(name) is { } value) start.Environment[name] = value;
        return start;
    }

    // Giữ tệp mở khi đối chiếu và khởi động. Sau OTA, người dùng chọn lại bản đã thay.
    internal static string? Start(string path, string? expected)
    {
        var start = StartInfo(path);
        using var file = File.OpenRead(path);
        if (file.Length is <= 0 or > 16 * 1024 * 1024) throw new InvalidDataException();
        var hash = Convert.ToHexString(SHA256.HashData(file));
        if (expected != null && hash != expected) return null;
        if (AssemblyName.GetAssemblyName(path).Name != "X-Typing") throw new InvalidDataException();
        using var process = Process.Start(start) ?? throw new InvalidOperationException();
        return hash;
    }
}
