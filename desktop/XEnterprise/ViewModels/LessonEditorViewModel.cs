using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XEnterprise.Services;

namespace XEnterprise.ViewModels;

/// <summary>Chỗ còn phải điền trước khi lưu được.</summary>
public enum LessonField { Name, Pictures, Title, Tip, Say, Points }

/// <summary>Một cảnh đang soạn.</summary>
public sealed partial class SceneDraft : ObservableObject
{
    // Đo trên bài mẫu: 3,5 từ mỗi giây. Dài hơn 18,5 giây thì máy dựng từ chối.
    const double WordsPerSecond = 3.5, MostSeconds = 18.5;

    [ObservableProperty] public partial int Number { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Name), nameof(IsIncomplete))] public partial string Title { get; set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsIncomplete))] public partial string Tip { get; set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Length), nameof(IsLong), nameof(IsIncomplete))] public partial string Say { get; set; } = "";
    /// <summary>Mỗi dòng một ý.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsIncomplete))] public partial string Points { get; set; } = "";
    partial void OnPointsChanged(string value) => HadPoints |= value.Length > 0;
    /// <summary>Đã từng có ý. Xoá trống thì ô vẫn ở lại, để trang không nhảy dưới con trỏ chuột.</summary>
    [ObservableProperty] public partial bool HadPoints { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasImage))] public partial string? Image { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(AfterName))] public partial string? After { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasFocus))] public partial Rect? Focus { get; set; }
    [ObservableProperty] public partial Bitmap? Picture { get; private set; }
    internal JsonObject? Source { get; init; }

    public string Name => Title.Trim().Length > 0 ? Title.Trim() : "Chưa có tiêu đề";
    public bool HasImage => Image is not null;
    public bool HasFocus => Focus is not null;
    public string AfterName => After is null ? "Chưa chọn" : Path.GetFileName(After);

    double Seconds => Say.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length / WordsPerSecond;
    public bool IsLong => Seconds > MostSeconds;
    public string Length => Say.Trim().Length == 0 ? "Mỗi cảnh dài tối đa khoảng 18 giây."
        : IsLong ? "Khoảng " + Math.Ceiling(Seconds) + " giây, quá dài. Tách thành hai cảnh." : "Khoảng " + Math.Ceiling(Seconds) + " giây.";

    string[] Lines => [.. Points.Split('\n').Select(point => point.Trim()).Where(point => point.Length > 0)];

    /// <summary>Điều còn thiếu, viết cho người soạn, hoặc null.</summary>
    internal (LessonField Field, string Text)? Problem =>
        Title.Trim().Length == 0 ? (LessonField.Title, "chưa có tiêu đề") : Tip.Trim().Length == 0 ? (LessonField.Tip, "chưa có dòng gợi ý")
        : !Say.Any(char.IsLetterOrDigit) ? (LessonField.Say, "chưa có lời đọc") : IsLong ? (LessonField.Say, "lời đọc quá dài, hãy tách thành hai cảnh")
        : Lines.Length > LessonFile.MostPoints ? (LessonField.Points, "có quá " + LessonFile.MostPoints + " ý")
        : Lines.Any(line => line.Length > LessonFile.MostPoint) ? (LessonField.Points, "có ý dài quá " + LessonFile.MostPoint + " ký tự") : null;
    public bool IsIncomplete => Problem is not null;

    internal LessonScene Finish() => new(Title, Tip, Say, Image, After, Focus) { Points = Lines, Source = Source };

    /// <summary>Nạp ảnh để hiện. Giải mã vừa đủ cho khung soạn, nên ba mươi ảnh chụp 4K không chiếm hàng GB.</summary>
    internal async Task ShowAsync()
    {
        if (Image is not { } image) { Picture = null; return; }
        var made = await Task.Run(() =>
        {
            try
            {
                using var stream = new FileStream(image, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return Bitmap.DecodeToWidth(stream, 1000);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return null; }
        });
        if (Image == image) Picture = made;
    }
}

/// <summary>Soạn một bài hướng dẫn: ảnh, vùng nhấn, tiêu đề và lời đọc của từng cảnh.</summary>
public sealed partial class LessonEditorViewModel : ObservableObject
{
    readonly string folder, pasteFolder;
    readonly PixelSize? size;
    bool loading = true;
    string? revision;

