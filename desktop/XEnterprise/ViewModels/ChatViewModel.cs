using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using XEnterprise.Services;

namespace XEnterprise.ViewModels;

public sealed partial class MessageViewModel : ObservableObject
{
    static readonly Regex Thinking = new(@"\A\s*<think>.*?(?:</think>|\z)",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);
    readonly StringBuilder text = new();

    public MessageViewModel(string role, string text = "", string? model = null)
    {
        Role = role;
        Model = model;
        this.text.Append(text);
    }

    public string Role { get; }
    public string? Model { get; }
    public bool IsUser => Role == "user";
    public bool IsAnswer => !IsUser;

    /// <summary>Toàn bộ nội dung, phần suy nghĩ nằm trong thẻ think ở đầu.</summary>
    public string Text => text.ToString();
    /// <summary>Phần trả lời, dùng để sao chép và gửi lại cho model.</summary>
    public string Answer => IsUser ? Text : Thinking.Replace(Text, "").Trim();

    public event Action<string>? Appended;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWaiting), nameof(CanAct))]
    public partial bool IsStreaming { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string? Notice { get; set; }

    [ObservableProperty]
    public partial bool IsLast { get; set; }

    /// <summary>Câu hiện trong lúc chưa có chữ nào.</summary>
    public string Waiting { get; init; } = "";

    public bool HasNotice => !string.IsNullOrEmpty(Notice);
    public bool IsWaiting => IsStreaming && text.Length == 0;
    public bool HasText => text.Length > 0;
    public bool CanAct => !IsStreaming;

    public double? Seconds { get; set; }
    public int? Tokens { get; set; }
    public string Stats
    {
        get
        {
            if (Seconds is not > 0 || IsUser) return "";
            var parts = new List<string>();
            if (Model is { Length: > 0 }) parts.Add(Model);
            if (Tokens is > 0 && Seconds >= 0.1) parts.Add(string.Create(Vietnamese.Culture, $"{Tokens / Seconds:0.#} token/giây"));
            parts.Add(string.Create(Vietnamese.Culture, $"{Seconds:0.#} giây"));
            return string.Join("  ·  ", parts);
        }
    }

    public void Append(string piece)
    {
        if (piece.Length == 0) return;
        bool first = text.Length == 0;
        text.Append(piece);
        Appended?.Invoke(piece);
        if (!first) return;
        OnPropertyChanged(nameof(IsWaiting));
        OnPropertyChanged(nameof(HasText));
    }

    public void Finish()
    {
        IsStreaming = false;
        OnPropertyChanged(nameof(Stats));
    }

    public StoredMessage Store() => new()
    {
        Role = Role, Text = Text, Model = Model, Seconds = Seconds, Tokens = Tokens,
        // Bản ghi giữa chừng chỉ được đọc lại khi ứng dụng đã đóng trước lúc trả lời xong.
        Notice = IsStreaming ? "Ứng dụng đóng khi đang trả lời." : Notice,
    };

    public static MessageViewModel From(StoredMessage saved) => new(saved.Role, saved.Text, saved.Model)
    {
        Seconds = saved.Seconds, Tokens = saved.Tokens, Notice = saved.Notice,
    };
}

public sealed partial class ChatViewModel : ObservableObject
{
    readonly IChatClient client;
    CancellationTokenSource? running;
    /// <summary>Một lần gỡ ở cuối hội thoại: câu hỏi cuối cùng câu trả lời của nó, hoặc chỉ câu trả lời khi tạo lại.</summary>
    sealed record Removed(MessageViewModel[] Messages, string Draft)
    {
        public bool IsAnswer => !Messages[0].IsUser;
    }
    // Những lần gỡ còn lấy lại được, tới khi có câu hỏi mới.
    readonly Stack<Removed> removed = [];

    public string Provider { get; }
    public ChatViewModel(IChatClient client, StoredChat? saved = null, string provider = "")
    {
        this.client = client;
        Provider = saved?.Provider ?? provider;
        Id = saved?.Id ?? Guid.NewGuid();
        Title = saved?.Title ?? "";
        Updated = saved?.Updated ?? DateTimeOffset.UtcNow;
        foreach (var message in saved?.Messages ?? []) Messages.Add(MessageViewModel.From(message));
        var last = Messages.LastOrDefault();
        if (last is not null) last.IsLast = true;
        Messages.CollectionChanged += (_, _) =>
        {
            var next = Messages.LastOrDefault();
            if (last == next) return;
            if (last is not null) last.IsLast = false;
            if (next is not null) next.IsLast = true;
            if (last is null || next is null) OnPropertyChanged(nameof(IsEmpty));
            last = next;
        };
    }

