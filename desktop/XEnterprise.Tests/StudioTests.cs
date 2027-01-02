using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using XEnterprise.Controls;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using Path = System.IO.Path;

namespace XEnterprise.Tests;

/// <summary>Bộ máy giả: câu hỏi về giọng và bài trả lời ngay, còn việc dài do bài test đẩy từng dòng.</summary>
sealed class FakeStudio : IStudio
{
    public string? ExportFolder { get; private set; }
    static readonly string[] Quick = ["status", "voices", "list", "kinds", "preview", "words"];
    /// <summary>Phần trả lời cho launcher.records.</summary>
    public FakeRecords Records { get; } = new();
    public List<string> OwnWords { get; } = [];
    public string? WordsProblem { get; set; }
    public List<string> MoreVoices { get; } = [];
    public List<string> MoreLessons { get; } = [];
    public string? PreviewProblem { get; set; }
    /// <summary>Đặt vào thì khung hình thử chờ tới khi bài kiểm cho vẽ.</summary>
    public TaskCompletionSource? PreviewGate { get; set; }
    public string? StatusProblem { get; set; }
    /// <summary>Đặt vào thì lệnh hỏi trạng thái, hoặc danh sách bài, chờ tới khi bài kiểm cho trả lời.</summary>
    public TaskCompletionSource? StatusGate { get; set; }
    public TaskCompletionSource? ListGate { get; set; }
    public bool Installed { get; set; } = true;
    public string Folder { get; set; } = "";
    public List<string[]> Asked { get; } = [];
    public List<(string Tool, string[] Arguments, string? Input)> Jobs { get; } = [];
    public List<string> Played { get; } = [];
    public bool CanPlay { get; set; } = true;
    public Channel<string> Lines { get; private set; } = Channel.CreateUnbounded<string>();

    IEnumerable<string> Answer(string[] arguments) => arguments[0] switch
    {
        "status" => [JsonSerializer.Serialize(new { installed = Installed, device = "gpu", reason = "GPU còn trống 6001 MiB.", folder = Folder })],
        "voices" =>
        [
            """{"id": "chi-lan", "about": "Nhân bản · Nguyễn Lan", "cloned": true}""",
            """{"id": "Ngọc Huyền", "about": "Nữ, miền Bắc, rõ và ấm", "cloned": false}""",
            """{"id": "Thái Sơn", "about": "Nam, miền Nam, chắc giọng", "cloned": false}""",
            .. MoreVoices,
        ],
        "list" =>
        [
            """{"path": "C:/bai/vi.json", "title": "Explorer: duyệt tệp bằng nhiều tab", "lang": "vi", "kind": "huong-dan"}""",
            """{"path": "C:/bai/meo.json", "title": "Mẹo: tìm tệp không cần dấu", "lang": "vi", "kind": "meo"}""",
            .. MoreLessons,
        ],
        "kinds" =>
        [
            """{"id": "huong-dan", "about": "Hướng dẫn từng bước: chữ bên trái, máy quay phóng tới chỗ đang nói"}""",
            """{"id": "gioi-thieu", "about": "Giới thiệu: ảnh lớn ở giữa, nền mờ theo ảnh, chuyển cảnh phóng to"}""",
            """{"id": "meo", "about": "Mẹo nhanh: khung dọc 9:16, phụ đề lớn"}""",
            """{"id": "co-gi-moi", "about": "Có gì mới: từng ý hiện ra theo lời đọc"}""",
            """{"id": "so-sanh", "about": "Trước và sau: thanh trượt giữa hai ảnh"}""",
        ],
        "words" =>
        [
            .. OwnWords,
            """{"word": "BOQ", "say": "bê ô cu", "own": false}""",
            """{"word": "m3/h", "say": "mét khối trên giờ", "own": false}""",
        ],
        _ => [],
    };

    public async IAsyncEnumerable<JsonElement> RunAsync(string tool, IReadOnlyList<string> arguments, string? input,
        [EnumeratorCancellation] CancellationToken cancel)
    {
        string[] all = [.. arguments];
        if (tool == "records")
        {
            foreach (string line in await Records.AnswerAsync(all, input, cancel)) yield return JsonDocument.Parse(line).RootElement;
            yield break;
        }
        if (Quick.Contains(all[0]))
        {
            Asked.Add(all);
            if (all[0] == "status" && StatusGate is { } waiting) await waiting.Task.WaitAsync(cancel);
            if (all[0] == "list" && ListGate is { } reading) await reading.Task.WaitAsync(cancel);
            if (all[0] == "status" && StatusProblem is { } broken) throw new StudioProblem(broken);
            if (all[0] == "preview" && PreviewGate is { } gate) await gate.Task.WaitAsync(cancel);
            if (all[0] == "preview" && PreviewProblem is { } problem) throw new StudioProblem(problem);
            if (all[0] == "words" && WordsProblem is { } damaged) throw new StudioProblem(damaged);
            if (all[0] == "preview" && LocalStudio.FindRoot(AppContext.BaseDirectory) is { } root)
                File.Copy(Path.Combine(root, "launcher", "lessons", "explorer", "thu-muc.webp"), all[^1]);
            foreach (string line in Answer(all)) yield return JsonDocument.Parse(line).RootElement;
            yield break;
        }
        ExportFolder = (arguments as ExportArguments)?.Stage;
        Jobs.Add((tool, all, input));
        var lines = Lines = Channel.CreateUnbounded<string>();
        await foreach (string line in lines.Reader.ReadAllAsync(cancel)) yield return JsonDocument.Parse(line).RootElement;
    }

    public void Say(string line) => Lines.Writer.TryWrite(line);
    public void End() => Lines.Writer.Complete();
    public void Fail(string message) => Lines.Writer.Complete(new StudioProblem(message));
    public bool Play(string path) { if (CanPlay) Played.Add(path); return IsPlaying = CanPlay; }
    public bool IsPlaying { get; set; }
    public void StopPlaying() => IsPlaying = false;
}

[Collection("ui")]
public class StudioTests
{
    static Task Run(Func<Host, StudioViewModel, Task> test, Action<Host>? prepare = null) => Host.Run(async host =>
    {
        await Host.Until(() => host.Model.Studio.Problem != "Đang kiểm tra giọng đọc…");
        await test(host, host.Model.Studio);
    }, prepare: host => { host.Studio.Folder = Path.Combine(host.Folder, "Video"); Directory.CreateDirectory(host.Studio.Folder); prepare?.Invoke(host); }, page: AppPage.Studio);

    static Button Button(Host host, string name) => host.Window.GetVisualDescendants().OfType<Button>()
        .First(button => button.IsEffectivelyVisible && (button.Content as string ?? AutomationProperties.GetName(button)) == name);
    static bool Shows(Host host, string name) => host.Window.GetVisualDescendants().OfType<Button>()
        .Any(button => button.IsEffectivelyVisible && (button.Content as string ?? AutomationProperties.GetName(button)) == name);
    static bool Sees(Host host, Control control) => control.IsEffectivelyVisible && control.TranslatePoint(new(0, control.Bounds.Height), host.Window)!.Value.Y
        <= host.Find<Border>("Footer").TranslatePoint(default, host.Window)!.Value.Y;

    /// <summary>Chụp thêm ở chủ đề sáng và cửa sổ hẹp, rồi trả lại như cũ.</summary>
    internal static async Task Look(Host host, string name)
    {
        host.Shot("dark-" + name);
        double before = host.Window.Width;
        (host.Model.Options.ThemeIndex, host.Window.Width) = ((int)ThemeChoice.Light, 600);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        host.Shot("light-narrow-" + name);
        (host.Model.Options.ThemeIndex, host.Window.Width) = ((int)ThemeChoice.Dark, before);
        Host.Settle();
    }

    static string After(string[] arguments, string name) => arguments[Array.IndexOf(arguments, name) + 1];

    [Fact]
    public Task Shortcut_opens_the_page_and_asks_the_engine_once() => Host.Run(async host =>
    {
        Assert.Empty(host.Studio.Asked);
        host.Press(Key.G, RawInputModifiers.Control | RawInputModifiers.Shift);
        await Host.Until(() => host.Model.Studio.IsReady);
        Assert.True(host.Model.IsStudio);
        Assert.Equal("Ngọc Huyền", host.Model.Studio.Voice!.Id);
        host.Press(Key.A, RawInputModifiers.Control | RawInputModifiers.Shift);
        host.Press(Key.G, RawInputModifiers.Control | RawInputModifiers.Shift);
        Host.Settle();
        Assert.Single(host.Studio.Asked, asked => asked[0] == "status");
        Assert.Equal(AppPage.Studio, new Storage(host.Folder).LoadSettings().Page);
    });

