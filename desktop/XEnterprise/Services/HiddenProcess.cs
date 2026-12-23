using System.ComponentModel;
using System.Diagnostics;

namespace XEnterprise.Services;

/// <summary>Chạy một chương trình không hiện cửa sổ và đọc hết đầu ra.</summary>
static class HiddenProcess
{
    /// <summary>Đầu ra là null khi chương trình đã thoát mà ống dẫn còn bị giữ, để không ai nhầm nó với “không in gì”.</summary>
    public static async Task<(int Code, byte[]? Output, byte[]? Error)> RunAsync(ProcessStartInfo start, int seconds)
    {
        start.UseShellExecute = false;
        start.CreateNoWindow = start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
        using var process = new Process { StartInfo = start };
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        try
        {
            process.Start();
            process.StandardInput.Close();
            var output = ReadAsync(process.StandardOutput.BaseStream, limit.Token);
            var error = ReadAsync(process.StandardError.BaseStream, limit.Token);
            await process.WaitForExitAsync(limit.Token);
            // Chương trình vừa mở (VS Code) có thể còn giữ ống dẫn sau khi tiến trình chính đã xong.
            await Task.WhenAny(Task.WhenAll(output, error), Task.Delay(2000, limit.Token));
            return (process.ExitCode, output.IsCompletedSuccessfully ? output.Result : null, error.IsCompletedSuccessfully ? error.Result : null);
        }
        catch (OperationCanceledException)
        {
            // Chỉ dừng tiến trình do chính hàm này mở.
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException) { }
            throw new TimeoutException();
        }
    }

    static async Task<byte[]> ReadAsync(Stream stream, CancellationToken cancel)
    {
        using var bytes = new MemoryStream();
        await stream.CopyToAsync(bytes, cancel);
        return bytes.ToArray();
    }
}
