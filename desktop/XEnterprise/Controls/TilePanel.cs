using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace XEnterprise.Controls;

/// <summary>
/// Lưới các ô bằng nhau. Chỉ dựng những ô đang thấy, nên thư mục mười nghìn tệp vẫn mở và cuộn ngay.
/// Vị trí mỗi ô tính thẳng từ số thứ tự, nên không phải ước lượng chiều cao như danh sách của Avalonia.
/// </summary>
public sealed class TilePanel : VirtualizingPanel
{
    public const double Narrowest = 148, Tall = 173, NameTop = 104;

    readonly Dictionary<int, Control> shown = [];
    readonly Stack<Control> spare = new();
    Rect view;
    int columns = 1;

    public TilePanel() => EffectiveViewportChanged += (_, change) =>
    {
        var before = Wanted();
        view = change.EffectiveViewport;
        if (Wanted() != before) InvalidateMeasure();
    };

    /// <summary>Số ô đang được dựng, kể cả ô cất đi để dùng lại.</summary>
    internal int Built => shown.Count + spare.Count;
    internal int Columns => columns;

    int Rows => (Items.Count + columns - 1) / columns;

    /// <summary>Các ô cần có: phần đang thấy, thêm một hàng ở mỗi phía để cuộn không lộ chỗ trống.</summary>
    (int First, int End) Wanted()
    {
        int top = (int)Math.Floor(Math.Clamp(view.Top / Tall, 0, Rows)) - 1, bottom = (int)Math.Ceiling(Math.Clamp(view.Bottom / Tall, 0, Rows)) + 1;
        return (Math.Max(0, top) * columns, Math.Min(Items.Count, bottom * columns));
    }

    Rect Cell(int index, double width) => new(index % columns * width, index / columns * Tall, width, Tall);

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? Math.Max(view.Width, Narrowest) : available.Width;
        columns = Math.Max(1, (int)(width / Narrowest));
        var (first, end) = Wanted();
        foreach (int index in shown.Keys.Where(index => index < first || index >= end).ToArray())
            // Ô đang giữ bàn phím thì để nguyên, nếu không cuộn chuột xong là phím mũi tên mất tác dụng.
            if (!shown[index].IsKeyboardFocusWithin || index >= Items.Count) Store(index);
        for (int index = first; index < end; index++)
            if (!shown.ContainsKey(index)) shown[index] = Build(index);
        var cell = new Size(width / columns, Tall);
        foreach (var tile in shown.Values) tile.Measure(cell);
        return new Size(width, Rows * Tall);
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (var (index, tile) in shown) tile.Arrange(Cell(index, final.Width / columns));
        return final;
    }

    Control Build(int index)
    {
        var (item, maker) = (Items[index], ItemContainerGenerator!);
        // Danh sách này chỉ chứa dữ liệu, nên ô nào cũng cần khung và khung nào cũng dùng lại được.
        maker.NeedsContainer(item, index, out object? key);
        bool again = spare.TryPop(out var tile);
        tile ??= maker.CreateContainer(item, index, key);
        if (again) tile.SetCurrentValue(IsVisibleProperty, true);
        maker.PrepareItemContainer(tile, item, index);
        if (!again) AddInternalChild(tile);
        maker.ItemContainerPrepared(tile, item, index);
        return tile;
    }

    void Store(int index)
    {
        if (!shown.Remove(index, out var tile)) return;
        ItemContainerGenerator!.ClearItemContainer(tile);
        tile.SetCurrentValue(IsVisibleProperty, false);
        spare.Push(tile);
    }

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        base.OnItemsChanged(items, e);
        foreach (int index in shown.Keys.ToArray()) Store(index);
        InvalidateMeasure();
    }

    protected override Control? ContainerFromIndex(int index) => shown.GetValueOrDefault(index);

    protected override int IndexFromContainer(Control container)
    {
        foreach (var (index, tile) in shown) if (tile == container) return index;
        return -1;
    }

    protected override IEnumerable<Control> GetRealizedContainers() => shown.Values;

    protected override Control? ScrollIntoView(int index)
    {
        if (index < 0 || index >= Items.Count || !IsEffectivelyVisible) return null;
        // Danh sách vừa đổi thì chiều cao còn là của danh sách cũ; tính lại trước khi cuộn.
        UpdateLayout();
        this.BringIntoView(Cell(index, Bounds.Width / columns));
        UpdateLayout();
        return ContainerFromIndex(index);
    }

    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        int at = from is Control tile ? IndexFromContainer(tile) : -1;
        return Items.Count == 0 ? null : ScrollIntoView(Next(direction, at));
    }

    /// <summary>Số thứ tự của ô đứng theo hướng đó, tính từ ô at. At là -1 khi chưa có ô nào.</summary>
    internal int Next(NavigationDirection direction, int at)
    {
        int count = Items.Count, page = Math.Max(1, (int)(view.Height / Tall)) * columns;
        return direction switch
        {
            NavigationDirection.First => 0,
            NavigationDirection.Last => count - 1,
            _ when at < 0 => 0,
            NavigationDirection.Next or NavigationDirection.Right => Math.Min(at + 1, count - 1),
            NavigationDirection.Previous or NavigationDirection.Left => Math.Max(at - 1, 0),
            NavigationDirection.Up => at < columns ? at : at - columns,
            NavigationDirection.PageUp => at - page < 0 ? at % columns : at - page,
            NavigationDirection.Down => Below(at, columns),
            NavigationDirection.PageDown => Below(at, page),
            _ => at,
        };

        // Hàng cuối thường thiếu ô: xuống tới đó thì vào ô cuối cùng thay vì đứng yên.
        int Below(int start, int step)
        {
            int to = start + step;
            if (to < count) return to;
            int last = (count - 1) / columns * columns + start % columns;
            return start / columns == (count - 1) / columns ? start : Math.Min(last, count - 1);
        }
    }
}
