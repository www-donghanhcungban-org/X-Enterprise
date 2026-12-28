using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.Input;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using XEnterprise.Services;
using XTyping;

namespace XEnterprise.Tests;

/// <summary>Máy chủ HTTP tối thiểu trên loopback, trả đúng những gì LM Studio trả.</summary>
sealed class TinyServer : IDisposable
{
    readonly TcpListener listener = new(IPAddress.Loopback, 0);
    public List<string> Requests { get; } = [];
    public string Address => "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;

    /// <param name="missing">Số byte hứa mà không gửi, như máy chủ tắt giữa lúc đang trả lời.</param>
    public TinyServer(Func<string, (int Status, string Body)> reply, int missing = 0)
    {
        listener.Start();
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var buffer = new byte[65536];
                    var text = new StringBuilder();
                    int need = -1;
                    while (need < 0 || Encoding.UTF8.GetByteCount(text.ToString()) < need)
                    {
                        int n = await stream.ReadAsync(buffer);
                        if (n == 0) break;
                        text.Append(Encoding.UTF8.GetString(buffer, 0, n));
                        string all = text.ToString();
                        int end = all.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                        if (end < 0) continue;
                        var length = all[..end].Split("\r\n").FirstOrDefault(h => h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
                        need = end + 4 + (length is null ? 0 : int.Parse(length[15..], System.Globalization.CultureInfo.InvariantCulture));
                    }
                    lock (Requests) Requests.Add(text.ToString());
                    var (status, body) = reply(text.ToString().Split(' ')[1]);
                    byte[] data = Encoding.UTF8.GetBytes(body);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} X\r\nContent-Length: {data.Length + missing}\r\nConnection: close\r\n\r\n"));
                    await stream.WriteAsync(data);
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or IOException) { }
        });
    }
    public void Dispose() => listener.Stop();
}

public class ServiceTests
{
    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    static async Task<List<ChatChunk>> Read(TinyServer server)
    {
        using var client = new LmStudioClient();
        var chunks = new List<ChatChunk>();
        await foreach (var chunk in client.ChatAsync(server.Address, "m", [new("user", "Chào")], Cancel)) chunks.Add(chunk);
        return chunks;
    }

