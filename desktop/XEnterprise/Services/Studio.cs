using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace XEnterprise.Services;

/// <param name="Id">Mã gửi cho bộ máy. Giọng nhân bản có mã không dấu.</param>
/// <param name="Owner">Tên chủ giọng, hoặc tên của giọng có sẵn. Hai giọng nhân bản có thể cùng tên này.</param>
public sealed record VoiceInfo(string Id, string Owner, string About, bool Cloned)
{
    /// <summary>Tên cho người đọc, không trùng nhau trong danh sách.</summary>
    public string Name { get; init; } = Owner;
    /// <summary>Dòng phụ dưới ô chọn giọng. Ô đó cắt tên dài, nên mã phân biệt phải có ở đây nữa.</summary>
    public string Detail => Name == Owner ? About : About + " · " + Id;
    // Ô chọn giọng tìm theo chữ gõ dựa vào tên này.
    public override string ToString() => Name;
}

public sealed record Lesson(string Path, string Title, string Lang, string Kind)
{
    public override string ToString() => Title;
}

/// <summary>Một từ trong từ điển phát âm.</summary>
/// <param name="Own">Do người dùng thêm. Các từ còn lại đi kèm ứng dụng.</param>
public sealed record WordInfo(string Word, string Say, bool Own);

/// <summary>Lỗi của bộ máy giọng và video, đã viết thành câu cho người dùng.</summary>
public sealed class StudioProblem(string message) : Exception(message);

internal sealed class ExportArguments(IEnumerable<string> arguments, string output) : List<string>(arguments)
{
    public string Stage { get; } = Path.Combine(Path.GetDirectoryName(output)!, ".xe-export-" + Guid.NewGuid().ToString("N"));
}

/// <summary>Bộ máy giọng, video và tra hồ sơ của dự án, chạy ở nền và trả từng dòng JSON.</summary>
public interface IStudio
{
    /// <param name="tool">Tên mô-đun trong launcher: voice, tutorial hoặc records.</param>
    IAsyncEnumerable<JsonElement> RunAsync(string tool, IReadOnlyList<string> arguments, string? input, CancellationToken cancel);
    /// <summary>Phát âm thanh ngay trong ứng dụng. False khi Windows không phát được. Chỉ gọi từ luồng giao diện:
    /// bộ phát của Windows cần luồng STA và chỉ nhận lệnh dừng từ đúng luồng đã mở tệp.</summary>
    bool Play(string path);
    /// <summary>Tệp vừa mở còn đang phát, chưa hết bài.</summary>
    bool IsPlaying { get; }
    void StopPlaying();
}

public sealed partial class LocalStudio : IStudio
{
    const string Prefix = "xe-studio-";

    /// <summary>Ứng dụng nằm trong bản làm việc của X-Enterprise, nên đi ngược lên là gặp bộ máy.</summary>
    internal static readonly string? Root = FindRoot(AppContext.BaseDirectory);
    internal static bool HasPython => Root is not null && File.Exists(Path.Combine(Root, ".venv", "Scripts", "python.exe"));

    /// <summary>Nơi chạy các mô-đun launcher. Bài kiểm đổi chỗ này để chạy mô-đun giả bằng Python thật.</summary>
    internal string? Home { get; init; } = Root;
    /// <summary>Chạy giữa lúc mở tiến trình và lúc gán nó vào nhóm. Bài kiểm chờ ở đây để thử lúc máy chậm.</summary>
    internal Action? BeforeGrouping { get; init; }

    // python.exe của .venv chỉ mở tiếp Python thật, và mở trước khi ứng dụng kịp gán nhóm. Nên mở thẳng Python thật, nói cho nó biết
    // .venv qua biến này như multiprocessing của Python vẫn làm, rồi giữ nó ở cổng tới khi đã vào nhóm. Ống đóng khi cổng chưa mở thì nó tự thoát.
    const string Venv = "__PYVENV_LAUNCHER__";
    const string Gate = "import os, runpy, sys; os.read(0, 1) or sys.exit(); runpy.run_module(sys.argv.pop(1), run_name='__main__', alter_sys=True)";

