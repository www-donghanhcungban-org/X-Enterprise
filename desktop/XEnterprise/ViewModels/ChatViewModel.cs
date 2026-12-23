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
        Role = Role, Text = Text, Model = Model, Seconds = Seconds, Tokens = Tokens, Notice = Notice,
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
    // Câu trả lời cũ trong lúc tạo lại, tới khi câu mới có chữ.
    MessageViewModel[] replaced = [];

    public ChatViewModel(IChatClient client, StoredChat? saved = null)
    {
        this.client = client;
        Messages.CollectionChanged += (_, _) =>
        {
            for (int i = 0; i < Messages.Count; i++) Messages[i].IsLast = i == Messages.Count - 1;
            OnPropertyChanged(nameof(IsEmpty));
        };
        Id = saved?.Id ?? Guid.NewGuid();
        Title = saved?.Title ?? "";
        Updated = saved?.Updated ?? DateTimeOffset.UtcNow;
        foreach (var message in saved?.Messages ?? []) Messages.Add(MessageViewModel.From(message));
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

    public async Task SendAsync(string text, string server, ModelInfo model, string instructions)
    {
        text = text.Trim();
        if (text.Length == 0 || IsBusy) return;
        if (Title.Length == 0) Title = TitleFrom(text);
        Messages.Add(new MessageViewModel("user", text));
        await AnswerAsync(server, model, instructions);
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

    /// <summary>Hỏi lại câu cuối. Lượt mới không có chữ nào thì giữ câu trả lời cũ và trả về lý do.</summary>
    public async Task<string?> RegenerateAsync(string server, ModelInfo model, string instructions)
    {
        int at = LastQuestion();
        if (IsBusy || at < 0) return null;
        var old = CutFrom(at + 1);
        if (old.Any(m => m.Answer.Length > 0)) replaced = old;
        await AnswerAsync(server, model, instructions);
        bool failed = replaced.Length > 0 && Messages[^1].Answer.Length == 0;
        replaced = [];
        if (!failed) return null;
        string reason = CutFrom(at + 1)[0].Notice ?? "Model chỉ suy nghĩ, không trả lời gì.";
        foreach (var message in old) Messages.Add(message);
        Changed?.Invoke(this);
        return reason;
    }

    /// <summary>
    /// Đưa câu hỏi cuối về ô soạn để sửa, bỏ câu trả lời của nó. Trả về cách lấy lại, hoặc null khi không có gì để sửa.
    /// Cách lấy lại trả false khi hội thoại đã đi tiếp.
    /// </summary>
    public Func<bool>? EditLast()
    {
        int at = LastQuestion();
        if (IsBusy || at < 0) return null;
        var taken = CutFrom(at);
        string draft = Draft, question = taken[0].Text;
        Draft = question;
        Changed?.Invoke(this);
        return () =>
        {
            if (IsBusy || Messages.Count != at) return false;
            foreach (var message in taken) Messages.Add(message);
            // Câu hỏi đã được sửa dở thì để nguyên chữ mới trong ô.
            if (Draft == question) Draft = draft;
            Changed?.Invoke(this);
            return true;
        };
    }

    public void Stop() => running?.Cancel();

    async Task AnswerAsync(string server, ModelInfo model, string instructions)
    {
        var turns = new List<ChatTurn>();
        if (instructions.Trim() is { Length: > 0 } system) turns.Add(new ChatTurn("system", system));
        // Câu trả lời lỗi hoặc rỗng không có gì để model đọc lại.
        turns.AddRange(Messages.Where(m => m.Answer.Length > 0).Select(m => new ChatTurn(m.Role, m.Answer)));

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
            await foreach (var chunk in client.ChatAsync(server, model.Id, turns, cancel.Token))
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
                    answer.Notice = "Câu trả lời bị cắt vì hết độ dài cho phép. Tăng Context Length trong LM Studio nếu cần.";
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

    public StoredChat Store() => new()
    {
        Id = Id, Title = Title, Updated = Updated,
        // Câu trả lời đang chạy được ghi khi xong. Đang tạo lại mà chưa có chữ mới thì ghi câu cũ.
        Messages = [.. Messages.Where(m => !m.IsStreaming).Concat(Messages is [.., { IsStreaming: true, Answer.Length: 0 }] ? replaced : []).Select(m => m.Store())],
    };

    public string ToMarkdown() => string.Join("\n\n", Messages.Where(m => m.Answer.Length > 0)
        .Select(m => (m.IsUser ? "**Bạn**\n\n" : "**" + (m.Model ?? "Trợ lý") + "**\n\n") + m.Answer));
}
