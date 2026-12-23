using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using XEnterprise.Services;

namespace XEnterprise.Controls;

/// <summary>Ảnh thu nhỏ của một tệp trong lưới. Chưa có ảnh, hoặc tệp không có ảnh, thì vẽ biểu tượng theo loại.</summary>
public sealed class Thumb : Control
{
    const double IconSize = 52;

    public static readonly StyledProperty<FileItem?> ItemProperty = AvaloniaProperty.Register<Thumb, FileItem?>(nameof(Item));
    public static readonly StyledProperty<ThumbShelf?> ShelfProperty = AvaloniaProperty.Register<Thumb, ThumbShelf?>(nameof(Shelf));
    public static readonly StyledProperty<IBrush?> EdgeProperty = AvaloniaProperty.Register<Thumb, IBrush?>(nameof(Edge));

    static Thumb()
    {
        AffectsRender<Thumb>(EdgeProperty, TextElement.ForegroundProperty);
        ItemProperty.Changed.AddClassHandler<Thumb>((thumb, _) => thumb.Load());
        ShelfProperty.Changed.AddClassHandler<Thumb>((thumb, _) => thumb.Load());
    }

    public Thumb() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);

    public FileItem? Item { get => GetValue(ItemProperty); set => SetValue(ItemProperty, value); }
    public ThumbShelf? Shelf { get => GetValue(ShelfProperty); set => SetValue(ShelfProperty, value); }
    /// <summary>Viền quanh ảnh, để bản vẽ nền trắng không lẫn vào nền sáng.</summary>
    public IBrush? Edge { get => GetValue(EdgeProperty); set => SetValue(EdgeProperty, value); }

    internal Bitmap? Picture { get; private set; }
    /// <summary>Đã biết chắc tệp này có ảnh hay không.</summary>
    internal bool IsReady => held is not null;

    CancellationTokenSource? waiting;
    /// <summary>Ảnh đang giữ của kho nào, tệp nào. Phải trả đúng chỗ đó dù Item đã đổi.</summary>
    (ThumbShelf Shelf, FileItem Item)? held;
    bool attached;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        attached = true;
        Load();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        attached = false;
        Load();
    }

    void Load()
    {
        waiting?.Cancel();
        waiting = null;
        Picture = null;
        if (held is var (from, old)) { held = null; from.Return(old); }
        InvalidateVisual();
        if (!attached || Item is not { IsFolder: false } item || Shelf is not { } shelf) return;
        if (shelf.TryTake(item, out var ready)) Hold(shelf, item, ready);
        else _ = WaitAsync(shelf, item, waiting = new CancellationTokenSource());
    }

    async Task WaitAsync(ThumbShelf shelf, FileItem item, CancellationTokenSource mine)
    {
        try
        {
            var made = await shelf.TakeAsync(item, mine.Token);
            if (mine == waiting) Hold(shelf, item, made);
            else shelf.Return(item);
        }
        catch (OperationCanceledException) { }
    }

    void Hold(ThumbShelf shelf, FileItem item, Bitmap? picture)
    {
        held = (shelf, item);
        Picture = picture;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var room = new Rect(Bounds.Size);
        if (Picture is { } picture)
        {
            // Ảnh nhỏ hơn ô thì giữ nguyên cỡ, không phóng lên cho mờ.
            double fit = Math.Min(1, Math.Min(room.Width / picture.Size.Width, room.Height / picture.Size.Height));
            var place = room.CenterRect(new Rect(picture.Size * fit));
            using (context.PushClip(new RoundedRect(place, 4))) context.DrawImage(picture, new Rect(picture.Size), place);
            if (Edge is { } edge) context.DrawRectangle(null, new Pen(edge), place.Deflate(0.5), 4, 4);
            return;
        }
        if (Item is not { } item || TextElement.GetForeground(this) is not { } brush
            || FileIcons.Shape.Convert(item.Kind, typeof(Geometry), null, Vietnamese.Culture) is not Geometry shape) return;
        double scale = IconSize / 20;
        using var _ = context.PushTransform(Matrix.CreateScale(scale, scale) *
            Matrix.CreateTranslation((room.Width - IconSize) / 2, (room.Height - IconSize) / 2));
        context.DrawGeometry(null, new Pen(brush, 1 / scale, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), shape);
    }
}
