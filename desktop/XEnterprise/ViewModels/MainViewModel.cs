using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XEnterprise.Launch;
using XEnterprise.Services;
using XEnterprise.Typing;

namespace XEnterprise.ViewModels;

public enum Link { Connecting, Online, NoModel, Offline }

public sealed record GroupHeader(string Title);

public sealed record SlashCommand(string Name, string Title, string Shortcut, Action Run);

/// <summary>Mẫu câu hỏi. Nội dung của người dùng nằm giữa <c>Before</c> và <c>After</c>.</summary>
public sealed record Starter(string Title, string Hint, string Before, string After = "");

public sealed partial class MainViewModel : ObservableObject
{
    readonly IChatClient client;
    readonly ILauncher launcher;
    readonly Storage storage;
    readonly Settings settings;
    readonly AppPage? module;
    readonly SlashCommand[] commands;
    readonly List<ChatViewModel> chats = [];
    // Hội thoại chưa gửi câu nào. Giữ lại để chữ đang soạn còn nguyên khi xem hội thoại khác.
    readonly Dictionary<string, ChatViewModel> blanks = [];
    int toastNumber, refreshing;

    internal MainViewModel(IChatClient client, Storage storage, Settings settings, TypingService typing, IFiles files, IStudio studio, ProjectBook projects, ILauncher launcher, AppPage? module)
    {
        this.module = module;
        this.client = client;
        this.storage = storage;
        this.launcher = launcher;
        this.settings = settings;
        Typing = typing;
        Options = new SettingsViewModel(settings, typing) { AI = new(storage.KeyFolder) };
        Options.AI.Applied += () =>
        {
            refreshing++;
            asking = wanted = StartProblem = null;
            qwen = null;
            IsModelMenuOpen = false;
            Disconnect();
            Current = Blank();
            Rebuild();
            Link = Link.Connecting;
            _ = RefreshModelsAsync();
        };
        Options.Changed += () =>
        {
            Save(storage.Save(settings));
            OnPropertyChanged(nameof(TextSize));
        };
        Options.ServerChanged += () =>
        {
            StartProblem = null;
            _ = RefreshModelsAsync();
        };
        typing.Changed += () =>
        {
            OnPropertyChanged(nameof(TypingLabel));
            OnPropertyChanged(nameof(TypingHint));
            OnPropertyChanged(nameof(TypingOn));
        };
        commands =
        [
            new("/moi", "Hội thoại mới", "Ctrl+N", NewChat),
            new("/model", "Chọn model", "Ctrl+M", () => IsModelMenuOpen = true),
            new(StartCommand, "Khởi động Qwen 9B", "", () => _ = StartQwenAsync()),
            new("/taolai", "Tạo lại câu trả lời cuối", "Ctrl+R", () => _ = RegenerateAsync()),
            new("/sua", "Sửa câu hỏi cuối", "↑", EditLast),
            new("/saochep", "Sao chép cả hội thoại", "", CopyChat),
            new("/xoa", "Xoá hội thoại này", "", () => Delete(Current)),
            new("/gotv", "Bật hoặc tắt gõ tiếng Việt", "Ctrl+Space", ToggleTyping),
            new("/caidat", "Cài đặt", "Ctrl+,", () => IsSettingsOpen = true),
            new("/phimtat", "Xem phím tắt", "F1", () => IsHelpOpen = true),
        ];
        IsSidebarOpen = settings.SidebarOpen;
        Page = module ?? settings.Page;
        Files = new FilesViewModel(files, settings, () => Save(storage.Save(settings)), ShowToast);
        Studio = new StudioViewModel(studio, files, storage, settings, () => Save(storage.Save(settings)), ShowToast);
        Studio.CopyRequested += text => CopyRequested?.Invoke(text);
        Studio.ShowInFiles += Reveal;
        void Reveal(string path)
        {
            // Đang duyệt bằng x-workspaces thì mục ngoài kho không mở, cũng không thêm tab.
            if (Files.VaultOnly && !VaultBrowser.IsVirtual(path)) { ShowToast("Mục này nằm ngoài x-workspaces nên không mở."); return; }
            if (!IsStandalone) { ShowInFiles(path); return; }
            var directory = files.FolderExists(path) ? path : Path.GetDirectoryName(path);
            if (directory is null || !files.FolderExists(directory)) { ShowToast("Không tìm thấy thư mục."); return; }
            try { files.Open(directory); }
            catch (FileProblem ex) { ShowToast(ex.Message); }
        }
        Launch = new LaunchViewModel(projects, launcher, studio, Reveal, ShowToast);
        Launch.Records.VaultOnly = Files.VaultOnly;
        Launch.CopyRequested += text => CopyRequested?.Invoke(text);
        Launch.Cleanup.LetGo = Files.LetGo;
        if (SupportsChat)
            foreach (var saved in storage.LoadChats()) Track(new ChatViewModel(client, saved));
        Current = Blank();
        Rebuild();
        // Ghi ngay, để bản sao có thật trước khi báo và lần mở sau không báo lại.
        if (Files.VaultOnly && storage.HasOldPlaces) Save(storage.Save(settings));
        if (storage.Problem is { } problem) HoldToast(problem);
    }

