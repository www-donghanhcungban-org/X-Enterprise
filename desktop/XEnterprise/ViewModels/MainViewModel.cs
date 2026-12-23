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

public sealed record Starter(string Title, string Hint, string Prompt);

public sealed partial class MainViewModel : ObservableObject
{
    readonly IChatClient client;
    readonly Storage storage;
    readonly Settings settings;
    readonly SlashCommand[] commands;
    readonly List<ChatViewModel> chats = [];
    StoredChat? deleted;
    int toastNumber, refreshing;

    internal MainViewModel(IChatClient client, Storage storage, Settings settings, TypingService typing, IFiles files, IStudio studio, ProjectBook projects, ILauncher launcher)
    {
        this.client = client;
        this.storage = storage;
        this.settings = settings;
        Typing = typing;
        Options = new SettingsViewModel(settings, typing);
        Options.Changed += () =>
        {
            Save(storage.Save(settings));
            OnPropertyChanged(nameof(TextSize));
        };
        Options.ServerChanged += () => _ = RefreshModelsAsync();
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
            new("/taolai", "Tạo lại câu trả lời cuối", "Ctrl+R", () => _ = RegenerateAsync()),
            new("/sua", "Sửa câu hỏi cuối", "↑", EditLast),
            new("/saochep", "Sao chép cả hội thoại", "", CopyChat),
            new("/xoa", "Xoá hội thoại này", "", () => Delete(Current)),
            new("/gotv", "Bật hoặc tắt gõ tiếng Việt", "Ctrl+Space", ToggleTyping),
            new("/caidat", "Cài đặt", "Ctrl+,", () => IsSettingsOpen = true),
            new("/phimtat", "Xem phím tắt", "F1", () => IsHelpOpen = true),
        ];
        IsSidebarOpen = settings.SidebarOpen;
        Page = settings.Page;
        Files = new FilesViewModel(files, settings, () => Save(storage.Save(settings)), ShowToast);
        Studio = new StudioViewModel(studio, files, storage, settings, () => Save(storage.Save(settings)), ShowToast);
        Studio.CopyRequested += text => CopyRequested?.Invoke(text);
        Studio.ShowInFiles += ShowInFiles;
        Launch = new LaunchViewModel(projects, launcher, ShowInFiles, ShowToast);
        Launch.CopyRequested += text => CopyRequested?.Invoke(text);
        foreach (var saved in storage.LoadChats()) Track(new ChatViewModel(client, saved));
        Current = Fresh();
        Rebuild();
    }

    void ShowInFiles(string path)
    {
        // Mở ở tab riêng để không mất thư mục đang xem.
        Files.NewTab();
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
    [NotifyPropertyChangedFor(nameof(IsFiles), nameof(IsChat), nameof(IsStudio), nameof(IsLaunch))]
    public partial AppPage Page { get; private set; }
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
        IsSettingsOpen = IsHelpOpen = false;
        if (page == Page) return;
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

    ChatViewModel Fresh()
    {
        var chat = new ChatViewModel(client);
        chat.Changed += OnChatChanged;
        return chat;
    }

    void Track(ChatViewModel chat)
    {
        chat.Changed -= OnChatChanged;
        chat.Changed += OnChatChanged;
        chats.Add(chat);
    }

    void OnChatChanged(ChatViewModel chat)
    {
        if (!chats.Contains(chat))
        {
            // Đã xoá trong lúc model còn trả lời: không ghi lại.
            if (chat.IsEmpty || chat.Id == deleted?.Id) return;
            chats.Add(chat);
        }
        if (settings.SaveHistory && !chat.IsEmpty) Save(storage.Save(chat.Store()));
        Rebuild();
    }

    void Rebuild()
    {
        string wanted = Vietnamese.Fold(Search.Trim());
        var now = DateTimeOffset.Now;
        var rows = new List<object>();
        string? group = null;
        foreach (var chat in chats.OrderByDescending(c => c.Updated))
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
        if (!Current.IsEmpty) Current = Fresh();
        FocusComposer?.Invoke();
    }

    [RelayCommand]
    public void Open(ChatViewModel chat)
    {
        Current = chat;
        IsSettingsOpen = false;
        if (IsNarrow) IsSidebarOpen = false;
        FocusComposer?.Invoke();
    }

    [RelayCommand]
    public void Rename(ChatViewModel chat) => chat.IsRenaming = true;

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
        if (chat.IsEmpty) return;
        deleted = chat.Store();
        chat.Stop();
        chats.Remove(chat);
        Save(storage.Delete(chat.Id));
        if (chat == Current) Current = Fresh();
        Rebuild();
        ShowToast("Đã xoá “" + chat.DisplayTitle + "”.", "Hoàn tác", () =>
        {
            if (deleted is not { Messages.Count: > 0 } saved) return;
            deleted = null;
            var restored = new ChatViewModel(client, saved);
            Track(restored);
            if (settings.SaveHistory) Save(storage.Save(saved));
            Current = restored;
            Rebuild();
        });
    }

    // ---- Model và kết nối ----

    public ObservableCollection<ModelInfo> Models { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModelLabel), nameof(HasModel))]
    public partial ModelInfo? Model { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinkLabel), nameof(ModelLabel), nameof(IsOnline), nameof(IsOffline),
        nameof(HasNoModel))]
    public partial Link Link { get; set; } = Link.Connecting;

    [ObservableProperty]
    public partial string LinkProblem { get; set; } = "";

    [ObservableProperty]
    public partial bool IsModelMenuOpen { get; set; }

    public bool HasModel => Model is not null;
    public bool IsOnline => Link == Link.Online;
    public bool IsOffline => Link == Link.Offline;
    public bool HasNoModel => Link == Link.NoModel;
    public string ModelLabel => Model?.Name ?? (Link == Link.Connecting ? "Đang tìm model…" : "Chưa có model");
    public string LinkLabel => Link switch
    {
        Link.Connecting => "Đang kết nối LM Studio",
        Link.Online => "LM Studio · " + Models.Count + " model",
        Link.NoModel => "LM Studio chưa có model",
        _ => "LM Studio chưa chạy",
    };

    [RelayCommand]
    public async Task RefreshModelsAsync()
    {
        // Yêu cầu mới nhất thắng khi đổi địa chỉ giữa lúc đang hỏi địa chỉ cũ.
        int number = ++refreshing;
        try
        {
            var found = await client.ListModelsAsync(settings.Server, CancellationToken.None);
            if (number != refreshing) return;
            var chosen = found.FirstOrDefault(m => m.Name == (Model?.Name ?? settings.Model))
                ?? found.FirstOrDefault(m => m.Loaded) ?? found.FirstOrDefault();
            if (!found.SequenceEqual(Models))
            {
                Models.Clear();
                foreach (var model in found) Models.Add(model);
            }
            Model = chosen;
            LinkProblem = "";
            Link = found.Count > 0 ? Link.Online : Link.NoModel;
        }
        catch (ChatException ex)
        {
            if (number != refreshing) return;
            Models.Clear();
            Model = null;
            LinkProblem = ex.Message;
            Link = Link.Offline;
        }
        OnPropertyChanged(nameof(LinkLabel));
        NotifySend();
    }

    [RelayCommand]
    public void PickModel(ModelInfo model)
    {
        Model = model;
        settings.Model = model.Name;
        Save(storage.Save(settings));
        IsModelMenuOpen = false;
        NotifySend();
        FocusComposer?.Invoke();
    }

    // ---- Ô soạn ----

    public event Action? FocusComposer;
    public event Action<string>? CopyRequested;

    public bool CanSend => !Current.IsBusy && HasModel && Current.Draft.Trim().Length > 0;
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
        await chat.SendAsync(text, settings.Server, model, settings.Instructions);
        AfterAnswer(chat);
    }

    [RelayCommand]
    public async Task RegenerateAsync()
    {
        if (Current.IsBusy || Model is not { } model) return;
        var chat = Current;
        await chat.RegenerateAsync(settings.Server, model, settings.Instructions);
        AfterAnswer(chat);
    }

    void AfterAnswer(ChatViewModel chat)
    {
        // Lỗi kết nối giữa chừng: cập nhật ngay chấm trạng thái và hướng dẫn.
        if (chat.Messages.LastOrDefault() is { HasNotice: true }) _ = RefreshModelsAsync();
    }

    [RelayCommand]
    public void Stop() => Current.Stop();

    [RelayCommand]
    public void EditLast() => TryEditLast();

    public bool TryEditLast()
    {
        if (!Current.EditLast()) return false;
        FocusComposer?.Invoke();
        return true;
    }

    [RelayCommand]
    public void UseStarter(Starter starter)
    {
        Current.Draft = starter.Prompt;
        FocusComposer?.Invoke();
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
            "So hai bảng sau và liệt kê những dòng lệch nhau, kèm mức chênh:\n\nBảng 1:\n\n\nBảng 2:\n"),
        new("Giải thích đoạn mã", "Nó làm gì, có lỗi nào",
            "Giải thích đoạn mã sau làm gì và chỉ ra lỗi nếu có:\n\n```\n\n```"),
    ];

    // ---- Lệnh gạch chéo ----

    public ObservableCollection<SlashCommand> Slash { get; } = [];
    public bool IsSlashOpen => Slash.Count > 0;

    [ObservableProperty]
    public partial int SlashIndex { get; set; }

    void UpdateSlash()
    {
        string draft = Current.Draft;
        var matches = draft.StartsWith('/') && !draft.Contains(' ') && !draft.Contains('\n')
            ? commands.Where(c => c.Name.StartsWith(Vietnamese.Fold(draft), StringComparison.Ordinal) ||
                (draft.Length > 1 && Vietnamese.Fold(c.Title).Contains(Vietnamese.Fold(draft[1..]), StringComparison.Ordinal)))
            : [];
        Slash.Clear();
        foreach (var command in matches) Slash.Add(command);
        SlashIndex = 0;
        OnPropertyChanged(nameof(IsSlashOpen));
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
    public partial bool IsSidebarOpen { get; set; }

    [ObservableProperty]
    public partial bool IsNarrow { get; set; }
    public bool IsNarrowPaneOpen => IsNarrow && IsSidebarOpen;
    partial void OnIsNarrowChanged(bool value) => IsSidebarOpen = !value && settings.SidebarOpen;

    [ObservableProperty]
    public partial bool IsSettingsOpen { get; set; }
    partial void OnIsSettingsOpenChanged(bool value) { if (value) Launch.Reload(); }

    [ObservableProperty]
    public partial bool IsHelpOpen { get; set; }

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
    public void ToggleSettings() { IsHelpOpen = false; IsSettingsOpen = !IsSettingsOpen; }

    [RelayCommand]
    public void ToggleHelp() { IsSettingsOpen = false; IsHelpOpen = !IsHelpOpen; }

    /// <summary>Esc: đóng lớp trên cùng, rồi mới dừng câu trả lời. False nếu không có gì để làm.</summary>
    public bool Escape()
    {
        if (IsHelpOpen) IsHelpOpen = false;
        else if (IsSettingsOpen) IsSettingsOpen = false;
        else if (IsModelMenuOpen) IsModelMenuOpen = false;
        else if (IsSlashOpen) Current.Draft = "";
        else if (IsNarrow && IsSidebarOpen) IsSidebarOpen = false;
        else if (Current.IsBusy) Current.Stop();
        else return false;
        FocusComposer?.Invoke();
        return true;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasToast))]
    public partial string? Toast { get; set; }
    public bool HasToast => Toast is not null;

    [ObservableProperty]
    public partial string? ToastAction { get; set; }
    Action? toastRun;
    internal TimeSpan ToastTime { get; init; } = TimeSpan.FromSeconds(6);

    async void ShowToast(string text, string? action = null, Action? run = null)
    {
        int number = ++toastNumber;
        Toast = text;
        ToastAction = action;
        toastRun = run;
        await Task.Delay(ToastTime);
        if (number == toastNumber) Toast = null;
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
        foreach (var chat in chats.Where(c => c.IsBusy).ToArray())
        {
            chat.Stop();
            var saved = chat.Store();
            if (chat.Messages[^1] is { IsStreaming: true, HasText: true } partial)
            {
                var kept = partial.Store();
                kept.Notice = "Ứng dụng đóng khi đang trả lời.";
                saved.Messages.Add(kept);
            }
            if (settings.SaveHistory) storage.Save(saved);
        }
    }
}
