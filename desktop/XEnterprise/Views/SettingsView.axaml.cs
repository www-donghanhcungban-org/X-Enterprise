using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

public sealed partial class SettingsView : UserControl
{
    static readonly FilePickerFileType[] Lists = [new("Danh sách X-Launch") { Patterns = ["*.json"] }];

    public SettingsView() => InitializeComponent();
    public void FocusFirst() => Close.Focus();

    MainViewModel? Model => DataContext as MainViewModel;

    void OnScrim(object? sender, PointerPressedEventArgs e) => Model?.Escape();

    async void OnImport(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } provider) return;
        var found = await provider.OpenFilePickerAsync(new() { Title = "Nhập danh sách dự án", FileTypeFilter = Lists });
        if (found.Count == 1 && found[0].TryGetLocalPath() is { } path) Model?.Launch.Import(path);
    }

    async void OnExport(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } provider) return;
        var target = await provider.SaveFilePickerAsync(new() { Title = "Xuất danh sách dự án", SuggestedFileName = "x-launch-" + DateTime.Now.ToString("yyyy-MM-dd") + ".json", DefaultExtension = "json", FileTypeChoices = Lists });
        if (target?.TryGetLocalPath() is { } path) Model?.Launch.Export(path);
    }
}
