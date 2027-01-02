using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using XEnterprise.Typing;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

public sealed partial class FilesView : UserControl
{
    FilesViewModel? model;

    /// <summary>Số cấp đầu của đường dẫn không đủ chỗ hiện.</summary>
    public static readonly StyledProperty<int> HiddenCrumbsProperty = AvaloniaProperty.Register<FilesView, int>(nameof(HiddenCrumbs));
    public int HiddenCrumbs { get => GetValue(HiddenCrumbsProperty); set => SetValue(HiddenCrumbsProperty, value); }

    public FilesView()
    {
        InitializeComponent();
        foreach (var pane in (FolderPane[])[LeftPane, RightPane]) pane.Typed += OnTyped;
        // Sang trang khác thì ô đổi tên không được nằm lại trên trang đó.
        PropertyChanged += (_, change) => { if (change.Property == IsVisibleProperty) Active.DropRename(); };
    }

    /// <summary>Khung đang dùng: phím tắt, thanh đường dẫn, bộ lọc và khung xem trước đều theo nó.</summary>
    FolderPane Active => model is not null && model.Right == model.Current ? RightPane : LeftPane;

    FolderPane Idle => Active == RightPane ? LeftPane : RightPane;

    public void FocusList() => Active.FocusList();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (model is not null || DataContext is not FilesViewModel next) return;
        model = next;
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName is nameof(FilesViewModel.Current) or nameof(FilesViewModel.IsSplit) or nameof(FilesViewModel.ShowPreview)) Divide();
            if (change.PropertyName == nameof(FilesViewModel.Current) && Idle.HasKeyboard) Active.TakeKeyboardFrom(Idle);
            if (change.PropertyName == nameof(FilesViewModel.IsEditingPath) && model.IsEditingPath)
            {
                PathBox.Text = model.VaultOnly && model.Current.IsHome ? Services.VaultBrowser.Name : model.Current.Path;
                Dispatcher.UIThread.Post(() => { PathBox.Focus(); PathBox.SelectAll(); });
            }
        };
        Divide();
    }

    const double OneHalf = 300;
    bool divided;

    /// <summary>Đủ chỗ thì hiện cả hai khung. Hẹp quá thì chỉ hiện khung đang dùng, F6 vẫn đổi qua lại được.</summary>
    void Divide()
    {
        if (model is null) return;
        double room = Bounds.Width - (model.ShowPreview && PreviewPane.MaxWidth > 0 ? Math.Min(PreviewPane.MaxWidth, model.PreviewWidth) : 0);
        bool both = model.IsSplit && room >= 2 * OneHalf, right = model.IsSplit && Active == RightPane;
        if (both != divided || !both)
        {
            divided = both;
            // Giữ tỷ lệ người dùng đã kéo; chỉ đặt lại khi mở hoặc đóng khung thứ hai.
            Halves.ColumnDefinitions = both ? new ColumnDefinitions("*,9,*") : new ColumnDefinitions(right ? "0,0,*" : "*,0,0");
            if (both) Halves.ColumnDefinitions[0].MinWidth = Halves.ColumnDefinitions[2].MinWidth = 200;
        }
        LeftPane.IsVisible = both || !right;
        RightPane.IsVisible = both || right;
        Middle.IsVisible = both;
    }

    /// <summary>
    /// Người dùng vừa bật một khung mà cửa sổ không đủ chỗ thì nói lý do, nếu không nút sáng lên mà trang đứng yên.
    /// Chỉ gọi từ thao tác bật, không gọi khi kéo cửa sổ.
    /// </summary>
    void ExplainRoom(bool preview)
    {
        if (model is null) return;
        if (preview && model.ShowPreview && PreviewPane.MaxWidth == 0) model.Say("Cửa sổ đang hẹp. Mở rộng để thấy khung xem trước.");
        else if ((preview ? model.ShowPreview : model.IsSplit) && model.IsSplit && !divided) model.Say("Cửa sổ đang hẹp nên chỉ hiện một khung. Nhấn F6 để sang khung kia.");
    }

    // ---- Phím và chuột ----

    /// <summary>Phím dùng được ở bất cứ đâu trong trang Tệp, kể cả khi con trỏ đang ở ô nhập.</summary>
    public bool Shortcut(KeyEventArgs e)
    {
        if (model is null) return false;
        bool control = e.KeyModifiers == KeyModifiers.Control, alt = e.KeyModifiers == KeyModifiers.Alt;
        bool controlShift = e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.T when control: model.NewTab(); FocusList(); break;
            case Key.W or Key.F4 when control: model.CloseTab(null); FocusList(); break;
            case Key.T when controlShift: model.ReopenTab(); FocusList(); break;
            case Key.Tab when control: model.StepTab(1); FocusList(); break;
            case Key.Tab when controlShift: model.StepTab(-1); FocusList(); break;
            case Key.PageUp when controlShift: model.MoveTab(model.Current, model.Tabs.IndexOf(model.Current) - 1); break;
            case Key.PageDown when controlShift: model.MoveTab(model.Current, model.Tabs.IndexOf(model.Current) + 1); break;
            case >= Key.D1 and <= Key.D9 when control: model.PickTab(e.Key - Key.D0); FocusList(); break;
            case Key.Left when alt: _ = model.BackAsync(); break;
            case Key.Right when alt: _ = model.ForwardAsync(); break;
            case Key.Up when alt: _ = model.UpAsync(); break;
            case Key.F5: _ = model.RefreshAsync(); break;
            case Key.R when control: _ = model.RefreshAsync(); break;
            case Key.L when control: model.IsEditingPath = true; break;
            case Key.D when alt: model.IsEditingPath = true; break;
            case Key.D when control: model.PinHere(); break;
            case Key.F or Key.K when control: FilterBox.Focus(); FilterBox.SelectAll(); break;
            case Key.F when controlShift:
                if (model.Current.IsHome) return true;
                model.Current.Deep = !model.Current.Deep || !FilterBox.IsFocused;
                FilterBox.Focus();
                FilterBox.SelectAll();
                break;
            case Key.P when alt: model.ShowPreview = !model.ShowPreview; ExplainRoom(preview: true); break;
            case Key.H when control: model.ShowHidden = !model.ShowHidden; break;
            // Hai phím quen thuộc của Windows: biểu tượng lớn và danh sách chi tiết.
            case Key.D2 when controlShift: model.Tiles = !model.Tiles; break;
            case Key.D6 when controlShift: model.Tiles = false; break;
            case Key.N when controlShift: _ = Active.NewFolderAsync(); break;
            case Key.OemPipe or Key.OemBackslash when control: model.IsSplit = !model.IsSplit; ExplainRoom(preview: false); FocusList(); break;
            case Key.F6 when e.KeyModifiers == KeyModifiers.None && model.Other is { } other: model.Activate(other); FocusList(); break;
            default: return false;
        }
        return true;
    }

    /// <summary>Esc: đóng ô đường dẫn, rồi xoá bộ lọc, rồi bỏ chọn.</summary>
    public bool Escape()
    {
        if (model is null) return false;
        if (Active.StopRename()) return true;
        if (model.IsEditingPath) model.IsEditingPath = false;
        else if (model.Current.Filter.Length > 0) model.Current.Filter = "";
        else if (model.Current.Selected.Count > 0) Active.Unselect();
        else return false;
        FocusList();
        return true;
    }

    // ---- Khung xem trước ----

    double? edge;
    double ListRoom => model?.IsSplit == true ? 2 * OneHalf : 320;

    void OnEdgePressed(object? sender, PointerPressedEventArgs e) => edge = e.GetPosition(this).X + PreviewPane.Bounds.Width;

    void OnEdgeMoved(object? sender, PointerEventArgs e)
    {
        // Luôn chừa chỗ cho cột Tên.
        if (edge is { } from && model is not null) model.PreviewWidth = Math.Min(from - e.GetPosition(this).X, Bounds.Width - ListRoom);
    }

    void OnEdgeReleased(object? sender, PointerReleasedEventArgs e) { edge = null; model?.KeepPreviewWidth(); Divide(); }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
        if (kind == PointerUpdateKind.XButton1Pressed) _ = model?.BackAsync();
        else if (kind == PointerUpdateKind.XButton2Pressed) _ = model?.ForwardAsync();
    }

    // ---- Nút ở thanh trạng thái ----

    void OnCutClick(object? sender, RoutedEventArgs e) => _ = Active.CopyAsync(move: true);
    void OnCopyClick(object? sender, RoutedEventArgs e) => _ = Active.CopyAsync(move: false);
    void OnPasteClick(object? sender, RoutedEventArgs e) => _ = Active.PasteAsync();
    void OnNewFolderClick(object? sender, RoutedEventArgs e) => _ = Active.NewFolderAsync();
    void OnRenameClick(object? sender, RoutedEventArgs e) => Active.BeginRename();
    void OnDeleteClick(object? sender, RoutedEventArgs e) => _ = model?.RecycleAsync();

    void OnViewClick(object? sender, RoutedEventArgs e) => ExplainRoom(sender == PreviewButton);

    // ---- Ô đường dẫn và lọc ----

    void OnMoreCrumbsClick(object? sender, RoutedEventArgs e)
    {
        if (model is null) return;
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var crumb in model.Current.Crumbs.Take(HiddenCrumbs))
        {
            // Tên đặt thẳng vào Header thì dấu gạch dưới bị hiểu là phím tắt của menu.
            var item = new MenuItem { Header = new TextBlock { Text = crumb.Name }, Command = model.GoCommand, CommandParameter = crumb.Path };
            AutomationProperties.SetName(item, crumb.Name);
            menu.Items.Add(item);
        }
        menu.ShowAt(MoreCrumbs);
    }

    /// <summary>Gõ chữ khi đang ở danh sách thì lọc ngay, không cần Ctrl+F.</summary>
    void OnTyped(string text)
    {
        FilterBox.Focus();
        FilterBox.CaretIndex = FilterBox.Text?.Length ?? 0;
        FilterBox.RaiseEvent(new TextInputEventArgs { RoutedEvent = TextInputEvent, Source = FilterBox, Text = text });
    }

    void OnPathBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (model is not null && !model.IsEditingPath && e.Source is not Button) model.IsEditingPath = true;
    }

    async void OnPathKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || model is null) return;
        e.Handled = true;
        if (await model.GoToTextAsync(PathBox.Text)) FocusList();
    }

    void OnPathLostFocus(object? sender, RoutedEventArgs e) { if (model is not null) model.IsEditingPath = false; }

    void OnFilterKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Down) || model is null) return;
        e.Handled = true;
        TelexInput.Settle(FilterBox);
        Active.Begin();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Classes.Set("medium", e.NewSize.Width < 760);
        FilterBar.Width = e.NewSize.Width < 760 ? 176 : 280;
        // Cửa sổ quá hẹp thì danh sách được ưu tiên, khung xem trước tạm ẩn.
        PreviewPane.MaxWidth = e.NewSize.Width < 620 ? 0 : Math.Max(240, e.NewSize.Width - 320);
        Divide();
    }

}
