using Avalonia.Media.Imaging;

namespace XEnterprise.Services;

/// <summary>
/// Kho ảnh thu nhỏ của lưới. Nhớ những ảnh vừa dùng để cuộn ngược lại không phải đọc lại ổ đĩa,
/// và chỉ bỏ ảnh không còn ô nào đang hiện. Chỉ dùng trên luồng giao diện.
/// </summary>
public sealed class ThumbShelf(Func<FileItem, CancellationToken, Task<Bitmap?>> read)
{
    /// <summary>Cuộn nhanh qua hàng trăm tệp thì chỉ đọc những tệp dừng lại.</summary>
    static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(60);

    sealed class Entry(FileItem item, Bitmap? picture)
    {
        public FileItem Item => item;
        public Bitmap? Picture => picture;
        public int Uses { get; set; }
    }

    // Dùng gần nhất đứng cuối. FileItem gồm cả kích thước và giờ sửa, nên tệp đổi là thành mục khác.
    readonly LinkedList<Entry> order = new();
    readonly Dictionary<FileItem, LinkedListNode<Entry>> known = [];

    /// <summary>Số ảnh nhớ nhiều nhất. Mỗi ảnh tối đa 256 KB, nên 240 ảnh là khoảng 60 MB.</summary>
    public int Most { get; set { field = value; Trim(); } }
    internal int Count => known.Count;

    /// <summary>Lấy ngay ảnh đã có. Picture là null khi biết chắc tệp này không có ảnh.</summary>
    public bool TryTake(FileItem item, out Bitmap? picture)
    {
        picture = null;
        if (!known.TryGetValue(item, out var node)) return false;
        order.Remove(node);
        order.AddLast(node);
        node.Value.Uses++;
        picture = node.Value.Picture;
        return true;
    }

    /// <summary>Lấy ảnh, đọc nếu chưa có. Mỗi lần lấy được đều phải trả lại bằng <see cref="Return"/>.</summary>
    public async Task<Bitmap?> TakeAsync(FileItem item, CancellationToken cancel)
    {
        await Task.Delay(Pause, cancel);
        if (TryTake(item, out var ready)) return ready;
        Bitmap? made;
        try { made = await read(item, cancel); }
        // Tệp lạ có thể làm bộ đọc lỗi theo cách không lường trước; lưới chỉ cần hiện biểu tượng thay ảnh.
        catch (Exception ex) when (ex is not OperationCanceledException) { made = null; }
        if (cancel.IsCancellationRequested) { made?.Dispose(); cancel.ThrowIfCancellationRequested(); }
        // Một ô khác vừa đọc xong đúng tệp này.
        if (TryTake(item, out var other)) { made?.Dispose(); return other; }
        known[item] = order.AddLast(new Entry(item, made) { Uses = 1 });
        Trim();
        return made;
    }

    public void Return(FileItem item)
    {
        if (!known.TryGetValue(item, out var node)) return;
        node.Value.Uses--;
        Trim();
    }

    void Trim()
    {
        for (var node = order.First; node is not null && known.Count > Most;)
        {
            var next = node.Next;
            if (node.Value.Uses <= 0)
            {
                order.Remove(node);
                known.Remove(node.Value.Item);
                node.Value.Picture?.Dispose();
            }
            node = next;
        }
    }
}
