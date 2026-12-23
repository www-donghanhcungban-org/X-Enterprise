using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using XEnterprise.Typing;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

public sealed partial class ChatView : UserControl
{
    // Còn cách đáy ít hơn chừng này thì coi như đang theo dõi câu trả lời.
    const double Near = 48;
    bool following = true;
    MainViewModel? model;

    public ChatView()
    {
        InitializeComponent();
        // Chạy trước TelexInput và TextBox: Enter gửi, không xuống dòng.
        Composer.AddHandler(KeyDownEvent, OnComposerKey, RoutingStrategies.Tunnel);
        Thread.ScrollChanged += OnScroll;
    }

    public void FocusComposer() => FocusComposer(Composer.Text?.Length ?? 0);

    void FocusComposer(int caret)
    {
        Composer.Focus();
        // Chữ vừa được thay cả ô thì TextBox vẽ con trỏ ở chỗ cũ, tới khi vị trí thật sự đổi.
        Composer.CaretIndex = 0;
        Composer.CaretIndex = caret;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (model is not null || DataContext is not MainViewModel next) return;
        model = next;
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(MainViewModel.Current)) Follow();
            if (change.PropertyName is nameof(MainViewModel.SlashIndex) or nameof(MainViewModel.IsSlashOpen))
                Dispatcher.UIThread.Post(MarkSlash, DispatcherPriority.Loaded);
        };
        model.PlaceCaret += at => Dispatcher.UIThread.Post(() => FocusComposer(at));
        model.SendCommand.PropertyChanged += (_, _) => { if (model.Current.IsBusy) Follow(); };
    }

    void Follow()
    {
        following = true;
        Dispatcher.UIThread.Post(Thread.ScrollToEnd, DispatcherPriority.Loaded);
    }

    void OnScroll(object? sender, ScrollChangedEventArgs e)
    {
        double left = Thread.Extent.Height - Thread.Viewport.Height - Thread.Offset.Y;
        // Nội dung dài thêm thì đi theo; người dùng tự cuộn lên thì thôi.
        if (e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0)
        {
            if (following && left > 0.5) Thread.ScrollToEnd();
        }
        else following = left <= Near;
        ToEnd.IsVisible = !following && left > Near;
    }

    void OnToEnd(object? sender, RoutedEventArgs e) => Follow();

    void OnSlashClick(object? sender, RoutedEventArgs e)
    {
        if (model is null) return;
        if (model.IsSlashOpen) model.Current.Draft = "";
        else if (model.Current.Draft.Length == 0) model.Current.Draft = "/";
        FocusComposer();
    }

    void MarkSlash()
    {
        if (model is null) return;
        int index = 0;
        foreach (var button in SlashList.GetVisualDescendants().OfType<Button>())
            button.Classes.Set("current", index++ == model.SlashIndex);
    }

    void OnComposerKey(object? sender, KeyEventArgs e)
    {
        if (model is null) return;
        if (model.IsSlashOpen)
        {
            switch (e.Key)
            {
                case Key.Down: model.MoveSlash(1); e.Handled = true; return;
                case Key.Up: model.MoveSlash(-1); e.Handled = true; return;
                case Key.Tab or Key.Enter: model.RunSlash(null); e.Handled = true; return;
            }
        }
        if (e.Key == Key.Enter && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Control)
        {
            e.Handled = true;
            TelexInput.Settle(Composer);
            if (model.CanSend) model.SendCommand.Execute(null);
        }
        else if (e.Key == Key.Up && e.KeyModifiers == KeyModifiers.None && string.IsNullOrEmpty(Composer.Text))
            e.Handled = model.TryEditLast();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        SendHint.Opacity = e.NewSize.Width < 520 ? 0 : 1;
    }
}
