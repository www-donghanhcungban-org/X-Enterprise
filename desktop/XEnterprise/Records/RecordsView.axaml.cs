using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using XEnterprise.Services;
using XEnterprise.Views;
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
        OneLinePaste.Attach(QuestionBox);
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

    void OnTab(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(FocusFirst);

    void OnRead(object? sender, RoutedEventArgs e)
    {
        Scroller.ScrollToHome();
        Dispatcher.UIThread.Post(() => QuestionBox.Focus());
    }

    void OnDetached(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(() => QuestionBox.Focus());

    async void OnPick(object? sender, RoutedEventArgs e)
    {
        if (model?.Project is not { IsReady: true } project || TopLevel.GetTopLevel(this) is not Window owner) return;
        var picker = new XDataWindow
        {
            Title = "Chọn tệp trong dự án " + project.Name,
            Project = project.Name,
            Extensions = [".pdf", ".docx", ".xlsx", ".xlsm", ".pptx", ".png", ".jpg", ".jpeg"],
        };
        // Đổi dự án trong lúc hộp chọn còn mở thì tệp vừa chọn không thuộc dự án mới.
        if (await picker.ShowDialog<XDataRoot.FileRef?>(owner) is not { } selected || model.Project != project) return;
        model.AttachSelected(selected);
        QuestionBox.Focus();
    }
}
