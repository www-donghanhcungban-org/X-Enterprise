using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XEnterprise.Services;

namespace XEnterprise.ViewModels;

public enum SortKey { Name, Modified, Type, Size }

public sealed record Crumb(string Name, string Path);

public sealed record Place(string Name, string Path, FileKind Kind, bool Pinned);

/// <summary>Một tab: thư mục đang xem, lịch sử đi lại, cách sắp xếp và bộ lọc riêng.</summary>
public sealed partial class FolderTab : ObservableObject, IDisposable
{
    /// <summary>Trang “Máy này”: danh sách ổ đĩa.</summary>
    public const string Home = "";

    static readonly StringComparer Natural =
        StringComparer.Create(Vietnamese.Culture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    readonly IFiles files;
    readonly Stack<string> back = new(), forward = new();
    IReadOnlyList<FileItem> all = [];
    CancellationTokenSource? loading;
    FileSystemWatcher? watcher;
    DispatcherTimer? settle;
    bool showHidden;

    internal FolderTab(IFiles files, string path, bool showHidden)
    {
        this.files = files;
        this.showHidden = showHidden;
        Path = path;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Crumbs), nameof(IsHome), nameof(CanGoUp))]
    public partial string Path { get; private set; }

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial string? Problem { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(EmptyText))]
    public partial IReadOnlyList<FileItem> Items { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    public partial IReadOnlyList<FileItem> Selected { get; set; } = [];

    [ObservableProperty]
    public partial string Filter { get; set; } = "";
    partial void OnFilterChanged(string value) => Arrange();

    [ObservableProperty]
    public partial SortKey Sort { get; private set; }

    [ObservableProperty]
    public partial bool Descending { get; private set; }

    /// <summary>Mục cần chọn sau khi danh sách thay đổi: thư mục vừa rời khỏi, tệp vừa đổi tên.</summary>
    public string? Reveal { get; set; }

    public bool IsHome => Path == Home;
    public string Title => IsHome ? "Máy này" : NameOf(Path);
    public bool CanGoBack => back.Count > 0;
    public bool CanGoForward => forward.Count > 0;
    public bool CanGoUp => !IsHome;
    public bool IsEmpty => Items.Count == 0 && !IsLoading && Problem is null;
    public string EmptyText => all.Count == 0 ? "Thư mục này trống."
        : Filter.Trim().Length > 0 ? "Không có mục nào khớp bộ lọc. Có thể gõ không dấu."
        : "Chỉ có tệp ẩn. Bật Hiện tệp ẩn để xem.";

    public string Status
    {
        get
        {
            if (Selected.Count == 0) return Items.Count.ToString("N0", Vietnamese.Culture) + " mục";
            long size = Selected.Sum(item => item.Size ?? 0);
            return "Đã chọn " + Selected.Count.ToString("N0", Vietnamese.Culture) + " / " + Items.Count.ToString("N0", Vietnamese.Culture) +
                " mục" + (Selected.All(item => item.Size is not null) ? "  ·  " + FileText.Bytes(size) : "");
        }
    }

    public IReadOnlyList<Crumb> Crumbs
    {
        get
        {
            var crumbs = new List<Crumb>();
            for (string? at = IsHome ? null : Path; at is not null; at = System.IO.Path.GetDirectoryName(at))
                crumbs.Insert(0, new Crumb(NameOf(at), at));
            crumbs.Insert(0, new Crumb("Máy này", Home));
            return crumbs;
        }
    }

    static string NameOf(string path) =>
        System.IO.Path.GetFileName(path) is { Length: > 0 } name ? name : path.TrimEnd('\\', '/') is { Length: > 0 } root ? root : path;

    public Task GoAsync(string path)
    {
        if (path == Path) return RefreshAsync();
        back.Push(Path);
        forward.Clear();
        return ShowAsync(path);
    }

    public Task BackAsync() => Step(back, forward);
    public Task ForwardAsync() => Step(forward, back);

    Task Step(Stack<string> from, Stack<string> to)
    {
        if (!from.TryPop(out string? path)) return Task.CompletedTask;
        to.Push(Path);
        Reveal = Path;
        return ShowAsync(path);
    }

    public Task UpAsync()
    {
        if (IsHome) return Task.CompletedTask;
        string child = Path;
        var going = GoAsync(System.IO.Path.GetDirectoryName(Path) ?? Home);
        Reveal = child;
        return going;
    }

    Task ShowAsync(string path)
    {
        Path = path;
        Filter = "";
        all = [];
        Arrange();
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
        return RefreshAsync();
    }

    /// <summary>Đọc lại thư mục. Lần gọi sau cùng thắng, nên đổi thư mục nhanh không hiện nhầm danh sách cũ.</summary>
    public async Task RefreshAsync()
    {
        loading?.Cancel();
        var mine = loading = new CancellationTokenSource();
        string path = Path;
        IsLoading = true;
        try
        {
            var found = path == Home ? await Task.Run(files.Drives) : await files.ListAsync(path, mine.Token);
            if (mine != loading) return;
            all = found;
            Problem = null;
            Watch();
        }
        catch (OperationCanceledException) { return; }
        catch (FileProblem problem)
        {
            if (mine != loading) return;
            all = [];
            Problem = problem.Message;
        }
        IsLoading = false;
        Arrange();
    }

    internal void SetHidden(bool show) { showHidden = show; Arrange(); }

    public void SortBy(SortKey key)
    {
        Descending = key == Sort && !Descending;
        Sort = key;
        Arrange();
    }

    void Arrange()
    {
        string wanted = Vietnamese.Fold(Filter.Trim());
        var shown = all.Where(item => (showHidden || !item.Hidden) &&
            (wanted.Length == 0 || Vietnamese.Fold(item.Name).Contains(wanted, StringComparison.Ordinal)));
        // Thư mục luôn đứng trước; trùng khoá thì theo tên để thứ tự không nhảy.
        var grouped = shown.OrderByDescending(item => item.IsFolder);
        var sorted = Sort switch
        {
            SortKey.Modified => Descending ? grouped.ThenByDescending(i => i.Modified) : grouped.ThenBy(i => i.Modified),
            SortKey.Size => Descending ? grouped.ThenByDescending(i => i.Size) : grouped.ThenBy(i => i.Size),
            SortKey.Type => Descending ? grouped.ThenByDescending(i => i.Type, Natural) : grouped.ThenBy(i => i.Type, Natural),
            _ => Descending ? grouped.ThenByDescending(i => i.Name, Natural) : grouped,
        };
        var next = sorted.ThenBy(i => i.Name, Natural).ToArray();
        if (!next.SequenceEqual(Items)) Items = next;
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(Status));
    }

    /// <summary>Theo dõi thay đổi từ ứng dụng khác. Chỉ tab đang xem mới theo dõi.</summary>
    internal void Watch()
    {
        watcher?.Dispose();
        watcher = null;
        if (!IsCurrent || IsHome) return;
        try
        {
            var next = new FileSystemWatcher(Path)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            next.Created += OnDiskChanged;
            next.Deleted += OnDiskChanged;
            next.Changed += OnDiskChanged;
            next.Renamed += OnDiskChanged;
            next.EnableRaisingEvents = true;
            watcher = next;
        }
        // Ổ mạng và WSL có thể không hỗ trợ theo dõi; F5 vẫn dùng được.
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException) { }
    }

    void OnDiskChanged(object sender, FileSystemEventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        if (sender != watcher) return;
        // Chép nhiều tệp phát ra hàng nghìn sự kiện; đọc lại nhiều nhất hai lần mỗi giây.
        settle ??= new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (timer, tick) =>
        {
            ((DispatcherTimer)timer!).Stop();
            _ = RefreshAsync();
        });
        if (!settle.IsEnabled) settle.Start();
    });

    public void Dispose()
    {
        loading?.Cancel();
        settle?.Stop();
        watcher?.Dispose();
        watcher = null;
    }
}

