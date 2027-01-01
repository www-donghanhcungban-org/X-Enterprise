using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

public sealed partial class SettingsView : UserControl
{
    static readonly FilePickerFileType[] Lists = [new("Danh sách X-Launch") { Patterns = ["*.json"] }];

    public SettingsView() => InitializeComponent();

    void OnXData(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window owner) new XDataWindow().Show(owner);
    }

    /// <summary>Mở đúng mục của trang đang đứng.</summary>
    public void FocusFirst() => Show(Model?.Page switch { AppPage.Chat => 2, AppPage.Launch => 3, _ => 0 });

    void OnIndex(object? sender, RoutedEventArgs e) => Show(Index.Children.IndexOf((Control)sender!));

    void Show(int section)
    {
        UpdateLayout();
        // Tiêu điểm vào tiêu đề, không vào ô đầu: lăn chuột hay nhấn mũi tên trên ô đang có tiêu điểm là đổi thiết lập.
        ((Panel)Sections.Children[section]).Children[0].Focus();
        // Không dùng BringIntoView: nó chỉ cuộn vừa đủ thấy, tiêu đề mục sẽ nằm sát mép dưới.
        Scroller.Offset = new(0, Sections.Children[section].Bounds.Y);
    }

    void OnScrollKey(object? sender, KeyEventArgs e)
    {
        // Trong các ô điều khiển, phím này là của ô đó.
        if (e.Source is TextBlock) HelpView.ScrollByKey(Scroller, e);
    }

    void OnScroll(object? sender, ScrollChangedEventArgs e)
    {
        // Mục cuối cao ít nhất bằng khung nhìn, để mục nào cũng lên được mép trên và dải mục lục luôn chỉ đúng chỗ.
        ((Control)Sections.Children[^1]).MinHeight = Scroller.Viewport.Height;
        int current = 0;
        for (int i = 0; i < Sections.Children.Count; i++)
            if (Sections.Children[i].IsVisible && Sections.Children[i].Bounds.Y <= Scroller.Offset.Y + 40) current = i;
        for (int i = 0; i < Index.Children.Count; i++) Index.Children[i].Classes.Set("current", i == current);
    }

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
