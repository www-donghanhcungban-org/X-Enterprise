using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace XEnterprise.Controls;

/// <summary>Ảnh của một cảnh. Kéo chuột trên ảnh để khoanh chỗ video sẽ phóng tới, bấm một cái để bỏ khoanh.</summary>
public sealed class FocusBox : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<FocusBox, Bitmap?>(nameof(Source));
    /// <summary>Vùng khoanh, tính theo phần của ảnh từ 0 đến 1.</summary>
    public static readonly StyledProperty<Rect?> AreaProperty = AvaloniaProperty.Register<FocusBox, Rect?>(nameof(Area), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<IBrush?> RingProperty = AvaloniaProperty.Register<FocusBox, IBrush?>(nameof(Ring));

    // Nhỏ hơn mức này là một cú bấm, không phải một vùng.
    const double Least = 0.015;
    static readonly IBrush Shade = new SolidColorBrush(Colors.Black, 0.45);
    static readonly IBrush Halo = new SolidColorBrush(Colors.White, 0.55);
    Point? start;

    static FocusBox()
    {
        AffectsRender<FocusBox>(SourceProperty, AreaProperty, RingProperty);
        AffectsMeasure<FocusBox>(SourceProperty);
    }

    public Bitmap? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public Rect? Area { get => GetValue(AreaProperty); set => SetValue(AreaProperty, value); }
    public IBrush? Ring { get => GetValue(RingProperty); set => SetValue(RingProperty, value); }

    protected override Size MeasureOverride(Size available)
    {
        if (Source is not { } source) return default;
        double scale = Math.Min(1, Math.Min(available.Width / source.Size.Width, available.Height / source.Size.Height));
        return source.Size * scale;
    }

    Rect Shown()
    {
        if (Source is not { } source || Bounds.Width <= 0 || Bounds.Height <= 0) return default;
        var size = source.Size * Math.Min(Bounds.Width / source.Size.Width, Bounds.Height / source.Size.Height);
        return new Rect((Bounds.Width - size.Width) / 2, (Bounds.Height - size.Height) / 2, size.Width, size.Height);
    }

    Point Share(Point at)
    {
        var shown = Shown();
        return new Point(Math.Clamp((at.X - shown.X) / shown.Width, 0, 1), Math.Clamp((at.Y - shown.Y) / shown.Height, 0, 1));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Source is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        start = Share(e.GetPosition(this));
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (start is not { } from) return;
        var area = new Rect(from, Share(e.GetPosition(this))).Normalize();
        if (area.Width >= Least && area.Height >= Least) SetCurrentValue(AreaProperty, area);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (start is not { } from) return;
        start = null;
        e.Pointer.Capture(null);
        var area = new Rect(from, Share(e.GetPosition(this))).Normalize();
        SetCurrentValue(AreaProperty, area.Width >= Least && area.Height >= Least ? area : null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); start = null; }

    public override void Render(DrawingContext context)
    {
        if (Source is not { } source) return;
        var shown = Shown();
        context.DrawImage(source, new Rect(source.Size), shown);
        if (Area is not { } area) return;
        var kept = new Rect(shown.X + area.X * shown.Width, shown.Y + area.Y * shown.Height, area.Width * shown.Width, area.Height * shown.Height);
        var shade = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(shown), new RectangleGeometry(kept, 6, 6));
        context.DrawGeometry(Shade, null, shade);
        // Viền sáng mờ phía ngoài để khung nổi trên cả ảnh tối lẫn ảnh sáng.
        context.DrawRectangle(null, new Pen(Halo, 5), kept, 6, 6);
        context.DrawRectangle(null, new Pen(Ring, 2), kept, 6, 6);
    }
}
