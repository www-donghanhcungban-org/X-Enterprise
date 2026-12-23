using Avalonia;
using Avalonia.Controls;

namespace XEnterprise.Controls;

/// <summary>
/// ListBox đổi qua lại được giữa lưới và danh sách. ListBox của Avalonia giữ mãi các dòng của kiểu hiển thị cũ,
/// nên mỗi lần đổi lại rò thêm một màn hình ô, kèm ảnh trong đó.
/// </summary>
public sealed class FileList : ListBox
{
    protected override Type StyleKeyOverride => typeof(ListBox);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == ItemsPanelProperty) LogicalChildren.Clear();
        base.OnPropertyChanged(change);
    }
}
