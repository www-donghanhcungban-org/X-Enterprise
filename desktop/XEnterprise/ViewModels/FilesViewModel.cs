using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XEnterprise.Services;

namespace XEnterprise.ViewModels;

public enum SortKey { Name, Modified, Type, Size }

public sealed record Crumb(string Name, string Path);

public sealed partial class Place(string name, string path, FileKind kind, bool pinned) : ObservableObject
{
    public string Name => name;
    public string Path => path;
    public FileKind Kind => kind;
    public bool Pinned => pinned;

    /// <summary>Tab hiện tại đang mở đúng thư mục này.</summary>
    [ObservableProperty]
    public partial bool IsHere { get; set; }
}

/// <summary>Khung xem trước của mục đang chọn.</summary>
public sealed record PreviewCard(FileItem? Item, string Title, FileKind Kind)
{
    public Avalonia.Media.Imaging.Bitmap? Picture { get; init; }
    public string? Text { get; init; }
    public string? Note { get; init; }
    public IReadOnlyList<PreviewFact> Facts { get; init; } = [];
    /// <summary>Đã có nội dung cuối cùng, không còn gì đang đọc.</summary>
    public bool IsReady { get; init; }
    public bool HasNoContent => Picture is null && Text is null;
    /// <summary>Mã nguồn và bảng giữ nguyên dòng, văn bản thường thì xuống dòng theo bề rộng khung.</summary>
    bool KeepsLines => Kind is FileKind.Code or FileKind.Sheet;
    public Avalonia.Media.TextWrapping Wrapping => KeepsLines ? Avalonia.Media.TextWrapping.NoWrap : Avalonia.Media.TextWrapping.Wrap;
    public Avalonia.Controls.Primitives.ScrollBarVisibility Sideways =>
        KeepsLines ? Avalonia.Controls.Primitives.ScrollBarVisibility.Auto : Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
}

/// <summary>Một tab: thư mục đang xem, lịch sử đi lại, cách sắp xếp và bộ lọc riêng.</summary>
public sealed partial class FolderTab : ObservableObject, IDisposable
{
    /// <summary>Trang “Máy này”: danh sách ổ đĩa.</summary>
    public const string Home = "";

