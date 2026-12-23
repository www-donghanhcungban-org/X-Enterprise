using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;

namespace XEnterprise.Services;

/// <summary>Chạy một chương trình không hiện cửa sổ và đọc hết đầu ra.</summary>
static class HiddenProcess
{
    /// <summary>Đầu ra là null khi chương trình đã thoát mà ống dẫn còn bị giữ, để không ai nhầm nó với “không in gì”.</summary>
    public static async Task<(int Code, byte[]? Output, byte[]? Error)> RunAsync(ProcessStartInfo start, int seconds)
    {
        using var process = Hidden(start);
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

    /// <summary>
    /// Chờ tới khi chương trình tự thoát, không bao giờ dừng nó. Các dòng đã in vẫn trả về khi tiến trình con còn giữ ống dẫn.
    /// Ống dẫn vẫn được đọc sau đó, để tiến trình con in tiếp không bị nghẽn.
    /// </summary>
    public static async Task<(int Code, string[] Output, string[] Error)> FinishAsync(ProcessStartInfo start)
    {
        using var process = Hidden(start);
        process.Start();
        process.StandardInput.Close();
        ConcurrentQueue<string> output = [], error = [];
        var reading = Task.WhenAll(ReadLinesAsync(process.StandardOutput, output), ReadLinesAsync(process.StandardError, error));
        await process.WaitForExitAsync();
        await Task.WhenAny(reading, Task.Delay(2000));
        return (process.ExitCode, [.. output], [.. error]);
    }

    static Process Hidden(ProcessStartInfo start)
    {
        start.UseShellExecute = false;
        start.CreateNoWindow = start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
        return new() { StartInfo = start };
    }

    static async Task ReadLinesAsync(StreamReader reader, ConcurrentQueue<string> lines)
    {
        while (await reader.ReadLineAsync() is { } line) lines.Enqueue(line);
    }

    static async Task<byte[]> ReadAsync(Stream stream, CancellationToken cancel)
    {
        using var bytes = new MemoryStream();
        await stream.CopyToAsync(bytes, cancel);
        return bytes.ToArray();
    }
}