    /// <summary>Python thật mà .venv dựa vào, null khi .venv thiếu hoặc hỏng.</summary>
    static string? RealPython(string venv)
    {
        try
        {
            return File.ReadLines(Path.Combine(venv, "pyvenv.cfg")).Select(line => line.Split('=', 2, StringSplitOptions.TrimEntries))
                .Where(pair => pair is ["home", { Length: > 0 }]).Select(pair => Path.Combine(pair[1], "python.exe")).FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static string? FindRoot(string start)
    {
        for (var folder = new DirectoryInfo(start); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "launcher", "voice.py"))) return folder.FullName;
        return null;
    }

    public async IAsyncEnumerable<JsonElement> RunAsync(string tool, IReadOnlyList<string> arguments, string? input,
        [EnumeratorCancellation] CancellationToken cancel)
    {
        if (Root is null) throw new StudioProblem("Không thấy bộ máy giọng và video. Mở X-Enterprise từ thư mục X-Enterprise.");
        string venv = Path.Combine(Root, ".venv");
        if (!HasPython || RealPython(venv) is not { } python) throw new StudioProblem("Dự án chưa có môi trường Python ở " + venv + ".");
        // Thư mục tạm riêng cho mỗi lượt: dừng giữa chừng thì xoá được trọn vẹn phần dở dang.
        string scratch;
        try { scratch = Directory.CreateTempSubdirectory(Prefix).FullName; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new StudioProblem("Không tạo được thư mục tạm: " + ex.Message); }
        Scratches[scratch] = 0;
        _ = Task.Run(Sweep, CancellationToken.None);
        var start = new ProcessStartInfo(python)
        {
            WorkingDirectory = Home, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in new[] { "-X", "utf8", "-c", Gate, "launcher." + tool, "--json" }.Concat(arguments)) start.ArgumentList.Add(argument);
        start.Environment["TEMP"] = start.Environment["TMP"] = scratch;
        start.Environment.Remove("XE_EXPORT_STAGE");
        if (arguments is ExportArguments export) start.Environment["XE_EXPORT_STAGE"] = Path.GetFileName(export.Stage);
        // Cùng ổ với MP4 để chuyển nguyên thư mục khi đã kiểm xong. Chỉ dọn vùng của lượt này.
        string? film = null;
        if (tool == "tutorial" && (arguments switch
        {
            ["bloodshot", var path] => path,
            ["build", ..] when arguments.Contains("--bloodshot") => arguments.SkipWhile(a => a != "--out").Skip(1).FirstOrDefault(),
            _ => null,
        }) is { } video)
        {
            film = Path.Combine(Path.GetDirectoryName(video)!, ".xe-film-" + Guid.NewGuid().ToString("N"));
            start.Environment["XE_FILM_TEMP"] = film;
            Scratches[film] = 0;
        }
        start.Environment[Venv] = Path.Combine(venv, "Scripts", "python.exe");
        using var process = new Process { StartInfo = start };
        using var job = new ProcessJob();
        void Kill()
        {
            try
            {
                // Người dùng dừng thì cả những chương trình bộ máy đã mở cũng dừng, dù chính nó vừa thoát.
                if (cancel.IsCancellationRequested && job.Terminate()) return;
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            // Tiến trình chưa kịp chạy hoặc vừa tự thoát.
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
        }
        // Dừng ngay trong lệnh hủy: lúc đóng ứng dụng, phần finally bên dưới không còn cơ hội chạy.
        using var stop = cancel.Register(Kill);
        try
        {
            try { process.Start(); BeforeGrouping?.Invoke(); job.Add(process); }
            catch (System.ComponentModel.Win32Exception ex) { throw new StudioProblem("Chưa chạy được Python của dự án: " + ex.Message); }
            string lastError = "";
            process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) lastError = e.Data; };
            process.BeginErrorReadLine();
            // Dừng trước lúc này thì bộ máy chưa chạy gì. Dừng sau lúc này thì mọi thứ nó mở đều đã nằm trong nhóm.
            cancel.ThrowIfCancellationRequested();
            try
            {
                // Một lần ghi: đóng ứng dụng ngay sau đó thì bộ máy vẫn có đủ văn bản, không chỉ byte mở cổng.
                await process.StandardInput.WriteAsync(("\n" + input).AsMemory(), cancel);
                process.StandardInput.Close();
            }
            // Bộ máy thoát trước khi nhận hết văn bản. Lý do nằm ở những dòng nó đã kịp in, đọc ở dưới.
            catch (IOException) { }
            while (await process.StandardOutput.ReadLineAsync(cancel) is { } line)
            {
                JsonElement found;
                try { found = JsonDocument.Parse(line).RootElement; }
                catch (JsonException) { continue; }
                // Thư viện bên trong có thể tự in một số hay một chữ, vẫn là JSON hợp lệ.
                if (found.ValueKind != JsonValueKind.Object) continue;
                if (found.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
                    throw new StudioProblem(error.GetString()!);
                yield return found;
            }
            await process.WaitForExitAsync(cancel);
            if (process.ExitCode != 0) throw new StudioProblem("Bộ máy dừng đột ngột. " + lastError);
        }
        finally
        {
            Kill();
            _ = Task.Run(() => Remove(scratch), CancellationToken.None);
            if (film is not null) _ = Task.Run(() => Remove(film), CancellationToken.None);
        }
    }