/// <summary>Trình duyệt tệp nhiều tab.</summary>
public sealed partial class FilesViewModel : ObservableObject, IDisposable
{
    const int MostTabs = 50;

    readonly IFiles files;
    readonly Settings settings;
    readonly Action save;
    readonly Action<string, string?, Action?> toast;
    readonly Stack<string> closed = new();
    /// <summary>Tab nền mở gần nhất từ tab hiện tại, để tab nền kế tiếp đứng ngay sau nó.</summary>
    FolderTab? lastBehind;

    internal FilesViewModel(IFiles files, Settings settings, Action save, Action<string, string?, Action?> toast)
    {
        this.files = files;
        this.settings = settings;
        this.save = save;
        this.toast = toast;
        foreach (string path in settings.Tabs.Take(MostTabs)) Tabs.Add(new FolderTab(files, path, settings.ShowHidden));
        if (Tabs.Count == 0) Tabs.Add(new FolderTab(files, FolderTab.Home, settings.ShowHidden));
        Current = Tabs[Math.Clamp(settings.Tab, 0, Tabs.Count - 1)];
        BuildPlaces();
    }

    public ObservableCollection<FolderTab> Tabs { get; } = [];
    public ObservableCollection<object> Places { get; } = [];

    [ObservableProperty]
    public partial FolderTab Current { get; private set; }
    partial void OnCurrentChanged(FolderTab oldValue, FolderTab newValue)
    {
        if (oldValue is not null) { oldValue.IsCurrent = false; oldValue.Watch(); }
        newValue.IsCurrent = true;
        lastBehind = null;
        IsEditingPath = false;
        _ = newValue.RefreshAsync();
    }