    [Theory]
    [InlineData(0)]
    [InlineData(700)]
    public async Task Stopping_kills_the_programs_the_engine_opened(int late)
    {
        Assert.SkipUnless(LocalStudio.HasPython, "Máy này chưa có môi trường Python của dự án");
        string home = Directory.CreateTempSubdirectory("xe-cay-").FullName;
        Directory.CreateDirectory(Path.Combine(home, "launcher"));
        File.WriteAllText(Path.Combine(home, "launcher", "__init__.py"), "");
        // Như delegate.py mở bridge.py: python của .venv lại mở thêm một python thật.
        File.WriteAllText(Path.Combine(home, "launcher", "tutorial.py"), """
            import json, os, subprocess, sys, time
            from pathlib import Path
            work = Path(os.environ["XE_FILM_TEMP"])
            work.mkdir()
            (work / "video.mp4").write_bytes(b"partial")
            leaf = "import os, time; print(os.getpid(), flush=True); time.sleep(60)"
            child = subprocess.Popen([sys.executable, "-I", "-c", leaf], stdout=subprocess.PIPE)
            print(json.dumps({"work": str(work), "pids": [os.getpid(), child.pid, int(child.stdout.readline())]}), flush=True)
            time.sleep(60)
            """);
        Process[] family = [];
        try
        {
            using var stop = new CancellationTokenSource();
            string video = Path.Combine(home, "bài.mp4");
            File.WriteAllText(video, "original");
            string[] args = late == 0 ? ["bloodshot", video] : ["build", "lesson", "--out", video, "--bloodshot"];
            await using var run = new LocalStudio { Home = home, BeforeGrouping = () => Thread.Sleep(late) }.RunAsync("tutorial", args, null, stop.Token).GetAsyncEnumerator(CancellationToken.None);
            Assert.True(await run.MoveNextAsync());
            string work = run.Current.GetProperty("work").GetString()!;
            Assert.Equal(home, Path.GetDirectoryName(work));
            Assert.True(File.Exists(Path.Combine(work, "video.mp4")));
            family = [.. run.Current.GetProperty("pids").EnumerateArray().Select(id => Process.GetProcessById(id.GetInt32()))];
            // Mở handle ngay, để số hiệu dùng lại cho chương trình khác không đánh lừa bài kiểm.
            Assert.All(family, one => Assert.False(one.SafeHandle.IsInvalid || one.HasExited));
            var next = run.MoveNextAsync().AsTask();
            stop.Cancel();
            await Assert.ThrowsAnyAsync<Exception>(() => next);
            Assert.All(family, one => Assert.True(one.WaitForExit(5000), "Tiến trình thứ " + Array.IndexOf(family, one) + " còn sống"));
            for (int i = 0; i < 100 && Directory.Exists(work); i++) await Task.Delay(50, TestContext.Current.CancellationToken);
            Assert.False(Directory.Exists(work));
            Assert.Equal("original", File.ReadAllText(video));
        }
        finally
        {
            foreach (var one in family) { if (!one.HasExited) one.Kill(); one.WaitForExit(); one.Dispose(); }
            Directory.Delete(home, recursive: true);
        }
    }

    /// <summary>Thư viện bên trong bộ máy có thể tự in một số hay một chữ, vẫn là JSON hợp lệ.</summary>
    [Fact]
    public async Task A_printed_line_that_is_not_an_object_is_passed_over()
    {
        Assert.SkipUnless(LocalStudio.HasPython, "Máy này chưa có môi trường Python của dự án");
        string home = Directory.CreateTempSubdirectory("xe-dong-").FullName;
        Directory.CreateDirectory(Path.Combine(home, "launcher"));
        File.WriteAllText(Path.Combine(home, "launcher", "__init__.py"), "");
        File.WriteAllText(Path.Combine(home, "launcher", "dong.py"), """
            for line in ["123", "null", "[1]", '"a"', "khong phai JSON", '{"xong": true}']:
                print(line)
            """);
        try
        {
            List<string> lines = [];
            await foreach (var line in new LocalStudio { Home = home }.RunAsync("dong", [], null, TestContext.Current.CancellationToken)) lines.Add(line.GetRawText());
            Assert.Equal(["{\"xong\": true}"], lines);
        }
        finally { Directory.Delete(home, recursive: true); }
    }

