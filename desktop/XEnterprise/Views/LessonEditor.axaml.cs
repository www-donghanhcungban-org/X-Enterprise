using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

public sealed partial class LessonEditor : UserControl
{
    public LessonEditor()
    {
        InitializeComponent();
        // Đứng trước ô nhập: khi clipboard chỉ có ảnh thì Ctrl+V thêm cảnh, có chữ thì vẫn dán chữ như thường.
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        DataContextChanged += (_, _) => { if (Model is { } model) Dispatcher.UIThread.Post(() => { if (model.Title.Length == 0) TitleBox.Focus(); }); };
        // Đủ rộng thì ảnh và chữ đứng cạnh nhau, để vừa nhìn ảnh vừa viết.
        SizeChanged += (_, e) => SceneGrid.Classes.Set("wide", e.NewSize.Width >= 860);
    }

    LessonEditorViewModel? Model => DataContext as LessonEditorViewModel;

    /// <summary>Đưa con trỏ tới chỗ mà câu báo dưới trang đang nói.</summary>
    public void FocusProblem()
    {
        Control? box = Model?.GoToProblem() switch
        {
            LessonField.Name => TitleBox, LessonField.Pictures => AddPictures, LessonField.Title => SceneTitle,
            LessonField.Tip => TipBox, LessonField.Say => SayBox, LessonField.Points => PointsBox, _ => null,
        };
        // Các ô vừa đổi sang cảnh khác, chờ chúng xếp lại xong.
        Dispatcher.UIThread.Post(() => box?.Focus());
    }

    internal XDataRoot Vault { get; set; } = XDataRoot.ForUser();

    const string Outside = "x-workspaces đang bật. Thêm ảnh bằng nút chọn ảnh, từ trong kho.";

    async Task<string[]> PickAsync(string title, bool many)
    {
        // Kho chỉ chọn được một tệp mỗi lần.
        if (TopLevel.GetTopLevel(this) is Window owner && Vault.Configured)
            return await VaultPick.CopyAsync(owner, Vault, title, [.. LessonFile.Pictures], text => Model?.Say(text)) is { } copy ? [copy] : [];
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } provider) return [];
        var found = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = many,
            FileTypeFilter = [new FilePickerFileType("Ảnh") { Patterns = [.. LessonFile.Pictures.Select(ending => "*" + ending)] }],
        });
        return [.. found.Select(file => file.TryGetLocalPath()).OfType<string>()];
    }

    async void OnAddPictures(object? sender, RoutedEventArgs e) => Model?.AddPictures(await PickAsync("Chọn ảnh cho các cảnh", many: true));
    async void OnChangePicture(object? sender, RoutedEventArgs e) { if (await PickAsync("Chọn ảnh cho cảnh này", many: false) is [var path]) Model?.ChangePicture(path); }
    async void OnChangeAfter(object? sender, RoutedEventArgs e) { if (await PickAsync("Chọn ảnh sau khi đổi", many: false) is [var path]) Model?.ChangeAfter(path); }

    // ---- Dán và thả ----

    Task<bool> Guard(Func<Task> action) => ClipboardGuard.RunAsync(action, text => Model?.Say(text));

    async void OnPaste(object? sender, RoutedEventArgs e) => await Guard(() => PasteAsync(say: true));

    async void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || e.KeyModifiers != KeyModifiers.Control || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        // Phải quyết định trước khi ô nhập xử lý phím, nên tự dán chữ khi clipboard có chữ.
        e.Handled = true;
        await Guard(async () =>
        {
            if (e.Source is TextBox box && await clipboard.TryGetTextAsync() is { Length: > 0 }) box.Paste();
            else await PasteAsync(say: false);
        });
    }

    async Task PasteAsync(bool say)
    {
        if (Model is not { } model || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        using var picture = await clipboard.TryGetBitmapAsync();
        if (picture is not null) { model.Paste(path => picture.Save(path, PngBitmapEncoderOptions.Default)); return; }
        string[] files = Images((await clipboard.TryGetFilesAsync())?.Select(file => file.TryGetLocalPath()));
        if (files.Length > 0 && Vault.Configured) model.Say(Outside);
        else if (files.Length > 0) model.AddPictures(files);
        else if (say) model.Say("Chưa có ảnh để dán. Chụp bằng Win+Shift+S rồi thử lại.");
    }

    static string[] Images(IEnumerable<string?>? paths) =>
        [.. (paths ?? []).OfType<string>().Where(path => LessonFile.Pictures.Contains(Path.GetExtension(path).ToLowerInvariant()))];

    void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = !Vault.Configured && Dropped(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (Vault.Configured) Model?.Say(Outside);
        else Model?.AddPictures(Dropped(e));
    }

    static string[] Dropped(DragEventArgs e) => Images(e.DataTransfer.TryGetFiles()?.Select(file => file.TryGetLocalPath()));
}