    /// <summary>Cửa sổ chủ của hộp thoại Windows khi chép, chuyển, xoá.</summary>
    public nint Owner { get; set; }

    public bool ShowHidden
    {
        get => settings.ShowHidden;
        set
        {
            if (value == settings.ShowHidden) return;
            settings.ShowHidden = value;
            foreach (var tab in Tabs) tab.SetHidden(value);
            OnPropertyChanged();
            save();
        }
    }

    // ---- Tab ----

    void Remember()
    {
        settings.Tabs = [.. Tabs.Select(tab => tab.Path)];
        settings.Tab = Tabs.IndexOf(Current);
        save();
    }

    public void Activate(FolderTab tab)
    {
        if (tab == Current) return;
        Current = tab;
        Remember();
    }

    [RelayCommand]
    public void NewTab() => OpenTab(FolderTab.Home);

    public void OpenTab(string path, bool activate = true)
    {
        if (Tabs.Count >= MostTabs) { toast("Đã mở " + MostTabs + " tab. Đóng bớt để mở thêm.", null, null); return; }
        var tab = new FolderTab(files, path, settings.ShowHidden);
        int after = lastBehind is null ? -1 : Tabs.IndexOf(lastBehind);
        Tabs.Insert((after < 0 || activate ? Tabs.IndexOf(Current) : after) + 1, tab);
        if (activate) Current = tab;
        else lastBehind = tab;
        Remember();
    }

    [RelayCommand]
    public void CloseTab(FolderTab? tab)
    {
        tab ??= Current;
        int index = Tabs.IndexOf(tab);
        if (index < 0) return;
        closed.Push(tab.Path);
        if (Tabs.Count == 1) Tabs.Add(new FolderTab(files, FolderTab.Home, settings.ShowHidden));
        if (tab == Current) Current = Tabs[index + 1 < Tabs.Count ? index + 1 : index - 1];
        Tabs.Remove(tab);
        tab.Dispose();
        Remember();
    }

    [RelayCommand]
    public void ReopenTab()
    {
        if (closed.TryPop(out string? path)) OpenTab(path);
    }

    public void StepTab(int step) => Activate(Tabs[(Tabs.IndexOf(Current) + step + Tabs.Count) % Tabs.Count]);

    /// <summary>Ctrl+1 đến Ctrl+8 theo vị trí, Ctrl+9 là tab cuối.</summary>
    public void PickTab(int number)
    {
        if (number == 9) Activate(Tabs[^1]);
        else if (number <= Tabs.Count) Activate(Tabs[number - 1]);
    }

    public void MoveTab(FolderTab tab, int index)
    {
        int from = Tabs.IndexOf(tab);
        if (from < 0 || index < 0 || index >= Tabs.Count || from == index) return;
        Tabs.Move(from, index);
        Remember();
    }

    // ---- Đi lại ----

    [ObservableProperty]
    public partial bool IsEditingPath { get; set; }

    [RelayCommand]
    public async Task GoAsync(string path) { await Current.GoAsync(path); Remember(); }

    [RelayCommand]
    public async Task BackAsync() { await Current.BackAsync(); Remember(); }

    [RelayCommand]
    public async Task ForwardAsync() { await Current.ForwardAsync(); Remember(); }

    [RelayCommand]
    public async Task UpAsync() { await Current.UpAsync(); Remember(); }

    [RelayCommand]
    public Task RefreshAsync() { BuildPlaces(); return Current.RefreshAsync(); }

    [RelayCommand]
    public void SortBy(SortKey key) => Current.SortBy(key);

