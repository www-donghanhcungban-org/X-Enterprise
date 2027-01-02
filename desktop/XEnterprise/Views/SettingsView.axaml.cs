using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

public sealed partial class SettingsView : UserControl
{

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
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var picker = new XDataWindow { Title = "Nhập danh sách dự án", Extensions = [".json"] };
        if (await picker.ShowDialog<XDataRoot.FileRef?>(owner) is { } file) Model?.Launch.ImportFrom(picker.Store, file);
    }

    internal XDataRoot Vault { get; set; } = XDataRoot.ForUser();

    async void OnExport(object? sender, RoutedEventArgs e) => await ExportAsync();

    internal async Task ExportAsync()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        string name = "x-launch-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss") + ".json";
        var picker = new XDataWindow(Vault) { Title = "Xuất danh sách dự án", SaveName = name };
        if (await picker.ShowDialog<XDataRoot.FolderRef?>(owner) is { } folder) Model?.Launch.ExportTo(picker.Store, folder, picker.FileName);
    }
}
