using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XEnterprise.Services;

namespace XEnterprise.Records;

/// <param name="Id">global, office hoặc projects/mã.</param>
public sealed record MemoryScope(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Một mục trong bộ nhớ, đúng như lần đọc gần nhất.</summary>
/// <param name="Digest">Dấu của nội dung đang thấy. Bộ máy từ chối nếu mục đã khác đi.</param>
public sealed partial class MemoryItem(long id, string state, string topic, string body, string source, string author, string created, string expires, long @base, string digest) : ObservableObject
{
    public long Id { get; } = id;
    public string State { get; } = state;
    public string Topic { get; } = topic;
    public string Body { get; } = body;
    public string Source { get; } = source;
    public long Base { get; } = @base;
    public string Digest { get; } = digest;

    public bool IsDraft => State == "draft";
    public bool IsActive => State == "active";
    public bool IsClosed => !IsDraft && !IsActive;
    public string StateName => State switch
    {
        "draft" => "Nháp", "active" => "Đang dùng", "superseded" => "Đã thay bằng bản mới", "rejected" => "Đã bỏ", "withdrawn" => "Đã thu hồi", _ => State,
    };
    public string Facts { get; } = string.Join(" · ", new[] { "#" + id, source, author, Day(created), expires.Length > 0 ? "hết hạn " + Day(expires) : "", @base > 0 ? "dựa trên #" + @base : "" }.Where(part => part.Length > 0));

    static string Day(string time) => DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var found)
        ? found.ToLocalTime().ToString("dd/MM/yyyy", Vietnamese.Culture) : time;

    /// <summary>Bản mới của cùng chủ đề phải ghi mã của bản được duyệt gần nhất. Bản nháp bị bỏ thì giữ bản nền của nó.</summary>
    public bool CanRevise => State is "active" or "withdrawn" or "rejected";
    internal long NextBase => State == "rejected" ? Base : Id;

    public string ApproveLabel => "Duyệt #" + Id;
    public string RejectLabel => "Bỏ #" + Id;
    public string WithdrawLabel => "Thu hồi #" + Id;
    public string ReviseLabel => "Soạn bản mới từ #" + Id;

    /// <summary>Câu hỏi lại đang hiện ngay tại mục này.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAsking))]
    public partial string? Question { get; internal set; }
    public bool IsAsking => Question is not null;
    public string ConfirmLabel => IsDraft ? "Duyệt" : "Thu hồi";

    internal static MemoryItem Parse(JsonElement line) => new(RecordEngine.Number(line, "id"), RecordEngine.Text(line, "state"), RecordEngine.Text(line, "topic"),
        RecordEngine.Text(line, "body"), RecordEngine.Text(line, "source"), RecordEngine.Text(line, "author"), RecordEngine.Text(line, "created"),
        RecordEngine.Text(line, "expires"), RecordEngine.Number(line, "base"), RecordEngine.Text(line, "digest"));
}

/// <summary>Thẻ Bộ nhớ: xem, soạn nháp, duyệt, bỏ và thu hồi. Chỉ người dùng máy này duyệt được, trợ lý thì không.</summary>
public sealed partial class MemoryViewModel : ObservableObject
{
    // Danh sách không ảo hoá: 200 mục làm giao diện đứng hơn một giây.
    const int MostShown = 50;

    static readonly MemoryScope[] Shared = [new("global", "Chung cho mọi dự án"), new("office", "Tài liệu văn phòng")];

    // Ghi thì không bị dừng giữa chừng khi đổi trang, còn đọc và hỏi Qwen thì có.
    readonly RecordEngine reading, thinking, writing;
    readonly Action<string, string?, Action?> toast;
    bool shown;
    int typed;

    internal MemoryViewModel(IStudio studio, Action<string, string?, Action?> toast)
    {
        reading = new(studio);
        thinking = new(studio);
        writing = new(studio);
        this.toast = toast;
        foreach (var scope in Shared) Scopes.Add(scope);
        Scope = followed = Scopes[0];
    }

    internal TimeSpan Pause { get; set; } = TimeSpan.FromMilliseconds(350);

    internal void Enter()
    {
        if (shown) return;
        shown = true;
        _ = LoadAsync();
    }

    internal void Leave()
    {
        shown = false;
        typed++;
        reading.Stop();
        IsReading = false;
        StopThinking();
        Forget();
    }

