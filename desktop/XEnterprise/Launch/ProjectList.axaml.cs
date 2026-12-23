using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using XEnterprise.Typing;

namespace XEnterprise.Launch;

/// <summary>Danh sách dự án ở thanh bên.</summary>
public sealed partial class ProjectList : UserControl
{
    public ProjectList() => InitializeComponent();

    /// <summary>Đã chọn xong ở đây, tiêu điểm chuyển sang trang bên cạnh.</summary>
    public event EventHandler? Picked;

    LaunchViewModel? Model => DataContext as LaunchViewModel;
    static ProjectRow? RowOf(object? sender) => (sender as StyledElement)?.DataContext as ProjectRow;

    public void FocusSearch() => Dispatcher.UIThread.Post(() => { ProjectSearch.Focus(); ProjectSearch.SelectAll(); });

    void OnSearchKey(object? sender, KeyEventArgs e) => SearchKeys.ToResults(e, ProjectSearch, Results);

    void OnAdd(object? sender, RoutedEventArgs e) => Picked?.Invoke(this, EventArgs.Empty);

    void OnClean(object? sender, RoutedEventArgs e) => Picked?.Invoke(this, EventArgs.Empty);

    void OnSelect(object? sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        Model?.Select(row.Project);
        Picked?.Invoke(this, EventArgs.Empty);
    }

    void OnTool(object? sender, RoutedEventArgs e)
    {
        if ((sender as StyledElement)?.DataContext is ToolRow row) _ = Model?.OpenToolAsync(row.Tool);
    }

    void OnOpenTapped(object? sender, TappedEventArgs e) => OnOpen(sender, e);

    void OnOpen(object? sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        _ = Model?.OpenDefaultAsync(row.Project);
        Picked?.Invoke(this, EventArgs.Empty);
    }
}
