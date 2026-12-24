using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XEnterprise.Launch;
using XEnterprise.Services;

namespace XEnterprise.Cleanup;

public sealed partial class CleanRow(Leftover item, Action changed) : ObservableObject
{
    public Leftover Item { get; } = item;
    public string Name => Item.Branch ?? "Không có nhánh";
    public string Detail => Item.Why + (Item.Folder is { } folder ? "  ·  " + Item.Host.Show(folder) : "") + (Item.Along.Length > 0 ? "  ·  xoá kèm " + Item.Along : "");
    public bool CanChoose => Item.Fate != Fate.Keep;
    public bool HasNote => Note.Length > 0;
    public long Size => Item.Files?.Size ?? 0;
    public string SizeText => Item.Files is null ? "" : FileText.Bytes(Size);

    /// <summary>Điều cần biết trước khi xoá, hoặc lý do chưa xoá được.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    public partial string Note { get; set; } = item.Note;

    [ObservableProperty]
    public partial bool IsChosen { get; set; } = item.Fate == Fate.Ready;
    partial void OnIsChosenChanged(bool value) => changed();
}

public sealed record CleanGroup(string Name, string Place, IReadOnlyList<CleanRow> Rows);

/// <summary>Dọn nhánh đã merge trên Windows và Ubuntu. Quét chỉ đọc, xoá phải bấm hai lần.</summary>
public sealed partial class CleanupViewModel : ObservableObject
{
    readonly Func<Task<IReadOnlyList<IGitHost>>> hosts;
    readonly MergedWork work;
    readonly Action<string, string?, Action?> toast;

    internal CleanupViewModel(Func<Task<IReadOnlyList<IGitHost>>> hosts, MergedWork work, Action<string, string?, Action?> toast)
    {
        this.hosts = hosts;
        this.work = work;
        this.toast = toast;
    }

    /// <summary>Có thể xoá, theo từng kho.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGroups))]
    public partial IReadOnlyList<CleanGroup> Groups { get; private set; } = [];
    public bool HasGroups => Groups.Count > 0;

