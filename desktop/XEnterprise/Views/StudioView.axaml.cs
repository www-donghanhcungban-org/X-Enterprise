using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

public sealed partial class StudioView : UserControl
{
    static readonly string[] Sounds = ["*.wav", "*.mp3", "*.m4a", "*.flac", "*.ogg", "*.mp4"];

    public StudioView()
    {
        InitializeComponent();
        ScriptBox.AddHandler(KeyDownEvent, OnScriptKey, RoutingStrategies.Tunnel);
    }

    StudioViewModel? Model => DataContext as StudioViewModel;

    public void FocusFirst() => Dispatcher.UIThread.Post(() => { if (Model is { IsRead: true }) ScriptBox.Focus(); });

    void OnScriptKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.Control || Model is null) return;
        e.Handled = true;
        if (Model.ReadCommand.CanExecute(null)) Model.ReadCommand.Execute(null);
    }

    internal XDataRoot Vault { get; set; } = XDataRoot.ForUser();

    // Tệp đồng ý không có bộ lọc ở hộp chọn của Windows. Trong kho chỉ nhận các loại này.
    static readonly string[] ConsentEndings = [".pdf", ".txt", ".docx", ".png", ".jpg", ".jpeg", ".wav", ".mp3", ".m4a"];

    async Task<string?> PickAsync(string title, FilePickerFileType? type)
    {
        if (TopLevel.GetTopLevel(this) is Window owner && Vault.Configured)
            return await VaultPick.CopyAsync(owner, Vault, title,
                type?.Patterns is { } patterns ? [.. patterns.Select(pattern => pattern.TrimStart('*'))] : ConsentEndings,
                text => Model?.Report(text));
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } provider) return null;
        var found = await provider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = type is null ? null : [type] });
        return found.Count == 1 ? found[0].TryGetLocalPath() : null;
    }

    // Đóng hộp chọn hoặc bấm Hủy thì không ghi gì.
    // Chỉ bài hướng dẫn có tệp kèm giữ tên riêng: ảnh mà tệp bài trỏ tới.
    internal async Task SaveAsync(string[] sources, bool renameCompanions = true)
    {
        if (sources.Length == 0 || Model is not { } model || TopLevel.GetTopLevel(this) is not Window owner) return;
        var picker = new XDataWindow(Vault)
        {
            Title = "Lưu vào x-workspaces",
            SaveName = Path.GetFileName(sources[^1]),
            Companions = sources.Length - 1,
        };
        if (await picker.ShowDialog<XDataRoot.FolderRef?>(owner) is { } folder)
            await model.SaveToVaultAsync(picker.Store, folder, sources, StudioViewModel.SaveNames(sources, picker.FileName, renameCompanions), isLesson: !renameCompanions);
    }

    internal Task SaveOutputAsync(string path) => SaveAsync(StudioViewModel.OutputFiles(path));

    async void OnSaveResult(object? sender, RoutedEventArgs e)
    {
        if (Model?.Result is { } made) await SaveOutputAsync(made.Path);
    }

    async void OnSaveLesson(object? sender, RoutedEventArgs e)
    {
        if (Model is not null) await SaveAsync(Model.LessonFiles(), renameCompanions: false);
    }

    async void OnPickMusic(object? sender, RoutedEventArgs e)
    {
        if (await PickAsync("Chọn nhạc nền", new FilePickerFileType("Âm thanh") { Patterns = Sounds }) is { } path && Model is not null) Model.Music = path;
    }

    async void OnPickSample(object? sender, RoutedEventArgs e)
    {
        if (await PickAsync("Chọn mẫu giọng", new FilePickerFileType("Âm thanh") { Patterns = Sounds }) is { } path && Model is not null) Model.Sample = path;
    }

    async void OnPickConsent(object? sender, RoutedEventArgs e)
    {
        if (await PickAsync("Chọn tệp đồng ý của chủ giọng", null) is { } path && Model is not null) Model.Consent = path;
    }

    static WordInfo? WordOf(object? sender) => (sender as Control)?.DataContext as WordInfo;
    void OnHearWordClick(object? sender, RoutedEventArgs e) { if (WordOf(sender) is { } word) Model?.HearCommand.Execute(word); }
    void OnDropWordClick(object? sender, RoutedEventArgs e) { if (WordOf(sender) is { } word) Model?.DropWordCommand.Execute(word); }
    void OnEditWordClick(object? sender, RoutedEventArgs e)
    {
        if (WordOf(sender) is not { } word || Model is null) return;
        Model.EditWord(word);
        SayBox.Focus();
        SayBox.SelectAll();
    }

    static VoiceInfo? VoiceOf(object? sender) => (sender as Control)?.DataContext as VoiceInfo;
    void OnTryClick(object? sender, RoutedEventArgs e) { if (VoiceOf(sender) is { } voice) Model?.TryVoiceCommand.Execute(voice); }
    // Mặc định tiêu điểm vào nút đầu tiên, tức Xoá hẳn.
    void OnForgetOpened(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => ((sender as Flyout)?.Content as ILogical)?.GetLogicalDescendants().OfType<Button>().Last().Focus());

    void OnForgetClick(object? sender, RoutedEventArgs e)
    {
        var voice = VoiceOf(sender);
        OnKeepClick(sender, e);
        if (voice is not null) Model?.ForgetCommand.Execute(voice);
    }
    void OnKeepClick(object? sender, RoutedEventArgs e) => (sender as ILogical)?.FindLogicalAncestorOfType<Popup>()?.Close();

    void OnProblemClick(object? sender, RoutedEventArgs e) => LessonEditor.FocusProblem();
}