    internal bool Escape()
    {
        if (Asked is not null) Forget();
        else if (IsThinking) StopThinking();
        else if (IsDrafting) CancelDraft();
        else return false;
        return true;
    }

    // ---- Phạm vi ----

    public ObservableCollection<MemoryScope> Scopes { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DraftTitle))]
    [NotifyCanExecuteChangedFor(nameof(SuggestCommand))]
    public partial MemoryScope? Scope { get; set; }
    partial void OnScopeChanged(MemoryScope? value)
    {
        reading.Stop();
        IsReading = false;
        Problem = null;
        Items.Clear();
        Tell();
        if (shown && value is not null) _ = LoadAsync();
    }

    internal void Know(IEnumerable<string> projects)
    {
        string[] names = [.. projects];
        // Đang soạn thì giữ kho của bản nháp dù thư mục dự án không còn, để nó không sang kho chung.
        foreach (var gone in Scopes.Skip(Shared.Length).Where(scope => !(IsDrafting && scope == Scope) && !names.Contains(scope.Id["projects/".Length..])).ToArray()) Scopes.Remove(gone);
        foreach (string name in names) if (ScopeOf(name) is null) Scopes.Add(new("projects/" + name, "Dự án " + name));
        Follow();
        Scope ??= Scopes[0];
    }

    MemoryScope? ScopeOf(string name) => Scopes.FirstOrDefault(scope => scope.Id == "projects/" + name);

    /// <summary>Dự án vừa chọn ở thẻ Hỏi mà kho chưa theo, vì danh sách dự án chưa về.</summary>
    string? project;
    /// <summary>Kho do trang tự chọn. Kho đang chọn khác thế này là người dùng đã tự chọn.</summary>
    MemoryScope? followed;

    /// <summary>Theo dự án vừa chọn ở thẻ Hỏi. Đang soạn dở thì ở nguyên, để bản nháp không sang nhầm kho.</summary>
    internal void Follow(string? name)
    {
        project = name;
        Follow();
    }

    void Follow()
    {
        if (project is null || IsDrafting || ScopeOf(project) is not { } scope) return;
        project = null;
        // Danh sách dự án về muộn thì không giành lại kho người dùng vừa chọn ở thẻ này.
        if (!shown || Scope is null || Scope == followed) Scope = followed = scope;
    }

    // ---- Danh sách ----

    public ObservableCollection<MemoryItem> Items { get; } = [];

    [ObservableProperty]
    public partial string Filter { get; set; } = "";
    async partial void OnFilterChanged(string value)
    {
        // Mỗi lần lọc là một lượt gọi bộ máy, nên chờ ngừng gõ.
        int turn = ++typed;
        await Task.Delay(Pause);
        if (turn == typed && shown) await LoadAsync();
    }

    [ObservableProperty]
    public partial bool IsReading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem), nameof(Note))]
    public partial string? Problem { get; private set; }
    public bool HasProblem => Problem is not null;

    bool tooMany;
    public string Note => HasProblem || IsReading ? "" : tooMany ? "Đang hiện " + MostShown + " mục mới nhất. Lọc để thấy mục cũ hơn."
        : Items.Count > 0 ? "" : Filter.Trim().Length > 0 ? "Không có mục nào khớp." : "Chưa có mục nào.";
    void Tell() => OnPropertyChanged(nameof(Note));

    [RelayCommand]
    public Task ReloadAsync() => LoadAsync();

    /// <param name="failure">Lỗi của việc vừa làm, giữ lại sau khi đọc xong danh sách.</param>
    async Task LoadAsync(string? failure = null)
    {
        if (Scope is not { } scope) return;
        Forget();
        IsReading = true;
        if (await reading.RunAsync(null, "memory", "list", scope.Id, "--find=" + Filter.Trim()) is not { } reply) return;
        IsReading = false;
        Problem = reply.Problem ?? failure;
        // Người dùng có thể vừa mở câu hỏi lại ở một mục sắp bị thay.
        Forget();
        Items.Clear();
        tooMany = reply.Lines.Count > MostShown;
        foreach (var line in reply.Lines.Take(MostShown)) Items.Add(MemoryItem.Parse(line));
        Tell();
    }

    // ---- Duyệt, bỏ, thu hồi ----

    [ObservableProperty]
    internal partial MemoryItem? Asked { get; private set; }

    /// <summary>Đang ghi. Mỗi lúc một lần ghi, và không dừng giữa chừng.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StoreCommand), nameof(SuggestCommand))]
    public partial bool IsWriting { get; private set; }

    [RelayCommand]
    public void Ask(MemoryItem item)
    {
        Forget();
        Asked = item;
        item.Question = item.IsDraft ? "Duyệt #" + item.Id + "? Các AI có quyền đọc kho này sẽ dùng nội dung trên." : "Thu hồi #" + item.Id + "? AI sẽ không dùng mục này nữa.";
    }

    [RelayCommand]
    public void Forget()
    {
        if (Asked is { } item) item.Question = null;
        Asked = null;
    }

    [RelayCommand]
    public Task ConfirmAsync(MemoryItem item) => item == Asked ? ReviewAsync(item, item.IsDraft ? "approve" : "withdraw", item.IsDraft ? "Đã duyệt #" : "Đã thu hồi #") : Task.CompletedTask;

    /// <summary>Không hỏi lại: mục bị bỏ vẫn còn trong danh sách và soạn lại được.</summary>
    [RelayCommand]
    public Task RejectAsync(MemoryItem item) => ReviewAsync(item, "reject", "Đã bỏ #");

    async Task ReviewAsync(MemoryItem item, string action, string done)
    {
        if (Scope is not { } scope || IsWriting) return;
        Forget();
        IsWriting = true;
        var reply = await writing.RunAsync(null, "memory", action, scope.Id, item.Id.ToString(CultureInfo.InvariantCulture), "--digest=" + item.Digest);
        IsWriting = false;
        if (reply is { Problem: null }) toast(done + item.Id + ".", null, null);
        // Người dùng đã sang kho khác thì lỗi của kho này báo nổi, không ghi vào danh sách đang thấy.
        else if (reply is { Problem: { } problem } && (!shown || Scope != scope)) toast(problem, null, null);
        FinishWrite(true);
        // Bị từ chối nghĩa là danh sách đang thấy đã cũ, nên cũng đọc lại.
        if (shown && Scope == scope) await LoadAsync(reply?.Problem);
    }

    // ---- Soạn nháp ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPickScope))]
    public partial bool IsDrafting { get; private set; }
    /// <summary>Đang soạn thì không đổi kho, để nội dung của dự án không ghi nhầm vào kho chung.</summary>
    public bool CanPickScope => !IsDrafting;
    public string DraftTitle => "Nháp mới · " + Scope?.Name;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StoreCommand))]
    public partial string Topic { get; set; } = "";
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StoreCommand))]
    public partial string Body { get; set; } = "";
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StoreCommand))]
    public partial string Source { get; set; } = "";
    /// <summary>Mã của bản đang dùng mà nháp này sẽ thay, trống khi là chủ đề mới.</summary>
    [ObservableProperty]
    public partial string Base { get; set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDraftProblem))]
    public partial string? DraftProblem { get; private set; }
    public bool HasDraftProblem => DraftProblem is not null;

    [RelayCommand]
    public void Draft()
    {
        if (IsDrafting) return;
        Fill("", "", "", "");
    }

    [RelayCommand]
    public void Revise(MemoryItem item)
    {
        if (IsWriting) return;
        // Đang soạn dở thì phần đó lấy lại được, như khi bấm Huỷ.
        CancelDraft();
        Fill(item.Topic, item.Body, item.Source, item.NextBase > 0 ? item.NextBase.ToString(CultureInfo.InvariantCulture) : "");
    }

    void Fill(string topic, string body, string source, string from)
    {
        (Topic, Body, Source, Base) = (topic, body, source, from);
        DraftProblem = null;
        IsDrafting = true;
    }

    [RelayCommand]
    public void CancelDraft()
    {
        // Bản đang được ghi thì không bỏ được nữa.
        if (!IsDrafting || IsWriting) return;
        StopThinking();
        IsDrafting = false;
        var (topic, body, source, from, scope) = (Topic, Body, Source, Base, Scope);
        if ((topic + body + source).Trim().Length > 0) Offer();

        void Offer() => toast("Đã bỏ bản nháp đang soạn.", "Sửa tiếp", Resume);
        void Resume()
        {
            // Chờ ghi xong mới mở lại. Lần ghi bị từ chối thì để yên bản vừa ghi và lý do của nó.
            if (IsWriting) { written = stored => { if (stored) Resume(); else Offer(); }; return; }
            CancelDraft();
            if (scope is not null && !Scopes.Contains(scope)) Scopes.Add(scope);
            Scope = scope;
            Fill(topic, body, source, from);
        }
    }

    /// <summary>Việc bấm "Sửa tiếp" để lại trong lúc đang ghi. Nhận true khi ghi được.</summary>
    Action<bool>? written;
    void FinishWrite(bool stored)
    {
        var next = written;
        written = null;
        next?.Invoke(stored);
    }

    bool CanStore => !IsWriting && Topic.Trim().Length > 0 && Body.Trim().Length > 0 && Source.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanStore))]
    public async Task StoreAsync()
    {
        if (Scope is not { } scope) return;
        long from = 0;
        if (Base.Trim().TrimStart('#') is { Length: > 0 } wanted && !long.TryParse(wanted, NumberStyles.None, CultureInfo.InvariantCulture, out from))
        {
            DraftProblem = "Bản nền là mã số của mục đang dùng, ví dụ 12. Để trống nếu là chủ đề mới.";
            return;
        }
        DraftProblem = null;
        StopThinking();
        IsWriting = true;
        string text = JsonSerializer.Serialize(new Dictionary<string, object> { ["topic"] = Topic, ["body"] = Body, ["source"] = Source, ["base"] = from });
        var reply = await writing.RunAsync(text, "memory", "add", scope.Id);
        IsWriting = false;
        if (reply is not { Problem: null }) { DraftProblem = reply?.Problem; FinishWrite(false); return; }
        IsDrafting = false;
        // Nháp mới phải thấy được trong danh sách. Danh sách đọc lại ngay dưới đây, nên bỏ lượt chờ ngừng gõ.
        Filter = "";
        typed++;
        toast("Đã ghi nháp #" + reply.Lines.Select(line => RecordEngine.Number(line, "id")).FirstOrDefault() + ". Xem lại rồi duyệt.", null, null);
        FinishWrite(true);
        if (shown) await LoadAsync();
    }

    // ---- Gợi ý từ câu trả lời ----

    RecordAnswer? answer;
    string? answered;

    /// <summary>Câu trả lời đang hiện ở thẻ Hỏi, hoặc null khi không còn.</summary>
    internal void Offer(string? project, RecordAnswer? found)
    {
        (answered, answer) = (project, found);
        SuggestCommand.NotifyCanExecuteChanged();
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SuggestCommand))]
    public partial bool IsThinking { get; private set; }

    /// <summary>Chỉ gợi ý vào kho của đúng dự án vừa hỏi, và khi câu trả lời có căn cứ.</summary>
    bool CanSuggest => !IsThinking && !IsWriting && answer is { IsUnsure: false } && Scope?.Id == "projects/" + answered;

    [RelayCommand(CanExecute = nameof(CanSuggest), AllowConcurrentExecutions = true)]
    public async Task SuggestAsync()
    {
        if (!CanSuggest || answer is not { } from) return;
        DraftProblem = null;
        IsThinking = true;
        // Bộ máy chỉ đọc phần đầu, nên không gửi cả câu trả lời rất dài.
        string text = from.ToText();
        if (text.Length > 4000) text = text[..4000];
        if (await thinking.RunAsync(JsonSerializer.Serialize(new Dictionary<string, string> { ["answer"] = text }), "memory", "suggest") is not { } reply) return;
        IsThinking = false;
        if (reply.Problem is not null) { DraftProblem = reply.Problem; return; }
        var (before, source) = (Body, Source);
        Body = reply.Lines.Select(line => RecordEngine.Text(line, "body")).FirstOrDefault() ?? "";
        if (Source.Trim().Length == 0 && from.Sources.FirstOrDefault(one => one.HasFile) is { } place) Source = "file:" + place.File + "#" + place.Line;
        string filled = Source;
        if (before.Trim().Length > 0) toast("Đã thay nội dung bằng gợi ý của Qwen.", "Hoàn tác", () =>
        {
            Body = before;
            if (Source == filled) Source = source;
        });
    }

    [RelayCommand]
    public void StopThinking()
    {
        thinking.Stop();
        IsThinking = false;
    }
}