    [Fact]
    public async Task The_text_leaves_with_the_byte_that_starts_the_engine()
    {
        Assert.SkipUnless(LocalStudio.HasPython, "Máy này chưa có môi trường Python của dự án");
        // Đóng ứng dụng ngay sau khi bấm "Ghi nháp": phần nối tiếp trên luồng giao diện không còn chạy nữa.
        string home = Directory.CreateTempSubdirectory("xe-gui-").FullName;
        Directory.CreateDirectory(Path.Combine(home, "launcher"));
        File.WriteAllText(Path.Combine(home, "launcher", "__init__.py"), "");
        File.WriteAllText(Path.Combine(home, "launcher", "nhan.py"), """
            import pathlib, sys
            text = sys.stdin.readline()
            pathlib.Path("tam").write_text(text, encoding="utf-8")
            pathlib.Path("tam").rename("nhan.txt")
            """);
        using var stop = new CancellationTokenSource();
        var run = new LocalStudio { Home = home }.RunAsync("nhan", [], "xin chào\n", stop.Token).GetAsyncEnumerator(CancellationToken.None);
        Task<bool>? next = null;
        var before = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new Stuck());
            next = run.MoveNextAsync().AsTask();
        }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
        string got = Path.Combine(home, "nhan.txt");
        for (int i = 0; i < 100 && !File.Exists(got); i++) await Task.Delay(50, TestContext.Current.CancellationToken);
        stop.Cancel();
        Assert.True(File.Exists(got), "Bộ máy chưa nhận được văn bản");
        Assert.Equal("xin chào", File.ReadAllText(got).Trim());
        Assert.NotNull(next);
    }

    /// <summary>Luồng giao diện đã thoát: việc gửi về nó không bao giờ chạy.</summary>
    sealed class Stuck : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
    }

    [Fact]
    public void Letting_go_of_a_job_does_not_stop_its_programs()
    {
        // Ứng dụng đóng thì Windows đóng job. Lượt ghi bộ nhớ đang chạy phải được ghi cho xong.
        Assert.SkipUnless(LocalStudio.HasPython, "Máy này chưa có môi trường Python của dự án");
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(LocalStudio.Root!, ".venv", "Scripts", "python.exe"), ["-I", "-c", "input()"])
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true })!;
        using (var job = new ProcessJob()) job.Add(process);
        Assert.False(process.WaitForExit(500));
        process.StandardInput.WriteLine();
        Assert.True(process.WaitForExit(5000));
        Assert.Equal(0, process.ExitCode);
    }

    [Fact]
    public async Task An_engine_that_quits_before_reading_the_text_is_a_message_not_a_crash()
    {
        Assert.SkipUnless(LocalStudio.HasPython, "Máy này chưa có môi trường Python của dự án");
        // Mô-đun không tồn tại nên Python thoát ngay, trong khi văn bản dài hơn bộ đệm của ống dẫn.
        var problem = await Assert.ThrowsAsync<StudioProblem>(async () =>
        {
            await foreach (var _ in new LocalStudio().RunAsync("khong-co", [], new string('a', 200_000), TestContext.Current.CancellationToken)) { }
        });
        Assert.Contains("khong", problem.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0.07, 7)]
    [InlineData(0.14, 14)]
    [InlineData(0.28, 28)]
    [InlineData(0.001, 1)]
    [InlineData(0.105, 11)]
    [InlineData(1, 100)]
    public void Error_rates_round_up_without_drifting(double share, double shown) => Assert.Equal(shown, StudioViewModel.Percent(share));

    [Fact]
    public Task A_failed_preview_says_why() => Run(async (host, studio) =>
    {
        studio.Show(StudioSection.Video);
        await Host.Until(() => studio.PictureNote.StartsWith("Chưa thấy X-Studio", StringComparison.Ordinal));
        Assert.Null(studio.Picture);
        host.Studio.PreviewProblem = null;
        studio.PickKind(studio.Kinds.Single(kind => kind.IsPicked));
        await Host.Until(() => studio.Picture is not null);
    }, host => host.Studio.PreviewProblem = "Chưa thấy X-Studio ở C:/X-Studio.");

    [Fact]
    public Task A_new_lesson_appears_when_the_video_page_opens() => Run(async (host, studio) =>
    {
        studio.Show(StudioSection.Video);
        studio.Lesson = studio.Lessons[1];
        var picked = studio.Kinds.Single(kind => kind.Id == "so-sanh");
        studio.PickKind(picked);
        studio.Show(StudioSection.Read);
        host.Studio.MoreLessons.Add("""{"path": "C:/bai/moi.json", "title": "Bài mới", "lang": "vi", "kind": "meo"}""");
        studio.Show(StudioSection.Video);
        await Host.Until(() => studio.Lessons.Count == 3);
        Assert.Equal("C:/bai/meo.json", studio.Lesson!.Path);
        // Thể loại người dùng đã đổi cũng còn, không lặng lẽ về mặc định của bài.
        Assert.Equal(picked, Assert.Single(studio.Kinds, kind => kind.IsPicked));
    });

    [Fact]
    public Task Early_cancel_preserves_existing_audio_with_the_old_temporary_name() => Run(async (host, studio) =>
    {
        studio.Script = "Xin chào";
        string other = Path.Combine(host.Studio.Folder, ".xmcp-Xin chào.mp3");
        File.WriteAllText(other, "riêng");
        var reading = studio.ReadCommand.ExecuteAsync(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        Assert.Equal("Xin chào.mp3", Path.GetFileName(After(host.Studio.Jobs[0].Arguments, "--out")));
        studio.Cancel();
        await reading;
        Assert.Equal("riêng", File.ReadAllText(other));
    });

    [Fact]
    public Task Stopping_while_a_file_is_copied_out_leaves_nothing() => Run(async (host, studio) =>
    {
        studio.Show(StudioSection.Video);
        var building = studio.BuildCommand.ExecuteAsync(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        string output = After(host.Studio.Jobs[0].Arguments, "--out"), name = Path.GetFileNameWithoutExtension(output);
        string stage = host.Studio.ExportFolder!;
        Directory.CreateDirectory(stage);
        string other = Path.Combine(host.Studio.Folder, ".xmcp-" + name + ".mp4");
        foreach (string ending in new[] { ".mp4", ".mp4.json", ".srt", ".jpg" })
            File.WriteAllText(Path.Combine(stage, name + ending), "dở");
        File.WriteAllText(other, "lượt khác");
        studio.Cancel();
        await building;
        Assert.Equal([other], Directory.GetFiles(host.Studio.Folder));
        Assert.Equal("lượt khác", File.ReadAllText(other));
        Assert.False(Directory.Exists(stage));
    });

    /// <summary>Một tệp chưa xoá được: Windows thì còn chương trình giữ nó, hệ khác thì khoá quyền ghi thư mục.</summary>
    static IDisposable Held(string path)
    {
        if (OperatingSystem.IsWindows()) return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        File.WriteAllText(path, "");
        string folder = Path.GetDirectoryName(path)!;
        var mode = File.GetUnixFileMode(folder);
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        return new Release(() => { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(folder, mode); });
    }

    sealed class Release(Action let) : IDisposable
    {
        public void Dispose() => let();
    }

    [Fact]
    public Task Stopping_waits_for_the_half_copied_file_to_be_let_go() => Run(async (host, studio) =>
    {
        studio.Show(StudioSection.Video);
        var building = studio.BuildCommand.ExecuteAsync(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        string output = After(host.Studio.Jobs[0].Arguments, "--out");
        string half = Path.Combine(Directory.CreateDirectory(host.Studio.ExportFolder!).FullName, Path.GetFileName(output));
        // Tiến trình vừa bị dừng còn giữ tệp thêm một chốc.
        using (Held(half))
        {
            studio.Cancel();
            await Host.Until(() => studio.Note == "Đang xoá phần dở dang");
            Assert.True(studio.IsBusy);
        }
        await building;
        Assert.False(File.Exists(half));
        Assert.Empty(studio.Outputs);
        Assert.Equal("Đã dừng. Phần dở dang được xoá.", host.Model.Toast);
    });

    [Fact]
    public Task A_half_copied_file_that_stays_locked_is_named() => Run(async (host, studio) =>
    {
        studio.Show(StudioSection.Video);
        var building = studio.BuildCommand.ExecuteAsync(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        string half = Path.Combine(Directory.CreateDirectory(host.Studio.ExportFolder!).FullName, Path.GetFileName(After(host.Studio.Jobs[0].Arguments, "--out")));
        using (Held(half))
        {
            studio.Cancel();
            await building;
        }
        Assert.Contains(Path.GetFileName(half), host.Model.Toast);
    });

    [Fact]
    public Task A_half_copied_file_left_by_a_closed_app_is_not_listed() => Run(async (host, studio) =>
    {
        File.WriteAllText(Path.Combine(host.Studio.Folder, ".xmcp-bai.mp3"), "dở");
        File.WriteAllText(Path.Combine(host.Studio.Folder, "bai.mp4"), "xong");
        await studio.LoadAsync();
        Assert.Equal("bai.mp4", Path.GetFileName(Assert.Single(studio.Outputs.OfType<StudioOutput>()).Path));
    });

    [Fact]
    public Task A_long_reading_names_its_worst_passage() => Run(async (host, studio) =>
    {
        studio.Script = "Xin chào.";
        var reading = studio.ReadCommand.ExecuteAsync(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        host.Studio.Say("""{"file": "C:/ra.mp3", "duration": 166.1, "errors": 0.05, "worst": {"start": 83.2, "errors": 1.0}}""");
        host.Studio.End();
        await reading;
        Assert.Equal("2:46 · máy nghe lại lệch 5% số từ, nhiều nhất ở đoạn từ 1:23 (100%), nên nghe thử", studio.ResultDetail);
    });

    [Fact]
    public Task A_voice_finished_just_before_stop_is_still_listed() => Run(async (host, studio) =>
    {
        (studio.Sample, studio.VoiceOwner, studio.IsMine) = ("C:/mau.wav", "Nguyễn Minh", true);
        var enrolling = studio.EnrollCommand.ExecuteAsync(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        host.Studio.MoreVoices.Add("""{"id": "nguyen-minh", "about": "Nhân bản · Nguyễn Minh", "cloned": true}""");
        studio.Cancel();
        await enrolling;
        Assert.Contains(studio.Voices, voice => voice.Id == "nguyen-minh");
        Assert.Equal("Ngọc Huyền", studio.Voice!.Id);
    });

    [Fact]
    public Task A_new_video_never_takes_the_name_of_a_picture_already_there() => Run(async (host, studio) =>
    {
        File.WriteAllText(Path.Combine(host.Studio.Folder, "Explorer duyệt tệp bằng nhiều tab.jpg"), "ảnh của người dùng");
        studio.Show(StudioSection.Video);
        _ = studio.BuildCommand.ExecuteAsync(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        Assert.EndsWith("nhiều tab (2).mp4", After(host.Studio.Jobs[0].Arguments, "--out"), StringComparison.Ordinal);
        host.Studio.End();
    });

    [Fact]
    public Task A_machine_without_voices_shows_how_to_install() => Run(async (host, studio) =>
    {
        Assert.False(studio.IsReady);
        studio.Script = "Xin chào";
        Assert.False(studio.ReadCommand.CanExecute(null));
        host.Studio.Installed = true;
        await studio.Reload();
        Assert.True(studio.IsReady);
        Assert.True(studio.ReadCommand.CanExecute(null));
    }, host => host.Studio.Installed = false);

    [Fact]
    public Task Any_failed_check_can_be_tried_again_and_says_it_is_checking() => Run(async (host, studio) =>
    {
        Assert.Equal("Dự án chưa có môi trường Python.", studio.Problem);
        Assert.False(studio.NeedsSetup || studio.IsReady);
        host.Studio.StatusProblem = null;
        host.Studio.Installed = false;
        List<string?> said = [];
        studio.PropertyChanged += (_, change) => { if (change.PropertyName == nameof(studio.Problem)) said.Add(studio.Problem); };
        host.Click(Button(host, "Kiểm tra lại"));
        await Host.Until(() => studio.NeedsSetup);
        // Kết quả vẫn thiếu, nhưng người dùng thấy ứng dụng vừa kiểm lại.
        Assert.Equal(["Đang kiểm tra giọng đọc…", "Máy chưa cài giọng đọc, hoặc bản cài đã cũ."], said);
        Assert.True(Shows(host, "Kiểm tra lại") && Shows(host, "Sao chép lệnh"));

        // Biểu mẫu chưa dùng được thì không bày ra, trừ ô soạn có chữ người dùng đã gõ.
        Assert.True(host.Find<TextBox>("ScriptBox").IsEffectivelyVisible);
        foreach (var section in new[] { StudioSection.Video, StudioSection.Voices, StudioSection.Words })
        {
            studio.Show(section);
            Host.Settle();
            Assert.False(host.Find<ComboBox>("LessonPicker").IsEffectivelyVisible || host.Find<ItemsControl>("VoiceList").IsEffectivelyVisible || host.Find<ItemsControl>("WordList").IsEffectivelyVisible);
            Assert.False(host.Find<Border>("Footer").IsEffectivelyVisible);
        }
        // Lỗi khác thì không còn mời cài giọng.
        host.Studio.StatusProblem = "Dự án chưa có môi trường Python.";
        host.Click(Button(host, "Kiểm tra lại"));
        await Host.Until(() => studio.Problem == host.Studio.StatusProblem);
        Assert.False(studio.NeedsSetup || Shows(host, "Sao chép lệnh"));
        host.Studio.StatusProblem = null;
        host.Studio.Installed = true;
        host.Click(Button(host, "Kiểm tra lại"));
        await Host.Until(() => studio.IsReady);
        Assert.True(host.Find<ItemsControl>("WordList").IsEffectivelyVisible);
    }, host => host.Studio.StatusProblem = "Dự án chưa có môi trường Python.");

    [Fact]
    public Task Checking_again_keeps_the_keyboard_on_the_button() => Run(async (host, studio) =>
    {
        var again = Button(host, "Kiểm tra lại");
        again.Focus();
        for (int round = 0; round < 2; round++)
        {
            int asked = host.Studio.Asked.Count;
            host.Studio.StatusGate = new TaskCompletionSource();
            host.Press(Key.Enter);
            Assert.Equal("Đang kiểm tra giọng đọc…", studio.Problem);
            // Nhấn thêm lúc đang kiểm thì không hỏi bộ máy lần nữa.
            host.Press(Key.Enter);
            Assert.Equal(asked + 1, host.Studio.Asked.Count);
            host.Studio.StatusGate.SetResult();
            await Host.Until(() => studio.Problem == host.Studio.StatusProblem);
            Assert.True(again.IsFocused);
        }
    }, host => host.Studio.StatusProblem = "Dự án chưa có môi trường Python.");

    [Theory]
    [InlineData(null, @"python launcher\setup_voice.py")]
    [InlineData(@"D:\Dự án của An's $x", @"cd 'D:\Dự án của An''s $x'; python launcher\setup_voice.py")]
    public void The_setup_line_works_from_any_folder(string? root, string expected) => Assert.Equal(expected, StudioViewModel.SetupLine(root));

    [Fact]
    public Task Sound_can_be_stopped_from_every_section() => Run(async (host, studio) =>
    {
        var footer = host.Find<Border>("Footer");
        Assert.False(footer.IsEffectivelyVisible);
        foreach (var section in Enum.GetValues<StudioSection>())
        {
            studio.Show(section);
            Host.Settle();
            host.Click(Button(host, "loi doc"));
            Assert.True(host.Studio.IsPlaying);
            Assert.Equal("Đang phát: loi doc", host.Find<TextBlock>("PlayingText").Text);
            Assert.True(footer.IsEffectivelyVisible);
            if (section == StudioSection.Words) await Look(host, "studio-9-playing");
            host.Click(host.Find<Button>("StopSoundButton"));
            Assert.False(host.Studio.IsPlaying || studio.IsPlaying);
        }
        Assert.Equal(4, host.Studio.Played.Count);

        // Hết bài thì dòng tự ẩn.
        host.Click(Button(host, "loi doc"));
        host.Studio.IsPlaying = false;
        await Host.Until(() => !studio.IsPlaying);
        Assert.False(host.Find<TextBlock>("PlayingText").IsEffectivelyVisible);
    }, host => File.WriteAllText(Path.Combine(host.Studio.Folder, "loi doc.mp3"), ""));

    [Fact]
    public Task Escape_stops_the_sound_after_closing_what_is_on_top() => Run((host, studio) =>
    {
        studio.Open(studio.Outputs.OfType<StudioOutput>().Single());
        var picker = host.Window.GetVisualDescendants().OfType<ComboBox>().First(box => box.IsEffectivelyVisible);
        picker.Focus();
        picker.IsDropDownOpen = true;
        Host.Settle();
        host.Press(Key.Escape);
        Assert.False(picker.IsDropDownOpen);
        Assert.True(studio.IsPlaying);
        studio.Show(StudioSection.Voices);
        Host.Settle();
        var bin = Button(host, "Xoá giọng");
        host.Click(bin);
        host.Press(Key.Escape);
        Assert.False(bin.Flyout!.IsOpen);
        Assert.True(studio.IsPlaying);
        host.Model.ToggleHelp();
        host.Press(Key.Escape);
        Assert.False(host.Model.IsHelpOpen);
        Assert.True(studio.IsPlaying);
        host.Press(Key.Escape);
        Assert.False(studio.IsPlaying || host.Studio.IsPlaying);
        return Task.CompletedTask;
    }, host => File.WriteAllText(Path.Combine(host.Studio.Folder, "loi doc.mp3"), ""));

    [Fact]
    public Task The_lesson_comes_first_and_every_choice_is_seen_at_once() => Run(async (host, studio) =>
    {
        studio.Show(StudioSection.Video);
        await Host.Until(() => studio.Picture is not null);
        Control[] rows = [host.Find<ComboBox>("LessonPicker"), host.Find<Image>("PictureView"), host.Find<ItemsControl>("KindList"),
            .. host.Window.GetVisualDescendants().OfType<XEnterprise.Controls.Option>().Where(option => option.IsEffectivelyVisible)];
        Assert.Equal(7, rows.Length);
        var film = Assert.Single(rows[^1].GetVisualDescendants().OfType<ToggleSwitch>());
        Assert.False(studio.Bloodshot);
        host.Click(film);
        Assert.True(studio.Bloodshot);
        Assert.All(rows, row => Assert.True(Sees(host, row), row.ToString()));
        double[] tops = [.. rows.Select(row => row.TranslatePoint(default, host.Window)!.Value.Y)];
        Assert.Equal(tops.Order(), tops);

        host.Click(Button(host, "Mẹo nhanh"));
        Assert.Equal("Khung dọc 9:16, phụ đề lớn", studio.KindAbout);
        // Đổi bài thì thể loại về mặc định của bài.
        studio.Lesson = studio.Lessons[1];
        studio.Lesson = studio.Lessons[0];
        Assert.Equal("Hướng dẫn từng bước", studio.Kinds.Single(kind => kind.IsPicked).Name);
        Assert.StartsWith("Chữ bên trái", studio.KindAbout, StringComparison.Ordinal);
    });

    [Fact]
    public Task The_old_picture_fades_while_a_new_one_is_drawn() => Run(async (host, studio) =>
    {
        studio.Show(StudioSection.Video);
        await Host.Until(() => studio.Picture is not null && !studio.IsDrawing);
        var (picture, note) = (host.Find<Image>("PictureView"), host.Find<TextBlock>("PictureNote"));
        Assert.Equal((1, false), (picture.Opacity, note.IsEffectivelyVisible));
        host.Studio.PreviewGate = new TaskCompletionSource();
        host.Click(Button(host, "Giới thiệu"));
        Assert.True(picture.Opacity < 1);
        Assert.True(note.IsEffectivelyVisible);
        Assert.Equal("Đang vẽ khung hình thử…", note.Text);
        // Chọn tiếp trong lúc vẽ: lượt bị huỷ không được tắt dấu hiệu của lượt sau.
        host.Click(Button(host, "Mẹo nhanh"));
        int previews = host.Studio.Asked.Count(asked => asked[0] == "preview");
        host.Click(Button(host, "Mẹo nhanh"));
        Assert.Equal(previews, host.Studio.Asked.Count(asked => asked[0] == "preview"));
        await Task.Delay(30, TestContext.Current.CancellationToken);
        Host.Settle();
        Assert.True(studio.IsDrawing);
        await Look(host, "studio-7-drawing");
        host.Studio.PreviewGate.SetResult();
        await Host.Until(() => !studio.IsDrawing);
        Assert.Equal((1, false), (picture.Opacity, note.IsEffectivelyVisible));
        host.Click(Button(host, "Mẹo nhanh"));
        Assert.Equal(previews, host.Studio.Asked.Count(asked => asked[0] == "preview"));
        studio.Lesson = studio.Lessons[1]; // Cùng thể loại, khác bài.
        Assert.Equal("C:/bai/meo.json", host.Studio.Asked.Last(asked => asked[0] == "preview")[1]);
    });

    [Fact]
    public Task A_picture_of_the_old_choice_is_not_shown_on_return() => Run(async (host, studio) =>
    {
        void Go(string section) => host.Click(Button(host, section));
        Go("Video");
        await Host.Until(() => studio.Picture is not null && !studio.IsDrawing);
        var before = studio.Picture;
        Go("Đọc");
        Go("Video");
        // Không đổi gì thì không vẽ lại.
        Assert.Same(before, studio.Picture);
        Assert.False(studio.IsDrawing);
        Go("Đọc");
        studio.Lesson = studio.Lessons[1];
        host.Studio.PreviewGate = new TaskCompletionSource();
        Go("Video");
        Assert.True(host.Find<TextBlock>("PictureNote").IsEffectivelyVisible);
        Assert.Equal("Đang vẽ khung hình thử…", studio.PictureNote);
        host.Studio.PreviewGate.SetResult();
        await Host.Until(() => studio.Picture is not null && !studio.IsDrawing);
        Assert.Equal("C:/bai/meo.json", host.Studio.Asked.Last(asked => asked[0] == "preview")[1]);
    });

    /// <summary>Chỉ có tên để nhận ra giọng sắp xoá hẳn, nên tên không được đổi cho nhau.</summary>
    [Fact]
    public async Task Two_voices_of_one_owner_keep_their_names_after_a_restart()
    {
        const string First = """{"id": "an", "about": "Nhân bản · An", "cloned": true}""", Second = """{"id": "an-2", "about": "Nhân bản · An", "cloned": true}""";
        static string[] Names(StudioViewModel studio) => [.. studio.Voices.Where(voice => voice.Id.StartsWith("an", StringComparison.Ordinal)).OrderBy(voice => voice.Id.Length).Select(voice => voice.Name)];
        await Run(async (host, studio) =>
        {
            Assert.Equal(["An"], Names(studio));
            (studio.Sample, studio.VoiceOwner, studio.IsMine) = ("C:/mau.wav", "An", true);
            studio.EnrollCommand.Execute(null);
            await Host.Until(() => host.Studio.Jobs.Count == 1);
            Assert.Equal("an", host.Studio.Jobs[0].Arguments[1]);
            host.Studio.End();
            await Host.Until(() => !studio.IsBusy);
            Assert.Equal(["An (an)", "An (an-2)"], Names(studio));
            Assert.Equal(("an", "Đã tạo giọng An (an)."), (studio.Voice!.Id, host.Model.Toast));
        }, host => host.Studio.MoreVoices.Add(Second));

        await Run(async (host, studio) =>
        {
            Assert.Equal(["An (an)", "An (an-2)"], Names(studio));
            studio.Voice = studio.Voices.Single(voice => voice.Id == "an");
            studio.Show(StudioSection.Voices);
            Host.Settle();
            host.Click(host.Window.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && button.DataContext is VoiceInfo { Id: "an-2" } && AutomationProperties.GetName(button) == "Xoá giọng"));
            Assert.Contains(host.Window.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == "Xoá hẳn giọng An (an-2)?");
            await Look(host, "studio-10-forget-twin");
            host.Click(Button(host, "Xoá hẳn"));
            await Host.Until(() => host.Studio.Jobs.Count == 1);
            Assert.Equal(["forget", "an-2"], host.Studio.Jobs[0].Arguments);
            host.Studio.End();
            await Host.Until(() => !studio.IsBusy);
            Assert.Equal("Đã xoá mẫu và hồ sơ của giọng An (an-2).", host.Model.Toast);
            // Chỉ còn một thì không cần mã nữa. Giọng đang chọn vẫn được chọn.
            Assert.Equal(["An"], Names(studio));
            Assert.Equal("an", studio.Voice!.Id);
        }, host => host.Studio.MoreVoices.AddRange([First, Second]));
    }

    /// <summary>Tên dài kèm mã không được đẩy nhãn “Giọng đọc” xuống từng chữ một dòng.</summary>
    [Theory]
    [InlineData(560)]
    [InlineData(600)]
    [InlineData(900)]
    public Task A_long_voice_name_leaves_room_for_its_label(double width) => Run((host, studio) =>
    {
        host.Window.Width = width;
        Host.Settle();
        host.Model.IsSidebarOpen = width == 900;
        studio.Voice = studio.Voices.Single(voice => voice.Id == "cong-tang-ton-nu-hoang-anh-2");
        foreach (var section in new[] { StudioSection.Read, StudioSection.Video })
        {
            studio.Show(section);
            Host.Settle();
            var option = host.Window.GetVisualDescendants().OfType<Option>().Single(option => option.IsEffectivelyVisible && option.Title == "Giọng đọc");
            host.Shot("voice-" + section + "-" + width);
            var texts = option.GetVisualDescendants().OfType<TextBlock>().ToArray();
            var label = texts.Single(text => text.Text == "Giọng đọc");
            Assert.True(label.Bounds.Width > 50, "Nhãn chỉ còn rộng " + label.Bounds.Width);
            Assert.Single(label.TextLayout.TextLines);
            // Tên có thể bị cắt ở cuối, nên mã phải đọc được ở dòng dưới.
            Assert.True(texts.Single(text => text.Text == "Nhân bản · cong-tang-ton-nu-hoang-anh-2").IsEffectivelyVisible);
            var picker = option.GetVisualDescendants().OfType<ComboBox>().Single();
            Assert.True(picker.TranslatePoint(new(picker.Bounds.Width, 0), option)!.Value.X <= option.Bounds.Width + 0.5);
            host.Click(picker);
            Assert.True(picker.IsDropDownOpen);
            host.Shot("voice-" + section + "-" + width + "-open");
            host.Press(Key.Escape);
        }
        return Task.CompletedTask;
    }, host => host.Studio.MoreVoices.AddRange(["""{"id": "cong-tang-ton-nu-hoang-anh", "about": "Nhân bản · Công Tằng Tôn Nữ Hoàng Anh", "cloned": true}""", """{"id": "cong-tang-ton-nu-hoang-anh-2", "about": "Nhân bản · Công Tằng Tôn Nữ Hoàng Anh", "cloned": true}"""]));

    [Fact]
    public Task Removing_a_voice_asks_first() => Run(async (host, studio) =>
    {
        studio.Show(StudioSection.Voices);
        Host.Settle();
        var bin = Button(host, "Xoá giọng");
        host.Click(bin);
        Assert.True(bin.Flyout!.IsOpen);
        Assert.Contains(host.Window.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == "Xoá hẳn giọng Nguyễn Lan?");
        await Look(host, "studio-8-forget");
        // Enter lần nữa rơi vào Thôi.
        host.Press(Key.Enter);
        Assert.False(bin.Flyout.IsOpen);
        host.Click(bin);
        host.Press(Key.Escape);
        Assert.False(bin.Flyout.IsOpen);
        Assert.Empty(host.Studio.Jobs);

        host.Click(bin);
        host.Click(Button(host, "Xoá hẳn"));
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        Assert.False(bin.Flyout.IsOpen);
        Assert.Equal(["forget", "chi-lan"], host.Studio.Jobs[0].Arguments);
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
        Assert.Equal("Đã xoá mẫu và hồ sơ của giọng Nguyễn Lan.", host.Model.Toast);
    });

    [Fact]
    public Task Cloned_voices_go_by_the_name_of_their_owner() => Run(async (host, studio) =>
    {
        // Trùng tên với giọng có sẵn hoặc với nhau thì kèm mã. Giọng có sẵn giữ nguyên tên.
        Assert.Equal([("chi-lan", "Nguyễn Lan (chi-lan)"), ("ngoc-huyen", "Ngọc Huyền (ngoc-huyen)"), ("nguyen-lan", "Nguyễn Lan (nguyen-lan)"), ("Ngọc Huyền", "Ngọc Huyền"), ("Thái Sơn", "Thái Sơn")],
            studio.Voices.Select(voice => (voice.Id, voice.Name)));
        Assert.Equal("Nguyễn Lan (chi-lan)", studio.Voices[0].ToString());
        Assert.Equal("Nhân bản", studio.Voices[0].About);
        studio.Voice = studio.Voices[0];
        host.Click(Button(host, "Nghe thử"));
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        Assert.Equal(["try", "chi-lan"], host.Studio.Jobs[0].Arguments);
        host.Studio.Say("""{"file": "C:/thu/a.mp3"}""");
        host.Studio.End();
        await Host.Until(() => studio.IsPlaying);
        Assert.Equal("giọng Nguyễn Lan (chi-lan)", studio.Playing);

        // Mọi lệnh gửi bộ máy dùng mã, không dùng tên.
        studio.Script = "Xin chào.";
        Host.Settle();
        host.Click(Button(host, "Đọc thành tiếng"));
        await Host.Until(() => host.Studio.Jobs.Count == 2);
        Assert.Equal(("read", "chi-lan"), (host.Studio.Jobs[1].Arguments[0], After(host.Studio.Jobs[1].Arguments, "--voice")));
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
        studio.Show(StudioSection.Video);
        Host.Settle();
        host.Click(Button(host, "Dựng video"));
        await Host.Until(() => host.Studio.Jobs.Count == 3);
        Assert.Equal(("build", "chi-lan"), (host.Studio.Jobs[2].Arguments[0], After(host.Studio.Jobs[2].Arguments, "--voice")));
        // Đang dựng mà có tiếng: hai nút dừng khác tên, để không bấm nhầm mất video.
        Assert.True(Shows(host, "Dừng") && Shows(host, "Dừng tiếng"));
        await Look(host, "studio-11-two-stops");
        host.Click(Button(host, "Dừng tiếng"));
        Assert.True(studio.IsBusy && !studio.IsPlaying);
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
    }, host => host.Studio.MoreVoices.AddRange(["""{"id": "ngoc-huyen", "about": "Nhân bản · Ngọc Huyền", "cloned": true}""", """{"id": "nguyen-lan", "about": "Nhân bản · Nguyễn Lan", "cloned": true}"""]));

    /// <summary>Bộ phát thật của Windows, với một tệp im lặng.</summary>
    [Fact]
    public void Windows_tells_when_a_sound_has_ended()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Bộ phát của Windows");
        string file = Path.Combine(Directory.CreateTempSubdirectory("xe-im-lang-").FullName, "im lặng.wav");
        const int rate = 8000;
        using (var wave = new BinaryWriter(File.Create(file)))
        {
            wave.Write("RIFF"u8); wave.Write(36 + rate); wave.Write("WAVEfmt "u8); wave.Write(16); wave.Write((short)1); wave.Write((short)1);
            wave.Write(rate); wave.Write(rate); wave.Write((short)1); wave.Write((short)8); wave.Write("data"u8); wave.Write(rate);
            wave.Write(Enumerable.Repeat((byte)128, rate).ToArray());
        }
        bool played = false, during = false, after = true, stopped = true;
        var window = new Thread(() =>
        {
            var studio = new LocalStudio();
            if (!(played = studio.Play(file))) return;
            during = studio.IsPlaying;
            for (int i = 0; i < 60 && (after = studio.IsPlaying); i++) Thread.Sleep(100);
            studio.Play(file);
            studio.StopPlaying();
            stopped = !studio.IsPlaying;
        });
        if (OperatingSystem.IsWindows()) window.SetApartmentState(ApartmentState.STA);
        window.Start();
        window.Join();
        Directory.Delete(Path.GetDirectoryName(file)!, true);
        Assert.SkipUnless(played, "Máy này không có đầu ra âm thanh");
        Assert.Equal((true, false, true), (during, after, stopped));
    }

    [Fact]
    public Task Reading_sends_the_text_and_follows_progress() => Run(async (host, studio) =>
    {
        host.Find<TextBox>("ScriptBox").Focus();
        host.Type("Xin chaof cacs banj.");
        Assert.Equal("Xin chào các bạn.", studio.Script);
        host.Press(Key.Enter, RawInputModifiers.Control);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        var (tool, arguments, input) = host.Studio.Jobs[0];
        Assert.Equal(("voice", "read", "Xin chào các bạn."), (tool, arguments[0], input));
        Assert.Equal("Ngọc Huyền", After(arguments, "--voice"));
        Assert.Equal("vi", After(arguments, "--check"));
        string made = After(arguments, "--out");
        Assert.Equal(Path.Combine(host.Studio.Folder, "Xin chào các bạn.mp3"), made);

        Assert.True(studio.IsBusy && studio.IsWaiting);
        Assert.False(studio.ReadCommand.CanExecute(null));
        host.Studio.Say("""{"progress": 0.5, "note": "Đọc câu 1/2"}""");
        await Host.Until(() => studio.Progress == 50);
        Assert.Equal("Đọc câu 1/2", host.Find<TextBlock>("NoteText").Text);
        Assert.False(studio.IsWaiting);

        File.WriteAllText(made, "");
        host.Studio.Say(JsonSerializer.Serialize(new { file = made, duration = 83.2, errors = 0.05 }));
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
        Assert.Equal(made, studio.Result!.Path);
        Assert.Equal("1:23 · máy nghe lại lệch 5% số từ, nên nghe thử", studio.ResultDetail);
        Assert.Equal("Xin chào các bạn", studio.Outputs.OfType<StudioOutput>().Single().Name);
        host.Click(Button(host, "Nghe"));
        Assert.Equal([made], host.Studio.Played);
        Assert.Equal("Xin chào các bạn", studio.Playing);

        // Đọc lại cùng nội dung không được ghi đè bản cũ.
        host.Find<TextBox>("ScriptBox").Focus();
        host.Press(Key.Enter, RawInputModifiers.Control);
        await Host.Until(() => host.Studio.Jobs.Count == 2);
        Assert.EndsWith("Xin chào các bạn (2).mp3", After(host.Studio.Jobs[1].Arguments, "--out"));
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
    });

    [Fact]
    public Task Listening_back_can_be_turned_off_and_follows_the_language() => Run(async (host, studio) =>
    {
        studio.Script = "Open the project folder.";
        studio.ReadCommand.Execute(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        Assert.Equal("en", After(host.Studio.Jobs[0].Arguments, "--check"));
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
        studio.Check = false;
        studio.ReadCommand.Execute(null);
        await Host.Until(() => host.Studio.Jobs.Count == 2);
        Assert.DoesNotContain("--check", host.Studio.Jobs[1].Arguments);
        Assert.False(new Storage(host.Folder).LoadSettings().StudioCheck);
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
    });

    [Fact]
    public Task Stopping_and_failing_leave_the_page_usable() => Run(async (host, studio) =>
    {
        studio.Script = "Một câu.";
        studio.ReadCommand.Execute(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        studio.Cancel();
        await Host.Until(() => !studio.IsBusy);
        Assert.Contains("Đã dừng", host.Model.Toast);
        Assert.False(studio.HasFailure || studio.HasResult);

        studio.ReadCommand.Execute(null);
        await Host.Until(() => host.Studio.Jobs.Count == 2);
        host.Studio.Fail("GPU chỉ còn trống 100 MiB.");
        await Host.Until(() => studio.HasFailure);
        Assert.Equal("GPU chỉ còn trống 100 MiB.", studio.Failure);
        Assert.True(studio.ReadCommand.CanExecute(null));
    });

    [Fact]
    public Task A_video_uses_the_chosen_lesson_kind_and_sound() => Run(async (host, studio) =>
    {
        studio.Show(StudioSection.Video);
        await Host.Until(() => studio.Picture is not null);
        Assert.Equal("Hướng dẫn từng bước", studio.Kinds.Single(kind => kind.IsPicked).Name);
        studio.Lesson = studio.Lessons[1];
        Assert.Equal("meo", studio.Kinds.Single(kind => kind.IsPicked).Id);
        studio.PickKind(studio.Kinds[1]);
        await Host.Until(() => host.Studio.Asked.Count(asked => asked[0] == "preview") == 3);
        Assert.Equal("gioi-thieu", After(host.Studio.Asked[^1], "--kind"));

        studio.Music = @"C:\nhac\nen.mp3";
        studio.Effects = false;
        studio.BuildCommand.Execute(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        var (tool, arguments, _) = host.Studio.Jobs[0];
        Assert.Equal(("tutorial", "build", "C:/bai/meo.json"), (tool, arguments[0], arguments[1]));
        Assert.Equal("gioi-thieu", After(arguments, "--kind"));
        Assert.Equal(@"C:\nhac\nen.mp3", After(arguments, "--music"));
        Assert.Contains("--no-effects", arguments);
        Assert.DoesNotContain("--bloodshot", arguments);
        Assert.Equal("Mẹo tìm tệp không cần dấu - giới thiệu.mp4", Path.GetFileName(After(arguments, "--out")));
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Concurrent_studios_reserve_outputs_until_the_job_ends(bool video) => Run(async (host, studio) =>
    {
        var worker = new FakeStudio { Folder = host.Studio.Folder };
        using var other = new StudioViewModel(worker, host.Files, new Storage(Path.Combine(host.Folder, "module")),
            new Settings(), () => { }, (_, _, _) => { });
        await other.LoadAsync();
        studio.Script = other.Script = "Lời đọc giống nhau";
        Task Start(StudioViewModel view) => video ? view.BuildAsync() : view.ReadAsync();
        var first = Start(studio);
        var second = Start(other);
        string original = After(host.Studio.Jobs.Single().Arguments, "--out");
        string concurrent = After(worker.Jobs.Single().Arguments, "--out");
        host.Studio.End();
        worker.End();
        await Task.WhenAll(first, second);
        Assert.Equal(Path.Combine(host.Studio.Folder,
            Path.GetFileNameWithoutExtension(original) + " (2)" + Path.GetExtension(original)), concurrent);
        var retry = Start(other);
        worker.End();
        await retry;
        Assert.Equal(original, After(worker.Jobs.Last().Arguments, "--out"));
    });

    [Fact]
    public Task Cancelling_film_keeps_the_saved_video_and_can_retry() => Run(async (host, studio) =>
    {
        studio.Show(StudioSection.Video);
        await Host.Until(() => studio.Picture is not null);
        studio.Bloodshot = true;
        var building = studio.BuildAsync();
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        string video = After(host.Studio.Jobs[0].Arguments, "--out");
        File.WriteAllText(video, "original");
        host.Studio.Say("""{"progress":0.95,"saved":{"duration":61},"indeterminate":true,"note":"Đã lưu MP4"}""");
        await Host.Until(() => studio.Note == "Đã lưu MP4");
        Assert.True(studio.IsWaiting);
        studio.Cancel();
        await building;
        Assert.Equal(video, studio.Result?.Path);
        Assert.Equal("original", File.ReadAllText(video));
        Assert.Contains("dừng", studio.FilmWarning);
        var retry = studio.RetryFilmAsync();
        await Host.Until(() => host.Studio.Jobs.Count == 2);
        host.Studio.Fail("Thiếu FFmpeg");
        await retry;
        Assert.Equal("Thiếu FFmpeg", studio.FilmWarning);
        Assert.Equal(video, studio.Result?.Path);
    });

    [Fact]
    public Task Film_warning_keeps_undo_and_retries_only_the_export() => Run(async (host, studio) =>
    {
        studio.Show(StudioSection.Video);
        await Host.Until(() => studio.Picture is not null);
        studio.Bloodshot = true;
        studio.BuildCommand.Execute(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        host.Model.HoldToast("Đã xóa hội thoại", "Hoàn tác", () => { });
        host.Studio.Say("""{"video":"C:/đã dựng.mp4","warning":"Đã lưu MP4 nhưng chưa tạo được dự án Bloodshot. Thiếu FFmpeg."}""");
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
        Assert.True(host.Model.CanTakeBack);
        host.Model.RunToast();
        Assert.True(Shows(host, "Thử xuất lại"));
        await Look(host, "studio-film-warning");
        var retry = Button(host, "Thử xuất lại");
        retry.Focus();
        host.Press(Key.Space);
        await Host.Until(() => host.Studio.Jobs.Count == 2);
        Assert.Equal(["bloodshot", "C:/đã dựng.mp4"], host.Studio.Jobs[1].Arguments);
        host.Studio.Say("""{"project":"C:/phim/film.json","sheet":"C:/phim/sheet.png"}""");
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
        Assert.Equal("C:/đã dựng.mp4", studio.Result?.Path);
        Assert.Equal("C:/phim/film.json", studio.FilmPath);
        Assert.False(Shows(host, "Thử xuất lại"));
        await Look(host, "studio-film-ready");
    });

    [Fact]
    public Task Many_open_tabs_do_not_stop_a_result_from_opening_in_its_own_tab() => Run((host, studio) =>
    {
        var files = host.Model.Files;
        for (int i = files.Tabs.Count; i < 120; i++) files.NewTab();
        var current = files.Current;
        string before = current.Path;
        studio.Reveal(new StudioOutput(Path.Combine(host.Studio.Folder, "bai.mp4"), DateTime.Now));
        Assert.Equal(121, files.Tabs.Count);
        Assert.NotSame(current, files.Current);
        Assert.Equal(before, current.Path);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Film_export_is_optional_and_reveals_the_project() => Run(async (host, studio) =>
    {
        studio.Show(StudioSection.Video);
        await Host.Until(() => studio.Picture is not null);
        studio.Bloodshot = true;
        studio.BuildCommand.Execute(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        Assert.Contains("--bloodshot", host.Studio.Jobs[0].Item2);
        host.Studio.Say("""{"video":"C:/video.mp4","project":"C:/film/film.json","sheet":"C:/film/sheet.png"}""");
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
        Assert.Equal("C:/video.mp4", studio.Result?.Path);
        string? revealed = null;
        studio.ShowInFiles += path => revealed = path;
        studio.RevealFilmCommand.Execute(null);
        Assert.Equal("C:/film/film.json", revealed);
        studio.DismissResult();
        Assert.False(studio.HasFilm);
    });

    [Fact]
    public Task Words_are_taught_heard_edited_and_dropped() => Run(async (host, studio) =>
    {
        Assert.DoesNotContain(host.Studio.Asked, asked => asked[0] == "words");
        studio.Show(StudioSection.Words);
        await Host.Until(() => studio.Words.Count == 2);
        Assert.False(studio.TeachCommand.CanExecute(null) || studio.HearCommand.CanExecute(null));

        // Nghe được trước khi lưu, bằng giọng đang chọn.
        studio.NewSay = " a hát u ";
        Assert.True(studio.HearCommand.CanExecute(null));
        Assert.False(studio.TeachCommand.CanExecute(null));
        studio.HearCommand.Execute(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        Assert.Equal(["try", "Ngọc Huyền", "--text=a hát u"], host.Studio.Jobs[0].Arguments);
        host.Studio.Say("""{"file": "C:/thu/ahu.mp3"}""");
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
        Assert.Equal(["C:/thu/ahu.mp3"], host.Studio.Played);
        Assert.False(studio.HasResult);

        // Enter trong ô cách đọc là lưu.
        studio.NewWord = "-AHU";
        host.Find<TextBox>("SayBox").Focus();
        host.Press(Key.Enter);
        await Host.Until(() => host.Studio.Jobs.Count == 2);
        Assert.Equal(["teach", "--word=-AHU", "--say=a hát u"], host.Studio.Jobs[1].Arguments);
        host.Studio.OwnWords.Add("""{"word": "-AHU", "say": "a hát u", "own": true}""");
        host.Studio.End();
        await Host.Until(() => studio.Words.Count == 3);
        Assert.Equal(("", ""), (studio.NewWord, studio.NewSay));
        Assert.Contains("“-AHU” đọc là “a hát u”", host.Model.Toast);

        // Từ đi kèm sửa được nhưng không xoá được.
        studio.EditWord(studio.Words[1]);
        Assert.Equal(("BOQ", "bê ô cu"), (studio.NewWord, studio.NewSay));
        studio.DropWordCommand.Execute(studio.Words[1]);
        Host.Settle();
        Assert.Equal(2, host.Studio.Jobs.Count);

        studio.DropWordCommand.Execute(studio.Words[0]);
        await Host.Until(() => host.Studio.Jobs.Count == 3);
        Assert.Equal(["unteach", "--word=-AHU"], host.Studio.Jobs[2].Arguments);
        host.Studio.OwnWords.Clear();
        host.Studio.End();
        await Host.Until(() => studio.Words.Count == 2 && !studio.IsBusy);
        Assert.Equal("Hoàn tác", host.Model.ToastAction);
        host.Model.RunToast();
        await Host.Until(() => host.Studio.Jobs.Count == 4);
        Assert.Equal(["teach", "--word=-AHU", "--say=a hát u"], host.Studio.Jobs[3].Arguments);
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
    });

    [Fact]
    public Task A_refused_word_stays_in_the_boxes_and_a_damaged_dictionary_is_explained() => Run(async (host, studio) =>
    {
        host.Studio.WordsProblem = "Không đọc được từ điển riêng.";
        studio.Show(StudioSection.Words);
        await Host.Until(() => studio.HasFailure);
        Assert.Equal("Không đọc được từ điển riêng.", studio.Failure);
        host.Studio.WordsProblem = null;

        (studio.NewWord, studio.NewSay) = (".", "chấm");
        studio.TeachCommand.Execute(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        host.Studio.Fail("Từ cần sửa phải có chữ.");
        await Host.Until(() => !studio.IsBusy);
        Assert.Equal("Từ cần sửa phải có chữ.", studio.Failure);
        Assert.Equal((".", "chấm"), (studio.NewWord, studio.NewSay));
    });

    [Fact]
    public Task Cloning_needs_a_name_a_sample_and_consent() => Run(async (host, studio) =>
    {
        studio.Show(StudioSection.Voices);
        studio.ToggleAdding();
        Assert.False(studio.EnrollCommand.CanExecute(null));
        studio.VoiceOwner = "Trần Văn Đức";
        studio.Sample = @"C:\mau.wav";
        Assert.False(studio.EnrollCommand.CanExecute(null));
        studio.Consent = @"C:\dong-y.pdf";
        Assert.True(studio.EnrollCommand.CanExecute(null));
        studio.Consent = null;
        studio.IsMine = true;
        Assert.True(studio.EnrollCommand.CanExecute(null));

        studio.EnrollCommand.Execute(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        Assert.Equal(["enroll", "tran-van-duc", "--sample", @"C:\mau.wav", "--owner", "Trần Văn Đức", "--self"], host.Studio.Jobs[0].Arguments);
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
        Assert.Equal("tran-van-duc", studio.Voice!.Id);
        Assert.False(studio.IsAdding || studio.IsMine);

        var made = studio.Voice;
        studio.ForgetCommand.Execute(made);
        await Host.Until(() => host.Studio.Jobs.Count == 2);
        Assert.Equal(["forget", "tran-van-duc"], host.Studio.Jobs[1].Arguments);
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
        Assert.DoesNotContain(made, studio.Voices);
        Assert.Equal("Ngọc Huyền", studio.Voice!.Id);
    });

    /// <summary>Windows giữ tệp đang phát, nên bộ máy không xoá được mẫu giọng nếu tiếng chưa tắt.</summary>
    [Fact]
    public Task Removing_a_voice_first_stops_the_sound() => Run(async (host, studio) =>
    {
        studio.Open(studio.Outputs.OfType<StudioOutput>().Single());
        Assert.True(host.Studio.IsPlaying);
        studio.ForgetCommand.Execute(studio.Voices.Single(voice => voice.Id == "an"));
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        Assert.False(host.Studio.IsPlaying || studio.IsPlaying);
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
    }, host =>
    {
        host.Studio.MoreVoices.Add("""{"id": "an", "about": "Nhân bản · An", "cloned": true}""");
        File.WriteAllText(Path.Combine(host.Studio.Folder, "loi doc.mp3"), "");
    });

    [Fact]
    public Task Built_in_voices_cannot_be_removed() => Run(async (host, studio) =>
    {
        await studio.ForgetAsync(studio.Voices.First(voice => !voice.Cloned));
        Assert.Empty(host.Studio.Jobs);
    });

    [Fact]
    public Task A_trial_plays_at_once_and_opens_outside_when_windows_cannot() => Run(async (host, studio) =>
    {
        string sample = Path.Combine(host.Folder, "thu.mp3");
        File.WriteAllText(sample, "");
        foreach (bool works in new[] { true, false })
        {
            host.Studio.CanPlay = works;
            int before = host.Studio.Jobs.Count;
            studio.TryVoiceCommand.Execute(studio.Voices[2]);
            await Host.Until(() => host.Studio.Jobs.Count == before + 1);
            Assert.Equal(["try", "Thái Sơn"], host.Studio.Jobs[^1].Arguments);
            host.Studio.Say(JsonSerializer.Serialize(new { file = sample }));
            host.Studio.End();
            await Host.Until(() => !studio.IsBusy);
        }
        Assert.Equal([sample], host.Studio.Played);
        Assert.Equal(["thu.mp3"], host.Files.Opened);
        Assert.Null(studio.Result);
    });

    [Fact]
    public Task Removing_a_video_takes_its_companions_along() => Run(async (host, studio) =>
    {
        var video = studio.Outputs.OfType<StudioOutput>().Single();
        Assert.True(video.IsVideo);
        await studio.RemoveAsync(video);
        Assert.Equal(["bai.jpg", "bai.mp4", "bai.mp4.json", "bai.srt"], host.Files.Recycled.Order());
        Assert.True(studio.NoOutputs);
    }, host => { foreach (string ending in new[] { ".mp4", ".srt", ".jpg", ".mp4.json", ".json" }) File.WriteAllText(Path.Combine(host.Studio.Folder, "bai" + ending), ""); });

    [Fact]
    public Task A_result_can_be_shown_in_the_files_page() => Run(async (host, studio) =>
    {
        studio.Reveal(studio.Outputs.OfType<StudioOutput>().Single());
        Assert.True(host.Model.IsFiles);
        await Host.Until(() => host.Model.Files.Current.Selected is [{ Name: "loi doc.mp3" }]);
        host.Model.Files.Dispose();
    }, host => File.WriteAllText(Path.Combine(host.Studio.Folder, "loi doc.mp3"), ""));

    [Theory]
    [InlineData("Bảo ôn ống gió: dày 25 mm, tầng 6 / khu B", "Bảo ôn ống gió dày 25 mm tầng")]
    [InlineData("??? !!!", "Lời đọc")]
    [InlineData("../../ra-ngoai", "ra-ngoai")]
    public void File_names_come_from_the_first_words(string text, string expected) => Assert.Equal(expected, StudioViewModel.Slug(text));

    [Theory]
    [InlineData("Trần Văn Đức", "tran-van-duc")]
    [InlineData("  Ms. O'Neil ", "ms-o-neil")]
    [InlineData("李", "giong")]
    public void Voice_ids_are_plain(string owner, string expected) => Assert.Equal(expected, StudioViewModel.VoiceId(owner));

    [Fact]
    public async Task The_real_engine_answers_and_explains_errors()
    {
        string? root = LocalStudio.FindRoot(AppContext.BaseDirectory);
        Assert.NotNull(root);
        Assert.SkipUnless(File.Exists(Path.Combine(root, ".venv", "Scripts", "python.exe")), "Máy này chưa có .venv của Windows");
        var studio = new LocalStudio();
        var cancel = TestContext.Current.CancellationToken;
        List<string> kinds = [];
        await foreach (var line in studio.RunAsync("tutorial", ["kinds"], null, cancel)) kinds.Add(line.GetProperty("id").GetString()!);
        Assert.Contains("huong-dan", kinds);
        var problem = await Assert.ThrowsAsync<StudioProblem>(async () =>
        {
            await foreach (var _ in studio.RunAsync("tutorial", ["preview", "khong-co.json", "--out", "a.png"], null, cancel)) { }
        });
        Assert.Contains("Không đọc được bài khong-co.json", problem.Message);
    }

    /// <summary>Đọc thành tiếng, phát trong ứng dụng và dừng giữa chừng bằng bộ máy thật, nên cần máy đã cài giọng.</summary>
    [Fact]
    public async Task The_real_engine_reads_plays_and_stops_cleanly()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("XE_STUDIO_REAL") == "1", "Đặt XE_STUDIO_REAL=1 trên máy đã cài giọng đọc");
        string folder = Directory.CreateTempSubdirectory("xe-that-").FullName;
        string made = Path.Combine(folder, "Lời đọc thử.mp3"), stopped = Path.Combine(folder, "dừng.mp3");
        static string[] Leftovers() => Directory.GetDirectories(Path.GetTempPath(), "xe-studio-*");
        var studio = new LocalStudio();
        string[] before = Leftovers();
        try
        {
            List<double> shares = [];
            await foreach (var line in studio.RunAsync("voice", ["read", "--voice", "Ngọc Huyền", "--out", made], "Câu thứ nhất. Câu thứ hai.", TestContext.Current.CancellationToken))
                if (line.TryGetProperty("progress", out var share)) shares.Add(share.GetDouble());
            Assert.Equal([0.5, 1], shares);
            Assert.True(new FileInfo(made).Length > 10_000);
            bool played = false;
            // Giống luồng giao diện của ứng dụng.
            var window = new Thread(() => { played = studio.Play(made); studio.StopPlaying(); });
            if (OperatingSystem.IsWindows()) window.SetApartmentState(ApartmentState.STA);
            window.Start();
            window.Join();
            Assert.True(played);

            using var stop = new CancellationTokenSource();
            int Engines() => System.Diagnostics.Process.GetProcessesByName("python").Length;
            int running = Engines();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                await foreach (var line in studio.RunAsync("voice", ["read", "--voice", "Ngọc Huyền", "--out", stopped], string.Concat(Enumerable.Repeat("Một câu dài để kịp dừng. ", 60)), stop.Token))
                    if (line.TryGetProperty("progress", out _)) stop.Cancel();
            });
            Assert.False(File.Exists(stopped));
            for (int i = 0; i < 60 && (Leftovers().Length > before.Length || Engines() > running); i++) await Task.Delay(250, TestContext.Current.CancellationToken);
            Assert.Equal(before, Leftovers());
            Assert.True(Engines() <= running, "Còn tiến trình chạy ngầm sau khi dừng");
        }
        finally { Directory.Delete(folder, true); }
    }
}