    /// <param name="folder">Thư mục chứa các bài của người dùng.</param>
    /// <param name="path">Bài của người dùng đang sửa. Null thì lưu thành bài mới.</param>
    /// <param name="pasteFolder">Nơi giữ ảnh dán tới khi bài được lưu.</param>
    internal LessonEditorViewModel(string folder, string pasteFolder, IReadOnlyList<VideoKind> kinds, VideoKind? kind, LessonContent? lesson = null, string? path = null)
    {
        (this.folder, this.pasteFolder, Path, Kinds, size) = (folder, pasteFolder, path, kinds, lesson?.Size);
        revision = path is null ? null : lesson?.Revision;
        Title = lesson?.Title ?? "";
        IsEnglish = lesson?.Lang == "en";
        Kind = kinds.FirstOrDefault(k => k.Id == lesson?.Kind) ?? kind ?? kinds.FirstOrDefault();
        foreach (var scene in lesson?.Scenes ?? [])
            Add(new SceneDraft
            {
                Title = scene.Title, Tip = scene.Tip, Say = scene.Say, Points = string.Join('\n', scene.Points),
                Image = scene.Image, After = scene.After, Focus = scene.Focus, Source = scene.Source,
            });
        Scene = Scenes.FirstOrDefault();
        loading = false;
        SaveCommand.PropertyChanged += (_, _) => CloseCommand.NotifyCanExecuteChanged();
        Check();
    }

    /// <summary>Mở lại bản nháp. Nó vẫn là bài chưa lưu.</summary>
    internal static LessonEditorViewModel Restore(StoredDraft draft, string folder, string pasteFolder, IReadOnlyList<VideoKind> kinds)
    {
        var scenes = draft.Scenes.Select(scene => new LessonScene(scene.Title, scene.Tip, scene.Say, scene.Image, scene.After,
            scene.Focus is [var x, var y, var width, var height] ? new Rect(x, y, width, height) : null)
        { Points = scene.Points.Split('\n'), Source = scene.Source });
        var editor = new LessonEditorViewModel(folder, pasteFolder, kinds, null, new LessonContent(draft.Title, draft.Lang, draft.Kind, [.. scenes])
        { Size = draft.Size is [var wide, var high] ? new PixelSize(wide, high) : null, Revision = draft.Revision }, draft.Path) { edits = 1 };
        editor.pasted.AddRange(draft.Scenes.SelectMany(scene => new[] { scene.Image, scene.After }).OfType<string>()
            .Where(path => string.Equals(System.IO.Path.GetDirectoryName(path), pasteFolder, StringComparison.OrdinalIgnoreCase)));
        return editor;
    }

    internal StoredDraft Draft() => new()
    {
        Revision = revision,
        Path = Path, Title = Title, Lang = IsEnglish ? "en" : "vi", Kind = Kind?.Id ?? "", Size = size is { } known ? [known.Width, known.Height] : null,
        Scenes = [.. Scenes.Select(scene => new StoredScene
        {
            Title = scene.Title, Tip = scene.Tip, Say = scene.Say, Points = scene.Points, Image = scene.Image, After = scene.After,
            Focus = scene.Focus is { } focus ? [focus.X, focus.Y, focus.Width, focus.Height] : null, Source = scene.Source,
        })],
    };

    public string? Path { get; private set; }
    public IReadOnlyList<VideoKind> Kinds { get; }
    public ObservableCollection<SceneDraft> Scenes { get; } = [];
    // Số lần đã sửa, và số lần đã sửa của bản vừa lưu.
    int edits, saved;
    /// <summary>Có thay đổi chưa lưu, kể cả thay đổi trong lúc đang ghi.</summary>
    public bool IsChanged => edits != saved;