    /// <summary>Xoá thư mục tạm. Tiến trình dùng GPU nhả tệp chậm vài giây sau khi bị dừng, nên phải thử lại.</summary>
    static void Remove(string scratch, int attempts = 60)
    {
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            try { Directory.Delete(scratch, recursive: true); }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(250); continue; }
            Scratches.TryRemove(scratch, out _);
            return;
        }
    }

    internal static readonly ConcurrentDictionary<string, byte> Scratches = new();

    static LocalStudio() => AppDomain.CurrentDomain.ProcessExit += (_, _) => RemoveAll();

    /// <summary>Ứng dụng đóng khi việc đang chạy thì không còn ai dọn. Bộ máy có thể đã ghi câu hỏi vào thư mục tạm, nên xoá trước khi thoát.</summary>
    internal static void RemoveAll()
    {
        foreach (string scratch in Scratches.Keys) Remove(scratch, attempts: 8);
    }

    static int swept;

    /// <summary>Dọn thư mục còn sót từ lần ứng dụng bị tắt đột ngột. Chừa một ngày cho cửa sổ khác đang dùng.</summary>
    static void Sweep()
    {
        if (Interlocked.Exchange(ref swept, 1) == 1) return;
        try
        {
            foreach (var old in new DirectoryInfo(Path.GetTempPath()).EnumerateDirectories(Prefix + "*").Where(d => d.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1)))
                Remove(old.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public bool Play(string path)
    {
        if (!OperatingSystem.IsWindows() || path.Contains('"')) return false;
        StopPlaying();
        return mciSendString("open \"" + path + "\" type mpegvideo alias xe", 0, 0, 0) == 0 && mciSendString("play xe", 0, 0, 0) == 0;
    }

    // Hỏi bằng số, vì câu trả lời dạng chữ của Windows đổi theo ngôn ngữ máy.
    const uint Status = 0x0814, StatusMode = 4;
    const nint StatusItem = 0x100, ModePlay = 526;

    public bool IsPlaying
    {
        get
        {
            if (!OperatingSystem.IsWindows() || mciGetDeviceID("xe") is not (> 0 and var device)) return false;
            var mode = new StatusQuestion { Item = StatusMode };
            return mciSendCommand(device, Status, StatusItem, ref mode) == 0 && mode.Answer == ModePlay;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct StatusQuestion { public nint Window, Answer; public uint Item, Track; }

    public void StopPlaying()
    {
        if (OperatingSystem.IsWindows()) _ = mciSendString("close xe", 0, 0, 0);
    }

    [LibraryImport("winmm.dll", EntryPoint = "mciSendStringW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int mciSendString(string command, nint answer, int length, nint window);

    [LibraryImport("winmm.dll", EntryPoint = "mciGetDeviceIDW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint mciGetDeviceID(string name);

    [LibraryImport("winmm.dll", EntryPoint = "mciSendCommandW")]
    private static partial uint mciSendCommand(uint device, uint message, nint flags, ref StatusQuestion question);
}
