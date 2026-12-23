using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace XEnterprise.Cleanup;

public sealed partial class CleanupView : UserControl
{
    CleanupViewModel? model;
    /// <summary>Nơi giữ tiêu điểm trong lúc nút Quét còn khoá.</summary>
    IInputElement? waiting;

    public CleanupView() => InitializeComponent();

    IInputElement? Focused => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
    /// <summary>Nút vừa bấm bị khoá hoặc ẩn đi thì tiêu điểm không còn ở đâu.</summary>
    bool IsAdrift => Focused is null or Window;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (model is not null || DataContext is not CleanupViewModel next) return;
        model = next;
        model.PropertyChanged += OnModelChanged;
    }

    /// <summary>Con trỏ vào nút Quét. Đang quét thì nút còn khoá, quét xong mới vào.</summary>
    public void FocusFirst() => waiting = ScanButton.Focus() ? null : Focused;

    void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Chờ các nút hiện ra hoặc mở khoá xong mới đặt được tiêu điểm.
        if (e.PropertyName == nameof(CleanupViewModel.IsAsking))
            Dispatcher.UIThread.Post(() => { if (model!.IsAsking) KeepButton.Focus(); else if (IsAdrift) AskButton.Focus(); });
        else if (e.PropertyName == nameof(CleanupViewModel.Working) && !model!.IsBusy)
            Dispatcher.UIThread.Post(() =>
            {
                if (IsAdrift || Focused == waiting) ScanButton.Focus();
                waiting = null;
            });
    }
}