    static readonly StringComparer Natural =
        StringComparer.Create(Vietnamese.Culture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    readonly IFiles files;
    readonly Stack<string> back = new(), forward = new();
    IReadOnlyList<FileItem> all = [], found = [];
    CancellationTokenSource? loading, searching;
    FileSystemWatcher? watcher;
    DispatcherTimer? settle;
    // Sự kiện của ổ đĩa tới từ luồng khác, có khi sau lúc giao diện đã đóng. Hỏi Dispatcher.UIThread từ đó có thể nhận nhầm luồng ấy làm luồng giao diện.
    readonly Dispatcher ui = Dispatcher.UIThread;
    TimeSpan took;
    bool showHidden;
    /// <summary>Số thư mục con mà lượt tìm gần nhất không đọc được.</summary>
    int unread;
    /// <summary>Đã đọc xong thư mục này ít nhất một lần. Trước đó chưa biết có bao nhiêu mục.</summary>
    bool known;
    /// <summary>Thư mục trong kho đang mở đúng là mục mà danh sách cho thấy.</summary>
    bool verified;

    /// <summary>Thư mục trong kho mà tab không đi ra ngoài. Rỗng là cả kho.</summary>
    internal string Root { get; private set; }
    string Top => Root.Length > 0 ? Root : Home;
    internal bool Allows(string path) => Root.Length == 0 || VaultBrowser.IsIn(path, Root);

    internal FolderTab(IFiles files, string path, bool showHidden, string root = Home)
    {
        this.files = files;
        Root = root;
        this.showHidden = showHidden;
        Path = path;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Crumbs), nameof(IsHome), nameof(CanGoUp), nameof(DeleteLabel))]
    public partial string Path { get; private set; }

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }

    /// <summary>Đang hiện ở một trong hai khung.</summary>
    internal bool IsShown { get; set; }

    /// <summary>
    /// Ngừng theo dõi trong lúc đổi tên, chuyển hay xoá thư mục chứa nó: Windows từ chối khi bên trong còn thư mục đang được theo dõi.
    /// </summary>
    internal bool Paused { get; set { field = value; Watch(); } }

    internal bool IsIn(string folder) => IsIn(Path, folder);
    static bool IsIn(string path, string folder, StringComparison how = StringComparison.OrdinalIgnoreCase) => path.StartsWith(folder, how) &&
        (path.Length == folder.Length || path[folder.Length] is '\\' or '/');

    /// <summary>
    /// Một mục vừa đổi tên: nơi đang mở, những nơi đã qua và danh sách đều đi theo tên mới.
    /// Thư mục đọc lại có thể lâu, và phím nhấn trong lúc đó phải dùng đúng đường dẫn.
    /// </summary>
    internal void Renamed(string from, string to, bool refreshSearch = true)
    {
        // Trong Linux, “a” và “A” là hai thư mục khác nhau.
        var same = from.StartsWith(@"\\wsl", StringComparison.OrdinalIgnoreCase) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        string Now(string path) => IsIn(path, from, same) ? to + path[from.Length..] : path;
        foreach (var trail in (Stack<string>[])[back, forward])
        {
            string[] places = [.. trail.Reverse().Select(Now)];
            trail.Clear();
            foreach (string place in places) trail.Push(place);
        }
        if (Root.Length > 0) Root = Now(Root);
        if (IsIn(Path, from, same)) { _ = ShowAsync(Now(Path)); return; }
        // Khung khác có thể đang chờ lô đầu tiên, kể cả khi chưa hiện tên cũ.
        // Tab thực hiện đổi tên được RefreshAsync riêng sau khi cập nhật các tab.
        if (refreshSearch && Searches && IsIn(from, Path.TrimEnd('\\', '/'), same))
            _ = SearchAsync(fresh: false);
        // Có đúng tên đó thì chỉ đổi nó. Tab mở bằng đường dẫn gõ tay có thể viết hoa thường khác đi, lúc đó mới bỏ qua khác biệt này.
        var how = all.Concat(found).Any(item => IsIn(item.Path, from, StringComparison.Ordinal)) ? StringComparison.Ordinal : same;
        if (!Items.Any(item => IsIn(item.Path, from, how))) return;
        IReadOnlyList<FileItem> Follow(IReadOnlyList<FileItem> items) => [.. items.Select(item =>
        {
            if (!IsIn(item.Path, from, how)) return item;
            string path = Now(item.Path), name = NameOf(path);
            var (kind, type) = item.IsFolder ? (item.Kind, item.Type) : FileText.Describe(name);
            return item with { Path = path, Name = name, Kind = kind, Type = type };
        })];
        (all, found, Selected) = (Follow(all), Follow(found), Follow(Selected));
        Arrange();
    }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>Đọc đã lâu mà chưa có mục nào. Thư mục đọc nhanh không bao giờ tới đây, nên chữ không nháy.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(EmptyText), nameof(Status))]
    public partial bool IsSlow { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(Status))]
    public partial string? Problem { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(EmptyText))]
    public partial IReadOnlyList<FileItem> Items { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(CanMove), nameof(CanRename))]
    public partial IReadOnlyList<FileItem> Selected { get; set; } = [];

    [ObservableProperty]
    public partial string Filter { get; set; } = "";
    partial void OnFilterChanged(string value) => Seek();

    /// <summary>Bộ lọc tìm cả trong thư mục con.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterHint))]
    public partial bool Deep { get; set; }
    partial void OnDeepChanged(bool value) => Seek();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText), nameof(Status))]
    public partial bool IsSearching { get; private set; }

    public string FilterHint => Deep ? "Tìm cả thư mục con" : "Lọc theo tên";
    internal bool Searches => Deep && !IsHome && Filter.Trim().Length > 0;

    [ObservableProperty]
    public partial SortKey Sort { get; private set; }

    [ObservableProperty]
    public partial bool Descending { get; private set; }

    /// <summary>Mục cần chọn sau khi danh sách thay đổi: thư mục vừa rời khỏi, tệp vừa đổi tên.</summary>
    public string? Reveal { get; set; }

    public bool IsHome => Path == Home;
    string HomeLabel => files is VaultBrowser ? VaultBrowser.Name : "Máy này";
    public string Title => IsHome ? HomeLabel : NameOf(Path);
    public bool CanGoBack => back.Count > 0;
    public bool CanGoForward => forward.Count > 0;
    public bool CanGoUp => !IsHome && !string.Equals(Path, Root, StringComparison.OrdinalIgnoreCase);

    /// <summary>Mọi mục đang chọn đều cắt, chép và xoá được. Ổ đĩa thì không.</summary>
    public bool CanMove => Selected.Count > 0 && Selected.All(item => item.Kind != FileKind.Drive);
    public bool CanRename => CanMove && Selected.Count == 1;
    /// <summary>Xoá ở đây thì còn lấy lại được hay không.</summary>
    public string DeleteLabel => files.HasBin(Path) ? "Đưa vào Thùng rác" : "Xoá hẳn";

    bool Filters => Filter.Trim().Length > 0;
    bool Allowed(FileItem item) => showHidden || !item.Hidden;

    /// <summary>Không có mục nào để hiện, nên giữa trang phải có lời giải thích.</summary>
    public bool IsEmpty => Items.Count == 0 && Problem is null && (known || IsSlow);
    public string EmptyText => IsSlow ? "Đang đọc thư mục…"
        : IsSearching ? "Đang tìm trong các thư mục con…"
        : Searches ? "Không có mục nào khớp, kể cả trong thư mục con."
        : all.Count == 0 ? "Thư mục này trống."
        : Filters ? "Không có mục nào khớp bộ lọc."
        : "Chỉ có tệp ẩn.";
    /// <summary>Lọc không ra thì mời tìm sâu hơn. Trang “Máy này” không có thư mục con để tìm.</summary>
    public bool CanSearchDeeper => IsEmpty && all.Count > 0 && Filters && !Searches && !IsHome;
    public bool HasOnlyHidden => IsEmpty && all.Count > 0 && !Filters;

    public string Status
    {
        get
        {
            if (Problem is not null && Items.Count == 0) return "Chưa đọc được";
            if (IsSlow) return "Đang đọc…";
            if (!known) return "";
            string count = Items.Count.ToString("N0", Vietnamese.Culture);
            if (Selected.Count == 0)
                return !Searches ? Filters ? count + " / " + all.Count(Allowed).ToString("N0", Vietnamese.Culture) + " mục khớp" : count + " mục"
                    : IsSearching ? "Đang tìm…  ·  " + count + " kết quả"
                    : found.Count >= IFiles.MostFound ? "Hiện " + count + " kết quả đầu. Gõ thêm chữ để thu hẹp."
                    : count + " kết quả" + (unread == 0 ? "" : "  ·  bỏ qua " + unread.ToString("N0", Vietnamese.Culture) + " thư mục không đọc được");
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
            for (string? at = IsHome ? null : Path; at is not null && Allows(at); at = System.IO.Path.GetDirectoryName(at))
                crumbs.Insert(0, new Crumb(NameOf(at), at));
            if (Root.Length > 0) return crumbs;
            if (files is VaultBrowser) crumbs.RemoveAll(c => c.Path is VaultBrowser.Name or "");
            crumbs.Insert(0, new Crumb(HomeLabel, Home));
            return crumbs;
        }
    }

    static string NameOf(string path) =>
        System.IO.Path.GetFileName(path) is { Length: > 0 } name ? name : path.TrimEnd('\\', '/') is { Length: > 0 } root ? root : path;

    public Task GoAsync(string path)
    {
        if (files is VaultBrowser)
        {
            if (path == VaultBrowser.Name) path = Home;
            if (!Allows(path)) { Problem = Bounds; return Task.CompletedTask; }
            if (path != Path && !files.FolderExists(path)) { Problem = Bounds; return Task.CompletedTask; }
        }
        if (path == Path) return RefreshAsync();
        back.Push(Path);
        forward.Clear();
        return ShowAsync(path);
    }

    /// <summary>Lý do không đi tới một nơi.</summary>
    internal string Bounds => Root.Length > 0 ? "Tab này chỉ duyệt trong “" + NameOf(Root) + "”. Mở tab mới để đi nơi khác." : "Chỉ có thể duyệt trong x-workspaces.";

    public Task BackAsync() => Step(back, forward);
    public Task ForwardAsync() => Step(forward, back);

    Task Step(Stack<string> from, Stack<string> to)
    {
        if (!from.TryPop(out string? path)) return Task.CompletedTask;
        if (files is VaultBrowser && !files.FolderExists(path))
        {
            from.Clear();
            to.Clear();
            return ShowAsync(Top);
        }
        to.Push(Path);
        Reveal = Path;
        return ShowAsync(path);
    }

    public Task UpAsync()
    {
        if (!CanGoUp) return Task.CompletedTask;
        string child = Path;
        var going = GoAsync(System.IO.Path.GetDirectoryName(Path) ?? Home);
        Reveal = child;
        return going;
    }

    Task ShowAsync(string path)
    {
        Path = path;
        // Quãng nghỉ của lượt tìm ở thư mục cũ không liên quan tới thư mục này.
        settle?.Stop();
        took = default;
        Filter = "";
        all = [];
        known = verified = IsSlow = false;
        Problem = null;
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
        // Kết quả tìm trước khi đổi tên có thể về trong lúc chờ ListAsync.
        // Giữ danh sách đã cập nhật và chỉ nhận kết quả của lượt đọc mới.
        var previousSearch = searching;
        searching = null;
        previousSearch?.Cancel();
        IsSearching = false;
        string path = Path;
        IsLoading = true;
        var clock = Stopwatch.StartNew();
        DispatcherTimer.RunOnce(() =>
        {
            if (mine != loading || !IsLoading || all.Count > 0) return;
            // Thử lại sau khi lỗi mà vẫn chậm: lời báo lỗi nhường chỗ, để thấy là đang làm.
            Problem = null;
            IsSlow = true;
        }, Patience);
        try
        {
            // Tab trong kho lưu từ lần trước chỉ được kiểm khi hiện ra, ngoài luồng giao diện, nên mở bao nhiêu tab cũng không chờ ổ đĩa.
            if (!verified && path != Home && files is VaultBrowser)
            {
                bool there = await Task.Run(() => files.FolderExists(path));
                if (mine != loading) return;
                if (!there) throw new FileProblem("Chưa mở được thư mục này. Ổ đĩa có thể chưa cắm, hoặc thư mục đã đổi tên. Cắm lại rồi bấm Thử lại.");
                verified = true;
            }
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
        known = true;
        IsLoading = false;
        took = clock.Elapsed;
        // Danh sách phải vào chỗ trước khi thôi báo đang đọc, nếu không trình đọc màn hình kịp đọc “0 mục”.
        Arrange();
        IsSlow = false;
        if (Searches && Problem is null) await SearchAsync(fresh: false);
        if (mine != loading) return;
        // Mục cần chọn không có trong danh sách (tệp ẩn, vừa bị xoá) thì thôi, để lần đọc sau không bất ngờ nhảy tới nó.
        if (!IsSearching && Reveal is { } wanted && !Items.Any(item => string.Equals(item.Path, wanted, StringComparison.OrdinalIgnoreCase)))
            Reveal = null;
    }

    internal void SetHidden(bool show) { showHidden = show; Seek(); }

    /// <summary>Bộ lọc đổi: lọc ngay danh sách đang có, hoặc tìm lại trong cây thư mục.</summary>
    void Seek()
    {
        if (Searches) { _ = SearchAsync(fresh: true); return; }
        searching?.Cancel();
        searching = null;
        found = [];
        IsSearching = false;
        Arrange();
    }

    /// <param name="fresh">False khi chỉ đọc lại: giữ kết quả cũ trên màn hình tới lúc tìm xong để danh sách không nháy.</param>
    async Task SearchAsync(bool fresh)
    {
        searching?.Cancel();
        var mine = searching = new CancellationTokenSource();
        var next = new List<FileItem>();
        int skipped = 0;
        var clock = Stopwatch.StartNew();
        if (fresh) found = [];
        IsSearching = true;
        Arrange();
        try
        {
            // Đang gõ dở thì chưa quét ổ đĩa.
            if (fresh) await Task.Delay(180, mine.Token);
            await foreach (var batch in files.FindAsync(Path, Filter.Trim(), showHidden, mine.Token))
            {
                if (mine != searching) return;
                next.AddRange(batch);
                if (fresh) { found = [.. next]; Arrange(); }
            }
        }
        catch (OperationCanceledException) { return; }
        catch (PartlySearched partly) { skipped = partly.Folders; }
        catch (FileProblem problem) { if (mine == searching) Problem = problem.Message; }
        if (mine != searching) return;
        (found, unread) = (next, skipped);
        took = clock.Elapsed;
        IsSearching = false;
        Arrange();
    }

    public void SortBy(SortKey key)
    {
        Descending = key == Sort && !Descending;
        Sort = key;
        Arrange();
    }

    void Arrange()
    {
        string wanted = Vietnamese.Fold(Filter.Trim());
        // Kết quả tìm đã lọc sẵn khi đi qua cây thư mục.
        var shown = Searches ? found : all.Where(item => Allowed(item) &&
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
        // Danh sách y như cũ nhưng có mục cần chọn: vẫn phải báo để trang chọn nó.
        else if (Reveal is not null) OnPropertyChanged(nameof(Items));
        foreach (string name in (string[])[nameof(IsEmpty), nameof(EmptyText), nameof(CanSearchDeeper), nameof(HasOnlyHidden), nameof(Status)]) OnPropertyChanged(name);
    }

    /// <summary>Theo dõi thay đổi từ ứng dụng khác. Chỉ tab đang hiện mới theo dõi.</summary>
    internal void Watch()
    {
        watcher?.Dispose();
        watcher = null;
        if (!IsShown || Paused || IsHome || files is VaultBrowser) return;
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

    static readonly TimeSpan Calm = TimeSpan.FromMilliseconds(500), Patience = TimeSpan.FromMilliseconds(300);

    void OnDiskChanged(object sender, FileSystemEventArgs e) => ui.Post(() =>
    {
        if (sender != watcher) return;
        // Chép nhiều tệp phát ra hàng nghìn sự kiện; đọc lại nhiều nhất hai lần mỗi giây.
        settle ??= new DispatcherTimer(Calm, DispatcherPriority.Background, (_, _) =>
        {
            // Lượt đang chạy phải được xong. Cắt ngang thì thư mục bị ghi liên tục không bao giờ hiện kết quả.
            if (IsLoading || IsSearching) return;
            settle!.Stop();
            _ = RefreshAsync();
        });
        if (settle.IsEnabled) return;
        // Lượt trước lâu bao nhiêu thì nghỉ bấy nhiêu, để cây thư mục lớn không bị quét liên tục.
        settle.Interval = took > Calm ? took : Calm;
        settle.Start();
    });

    public void Dispose()
    {
        loading?.Cancel();
        searching?.Cancel();
        settle?.Stop();
        watcher?.Dispose();
        watcher = null;
    }
}

/// <summary>Trình duyệt tệp nhiều tab.</summary>
public sealed partial class FilesViewModel : ObservableObject, IDisposable
{
    internal bool VaultOnly => files is VaultBrowser;
    const int MostThumbs = 240;

    readonly IFiles files;
    readonly Settings settings;
    readonly Action save;
    readonly Action<string, string?, Action?> toast;
    readonly Stack<(string Path, string Root)> closed = new();
    /// <summary>Tab nền mở gần nhất từ tab hiện tại, để tab nền kế tiếp đứng ngay sau nó.</summary>
    FolderTab? lastBehind;

    internal FilesViewModel(IFiles files, Settings settings, Action save, Action<string, string?, Action?> toast)
    {
        this.files = files;
        this.settings = settings;
        this.save = save;
        this.toast = toast;
        Thumbs = new ThumbShelf(files.ThumbAsync) { Most = settings.Tiles ? MostThumbs : 0 };
        if (VaultOnly)
        {
            // Chỉ bỏ mục chắc chắn nằm ngoài kho. Mục trong kho vẫn hiện khi ổ chưa cắm, bấm vào mới báo.
            settings.Pins.RemoveAll(path => !VaultBrowser.IsVirtual(path));
            List<string> kept = [], roots = [];
            int now = 0, next = -1;
            for (int i = 0; i < settings.Tabs.Count; i++)
            {
                string path = settings.Tabs[i];
                if (path != FolderTab.Home && !VaultBrowser.IsVirtual(path)) continue;
                if (i <= settings.Tab) now = kept.Count;
                if (i == settings.Beside) next = kept.Count;
                kept.Add(path);
                roots.Add(settings.TabRoots.ElementAtOrDefault(i) is { Length: > 0 } root && VaultBrowser.IsVirtual(root) && VaultBrowser.IsIn(path, root) ? root : FolderTab.Home);
            }
            (settings.Tabs, settings.TabRoots, settings.Tab, settings.Beside) = (kept, roots, now, next);
        }
        FolderTab? current = null, other = null;
        for (int i = 0; i < settings.Tabs.Count; i++)
        {
            string path = settings.Tabs[i];
            var tab = new FolderTab(files, path, settings.ShowHidden, VaultOnly ? settings.TabRoots[i] : FolderTab.Home);
            Tabs.Add(tab);
            if (i <= settings.Tab || current is null) current = tab;
            if (i == settings.Beside) other = tab;
        }
        if (Tabs.Count == 0) Tabs.Add(new FolderTab(files, FolderTab.Home, settings.ShowHidden));
        current ??= Tabs[0];
        if (other is not null && other != current) (Other, otherIsLeft) = (other, settings.BesideIsLeft);
        Current = current;
        if (Other is { } beside) _ = beside.RefreshAsync();
        BuildPlaces();
    }

    public ObservableCollection<FolderTab> Tabs { get; } = [];
    public ObservableCollection<object> Places { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Left), nameof(Right))]
    public partial FolderTab Current { get; private set; }
    partial void OnCurrentChanged(FolderTab oldValue, FolderTab newValue)
    {
        if (oldValue is not null) { oldValue.IsCurrent = false; oldValue.PropertyChanged -= OnCurrentTabChanged; }
        if (oldValue != Other) previous = oldValue;
        newValue.IsCurrent = true;
        bool fresh = !newValue.IsShown;
        MarkShown();
        newValue.PropertyChanged += OnCurrentTabChanged;
        MarkHere();
        _ = ShowPreviewAsync();
        lastBehind = null;
        IsEditingPath = false;
        // Đổi qua lại giữa hai khung thì cả hai đều đang được theo dõi, không cần đọc lại.
        if (fresh) _ = newValue.RefreshAsync();
    }

    // ---- Hai khung ----

    bool otherIsLeft;
    /// <summary>Tab xem ngay trước tab hiện tại, để mở khung thứ hai là thấy lại nó.</summary>
    FolderTab? previous;

    /// <summary>Tab ở khung bên cạnh. Null khi chỉ có một khung.</summary>
    public FolderTab? Other { get; private set; }
    public FolderTab Left => Other is not null && otherIsLeft ? Other : Current;
    public FolderTab? Right => Other is null ? null : otherIsLeft ? Current : Other;

    public bool IsSplit
    {
        get => Other is not null;
        set
        {
            if (value == IsSplit) return;
            if (!value) { Pair(null); Remember(); return; }
            var beside = previous is not null && previous != Current && Tabs.Contains(previous) ? previous : null;
            if (beside is null)
            {
                beside = new FolderTab(files, Current.Path, settings.ShowHidden, Current.Root);
                Tabs.Insert(Tabs.IndexOf(Current) + 1, beside);
            }
            otherIsLeft = false;
            Pair(beside);
            Remember();
        }
    }

    void Pair(FolderTab? tab)
    {
        Other = tab;
        bool fresh = tab is { IsShown: false };
        MarkShown();
        OnPropertyChanged(nameof(Left));
        OnPropertyChanged(nameof(Right));
        OnPropertyChanged(nameof(Other));
        OnPropertyChanged(nameof(IsSplit));
        if (fresh) _ = tab!.RefreshAsync();
    }

    void MarkShown()
    {
        foreach (var tab in Tabs)
        {
            bool shown = tab == Current || tab == Other;
            if (shown == tab.IsShown) continue;
            tab.IsShown = shown;
            // Tab vừa hiện ra tự theo dõi thư mục khi đọc xong.
            if (!shown) tab.Watch();
        }
    }

    /// <summary>Chép, chuyển hay xoá có thể đổi cả hai khung.</summary>
    Task RefreshShownAsync() => Other is { } other ? Task.WhenAll(Current.RefreshAsync(), other.RefreshAsync()) : Current.RefreshAsync();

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

    // ---- Lưới ảnh ----

    internal ThumbShelf Thumbs { get; }

    public bool Tiles
    {
        get => settings.Tiles;
        set
        {
            if (value == settings.Tiles) return;
            settings.Tiles = value;
            // Tắt lưới thì trả lại bộ nhớ của ảnh.
            Thumbs.Most = value ? MostThumbs : 0;
            OnPropertyChanged();
            save();
        }
    }

    // ---- Xem trước ----

    CancellationTokenSource? previewing;
    PreviewCard? card;

    public bool ShowPreview
    {
        get => settings.Preview;
        set
        {
            if (value == settings.Preview) return;
            settings.Preview = value;
            OnPropertyChanged();
            save();
            _ = ShowPreviewAsync();
        }
    }

    public double PreviewWidth
    {
        get => settings.PreviewWidth;
        set { settings.PreviewWidth = Math.Round(Math.Clamp(value, 240, 900)); OnPropertyChanged(); }
    }

    public void KeepPreviewWidth() => save();

    public PreviewCard? Card
    {
        get => card;
        private set
        {
            var old = card;
            if (!SetProperty(ref card, value)) return;
            if (old?.Picture != value?.Picture) old?.Picture?.Dispose();
        }
    }

    void OnCurrentTabChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FolderTab.Selected) or nameof(FolderTab.Path)) _ = ShowPreviewAsync();
        if (e.PropertyName == nameof(FolderTab.Path)) MarkHere();
    }

    /// <summary>Tệp đang được đọc để xem trước.</summary>
    FileItem? awaited;

    async Task ShowPreviewAsync()
    {
        // Thư mục đang có tệp tải về thì danh sách đọc lại liên tục. Lượt đọc của đúng tệp này, chưa đổi, thì để chạy tiếp,
        // nếu không bản vẽ nặng bị vẽ lại từ đầu mãi mà không bao giờ hiện.
        if (settings.Preview && awaited is not null && Current.Selected is [var reread] && reread == awaited) return;
        previewing?.Cancel();
        previewing = null;
        awaited = null;
        if (!settings.Preview) { Card = null; return; }
        var mine = previewing = new CancellationTokenSource();
        var selected = Current.Selected;
        // Danh sách đọc lại nhưng vẫn chọn đúng tệp đó và tệp chưa đổi: giữ hình đang có.
        if (selected is [var same] && Card is { IsReady: true } shown && shown.Item == same) return;
        if (selected is not [var item])
        {
            long size = selected.Sum(i => i.Size ?? 0);
            Card = selected.Count == 0
                ? new PreviewCard(null, Current.Title, FileKind.Folder) { Note = "Chọn một tệp để xem trước.", IsReady = true }
                : new PreviewCard(null, "Đã chọn " + selected.Count.ToString("N0", Vietnamese.Culture) + " mục", FileKind.Other)
                { Facts = selected.All(i => i.Size is not null) ? [new("Tổng kích thước", FileText.Bytes(size))] : [], IsReady = true };
            return;
        }
        var next = new PreviewCard(item, item.Name, item.Kind);
        awaited = item;
        try
        {
            // Giữ phím mũi tên lướt qua hàng trăm tệp thì chỉ đọc tệp dừng lại.
            await Task.Delay(90, mine.Token);
            if (mine != previewing) return;
            var facts = new List<PreviewFact> { new("Loại", item.Type) };
            if (item.Size is not null) facts.Add(new("Kích thước", item.SizeText));
            if (item.Modified is not null) facts.Add(new("Sửa lúc", item.ModifiedText));
            if (item.Place.Length > 0) facts.Add(new("Nằm trong", item.Place));
            next = next with { Facts = [.. facts] };
            if (item.Kind == FileKind.Drive) { Card = next with { IsReady = true }; return; }
            if (item.IsFolder)
            {
                Card = next with { Note = "Đang tính dung lượng…" };
                var inside = await files.MeasureAsync(item.Path, mine.Token);
                if (mine != previewing) return;
                Card = next with
                {
                    IsReady = true,
                    Facts = [.. facts, new("Dung lượng", FileText.Bytes(inside.Bytes)),
                        new("Bên trong", inside.Files.ToString("N0", Vietnamese.Culture) + " tệp, " + inside.Folders.ToString("N0", Vietnamese.Culture) + " thư mục")],
                };
                return;
            }
            var reading = files.PreviewAsync(item, mine.Token);
            // Đọc lâu thì hiện thẻ của tệp này trước, không để tên và hình của tệp cũ.
            if (await Task.WhenAny(reading, Task.Delay(300, mine.Token)) != reading && mine == previewing) Card = next with { Note = "Đang đọc tệp…" };
            var made = await reading;
            if (mine != previewing) { made.Picture?.Dispose(); return; }
            facts.AddRange(made.Facts);
            Card = next with { Picture = made.Picture, Text = made.Text, Note = made.Note, Facts = [.. facts], IsReady = true };
        }
        catch (OperationCanceledException) { }
        catch (FileProblem problem)
        {
            if (mine == previewing) Card = next with { Note = problem.Message };
        }
        // Tệp lạ có thể làm bộ đọc lỗi theo cách không lường trước. Khung không được giữ nội dung của tệp trước.
        catch (Exception)
        {
            if (mine == previewing) Card = next with { Note = "Chưa xem trước được tệp này. Mở tệp để xem." };
        }
        finally { if (mine == previewing) awaited = null; }
    }

    // ---- Tab ----

    void Remember()
    {
        settings.Tabs = [.. Tabs.Select(tab => tab.Path)];
        settings.TabRoots = [.. Tabs.Select(tab => tab.Root)];
        settings.Tab = Tabs.IndexOf(Current);
        settings.Beside = Other is null ? -1 : Tabs.IndexOf(Other);
        settings.BesideIsLeft = otherIsLeft;
        save();
    }

    public void Activate(FolderTab tab)
    {
        if (tab == Current) return;
        // Tab đang ở khung bên cạnh: hai khung đứng yên, chỉ đổi khung đang dùng.
        if (tab == Other) (Other, otherIsLeft) = (Current, !otherIsLeft);
        Current = tab;
        Remember();
    }

    [RelayCommand]
    public void NewTab() => OpenTab(FolderTab.Home);

    /// <summary>Tab mở từ một thư mục trong kho lấy thư mục đó làm gốc. Chỉ xét tên, tab hiện ra mới đọc ổ đĩa.</summary>
    /// <param name="root">Gốc khác với thư mục mở ra, khi mở lại tab vừa đóng.</param>
    public bool OpenTab(string path, bool activate = true, string? root = null)
    {
        if (VaultOnly && path != FolderTab.Home && !VaultBrowser.IsVirtual(path)) return false;
        var tab = new FolderTab(files, path, settings.ShowHidden, VaultOnly ? root ?? path : FolderTab.Home);
        int after = lastBehind is null ? -1 : Tabs.IndexOf(lastBehind);
        Tabs.Insert((after < 0 || activate ? Tabs.IndexOf(Current) : after) + 1, tab);
        if (activate) Current = tab;
        else lastBehind = tab;
        Remember();
        return true;
    }

    [RelayCommand]
    public void CloseTab(FolderTab? tab)
    {
        tab ??= Current;
        int index = Tabs.IndexOf(tab);
        if (index < 0) return;
        closed.Push((tab.Path, tab.Root));
        if (Tabs.Count == 1) Tabs.Add(new FolderTab(files, FolderTab.Home, settings.ShowHidden));
        // Đóng một trong hai khung thì khung kia chiếm cả trang.
        if (IsSplit && (tab == Current || tab == Other))
        {
            if (tab == Current) Activate(Other!);
            Pair(null);
        }
        if (tab == Current) Current = Tabs[index + 1 < Tabs.Count ? index + 1 : index - 1];
        Tabs.Remove(tab);
        if (previous == tab) previous = null;
        tab.Dispose();
        Remember();
    }

    [RelayCommand]
    public void ReopenTab()
    {
        if (closed.TryPeek(out var tab) && OpenTab(tab.Path, root: tab.Root)) closed.Pop();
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
        if ((VaultOnly ? (text == VaultBrowser.Name ? "" : text) : FileText.Clean(text)) is not { } path)
        {
            toast("Hãy nhập đường dẫn đầy đủ, ví dụ C:\\X-Enterprise.", null, null);
            return false;
        }
        var tab = Current;
        if (!tab.Allows(path)) { toast(tab.Bounds, null, null); return false; }
        // Ổ mạng tắt có thể treo vài giây, nên hỏi ngoài luồng giao diện.
        var (folder, file) = await Task.Run(() => (files.FolderExists(path), files.FileExists(path)));
        if (!folder && !file) { toast(VaultOnly ? tab.Bounds : "Không thấy “" + path + "”.", null, null); return false; }
        IsEditingPath = false;
        if (!folder) return await GoToFileAsync(tab, path);
        await tab.GoAsync(path);
        Remember();
        return true;
    }

    async Task<bool> GoToFileAsync(FolderTab tab, string path)
    {
        // Bộ lọc đang bật có thể giấu chính tệp cần tới.
        tab.Filter = "";
        tab.Reveal = path;
        await tab.GoAsync(Path.GetDirectoryName(path)!);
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

    const int MostOpened = 15;

    /// <summary>Mở mọi mục đang chọn. Nhiều mục thì thư mục mở ở tab nền, vì một tab chỉ hiện được một thư mục.</summary>
    public async Task OpenSelectedAsync()
    {
        var chosen = Current.Selected;
        if (chosen is [var only]) { await OpenAsync(only); return; }
        if (chosen.Count(item => !item.IsFolder) > MostOpened) { Say("Đang chọn quá nhiều tệp. Mỗi lần mở được tối đa " + MostOpened + " tệp."); return; }
        foreach (var item in chosen)
            if (item.IsFolder) OpenTab(item.Path, activate: false); else await OpenAsync(item);
    }

    /// <summary>Mở các thư mục đang chọn ở tab nền.</summary>
    public void OpenSelectedInTabs()
    {
        var chosen = Current.Selected;
        if (chosen.Count > 0 && !chosen.Any(item => item.IsFolder)) Say("Chỉ thư mục mở được trong tab. Nhấn Enter để mở tệp.");
        foreach (var item in chosen.Where(item => item.IsFolder)) OpenTab(item.Path, activate: false);
    }

    // ---- Thao tác tệp ----

    int working;
    /// <summary>Windows đang chép, chuyển hoặc xoá. Đóng ứng dụng lúc này thì phải hỏi lại.</summary>
    public bool IsWorking => working > 0;

    async Task<bool> ShellAsync(Func<Task<bool>> act)
    {
        working++;
        OnPropertyChanged(nameof(IsWorking));
        try { return await act(); }
        finally
        {
            working--;
            OnPropertyChanged(nameof(IsWorking));
        }
    }

    /// <summary>
    /// Thôi theo dõi mọi chỗ trong thư mục này, vì nơi khác trong ứng dụng sắp xoá nó và Windows từ chối khi còn chỗ đang được theo dõi.
    /// Gọi hàm trả về khi xong việc: các tab theo dõi và đọc lại.
    /// </summary>
    internal Action LetGo(string folder)
    {
        FolderTab[] paused = [.. Tabs.Where(tab => tab.IsIn(folder))]; // cả tab ẩn: người dùng có thể mở nó ra giữa chừng
        foreach (var tab in paused) tab.Paused = true;
        return () =>
        {
            foreach (var tab in paused)
            {
                tab.Paused = false;
                if (tab.IsShown) _ = tab.RefreshAsync();
            }
        };
    }

    /// <summary>Đường dẫn các mục đang chọn, trừ ổ đĩa và trừ những gì đã nằm trong một thư mục cũng đang chọn.</summary>
    public string[] Movable() => FileText.Outermost(Current.Selected.Where(item => item.Kind != FileKind.Drive).Select(item => item.Path));

    public void Say(string text) => toast(text, null, null);

    /// <summary>True khi Windows đã làm xong, false khi người dùng hủy hoặc có lỗi.</summary>
    public Task<bool> PasteAsync(IReadOnlyList<string> paths, string folder, bool move)
    {
        if (folder != FolderTab.Home) return TransferAsync(paths, folder, move, tell: false);
        Say("Mở một thư mục rồi mới dán.");
        return Task.FromResult(false);
    }

    /// <summary>Chép hoặc chuyển vào một thư mục bất kỳ. Chuyển xong thì cho hoàn tác, vì kéo thả dễ lỡ tay.</summary>
    public async Task<bool> TransferAsync(IReadOnlyList<string> paths, string folder, bool move, bool tell = true)
    {
        paths = FileText.Outermost(paths);
        // Chuyển vào đúng chỗ cũ là không làm gì.
        if (move && paths.All(p => string.Equals(Path.GetDirectoryName(p), folder, StringComparison.OrdinalIgnoreCase))) return false;
        bool done = false;
        string[] targets = [.. paths.Select(path => Path.Combine(folder, Path.GetFileName(path)))];
        await Try(async () =>
        {
            // Trùng tên thì người dùng có thể chọn ghi đè; lúc đó chuyển ngược lại không trả được tệp đã bị đè.
            // Hai tệp trùng tên từ hai thư mục cũng vậy.
            bool simple = move && targets.Distinct(StringComparer.OrdinalIgnoreCase).Count() == targets.Length && !await Task.Run(() => targets.Any(Exists));
            done = await ShellAsync(() => files.TransferAsync(paths, folder, move, Owner));
            if (!done || !(tell || move)) return;
            string what = paths.Count == 1 ? "“" + Path.GetFileName(paths[0]) + "”" : paths.Count + " mục";
            string text = (move ? "Đã chuyển " : "Đã chép ") + what + " vào “" + (Path.GetFileName(folder) is { Length: > 0 } name ? name : folder) + "”.";
            bool undoable = simple && await Task.Run(() => targets.All(Exists) && !paths.Any(Exists));
            toast(text, undoable ? "Hoàn tác" : null, undoable ? () => _ = UndoMoveAsync(targets, paths) : null);
        }, move ? paths : []);
        await RefreshShownAsync();
        return done;

        bool Exists(string path) => files.FileExists(path) || files.FolderExists(path);
    }

    /// <summary>Trả từng tệp về đúng thư mục cũ của nó.</summary>
    async Task UndoMoveAsync(IReadOnlyList<string> moved, IReadOnlyList<string> before)
    {
        bool all = true;
        foreach (var home in moved.Zip(before).GroupBy(pair => Path.GetDirectoryName(pair.Second)!, StringComparer.OrdinalIgnoreCase))
        {
            bool back = false;
            string[] these = [.. home.Select(pair => pair.First)];
            await Try(async () => back = await ShellAsync(() => files.TransferAsync(these, home.Key, move: true, Owner)), these);
            all &= back;
        }
        if (all) Say("Đã trả về chỗ cũ.");
        await RefreshShownAsync();
    }

    /// <summary>Mở thư mục chứa một kết quả tìm và chọn đúng tệp đó.</summary>
    public Task<bool> ShowPlaceAsync(FileItem item) => GoToFileAsync(Current, item.Path);

    [RelayCommand]
    public async Task RecycleAsync()
    {
        string[] paths = Movable();
        if (paths.Length == 0) return;
        await Try(async () =>
        {
            if (await ShellAsync(() => files.RecycleAsync(paths, Owner)))
                toast(FileText.Deleted(paths.Length == 1 ? "“" + Path.GetFileName(paths[0]) + "”" : paths.Length + " mục", paths.All(files.HasBin)), null, null);
        }, paths);
        await RefreshShownAsync();
    }

    /// <summary>Trả đường dẫn thư mục mới để giao diện mở ô đổi tên.</summary>
    public async Task<string?> CreateFolderAsync()
    {
        if (Current.IsHome) return null;
        string? made = null;
        await Try(async () =>
        {
            var tab = Current;
            made = files.CreateFolder(tab.Path);
            tab.Reveal = made;
            await tab.RefreshAsync();
        });
        return made;
    }

    /// <param name="tab">Tab đang hiện mục này. Bấm ra ngoài ô đổi tên có thể đã sang khung kia.</param>
    public async Task<bool> RenameAsync(FolderTab tab, FileItem item, string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name == item.Name || item.Kind == FileKind.Drive) return true;
        return await Try(async () =>
        {
            string renamed = files.Rename(item.Path, name);
            tab.Reveal = renamed;
            // Tab đang hiện mục này, đang mở nó hoặc thư mục con của nó, đi theo tên mới.
            foreach (var open in Tabs) open.Renamed(item.Path, renamed, refreshSearch: open != tab);
            Remember();
            await tab.RefreshAsync();
        }, [item.Path]);
    }

    /// <param name="touched">Những mục sắp bị đổi chỗ hoặc đổi tên.</param>
    async Task<bool> Try(Func<Task> action, IReadOnlyList<string>? touched = null)
    {
        FolderTab[] paused = [.. Tabs.Where(tab => tab.IsShown && touched?.Any(tab.IsIn) == true)];
        foreach (var tab in paused) tab.Paused = true;
        try { await action(); return true; }
        catch (FileProblem problem) { toast(problem.Message, null, null); return false; }
        finally { foreach (var tab in paused) tab.Paused = false; }
    }

    // ---- Thanh bên ----

    void BuildPlaces()
    {
        if (VaultOnly)
        {
            Places.Clear();
            Places.Add(new Place(VaultBrowser.Name, "", FileKind.Folder, false));
            // Không hỏi ổ đĩa ở đây: thư mục tạm mất vẫn giữ mục, và ghim nhiều không làm chậm thanh bên.
            foreach (var path in settings.Pins)
                Places.Add(new Place(Path.GetFileName(path), path, FileKind.Folder, true));
            MarkHere();
            return;
        }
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
        // Không đổi gì thì giữ nguyên, để thanh bên không mất tiêu điểm bàn phím.
        if (rows.Select(Key).SequenceEqual(Places.Select(Key))) return;
        Places.Clear();
        foreach (var row in rows) Places.Add(row);
        MarkHere();

        static object Key(object row) => row is Place place ? (place.Name, place.Path, place.Kind, place.Pinned) : row;
    }

    void MarkHere()
    {
        // Tab mở từ mục mở nhanh thì mục đó sáng cả khi đang ở thư mục bên trong.
        string here = Current.Root.Length > 0 ? Current.Root : Current.Path;
        foreach (var place in Places.OfType<Place>()) place.IsHere = string.Equals(place.Path, here, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Bấm một mục ở thanh bên. Trong kho, mục đã ghim có tab riêng lấy nó làm gốc: đang mở sẵn thì sang tab đó.
    /// </summary>
    public async Task OpenPlaceAsync(Place place)
    {
        if (VaultOnly)
        {
            bool Same(FolderTab tab) => string.Equals(tab.Root, place.Path, StringComparison.OrdinalIgnoreCase);
            if ((Same(Current) ? Current : Tabs.LastOrDefault(Same)) is not { } open) { OpenTab(place.Path); return; }
            Activate(open);
        }
        await GoAsync(place.Path);
    }

    public bool IsPinned(string path) => settings.Pins.Contains(path, StringComparer.OrdinalIgnoreCase);

    public void TogglePin(string path)
    {
        if (path.Length == 0 || VaultOnly && !VaultBrowser.IsVirtual(path)) return;
        if (settings.Pins.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) == 0) settings.Pins.Add(path);
        BuildPlaces();
        save();
    }

    /// <summary>Ghim hoặc bỏ ghim thư mục đang chọn. Chưa chọn gì thì lấy thư mục đang xem.</summary>
    public void PinHere()
    {
        string? path = Current.Selected switch { [] => Current.Path, [{ IsFolder: true } item] => item.Path, _ => null };
        if (string.IsNullOrEmpty(path)) { Say("Chọn một thư mục rồi ghim."); return; }
        TogglePin(path);
        string name = Path.GetFileName(path) is { Length: > 0 } own ? own : path;
        Say(IsPinned(path) ? "Đã ghim “" + name + "” vào thanh bên." : "Đã bỏ ghim “" + name + "”. Thư mục vẫn còn nguyên.");
    }

    public void Dispose()
    {
        previewing?.Cancel();
        Thumbs.Most = 0;
        foreach (var tab in Tabs) tab.Dispose();
    }
}
