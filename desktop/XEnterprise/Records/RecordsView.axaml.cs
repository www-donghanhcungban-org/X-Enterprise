using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using XEnterprise.Typing;

namespace XEnterprise.Records;

public sealed partial class RecordsView : UserControl
{
    RecordsViewModel? model;

    public RecordsView()
    {
        InitializeComponent();
        // Chạy trước bộ gõ và TextBox: Enter là gửi.
        QuestionBox.AddHandler(KeyDownEvent, OnQuestionKey, RoutingStrategies.Tunnel);
        QuestionBox.PastingFromClipboard += OnPaste;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (model is not null || DataContext is not RecordsViewModel next) return;
        model = next;
        model.PropertyChanged += OnModelChanged;
    }

    /// <summary>Con trỏ vào ô câu hỏi, hoặc ô lọc của thẻ Bộ nhớ.</summary>
    public void FocusFirst()
    {
        if (model is { IsMemory: true }) MemoryPage.FocusFirst();
        else QuestionBox.Focus();
    }

    void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Nút vừa bấm bị thay hoặc khoá thì tiêu điểm không còn ở đâu. Trả về ô câu hỏi để hỏi tiếp.
        if (e.PropertyName is nameof(RecordsViewModel.Working) or nameof(RecordsViewModel.Loading)) Dispatcher.UIThread.Post(Rescue);
    }

    void Rescue()
    {
        if (IsEffectivelyVisible && model is { IsAsk: true } && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null or Window) QuestionBox.Focus();
    }

    void OnQuestionKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || model is null) return;
        e.Handled = true;
        TelexInput.Settle(QuestionBox);
        if (model.AskCommand.CanExecute(null)) model.AskCommand.Execute(null);
    }

    /// <summary>Ô một dòng tự bỏ mọi thứ sau chỗ xuống dòng, nên nối các dòng lại trước khi chèn.</summary>
    async void OnPaste(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        e.Handled = true;
        try { if (await clipboard.TryGetTextAsync() is { Length: > 0 } text) QuestionBox.SelectedText = text.ReplaceLineEndings(" "); }
        // Ứng dụng khác đang giữ clipboard; người dùng dán lại là được.
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or TimeoutException) { }
    }

    void OnTab(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(FocusFirst);

    void OnRead(object? sender, RoutedEventArgs e)
    {
        Scroller.ScrollToHome();
        Dispatcher.UIThread.Post(() => QuestionBox.Focus());
    }

    void OnDetached(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(() => QuestionBox.Focus());

    async void OnPick(object? sender, RoutedEventArgs e)
    {
        if (model?.ProjectFolder is not { } folder || model.Project is not { } project || TopLevel.GetTopLevel(this)?.StorageProvider is not { } provider) return;
        var found = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Chọn tệp trong dự án " + project.Name,
            SuggestedStartLocation = await provider.TryGetFolderFromPathAsync(folder),
            FileTypeFilter = [new FilePickerFileType("Tài liệu và ảnh") { Patterns = ["*.pdf", "*.docx", "*.xlsx", "*.xlsm", "*.pptx", "*.png", "*.jpg", "*.jpeg"] }],
        });
        // Đổi dự án trong lúc hộp chọn còn mở thì tệp vừa chọn không thuộc dự án mới.
        if (found.Count != 1 || found[0].TryGetLocalPath() is not { } path || model.Project != project) return;
        model.AttachPath(path);
        QuestionBox.Focus();
    }
}