    /// <summary>Đã merge nhưng phải giữ lại, kèm lý do.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasKept), nameof(KeptTitle))]
    public partial IReadOnlyList<CleanGroup> Kept { get; private set; } = [];
    public bool HasKept => Kept.Count > 0;
    public string KeptTitle => "Giữ lại " + Kept.Sum(group => group.Rows.Count) + " nhánh đã merge";

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial string Disks { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(AskCommand), nameof(ChooseCommand), nameof(RestoreCommand))]
    public partial string? Working { get; private set; }
    public bool IsBusy => Working is not null;
    bool IsIdle => Working is null;

    IEnumerable<CleanRow> Rows => Groups.SelectMany(group => group.Rows);
    CleanRow[] Chosen => [.. Rows.Where(row => row.IsChosen)];
    bool CanAsk => IsIdle && Rows.Any(row => row.IsChosen);
    public string ChosenText => Chosen is { Length: > 0 } rows ? "Đã chọn " + Count(rows) + Total(rows) : "Chưa chọn mục nào";
    public string Question => "Xoá " + Count(Chosen) + Total(Chosen) + "?";

    /// <summary>Lời nhắc của các mục đang chọn, vì dòng có cảnh báo có thể đã cuộn khuất lúc trả lời câu hỏi.</summary>
    public string Warning => Chosen.Where(row => row.HasNote).ToArray() switch
    {
        [] => "",
        [var row] => Chosen.Length == 1 ? row.Note : row.Name + ": " + row.Note,
        var rows => rows.Length + " mục có cảnh báo, xem lại trước khi xoá.",
    };

    /// <summary>Thứ gì mất hẳn, thứ gì lấy lại được. Chỉ nói về thứ đang chọn.</summary>
    public string Aftermath => string.Join(" ", new[]
    {
        Chosen.Any(row => row.Item.Folder is not null) ? "Thư mục và mọi tệp trong đó xoá hẳn, không qua Thùng rác." : "",
        Chosen.Any(row => row.Item.Branch is not null) ? "Nhánh lấy lại được tới khi đóng ứng dụng." : "",
    }.Where(part => part.Length > 0));

    static string Count(IReadOnlyList<CleanRow> rows) => string.Join(" và ", new[]
    {
        rows.Count(row => row.Item.Branch is not null) is > 0 and var branches ? branches + " nhánh" : "",
        rows.Count(row => row.Item.Folder is not null) is > 0 and var folders ? folders + " thư mục" : "",
    }.Where(part => part.Length > 0));

    static string Total(IReadOnlyList<CleanRow> rows) => rows.Sum(row => row.Size) is > 0 and var size ? ", " + FileText.Bytes(size) : "";

    void Changed()
    {
        IsAsking = false;
        OnPropertyChanged(nameof(ChosenText));
        AskCommand.NotifyCanExecuteChanged();
    }

    // ---- Quét ----

    [RelayCommand(CanExecute = nameof(IsIdle))]
    public async Task ScanAsync()
    {
        if (!IsIdle) return;
        Working = "Đang tìm kho mã…";
        work.Refresh();
        (Groups, Kept, Summary, IsAsking) = ([], [], "", false);
        try
        {
            var places = await hosts();
            if (places.Count == 0) { Summary = "Máy chưa có Git."; return; }
            var problems = new List<string>();
            var reports = new List<RepoReport>();
            int done = 0, all = 0;
            await Task.WhenAll(places.Select(async host =>
            {
                try
                {
                    var repos = await host.FindAsync();
                    all += repos.Count;
                    await EachAsync(repos, async repo =>
                    {
                        if (await work.InspectAsync(host, repo) is { } report) reports.Add(report);
                        Working = "Đã xem " + ++done + "/" + all + " kho mã…";
                    });
                }
                catch (Exception ex) { problems.Add(host.Name + ": " + ex.Message); }
            }));
            // Chỉ hỏi ở kho vừa đọc được nhánh. Nơi đang treo thì mỗi câu hỏi phải chờ hết hạn.
            foreach (var place in Lost.Where(item => reports.Any(report => report.Items.Count + report.Unmerged > 0 && report.Repo == item.Repo && report.Host.Name == item.Host.Name)).GroupBy(item => item.Host.Name))
                try { foreach (var item in place) if (await MergedWork.IsBackAsync(item)) Found(item); }
                catch (TimeoutException ex) { problems.Add(ex.Message); }
            Groups = Group(reports, fate => fate != Fate.Keep);
            Kept = Group(reports, fate => fate == Fate.Keep);
            foreach (var report in reports.Where(report => report.Problem is not null)) problems.Add(report.Host.Show(report.Repo) + ": " + report.Problem);
            int unmerged = reports.Sum(report => report.Unmerged);
            Summary = string.Join("\n", new[]
            {
                "Đã xem " + done + " kho mã." + (HasGroups ? "" : " Không có nhánh nào đã merge mà xoá được.") + (unmerged > 0 ? " Không động tới " + unmerged + " nhánh chưa merge." : ""),
            }.Concat(problems.Take(5)).Append(problems.Count > 5 ? "Và " + (problems.Count - 5) + " kho khác chưa xem được." : "").Where(line => line.Length > 0));
            Changed();
            Disks = string.Join("\n", (await Task.WhenAll(places.Select(host => host.DiskAsync()))).Where(line => line is not null));
        }
        // Người dùng phải biết là quét hỏng, không phải là “không có gì để dọn”.
        catch (Exception ex) { Summary = "Chưa quét được. " + ex.Message; }
        finally { Working = null; }
    }

    IReadOnlyList<CleanGroup> Group(IEnumerable<RepoReport> reports, Func<Fate, bool> wanted) =>
        [.. reports.Select(report => new CleanGroup(Path.GetFileName(report.Repo.TrimEnd('/', '\\')), report.Host.Name + "  ·  " + report.Host.Show(report.Repo),
                [.. report.Items.Where(item => wanted(item.Fate)).OrderBy(item => item.Fate).ThenBy(item => item.Folder is null).ThenBy(item => item.Branch, StringComparer.Ordinal).Select(item => new CleanRow(item, Changed))]))
            .Where(group => group.Rows.Count > 0).OrderByDescending(group => group.Rows.Count(row => row.Item.Folder is not null)).ThenByDescending(group => group.Rows.Count).ThenBy(group => group.Place, StringComparer.Ordinal)];

    /// <summary>Vài việc một lúc. Kết quả về luồng giao diện nên không cần khoá.</summary>
    static async Task EachAsync<T>(IReadOnlyList<T> items, Func<T, Task> act)
    {
        int next = 0;
        await Task.WhenAll(Enumerable.Range(0, Math.Min(6, items.Count)).Select(async _ => { while (next < items.Count) await act(items[next++]); }));
    }

    /// <summary>Đánh dấu mọi mục xoá được mà không cần xem lại, hoặc bỏ hết dấu.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    public void Choose(bool ready)
    {
        foreach (var row in Rows) row.IsChosen = ready && row.Item.Fate == Fate.Ready;
    }

    // ---- Xoá ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Question), nameof(Warning), nameof(Aftermath))]
    public partial bool IsAsking { get; private set; }

    [RelayCommand(CanExecute = nameof(CanAsk))]
    public void Ask() => IsAsking = true;

    [RelayCommand]
    public void Forget() => IsAsking = false;

    /// <summary>Đang xoá. Khác với đang quét ở chỗ đóng ứng dụng lúc này thì phải hỏi lại.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    public partial bool IsDeleting { get; private set; }

    bool stopping;

    /// <summary>Báo cho phần còn lại của ứng dụng thôi theo dõi một thư mục sắp xoá. Hàm trả về được gọi khi xoá xong.</summary>
    internal Func<string, Action>? LetGo { get; set; }

    /// <summary>Dừng sau mục đang xoá, không cắt ngang nó.</summary>
    [RelayCommand(CanExecute = nameof(IsDeleting))]
    public void Stop()
    {
        stopping = true;
        Working = "Sẽ dừng sau mục đang xoá…";
    }

    [RelayCommand]
    public async Task DeleteAsync()
    {
        if (!IsAsking || !IsIdle || Chosen is not { Length: > 0 } rows) return;
        (IsAsking, stopping, IsDeleting) = (false, false, true);
        var results = new Dictionary<CleanRow, Removal>();
        try
        {
            // Lần lượt, vì Git khoá cả kho khi xoá.
            foreach (var row in rows)
            {
                if (stopping) break;
                Working = "Đang xoá " + (results.Count + 1) + "/" + rows.Length + ": " + row.Name;
                Removal result;
                var resume = row.Item.Folder is { } folder ? LetGo?.Invoke(row.Item.Host.Show(folder)) : null;
                try { result = await work.DeleteAsync(row.Item); }
                catch (Exception ex) { result = new(false, false, ex.Message); }
                finally { resume?.Invoke(); }
                results[row] = result;
                // Mới nhất đứng trước: một tên có hai bản thì bản mới giành được tên, bản cũ còn mã trên trang.
                if (result.BranchGone) Lost = [row.Item, .. Lost];
                if (result.Problem is null) continue;
                row.Note = (result.FolderGone ? "Đã xoá thư mục. " : "") + result.Problem;
                row.IsChosen = false;
            }
        }
        finally { (Working, IsDeleting) = (null, false); }
        CleanRow[] done = [.. results.Where(pair => pair.Value.Problem is null).Select(pair => pair.Key)];
        Groups = [.. Groups.Select(group => group with { Rows = [.. group.Rows.Except(done)] }).Where(group => group.Rows.Count > 0)];
        Changed();
        int failed = results.Count - done.Length, left = rows.Length - results.Count;
        toast((done.Length > 0 ? "Đã xoá " + Count(done) + Total(done) + "." : "Chưa xoá trọn mục nào.") + (failed > 0 ? " " + failed + " mục chưa xoá được, xem lý do ở từng dòng." : "") + (left > 0 ? " Đã dừng, còn " + left + " mục." : ""), null, null);
    }

    // ---- Lấy lại ----

    /// <summary>Nhánh vừa xoá. Giữ trên trang tới khi đóng ứng dụng, vì nhánh gộp squash không còn tên nào khác giữ commit của nó.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLost), nameof(LostTitle), nameof(LostText))]
    public partial IReadOnlyList<Leftover> Lost { get; private set; } = [];
    public bool HasLost => Lost.Count > 0;
    public string LostTitle => "Vừa xoá " + Lost.Count + " nhánh";
    public string LostText => string.Join("\n", Lost.Select(item => item.Commit[..10] + "  " + item.Branch + "  ·  " + item.Host.Show(item.Repo)));

    void Found(Leftover item) => Lost = [.. Lost.Where(one => one != item)];

    [RelayCommand(CanExecute = nameof(IsIdle))]
    public async Task RestoreAsync()
    {
        if (!IsIdle) return;
        Working = "Đang lấy lại nhánh…";
        int back = 0;
        var problems = new Dictionary<string, string>();
        try
        {
            foreach (var place in Lost.GroupBy(item => item.Host.Name))
                try
                {
                    foreach (var item in place)
                    {
                        if (await MergedWork.IsBackAsync(item)) { Found(item); problems[place.Key] = item.Branch + " đã có sẵn trong kho."; continue; }
                        try { await MergedWork.RestoreAsync(item); Found(item); back++; }
                        catch (LaunchProblem ex) { problems[place.Key] = ex.Message; }
                    }
                }
                // Bỏ qua các nhánh còn lại của nơi này. Chúng vẫn ở trên trang để thử lại sau.
                catch (TimeoutException ex) { problems[place.Key] = ex.Message; }
        }
        finally { Working = null; }
        toast("Đã lấy lại " + back + " nhánh." + (problems.Count == 0 ? " Bấm Quét để xem lại danh sách." : " " + string.Join(" ", problems.Values)), null, null);
    }
}