    [Theory]
    [InlineData("http://127.0.0.1:1234", "http://127.0.0.1:1234/")]
    [InlineData("localhost:5000/v1", "http://localhost:5000/")]
    [InlineData(" http://[::1]:1234/ ", "http://[::1]:1234/")]
    [InlineData("http://192.168.1.5:1234", null)]
    [InlineData("http://127.0.0.1.evil.example", null)]
    [InlineData("http://127.0.0.1@evil.example", null)]
    [InlineData("http://user:x@127.0.0.1:1234", null)]
    [InlineData("file:///etc/passwd", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Only_this_machine_is_accepted(string? text, string? expected) =>
        Assert.Equal(expected, LmStudioClient.ParseServer(text)?.ToString());

    [Fact]
    public async Task Native_list_names_loaded_models_and_skips_embeddings()
    {
        using var server = new TinyServer(_ => (200, """
            {"models":[{"type":"embedding","key":"nomic"},
             {"type":"llm","key":"qwen/9b","display_name":"Qwen3.5 9B","params_string":"9B","quantization":{"name":"Q5_K_M"},
              "size_bytes":6600000000,"loaded_instances":[{"id":"xe-qwen35-9b","config":{}}]},
             {"type":"llm","key":"moi","display_name":"Mới","params_string":null,"quantization":null,"loaded_instances":[]}]}
            """));
        using var client = new LmStudioClient();
        var models = await client.ListModelsAsync(server.Address, Cancel);
        Assert.Equal([new("xe-qwen35-9b", "Qwen3.5 9B", "9B  ·  Q5_K_M  ·  6,6 GB", true), new("moi", "Mới", "", false)], models);
    }

    [Theory]
    [InlineData(404, "Not found")]
    [InlineData(200, """{"error":"Unexpected endpoint or method."}""")]
    public async Task Older_versions_fall_back_to_the_openai_list(int status, string body)
    {
        using var server = new TinyServer(path => path == "/v1/models"
            ? (200, """{"data":[{"id":"qwen"},{"id":"text-embedding-nomic"}]}""") : (status, body));
        using var client = new LmStudioClient();
        Assert.Equal("qwen", Assert.Single(await client.ListModelsAsync(server.Address, Cancel)).Id);
    }

    [Fact]
    public async Task A_closed_port_is_reported_in_plain_words()
    {
        string address;
        using (var server = new TinyServer(_ => (200, ""))) address = server.Address;
        using var client = new LmStudioClient();
        var error = await Assert.ThrowsAsync<ChatException>(() => client.ListModelsAsync(address, Cancel));
        Assert.Equal("Chưa kết nối được LM Studio.", error.Message);
    }

    [Fact]
    public async Task Stream_reads_reasoning_text_and_usage()
    {
        using var server = new TinyServer(_ => (200, """
            : ping

            data: {"choices":[{"delta":{"role":"assistant","reasoning_content":"nghĩ"}}]}

            data: {"choices":[{"delta":{"reasoning":" tiếp"}}]}

            data: {"choices":[{"delta":{"content":"Chào bạn"}}]}

            data: {"choices":[{"delta":{},"finish_reason":"stop"}]}

            data: {"choices":[],"usage":{"completion_tokens":7}}

            data: [DONE]

            """));
        var chunks = await Read(server);
        Assert.Equal("nghĩ tiếp", string.Concat(chunks.Select(c => c.Reasoning)));
        Assert.Equal("Chào bạn", string.Concat(chunks.Select(c => c.Text)));
        Assert.Equal(7, chunks[^1].Tokens);
        using var sent = JsonDocument.Parse(server.Requests[0].Split("\r\n\r\n")[1]);
        Assert.Equal("Chào", sent.RootElement.GetProperty("messages")[0].GetProperty("content").GetString());
        Assert.True(sent.RootElement.GetProperty("stream").GetBoolean());
    }

    [Theory]
    [InlineData(200, "data: {\"choices\":[{\"delta\":{\"content\":\"nửa\"}}]}\n\n", "dừng giữa chừng")]
    [InlineData(200, "event: error\ndata: {\"error\":{\"message\":\"boom\"}}\n\n", "boom")]
    [InlineData(400, "{\"error\":{\"message\":\"exceeds context length\"}}", "ngữ cảnh")]
    [InlineData(500, "<html>", "không cho biết lý do")]
    [InlineData(401, "{}", "LM_API_TOKEN")]
    [InlineData(302, "", "không cho biết lý do")]
    public async Task Broken_answers_become_errors(int status, string body, string expected)
    {
        using var server = new TinyServer(_ => (status, body));
        Assert.Contains(expected, (await Assert.ThrowsAsync<ChatException>(() => Read(server))).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(500)]
    public async Task An_error_answer_cut_short_is_still_an_error(int status)
    {
        using var server = new TinyServer(_ => (status, "{\"error\":"), missing: 50);
        Assert.Contains("Mất kết nối với LM Studio", (await Assert.ThrowsAsync<ChatException>(() => Read(server))).Message, StringComparison.Ordinal);
    }

    /// <summary>Máy chủ tương thích để trống số đo bằng null, hoặc trả phần tử không phải object.</summary>
    [Theory]
    [InlineData("null")]
    [InlineData("\"6600000000\"")]
    [InlineData("[]")]
    public void A_measure_that_is_not_a_number_is_left_out(string value)
    {
        Assert.Equal([new("a", "A", "", false)], LmStudioClient.ParseNative("{\"models\":[7,null,{\"type\":\"llm\",\"key\":\"a\",\"display_name\":\"A\",\"size_bytes\":" + value + "}]}")!);
        Assert.Equal(new ChatChunk(Text: "chào"), LmStudioClient.ParseChunk("{\"choices\":[{\"delta\":{\"content\":\"chào\"}}],\"usage\":{\"completion_tokens\":" + value + "}}"));
        Assert.Equal(new ChatChunk(), LmStudioClient.ParseChunk("{\"choices\":[" + value + "]}"));
    }

    /// <summary>Tệp cài đặt giữ tab, thư mục ghim và lời dặn. Không đọc được thì cũng không được ghi đè mất.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"Pins\":\"C:/A\"}")]
    public void Unreadable_settings_are_kept_before_the_first_save(string text)
    {
        string folder = Directory.CreateTempSubdirectory("xe-test-").FullName, file = Path.Combine(folder, "settings.json");
        try
        {
            File.WriteAllText(file, text);
            var storage = new Storage(folder);
            var settings = storage.LoadSettings();
            Assert.Equal(text, File.ReadAllText(file));
            Assert.True(storage.Save(settings));
            Assert.True(storage.Save(settings));
            Assert.Equal(text, File.ReadAllText(Assert.Single(Directory.GetFiles(folder, "settings.hong-*.json"))));
            // Tệp mới đọc được, nên lần mở sau không giữ thêm bản nào.
            storage = new Storage(folder);
            Assert.True(storage.Save(storage.LoadSettings()));
            Assert.Single(Directory.GetFiles(folder, "settings.hong-*.json"));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void One_bad_setting_does_not_drop_the_others()
    {
        string folder = Directory.CreateTempSubdirectory("xe-test-").FullName;
        try
        {
            // Bản mới hơn có trang mà bản này chưa biết.
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{"Page":"TrangMoi","Instructions":"giữ lời dặn","TextSize":18,"Tiles":true}""");
            var settings = new Storage(folder).LoadSettings();
            Assert.Equal((AppPage.Files, "giữ lời dặn", 18, true), (settings.Page, settings.Instructions, settings.TextSize, settings.Tiles));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Settings_held_by_another_program_are_waited_for_and_never_overwritten()
    {
        string folder = Directory.CreateTempSubdirectory("xe-test-").FullName, file = Path.Combine(folder, "settings.json");
        try
        {
            new Storage(folder).Save(new Settings { Instructions = "giữ" });
            // Phần mềm diệt virus giữ tệp một nhịp rồi thả.
            var held = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
            var letting = Task.Run(async () => { await Task.Delay(60); held.Dispose(); }, Cancel);
            Assert.Equal("giữ", new Storage(folder).LoadSettings().Instructions);
            await letting;

            var storage = new Storage(folder);
            Settings settings;
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                settings = storage.LoadSettings();
                if (OperatingSystem.IsWindows()) Assert.False(storage.Save(settings));
            }
            storage.Save(settings);
            Assert.Contains("giữ", File.ReadAllText(Assert.Single(Directory.GetFiles(folder, "settings.hong-*.json"))), StringComparison.Ordinal);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Damaged_settings_fall_back_to_safe_values()
    {
        string folder = Directory.CreateTempSubdirectory("xe-test-").FullName;
        try
        {
            var storage = new Storage(folder);
            foreach (string text in new[] { "{", "null", """{"Server":"http://evil.example","TextSize":900,"Instructions":null}""" })
            {
                File.WriteAllText(Path.Combine(folder, "settings.json"), text);
                var settings = storage.LoadSettings();
                Assert.Equal(LmStudioClient.DefaultServer, settings.Server);
                Assert.InRange(settings.TextSize, 12, 22);
                Assert.NotNull(settings.Instructions);
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Day_groups_follow_the_local_calendar()
    {
        var now = new DateTimeOffset(2026, 12, 22, 0, 30, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 22)));
        Assert.Equal("Hôm nay", Vietnamese.DayGroup(now.AddMinutes(-20), now));
        Assert.Equal("Hôm qua", Vietnamese.DayGroup(now.AddMinutes(-40), now));
        Assert.Equal("Hôm nay", Vietnamese.DayGroup(now.AddHours(5), now)); // đồng hồ máy bị chỉnh lùi
        Assert.Equal("Cũ hơn", Vietnamese.DayGroup(now.AddDays(-90), now));
    }

    /// <summary>Lõi chép sang .NET 10 vẫn ghép như bản .NET Framework (mẫu lấy từ tests/Tests.cs của X-typing).</summary>
    [Theory]
    [InlineData("nguwowif", "người")] [InlineData("nguoifw", "người")] [InlineData("tienges", "tiếng")]
    [InlineData("xooong", "xoong")] [InlineData("huow", "huơ")] [InlineData("khuawngs", "khuắng")]
    [InlineData("gieengs", "giếng")] [InlineData("quyeets", "quyết")] [InlineData("THUWOWR", "THUỞ")]
    [InlineData("nghieejp", "nghiệp")] [InlineData("reset", "reset")] [InlineData("Quynhf", "Quỳnh")]
    public void Engine_behaves_the_same_on_modern_dotnet(string keys, string word) =>
        Assert.Equal(word, new Bilingual().Choose(keys));
}

[Collection("ui")]
public class ContrastTests
{
    static double Ratio(Color front, Color back)
    {
        double a = Luminance(front), b = Luminance(back);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>Chữ đang bôi chọn cũng phải đọc được: theme gốc giữ màu chữ cũ trên nền màu nhấn.</summary>
    [Theory]
    [InlineData(ThemeChoice.Dark)]
    [InlineData(ThemeChoice.Light)]
    public Task Selected_text_meets_wcag_aa(ThemeChoice theme) => Host.Run(host =>
    {
        host.Model.Options.ThemeIndex = (int)theme;
        host.Model.Launch.Add();
        host.Model.ToggleSettings();
        Host.Settle();
        var boxes = host.Window.GetVisualDescendants().OfType<TextBox>().ToArray();
        Assert.True(boxes.Length > 5);
        Assert.All(boxes, box =>
        {
            var back = Assert.IsType<ISolidColorBrush>(box.SelectionBrush, exactMatch: false);
            var front = Assert.IsType<ISolidColorBrush>(box.SelectionForegroundBrush ?? box.Foreground, exactMatch: false);
            Assert.Equal(1, back.Opacity);
            Assert.True(Ratio(front.Color, back.Color) >= 4.5, $"{AutomationProperties.GetName(box)}: {front.Color} trên {back.Color}");
        });
    });

    static double Luminance(Color c)
    {
        static double Part(byte v) { double s = v / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
    }

    [Fact]
    public Task Text_and_controls_meet_wcag_aa() => Host.Run(host =>
    {
        // Theme gốc từng làm mờ chữ gợi ý còn một nửa, nên bảng màu đạt mà mắt vẫn khó đọc.
        Assert.All(host.Window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Name == "PART_Placeholder"),
            text => Assert.Equal(1, text.Opacity));
        foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
        {
            Color Of(string key) => Application.Current!.TryGetResource(key, theme, out var value)
                ? ((ISolidColorBrush)value!).Color : throw new KeyNotFoundException(key);
            void Check(string front, string back, double least)
            {
                double ratio = Ratio(Of(front), Of(back));
                Assert.True(ratio >= least, $"{theme}: {front} trên {back} chỉ đạt {ratio:0.00}, cần {least}");
            }
            foreach (string back in new[] { "Page", "Side", "Raised", "Hover", "Picked" })
                foreach (string front in new[] { "Ink", "InkSoft", "InkFaint", "Mint", "Danger" }) Check(front, back, 4.5);
            Check("OnMint", "Mint", 4.5);
            Check("OnMint", "MintHover", 4.5);
            Check("Mint", "MintTint", 4.5);
            Check("OnMint", "Danger", 4.5);
            foreach (string back in new[] { "WarnTint", "Page", "Raised" }) Check("Warn", back, 4.5);
            Check("Warn", "Side", 3);
            Check("LineStrong", "Page", 3);
            Check("LineStrong", "Raised", 3);
        }
    });

    [Fact]
    public Task Page_buttons_change_the_page() => Host.Run(host =>
    {
        // Lệnh từng nhận nhầm kiểu tham số: cả bốn nút bị khoá mà bản dựng vẫn xanh.
        foreach (var (name, page) in new[] { ("Studio", AppPage.Studio), ("X-Launch", AppPage.Launch), ("Tệp", AppPage.Files), ("Trò chuyện", AppPage.Chat) })
        {
            var button = host.Window.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("page") && AutomationProperties.GetName(b) == name);
            var point = button.TranslatePoint(new(button.Bounds.Width / 2, button.Bounds.Height / 2), host.Window)!.Value;
            host.Window.MouseDown(point, MouseButton.Left);
            host.Window.MouseUp(point, MouseButton.Left);
            Host.Settle();
            Assert.Equal(page, host.Model.Page);
        }
    });

    [Fact]
    public async Task A_second_start_calls_the_first_window()
    {
        string name = "X-Explorer-bai-" + Guid.NewGuid().ToString("N")[..8];
        Assert.False(SingleWindow.Hand(name, "launch"));
        List<string> asked = [];
        using var stop = new CancellationTokenSource();
        var listening = SingleWindow.ListenAsync(name, asked.Add, stop.Token);
        SingleWindow.Opened(name);
        // Chạy ở luồng khác như một tiến trình khác. Gọi được nhiều lần, không chỉ lần đầu.
        foreach (string page in new[] { "launch", "", "files" }) Assert.True(await Task.Run(() => SingleWindow.Hand(name, page), TestContext.Current.CancellationToken));
        Assert.Equal(["launch", "", "files"], asked);
        stop.Cancel();
        await listening;
        // Cửa sổ cũ treo, không trả lời: vẫn mở cửa sổ mới, và không bắt chờ như khi có cửa sổ đang khởi động.
        long since = Environment.TickCount64;
        Assert.False(await Task.Run(() => SingleWindow.Hand(name, ""), TestContext.Current.CancellationToken));
        Assert.InRange(Environment.TickCount64 - since, 0, 15000);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Windows_denied_handoff_stops_without_claiming_the_window(int deniedAt)
    {
        if (!OperatingSystem.IsWindows()) return;
        string name = "XE-test-" + Guid.NewGuid().ToString("N");
        int attempts = 0;
        using (new Mutex(false, @"Local\" + name))
        {
            Assert.Throws<UnauthorizedAccessException>(() => SingleWindow.Hand(name, "files", (_, _, _) =>
            {
                if (++attempts == deniedAt) throw new UnauthorizedAccessException();
                return false;
            }));
        }
        Assert.Equal(deniedAt, attempts);
        using var main = new Mutex(false, @"Local\" + name, out bool free);
        using var mark = new Mutex(false, @"Local\" + name + "-dang-mo", out bool idle);
        Assert.True(free && idle);
    }

    /// <summary>Trên Linux, lời gọi có thể rơi vào ống vừa phục vụ xong và sắp đóng. Phải gọi lại, không mở cửa sổ thứ hai.</summary>
    [Fact]
    public async Task A_call_dropped_by_the_first_window_is_made_again()
    {
        string name = "X-Explorer-bai-" + Guid.NewGuid().ToString("N")[..8];
        Assert.False(SingleWindow.Hand(name, ""));
        List<string> asked = [];
        using var stop = new CancellationTokenSource();
        Task<bool> calling;
        using (var closing = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
        {
            calling = Task.Run(() => SingleWindow.Hand(name, "launch"), TestContext.Current.CancellationToken);
            // Nếu hệ điều hành từ chối kết nối, bên gọi đã kết thúc và không còn ai mở ống.
            var connected = closing.WaitForConnectionAsync(TestContext.Current.CancellationToken);
            await Task.WhenAny(connected, calling);
            if (calling.IsFaulted || calling.IsCanceled) await calling;
            Assert.True(connected.IsCompleted, "Bên gọi đã kết thúc trước khi kết nối được với named pipe. Kiểm tra quyền IPC.");
            await connected;
        }
        var listening = SingleWindow.ListenAsync(name, asked.Add, stop.Token);
        Assert.True(await calling);
        Assert.Equal(["launch"], asked);
        stop.Cancel();
        await listening;
    }

    /// <summary>
    /// Cửa sổ cũ đã đóng nhưng tiến trình còn chờ Windows chép xong, nên vẫn giữ tên mà không trả lời.
    /// Cửa sổ mở trong lúc đó phải giữ tên tiếp, không thì tiến trình cũ thoát là lần mở sau ra thêm một cửa sổ.
    /// </summary>
    [Fact]
    public async Task A_window_opened_beside_a_leaving_one_takes_over_the_name()
    {
        string name = "X-Explorer-bai-" + Guid.NewGuid().ToString("N")[..8];
        List<string> asked = [];
        using var stop = new CancellationTokenSource();
        Task listening;
        using (new Mutex(false, @"Local\" + name))
        {
            Assert.False(await Task.Run(() => SingleWindow.Hand(name, ""), TestContext.Current.CancellationToken));
            listening = SingleWindow.ListenAsync(name, asked.Add, stop.Token);
        }
        Assert.True(await Task.Run(() => SingleWindow.Hand(name, "files"), TestContext.Current.CancellationToken));
        Assert.Equal(["files"], asked);
        stop.Cancel();
        await listening;
    }

    /// <summary>Tiến trình cũ còn chờ chép mà người dùng bấm mở hai lần liền: chỉ được ra một cửa sổ.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(4000)] // máy chậm: cửa sổ mới khởi động lâu hơn một lượt hỏi
    public async Task Two_quick_starts_beside_a_leaving_window_open_only_one(int startup)
    {
        string name = "X-Explorer-bai-" + Guid.NewGuid().ToString("N")[..8];
        List<string> asked = [];
        using var stop = new CancellationTokenSource();
        using (new Mutex(false, @"Local\" + name))
        {
            Task<bool>[] starts = [.. new[] { "a", "b" }.Select(page => Task.Run(() => SingleWindow.Hand(name, page), TestContext.Current.CancellationToken))];
            var winner = await Task.WhenAny(starts);
            Assert.False(await winner);
            await Task.Delay(startup, TestContext.Current.CancellationToken);
            Task listening = SingleWindow.ListenAsync(name, asked.Add, stop.Token);
            Assert.True(await starts.Single(start => start != winner));
            // Lượt hỏi đầu có thể hết giờ đúng lúc bên kia vừa nghe, nên cửa sổ được gọi lên hai lần. Vẫn chỉ một cửa sổ.
            Assert.Single(asked.Distinct());
            stop.Cancel();
            await listening;
        }
    }

    /// <summary>Cửa sổ đã nhận ống nhưng còn bận vẽ khung đầu thì chưa trả lời. Lần bấm thứ hai phải chờ, không mở thêm.</summary>
    [Fact]
    public async Task A_window_busy_with_its_first_frame_is_waited_for()
    {
        string name = "X-Explorer-bai-" + Guid.NewGuid().ToString("N")[..8];
        Assert.False(SingleWindow.Hand(name, ""));
        List<string> asked = [];
        using var stop = new CancellationTokenSource();
        Task<bool> calling;
        // Ống đã có mà không ai đọc, lâu hơn một lượt hỏi.
        using (new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
        {
            calling = Task.Run(() => SingleWindow.Hand(name, "files"), TestContext.Current.CancellationToken);
            await Task.Delay(4500, TestContext.Current.CancellationToken);
            Assert.False(calling.IsCompleted);
        }
        Task listening = SingleWindow.ListenAsync(name, asked.Add, stop.Token);
        SingleWindow.Opened(name);
        Assert.True(await calling);
        Assert.Equal(["files"], asked.Distinct());
        stop.Cancel();
        await listening;
    }

    /// <summary>Luồng giao diện đã dừng thì việc hẹn lại không bao giờ chạy, nên ống phải đóng mà không cần nó.</summary>
    [Fact]
    public async Task A_window_that_stopped_listening_frees_the_pipe_at_once()
    {
        string name = "X-Explorer-bai-" + Guid.NewGuid().ToString("N")[..8];
        using var gone = new CancellationTokenSource();
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DeadContext());
        try { _ = SingleWindow.ListenAsync(name, _ => { }, gone.Token); }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
        gone.Cancel();

        List<string> asked = [];
        using var stop = new CancellationTokenSource();
        Task listening = SingleWindow.ListenAsync(name, asked.Add, stop.Token);
        // Hand chỉ hỏi ống khi đã có người giữ tên.
        using (new Mutex(false, @"Local\" + name))
            Assert.True(await Task.Run(() => SingleWindow.Hand(name, "files"), TestContext.Current.CancellationToken));
        Assert.Equal(["files"], asked);
        stop.Cancel();
        await listening;
    }

    sealed class DeadContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
    }

    [Fact]
    public Task Settings_that_could_not_be_read_are_reported() => Host.Run(host =>
    {
        Assert.Contains("settings.hong-", host.Model.Toast, StringComparison.Ordinal);
        Assert.Contains(host.Folder, host.Model.Toast, StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(host.Folder, "settings.hong-*.json"));
    }, prepare: host => File.WriteAllText(Path.Combine(host.Folder, "settings.json"), "{"));

    [Theory]
    [InlineData("launch", AppPage.Launch)]
    [InlineData("Files", AppPage.Files)]
    [InlineData("3", AppPage.Chat)]
    [InlineData("la", AppPage.Chat)]
    [InlineData("", AppPage.Chat)]
    public Task A_page_can_be_named_from_outside(string name, AppPage expected) => Host.Run(host =>
    {
        host.Model.ShowPage(name);
        Assert.Equal(expected, host.Model.Page);
    });

    [Fact]
    public void Only_a_leading_page_option_counts()
    {
        Assert.Equal("launch", Program.PageOf(["--page", "launch"]));
        Assert.Equal("", Program.PageOf(["--page"]));
        Assert.Equal("", Program.PageOf([]));
    }
}
