using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XEnterprise.Launch;
using XEnterprise.Services;

namespace XEnterprise.Cleanup;

public sealed partial class CleanRow(Leftover item, Action changed) : ObservableObject
{
    public Leftover Item { get; } = item;
    public string Name => Item.Branch ?? "Không có nhánh";
    public string Detail => Item.Why + (Item.Folder is { } folder ? "  ·  " + Item.Host.Show(folder) : "");
    public bool CanChoose => Item.Fate != Fate.Keep;
    public bool HasNote => Note.Length > 0;
    public string SizeText => Size is { } size ? FileText.Bytes(size) : "";

    /// <summary>Điều cần biết trước khi xoá, hoặc lý do chưa xoá được.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    public partial string Note { get; set; } = item.Note;

    [ObservableProperty]
    public partial bool IsChosen { get; set; } = item.Fate == Fate.Ready;
    partial void OnIsChosenChanged(bool value) => changed();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    public partial long? Size { get; set; }
    partial void OnSizeChanged(long? value) => changed();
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
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(AskCommand))]
    public partial string? Working { get; private set; }
    public bool IsBusy => Working is not null;
    bool IsIdle => Working is null;

    IEnumerable<CleanRow> Rows => Groups.SelectMany(group => group.Rows);
    CleanRow[] Chosen => [.. Rows.Where(row => row.IsChosen)];
    bool CanAsk => IsIdle && Rows.Any(row => row.IsChosen);
    public string ChosenText => Chosen is { Length: > 0 } rows ? "Đã chọn " + Count(rows) + Total(rows) : "Chưa chọn mục nào";
    public string Question => "Xoá " + Count(Chosen) + Total(Chosen) + "?";

    static string Count(IReadOnlyList<CleanRow> rows) => string.Join(" và ", new[]
    {
        rows.Count(row => row.Item.Branch is not null) is > 0 and var branches ? branches + " nhánh" : "",
        rows.Count(row => row.Item.Folder is not null) is > 0 and var folders ? folders + " thư mục" : "",
    }.Where(part => part.Length > 0));

    static string Total(IReadOnlyList<CleanRow> rows) => rows.Sum(row => row.Size ?? 0) is > 0 and var size
        ? ", " + (rows.Any(row => row.Item.Folder is not null && row.Size is null) ? "ít nhất " : "") + FileText.Bytes(size) : "";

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
                catch (LaunchProblem ex) { problems.Add(ex.Message); }
            }));
            Groups = Group(reports, fate => fate != Fate.Keep);
            Kept = Group(reports, fate => fate == Fate.Keep);
            foreach (var report in reports.Where(report => report.Problem is not null)) problems.Add(report.Host.Show(report.Repo) + ": " + report.Problem);
            int unmerged = reports.Sum(report => report.Unmerged);
            Summary = string.Join("\n", new[]
            {
                "Đã xem " + done + " kho mã." + (HasGroups ? "" : " Không có nhánh nào đã merge mà xoá được.") + (unmerged > 0 ? " Không động tới " + unmerged + " nhánh chưa merge." : ""),
            }.Concat(problems.Take(5)).Append(problems.Count > 5 ? "Và " + (problems.Count - 5) + " kho khác chưa xem được." : "").Where(line => line.Length > 0));
            Changed();
            Working = "Đang đo dung lượng…";
            Disks = string.Join("\n", (await Task.WhenAll(places.Select(host => host.DiskAsync()))).Where(line => line is not null));
            await EachAsync([.. Rows.Where(row => row.Item.Folder is not null)], async row => row.Size = await row.Item.Host.SizeAsync(row.Item.Folder!));
        }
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
    [RelayCommand]
    public void Choose(bool ready)
    {
        foreach (var row in Rows) row.IsChosen = ready && row.Item.Fate == Fate.Ready;
    }

    // ---- Xoá ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Question))]
    public partial bool IsAsking { get; private set; }

    [RelayCommand(CanExecute = nameof(CanAsk))]
    public void Ask() => IsAsking = true;

    [RelayCommand]
    public void Forget() => IsAsking = false;

    [RelayCommand]
    public async Task DeleteAsync()
    {
        if (!IsAsking || !IsIdle || Chosen is not { Length: > 0 } rows) return;
        IsAsking = false;
        var gone = new List<CleanRow>();
        try
        {
            // Lần lượt, vì Git khoá cả kho khi xoá.
            foreach (var row in rows)
            {
                Working = "Đang xoá " + (gone.Count + 1) + "/" + rows.Length + ": " + row.Name;
                try { await work.DeleteAsync(row.Item); gone.Add(row); }
                catch (LaunchProblem ex) { row.Note = ex.Message; row.IsChosen = false; }
            }
        }
        finally { Working = null; }
        Groups = [.. Groups.Select(group => group with { Rows = [.. group.Rows.Except(gone)] }).Where(group => group.Rows.Count > 0)];
        Changed();
        if (gone.Count == 0) { toast("Chưa xoá mục nào. Xem lý do ở từng dòng.", null, null); return; }
        string said = "Đã xoá " + Count(gone) + Total(gone) + "." + (gone.Count < rows.Length ? " Giữ lại " + (rows.Length - gone.Count) + " mục, xem lý do ở từng dòng." : "");
        toast(said, gone.Any(row => row.Item.Branch is not null) ? "Lấy lại nhánh" : null, () => _ = RestoreAsync(gone));
    }

    async Task RestoreAsync(IReadOnlyList<CleanRow> gone)
    {
        int back = 0;
        string? problem = null;
        foreach (var row in gone.Where(row => row.Item.Branch is not null))
            try { await MergedWork.RestoreAsync(row.Item); back++; }
            catch (LaunchProblem ex) { problem = ex.Message; }
        toast("Đã lấy lại " + back + " nhánh." + (problem is null ? "" : " " + problem), null, null);
    }
}
