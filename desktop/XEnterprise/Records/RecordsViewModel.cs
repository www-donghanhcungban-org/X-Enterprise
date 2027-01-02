using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XEnterprise.Services;

namespace XEnterprise.Records;

/// <summary>Một dự án có hồ sơ. Giữ nguyên đối tượng khi đọc lại trạng thái, để ô chọn không mất mục đang chọn.</summary>
public sealed partial class RecordProject(string name) : ObservableObject
{
    public string Name { get; } = name;
    /// <summary>Vì sao trợ lý chưa đọc được dự án này, rỗng khi đã sẵn sàng.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady))]
    public partial string Reason { get; set; } = "";
    public bool IsReady => Reason.Length == 0;
    public override string ToString() => Name;
}

/// <summary>Nơi tra: hồ sơ, bộ nhớ, tệp hoặc bản vẽ đang mở.</summary>
/// <param name="Id">Giá trị của --source.</param>
/// <param name="IsOpenApp">Đọc ứng dụng đang mở, không cần quyền đọc hồ sơ dự án.</param>
public sealed record RecordPlace(string Id, string Name, string Hint, bool IsOpenApp = false)
{
    /// <summary>Chỉ hồ sơ và bộ nhớ mới có trích đoạn để chọn và kho chung để tra thêm.</summary>
    public bool HasOptions => Id is "notes" or "memory";
    public override string ToString() => Name;
}

/// <summary>
/// Trang Trợ lý hồ sơ: hỏi từng câu độc lập về một dự án, và duyệt bộ nhớ. Câu hỏi và câu trả lời chỉ ở trong bộ nhớ,
/// không ghi ra đĩa, không vào cài đặt.
/// </summary>
public sealed partial class RecordsViewModel : ObservableObject
{
    const int MostBytes = 600;

    readonly RecordEngine asking, setup;
    readonly Action<string> showFile, copy;
    string folder = "";
    internal bool VaultOnly { get; set; }
    bool shown;

    internal RecordsViewModel(IStudio studio, Action<string> showFile, Action<string> copy, Action<string, string?, Action?> toast)
    {
        asking = new(studio);
        setup = new(studio);
        this.showFile = showFile;
        this.copy = copy;
        Memory = new(studio, toast);
    }

    public MemoryViewModel Memory { get; }

    // ---- Vào và rời trang ----

    /// <param name="root">Thư mục X-Enterprise có launcher và x-workspaces.</param>
    internal void Enter(string root)
    {
        folder = VaultOnly ? Path.Combine(VaultBrowser.Name, "Projects") : Path.Combine(root, "x-workspaces", "projects");
        if (shown) return;
        shown = true;
        if (IsMemory) Memory.Enter();
        // Thư mục dự án có thể vừa được thêm hoặc bỏ. Đã có danh sách thì đọc lại lặng lẽ, để trang không tụt xuống rồi nhảy lên.
        _ = LoadAsync(quiet: Projects.Count > 0);
    }

