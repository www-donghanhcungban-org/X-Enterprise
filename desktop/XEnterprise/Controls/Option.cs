using Avalonia;
using Avalonia.Controls;

namespace XEnterprise.Controls;

/// <summary>Dòng tuỳ chọn: tên và chú thích bên trái, ô điều khiển bên phải. Tên cho trình đọc màn hình đặt trên chính ô điều khiển.</summary>
public sealed class Option : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<Option, string?>(nameof(Title));
    public static readonly StyledProperty<string?> NoteProperty = AvaloniaProperty.Register<Option, string?>(nameof(Note));

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Note { get => GetValue(NoteProperty); set => SetValue(NoteProperty, value); }
}
