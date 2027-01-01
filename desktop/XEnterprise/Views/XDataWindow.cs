using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using XEnterprise.Services;

namespace XEnterprise.Views;

internal sealed class XDataWindow : Window
{
    // The desktop test profile can be redirected. The vault binding must stay per Windows user.
    readonly XDataRoot store = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "X-Enterprise", "XData"));
    readonly List<string> parts = [];
    readonly TextBlock heading = new() { FontSize = 22, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    readonly TextBlock status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    readonly StackPanel rows = new() { Spacing = 6 };
    readonly StackPanel actions = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    XDataRoot.Location? location;

    internal XDataWindow()
    {
        Title = "X-Data · X-Enterprise";
        Width = 740;
        Height = 540;
        MinWidth = 460;
        MinHeight = 320;
        var layout = new DockPanel { Margin = new Thickness(26) };
        var top = new StackPanel { Spacing = 14, Children = { heading, status, actions }, Margin = new Thickness(0,0,0,16) };
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
        layout.Children.Add(new ScrollViewer { Content = rows });
        Content = layout;
        Opened += (_, _) => Start();
    }

    static Button ActionButton(string label, Action run)
    {
        var button = new Button { Content = label };
        button.Click += (_, _) => run();
        return button;
    }

    void Start()
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)))
        {
            heading.Text = "X-Data cần hồ sơ Windows cục bộ";
            return;
        }
        if (store.Configured) { Run(() => { location = store.Load(); parts.Clear(); Browse(); }); return; }
        heading.Text = "Chọn nơi lưu X-Data";
        status.Text = "Chọn thư mục trên ổ NTFS cục bộ. Bản thử cá nhân chỉ duyệt danh sách, chưa mở hoặc sửa tệp.";
        actions.Children.Clear();
        actions.Children.Add(ActionButton("Chọn thư mục…", Pick));
    }

    async void Pick()
    {
        try
        {
            var result = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Chọn nơi lưu X-Data", AllowMultiple = false });
            if (result.Count != 1 || result[0].TryGetLocalPath() is not { } path) return;
            Run(() =>
            {
                var target = XDataRoot.Target(path);
                if (target.Length < 3 || !char.IsAsciiLetter(target[0]) || target[1..3] != @":\")
                    throw new IOException();
                var drive = new DriveInfo(target[..3]);
                if (drive.DriveType != DriveType.Fixed || drive.DriveFormat != "NTFS") throw new IOException();
                status.Text = $"Sẽ tạo kho trống tại {target} · Còn {FileText.Bytes(drive.AvailableFreeSpace)}";
                actions.Children.Clear();
                actions.Children.Add(ActionButton("Xác nhận", () => Run(() => { location = store.Create(target); Browse(); })));
                actions.Children.Add(ActionButton("Hủy", Start));
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Error(); }
    }

    void Run(Action run)
    {
        try { run(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Text.Json.JsonException) { Error(); }
    }

    void Error()
    {
        rows.Children.Clear();
        actions.Children.Clear();
        heading.Text = "Không thể truy cập X-Data";
        status.Text = "Kiểm tra đúng ổ, quyền truy cập và vị trí đã chọn. Kho mới cần thư mục trống.";
        actions.Children.Add(ActionButton("Thử lại", Start));
    }

    void Browse()
    {
        var items = store.List(location!, parts);
        heading.Text = string.Join("  ›  ", new[] { "X-Data" }.Concat(parts));
        status.Text = items.Length == 0 ? "Thư mục trống" : $"{items.Length} mục · Chỉ xem danh sách";
        actions.Children.Clear();
        if (parts.Count > 0) actions.Children.Add(ActionButton("Lên một cấp", () => Run(() => { parts.RemoveAt(parts.Count - 1); Browse(); })));
        actions.Children.Add(ActionButton("Làm mới", () => Run(Browse)));
        rows.Children.Clear();
        foreach (var item in items)
        {
            if (!item.Folder) { rows.Children.Add(new TextBlock { Text = item.Name, Margin = new Thickness(12,6) }); continue; }
            var folder = ActionButton(item.Name + "   ›", () => Run(() => { parts.Add(item.Name); Browse(); }));
            folder.HorizontalAlignment = HorizontalAlignment.Stretch;
            rows.Children.Add(folder);
        }
    }
}
