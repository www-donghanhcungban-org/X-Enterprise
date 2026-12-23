using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace XEnterprise.Controls;

/// <summary>Dãy tab chia đều bề ngang: đủ chỗ thì rộng tối đa, mở nhiều thì cùng co lại như trình duyệt web.</summary>
public sealed class TabPanel : Panel
{
    const double Widest = 210, CurrentNarrowest = 132, Narrowest = 36;

    /// <summary>Tab đang xem luôn đủ rộng để đọc tên và bấm nút đóng.</summary>
    public static readonly StyledProperty<object?> CurrentProperty = AvaloniaProperty.Register<TabPanel, object?>(nameof(Current));
    public object? Current { get => GetValue(CurrentProperty); set => SetValue(CurrentProperty, value); }

    static TabPanel() => AffectsMeasure<TabPanel>(CurrentProperty);

    double[] Widths(double available)
    {
        double even = double.IsInfinity(available) ? Widest : Math.Min(Widest, available / Math.Max(1, Children.Count));
        double current = Math.Max(even, Math.Min(CurrentNarrowest, available));
        double other = Children.Count < 2 || double.IsInfinity(available) ? even
            : Math.Clamp((available - current) / (Children.Count - 1), Math.Min(Narrowest, even), even);
        return [.. Children.Select(child => child.DataContext == Current ? current : other)];
    }

    protected override Size MeasureOverride(Size available)
    {
        double[] widths = Widths(available.Width);
        double height = 0;
        for (int i = 0; i < widths.Length; i++)
        {
            Children[i].Measure(new Size(widths[i], available.Height));
            height = Math.Max(height, Children[i].DesiredSize.Height);
        }
        return new Size(Math.Min(widths.Sum(), available.Width), height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double[] widths = Widths(final.Width);
        double x = 0;
        for (int i = 0; i < widths.Length; i++)
        {
            Children[i].Arrange(new Rect(x, 0, widths[i], final.Height));
            x += widths[i];
        }
        return final;
    }
}

/// <summary>Phần tử đầu co giãn, các phần tử sau bám ngay cạnh nó và luôn còn chỗ (nút “+” sau tab cuối).</summary>
public sealed class TrailingPanel : Panel
{
    protected override Size MeasureOverride(Size available)
    {
        double rest = 0, height = 0;
        foreach (var child in Children.Skip(1))
        {
            child.Measure(available);
            rest += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        if (Children.Count == 0) return default;
        Children[0].Measure(new Size(Math.Max(0, available.Width - rest), available.Height));
        return new Size(Children[0].DesiredSize.Width + rest, Math.Max(height, Children[0].DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        double x = 0;
        foreach (var child in Children)
        {
            child.Arrange(new Rect(x, 0, child.DesiredSize.Width, final.Height));
            x += child.DesiredSize.Width;
        }
        return final;
    }
}

/// <summary>Đường dẫn dài thì bỏ bớt các cấp đầu; thư mục đang mở ở cuối luôn thấy được.</summary>
public sealed class CrumbPanel : Panel
{
    int first;

    /// <summary>Số cấp đầu đang bị bỏ bớt, để trang mời xem chúng ở nút “…”.</summary>
    public static readonly StyledProperty<int> HiddenProperty = AvaloniaProperty.Register<CrumbPanel, int>(nameof(Hidden));
    public int Hidden { get => GetValue(HiddenProperty); set => SetValue(HiddenProperty, value); }

    public CrumbPanel() => ClipToBounds = true;

    protected override Size MeasureOverride(Size available)
    {
        double width = 0, height = 0;
        first = Children.Count;
        bool full = false;
        for (int i = Children.Count - 1; i >= 0; i--)
        {
            bool last = i == Children.Count - 1;
            Children[i].Measure(new Size(last ? available.Width : double.PositiveInfinity, available.Height));
            var size = Children[i].DesiredSize;
            full |= !last && width + size.Width > available.Width;
            if (full) continue;
            first = i;
            width += size.Width;
            height = Math.Max(height, size.Height);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double x = 0;
        for (int i = 0; i < Children.Count; i++)
        {
            double width = Children[i].DesiredSize.Width;
            Children[i].Arrange(new Rect(i < first ? -width - 1 : x, 0, width, final.Height));
            if (i >= first) x += width;
        }
        // Nút “…” hiện ra là đổi bố cục, nên phải chờ lượt sắp xếp này xong.
        if (first != Hidden) Dispatcher.UIThread.Post(() => SetCurrentValue(HiddenProperty, first));
        return final;
    }
}