    void ShowInFiles(string path)
    {
        // Mở ở tab riêng để không mất thư mục đang xem.
        if (!Files.OpenTab(FolderTab.Home)) return;
        ShowPage(AppPage.Files);
        _ = Files.GoToTextAsync(path);
    }

    internal TypingService Typing { get; }
    public SettingsViewModel Options { get; }
    public double TextSize => settings.TextSize;

    // ---- Trang ----

    public FilesViewModel Files { get; }
    public StudioViewModel Studio { get; }
    public LaunchViewModel Launch { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiles), nameof(IsChat), nameof(IsStudio), nameof(IsLaunch), nameof(IsToastOnTop))]
    public partial AppPage Page { get; private set; }
    // Lần đầu được đặt khi các trang chưa dựng xong.
    partial void OnPageChanged(AppPage value) => Launch?.OnShown(value == AppPage.Launch);
    public bool IsStandalone => module.HasValue;
    public bool SupportsChat => module is null or AppPage.Chat;
    public string WindowTitle => module switch
    {
        AppPage.Files => "Tệp · X-Enterprise",
        AppPage.Chat => "Trò chuyện · X-Enterprise",
        AppPage.Studio => "Studio · X-Enterprise",
        AppPage.Launch => "X-Launch · X-Enterprise",
        _ => "X-Enterprise",
    };

    [RelayCommand]
    void RunStandalone()
    {
        if (IsStandalone) return;
        try
        {
            if (Environment.ProcessPath is not { } exe) throw new InvalidOperationException();
            using var child = System.Diagnostics.Process.Start(Program.ModuleStart(exe, Page));
            if (child is null) ShowToast("Không mở được cửa sổ độc lập.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            ShowToast("Không mở được cửa sổ độc lập. Kiểm tra tệp chạy X-Enterprise.");
        }
    }

    public bool IsFiles => Page == AppPage.Files;
    public bool IsChat => Page == AppPage.Chat;
    public bool IsStudio => Page == AppPage.Studio;
    public bool IsLaunch => Page == AppPage.Launch;

    /// <summary>Tên trang tới từ dòng lệnh. Tên lạ thì ở nguyên trang cũ.</summary>
    internal void ShowPage(string name)
    {
        if (!int.TryParse(name, out _) && Enum.TryParse<AppPage>(name, ignoreCase: true, out var page) && Enum.IsDefined(page)) ShowPage(page);
    }

    [RelayCommand]
    public void ShowPage(AppPage page)
    {
        if (module.HasValue && page != module) return;
        IsSettingsOpen = IsHelpOpen = IsModelMenuOpen = false;
        if (page == Page) { FocusComposer?.Invoke(); return; }
        Page = page;
        settings.Page = page;
        Save(storage.Save(settings));
    }

    // ---- Danh sách hội thoại ----

    /// <summary>Tiêu đề nhóm và hội thoại, theo thứ tự hiển thị.</summary>
    public ObservableCollection<object> Sidebar { get; } = [];

    [ObservableProperty]
    public partial string Search { get; set; } = "";
    partial void OnSearchChanged(string value) => Rebuild();
    public bool NothingFound => Sidebar.Count == 0 && Search.Trim().Length > 0;
    public bool NoHistory => Sidebar.Count == 0 && Search.Trim().Length == 0;

    [ObservableProperty]
    public partial ChatViewModel Current { get; set; }
    partial void OnCurrentChanged(ChatViewModel oldValue, ChatViewModel newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
            oldValue.PropertyChanged -= CurrentPropertyChanged;
        }
        newValue.IsSelected = true;
        newValue.PropertyChanged += CurrentPropertyChanged;
        UpdateSlash();
        NotifySend();
    }

    void CurrentPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChatViewModel.Draft)) UpdateSlash();
        if (e.PropertyName is nameof(ChatViewModel.Draft) or nameof(ChatViewModel.IsBusy)) NotifySend();
    }

    ChatViewModel Blank()
    {
        if (blanks.TryGetValue(Options.AI.Scope, out var blank)) return blank;
        blanks[Options.AI.Scope] = blank = new ChatViewModel(client, provider: Options.AI.Scope);
        blank.Changed += OnChatChanged;
        return blank;
    }

    void Track(ChatViewModel chat)
    {
        chat.Changed += OnChatChanged;
        chats.Add(chat);
    }

    void OnChatChanged(ChatViewModel chat)
    {
        if (blanks.GetValueOrDefault(chat.Provider) == chat)
        {
            blanks.Remove(chat.Provider);
            chats.Add(chat);
        }
        if (settings.SaveHistory) Save(storage.Save(chat.Store()));
        Rebuild();
    }

    void Rebuild()
    {
        string wanted = Vietnamese.Fold(Search.Trim());
        var now = DateTimeOffset.Now;
        var rows = new List<object>();
        string? group = null;
        foreach (var chat in chats.Where(c => c.Provider == Options.AI.Scope).OrderByDescending(c => c.Updated))
        {
            if (wanted.Length > 0 && !Vietnamese.Fold(chat.Title).Contains(wanted, StringComparison.Ordinal) &&
                !chat.Messages.Any(m => Vietnamese.Fold(m.Answer).Contains(wanted, StringComparison.Ordinal))) continue;
            string day = Vietnamese.DayGroup(chat.Updated, now);
            if (day != group) rows.Add(new GroupHeader(group = day));
            rows.Add(chat);
        }
        // Giữ nguyên khi không đổi, để danh sách không nhảy vị trí cuộn.
        if (!rows.SequenceEqual(Sidebar))
        {
            Sidebar.Clear();
            foreach (var row in rows) Sidebar.Add(row);
        }
        OnPropertyChanged(nameof(NothingFound));
        OnPropertyChanged(nameof(NoHistory));
    }

    [RelayCommand]
    public void NewChat()
    {
        ShowPage(AppPage.Chat);
        Current = Blank();
        if (IsNarrow) IsSidebarOpen = false;
        FocusComposer?.Invoke();
    }

    [RelayCommand]
    public void Open(ChatViewModel chat)
    {
        if (chat.Provider != Options.AI.Scope) return;
        Current = chat;
        IsSettingsOpen = false;
        if (IsNarrow) IsSidebarOpen = false;
        FocusComposer?.Invoke();
    }

    [RelayCommand]
    public void Rename(ChatViewModel chat) => chat.IsRenaming = true;
    public bool IsRenaming => chats.Any(chat => chat.IsRenaming);

    public void FinishRename(ChatViewModel chat, string? title)
    {
        if (!chat.IsRenaming) return;
        chat.IsRenaming = false;
        if (title?.Trim() is not { Length: > 0 } name || name == chat.Title) return;
        chat.Title = name.Length > 120 ? name[..120] : name;
        if (settings.SaveHistory) Save(storage.Save(chat.Store()));
        Rebuild();
    }

    [RelayCommand]
    public void Delete(ChatViewModel chat)
    {
        if (!chats.Remove(chat)) return;
        // Gỡ trước khi dừng, để phần model đang trả lời không ghi tệp trở lại.
        chat.Changed -= OnChatChanged;
        chat.Stop();
        var stored = storage.LoadChat(chat.Id);
        Save(storage.Delete(chat.Id));
        if (chat == Current) Current = Blank();
        Rebuild();
        ShowToast("Đã xoá “" + chat.DisplayTitle + "”.", "Hoàn tác", () =>
        {
            // Trả lại đúng tệp đã xoá, kể cả khi đang tắt lưu hội thoại.
            if (stored is not null) Save(storage.Save(stored));
            // Vừa bị gỡ rỗng thì trên đĩa vẫn còn đủ, nên trả lại cả phần đó.
            if (chat.IsEmpty) chat.PutBack();
            Track(chat);
            OnChatChanged(chat);
            Return(chat);
        });
    }

    /// <summary>Quay lại hội thoại vừa được hoàn tác. Còn phần đã gỡ trước đó thì mời lấy lại tiếp.</summary>
    void Return(ChatViewModel chat)
    {
        if (chat.Provider != Options.AI.Scope) return;
        Current = chat;
        FocusComposer?.Invoke();
        if (chat.CanPutBack) OfferBack(chat, "Đã hoàn tác. Bấm lần nữa để lấy lại phần đã gỡ trước đó.");
    }

    void OfferBack(ChatViewModel chat, string text) => ShowToast(text, "Hoàn tác", () =>
    {
        if (!chat.CanPutBack) ShowToast("Hội thoại đã có câu hỏi mới hoặc câu trả lời mới, không trả lại câu cũ được.");
        else if (chat.IsBusy) OfferBack(chat, "Đợi trả lời xong rồi bấm Hoàn tác.");
        else if (chat.PutBack()) Return(chat);
    });

    // ---- Model và kết nối ----

    public ObservableCollection<ModelInfo> Models { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModelLabel), nameof(HasModel))]
    public partial ModelInfo? Model { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinkLabel), nameof(ModelLabel), nameof(IsOnline), nameof(IsOffline),
        nameof(HasNoModel), nameof(IsBlocked), nameof(LinkAdvice))]
    [NotifyPropertyChangedFor(nameof(CanRetry), nameof(HasSteps), nameof(NeedsModel), nameof(HasGuide), nameof(GuideTitle), nameof(GuideReason), nameof(HasStart))]
    public partial Link Link { get; set; } = Link.Connecting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinkAdvice), nameof(GuideTitle), nameof(GuideReason))]
    public partial string LinkProblem { get; set; } = "";

    /// <summary>Không có gì ở địa chỉ LM Studio. Chỉ khi đó mới hướng dẫn bật máy chủ.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinkLabel), nameof(LinkAdvice), nameof(HasSteps), nameof(GuideTitle), nameof(GuideReason), nameof(HasStart))]
    public partial bool IsUnreachable { get; set; }

    [ObservableProperty]
    public partial bool IsModelMenuOpen { get; set; }
    partial void OnIsModelMenuOpenChanged(bool value) { if (value) CheckModels(); }

    public bool HasModel => Model is not null;
    public bool IsOnline => Link == Link.Online;
    public bool IsOffline => Link == Link.Offline;
    public bool HasNoModel => Link == Link.NoModel;
    public bool IsBlocked => IsOffline || HasNoModel;
    public string ModelLabel => Model?.Name ?? Link switch
    {
        _ when IsStarting => StartLabel,
        Link.Connecting => "Đang tìm model…",
        Link.Offline => "Chưa nối LM Studio",
        _ => "Chưa có model",
    };
    public string LinkAdvice => Link switch
    {
        _ when IsStarting => "Đang mở LM Studio và nạp model, có thể mất vài phút.",
        _ when StartProblem is not null => StartProblem,
        Link.Offline => LinkProblem + (IsUnreachable ? " Mở LM Studio rồi bật máy chủ ở mục Developer." : ""),
        Link.NoModel => "LM Studio đang chạy nhưng chưa có model. Tải một model trong LM Studio.",
        _ => LinkLabel,
    };
    public string LinkLabel => Options.AI.External ? Options.AI.Current : Link switch
    {
        _ when IsStarting => "Đang khởi động Qwen 9B",
        Link.Connecting => "Đang kết nối LM Studio",
        Link.Online => "LM Studio · " + Models.Count + " model",
        Link.NoModel => "LM Studio chưa có model",
        _ => IsUnreachable ? "LM Studio chưa chạy" : "LM Studio chưa sẵn sàng",
    };

    /// <summary>Địa chỉ đang được hỏi danh sách model.</summary>
    string? asking;

    /// <summary>
    /// Hỏi lại danh sách model khi người dùng vừa quay lại hoặc sắp chọn, trừ lúc đang trả lời.
    /// Đang hỏi dở đúng địa chỉ này thì chờ: hỏi thêm là bỏ câu trả lời sắp về, và máy chủ chậm thì không bao giờ có danh sách.
    /// </summary>
    public void CheckModels() { if (!Options.AI.External && !Current.IsBusy && asking != settings.Server) _ = RefreshModelsAsync(); }

    [RelayCommand]
    public async Task RefreshModelsAsync()
    {
        if (!SupportsChat) return;
        // Máy chủ mở trước khi nạp xong. Nối lúc này thì câu hỏi gửi sớm làm LM Studio nạp thêm một model nữa.
        if (Options.AI.External)
        {
            if (!Models.SequenceEqual(Options.AI.Models))
            {
                Models.Clear();
                foreach (var item in Options.AI.Models) Models.Add(item);
            }
            Model ??= Models.First();
            LinkProblem = "";
            Link = Link.Online;
            OnPropertyChanged(nameof(HasStart));
            OnPropertyChanged(nameof(LinkLabel));
            NotifySend();
            return;
        }
        if (IsStarting && LocalTools.IsQwenServer(settings.Server)) Disconnect();
        else await LoadModelsAsync();
    }

    /// <summary>Trả về false khi câu trả lời bị bỏ vì đã có yêu cầu mới hơn hoặc địa chỉ đã đổi.</summary>
    async Task<bool> LoadModelsAsync()
    {
        // Yêu cầu mới nhất thắng khi đổi địa chỉ giữa lúc đang hỏi địa chỉ cũ.
        int number = ++refreshing;
        string server = asking = settings.Server;
        try
        {
            var found = await client.ListModelsAsync(server, CancellationToken.None);
            if (number != refreshing || server != settings.Server) return false;
            var started = found.FirstOrDefault(m => m.Id == wanted);
            var chosen = started ?? Same(found, Model ?? new(settings.ModelId ?? "", settings.Model ?? "", settings.ModelDetail ?? "", null))
                ?? found.FirstOrDefault(m => m.IsLoaded) ?? found.FirstOrDefault();
            if (!found.SequenceEqual(Models))
            {
                Models.Clear();
                foreach (var model in found) Models.Add(model);
            }
            Model = chosen;
            if (started is not null)
            {
                StartProblem = null;
                Remember(started);
            }
            LinkProblem = "";
            Link = found.Count > 0 ? Link.Online : Link.NoModel;
        }
        catch (ChatException ex)
        {
            if (number != refreshing || server != settings.Server) return false;
            Models.Clear();
            Model = null;
            LinkProblem = ex.Message;
            IsUnreachable = ex.Unreachable;
            Link = Link.Offline;
        }
        finally { if (number == refreshing) asking = null; }
        qwen = LocalTools.IsQwenServer(settings.Server) ? launcher.Tools().FirstOrDefault(tool => tool.Id == LocalTools.Qwen && tool.IsReady) : null;
        OnPropertyChanged(nameof(HasStart));
        OnPropertyChanged(nameof(LinkLabel));
        NotifySend();
        return true;
    }

    /// <summary>Chưa cho gửi tới khi có danh sách model mới.</summary>
    void Disconnect()
    {
        Models.Clear();
        Model = null;
        if (IsOnline) Link = Link.NoModel;
        NotifySend();
    }

    // ---- Khởi động Qwen 9B ----

    const string StartCommand = "/khoidong";
    LocalTool? qwen;
    // Model người dùng vừa đòi, chọn nó ngay khi thấy trong danh sách, kể cả khi nó được nạp bằng đường khác.
    string? wanted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartLabel), nameof(LinkLabel), nameof(LinkAdvice), nameof(ModelLabel), nameof(CanRetry), nameof(NeedsModel), nameof(HasSteps), nameof(GuideTitle), nameof(GuideReason))]
    public partial bool IsStarting { get; private set; }

    /// <summary>Lý do lần khởi động gần nhất không được. Giữ cả khi máy chủ đã lên, vì model chưa được nạp.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinkAdvice), nameof(HasGuide), nameof(GuideTitle), nameof(GuideReason), nameof(HasStart))]
    public partial string? StartProblem { get; private set; }

    /// <summary>Máy có đủ Qwen 9B và bật nó thì hết bế tắc. Máy chủ đang đòi mã truy cập thì bật lại không giúp được.</summary>
    public bool HasStart => qwen is not null && (HasNoModel || IsOffline && IsUnreachable || StartProblem is not null
        // Máy chủ đã mở nhưng chưa nạp gì. Có model khác đang nạp thì AI.ps1 từ chối, nên không mời.
        || IsOnline && Models.All(m => m.Loaded == false));
    public string StartLabel => IsStarting ? "Đang khởi động Qwen 9B…" : "Khởi động Qwen 9B";

    public bool CanRetry => IsBlocked && !IsStarting;
    public bool NeedsModel => HasNoModel && !IsStarting;
    public bool HasSteps => IsOffline && IsUnreachable && !IsStarting;
    public bool HasGuide => IsBlocked || StartProblem is not null;
    public string GuideTitle => IsStarting ? "Đang khởi động Qwen 9B" : StartProblem is not null ? "Chưa khởi động được Qwen 9B"
        : HasNoModel ? "LM Studio đang chạy nhưng chưa có model" : IsUnreachable ? "Bật LM Studio để bắt đầu" : LinkProblem;
    public string? GuideReason => IsStarting ? null : StartProblem ?? (IsOffline && IsUnreachable ? LinkProblem : null);

    [RelayCommand]
    public async Task StartQwenAsync()
    {
        if (IsStarting || !HasStart || qwen is not { } tool) return;
        // Bỏ câu trả lời của lần hỏi danh sách đang dở.
        refreshing++;
        asking = null;
        IsStarting = true;
        StartProblem = null;
        IsModelMenuOpen = false;
        Disconnect();
        FocusComposer?.Invoke();
        try
        {
            try { await launcher.StartQwenAsync(tool); }
            catch (LaunchProblem ex) { StartProblem = ex.Message; }
            if (Options.AI.External) { StartProblem = null; return; }
            wanted = LocalTools.QwenModel;
            // Còn tính là đang khởi động tới khi có danh sách, để không ai bấm thêm lần nữa. Đổi địa chỉ rồi đổi về thì hỏi lại.
            while (!Options.AI.External && !await LoadModelsAsync() && !Options.AI.External && LocalTools.IsQwenServer(settings.Server)) { }
        }
        finally { IsStarting = false; }
        if (StartProblem is { } problem && !IsChat) ShowToast("Chưa khởi động được Qwen 9B. " + problem, "Xem", () => ShowPage(AppPage.Chat));
    }

    /// <summary>Tìm lại một model. Hai bản có thể trùng tên, trùng cả mô tả, còn mã thì có thể đổi khi model được nạp.</summary>
    internal static ModelInfo? Same(IReadOnlyCollection<ModelInfo> models, ModelInfo? wanted) =>
        models.FirstOrDefault(m => m.Id == wanted?.Id && m.Name == wanted.Name && m.Detail == wanted.Detail)
        ?? models.FirstOrDefault(m => m.Name == wanted?.Name && m.Detail == wanted.Detail)
        ?? models.FirstOrDefault(m => m.Name == wanted?.Name);

    [RelayCommand]
    public void PickModel(ModelInfo model)
    {
        Model = model;
        StartProblem = null;
        Remember(model);
        IsModelMenuOpen = false;
        NotifySend();
        FocusComposer?.Invoke();
    }

    void Remember(ModelInfo model)
    {
        wanted = null;
        if (Options.AI.External) return;
        settings.Model = model.Name;
        settings.ModelDetail = model.Detail;
        settings.ModelId = model.Id;
        Save(storage.Save(settings));
    }

    // ---- Ô soạn ----

    public event Action? FocusComposer;
    /// <summary>Đưa con trỏ tới đúng chỗ dán trong ô soạn.</summary>
    public event Action<int>? PlaceCaret;
    public event Action<string>? CopyRequested;

    public bool CanSend => Current.Provider == Options.AI.Scope && !Current.IsBusy && HasModel && !IsSlashOpen && Current.Draft.Trim().Length > 0;
    void NotifySend()
    {
        OnPropertyChanged(nameof(CanSend));
        SendCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanSend), AllowConcurrentExecutions = true)]
    public async Task SendAsync()
    {
        if (!CanSend || Model is not { } model) return;
        var chat = Current;
        string text = chat.Draft;
        chat.Draft = "";
        StartProblem = wanted = null;
        await chat.SendAsync(text, settings.Server, model, Options.AI.External ? "" : settings.Instructions, Options.AI.Active);
        AfterAnswer(model, chat.Messages.LastOrDefault() is { HasNotice: true });
    }

    [RelayCommand]
    public async Task RegenerateAsync()
    {
        if (Current.Provider != Options.AI.Scope || Current.IsBusy || Model is not { } model) return;
        // Đi tiếp với model đang chọn, như khi gửi câu mới: bỏ câu lỗi khởi động và ý định đổi sang Qwen.
        StartProblem = wanted = null;
        var chat = Current;
        string? problem = await chat.RegenerateAsync(settings.Server, model, Options.AI.External ? "" : settings.Instructions, Options.AI.Active);
        // Hội thoại vừa bị xoá thì để nguyên thông báo có nút Hoàn tác.
        if (problem is not null && chats.Contains(chat))
        {
            if (chat.CanPutBack) OfferBack(chat, problem);
            else ShowToast(problem);
        }
        AfterAnswer(model, problem is not null || chat.Messages.LastOrDefault() is { HasNotice: true });
    }

    void AfterAnswer(ModelInfo used, bool failed)
    {
        // Lỗi giữa chừng thì cập nhật chấm trạng thái. Model vừa được nạp thì cập nhật nhãn, để câu sau không báo “Đang nạp”.
        if (!Options.AI.External && (failed || used.Loaded == false)) _ = RefreshModelsAsync();
    }

    [RelayCommand]
    public void Stop() => Current.Stop();

    [RelayCommand]
    public void EditLast() => TryEditLast();

    public bool TryEditLast()
    {
        if (!Current.EditLast()) return false;
        FocusComposer?.Invoke();
        OfferBack(Current, "Đã đưa câu hỏi về ô soạn, bỏ câu trả lời cũ.");
        return true;
    }

    [RelayCommand]
    public void UseStarter(Starter starter)
    {
        string kept = Current.Draft;
        // Bấm nhầm thẻ rồi bấm thẻ khác thì đổi mẫu, không lồng mẫu này vào mẫu kia.
        if (Starters.FirstOrDefault(s => kept.Length >= s.Before.Length + s.After.Length && kept.StartsWith(s.Before, StringComparison.Ordinal) &&
            kept.EndsWith(s.After, StringComparison.Ordinal)) is { } last) kept = kept[last.Before.Length..^last.After.Length];
        Current.Draft = starter.Before + kept + starter.After;
        PlaceCaret?.Invoke(starter.Before.Length + kept.Length);
    }

    [RelayCommand]
    public void Copy(MessageViewModel message)
    {
        CopyRequested?.Invoke(message.Answer);
        ShowToast("Đã sao chép.");
    }

    void CopyChat()
    {
        if (Current.IsEmpty) return;
        CopyRequested?.Invoke(Current.ToMarkdown());
        ShowToast("Đã sao chép cả hội thoại.");
    }

    // Bấm vào sẽ điền ô soạn, người dùng dán nội dung rồi mới gửi.
    public IReadOnlyList<Starter> Starters { get; } =
    [
        new("Tóm tắt văn bản", "Giữ số liệu và ngoại lệ",
            "Tóm tắt văn bản sau thành các ý chính, giữ nguyên số liệu và ngoại lệ:\n\n"),
        new("Soạn email", "Ngắn, lịch sự, đúng việc",
            "Soạn một email ngắn, lịch sự bằng tiếng Việt về việc: "),
        new("Đối chiếu số liệu", "Tìm chỗ lệch giữa hai bảng",
            "So hai bảng sau và liệt kê những dòng lệch nhau, kèm mức chênh:\n\nBảng 1:\n", "\n\nBảng 2:\n"),
        new("Giải thích đoạn mã", "Nó làm gì, có lỗi nào",
            "Giải thích đoạn mã sau làm gì và chỉ ra lỗi nếu có:\n\n```\n", "\n```"),
    ];

    // ---- Lệnh gạch chéo ----

    public ObservableCollection<SlashCommand> Slash { get; } = [];
    public bool IsSlashOpen => Slash.Count > 0;
    /// <summary>Nút Lệnh chỉ dùng được khi không đè lên chữ đang soạn.</summary>
    public bool CanSlash => IsSlashOpen || Current.Draft.Length == 0;

    [ObservableProperty]
    public partial int SlashIndex { get; set; }

    void UpdateSlash()
    {
        string draft = Current.Draft;
        var matches = draft.StartsWith('/') && !draft.Contains(' ') && !draft.Contains('\n')
            ? commands.Where(c => (c.Name != StartCommand || HasStart && !IsStarting) && (c.Name.StartsWith(Vietnamese.Fold(draft), StringComparison.Ordinal) ||
                (draft.Length > 1 && Vietnamese.Fold(c.Title).Contains(Vietnamese.Fold(draft[1..]), StringComparison.Ordinal))))
            : [];
        Slash.Clear();
        foreach (var command in matches) Slash.Add(command);
        SlashIndex = 0;
        OnPropertyChanged(nameof(IsSlashOpen));
        OnPropertyChanged(nameof(CanSlash));
    }

    public void MoveSlash(int step) => SlashIndex = (SlashIndex + step + Slash.Count) % Slash.Count;

    [RelayCommand]
    public void RunSlash(SlashCommand? command)
    {
        command ??= SlashIndex >= 0 && SlashIndex < Slash.Count ? Slash[SlashIndex] : null;
        if (command is null) return;
        Current.Draft = "";
        command.Run();
    }

    // ---- Bộ gõ ----

    internal Func<Task<string?>>? PickTyping { get; set; }

    bool YieldToTyping()
    {
        bool changed = settings.Typing == TypingMode.BuiltIn;
        if (changed) Options.TypingIndex = (int)TypingMode.Auto;
        else Typing.Refresh();
        return changed;
    }

    [RelayCommand]
    internal async Task RunTypingAsync()
    {
        if (Typing.SystemRunning)
        {
            ShowToast((YieldToTyping() ? "Đã chuyển sang Tự động. " : "") +
                "X-Typing đang chạy. Nhấp đúp biểu tượng ở khay hệ thống để mở.");
            return;
        }
        if (!OperatingSystem.IsWindows()) { ShowToast("X-Typing độc lập cần Windows."); return; }
        try
        {
            var path = settings.TypingExecutable;
            string? hash = null;
            if (TypingApp.ValidPath(path) && File.Exists(path) && settings.TypingDigest is { Length: 64 } digest)
                hash = TypingApp.Start(path, digest);
            if (hash is null)
            {
                if (PickTyping is null || await PickTyping() is not { } selected) return;
                hash = TypingApp.Start(selected, null);
                settings.TypingExecutable = selected;
                settings.TypingDigest = hash;
                Save(storage.Save(settings));
            }
            if (YieldToTyping())
                ShowToast("Đã chuyển sang Tự động để tránh gõ dấu hai lần.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or BadImageFormatException or
            UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        {
            settings.TypingExecutable = settings.TypingDigest = null;
            Save(storage.Save(settings));
            ShowToast("Không mở được X-Typing. Bấm lại để chọn X-Typing.exe.");
        }
    }

    public bool TypingOn => Typing.Vietnamese;
    public string TypingLabel => Typing.Vietnamese ? "VI" : "EN";
    public string TypingHint => Typing.Yielding
        ? "X-Typing của máy đang gõ " + (Typing.Vietnamese ? "tiếng Việt" : "tiếng Anh") + ". Đổi bằng Ctrl+Space."
        : !Typing.Available ? "Bộ gõ trong ứng dụng đang tắt. Bật lại trong Cài đặt."
        : Typing.Vietnamese ? "X-Typing tích hợp · Telex. Ctrl+Space để tắt, F9 để lấy lại phím gốc."
        : "Đang gõ tiếng Anh. Ctrl+Space để bật Telex.";

    [RelayCommand]
    public void ToggleTyping()
    {
        if (Typing.Toggle()) Save(storage.Save(settings));
        else ShowToast(TypingHint);
        FocusComposer?.Invoke();
    }

    // ---- Khung cửa sổ ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToastOnTop))]
    public partial bool IsSidebarOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToastOnTop))]
    public partial bool IsNarrow { get; set; }
    public bool IsNarrowPaneOpen => IsNarrow && IsSidebarOpen;
    partial void OnIsNarrowChanged(bool value) => IsSidebarOpen = !value && settings.SidebarOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToastOnTop))]
    public partial bool IsSettingsOpen { get; set; }
    partial void OnIsSettingsOpenChanged(bool value)
    {
        if (!value) { Options.AI.Token = ""; return; }
        Cover();
        Launch.Reload();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToastOnTop))]
    public partial bool IsHelpOpen { get; set; }
    partial void OnIsHelpOpenChanged(bool value) { if (value) Cover(); }

    /// <summary>Lớp phủ vừa mở: câu báo của trang bên dưới không nổi theo, trừ khi còn nút để bấm.</summary>
    void Cover()
    {
        IsModelMenuOpen = false;
        if (toastPasses) Toast = null;
    }

    [RelayCommand]
    public void ToggleSidebar()
    {
        IsSidebarOpen = !IsSidebarOpen;
        // Ở cửa sổ hẹp thanh bên chỉ mở tạm, không đổi lựa chọn đã lưu.
        if (IsNarrow) return;
        settings.SidebarOpen = IsSidebarOpen;
        Save(storage.Save(settings));
    }

    [RelayCommand]
    public void ToggleSettings()
    {
        IsHelpOpen = false;
        IsSettingsOpen = !IsSettingsOpen;
        if (!IsSettingsOpen) FocusComposer?.Invoke();
    }

    [RelayCommand]
    public void ToggleHelp()
    {
        IsSettingsOpen = false;
        IsHelpOpen = !IsHelpOpen;
        if (!IsHelpOpen) FocusComposer?.Invoke();
    }

    /// <summary>Esc: đóng lớp trên cùng, rồi mới dừng câu trả lời đang thấy. False nếu không có gì để làm.</summary>
    public bool Escape()
    {
        if (IsHelpOpen) IsHelpOpen = false;
        else if (IsSettingsOpen) IsSettingsOpen = false;
        else if (IsModelMenuOpen) IsModelMenuOpen = false;
        else if (IsChat && IsSlashOpen) Current.Draft = "";
        else if (IsNarrow && IsSidebarOpen) IsSidebarOpen = false;
        else if (IsChat && Current.IsBusy) Current.Stop();
        else return false;
        FocusComposer?.Invoke();
        return true;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasToast))]
    public partial string? Toast { get; set; }
    public bool HasToast => Toast is not null;
    /// <summary>Ở Trò chuyện, đáy là ô soạn. Khi có lớp phủ thì mép trên lại là nút Đóng hoặc ô tìm của lớp đó.</summary>
    public bool IsToastOnTop => IsChat && !IsSettingsOpen && !IsHelpOpen && !IsNarrowPaneOpen;
    /// <summary>Nút của thông báo là để lấy lại việc vừa làm, không phải để xem hay mở thêm.</summary>
    public bool CanTakeBack => HasToast && ToastAction is "Hoàn tác" or "Sửa tiếp";

    [ObservableProperty]
    public partial string? ToastAction { get; set; }
    Action? toastRun;
    bool toastPasses;
    internal TimeSpan ToastTime { get; set; } = TimeSpan.FromSeconds(6);

    internal async void ShowToast(string text, string? action = null, Action? run = null)
    {
        int number = HoldToast(text, action, run);
        toastPasses = action is null;
        // Có nút thì để lâu hơn, cho người dùng bàn phím và trình đọc màn hình kịp tới.
        await Task.Delay(action is null ? ToastTime : ToastTime * 2.5);
        if (number == toastNumber) Toast = null;
    }

    /// <summary>Thông báo ở lại cho tới khi có thông báo khác.</summary>
    internal int HoldToast(string text, string? action = null, Action? run = null)
    {
        ToastAction = action;
        toastRun = run;
        toastPasses = false;
        Toast = text;
        return ++toastNumber;
    }

    [RelayCommand]
    public void RunToast()
    {
        Toast = null;
        // Việc vừa chạy có thể hiện thông báo mới kèm nút của nó.
        var run = toastRun;
        toastRun = null;
        run?.Invoke();
    }

    void Save(bool succeeded)
    {
        if (!succeeded) ShowToast("Không ghi được vào " + storage.Folder + ". Kiểm tra dung lượng và quyền ghi.");
    }

    /// <summary>Dừng mọi câu trả lời và ghi phần đã nhận trước khi thoát.</summary>
    public void Shutdown()
    {
        Files.Dispose();
        Studio.Dispose();
        Launch.Records.Leave();
        foreach (var chat in chats.Where(c => c.IsBusy).ToArray())
        {
            chat.Stop();
            if (settings.SaveHistory) storage.Save(chat.Store());
        }
    }
}
