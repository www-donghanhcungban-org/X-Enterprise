using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.Input;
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

    public TinyServer(Func<string, (int Status, string Body)> reply)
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
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} X\r\nContent-Length: {data.Length}\r\nConnection: close\r\n\r\n"));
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
        // Chạy ở luồng khác như một tiến trình khác. Gọi được nhiều lần, không chỉ lần đầu.
        foreach (string page in new[] { "launch", "", "files" }) Assert.True(await Task.Run(() => SingleWindow.Hand(name, page), TestContext.Current.CancellationToken));
        Assert.Equal(["launch", "", "files"], asked);
        stop.Cancel();
        await listening;
        // Cửa sổ cũ treo, không trả lời: vẫn mở cửa sổ mới.
        Assert.False(await Task.Run(() => SingleWindow.Hand(name, ""), TestContext.Current.CancellationToken));
    }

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
