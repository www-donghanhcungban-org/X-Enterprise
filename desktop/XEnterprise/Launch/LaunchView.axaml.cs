using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace XEnterprise.Launch;

public sealed partial class LaunchView : UserControl
{
    LaunchViewModel? model;

    public LaunchView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (model is not null || DataContext is not LaunchViewModel next) return;
        model = next;
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(LaunchViewModel.Editor)) FocusFirst();
            // Nút bị khoá trong lúc mở nên mất tiêu điểm. Trả lại để nhấn Enter lần nữa vẫn mở.
            if (change.PropertyName == nameof(LaunchViewModel.Working) && model.Working is null)
                Dispatcher.UIThread.Post(() => { if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null or Window) FocusFirst(); });
        };
    }

    /// <summary>Một danh sách thả xuống đang mở, phím Esc thuộc về nó.</summary>
    public bool IsChoosing => this.GetVisualDescendants().OfType<ComboBox>().Any(box => box.IsDropDownOpen);

    /// <summary>Con trỏ vào ô đầu khi đang sửa, vào nút Quét khi dọn nhánh, còn lại vào cách mở mặc định để nhấn Enter là mở.</summary>
    public void FocusFirst() => Dispatcher.UIThread.Post(() =>
    {
        if (model is null || !IsEffectivelyVisible) return;
        if (model.IsCleaning) { CleanupPage.FocusFirst(); return; }
        Control? first = model.IsEditing ? this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(box => box.Name == "EditPath")
            : model.IsCommand ? WayCommand : model.IsEditor ? WayEditor : model.IsFolder ? WayFolder : WayTerminal;
        first?.Focus();
    });
}
