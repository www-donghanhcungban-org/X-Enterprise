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
    string[] parts = [];
    readonly TextBlock heading = new() { FontSize = 22, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    readonly TextBlock status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    // Chỉ dựng những dòng đang thấy: thư mục vài nghìn tệp không làm đứng cửa sổ.
    readonly ItemsControl rows = new() { ItemsPanel = new Avalonia.Controls.Templates.FuncTemplate<Panel?>(() => new VirtualizingStackPanel()) };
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
    /// <summary>Tăng mỗi khi màn hình chuyển sang việc khác, để danh sách đọc xong muộn không đè lên.</summary>
    int turn;
    /// <summary>Đang đọc thư mục ngoài luồng giao diện.</summary>
    internal bool IsReading { get; private set; }
    /// <summary>Số lượt đọc chưa dừng hẳn, kể cả lượt đã bị bỏ kết quả. Còn lượt nào thì tệp của kho còn bị giữ.</summary>
    internal int Reads { get; private set; }
    bool Picking => Extensions != null || SaveName != null;

    internal XDataWindow() : this(XDataRoot.ForUser()) { }

    internal XDataWindow(XDataRoot store)
    {
        this.store = store;
        Title = "x-workspaces · X-Enterprise";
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
        Closed += (_, _) => Leave();
    }

    void Leave()
    {
        turn++;
        IsReading = false;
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
            heading.Text = "x-workspaces cần hồ sơ Windows cục bộ";
            return;
        }
        location = null;
        Leave();
        Run(() =>
        {
            if (store.Configured)
            {
                location = store.Load();
                _ = BrowseAsync(Project == null ? [] : ["Projects", Project]);
                return;
            }
            if (Picking) { heading.Text = "Hãy chọn nơi lưu x-workspaces trong Cài đặt trước."; return; }
            heading.Text = "Chọn nơi lưu x-workspaces";
            status.Text = "Chọn thư mục x-workspaces đang có, hoặc nơi để tạo mới, trên ổ NTFS cục bộ. Bản thử cá nhân chỉ duyệt danh sách, chưa mở hoặc sửa tệp.";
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
                Title = location == null ? "Chọn nơi lưu x-workspaces" : "Kết nối lại kho x-workspaces đã chọn",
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
        Leave();
        var selected = store.Preview(path, location);
        heading.Text = location == null ? "Xác nhận nơi lưu" : "Kết nối lại đúng kho";
        var summary = location != null ? "Giữ nguyên tệp và quyền của kho cũ."
            : selected.Adopt ? "Dùng nguyên thư mục đang có, không chuyển, đổi tên hay xóa tệp. Chỉ tạo thêm thư mục con còn thiếu."
            : "Tạo 8 thư mục trống. Cần quyền tạo thư mục.";
        if (selected.InRepo) summary += " Thư mục nằm trong một kho mã Git: hub sẽ từ chối công cụ đọc kho mã đó, và hồ sơ phải nằm trong .gitignore.";
        status.Text = $"{selected.Path}\n{summary} Còn {FileText.Bytes(selected.FreeBytes)}.";
        actions.Children.Clear();
        actions.Children.Add(ActionButton("Xác nhận", () => Run(() =>
        {
            location = store.Confirm(selected);
            _ = BrowseAsync([]);
        })));
        actions.Children.Add(ActionButton("Hủy", Start));
    });

    void Run(Action run)
    {
        try { run(); }
        catch (Exception e) when (Expected(e)) { Error(); }
    }

    static bool Expected(Exception e) => e is IOException or UnauthorizedAccessException or ArgumentException
        or NotSupportedException or System.Text.Json.JsonException;

    void Error()
    {
        rows.ItemsSource = null;
        actions.Children.Clear();
        heading.Text = "Không thể truy cập x-workspaces";
        status.Text = "Kiểm tra đúng ổ, quyền truy cập và vị trí đã chọn. Kho mới cần thư mục trống, hoặc thư mục x-workspaces đã có projects hay office.";
        actions.Children.Add(ActionButton("Thử lại", Start));
        if (location != null && !Picking)
        {
            status.Text = "Kết nối ổ đĩa cũ hoặc chọn lại đúng kho đã đăng ký. Không thể dùng kho khác.";
            actions.Children.Add(ActionButton("Kết nối lại", Pick));
        }
    }

    // Danh sách cũ còn trên màn hình tới khi đọc xong. Bấm tiếp trong lúc đó thì lần bấm sau thắng.
    async Task BrowseAsync(string[] target)
    {
        Leave();
        int mine = turn;
        var root = location!;
        IsReading = true;
        Reads++;
        status.Text = "Đang đọc thư mục…";
        try
        {
            var (folder, items) = await Task.Run(() => store.Browse(root, target));
            if (mine != turn) return;
            IsReading = false;
            parts = target;
            Show(folder, items);
        }
        catch (Exception e) when (Expected(e))
        {
            if (mine != turn) return;
            IsReading = false;
            Error();
        }
        finally { Reads--; }
    }

    // Định danh lấy lúc liệt kê. Tệp bị tráo trước khi bấm thì không nhận.
    void Choose(XDataRoot.FolderRef folder, XDataRoot.Entry item)
    {
        try
        {
            var file = store.SelectFile(folder, item.Name);
            if (file.Identity == item.Identity) { Close(file); return; }
        }
        catch (Exception e) when (Expected(e)) { }
        status.Text = "Chưa chọn được tệp này. Tệp đã đổi từ lúc hiện danh sách hoặc không còn quyền. Bấm Làm mới rồi chọn lại.";
    }

    void Show(XDataRoot.FolderRef? here, XDataRoot.Entry[] items)
    {
        heading.Text = string.Join("  ›  ", new[] { VaultBrowser.Name }.Concat(parts));
        status.Text = items.Length == 0 ? "Thư mục trống" : $"{items.Length} mục · Chỉ xem danh sách";
        actions.Children.Clear();
        if (parts.Length > (Project == null ? 0 : 2))
            actions.Children.Add(ActionButton("Lên một cấp", () => _ = BrowseAsync(parts[..^1])));
        if (Picking)
        {
            status.Text = SaveName == null ? "Chọn tệp trong x-workspaces"
                : "Lưu tệp mới" + (Companions == 0 ? "" : " cùng " + Companions + " tệp kèm");
            nameBox.IsVisible = SaveName != null;
            if (SaveName != null && here != null) actions.Children.Add(ActionButton("Lưu tại đây", () => SaveHere(here)));
            actions.Children.Add(ActionButton("Hủy", Close));
        }
        actions.Children.Add(ActionButton("Làm mới", () => _ = BrowseAsync(parts)));
        rows.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<XDataRoot.Entry>((item, _) => item == null ? null : Row(here, item));
        rows.ItemsSource = items.Where(item => item.Folder || !Picking
            || here != null && Extensions?.Contains(Path.GetExtension(item.Name), StringComparer.OrdinalIgnoreCase) == true).ToArray();
    }

    Control Row(XDataRoot.FolderRef? here, XDataRoot.Entry item)
    {
        if (!item.Folder && !Picking) return new TextBlock { Text = item.Name, Margin = new Thickness(12, 6, 12, 12) };
        var button = item.Folder ? ActionButton(item.Name + "   ›", () => _ = BrowseAsync([.. parts, item.Name]))
            : ActionButton(item.Name, () => Choose(here!, item));
        button.Margin = new Thickness(0, 0, 0, 6);
        if (item.Folder) button.HorizontalAlignment = HorizontalAlignment.Stretch;
        return button;
    }
}
