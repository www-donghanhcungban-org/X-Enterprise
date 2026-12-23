using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace XEnterprise.Typing;

/// <summary>Ô một dòng tự bỏ mọi thứ sau chỗ xuống dòng, nên nối các dòng lại trước khi chèn.</summary>
static class OneLinePaste
{
    public static void Attach(params TextBox[] boxes)
    {
        foreach (var box in boxes) box.PastingFromClipboard += OnPaste;
    }

    static async void OnPaste(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBox box || TopLevel.GetTopLevel(box)?.Clipboard is not { } clipboard) return;
        e.Handled = true;
        try { if (await clipboard.TryGetTextAsync() is { Length: > 0 } text) box.SelectedText = text.ReplaceLineEndings(" "); }
        // Ứng dụng khác đang giữ clipboard; người dùng dán lại là được.
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or TimeoutException) { }
    }
}