    [ObservableProperty] public partial string Title { get; set; }
    [ObservableProperty] public partial bool IsEnglish { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(NeedsAfter), nameof(NeedsPoints))] public partial VideoKind? Kind { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasScene))] [NotifyCanExecuteChangedFor(nameof(EarlierCommand), nameof(LaterCommand))]
    public partial SceneDraft? Scene { get; set; }
    public bool HasScene => Scene is not null;
    public bool NeedsAfter => Kind?.Id == "so-sanh";
    public bool NeedsPoints => Kind?.Id == "co-gi-moi";

    /// <summary>Việc còn thiếu trước khi lưu được, hoặc null.</summary>
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SaveCommand))] public partial string? Problem { get; private set; }
    LessonField? missing;

    internal event Action? Changed;
    public event Action<string>? Saved;
    public event Action? Closed;
    public event Action<string>? Failed;
    /// <summary>Đã bỏ một thứ, kèm cách lấy lại.</summary>
    internal event Action<string, Action>? Removed;
    public void Say(string message) => Failed?.Invoke(message);

    partial void OnTitleChanged(string value) => Touch();
    partial void OnIsEnglishChanged(bool value) => Touch();
    partial void OnKindChanged(VideoKind? value) => Touch();

    void Touch()
    {
        if (loading) return;
        edits++;
        Check();
        Changed?.Invoke();
    }

    void Check()
    {
        int others = Scenes.Count(scene => scene.IsIncomplete) - 1;
        (missing, Problem) = Title.Trim().Length == 0 ? (LessonField.Name, "Đặt tên cho bài.")
            : Title.Trim().Length > 140 ? (LessonField.Name, "Tên bài dài tối đa 140 ký tự.")
            : Scenes.Count < LessonFile.FewestScenes ? (LessonField.Pictures, "Cần ít nhất ba cảnh, hiện có " + Scenes.Count + ".")
            : Scenes.FirstOrDefault(scene => scene.IsIncomplete) is { Problem: { } fault } bad
                ? (fault.Field, "Cảnh " + bad.Number + " " + fault.Text + (others > 0 ? ", còn " + others + " cảnh khác chưa xong." : "."))
            : ((LessonField?)null, (string?)null);
    }

    /// <summary>Tới chỗ câu báo đang nói: chọn đúng cảnh, trả về ô cần điền.</summary>
    public LessonField? GoToProblem()
    {
        if (missing is not (null or LessonField.Name or LessonField.Pictures)) Scene = Scenes.First(scene => scene.IsIncomplete);
        return missing;
    }

    // ---- Cảnh ----

    void Add(SceneDraft scene, int? at = null)
    {
        scene.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SceneDraft.Image)) _ = scene.ShowAsync();
            if (e.PropertyName is not (nameof(SceneDraft.Number) or nameof(SceneDraft.Picture) or nameof(SceneDraft.HadPoints))) Touch();
        };
        Scenes.Insert(at ?? Scenes.Count, scene);
        Renumber();
        _ = scene.ShowAsync();
    }

    void Renumber()
    {
        for (int i = 0; i < Scenes.Count; i++) Scenes[i].Number = i + 1;
        EarlierCommand.NotifyCanExecuteChanged();
        LaterCommand.NotifyCanExecuteChanged();
    }

    bool IsFull()
    {
        if (Scenes.Count < LessonFile.MostScenes) return false;
        Failed?.Invoke("Mỗi bài có tối đa " + LessonFile.MostScenes + " cảnh.");
        return true;
    }

    /// <summary>Mỗi ảnh thành một cảnh, đặt ngay sau cảnh đang chọn.</summary>
    public void AddPictures(IEnumerable<string> paths)
    {
        foreach (string path in paths)
        {
            if (IsFull()) return;
            if (!Opens(path)) continue;
            var scene = new SceneDraft { Image = path };
            Add(scene, Scene is null ? null : Scenes.IndexOf(Scene) + 1);
            Scene = scene;
            Touch();
        }
    }

    readonly List<string> pasted = [];

    /// <summary>Thêm cảnh từ ảnh dán. Ảnh chỉ có trong clipboard nên phải ghi ra tệp trước.</summary>
    public void Paste(Action<string> write)
    {
        string path = System.IO.Path.Combine(pasteFolder, Guid.NewGuid().ToString("N") + ".png");
        try
        {
            Directory.CreateDirectory(pasteFolder);
            write(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Failed?.Invoke("Chưa dán được ảnh: " + ex.Message); return; }
        pasted.Add(path);
        AddPictures([path]);
    }

    /// <summary>Xoá ảnh dán của bài này, khi bài đã lưu hoặc đã bỏ.</summary>
    internal void DropPasted()
    {
        foreach (string path in pasted)
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    bool Opens(string path)
    {
        try { _ = LessonFile.SizeOf(path); return true; }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { Failed?.Invoke("Không mở được ảnh " + System.IO.Path.GetFileName(path) + "."); return false; }
    }

    /// <summary>Cảnh chỉ có chữ lớn, dùng để mở đầu hoặc kết thúc.</summary>
    [RelayCommand]
    public void AddText()
    {
        if (IsFull()) return;
        var scene = new SceneDraft();
        Add(scene, Scene is null ? null : Scenes.IndexOf(Scene) + 1);
        Scene = scene;
        Touch();
    }

    public void ChangePicture(string path)
    {
        if (Scene is not { } scene || !Opens(path)) return;
        (scene.Focus, scene.Image) = (null, path);
    }

    public void ChangeAfter(string path) { if (Scene is { } scene && Opens(path)) scene.After = path; }

    [RelayCommand] public void ClearFocus() { if (Scene is { } scene) scene.Focus = null; }

    [RelayCommand]
    public void Remove()
    {
        if (Scene is not { } scene) return;
        int at = Scenes.IndexOf(scene);
        Scenes.RemoveAt(at);
        Renumber();
        Scene = Scenes.Count == 0 ? null : Scenes[Math.Min(at, Scenes.Count - 1)];
        Touch();
        removed = ("Đã bỏ cảnh " + (at + 1) + ".", () =>
        {
            if (IsFull()) return;
            removed = null;
            // Không qua Add: cảnh này đã được theo dõi từ lần thêm đầu.
            Scenes.Insert(Math.Min(at, Scenes.Count), scene);
            Renumber();
            Scene = scene;
            Touch();
        });
        Removed?.Invoke(removed.Value.Text, removed.Value.Undo);
    }

    /// <summary>Cảnh vừa bỏ, kể từ lần bấm Lưu bài gần nhất.</summary>
    (string Text, Action Undo)? removed;

    bool CanMoveEarlier => Scene is { } scene && Scenes.IndexOf(scene) > 0;
    bool CanMoveLater => Scene is { } scene && Scenes.IndexOf(scene) < Scenes.Count - 1;
    [RelayCommand(CanExecute = nameof(CanMoveEarlier))] public void Earlier() => Move(-1);
    [RelayCommand(CanExecute = nameof(CanMoveLater))] public void Later() => Move(1);

    void Move(int by)
    {
        var scene = Scene!;
        int at = Scenes.IndexOf(scene);
        Scenes.Move(at, at + by);
        Renumber();
        // Danh sách bỏ chọn mục vừa dời; giữ nó để bấm tiếp được.
        Scene = scene;
        Touch();
    }

    // ---- Lưu ----

    bool CanSave => Problem is null;
    readonly LessonFile.Copies copies = [];

    /// <summary>Đang ghi thì bấm nữa không ghi chồng. Nút không bị khoá, nếu không nó mất tiêu điểm bàn phím.</summary>
    [RelayCommand(CanExecute = nameof(CanSave), AllowConcurrentExecutions = true)]
    public Task SaveAsync() => SaveCommand is { IsRunning: true, ExecutionTask: { } running } ? running : WriteAsync();

    async Task WriteAsync()
    {
        removed = null;
        var lesson = new LessonContent(Title, IsEnglish ? "en" : "vi", Kind?.Id ?? "huong-dan", [.. Scenes.Select(scene => scene.Finish())]) { Size = size };
        int written = edits;
        try
        {
            // Hai cửa sổ dùng chung thư mục bài. Giữ chỗ cả khi chọn tên cho bài mới.
            using var slot = new Mutex(false, "XEnterprise.Studio.LessonSave", out bool available);
            if (!available)
            {
                Report("Studio đang lưu một bài khác. Hãy thử lưu lại sau.");
                return;
            }
            string path = Path ??= System.IO.Path.Combine(NewFolder(), "bai.json");
            string? updated = await Task.Run(() =>
            {
                string? current = File.Exists(path) ? LessonFile.RevisionOf(File.ReadAllText(path)) : null;
                return current == revision ? LessonFile.SaveRevision(lesson, path, copies) : null;
            });
            if (updated is null)
            {
                Path = revision = null;
                copies.Clear();
                Report("Bài gốc đã thay đổi. Bản nháp vẫn còn. Bấm Lưu bài lần nữa để tạo bản sao.");
                return;
            }
            revision = updated;
            saved = written;
            if (IsChanged) Report("Đã lưu bài, trừ phần vừa sửa trong lúc ghi. Bấm Lưu bài lần nữa.");
            Saved?.Invoke(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { Report("Chưa lưu được bài: " + ex.Message); }
    }

    /// <summary>Báo việc ghi mà không lấy mất nút Hoàn tác của cảnh vừa bỏ trong lúc ghi.</summary>
    void Report(string text)
    {
        if (removed is var (first, undo)) Removed?.Invoke(first + " " + text, undo);
        else Failed?.Invoke(text);
    }

    string NewFolder()
    {
        string name = System.IO.Path.Combine(folder, StudioViewModel.Slug(Title)), path = name;
        for (int number = 2; Directory.Exists(path) || File.Exists(path); number++) path = name + " (" + number + ")";
        return Directory.CreateDirectory(path).FullName;
    }

    // Đang ghi thì chưa đóng: ghi hỏng thì bài còn đó, và không ai mở bài này lần thứ hai giữa chừng.
    bool CanClose => !SaveCommand.IsRunning;
    [RelayCommand(CanExecute = nameof(CanClose))] public void Close() => Closed?.Invoke();
}
