using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using XEnterprise.Launch;
using XEnterprise.Services;
using XEnterprise.Typing;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

static class Fence
{
    /// <summary>Đặt trước mọi bài kiểm: chỉ ghi được trong các thư mục tạm “xe-…” do bài kiểm tạo.</summary>
    [ModuleInitializer]
    internal static void Raise() => LocalFiles.OnlyUnder = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "xe-"));
}

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia().UseHarfBuzz().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Model giả: bài test tự đẩy từng mẩu, nên không phụ thuộc thời gian.</summary>
sealed class FakeChat : IChatClient
{
    public List<ModelInfo> Models { get; } =
        [new("qwen-a", "Qwen3.5 9B", "9B  ·  Q5_K_M  ·  6,6 GB", true), new("gemma-b", "Gemma 4 26B A4B", "26B-A4B  ·  Q4_K_M  ·  18 GB", false)];
    public string? Problem { get; set; }
    public bool Unreachable { get; set; } = true;
    public List<IReadOnlyList<ChatTurn>> Requests { get; } = [];
    public List<string> RequestedModels { get; } = [];
    public int ModelQueries { get; private set; }
    public Channel<ChatChunk> Answer { get; private set; } = Channel.CreateUnbounded<ChatChunk>();

    /// <summary>Đặt vào để danh sách model chỉ trả lời khi bài kiểm cho phép.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public async Task<IReadOnlyList<ModelInfo>> ListModelsAsync(string server, CancellationToken cancel)
    {
        ModelQueries++;
        if (Gate is { } gate) await gate.Task;
        return Problem is null ? [.. Models] : throw new ChatException(Problem) { Unreachable = Unreachable };
    }

    public async IAsyncEnumerable<ChatChunk> ChatAsync(string server, string model, IReadOnlyList<ChatTurn> turns,
        [EnumeratorCancellation] CancellationToken cancel)
    {
        Requests.Add(turns);
        RequestedModels.Add(model);
        var answer = Answer = Channel.CreateUnbounded<ChatChunk>();
        await foreach (var chunk in answer.Reader.ReadAllAsync(cancel)) yield return chunk;
    }

    public void Say(string text) => Answer.Writer.TryWrite(new ChatChunk(Text: text));
    public void Think(string text) => Answer.Writer.TryWrite(new ChatChunk(Reasoning: text));
    public void End(int tokens = 100, string finish = "stop")
    {
        Answer.Writer.TryWrite(new ChatChunk(Finish: finish, Tokens: tokens));
        Answer.Writer.Complete();
    }
    public void Fail(string message) => Answer.Writer.Complete(new ChatException(message));
}

sealed class FakeSystem : ISystemTyping
{
    public bool Running { get; set; }
    public bool Vietnamese { get; set; } = true;
    public string Words { get; set; } = "";
    public string Rules() => Words;
}