    public Guid Id { get; }
    public ObservableCollection<MessageViewModel> Messages { get; } = [];
    public bool IsEmpty => Messages.Count == 0;
    public DateTimeOffset Updated { get; private set; }
    /// <summary>Có thay đổi đáng ghi xuống đĩa.</summary>
    public event Action<ChatViewModel>? Changed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayTitle))]
    public partial string Title { get; set; }
    public string DisplayTitle => Title.Length > 0 ? Title : "Hội thoại mới";

    [ObservableProperty]
    public partial string Draft { get; set; } = "";

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsRenaming { get; set; }

    public static string TitleFrom(string text)
    {
        string line = Regex.Replace(text.Trim(), @"\s+", " ");
        if (line.Length <= 48) return line;
        int cut = line.LastIndexOf(' ', 48);
        return line[..(cut > 24 ? cut : 48)].TrimEnd(' ', ',', '.', ';', ':') + "…";
    }

    public async Task SendAsync(string text, string server, ModelInfo model, string instructions, IChatClient? api = null)
    {
        text = text.Trim();
        if (text.Length == 0 || IsBusy) return;
        removed.Clear();
        if (Title.Length == 0) Title = TitleFrom(text);
        Messages.Add(new MessageViewModel("user", text));
        await AnswerAsync(server, model, instructions, api);
    }

    int LastQuestion()
    {
        int at = Messages.Count - 1;
        while (at >= 0 && !Messages[at].IsUser) at--;
        return at;
    }

    MessageViewModel[] CutFrom(int at)
    {
        MessageViewModel[] cut = [.. Messages.Skip(at)];
        while (Messages.Count > at) Messages.RemoveAt(Messages.Count - 1);
        return cut;
    }

    /// <summary>
    /// Hỏi lại câu cuối. Trả về lời báo khi lượt mới dở dang: không có chữ nào thì câu trả lời cũ đã về chỗ, có chữ thì
    /// câu cũ còn lấy lại được bằng <see cref="PutBack"/>.
    /// </summary>
    public async Task<string?> RegenerateAsync(string server, ModelInfo model, string instructions, IChatClient? api = null)
    {
        int at = LastQuestion();
        if (IsBusy || at < 0) return null;
        var old = CutFrom(at + 1);
        bool keep = old.Any(m => m.Answer.Length > 0);
        if (keep) removed.Push(new(old, ""));
        await AnswerAsync(server, model, instructions, api);
        if (!keep) return null;
        var answer = Messages[^1];
        if (answer.Answer.Length == 0)
        {
            PutBack();
            string why = answer.Notice ?? "Model chỉ suy nghĩ, không trả lời gì.";
            // Còn câu gỡ từ lần trước thì nút Hoàn tác đổi chính câu đang hiện, phải nói rõ.
            return IsAnswerRemoved
                ? "Vẫn giữ câu đang hiện. " + why + " Bấm Hoàn tác để về câu trước nó."
                : "Vẫn giữ câu trả lời cũ. " + why;
        }
        if (answer.HasNotice) return "Câu trả lời mới chưa trọn. " + answer.Notice;
        // Đã có câu trọn vẹn thì bỏ câu cũ cùng những mẩu dở dang trước nó.
        while (IsAnswerRemoved) removed.Pop();
        return null;
    }

    /// <summary>Đưa câu hỏi cuối về ô soạn để sửa, bỏ câu trả lời của nó. Tệp đã lưu giữ nguyên tới khi có câu hỏi mới. False khi không có gì để sửa.</summary>
    public bool EditLast()
    {
        int at = LastQuestion();
        if (IsBusy || at < 0) return false;
        var cut = CutFrom(at);
        removed.Push(new(cut, Draft));
        Draft = cut[0].Text;
        return true;
    }

    public bool CanPutBack => removed.Count > 0;
    bool IsAnswerRemoved => removed.TryPeek(out var last) && last.IsAnswer;

    /// <summary>Lấy lại phần vừa gỡ. False khi đang trả lời hoặc không còn gì để lấy.</summary>
    public bool PutBack()
    {
        if (IsBusy || !removed.TryPop(out var last)) return false;
        if (last.IsAnswer) CutFrom(LastQuestion() + 1);
        // Câu hỏi đã được sửa dở thì để nguyên chữ mới trong ô.
        else if (Draft == last.Messages[0].Text) Draft = last.Draft;
        foreach (var message in last.Messages) Messages.Add(message);
        Changed?.Invoke(this);
        return true;
    }

    public void Stop() => running?.Cancel();

    async Task AnswerAsync(string server, ModelInfo model, string instructions, IChatClient? api)
    {
        var turns = new List<ChatTurn>();
        if (instructions.Trim() is { Length: > 0 } system) turns.Add(new ChatTurn("system", system));
        // Câu trả lời lỗi hoặc rỗng không có gì để model đọc lại.
        foreach (var message in Messages)
            if (message.Answer is { Length: > 0 } content) turns.Add(new ChatTurn(message.Role, content));

        var answer = new MessageViewModel("assistant", model: model.Name)
        {
            IsStreaming = true,
            Waiting = model.Loaded == false ? "Đang nạp " + model.Name + ", có thể mất vài phút." : "Đang chờ model…",
        };
        using var cancel = running = new CancellationTokenSource();
        IsBusy = true;
        Messages.Add(answer);
        Touch();
        bool thinking = false;
        long first = 0;
        try
        {
            await foreach (var chunk in (api ?? client).ChatAsync(server, model.Id, turns, cancel.Token))
            {
                if (first == 0 && (chunk.Reasoning.Length > 0 || chunk.Text.Length > 0)) first = Stopwatch.GetTimestamp();
                if (chunk.Reasoning.Length > 0)
                {
                    if (!thinking && !answer.HasText) { answer.Append("<think>\n"); thinking = true; }
                    if (thinking) answer.Append(chunk.Reasoning);
                }
                if (chunk.Text.Length > 0)
                {
                    if (thinking) { answer.Append("\n</think>\n\n"); thinking = false; }
                    answer.Append(chunk.Text);
                }
                if (chunk.Tokens is { } tokens) answer.Tokens = tokens;
                if (chunk.Finish == "length")
                    answer.Notice = api != null ? "Model đã đạt giới hạn độ dài." : "Câu trả lời bị cắt vì hết độ dài cho phép. Tăng Context Length trong LM Studio nếu cần.";
                else if (chunk.Finish == "content_filter")
                    answer.Notice = "Dịch vụ đã lọc một phần hoặc toàn bộ câu trả lời.";
                else if (chunk.Finish is "tool_calls" or "function_call")
                    answer.Notice = "Model yêu cầu gọi công cụ. Cuộc trò chuyện này chỉ hỗ trợ văn bản.";
                else if (api != null && chunk.Finish is not null and not "stop")
                    answer.Notice = "Dịch vụ báo trạng thái kết thúc bất thường. Câu trả lời có thể chưa đầy đủ.";
            }
            if (!answer.HasText) answer.Notice ??= "Model không trả lời gì. Thử tạo lại hoặc đổi model.";
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { answer.Notice = "Đã dừng."; }
        catch (ChatException ex) { answer.Notice = ex.Message; }
        finally
        {
            if (thinking) answer.Append("\n</think>\n");
            if (first != 0) answer.Seconds = Stopwatch.GetElapsedTime(first).TotalSeconds;
            answer.Finish();
            running = null;
            IsBusy = false;
            Touch();
        }
    }

    void Touch()
    {
        Updated = DateTimeOffset.UtcNow;
        Changed?.Invoke(this);
    }

    public StoredChat Store()
    {
        // Đang tạo lại mà chưa xong thì ghi câu trả lời vừa gỡ. Lượt gỡ ra để sửa thì luôn được ghi.
        bool old = IsAnswerRemoved && Messages[^1] is { IsStreaming: true };
        var kept = removed.Where((part, i) => !part.IsAnswer || old && i == 0).SelectMany(part => part.Messages);
        return new()
        {
            Provider = Provider, Id = Id, Title = Title, Updated = Updated,
            Messages = [.. Messages.Where(m => !m.IsStreaming || m.HasText && !old).Concat(kept).Select(m => m.Store())],
        };
    }

    public string ToMarkdown() => string.Join("\n\n", Messages.Where(m => m.Answer.Length > 0)
        .Select(m => (m.IsUser ? "**Bạn**\n\n" : "**" + (m.Model ?? "Trợ lý") + "**\n\n") + m.Answer));
}
