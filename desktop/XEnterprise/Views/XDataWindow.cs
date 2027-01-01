using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using XEnterprise.Services;

namespace XEnterprise.Views;

internal sealed class XDataWindow : Window
{
    // The desktop test profile can be redirected. The vault binding must stay per Windows user.
    readonly XDataRoot store;
    readonly List<string> parts = [];
    readonly TextBlock heading = new() { FontSize = 22, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    readonly TextBlock status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    readonly StackPanel rows = new() { Spacing = 6 };
    readonly StackPanel actions = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    XDataRoot.Location? location;
    internal string[]? Extensions { get; init; }
    internal string? SaveName { get; init; }
    internal int Companions { get; init; }
    /// <summary>Tên người dùng đặt. Chỉ có nghĩa khi hộp đóng bằng "Lưu tại đây".</summary>
    internal string FileName { get; private set; } = "";
    readonly TextBox nameBox = new() { IsVisible = false };
    internal string? Project { get; init; }
    internal XDataRoot Store => store;
    bool Picking => Extensions != null || SaveName != null;

    internal XDataWindow() : this(XDataRoot.ForUser()) { }

    internal XDataWindow(XDataRoot store)
    {
        this.store = store;
        Title = "X-Data · X-Enterprise";
        Width = 740;
        Height = 540;
        MinWidth = 460;
        MinHeight = 320;
        var layout = new DockPanel { Margin = new Thickness(26) };
        var top = new StackPanel { Spacing = 14, Children = { heading, status, nameBox, actions }, Margin = new Thickness(0,0,0,16) };
        Avalonia.Automation.AutomationProperties.SetName(nameBox, "Tên tệp");
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
        layout.Children.Add(new ScrollViewer { Content = rows });
        Content = layout;
        Opened += (_, _) =>
        {
            nameBox.Text = SaveName;
            Start();
        };
    }

    // Giữ phần mở rộng của tệp gốc, để kết quả vẫn mở được bằng đúng chương trình.
    void SaveHere(XDataRoot.FolderRef folder)
    {
        string name = nameBox.Text?.Trim() ?? "";
        string extension = Path.GetExtension(SaveName!);
        if (name.Length > 0 && !name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) name += extension;
        if (!XDataRoot.Valid(name) || Path.GetFileNameWithoutExtension(name).Trim().Length == 0)
        {
            status.Text = "Tên tệp không dùng được. Bỏ các ký tự \\ / : * ? \" < > | và tên dành riêng của Windows.";
            return;
        }
        FileName = name;
        Close(folder);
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
        location = null;
        Run(() =>
        {
            if (store.Configured)
            {
                location = store.Load();
                parts.Clear();
                if (Project != null) parts.AddRange(["Projects", Project]);
                Browse();
                return;
            }
            if (Picking) { heading.Text = "Hãy chọn nơi lưu X-Data trong Cài đặt trước."; return; }
            heading.Text = "Chọn nơi lưu X-Data";
            status.Text = "Chọn thư mục trên ổ NTFS cục bộ. Bản thử cá nhân chỉ duyệt danh sách, chưa mở hoặc sửa tệp.";
            actions.Children.Clear();
            actions.Children.Add(ActionButton("Chọn thư mục…", Pick));
        });
    }

    async void Pick()
    {
        try
        {
            if (store.Configured != (location != null) || (location != null && store.Load() != location)) { Start(); return; }
            var result = await StorageProvider.OpenFolderPickerAsync(new()
            {
                Title = location == null ? "Chọn nơi lưu X-Data" : "Kết nối lại kho X-Data đã chọn",
                AllowMultiple = false
            });
            if (result.Count != 1 || result[0].TryGetLocalPath() is not { } path || !IsVisible) return;
            Preview(path);
        }
        catch (OperationCanceledException) { Start(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Error(); }
    }

    internal void Preview(string path) => Run(() =>
    {
        var selected = store.Preview(path, location);
        heading.Text = location == null ? "Xác nhận nơi lưu" : "Kết nối lại đúng kho";
        var summary = location == null ? "Tạo 8 thư mục trống. Cần quyền tạo thư mục." : "Giữ nguyên tệp và quyền của kho cũ.";
        status.Text = $"{selected.Path}\n{summary} Còn {FileText.Bytes(selected.FreeBytes)}.";
        actions.Children.Clear();
        actions.Children.Add(ActionButton("Xác nhận", () => Run(() =>
        {
            location = store.Confirm(selected);
            parts.Clear();
            Browse();
        })));
        actions.Children.Add(ActionButton("Hủy", Start));
    });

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
        if (location != null && !Picking)
        {
            status.Text = "Kết nối ổ đĩa cũ hoặc chọn lại đúng kho đã đăng ký. Không thể dùng kho khác.";
            actions.Children.Add(ActionButton("Kết nối lại", Pick));
        }
    }

    void Browse()
    {
        var items = store.List(location!, parts);
        heading.Text = string.Join("  ›  ", new[] { "X-Data" }.Concat(parts));
        status.Text = items.Length == 0 ? "Thư mục trống" : $"{items.Length} mục · Chỉ xem danh sách";
        actions.Children.Clear();
        if (parts.Count > (Project == null ? 0 : 2))
            actions.Children.Add(ActionButton("Lên một cấp", () => Run(() => { parts.RemoveAt(parts.Count - 1); Browse(); })));
        if (Picking)
        {
            status.Text = SaveName == null ? "Chọn tệp trong X-Data"
                : "Lưu tệp mới" + (Companions == 0 ? "" : " cùng " + Companions + " tệp kèm");
            nameBox.IsVisible = SaveName != null;
            if (SaveName != null && parts.Count > 0)
            {
                var destination = store.SelectFolder(location!, [.. parts]);
                actions.Children.Add(ActionButton("Lưu tại đây", () => SaveHere(destination)));
            }
            actions.Children.Add(ActionButton("Hủy", Close));
        }
        actions.Children.Add(ActionButton("Làm mới", () => Run(Browse)));
        rows.Children.Clear();
        foreach (var item in items)
        {
            if (Picking && !item.Folder)
            {
                if (Extensions?.Contains(Path.GetExtension(item.Name), StringComparer.OrdinalIgnoreCase) == true)
                {
                    var file = store.SelectFile(store.SelectFolder(location!, [.. parts]), item.Name);
                    rows.Children.Add(ActionButton(item.Name, () => Close(file)));
                }
                continue;
            }
            if (!item.Folder) { rows.Children.Add(new TextBlock { Text = item.Name, Margin = new Thickness(12,6) }); continue; }
            var folder = ActionButton(item.Name + "   ›", () => Run(() => { parts.Add(item.Name); Browse(); }));
            folder.HorizontalAlignment = HorizontalAlignment.Stretch;
            rows.Children.Add(folder);
        }
    }
}
