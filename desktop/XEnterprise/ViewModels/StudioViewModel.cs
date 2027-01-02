using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XEnterprise.Services;

namespace XEnterprise.ViewModels;

public enum StudioSection { Read, Video, Voices, Words }

/// <summary>Thể loại video: tên ngắn để chọn, một câu nói rõ nó trông thế nào.</summary>
public sealed partial class VideoKind(string id, string about) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = about.Split(": ")[0];
    public string About { get; } = about.Contains(": ") ? char.ToUpper(about.Split(": ", 2)[1][0]) + about.Split(": ", 2)[1][1..] : "";
    [ObservableProperty] public partial bool IsPicked { get; set; }
}

/// <summary>Một tệp âm thanh hoặc video đã tạo.</summary>
public sealed record StudioOutput(string Path, DateTime Made)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public bool IsVideo => Path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
    public FileKind Kind => IsVideo ? FileKind.Media : FileKind.Other;
    /// <summary>Tiếng phát ngay trong ứng dụng, video thì mở chương trình khác.</summary>
    public string OpenLabel => IsVideo ? "Mở" : "Nghe";
}

public sealed partial class StudioViewModel : ObservableObject, IDisposable
{
    static readonly string[] Endings = [".mp4", ".mp3", ".wav", ".m4a"];
    // Đo trên bài mẫu: 3,5 từ mỗi giây.
    const double WordsPerSecond = 3.5;

    readonly IStudio studio;
    readonly IFiles files;
    readonly Storage storage;
    readonly Settings settings;
    readonly Action save;
    readonly Action<string, string?, Action?> toast;
    CancellationTokenSource? job, preview;
    string folder = "";
    bool loaded, toldDraft;

    internal StudioViewModel(IStudio studio, IFiles files, Storage storage, Settings settings, Action save, Action<string, string?, Action?> toast)
    {
        this.studio = studio;
        this.files = files;
        this.storage = storage;
        this.settings = settings;
        this.save = save;
        this.toast = toast;
        ending.Tick += (_, _) => { if (!studio.IsPlaying) StopSound(); };
    }

    /// <summary>Mở một đường dẫn ở trang Tệp.</summary>
    public event Action<string>? ShowInFiles;
    public event Action<string>? CopyRequested;
    public nint Owner { get; set; }

    // ---- Mục ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRead), nameof(IsVideo), nameof(IsVoices), nameof(IsWords), nameof(ShowBuild), nameof(ShowLesson), nameof(ShowEditor), nameof(ShowVoices), nameof(ShowWords), nameof(HasFooter))]
    public partial StudioSection Section { get; set; }
    public bool IsRead => Section == StudioSection.Read;
    public bool IsVideo => Section == StudioSection.Video;
    public bool IsVoices => Section == StudioSection.Voices;
    public bool IsWords => Section == StudioSection.Words;
    public bool ShowBuild => ShowLesson && !IsBusy;
    // Máy chưa sẵn sàng thì không bày biểu mẫu chưa dùng được. Ô soạn ở Đọc vẫn hiện, để chữ đã gõ không biến mất.
    public bool ShowLesson => IsVideo && IsReady && Editor is null;
    public bool ShowEditor => IsVideo && IsReady && Editor is not null;
    public bool ShowVoices => IsVoices && IsReady;
    public bool ShowWords => IsWords && IsReady;
    /// <summary>Chân trang chỉ kẻ vạch khi có gì để hiện.</summary>
    public bool HasFooter => ShowBuild || ShowEditor || IsBusy || HasFailure || HasResult || IsPlaying || IsSaving;

    [RelayCommand]
    public void Show(StudioSection section)
    {
        Section = section;
        if (IsWords && IsReady) _ = ReadWordsAsync();
        if (!IsVideo) return;
        if (Picture is null) _ = PreviewAsync();
        if (IsReady) _ = RefreshAsync(lessons: true);
    }

    /// <summary>Đọc lại danh sách bài hoặc giọng. Bài người dùng vừa thêm hiện ra mà không cần mở lại ứng dụng.</summary>
    async Task RefreshAsync(bool lessons)
    {
        try
        {
            if (lessons)
            {
                var found = (await AllAsync("tutorial", ["list"])).Select(ToLesson).ToArray();
                if (found.SequenceEqual(Lessons)) return;
                var (before, picked) = (Lesson, Kind);
                Fill(Lessons, found);
                Lesson = Lessons.FirstOrDefault(l => l.Path == before?.Path) ?? Lessons.FirstOrDefault();
                // Chọn lại bài thì thể loại về mặc định của bài; giữ thể loại người dùng đã tự đổi.
                if (picked is not null && picked.Id != before?.Kind && Lesson?.Path == before?.Path) PickKind(picked);
            }
            else
            {
                var found = ToVoices(await AllAsync("voice", ["voices"]));
                if (found.SequenceEqual(Voices)) return;
                SetVoices(found, Voice?.Id);
            }
        }
        // Danh sách cũ vẫn dùng được.
        catch (StudioProblem) { }
    }

    const string ClonedPrefix = "Nhân bản · ";

    /// <summary>Giọng nhân bản đứng trước.</summary>
    static VoiceInfo[] ToVoices(IEnumerable<JsonElement> lines) => Named(lines.Select(line =>
    {
        string id = Text(line, "id"), about = Text(line, "about");
        return !line.GetProperty("cloned").GetBoolean() ? new VoiceInfo(id, id, about, false)
            : ClonedVoice(id, about.StartsWith(ClonedPrefix, StringComparison.Ordinal) ? about[ClonedPrefix.Length..] : "");
    }).OrderByDescending(voice => voice.Cloned));

