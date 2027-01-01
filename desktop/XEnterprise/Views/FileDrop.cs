using Avalonia.Input;
using Avalonia.Platform.Storage;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

/// <summary>Quy tắc kéo thả dùng chung cho danh sách tệp, thanh bên và tab.</summary>
static class FileDrop
{
    public static string[] Paths(IDataTransfer data) =>
        [.. (data.TryGetFiles() ?? []).Select(file => file.TryGetLocalPath()).OfType<string>()];

    static bool? Moves(DragEventArgs e, string folder)
    {
        var moves = FileText.DropMoves(Paths(e.DataTransfer), folder,
            e.KeyModifiers.HasFlag(KeyModifiers.Control), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        // Nguồn chỉ cho chép (ví dụ tệp trong email) thì chép.
        return moves == true && !e.DragEffects.HasFlag(DragDropEffects.Move) ? false : moves;
    }

    /// <summary>Cho con trỏ biết thả ở đây sẽ chuyển hay chép. False khi không thả được.</summary>
    public static bool Over(DragEventArgs e, string folder)
    {
        var moves = Moves(e, folder);
        e.DragEffects = moves switch { true => DragDropEffects.Move, false => DragDropEffects.Copy, null => DragDropEffects.None };
        e.Handled = true;
        return moves is not null;
    }

    public static void Drop(DragEventArgs e, string folder, FilesViewModel files)
    {
        if (files.VaultOnly) { e.DragEffects = DragDropEffects.None; e.Handled = true; return; }
        string[] paths = Paths(e.DataTransfer);
        var moves = Moves(e, folder);
        // Windows Explorer xoá nguồn khi thấy kết quả Move. Ứng dụng này đã tự chuyển, nên luôn báo Copy.
        e.DragEffects = moves is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
        if (moves is { } move) _ = files.TransferAsync(paths, folder, move);
    }
}
