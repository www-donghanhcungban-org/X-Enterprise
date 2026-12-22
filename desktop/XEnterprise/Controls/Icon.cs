using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace XEnterprise.Controls;

/// <summary>Hình nét trên lưới 20×20, theo màu chữ của nơi đặt nó.</summary>
public sealed class Icon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));
    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<Icon, double>(nameof(Size), 18);
    public static readonly StyledProperty<double> WeightProperty =
        AvaloniaProperty.Register<Icon, double>(nameof(Weight), 1.6);
    public static readonly StyledProperty<bool> FilledProperty =
        AvaloniaProperty.Register<Icon, bool>(nameof(Filled));

    static Icon()
    {
        AffectsRender<Icon>(DataProperty, SizeProperty, WeightProperty, FilledProperty, TextElement.ForegroundProperty);
        AffectsMeasure<Icon>(SizeProperty);
    }

    public Geometry? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public double Weight { get => GetValue(WeightProperty); set => SetValue(WeightProperty, value); }
    public bool Filled { get => GetValue(FilledProperty); set => SetValue(FilledProperty, value); }

    protected override Size MeasureOverride(Size available) => new(Size, Size);

    public override void Render(DrawingContext context)
    {
        if (Data is not { } data || TextElement.GetForeground(this) is not { } brush) return;
        double scale = Size / 20;
        using var _ = context.PushTransform(Matrix.CreateScale(scale, scale) *
            Matrix.CreateTranslation((Bounds.Width - Size) / 2, (Bounds.Height - Size) / 2));
        context.DrawGeometry(Filled ? brush : null,
            new Pen(brush, Weight / scale, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), data);
    }
}
