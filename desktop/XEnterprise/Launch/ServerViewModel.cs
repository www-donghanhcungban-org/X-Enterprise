using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace XEnterprise.Launch;

/// <summary>Trang của một máy chủ. Việc mở nằm ở <see cref="LaunchViewModel"/>, vì thanh bên cũng mở được.</summary>
public sealed partial class ServerViewModel(LaunchViewModel launch) : ObservableObject
{
    LocalTool? qwen;

    public LocalTool? Tool { get; private set; }
    public string Name => Tool?.Name ?? "";
    public string Detail => Tool?.Detail ?? "";
    public string About => Tool?.About ?? "";
    public bool IsMissing => Tool is { IsReady: false };
    public string Missing => string.Join("\n", Tool?.Missing ?? []);
    public string? Working => launch.Working;

    /// <summary>Vì sao chưa mở kèm Qwen được, null khi mở được.</summary>
    public string? QwenProblem => WhyNoQwen(qwen);
    internal static string? WhyNoQwen(LocalTool? qwen) => qwen is { IsReady: true } ? null
        : "Chưa mở được Qwen trên máy này." + (qwen is null ? "" : " Thiếu " + string.Join(", ", qwen.Missing) + ".");

    internal void Show(LocalTool tool, LocalTool? qwen)
    {
        Tool = tool;
        this.qwen = qwen;
        Refresh();
    }

    internal void Refresh()
    {
        // Mọi thứ trên trang đều tính từ hai mục trên.
        OnPropertyChanged(string.Empty);
        OpenCommand.NotifyCanExecuteChanged();
        OpenWithQwenCommand.NotifyCanExecuteChanged();
    }

    bool CanOpen => Tool is { IsReady: true } && launch.Working is null;
    bool CanOpenWithQwen => CanOpen && QwenProblem is null;

    [RelayCommand(CanExecute = nameof(CanOpen))]
    public Task OpenAsync() => launch.OpenToolAsync(Tool!);

    [RelayCommand(CanExecute = nameof(CanOpenWithQwen))]
    public Task OpenWithQwenAsync() => launch.OpenToolAsync(Tool!, withQwen: true);

    [RelayCommand]
    public void Edit() => launch.EditServers();
}
