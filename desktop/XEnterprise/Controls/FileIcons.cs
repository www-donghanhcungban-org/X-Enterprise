using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using XEnterprise.Services;

namespace XEnterprise.Controls;

/// <summary>Chọn hình nét theo loại tệp, lấy từ Tokens.axaml.</summary>
public static class FileIcons
{
    public static IValueConverter Shape { get; } = new FuncValueConverter<FileKind, Geometry?>(kind =>
        Application.Current!.TryGetResource(kind switch
        {
            FileKind.Folder => "IconFolder",
            FileKind.Drive => "IconDrive",
            FileKind.Document => "IconDocument",
            FileKind.Sheet => "IconSheet",
            FileKind.Image => "IconImage",
            FileKind.Media => "IconMedia",
            FileKind.Cad => "IconCad",
            FileKind.Archive => "IconArchive",
            FileKind.Code => "IconCode",
            _ => "IconFile",
        }, null, out var shape) ? shape as Geometry : null);

    /// <summary>Tệp ẩn mờ hơn nhưng vẫn đọc được.</summary>
    public static IValueConverter Faded { get; } = new FuncValueConverter<bool, double>(hidden => hidden ? 0.72 : 1);
}