    /// <summary>Rời trang hoặc đóng ứng dụng: dừng hẳn việc đang chạy, câu trả lời đã có thì giữ.</summary>
    internal void Leave()
    {
        shown = false;
        Stop();
        setup.Stop();
        Loading = null;
        Memory.Leave();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAsk))]
    public partial bool IsMemory { get; private set; }
    public bool IsAsk => !IsMemory;

    [RelayCommand]
    public void ShowAsk()
    {
        IsMemory = false;
        Memory.Leave();
    }

    [RelayCommand]
    public void ShowMemory()
    {
        Stop();
        IsMemory = true;
        Memory.Enter();
    }

    /// <summary>Esc. False khi không có gì để đóng hay dừng.</summary>
    internal bool Escape()
    {
        if (IsMemory) return Memory.Escape();
        if (!IsBusy) return false;
        Stop();
        return true;
    }

    // ---- Dự án ----

    public ObservableCollection<RecordProject> Projects { get; } = [];

    /// <summary>Tên model bộ máy sẽ dùng.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(About))]
    public partial string Model { get; private set; } = "";
    public string About => (Model.Length > 0 ? Model + " chạy trên máy này. " : "") + "Câu hỏi và câu trả lời không được lưu lại.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand), nameof(RegisterCommand))]
    public partial string? Loading { get; private set; }
    public bool IsLoading => Loading is not null;
    bool CanSetUp => !IsLoading;

    /// <summary>Không đọc được danh sách dự án.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string? Problem { get; private set; }
    public bool HasProblem => Problem is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBlocked))]
    [NotifyCanExecuteChangedFor(nameof(AskCommand))]
    public partial RecordProject? Project { get; set; }
    partial void OnProjectChanged(RecordProject? value)
    {
        // Câu trả lời và tệp đang chọn thuộc dự án cũ.
        Stop();
        Answer = null;
        Failure = null;
        Attached = null;
        Memory.Follow(value?.Name);
    }

    /// <summary>Dự án chưa sẵn sàng thì nói lý do. Bản vẽ đang mở vẫn hỏi được.</summary>
    public bool IsBlocked => Project is { IsReady: false };

    [RelayCommand(CanExecute = nameof(CanSetUp))]
    public Task LoadAsync() => LoadAsync(quiet: false);

    async Task LoadAsync(bool quiet)
    {
        if (!quiet) Loading = "Đang đọc danh sách dự án…";
        if (await setup.RunAsync(null, "status") is not { } reply) return;
        Loading = null;
        Problem = reply.Problem;
        if (reply.Problem is not null) return;
        foreach (var line in reply.Lines) Take(line);
        string[] names = [.. reply.Lines.Select(line => RecordEngine.Text(line, "project")).Where(name => name.Length > 0)];
        foreach (var gone in Projects.Where(project => !names.Contains(project.Name)).ToArray()) Projects.Remove(gone);
        if (Projects.Count == 0) Problem = "Chưa có dự án nào trong " + folder + ".";
        if (Project is null || !Projects.Contains(Project)) Project = Projects.FirstOrDefault(project => project.IsReady) ?? Projects.FirstOrDefault();
        Memory.Know(Projects.Select(project => project.Name));
    }

    /// <summary>Đăng ký kho của dự án. Không cấp quyền đọc cho trợ lý, lý do mới sẽ ghi việc còn phải làm.</summary>
    [RelayCommand(CanExecute = nameof(CanSetUp))]
    public async Task RegisterAsync()
    {
        if (Project is not { } project) return;
        Loading = "Đang đăng ký " + project.Name + "…";
        if (await setup.RunAsync(null, "open", project.Name) is not { } reply) return;
        Loading = null;
        if (reply.Problem is not null) project.Reason = reply.Problem;
        foreach (var line in reply.Lines) Take(line);
    }

    void Take(System.Text.Json.JsonElement line)
    {
        if (RecordEngine.Text(line, "model") is { Length: > 0 } model) Model = model;
        if (RecordEngine.Text(line, "project") is not { Length: > 0 } name) return;
        var project = Projects.FirstOrDefault(found => found.Name == name);
        if (project is null) Projects.Add(project = new(name));
        project.Reason = RecordEngine.Flag(line, "ready") ? "" : RecordEngine.Text(line, "reason") is { Length: > 0 } reason ? reason : "Dự án chưa sẵn sàng.";
        if (project != Project) return;
        OnPropertyChanged(nameof(IsBlocked));
        AskCommand.NotifyCanExecuteChanged();
    }

    // ---- Câu hỏi ----

    public IReadOnlyList<RecordPlace> Places { get; } =
    [
        new("notes", "Hồ sơ", "Tra ghi chú và bảng tra của dự án."),
        new("memory", "Bộ nhớ", "Tra những mục đã duyệt trong bộ nhớ."),
        new("files", "Tệp", "Tìm theo tên tệp trong dự án."),
        new("autocad", "AutoCAD đang mở", "Đọc bản vẽ đang mở, có thể khác dự án đang chọn. Không sửa gì.", IsOpenApp: true),
        new("revit", "Revit đang mở", "Đọc mô hình đang mở, có thể khác dự án đang chọn. Không sửa gì.", IsOpenApp: true),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint), nameof(ShowOptions))]
    [NotifyCanExecuteChangedFor(nameof(AskCommand))]
    public partial int PlaceIndex { get; set; }
    RecordPlace Place => Places[Math.Max(0, PlaceIndex)];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint), nameof(IsTooLong))]
    [NotifyCanExecuteChangedFor(nameof(AskCommand))]
    public partial string Question { get; set; } = "";

    [ObservableProperty]
    public partial bool SourcesOnly { get; set; }
    [ObservableProperty]
    public partial bool WithOffice { get; set; }
    public bool ShowOptions => !IsAttached && Place.HasOptions;

    int Bytes => Encoding.UTF8.GetByteCount(Question.Trim());
    public bool IsTooLong => Bytes > MostBytes;
    public string Hint => IsTooLong ? "Câu hỏi dài " + Bytes + " byte, tối đa " + MostBytes + ". Rút gọn rồi gửi."
        : !IsAttached ? Place.Hint
        : RecordAnswer.IsPicture(Attached!) ? "Qwen xem ảnh và mô tả. Đối chiếu lại với bản gốc." : "Để trống câu hỏi để đọc phần đầu tệp.";

    /// <summary>Tệp trong dự án mà câu hỏi nhắm tới. Có tệp thì câu hỏi là lệnh đọc, không tra nơi khác.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAttached), nameof(Hint), nameof(ShowOptions))]
    [NotifyCanExecuteChangedFor(nameof(AskCommand))]
    public partial string? Attached { get; private set; }
    public bool IsAttached => Attached is not null;

    /// <summary>Thư mục để bắt đầu chọn tệp.</summary>
    internal string? ProjectFolder => Project is null ? null :
        VaultOnly ? Path.Combine(VaultBrowser.Name, "Projects", Project.Name) : Path.Combine(folder, Project.Name);

    internal void AttachSelected(XDataRoot.FileRef file)
    {
        if (Project is not { IsReady: true } project || ProjectFolder is not { } home ||
            file.Parent.Parts is not [var area, var name, ..] || !area.Equals("Projects", StringComparison.OrdinalIgnoreCase) || name != project.Name) return;
        AttachPath(Path.Combine(home, Path.Combine(file.Parent.Parts[2..]), file.Name));
    }

    /// <param name="path">Đường dẫn đầy đủ. Chỉ nhận tệp nằm trong dự án đang chọn.</param>
    internal void AttachPath(string path)
    {
        if (ProjectFolder is not { } home) return;
        if (VaultOnly && (!VaultBrowser.IsVirtual(path) || !path.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            Failure = "Chỉ chọn tệp trong dự án hiện tại.";
            return;
        }
        string relative = Path.GetRelativePath(home, path);
        if (Path.IsPathRooted(relative) || relative.Split('\\', '/')[0] == "..") Failure = "Chọn tệp nằm trong thư mục của dự án " + Project!.Name + ".";
        else if (!RecordAnswer.CanRead(relative)) Failure = "Chỉ đọc được ảnh PNG, JPG và tệp PDF, Word, Excel, PowerPoint.";
        else
        {
            Failure = null;
            Attached = relative.Replace('\\', '/');
        }
    }

    [RelayCommand]
    public void Detach() => Attached = null;

    /// <summary>Hỏi tiếp về một tệp vừa tìm thấy. Câu cũ là từ khoá tìm tên tệp nên bỏ đi.</summary>
    [RelayCommand]
    public void Read(RecordFile file)
    {
        if (ProjectFolder is not { } home) return;
        AttachPath(Path.Combine(home, file.Path.Replace('/', Path.DirectorySeparatorChar)));
        if (IsAttached) Question = "";
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyCanExecuteChangedFor(nameof(AskCommand))]
    public partial string? Working { get; private set; }
    public bool IsBusy => Working is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFailure))]
    public partial string? Failure { get; private set; }
    public bool HasFailure => Failure is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnswer))]
    public partial RecordAnswer? Answer { get; private set; }
    public bool HasAnswer => Answer is not null;
    partial void OnAnswerChanged(RecordAnswer? value) => Memory.Offer(Project?.Name, value);

    bool CanAsk => !IsBusy && !IsTooLong && Project is { } project && (IsAttached ? project.IsReady : Bytes > 0 && (project.IsReady || Place.IsOpenApp));

    [RelayCommand(CanExecute = nameof(CanAsk), AllowConcurrentExecutions = true)]
    public async Task AskAsync()
    {
        if (!CanAsk || Project is not { } project) return;
        string question = Question.Trim();
        string[] arguments = Attached is { } file ? ["read", project.Name, "--file=" + file]
            : ["ask", project.Name, "--source", Place.Id, .. ShowOptions && SourcesOnly ? ["--search"] : Array.Empty<string>(), .. ShowOptions && WithOffice ? ["--office"] : Array.Empty<string>()];
        if (Attached is { } picture && RecordAnswer.IsPicture(picture) && question.Length == 0) question = "Trong ảnh có gì?";
        Answer = null;
        Failure = null;
        Working = Attached is null ? "Đang tra " + Place.Name + " · " + project.Name + "…" : "Đang đọc " + Attached + "…";
        // Lượt bị bỏ trả về null, và bên bỏ nó đã dọn trạng thái.
        if (await asking.RunAsync(question, arguments) is not { } reply) return;
        Working = null;
        if (reply.Lines.Count > 0) Answer = RecordAnswer.Parse(question, reply.Lines[^1]);
        else Failure = reply.Problem ?? "Bộ máy không trả lời. Thử lại.";
    }

    [RelayCommand]
    public void Stop()
    {
        asking.Stop();
        Working = null;
    }

    // ---- Câu trả lời ----

    [RelayCommand]
    public void Copy() { if (Answer is { } answer) copy(answer.ToText()); }

    /// <summary>Chỉ đưa tới tệp trong trang Tệp, không tự mở bằng ứng dụng khác.</summary>
    [RelayCommand]
    public void OpenFile(string file)
    {
        if (ProjectFolder is not { } home) return;
        if (VaultOnly)
        {
            var target = Path.Combine(home, file.Replace('/', Path.DirectorySeparatorChar));
            if (VaultBrowser.IsVirtual(target) && target.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                showFile(target);
            else Failure = "Tệp nằm ngoài dự án.";
            return;
        }
        string path = Path.GetFullPath(Path.Combine(home, file));
        if (path.StartsWith(Path.GetFullPath(home) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) showFile(path);
        else Failure = "Tệp này nằm ngoài thư mục của dự án nên không mở.";
    }
}
