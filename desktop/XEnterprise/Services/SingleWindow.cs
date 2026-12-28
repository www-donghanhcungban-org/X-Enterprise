using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace XEnterprise.Services;

/// <summary>Mở ứng dụng lần nữa thì gọi cửa sổ đang có lên. Hai cửa sổ cùng ghi một tệp cài đặt sẽ ghi đè nhau.</summary>
static partial class SingleWindow
{
    /// <summary>Giữ tới khi tiến trình thoát.</summary>
    static readonly System.Collections.Concurrent.ConcurrentBag<Mutex> held = [];
    /// <summary>Dấu “đang mở”: giữ từ lúc được phép mở tới khi cửa sổ đã hiện và trả lời được.</summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Mutex> opening = new();
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(3), Longest = TimeSpan.FromSeconds(30);

    /// <summary>Mỗi thư mục dữ liệu một cửa sổ, nên bản thử với dữ liệu riêng vẫn mở được bên cạnh.</summary>
    // Giữ tiền tố IPC để bản cũ và bản mới không cùng ghi vào hồ sơ chính.
    public static string Name => "X-Explorer-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(Program.DataFolder).ToLowerInvariant())))[..16];

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int process);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int how);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(nint owner, string message, string title, uint flags);

    internal static void ReportDenied() => MessageBox(0,
        "Windows từ chối quyền liên lạc giữa các cửa sổ. X-Enterprise đã dừng lần mở này để bảo vệ cài đặt. " +
        "Hãy kiểm tra cửa sổ đang mở và chạy ứng dụng bằng cùng tài khoản, cùng mức quyền.",
        "X-Enterprise", 0x30);

    /// <summary>
    /// True khi cửa sổ đang có đã nhận lời. Không ai trả lời thì cứ mở cửa sổ mới, không để người dùng bấm mà không thấy gì.
    /// Cửa sổ mới đó giữ tên luôn, vì tiến trình cũ có thể chỉ đang chờ chép xong rồi thoát.
    /// </summary>
    public static bool Hand(string name, string page) => Hand(name, page, Answered);

    internal static bool Hand(string name, string page, Func<string, string, TimeSpan, bool> ask)
    {
        Mutex? mutex = null, mark = null;
        try
        {
            mutex = new Mutex(false, @"Local\" + name, out bool first);
            if (!first && ask(name, page, Patience)) return true;
            // Không ai trả lời: tiến trình cũ đang chờ chép, hoặc một cửa sổ khác còn đang khởi động.
            // Khởi động có thể lâu hơn một lượt hỏi, nên còn dấu “đang mở” thì hỏi tiếp, không mở thêm.
            long since = Environment.TickCount64;
            while (true)
            {
                mark = new Mutex(false, @"Local\" + name + "-dang-mo", out bool alone);
                // Bên chờ mà giữ dấu thì dấu còn mãi dù bên đang mở đã xong hoặc đã chết.
                if (!alone) { mark.Dispose(); mark = null; }
                // Bên kia có thể vừa mở xong và bỏ dấu, nên giành được dấu vẫn hỏi nhanh một lần.
                if (!first && ask(name, page, alone ? TimeSpan.FromSeconds(1) : Patience)) return true;
                if (!alone && !first && Environment.TickCount64 - since < Longest.TotalMilliseconds) continue;
                held.Add(mutex);
                mutex = null;
                if (mark != null && opening.TryAdd(name, mark)) mark = null;
                return false;
            }
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) when (!OperatingSystem.IsWindows()) { return false; }
        finally
        {
            mark?.Dispose();
            mutex?.Dispose();
        }
    }

    /// <summary>
    /// Bỏ dấu “đang mở”. Gọi khi cửa sổ đã hiện, không phải khi bắt đầu nghe: lúc vẽ khung đầu, luồng giao diện chưa trả lời được.
    /// Không phụ thuộc ống, vì cửa sổ cũ bị treo có thể vẫn giữ ống.
    /// </summary>
    public static void Opened(string name) { if (opening.TryRemove(name, out var mark)) mark.Dispose(); }

    static bool Answered(string name, string page, TimeSpan patience)
    {
        try
        {
            using var limit = new CancellationTokenSource(patience);
            return Task.Run(() => AskAsync(name, page, limit.Token)).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException) { return false; }
        catch (UnauthorizedAccessException) when (!OperatingSystem.IsWindows()) { return false; }
    }

    /// <summary>Hỏi tới khi có trả lời hoặc hết giờ. Lời gọi có thể rơi vào ống mà cửa sổ kia vừa dùng xong và đang đóng.</summary>
    static async Task<bool> AskAsync(string name, string page, CancellationToken limit)
    {
        while (true)
        {
            try { if (await AskOnceAsync(name, page, limit)) return true; }
            catch (IOException) { }
            await Task.Delay(20, limit);
        }
    }

    static async Task<bool> AskOnceAsync(string name, string page, CancellationToken limit)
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
                // Luồng giao diện dừng rồi thì phần sau await không chạy nữa; ống phải đóng ngay khi huỷ.
                using var cut = stop.Register(pipe.Dispose);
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
            catch (ObjectDisposedException) when (stop.IsCancellationRequested) { }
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