    static VoiceInfo ClonedVoice(string id, string owner) => new(id, owner.Trim() is { Length: > 0 } given ? given : id, "Nhân bản", true);

    /// <summary>Giọng nhân bản trùng tên thì kèm mã. Không đánh số theo thứ tự: thứ tự đổi khi mở lại ứng dụng, và người dùng dựa vào tên để xoá hẳn một giọng.</summary>
    static VoiceInfo[] Named(IEnumerable<VoiceInfo> voices)
    {
        VoiceInfo[] all = [.. voices];
        return [.. all.Select(voice => voice with
        {
            Name = voice.Cloned && all.Count(other => string.Equals(other.Owner, voice.Owner, StringComparison.InvariantCultureIgnoreCase)) > 1 ? voice.Owner + " (" + voice.Id + ")" : voice.Owner,
        })];
    }

    void SetVoices(VoiceInfo[] voices, string? picked)
    {
        Fill(Voices, voices);
        Voice = Voices.FirstOrDefault(voice => voice.Id == picked) ?? Voices.FirstOrDefault(voice => !voice.Cloned);
    }

    static Lesson ToLesson(JsonElement line) => new(Text(line, "path"), Text(line, "title"), Text(line, "lang"), Text(line, "kind"));

    // ---- Trạng thái máy ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady), nameof(HasProblem), nameof(CanWork), nameof(ShowBuild), nameof(ShowLesson), nameof(ShowEditor), nameof(ShowVoices), nameof(ShowWords), nameof(HasFooter))]
    [NotifyCanExecuteChangedFor(nameof(ReadCommand), nameof(BuildCommand), nameof(EnrollCommand), nameof(TryVoiceCommand), nameof(TeachCommand), nameof(HearCommand))]
    public partial string? Problem { get; private set; } = Checking;
    const string Checking = "Đang kiểm tra giọng đọc…";
    public bool HasProblem => Problem is not null;
    public bool IsReady => Problem is null;
    [ObservableProperty] public partial bool NeedsSetup { get; private set; }
    [ObservableProperty] public partial string Device { get; private set; } = "";
    public string SetupCommand { get; } = SetupLine(LocalStudio.Root);
    /// <summary>Kèm thư mục, để dán vào PowerShell đang ở đâu cũng chạy. Nháy đơn thì PowerShell không dịch ký tự nào trong đường dẫn.</summary>
    internal static string SetupLine(string? root) => (root is null ? "" : "cd '" + root.Replace("'", "''") + "'; ") + @"python launcher\setup_voice.py";

    public ObservableCollection<VoiceInfo> Voices { get; } = [];
    public ObservableCollection<Lesson> Lessons { get; } = [];
    public ObservableCollection<VideoKind> Kinds { get; } = [];
    /// <summary>Tiêu đề nhóm và tệp đã tạo, mới nhất trước.</summary>
    public ObservableCollection<object> Outputs { get; } = [];
    public bool NoOutputs => Outputs.Count == 0;

    public async Task LoadAsync()
    {
        if (loaded) { ReadOutputs(); return; }
        loaded = true;
        Problem = Checking;
        try
        {
            var status = (await AllAsync("voice", ["status"]))[0];
            folder = Text(status, "folder");
            Device = Text(status, "reason");
            ReadOutputs();
            NeedsSetup = !status.GetProperty("installed").GetBoolean();
            if (NeedsSetup)
            {
                Problem = "Máy chưa cài giọng đọc, hoặc bản cài đã cũ.";
                loaded = false;
                return;
            }
            var found = await Task.WhenAll(AllAsync("voice", ["voices"]), AllAsync("tutorial", ["list"]), AllAsync("tutorial", ["kinds"]));
            SetVoices(ToVoices(found[0]), settings.StudioVoice);
            Fill(Lessons, found[1].Select(ToLesson));
            Fill(Kinds, found[2].Select(k => new VideoKind(Text(k, "id"), Text(k, "about"))));
            Lesson ??= Lessons.FirstOrDefault();
            if (Editor is null)
            {
                if (storage.LoadDraft() is { } draft) Edit(LessonEditorViewModel.Restore(draft, OwnLessons, storage.Pasted, Kinds));
                else if (storage.DraftProblem is { } unread && !toldDraft)
                {
                    toldDraft = true;
                    toast(unread, null, null);
                }
            }
            Problem = null;
            if (IsWords) await ReadWordsAsync();
        }
        catch (StudioProblem ex)
        {
            Problem = ex.Message;
            loaded = NeedsSetup = false;
        }
    }

    // Nút không bị khoá trong lúc kiểm, nếu không nó mất tiêu điểm bàn phím. LoadAsync tự bỏ qua lần bấm thừa.
    [RelayCommand(AllowConcurrentExecutions = true)]
    public Task Reload() => LoadAsync();

    [RelayCommand]
    public void CopySetup()
    {
        CopyRequested?.Invoke(SetupCommand);
        toast("Đã sao chép lệnh. Dán vào PowerShell để chạy.", null, null);
    }

    async Task<List<JsonElement>> AllAsync(string tool, string[] arguments)
    {
        var lines = new List<JsonElement>();
        await foreach (var line in studio.RunAsync(tool, arguments, null, CancellationToken.None)) lines.Add(line);
        return lines;
    }

