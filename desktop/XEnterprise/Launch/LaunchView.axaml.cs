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
        model.PropertyChanged += (_, change) => { if (change.PropertyName == nameof(LaunchViewModel.Editor)) FocusFirst(); };
    }

    /// <summary>Con trỏ vào ô đầu khi đang sửa, còn lại vào cách mở mặc định để nhấn Enter là mở.</summary>
    public void FocusFirst() => Dispatcher.UIThread.Post(() =>
    {
        if (model is null || !IsEffectivelyVisible) return;
        Control? first = model.IsEditing ? this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(box => box.Name == "EditPath")
            : model.IsCommand ? WayCommand : model.IsEditor ? WayEditor : model.IsFolder ? WayFolder : WayTerminal;
        first?.Focus();
    });
}