/// <summary>Cửa sổ thật của ứng dụng, chạy không màn hình với dữ liệu trong thư mục tạm.</summary>
sealed class Host : IDisposable
{
    static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));

    readonly bool ownsFolder;
    public FakeChat Chat { get; }
    public FakeSystem System { get; } = new();
    public FakeFiles Files { get; } = new();
    public FakeStudio Studio { get; } = new();
    public FakeLauncher Launcher { get; } = new();
    public string LaunchFolder => Path.Combine(Folder, "x-launch");
    public string Folder { get; }
    public MainViewModel Model { get; }
    public MainWindow Window { get; }
    public TextBox Composer => Find<TextBox>("Composer");

    Host(double width, double height, string? folder, Action<Host>? prepare, AppPage page, bool standalone)
    {
        ownsFolder = folder is null;
        Folder = folder ?? Directory.CreateTempSubdirectory("xe-test-").FullName;
        Chat = new FakeChat();
        prepare?.Invoke(this);
        Model = ((App)Application.Current!).Compose(Chat, new Storage(Folder), System, Files, Studio, new ProjectBook(LaunchFolder), Launcher, standalone ? page : null);
        Model.ShowPage(page);
        Window = new MainWindow { DataContext = Model, Width = width, Height = height };
        if (Environment.GetEnvironmentVariable("XE_SHOTS_SCALE") == "2") Window.SetRenderScaling(2);
        Window.Show();
        Settle();
    }

    public static Task Run(Func<Host, Task> test, double width = 1180, double height = 780, string? folder = null,
        Action<Host>? prepare = null, AppPage page = AppPage.Chat, bool standalone = false) => Session.Dispatch(async () =>
    {
        using var host = new Host(width, height, folder, prepare, page, standalone);
        await test(host);
        return true;
    }, TestContext.Current.CancellationToken);

    public static Task Run(Action<Host> test, double width = 1180, double height = 780, string? folder = null,
        Action<Host>? prepare = null, AppPage page = AppPage.Chat, bool standalone = false) => Run(host => { test(host); return Task.CompletedTask; }, width, height, folder, prepare, page, standalone);

    public T Find<T>(string name) where T : Control =>
        Window.GetVisualDescendants().OfType<T>().First(control => control.Name == name);

    public static void Settle()
    {
        for (int i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    /// <summary>Chờ hộp x-workspaces đọc xong thư mục. Nó đọc ngoài luồng giao diện.</summary>
    public static void Listed(Window window)
    {
        for (int i = 0; i < 1000 && window is XDataWindow { IsReading: true }; i++) { Thread.Sleep(5); Settle(); }
        Assert.False(window is XDataWindow { IsReading: true }, "Hộp x-workspaces đọc quá lâu");
        Settle();
    }

    /// <summary>Chờ việc bất đồng bộ của giao diện, có giới hạn.</summary>
    /// <param name="seconds">Chỉ nới cho việc nặng thật, như nén nhiều ảnh lớn trên máy CI chậm.</param>
    public static async Task Until(Func<bool> done, int seconds = 3)
    {
        for (int i = 0; i < seconds * 100 && !done(); i++) { await Task.Delay(10); Settle(); }
        Assert.True(done(), "Quá thời gian chờ");
        Settle();
    }

    /// <summary>Gõ như bàn phím: mỗi chữ có KeyDown rồi TextInput. \b là Backspace.</summary>
    public void Type(string keys)
    {
        foreach (char c in keys)
        {
            if (c == '\b') { Press(Key.Back); continue; }
            var key = char.IsAsciiLetter(c) ? Enum.Parse<Key>(char.ToUpperInvariant(c).ToString()) :
                c == ' ' ? Key.Space : char.IsAsciiDigit(c) ? Key.D0 + (c - '0') : Key.None;
            var modifiers = char.IsAsciiLetterUpper(c) ? RawInputModifiers.Shift : RawInputModifiers.None;
            Window.KeyPress(key, modifiers, PhysicalKey.None, c.ToString());
            Window.KeyTextInput(c.ToString());
            Window.KeyRelease(key, modifiers, PhysicalKey.None, c.ToString());
        }
        Settle();
    }

    public void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.KeyPress(key, modifiers, PhysicalKey.None, null);
        Window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        Settle();
    }

    /// <summary>Bấm chuột thật vào giữa một thứ đang hiện.</summary>
    public void Click(Control control)
    {
        var root = TopLevel.GetTopLevel(control)!;
        var point = control.TranslatePoint(new(control.Bounds.Width / 2, control.Bounds.Height / 2), root)!.Value;
        root.MouseDown(point, MouseButton.Left);
        root.MouseUp(point, MouseButton.Left);
        Settle();
    }

    public void Shot(string name)
    {
        if (Environment.GetEnvironmentVariable("XE_SHOTS") is not { Length: > 0 } folder) return;
        Settle();
        Directory.CreateDirectory(folder);
        using WriteableBitmap? frame = Window.CaptureRenderedFrame();
        frame!.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
    }

    public void Dispose()
    {
        Window.Close();
        Settle();
        if (ownsFolder) Directory.Delete(Folder, recursive: true);
    }
}
