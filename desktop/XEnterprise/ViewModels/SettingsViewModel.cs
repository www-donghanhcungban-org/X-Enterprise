using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using XEnterprise.Services;
using XEnterprise.Typing;

namespace XEnterprise.ViewModels;

/// <summary>Mỗi thay đổi có hiệu lực và được lưu ngay, không cần nút Lưu.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    readonly Settings settings;
    readonly TypingService typing;
    string server;

    internal SettingsViewModel(Settings settings, TypingService typing)
    {
        this.settings = settings;
        this.typing = typing;
        server = settings.Server;
        typing.Changed += () => OnPropertyChanged(nameof(TypingStatus));
    }

    public event Action? Changed;
    public ProviderOptions AI { get; init; } = new("");
    public UpdatesViewModel Updates { get; init; } = new();
    public bool AutoUpdate
    {
        get => settings.AutoUpdate;
        set
        {
            if (value == AutoUpdate) return;
            Set(AutoUpdate, value, v => settings.AutoUpdate = v);
            if (value) _ = Updates.UpdateAsync();
            else Updates.Cancel();
        }
    }
    public event Action? ServerChanged;
    public event Action<ThemeChoice>? ThemeChanged;

    void Set<T>(T old, T value, Action<T> assign, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(old, value)) return;
        assign(value);
        OnPropertyChanged(name);
        Changed?.Invoke();
    }

    public string Server
    {
        get => server;
        set
        {
            if (!SetProperty(ref server, value ?? "")) return;
            OnPropertyChanged(nameof(ServerProblem));
            OnPropertyChanged(nameof(HasServerProblem));
            if (LmStudioClient.ParseServer(server)?.ToString().TrimEnd('/') is not { } valid ||
                valid == settings.Server) return;
            settings.Server = valid;
            Changed?.Invoke();
            ServerChanged?.Invoke();
        }
    }
    public bool HasServerProblem => LmStudioClient.ParseServer(server) is null;
    public string ServerProblem => HasServerProblem
        ? "Chỉ nhận địa chỉ trên máy này, ví dụ " + LmStudioClient.DefaultServer + ". Đang giữ địa chỉ cũ." : "";

    public string Instructions
    {
        get => settings.Instructions;
        set => Set(settings.Instructions, value ?? "", v => settings.Instructions = v);
    }

    public double TextSize
    {
        get => settings.TextSize;
        set => Set(settings.TextSize, Math.Clamp(Math.Round(value), 12, 22), v => settings.TextSize = v);
    }

    public bool SaveHistory
    {
        get => settings.SaveHistory;
        set => Set(settings.SaveHistory, value, v => settings.SaveHistory = v);
    }

    public int ThemeIndex
    {
        get => (int)settings.Theme;
        set
        {
            if (!Enum.IsDefined((ThemeChoice)value)) return;
            Set((int)settings.Theme, value, v => settings.Theme = (ThemeChoice)v);
            ThemeChanged?.Invoke(settings.Theme);
        }
    }

    public int TypingIndex
    {
        get => (int)settings.Typing;
        set
        {
            if (!Enum.IsDefined((TypingMode)value)) return;
            Set((int)settings.Typing, value, v => settings.Typing = (TypingMode)v);
            typing.Apply();
        }
    }

    public bool AutoCorrect
    {
        get => settings.AutoCorrect;
        set { Set(settings.AutoCorrect, value, v => settings.AutoCorrect = v); typing.Apply(); }
    }

    public bool Sentences
    {
        get => settings.Sentences;
        set { Set(settings.Sentences, value, v => settings.Sentences = v); typing.Apply(); }
    }

    public bool Capitals
    {
        get => settings.Capitals;
        set { Set(settings.Capitals, value, v => settings.Capitals = v); typing.Apply(); }
    }

    public bool ModernTone
    {
        get => settings.ModernTone;
        set { Set(settings.ModernTone, value, v => settings.ModernTone = v); typing.Apply(); }
    }

    public string TypingStatus =>
        typing.RulesProblem is { } problem ? "Từ điển riêng của X-Typing có dòng chưa đúng. " + problem :
        !typing.Available ? "Đang tắt. Dùng bộ gõ khác của máy." :
        typing.Yielding ? "X-Typing đang chạy trên máy và tự gõ trong cửa sổ này. Bộ gõ tích hợp tạm nhường để không gõ đôi." :
        "Đang dùng X-Typing tích hợp, cùng quy tắc và từ điển riêng với ứng dụng X-Typing.";
}