    static string Text(JsonElement line, string name) =>
        line.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    static void Fill<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items) target.Add(item);
    }

    // ---- Đọc văn bản ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Length))]
    [NotifyCanExecuteChangedFor(nameof(ReadCommand))]
    public partial string Script { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReadCommand), nameof(BuildCommand), nameof(TryVoiceCommand), nameof(HearCommand))]
    public partial VoiceInfo? Voice { get; set; }
    partial void OnVoiceChanged(VoiceInfo? value)
    {
        if (value is null || value.Id == settings.StudioVoice) return;
        settings.StudioVoice = value.Id;
        save();
    }

    public bool Check
    {
        get => settings.StudioCheck;
        set { if (SetProperty(settings.StudioCheck, value, v => settings.StudioCheck = v)) save(); }
    }

    public string Length
    {
        get
        {
            int words = Script.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            if (words == 0) return "";
            double seconds = Math.Max(1, words / WordsPerSecond);
            return words + " từ, khoảng " + (seconds < 90 ? Math.Round(seconds) + " giây" : Math.Round(seconds / 60) + " phút");
        }
    }

    public bool CanWork => IsReady && !IsBusy;
    bool CanRead => CanWork && Voice is not null && Script.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanRead))]
    public async Task ReadAsync()
    {
        string text = Script.Trim();
        using var reservation = ReserveOutput(Slug(text), ".mp3", out string output);
        if (reservation is null) return;
        List<string> arguments = ["read", "--voice", Voice!.Id, "--out", output];
        if (Check) arguments.AddRange(["--check", IsVietnamese(text) ? "vi" : "en"]);
        await WorkAsync("Đang đọc", "voice", arguments, text, output: output);
    }

    /// <summary>Có dấu tiếng Việt thì nghe lại bằng tiếng Việt.</summary>
    internal static bool IsVietnamese(string text) => Vietnamese.Fold(text) != text.ToLowerInvariant();

    /// <summary>Tên tệp từ mấy chữ đầu, để nhìn danh sách là nhận ra.</summary>
    internal static string Slug(string text)
    {
        string plain = Regex.Replace(string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(8)), @"[^\p{L}\p{Nd} -]", "").Trim();
        return plain.Length == 0 ? "Lời đọc" : plain.Length > 60 ? plain[..60].Trim() : plain;
    }

    // Hai tiến trình Studio có cùng thư mục Video. Giữ tên tới hết bước dọn khi hủy.
    // Chỉ giữ handle, không sở hữu mutex theo luồng vì await có thể đổi luồng.
    Mutex? ReserveOutput(string name, string ending, out string path)
    {
        path = "";
        try
        {
            for (int number = 1; ; number++)
            {
                var suffix = number == 1 ? "" : $" ({number})";
                path = Path.Combine(folder, name + suffix + ending);
                string key = Path.GetFullPath(path).ToUpperInvariant();
                string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
                var handle = new Mutex(false, "XEnterprise.Studio." + id, out bool created);
                try
                {
                    if (created && !Taken(path) && !Beside(path).Any(Taken))
                        return handle;
                }
                catch
                {
                    handle.Dispose();
                    throw;
                }
                handle.Dispose();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            Failure = "Không thể giữ tên tệp đầu ra. " + ex.Message;
            return null;
        }
    }

    // Hỏi thẳng đĩa: dịch vụ tệp của trang Tệp chỉ thấy trong x-workspaces, còn thư mục Video nằm ngoài.
    // Không đọc được thì báo lỗi, không coi là chỗ trống.
    static bool Taken(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    /// <summary>Hồ sơ giọng AI, và với video thì thêm phụ đề cùng ảnh bìa.</summary>
    static string[] Beside(string path) => path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
        ? [path + ".json", Path.ChangeExtension(path, ".srt"), Path.ChangeExtension(path, ".jpg")] : [path + ".json"];

    // ---- Dựng video ----

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
    public partial Lesson? Lesson { get; set; }
    partial void OnLessonChanged(Lesson? value) => SetKind(Kinds.FirstOrDefault(kind => kind.Id == value?.Kind));

    VideoKind? Kind => Kinds.FirstOrDefault(kind => kind.IsPicked);
    public string KindAbout => Kind?.About ?? "";

    [RelayCommand]
    public void PickKind(VideoKind? picked)
    {
        if (picked?.IsPicked == true && (IsDrawing || Picture is not null)) return;
        SetKind(picked);
    }

    void SetKind(VideoKind? picked)
    {
        foreach (var kind in Kinds) kind.IsPicked = kind == picked;
        OnPropertyChanged(nameof(KindAbout));
        _ = PreviewAsync();
    }

    public bool Bloodshot
    {
        get => settings.StudioBloodshot;
        set { if (SetProperty(settings.StudioBloodshot, value, v => settings.StudioBloodshot = v)) save(); }
    }

    public bool Effects
    {
        get => settings.StudioEffects;
        set { if (SetProperty(settings.StudioEffects, value, v => settings.StudioEffects = v)) save(); }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MusicName), nameof(HasMusic))]
    public partial string? Music { get; set; }
    public bool HasMusic => Music is not null;
    public string MusicName => Music is null ? "Không dùng" : Path.GetFileName(Music);

    [RelayCommand] public void ClearMusic() => Music = null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPictureNote))]
    public partial Bitmap? Picture { get; private set; }
    const string Drawing = "Đang vẽ khung hình thử…";
    /// <summary>Đang vẽ lại. Hình cũ còn đó nhưng không còn đúng với lựa chọn.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPictureNote))]
    public partial bool IsDrawing { get; private set; }
    public bool ShowPictureNote => Picture is null || IsDrawing;
    [ObservableProperty] public partial string PictureNote { get; private set; } = Drawing;

    /// <summary>Khung hình thử của bài và thể loại đang chọn. Lần chọn sau cùng thắng.</summary>
    async Task PreviewAsync()
    {
        preview?.Cancel();
        // Lựa chọn đổi khi đang ở mục khác: bỏ hình cũ, để lần mở mục Video kế tiếp vẽ lại.
        if (!IsVideo) { Picture = null; return; }
        if (Lesson is not { } lesson || Kind is not { } kind) { PictureNote = "Chọn một bài để xem khung hình thử."; return; }
        var turn = preview = new CancellationTokenSource();
        PictureNote = Drawing;
        IsDrawing = true;
        string picture = Path.Combine(Path.GetTempPath(), "xe-khung-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            await foreach (var _ in studio.RunAsync("tutorial", ["preview", lesson.Path, "--kind", kind.Id, "--scene", "2", "--at", "3.2", "--out", picture], null, turn.Token)) { }
            using var stream = new MemoryStream(await File.ReadAllBytesAsync(picture, turn.Token));
            if (turn.IsCancellationRequested) return;
            Picture = new Bitmap(stream);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is StudioProblem or IOException)
        {
            if (turn != preview) return;
            Picture = null;
            PictureNote = ex is StudioProblem ? ex.Message : "Chưa vẽ được khung hình thử: " + ex.Message;
        }
        finally
        {
            if (turn == preview) IsDrawing = false;
            try { File.Delete(picture); } catch (IOException) { }
        }
    }

    bool CanBuild => CanWork && Voice is not null && Lesson is not null;

    [RelayCommand(CanExecute = nameof(CanBuild))]
    public async Task BuildAsync()
    {
        string name = Slug(Lesson!.Title) + (Kind is { } kind && kind.Id != Lesson.Kind ? " - " + kind.Name.ToLowerInvariant() : "");
        using var reservation = ReserveOutput(name, ".mp4", out string output);
        if (reservation is null) return;
        List<string> arguments = ["build", Lesson.Path, "--voice", Voice!.Id, "--out", output];
        if (Kind is { } picked) arguments.AddRange(["--kind", picked.Id]);
        if (Music is not null) arguments.AddRange(["--music", Music]);
        if (!Effects) arguments.Add("--no-effects");
        if (Bloodshot) arguments.Add("--bloodshot");
        await WorkAsync("Đang dựng video", "tutorial", arguments, null, output: output);
    }

    [RelayCommand]
    public void OpenLessonFolder() { if (Lesson is not null) ShowInFiles?.Invoke(Lesson.Path); }

    /// <summary>Các tệp làm nên bài đang chọn. Tệp bài đứng cuối, nên bài chép dở không mở được.</summary>
    internal string[] LessonFiles()
    {
        if (Lesson is not { } lesson) return [];
        try
        {
            var scenes = LessonFile.Load(lesson.Path).Scenes;
            return [.. scenes.SelectMany(scene => new[] { scene.Image, scene.After }).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase), lesson.Path];
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Failure = ex.Message;
            return [];
        }
    }

    /// <summary>Chép vào thư mục người dùng đã chọn trong x-workspaces. Ảnh của bài trùng tên thì tự nhận tên khác.</summary>
    internal async Task SaveToVaultAsync(XDataRoot store, XDataRoot.FolderRef chosen, string[] sources, string[]? names = null, bool isLesson = false)
    {
        Failure = null;
        Saving(1);
        try
        {
            if (await Task.Run(() => isLesson ? store.ImportLesson(chosen, sources, names!) : store.Import(chosen, sources, names)) is { } taken)
                Failure = "Đã có “" + taken + "” trong thư mục đó. Đổi tên tệp hoặc chọn thư mục khác.";
            else toast("Đã lưu vào " + string.Join(" › ", new[] { "x-workspaces" }.Concat(chosen.Parts)) + ".", null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Failure = "Chưa lưu được vào x-workspaces. Kiểm tra tệp nguồn, kho và quyền ghi rồi thử lại.";
        }
        finally { Saving(-1); }
    }

    /// <summary>Tên trong kho khi tệp chính (đứng cuối) đổi thành <paramref name="name"/>.
    /// Tệp kèm đặt theo tên tệp chính thì đổi theo. Ảnh của bài không theo tên tệp bài, vì tệp bài trỏ tới chúng.</summary>
    internal static string[] SaveNames(string[] sources, string name, bool renameCompanions)
    {
        string[] names = [.. sources.Select(source => Path.GetFileName(source))];
        string old = names[^1];
        names[^1] = name;
        if (!renameCompanions || name == old) return names;
        string oldStem = Path.GetFileNameWithoutExtension(old) + ".";
        string stem = Path.GetFileNameWithoutExtension(name) + ".";
        for (int i = 0; i < names.Length - 1; i++)
        {
            if (names[i].StartsWith(old + ".", StringComparison.OrdinalIgnoreCase)) names[i] = name + names[i][old.Length..];
            else if (names[i].StartsWith(oldStem, StringComparison.OrdinalIgnoreCase)) names[i] = stem + names[i][oldStem.Length..];
        }
        return names;
    }

    int saving;
    /// <summary>Đang chép vào x-workspaces. Đóng ứng dụng lúc này thì phải hỏi.</summary>
    public bool IsSaving => saving > 0;
    void Saving(int change)
    {
        saving += change;
        OnPropertyChanged(nameof(IsSaving));
        OnPropertyChanged(nameof(HasFooter));
    }

    /// <summary>Tệp kết quả cùng các tệp đi kèm đang có. Tệp chính đứng cuối.</summary>
    internal static string[] OutputFiles(string path) => [.. Beside(path).Where(File.Exists), path];

    // ---- Soạn bài ----

    internal static TimeSpan DraftDelay { get; set; } = TimeSpan.FromSeconds(2);
    /// <summary>Các bài đã mở trong lượt chạy này, để lúc tắt biết ảnh dán nào không còn cần.</summary>
    readonly List<LessonEditorViewModel> opened = [];
    int draftNumber;
    string OwnLessons => Path.Combine(folder, "bai-hoc");

    /// <summary>Bài đang soạn, hoặc null khi đang chọn bài để dựng.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBuild), nameof(ShowLesson), nameof(ShowEditor), nameof(HasFooter))]
    public partial LessonEditorViewModel? Editor { get; private set; }

    [RelayCommand]
    public void NewLesson() => Edit(new LessonEditorViewModel(OwnLessons, storage.Pasted, Kinds, Kind));

    /// <summary>Sửa bài đang chọn. Bài mẫu đi kèm mã nguồn thì mở thành bản sao, không sửa bản gốc.</summary>
    [RelayCommand]
    public async Task EditLessonAsync()
    {
        if (Lesson is not { } lesson) return;
        try
        {
            var content = await Task.Run(() => LessonFile.Load(lesson.Path));
            bool own = LocalFiles.Inside(lesson.Path, OwnLessons);
            Edit(new LessonEditorViewModel(OwnLessons, storage.Pasted, Kinds, Kind, own ? content : content with { Title = content.Title + " (bản sao)" }, own ? lesson.Path : null));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { toast(ex.Message, null, null); }
    }

    void Edit(LessonEditorViewModel editor)
    {
        opened.Add(editor);
        editor.Failed += message => Tell(message, null, null);
        editor.Removed += (message, undo) => Tell(message, "Hoàn tác", undo);
        editor.Changed += () => _ = KeepDraftAsync();
        editor.Saved += path => _ = SavedAsync(editor, path);
        editor.Closed += () =>
        {
            Editor = null;
            storage.DeleteDraft();
            if (editor.IsChanged) toast("Đã đóng bài chưa lưu.", "Mở lại", Reopen);
        };
        Editor = editor;

        // Bài đang ghi có thể vừa nhường chỗ cho bài khác. Khi đó điều cần làm là mở lại nó.
        void Tell(string message, string? action, Action? run)
        {
            if (Editor == editor) toast(message, action, run);
            else toast(message, "Mở lại", Reopen);
        }

        void Reopen()
        {
            Show(StudioSection.Video);
            // Bài đang mở mà chưa lưu thì đổi chỗ: nó đóng lại và có lời mời Mở lại của chính nó.
            Editor?.Close();
            Editor = editor;
            _ = KeepDraftAsync();
        }
    }

    /// <summary>Ghi bản nháp khi người dùng ngừng sửa một lúc.</summary>
    async Task KeepDraftAsync()
    {
        int number = ++draftNumber;
        await Task.Delay(DraftDelay);
        if (number == draftNumber) WriteDraft();
    }

    void WriteDraft()
    {
        if (Editor is { IsChanged: true } editor && !storage.Save(editor.Draft())) toast("Chưa ghi được bản nháp. Hãy lưu bài sớm.", null, null);
    }

    async Task SavedAsync(LessonEditorViewModel editor, string path)
    {
        if (!editor.IsChanged)
        {
            if (Editor == editor)
            {
                Editor = null;
                storage.DeleteDraft();
            }
            // Báo ngay, không đợi máy đọc lại danh sách: thông báo này thay lời mời Hoàn tác của bài vừa đóng.
            toast("Đã lưu bài “" + editor.Title.Trim() + "”.", null, null);
        }
        await RefreshAsync(lessons: true);
        var saved = Lessons.FirstOrDefault(l => string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase));
        if (saved is null)
        {
            // Còn phần chưa lưu thì lần lưu sau sẽ kiểm lại, đừng thay thông báo đang có nút.
            if (!editor.IsChanged) toast("Đã lưu bài, nhưng máy dựng chưa nhận. Mở lại bài để kiểm.", null, null);
            return;
        }
        // Bài cũ vừa sửa vẫn bằng chính nó trong danh sách, nên phải tự vẽ lại khung hình thử.
        if (Lesson == saved) OnLessonChanged(saved);
        else Lesson = saved;
    }

    // ---- Giọng nhân bản ----

    [ObservableProperty] public partial bool IsAdding { get; set; }
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EnrollCommand))]
    public partial string VoiceOwner { get; set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SampleName))]
    [NotifyCanExecuteChangedFor(nameof(EnrollCommand))]
    public partial string? Sample { get; set; }
    public string SampleName => Sample is null ? "Chưa chọn" : Path.GetFileName(Sample);
    /// <summary>Người đang ngồi máy là chủ giọng.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EnrollCommand))]
    public partial bool IsMine { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConsentName))]
    [NotifyCanExecuteChangedFor(nameof(EnrollCommand))]
    public partial string? Consent { get; set; }
    public string ConsentName => Consent is null ? "Chưa chọn" : Path.GetFileName(Consent);

    [RelayCommand] public void ToggleAdding() => IsAdding = !IsAdding;

    bool CanEnroll => CanWork && Sample is not null && VoiceOwner.Trim().Length > 0 && (IsMine || Consent is not null);

    [RelayCommand(CanExecute = nameof(CanEnroll))]
    public async Task EnrollAsync()
    {
        string id = VoiceId(VoiceOwner), wanted = id;
        for (int number = 2; Voices.Any(v => v.Id == id); number++) id = wanted + "-" + number;
        List<string> arguments = ["enroll", id, "--sample", Sample!, "--owner", VoiceOwner.Trim()];
        arguments.AddRange(IsMine ? ["--self"] : ["--consent", Consent!]);
        if (!await WorkAsync("Đang tạo giọng", "voice", arguments, null))
        {
            // Bấm Dừng đúng lúc giọng vừa tạo xong: giọng đã có trong máy thì phải thấy để còn xoá được.
            await RefreshAsync(lessons: false);
            return;
        }
        SetVoices(Named([ClonedVoice(id, VoiceOwner), .. Voices]), id);
        var made = Voices[0];
        IsAdding = IsMine = false;
        VoiceOwner = "";
        Sample = Consent = null;
        toast("Đã tạo giọng " + made.Name + ".", "Nghe thử", () => TryVoiceCommand.Execute(made));
    }

    internal static string VoiceId(string owner)
    {
        string plain = Regex.Replace(Vietnamese.Fold(owner), "[^a-z0-9]+", "-").Trim('-');
        plain = plain.Length > 32 ? plain[..32].Trim('-') : plain;
        return plain.Length == 0 ? "giong" : plain;
    }

    [RelayCommand]
    public async Task ForgetAsync(VoiceInfo voice)
    {
        if (!voice.Cloned || IsBusy) return;
        // Tệp đang phát thì Windows không cho xoá.
        StopSound();
        if (!await WorkAsync("Đang xoá giọng", "voice", ["forget", voice.Id], null)) return;
        SetVoices(Named(Voices.Where(other => other.Id != voice.Id)), Voice?.Id);
        toast("Đã xoá mẫu và hồ sơ của giọng " + voice.Name + ".", null, null);
    }

    bool CanTry(VoiceInfo? voice) => CanWork && (voice ?? Voice) is not null;

    [RelayCommand(CanExecute = nameof(CanTry))]
    public async Task TryVoiceAsync(VoiceInfo? voice)
    {
        voice ??= Voice!;
        await WorkAsync("Đang chuẩn bị giọng", "voice", ["try", voice.Id], null, keep: false);
        if (lastFile is { } made) PlayFile(made, "giọng " + voice.Name);
    }

    // ---- Từ điển phát âm ----

    /// <summary>Từ của người dùng đứng trước, rồi tới các từ đi kèm.</summary>
    public ObservableCollection<WordInfo> Words { get; } = [];
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TeachCommand))]
    public partial string NewWord { get; set; } = "";
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TeachCommand), nameof(HearCommand))]
    public partial string NewSay { get; set; } = "";

    async Task ReadWordsAsync()
    {
        try { Fill(Words, (await AllAsync("voice", ["words"])).Select(l => new WordInfo(Text(l, "word"), Text(l, "say"), l.GetProperty("own").GetBoolean()))); }
        catch (StudioProblem ex) { Failure = ex.Message; }
    }

    bool CanTeach => CanWork && NewWord.Trim().Length > 0 && NewSay.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanTeach))]
    public async Task TeachAsync()
    {
        string word = NewWord.Trim(), say = NewSay.Trim();
        if (!await KeepWordAsync(word, say)) return;
        NewWord = NewSay = "";
        toast("Từ nay “" + word + "” đọc là “" + say + "”.", null, null);
    }

    async Task<bool> KeepWordAsync(string word, string say)
    {
        // Viết liền dấu bằng, để từ bắt đầu bằng dấu trừ không bị hiểu thành tên tùy chọn.
        if (!await WorkAsync("Đang lưu cách đọc", "voice", ["teach", "--word=" + word, "--say=" + say], null, keep: false)) return false;
        await ReadWordsAsync();
        return true;
    }

    /// <summary>Đưa một từ lên ô nhập để sửa. Sửa từ đi kèm thì thành từ riêng, bản gốc vẫn còn.</summary>
    public void EditWord(WordInfo word) => (NewWord, NewSay) = (word.Word, word.Say);

    [RelayCommand]
    public async Task DropWordAsync(WordInfo word)
    {
        if (!word.Own || !await WorkAsync("Đang bỏ cách đọc", "voice", ["unteach", "--word=" + word.Word], null, keep: false)) return;
        await ReadWordsAsync();
        toast("Đã bỏ cách đọc riêng của “" + word.Word + "”.", "Hoàn tác", () => _ = KeepWordAsync(word.Word, word.Say));
    }

    bool CanHear(WordInfo? word) => CanWork && Voice is not null && (word?.Say ?? NewSay).Trim().Length > 0;

    /// <summary>Nghe một cách đọc bằng giọng đang chọn, kể cả khi chưa lưu.</summary>
    [RelayCommand(CanExecute = nameof(CanHear))]
    public async Task HearAsync(WordInfo? word)
    {
        string say = (word?.Say ?? NewSay).Trim();
        await WorkAsync("Đang chuẩn bị giọng", "voice", ["try", Voice!.Id, "--text=" + say], null, keep: false);
        if (lastFile is { } made) PlayFile(made, "“" + say + "”");
    }

    // ---- Việc đang chạy ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanWork), nameof(ShowBuild), nameof(HasFooter))]
    [NotifyCanExecuteChangedFor(nameof(ReadCommand), nameof(BuildCommand), nameof(EnrollCommand), nameof(TryVoiceCommand), nameof(TeachCommand), nameof(HearCommand))]
    public partial bool IsBusy { get; private set; }
    [ObservableProperty] public partial string Note { get; private set; } = "";
    [ObservableProperty] public partial double Progress { get; private set; }
    [ObservableProperty] public partial bool IsWaiting { get; private set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFailure), nameof(HasFooter))]
    public partial string? Failure { get; private set; }
    public bool HasFailure => Failure is not null;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult), nameof(HasFooter))]
    public partial StudioOutput? Result { get; private set; }
    public bool HasResult => Result is not null;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFilm))]
    public partial string? FilmPath { get; private set; }
    public bool HasFilm => FilmPath is not null;
    [ObservableProperty] public partial string? FilmWarning { get; private set; }
    partial void OnResultChanged(StudioOutput? value) => FilmWarning = FilmPath = null;
    [RelayCommand]
    public async Task RetryFilmAsync()
    {
        if (Result is not { IsVideo: true } video || IsBusy) return;
        await WorkAsync("Đang xuất lại dự án Bloodshot", "tutorial", ["bloodshot", video.Path], null, keep: false);
    }
    [RelayCommand]
    public void RevealFilm() { if (FilmPath is { } path) ShowInFiles?.Invoke(path); }
    [ObservableProperty] public partial string ResultDetail { get; private set; } = "";
    string? lastFile;

    /// <summary>Chạy một việc, cập nhật tiến độ. Trả true khi xong.</summary>
    async Task<bool> WorkAsync(string title, string tool, IReadOnlyList<string> arguments, string? input, bool keep = true, string? output = null)
    {
        if (IsBusy) return false;
        bool exporting = tool == "tutorial" && arguments is ["bloodshot", _];
        var export = output is null ? null : new ExportArguments(arguments, output);
        using var turn = job = new CancellationTokenSource();
        IsBusy = IsWaiting = true;
        Progress = 0;
        Note = title;
        Failure = null;
        if (keep) Result = null;
        lastFile = null;
        try
        {
            await foreach (var line in studio.RunAsync(tool, export ?? arguments, input, turn.Token))
            {
                if (line.TryGetProperty("reason", out _)) Device = Text(line, "reason");
                if (line.TryGetProperty("progress", out var share) && share.TryGetDouble(out double done))
                {
                    IsWaiting = line.TryGetProperty("indeterminate", out var pending) && pending.ValueKind == JsonValueKind.True;
                    Progress = Math.Max(Progress, done * 100);
                    Note = Text(line, "note");
                }
                if (output is not null && line.TryGetProperty("saved", out var saved) && saved.ValueKind == JsonValueKind.Object && arguments.Contains("--bloodshot"))
                {
                    Describe(output, saved);
                    exporting = true;
                }
                if (!keep && exporting && Result is not null && Text(line, "project") is { Length: > 0 } path)
                {
                    FilmPath = path;
                    FilmWarning = null;
                }
                string made = Text(line, "video") is { Length: > 0 } video ? video : Text(line, "file");
                if (made.Length == 0) continue;
                lastFile = made;
                if (keep) Describe(made, line);
            }
            return true;
        }
        catch (OperationCanceledException) when (exporting)
        {
            if (Result is not null && !HasFilm) FilmWarning = "Đã dừng xuất dự án Bloodshot. MP4 vẫn được lưu.";
        }
        catch (OperationCanceledException)
        {
            (Note, IsWaiting) = ("Đang xoá phần dở dang", true);
            string? left = output is null ? null : await DiscardAsync(output, export!.Stage);
            toast(left is null ? "Đã dừng. Phần dở dang được xoá." : "Đã dừng nhưng chưa xoá được tệp dở dang “" + left + "”.", null, null);
        }
        catch (StudioProblem ex) when (exporting && Result is not null) { FilmWarning = ex.Message; }
        catch (StudioProblem ex) { Failure = ex.Message; }
        finally
        {
            IsBusy = IsWaiting = false;
            job = null;
            ReadOutputs();
        }
        return false;
    }

    /// <summary>Chỉ dọn các bản chép trong thư mục riêng của lượt bị dừng.
    /// Tiến trình vừa bị dừng nhả tệp chậm một chốc nên thử lại, tối đa hai giây. Trả tên tệp còn sót.</summary>
    static async Task<string?> DiscardAsync(string output, string stage)
    {
        try
        {
            if ((File.GetAttributes(stage) & FileAttributes.ReparsePoint) != 0) return Path.GetFileName(stage);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Path.GetFileName(stage); }
        string? left = null;
        int attempts = 40;
        foreach (string path in (string[])[output, .. Beside(output)])
        {
            string half = Path.Combine(stage, Path.GetFileName(path));
            while (true)
            {
                try { File.Delete(half); }
                catch (DirectoryNotFoundException) { }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (attempts-- > 0) { await Task.Delay(50); continue; }
                    left ??= Path.GetFileName(half);
                }
                break;
            }
        }
        try { Directory.Delete(stage); }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { left ??= Path.GetFileName(stage); }
        return left;
    }

    void Describe(string made, JsonElement line)
    {
        Result = new StudioOutput(made, DateTime.Now);
        if (Text(line, "project") is { Length: > 0 } project) FilmPath = project;
        if (Text(line, "warning") is { Length: > 0 } warning) FilmWarning = warning;
        var detail = new StringBuilder();
        if (line.TryGetProperty("duration", out var length) && length.TryGetDouble(out double seconds))
            detail.Append(TimeSpan.FromSeconds(Math.Round(seconds)).ToString(@"m\:ss"));
        // Máy nghe cũng có thể nhầm, nên chỉ nói số đo, không kết luận bản đọc sai.
        if (line.TryGetProperty("errors", out var errors) && errors.TryGetDouble(out double wrong))
        {
            if (wrong == 0) detail.Append(" · máy nghe lại khớp hoàn toàn");
            else
            {
                detail.Append(" · máy nghe lại lệch " + Percent(wrong) + "% số từ");
                // Bản đọc dài: tỷ lệ chung nhỏ vẫn có thể giấu một đoạn hỏng hẳn.
                if (line.TryGetProperty("worst", out var worst))
                    detail.Append(", nhiều nhất ở đoạn từ " + TimeSpan.FromSeconds(Math.Round(worst.GetProperty("start").GetDouble())).ToString(@"m\:ss") +
                        " (" + Percent(worst.GetProperty("errors").GetDouble()) + "%)");
                detail.Append(", nên nghe thử");
            }
        }
        ResultDetail = detail.ToString();
    }

    /// <summary>Làm tròn lên, để sai ít cũng không thành 0%. Bỏ phần đuôi của số thực trước, vì 0,07 × 100 ra 7,0000001.</summary>
    internal static double Percent(double share) => Math.Ceiling(Math.Round(share * 100, 6));

    [RelayCommand] public void Cancel() => job?.Cancel();
    internal void Report(string problem) => Failure = problem;
    [RelayCommand] public void DismissFailure() => Failure = null;
    [RelayCommand] public void DismissResult() { StopSound(); Result = null; }

    // ---- Tiếng đang phát ----

    /// <summary>Tên thứ đang phát, hoặc null. Luôn có dòng này khi có tiếng, để tắt được ở mọi mục.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlaying), nameof(HasFooter))]
    public partial string? Playing { get; private set; }
    public bool IsPlaying => Playing is not null;
    partial void OnPlayingChanged(string? value) => ending.IsEnabled = value is not null;
    // Windows không báo khi hết bài nên phải hỏi, và phải hỏi từ luồng giao diện.
    readonly DispatcherTimer ending = new() { Interval = TimeSpan.FromMilliseconds(500) };

    void PlayFile(string path, string name)
    {
        if (studio.Play(path)) { Playing = name; return; }
        StopSound();
        OpenOutside(path);
    }

    [RelayCommand]
    public void StopSound()
    {
        studio.StopPlaying();
        Playing = null;
    }

    // ---- Tệp đã tạo ----

    void ReadOutputs()
    {
        List<object> rows = [];
        try
        {
            string? group = null;
            var now = DateTimeOffset.Now;
            var found = folder.Length > 0 && Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles() : [];
            foreach (var file in found.Where(f => !f.Name.StartsWith(".xmcp-", StringComparison.Ordinal) && Endings.Contains(f.Extension.ToLowerInvariant())).OrderByDescending(f => f.LastWriteTimeUtc).Take(200))
            {
                string day = Vietnamese.DayGroup(file.LastWriteTime, now);
                if (day != group) rows.Add(new GroupHeader(group = day));
                rows.Add(new StudioOutput(file.FullName, file.LastWriteTime));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (!rows.SequenceEqual(Outputs)) Fill(Outputs, rows);
        OnPropertyChanged(nameof(NoOutputs));
    }

    [RelayCommand]
    public void Open(StudioOutput output)
    {
        if (output.IsVideo) OpenOutside(output.Path);
        else PlayFile(output.Path, output.Name);
    }

    void OpenOutside(string path)
    {
        try { files.Open(path); }
        catch (FileProblem ex)
        {
            toast(Locked("Chưa mở được tệp này từ ứng dụng. Tệp vẫn ở thư mục Video của Studio.", ex), null, null);
            ReadOutputs();
        }
    }

    [RelayCommand] public void Reveal(StudioOutput output) => ShowInFiles?.Invoke(output.Path);

    [RelayCommand]
    public async Task RemoveAsync(StudioOutput output)
    {
        StopSound();
        try
        {
            if (!await files.RecycleAsync([output.Path, .. Beside(output.Path).Where(files.FileExists)], Owner)) return;
            if (Result?.Path == output.Path) Result = null;
            toast(FileText.Deleted("“" + output.Name + "”", files.HasBin(output.Path)), null, null);
        }
        catch (FileProblem ex) { toast(Locked("Chưa xóa được tệp từ ứng dụng. Tệp còn nguyên trong thư mục Video của Studio.", ex), null, null); }
        ReadOutputs();
    }

    // Khi duyệt bằng x-workspaces, thao tác lên tệp ngoài kho bị khóa. Nói rõ tệp đang ở đâu.
    string Locked(string vault, FileProblem problem) => files is VaultBrowser ? vault : problem.Message;

    public void Dispose()
    {
        job?.Cancel();
        preview?.Cancel();
        StopSound();
        WriteDraft();
        // Bài đã lưu có bản chép riêng của ảnh dán. Chỉ bài còn dở mới cần giữ.
        foreach (var editor in opened)
            if (editor != Editor || !editor.IsChanged) editor.DropPasted();
    }
}