    /// <summary>Đường dẫn gõ hoặc dán. Đường dẫn tới tệp thì mở thư mục chứa nó và chọn tệp. True nếu đi được.</summary>
    public async Task<bool> GoToTextAsync(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) { IsEditingPath = false; return false; }
        if (FileText.Clean(text) is not { } path)
        {
            toast("Hãy nhập đường dẫn đầy đủ, ví dụ C:\\X-Enterprise.", null, null);
            return false;
        }
        var tab = Current;
        // Ổ mạng tắt có thể treo vài giây, nên hỏi ngoài luồng giao diện.
        var (folder, file) = await Task.Run(() => (files.FolderExists(path), files.FileExists(path)));
        if (!folder && !file) { toast("Không thấy “" + path + "”.", null, null); return false; }
        IsEditingPath = false;
        string? reveal = folder ? null : path;
        var going = tab.GoAsync(folder ? path : Path.GetDirectoryName(path)!);
        tab.Reveal = reveal;
        await going;
        Remember();
        return true;
    }

    [RelayCommand]
    public async Task OpenAsync(FileItem? item)
    {
        if (item is null) return;
        if (item.IsFolder) { await GoAsync(item.Path); return; }
        await Try(() => { files.Open(item.Path); return Task.CompletedTask; });
    }

    // ---- Thao tác tệp ----

    /// <summary>Đường dẫn các mục đang chọn, trừ ổ đĩa.</summary>
    public string[] Movable() => [.. Current.Selected.Where(item => item.Kind != FileKind.Drive).Select(item => item.Path)];

    public void Say(string text) => toast(text, null, null);

    /// <summary>True khi Windows đã làm xong, false khi người dùng hủy hoặc có lỗi.</summary>
    public async Task<bool> PasteAsync(IReadOnlyList<string> paths, bool move)
    {
        if (Current.IsHome) { Say("Mở một thư mục rồi mới dán."); return false; }
        string folder = Current.Path;
        // Chuyển vào đúng chỗ cũ là không làm gì.
        if (move && paths.All(p => string.Equals(Path.GetDirectoryName(p), folder, StringComparison.OrdinalIgnoreCase))) return false;
        bool done = false;
        await Try(async () => done = await files.TransferAsync(paths, folder, move, Owner));
        await Current.RefreshAsync();
        return done;
    }

    [RelayCommand]
    public Task RecycleAsync()
    {
        string[] paths = Movable();
        if (paths.Length == 0) return Task.CompletedTask;
        return Try(async () =>
        {
            if (await files.RecycleAsync(paths, Owner))
                toast("Đã đưa " + (paths.Length == 1 ? "“" + Path.GetFileName(paths[0]) + "”" : paths.Length + " mục") + " vào Thùng rác.", null, null);
            await Current.RefreshAsync();
        });
    }

    /// <summary>Trả đường dẫn thư mục mới để giao diện mở ô đổi tên.</summary>
    public async Task<string?> CreateFolderAsync()
    {
        if (Current.IsHome) return null;
        string? made = null;
        await Try(async () =>
        {
            made = files.CreateFolder(Current.Path);
            Current.Reveal = made;
            await Current.RefreshAsync();
        });
        return made;
    }

    public async Task<bool> RenameAsync(FileItem item, string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name == item.Name || item.Kind == FileKind.Drive) return true;
        return await Try(async () =>
        {
            Current.Reveal = files.Rename(item.Path, name);
            await Current.RefreshAsync();
        });
    }

    async Task<bool> Try(Func<Task> action)
    {
        try { await action(); return true; }
        catch (FileProblem problem) { toast(problem.Message, null, null); return false; }
    }

    // ---- Thanh bên ----

    void BuildPlaces()
    {
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var rows = new List<object> { new Place("Máy này", FolderTab.Home, FileKind.Drive, false) };
        foreach (var (name, path) in new[]
        {
            ("Màn hình nền", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
            ("Tài liệu", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            ("Tải xuống", Path.Combine(user, "Downloads")),
            ("Ảnh", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
            ("Video", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)),
        })
            if (path.Length > 0 && files.FolderExists(path)) rows.Add(new Place(name, path, FileKind.Folder, false));
        if (settings.Pins.Count > 0)
        {
            rows.Add(new GroupHeader("Đã ghim"));
            rows.AddRange(settings.Pins.Select(path => new Place(Path.GetFileName(path) is { Length: > 0 } name ? name : path, path, FileKind.Folder, true)));
        }
        if (rows.SequenceEqual(Places)) return;
        Places.Clear();
        foreach (var row in rows) Places.Add(row);
    }

    public bool IsPinned(string path) => settings.Pins.Contains(path, StringComparer.OrdinalIgnoreCase);

    public void TogglePin(string path)
    {
        if (path.Length == 0) return;
        if (settings.Pins.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) == 0) settings.Pins.Add(path);
        BuildPlaces();
        save();
    }

    public void Dispose()
    {
        foreach (var tab in Tabs) tab.Dispose();
    }
}
