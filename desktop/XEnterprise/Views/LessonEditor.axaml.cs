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
    }

    LessonEditorViewModel? Model => DataContext as LessonEditorViewModel;

    async Task<string[]> PickAsync(string title, bool many)
    {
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

    async void OnPaste(object? sender, RoutedEventArgs e) => await PasteAsync(say: true);

    async void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || e.KeyModifiers != KeyModifiers.Control || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        if (e.Source is TextBox box)
        {
            // Phải quyết định trước khi ô nhập xử lý phím, nên tự dán chữ khi clipboard có chữ.
            e.Handled = true;
            if (await clipboard.TryGetTextAsync() is { Length: > 0 }) { box.Paste(); return; }
        }
        else e.Handled = true;
        await PasteAsync(say: false);
    }

    async Task PasteAsync(bool say)
    {
        if (Model is not { } model || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        using var picture = await clipboard.TryGetBitmapAsync();
        if (picture is not null) { model.AddPictures([Keep(picture)]); return; }
        string[] files = Images((await clipboard.TryGetFilesAsync())?.Select(file => file.TryGetLocalPath()));
        if (files.Length > 0) model.AddPictures(files);
        else if (say) model.Say("Chưa có ảnh để dán. Chụp bằng Win+Shift+S rồi thử lại.");
    }

    static string Keep(Bitmap picture)
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory(StudioViewModel.Pasted).FullName, "anh.png");
        picture.Save(path, PngBitmapEncoderOptions.Default);
        return path;
    }

    static string[] Images(IEnumerable<string?>? paths) =>
        [.. (paths ?? []).OfType<string>().Where(path => LessonFile.Pictures.Contains(Path.GetExtension(path).ToLowerInvariant()))];

    void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = Dropped(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        Model?.AddPictures(Dropped(e));
    }

    static string[] Dropped(DragEventArgs e) => Images(e.DataTransfer.TryGetFiles()?.Select(file => file.TryGetLocalPath()));
}
