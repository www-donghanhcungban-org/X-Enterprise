using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using XEnterprise.Typing;

namespace XEnterprise.Records;

public sealed partial class MemoryView : UserControl
{
    MemoryViewModel? model;
    /// <summary>Mục vừa bấm Thôi, để tiêu điểm về đúng nút đã mở câu hỏi.</summary>
    MemoryItem? asked;

    public MemoryView()
    {
        InitializeComponent();
        OneLinePaste.Attach(FilterBox, TopicBox, SourceBox);
    }

    IInputElement? Focused => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
    /// <summary>Nút vừa bấm bị khoá hoặc ẩn đi thì tiêu điểm không còn ở đâu.</summary>
    bool IsAdrift => IsEffectivelyVisible && Focused is null or Window;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (model is not null || DataContext is not MemoryViewModel next) return;
        model = next;
        model.PropertyChanged += OnModelChanged;
    }

    public void FocusFirst()
    {
        if (model is { IsDrafting: true }) TopicBox.Focus();
        else FilterBox.Focus();
    }

    void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MemoryViewModel.IsDrafting):
                Dispatcher.UIThread.Post(() =>
                {
                    if (model!.IsDrafting) { TopicBox.Focus(); TopicBox.BringIntoView(); }
                    else if (IsAdrift) DraftButton.Focus();
                });
                break;
            case nameof(MemoryViewModel.Asked):
                var before = asked;
                asked = model!.Asked;
                Dispatcher.UIThread.Post(() =>
                {
                    if (model.Asked is { } item) ButtonOf(item, button => button.Classes.Contains("keep"))?.Focus();
                    else if (IsAdrift && before is not null) ButtonOf(before, button => button.Classes.Contains("pill") && !button.Classes.Contains("keep"))?.Focus();
                });
                break;
            // Danh sách vừa dựng lại nên nút cũ không còn.
            case nameof(MemoryViewModel.IsReading) or nameof(MemoryViewModel.IsThinking) when !model!.IsReading && !model.IsThinking:
                Dispatcher.UIThread.Post(() => { if (IsAdrift) FocusFirst(); }, DispatcherPriority.Background);
                break;
        }
    }

    Button? ButtonOf(MemoryItem item, Func<Button, bool> wanted) =>
        ItemList.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.IsEffectivelyVisible && button.DataContext == item && wanted(button));
}
