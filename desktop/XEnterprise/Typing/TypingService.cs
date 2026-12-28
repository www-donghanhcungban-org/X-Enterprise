using Microsoft.Win32;
using XEnterprise.Services;
using XTyping;

namespace XEnterprise.Typing;

/// <summary>Trạng thái của ứng dụng X-Typing đang chạy riêng trên máy.</summary>
public interface ISystemTyping
{
    bool Running { get; }
    bool Vietnamese { get; }
    /// <summary>Từ điển riêng của X-Typing, rỗng nếu chưa có.</summary>
    string Rules();
}

public sealed class SystemTyping : ISystemTyping
{
    // Tên và khoá này do X-Typing đặt (MainWindow.cs). Chỉ đọc, không ghi.
    const string Mutex = @"Local\XTypingDesktop";

    public bool Running
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            try
            {
                if (!System.Threading.Mutex.TryOpenExisting(Mutex, out var mutex)) return false;
                mutex.Dispose();
                return true;
            }
            // Có mutex nhưng tiến trình kia chạy với quyền cao hơn.
            catch (UnauthorizedAccessException) { return true; }
            catch (IOException) { return false; }
        }
    }

    public bool Vietnamese
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return true;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\X-Typing");
                return !"0".Equals(key?.GetValue("Vietnamese"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                System.Security.SecurityException) { return true; }
        }
    }

    public string Rules()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "X-Typing", "words.txt");
        try
        {
            var file = new FileInfo(path);
            return file.Exists && file.Length < 1 << 20 ? File.ReadAllText(path) : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }
}

/// <summary>
/// Quyết định bộ gõ nào làm việc trong ứng dụng. Khi X-Typing đang chạy, nó đã ghép chữ cho mọi cửa sổ nên bộ gõ
/// tích hợp nhường; khi không, bộ gõ tích hợp lo việc gõ với cùng quy tắc và cùng từ điển riêng.
/// </summary>
internal sealed class TypingService
{
    readonly Settings settings;
    readonly ISystemTyping system;
    bool systemRunning, systemVietnamese = true;
    string? rules;
    // Lần sửa đã bị lấy lại thì không đề nghị nữa cho tới khi mở lại ứng dụng.
    readonly HashSet<string> declined = new(StringComparer.OrdinalIgnoreCase);

    public TypingService(Settings settings, ISystemTyping system)
    {
        this.settings = settings;
        this.system = system;
        Engine.Declined = (from, to) => declined.Add(from + ">" + to);
        Refresh();
    }

    public Bilingual Engine { get; } = new();
    public event Action? Changed;
    public string? RulesProblem { get; private set; }

    public bool SystemRunning => system.Running;
    /// <summary>X-Typing của máy đang giữ việc gõ.</summary>
    public bool Yielding => settings.Typing == TypingMode.Auto && systemRunning;
    /// <summary>Bộ gõ tích hợp đang ghép chữ.</summary>
    public bool Active => settings.Typing != TypingMode.Off && !Yielding && settings.Vietnamese;
    public bool Vietnamese => Yielding ? systemVietnamese : Active;
    /// <summary>Soát lại cả câu sau mỗi từ, ngay trong máy.</summary>
    public bool Sentences => settings.Sentences && settings.AutoCorrect;
    public bool IsDeclined(string from, string to) => declined.Contains(from + ">" + to);
    public bool Available => settings.Typing != TypingMode.Off;

    /// <summary>Đọc lại trạng thái X-Typing và thiết lập. Gọi khi cửa sổ được kích hoạt và theo nhịp chậm.</summary>
    public void Refresh()
    {
        bool running = system.Running, vietnamese = !running || system.Vietnamese;
        string latest = system.Rules();
        bool changed = running != systemRunning || vietnamese != systemVietnamese || latest != rules ||
            Engine.AutoCorrect != settings.AutoCorrect || Engine.Modern != settings.ModernTone ||
            Engine.Capitals != settings.Capitals;
        systemRunning = running;
        systemVietnamese = vietnamese;
        Engine.AutoCorrect = settings.AutoCorrect;
        Engine.Modern = settings.ModernTone;
        Engine.Capitals = settings.Capitals;
        if (latest != rules)
        {
            rules = latest;
            RulesProblem = null;
            // SetRules kiểm cả tệp trước khi thay, nên một dòng sai giữ nguyên từ điển đang dùng.
            try { Engine.SetRules(latest); }
            catch (FormatException ex) { RulesProblem = ex.Message; }
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>Ctrl+Space. False khi X-Typing của máy tự xử lý phím này.</summary>
    public bool Toggle()
    {
        if (Yielding || settings.Typing == TypingMode.Off) return false;
        settings.Vietnamese = !settings.Vietnamese;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Báo cho ô nhập và giao diện sau khi đổi thiết lập.</summary>
    public void Apply()
    {
        Refresh();
        Changed?.Invoke();
    }
}
