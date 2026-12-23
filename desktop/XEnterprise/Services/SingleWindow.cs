using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace XEnterprise.Services;

/// <summary>Mở ứng dụng lần nữa thì gọi cửa sổ đang có lên. Hai cửa sổ cùng ghi một tệp cài đặt sẽ ghi đè nhau.</summary>
static partial class SingleWindow
{
    static Mutex? held;

    /// <summary>Mỗi thư mục dữ liệu một cửa sổ, nên bản thử với dữ liệu riêng vẫn mở được bên cạnh.</summary>
    public static string Name => "X-Explorer-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(Storage.DefaultFolder).ToLowerInvariant())))[..16];

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int process);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int how);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);

    /// <summary>True khi cửa sổ đang có đã nhận lời. Không ai trả lời thì cứ mở cửa sổ mới, không để người dùng bấm mà không thấy gì.</summary>
    public static bool Hand(string name, string page)
    {
        try
        {
            var mutex = new Mutex(false, @"Local\" + name, out bool first);
            if (first) { held = mutex; return false; }
            mutex.Dispose();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            return Task.Run(() => AskAsync(name, page, limit.Token)).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException) { return false; }
    }

    static async Task<bool> AskAsync(string name, string page, CancellationToken limit)
    {
        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(limit);
        // Windows chỉ cho chương trình người dùng vừa mở được đưa cửa sổ lên trước, nên nhường quyền đó.
        if (OperatingSystem.IsWindows()) AllowSetForegroundWindow(-1);
        await pipe.WriteAsync(Encoding.UTF8.GetBytes(page + "\n"), limit);
        return await pipe.ReadAsync(new byte[1], limit) == 1;
    }

    public static async Task ListenAsync(string name, Action<string> show, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
            try
            {
                await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(TimeSpan.FromSeconds(3));
                byte[] said = new byte[32];
                int read = await pipe.ReadAsync(said, limit.Token);
                if (read == 0) continue;
                show(Encoding.UTF8.GetString(said, 0, read).Trim());
                await pipe.WriteAsync(new byte[] { 1 }, limit.Token);
                // Chờ bên kia đọc xong rồi mới đóng.
                read = await pipe.ReadAsync(said, limit.Token);
            }
            catch (OperationCanceledException) { }
            // Bên gọi bỏ ngang, hoặc một cửa sổ khác đang giữ tên này. Nghỉ một nhịp để không quay vòng vô ích.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(1000, CancellationToken.None); }
    }

    /// <summary>Đưa cửa sổ lên trước. Đang thu nhỏ thì trả về đúng cỡ cũ, kể cả khi trước đó đang phóng to.</summary>
    public static void Raise(Avalonia.Controls.Window window)
    {
        if (OperatingSystem.IsWindows() && window.TryGetPlatformHandle() is { Handle: var handle } && IsIconic(handle)) ShowWindow(handle, 9);
        window.Activate();
    }
}
