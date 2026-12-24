using System.Runtime.InteropServices;

namespace XEnterprise.Views;

/// <summary>
/// Chỉ một chương trình giữ được clipboard mỗi lúc, nên đọc hay ghi nó lúc nào cũng có thể bị từ chối.
/// Lỗi đó mà thoát ra khỏi hàm nhận phím thì cả ứng dụng sập.
/// </summary>
static class ClipboardGuard
{
    /// <summary>False khi clipboard đang bận và người dùng đã được báo.</summary>
    public static async Task<bool> RunAsync(Func<Task> action, Action<string>? say)
    {
        try { await action(); return true; }
        catch (Exception ex) when (ex is ExternalException or TimeoutException)
        {
            say?.Invoke("Clipboard đang bận. Thử lại.");
            return false;
        }
    }
}
