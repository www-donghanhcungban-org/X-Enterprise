using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using XEnterprise.Launch;
using XEnterprise.Records;
using XEnterprise.Services;
using Path = System.IO.Path;

namespace XEnterprise.Tests;

/// <summary>launcher.records giả: trả lời ngay, hoặc chờ khi bài kiểm đặt <see cref="Gate"/>.</summary>
sealed class FakeRecords
{
    public List<(string[] Arguments, string? Input)> Calls { get; } = [];
    public List<string> Projects { get; } =
    [
        """{"project": "DA01", "ready": true, "reason": ""}""",
        """{"project": "DA02", "ready": false, "reason": "Chưa đăng ký. Mở dự án này để đăng ký."}""",
        """{"project": "DA03", "ready": true, "reason": ""}""",
    ];
    public string Answer { get; set; } = Table;
    public string? Problem { get; set; }
    /// <summary>Lệnh phải chờ, ví dụ ask hoặc list.</summary>
    public string Held { get; set; } = "";
    public TaskCompletionSource Gate { get; set; } = new();
    public int Stopped { get; private set; }
    public List<JsonObject> Memory { get; } =
    [
        Entry(3, "draft", "Bảo ôn ống D21", "Ống D21 dùng bảo ôn 13 mm ở đoạn nổi ngoài trời.", "file:DU-AN.md#12", 1),
        Entry(2, "withdrawn", "Quạt tăng áp", "Dùng quạt 2,2 kW cho thang N1.", "Biên bản 14/12", 0),
        Entry(1, "active", "Bảo ôn ống D21", "Ống D21 dùng bảo ôn 10 mm.", "file:DU-AN.md#11", 0),
    ];

    public const string Table = """
        {"kind": "table", "title": "Tra bảng · DA01", "text": "Mã: D21 • Vị trí: nổi • Bảo ôn: 13 mm", "sources": [{"ref": "DA01 - Tra cứu vật tư.xlsx › Vật tư!12", "text": "Mã: D21 • Vị trí: nổi • Bảo ôn: 13 mm", "file": "DA01 - Tra cứu vật tư.xlsx", "line": 12, "chosen": true}], "files": [], "more": false}
        """;

    static JsonObject Entry(int id, string state, string topic, string body, string source, int from) => new()
    {
        ["id"] = id, ["state"] = state, ["topic"] = topic, ["body"] = body, ["source"] = source, ["author"] = "local",
        ["created"] = "2026-12-2" + id + "T03:00:00+00:00", ["expires"] = "", ["base"] = from, ["digest"] = "d" + id + state,
    };

    public async Task<IReadOnlyList<string>> AnswerAsync(string[] arguments, string? input, CancellationToken cancel)
    {
        Calls.Add((arguments, input));
        string command = arguments[0] == "memory" ? arguments[1] : arguments[0];
        if (Held == command)
        {
            try { await Gate.Task.WaitAsync(cancel); }
            catch (OperationCanceledException) { Stopped++; throw; }
        }
        if (Problem is { } problem && command is not ("status" or "list")) throw new StudioProblem(problem);
        switch (command)
        {
            case "status": return ["""{"model": "Qwen3.5 9B"}""", .. Projects];
            case "open": return ["""{"project": "DA02", "ready": false, "reason": "Chưa cấp quyền đọc cho trợ lý. Từ thư mục X-Enterprise, chạy .venv/Scripts/python.exe -I launcher/connect_qwen.py DA02"}"""];
            case "list":
                string wanted = Vietnamese.Fold(arguments[^1]["--find=".Length..]);
                return arguments[2] is "projects/DA01" ? [.. Memory.Where(item => Vietnamese.Fold(item.ToJsonString(Plain)).Contains(wanted)).Select(item => item.ToJsonString(Plain))] : [];
            case "suggest": return ["""{"body": "Ống D21 nổi dùng bảo ôn 13 mm, chưa duyệt."}"""];
            case "add":
                Memory.Insert(0, Entry(Memory.Count + 1, "draft", (string)JsonNode.Parse(input!)!["topic"]!, "mới", "nguồn", 0));
                return [$$"""{"id": {{Memory.Count}}}"""];
            case "approve" or "reject" or "withdraw":
                var item = Memory.First(item => (int)item["id"]! == int.Parse(arguments[3]));
                if (arguments[4] != "--digest=" + (string)item["digest"]!) throw new StudioProblem("Mục này vừa thay đổi. Xem lại rồi duyệt.");
                item["state"] = command switch { "approve" => "active", "reject" => "rejected", _ => "withdrawn" };
                item["digest"] = "mới";
                return ["{}"];
            default: return [Answer];
        }
    }

    static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}

[Collection("ui")]
public class RecordsTests
{
    internal static LocalTool Tool(Host host) => new("ho-so", "Công cụ trên máy", "Trợ lý hồ sơ", "Hỏi hồ sơ, bộ nhớ, tệp", "", [], host.Folder);

    internal static Task Run(Func<Host, RecordsViewModel, Task> test, double width = 1180, Action<Host>? prepare = null) => Host.Run(async host =>
    {
        host.Model.Launch.Records.Memory.Pause = TimeSpan.FromMilliseconds(30);
        host.Model.Launch.ShowTool(Tool(host));
        await Host.Until(() => host.Model.Launch.Records.Projects.Count > 0);
        host.Find<RecordsView>("RecordsPage").FocusFirst();
        await test(host, host.Model.Launch.Records);
    }, width: width, prepare: host =>
    {
        host.Launcher.Local.Add(Tool(host));
        prepare?.Invoke(host);
    }, page: AppPage.Launch);

    static Button Named(Host host, string name) => FrameTests.Named(host, name);
    static bool Shows(Host host, string name) => host.Window.GetVisualDescendants().OfType<Button>()
        .Any(button => button.IsEffectivelyVisible && (AutomationProperties.GetName(button) ?? button.Content as string) == name);
    static string[] Texts(Host host, string list) => [.. host.Window.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible && (list.Length == 0 || text.GetVisualAncestors().OfType<Control>().Any(parent => parent.Name == list))).Select(text => text.Text ?? "")];
    static (string[] Arguments, string? Input) Last(Host host) => host.Studio.Records.Calls[^1];
    static void Asked(Host host, string input, string[] arguments)
    {
        Assert.Equal(arguments, Last(host).Arguments);
        Assert.Equal(input, Last(host).Input);
    }

    /// <summary>Không thứ gì thò ra ngoài mép phải của trang.</summary>
    internal static void Fits(Host host, Control page)
    {
        double edge = page.TranslatePoint(new(page.Bounds.Width, 0), host.Window)!.Value.X;
        foreach (var control in page.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible && control is Button or TextBox or ComboBox or TextBlock))
            Assert.True(control.TranslatePoint(new(control.Bounds.Width, 0), host.Window)!.Value.X <= edge + 0.5, control.GetType().Name + " " + (control.Name ?? (control as TextBlock)?.Text) + " thò ra ngoài");
    }

    // ---- Mở trang ----

    [Fact]
    public Task The_row_opens_a_page_not_a_terminal() => Host.Run(async host =>
    {
        host.Click(Named(host, "Trợ lý hồ sơ"));
        await Host.Until(() => host.Model.Launch.Records.Projects.Count == 3);
        Assert.True(host.Model.Launch.IsRecords);
        Assert.Empty(host.Launcher.Opened);
        Assert.Equal("DA01", host.Model.Launch.Records.Project!.Name);
        Assert.True(host.Find<TextBox>("QuestionBox").IsFocused);
        Assert.Contains("current", Named(host, "Trợ lý hồ sơ").Classes);
        Assert.Single(host.Studio.Records.Calls);
        // Bộ máy vừa bị gỡ thì trang đóng lại.
        host.Launcher.Local.Clear();
        host.Model.Launch.Reload();
        Assert.True(host.Model.Launch.IsProject);
    }, prepare: host => host.Launcher.Local.Add(Tool(host)), page: AppPage.Launch);

    [Fact]
    public Task Without_the_engine_there_is_no_row() => Host.Run(host => Assert.False(Shows(host, "Trợ lý hồ sơ")), page: AppPage.Launch);

    // ---- Hỏi ----

    [Fact]
    public Task Typing_and_enter_asks_and_the_chosen_row_is_shown_once() => Run(async (host, records) =>
    {
        host.Type("D21 dungf bao oon naof");
        host.Press(Key.Enter);
        await Host.Until(() => records.HasAnswer);
        Asked(host, "D21 dùng bao ôn nào", ["ask", "DA01", "--source", "notes"]);
        Host.Settle();
        Assert.Single(Texts(host, "AnswerPanel"), text => text.Contains("13 mm", StringComparison.Ordinal));
        Assert.Contains("DA01 - Tra cứu vật tư.xlsx › Vật tư!12", Texts(host, "SourceList"));
        Assert.IsType<SelectableTextBlock>(host.Find<SelectableTextBlock>("AnswerText"));
        // Vẫn ở ô câu hỏi để hỏi câu kế.
        Assert.True(host.Find<TextBox>("QuestionBox").IsFocused);
    });

    [Fact]
    public Task Options_become_flags_only_where_they_mean_something() => Run(async (host, records) =>
    {
        host.Type("-x D21");
        host.Click(host.Window.GetVisualDescendants().OfType<CheckBox>().First(box => box.IsEffectivelyVisible && box.Content as string == "Chỉ trích nguồn"));
        host.Click(host.Window.GetVisualDescendants().OfType<CheckBox>().First(box => box.IsEffectivelyVisible && box.Content as string == "Cả hồ sơ chung"));
        await records.AskAsync();
        Assert.Equal(["ask", "DA01", "--source", "notes", "--search", "--office"], Last(host).Arguments);
        Assert.Equal("-x D21", Last(host).Input);
        string[] ids = ["notes", "memory", "files", "autocad", "revit"];
        for (int i = 2; i < 5; i++)
        {
            records.PlaceIndex = i;
            await records.AskAsync();
            Assert.Equal(["ask", "DA01", "--source", ids[i]], Last(host).Arguments);
        }
    });

    [Fact]
    public Task The_limit_counts_bytes_not_letters() => Run((host, records) =>
    {
        records.Question = new string('ố', 200);
        Assert.True(records.AskCommand.CanExecute(null));
        records.Question = new string('ố', 200) + "a";
        Assert.False(records.AskCommand.CanExecute(null));
        Assert.Contains("601 byte", records.Hint);
        host.Press(Key.Enter);
        Assert.Single(host.Studio.Records.Calls);
        records.Question = "   ";
        Assert.False(records.AskCommand.CanExecute(null));
        return Task.CompletedTask;
    });

    public static TheoryData<string, string[], string[]> Kinds => new()
    {
        { """{"kind": "model", "title": "Qwen · trích theo nguồn · DA01", "text": "D21 nổi dài 13 m", "sources": [{"ref": "DU-AN.md:3", "text": "D21 nổi dài 13 m", "file": "DU-AN.md", "line": 3, "chosen": true}, {"ref": "[projects/DA01 #4]", "text": "D21 âm dài 10 m", "file": "", "line": 0, "chosen": false}], "files": [], "more": false}""",
            ["Qwen · trích theo nguồn · DA01", "D21 nổi dài 13 m", "DU-AN.md:3", "[projects/DA01 #4]", "D21 âm dài 10 m"], [] },
        { """{"kind": "sources", "title": "Trích đoạn · DA01", "text": "", "sources": [{"ref": "DU-AN.md:3", "text": "D21 nổi dài 13 m", "file": "DU-AN.md", "line": 3, "chosen": false}], "files": [], "more": false}""",
            ["Trích đoạn · DA01", "DU-AN.md:3", "D21 nổi dài 13 m"], [] },
        { """{"kind": "files", "title": "Tệp · DA01", "text": "", "sources": [], "files": ["B2/mặt bằng.dwg", "B2/thuyết minh.pdf"], "more": true}""",
            ["Tệp · DA01", "B2/mặt bằng.dwg", "B2/thuyết minh.pdf", "Còn kết quả khác chưa hiện. Hỏi cụ thể hơn để thu hẹp."], ["Nguồn"] },
        { """{"kind": "files", "title": "Tệp · DA01", "text": "Không tìm thấy tệp.", "sources": [], "files": [], "more": false}""",
            ["Tệp · DA01", "Không tìm thấy tệp."], ["Nguồn", "Tệp"] },
        { """{"kind": "drawing", "title": "Đang mở · AutoCAD", "text": "Tổng số layer: 12", "sources": [], "files": [], "more": false}""",
            ["Đang mở · AutoCAD", "Tổng số layer: 12"], ["Nguồn", "Tệp"] },
        { """{"kind": "unknown", "title": "", "text": "Chưa đủ căn cứ trong hồ sơ tra cứu. Cần kiểm tra bản gốc.", "sources": [], "files": [], "more": false}""",
            ["Chưa đủ căn cứ trong hồ sơ tra cứu. Cần kiểm tra bản gốc."], ["Nguồn", "Tệp"] },
        { """{"kind": "file", "title": "Nguồn · DA01/a.pdf · SHA-256 ab…", "text": "Trích từ tệp · chưa xác minh\ntrang 1 · D21\nChưa đọc hết tệp.", "sources": [], "files": ["a.pdf"], "more": true}""",
            ["Nguồn · DA01/a.pdf · SHA-256 ab…", "a.pdf"], ["Còn kết quả khác chưa hiện. Hỏi cụ thể hơn để thu hẹp."] },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public Task Every_kind_of_answer_is_shown_once_and_whole(string answer, string[] shown, string[] hidden) => Run(async (host, records) =>
    {
        host.Studio.Records.Answer = answer;
        records.Question = "D21";
        await records.AskAsync();
        Host.Settle();
        string[] texts = Texts(host, "AnswerPanel");
        Assert.All(shown, text => Assert.Single(texts, text));
        Assert.All(hidden, text => Assert.DoesNotContain(text, texts));
        // Sao chép thì có đủ, cả nguồn.
        records.Copy();
        Assert.Equal(records.Answer!.ToText(), await host.Window.Clipboard!.TryGetTextAsync());
        Assert.All(records.Answer.Sources, source => Assert.Contains(source.Place, records.Answer.ToText()));
    });

    [Fact]
    public Task A_source_opens_in_the_files_page_and_the_answer_waits() => Run(async (host, records) =>
    {
        string home = Path.Combine(host.Folder, "x-workspaces", "projects", "DA01");
        Directory.CreateDirectory(home);
        File.WriteAllText(Path.Combine(home, "DA01 - Tra cứu vật tư.xlsx"), "");
        records.Question = "D21";
        await records.AskAsync();
        Host.Settle();
        host.Click(Named(host, "Mở DA01 - Tra cứu vật tư.xlsx trong trang Tệp"));
        await Host.Until(() => host.Model.IsFiles && host.Model.Files.Current.Path == home);
        host.Press(Key.L, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.True(host.Model.Launch.IsRecords && records.HasAnswer);
        // Đường dẫn đi ra ngoài dự án thì không mở.
        records.OpenFile("../../../khac.txt");
        Assert.True(host.Model.IsLaunch);
        Assert.Contains("nằm ngoài", records.Failure);
        records.OpenFile(Path.Combine(Path.GetTempPath(), "ngoai.ini"));
        Assert.True(host.Model.IsLaunch);
    });

    [Fact]
    public Task A_found_file_can_be_read_next() => Run(async (host, records) =>
    {
        host.Studio.Records.Answer = """{"kind": "files", "title": "Tệp · DA01", "text": "", "sources": [], "files": ["B2/mặt bằng.dwg", "-B2/thuyết minh.pdf"], "more": false}""";
        records.PlaceIndex = 2;
        records.Question = "thuyet minh";
        await records.AskAsync();
        Host.Settle();
        Assert.False(Shows(host, "Hỏi về B2/mặt bằng.dwg"));
        host.Click(Named(host, "Hỏi về -B2/thuyết minh.pdf"));
        Assert.Equal(("-B2/thuyết minh.pdf", ""), (records.Attached, records.Question));
        Assert.True(host.Find<TextBox>("QuestionBox").IsFocused);
        Assert.False(host.Find<ComboBox>("PlacePicker").IsEffectivelyEnabled);
        host.Press(Key.Enter);
        await Host.Until(() => !records.IsBusy && Last(host).Arguments[0] == "read");
        Asked(host, "", ["read", "DA01", "--file=-B2/thuyết minh.pdf"]);
        host.Click(Named(host, "Bỏ tệp này"));
        Assert.False(records.IsAttached);
        string home = records.ProjectFolder!;
        records.AttachPath(Path.Combine(home, "..", "DA03", "a.pdf"));
        Assert.Contains("nằm trong thư mục của dự án DA01", records.Failure);
        records.AttachPath(Path.Combine(home, "a.exe"));
        Assert.False(records.IsAttached);
        records.AttachPath(Path.Combine(home, "ảnh", "Trục A5.PNG"));
        await records.AskAsync();
        Asked(host, "Trong ảnh có gì?", ["read", "DA01", "--file=ảnh/Trục A5.PNG"]);
    });

    [Fact]
    public Task A_project_that_is_not_ready_says_why_and_can_register() => Run(async (host, records) =>
    {
        records.Project = records.Projects[1];
        records.Question = "D21";
        Host.Settle();
        Assert.Contains("Chưa đăng ký", host.Find<SelectableTextBlock>("ReasonText").Text);
        Assert.False(records.AskCommand.CanExecute(null));
        // Bản vẽ đang mở không cần quyền đọc hồ sơ dự án.
        records.PlaceIndex = 3;
        Assert.True(records.AskCommand.CanExecute(null));
        records.PlaceIndex = 0;
        host.Click(Named(host, "Đăng ký"));
        await Host.Until(() => !records.IsLoading);
        Assert.Equal(["open", "DA02"], Last(host).Arguments);
        Assert.Contains("connect_qwen.py DA02", host.Find<SelectableTextBlock>("ReasonText").Text);
        host.Studio.Records.Projects[1] = """{"project": "DA02", "ready": true, "reason": ""}""";
        host.Click(Named(host, "Kiểm tra lại"));
        await Host.Until(() => !records.IsLoading);
        Assert.Equal("DA02", records.Project!.Name);
        Assert.True(records.AskCommand.CanExecute(null));
    });

    [Fact]
    public Task A_refusal_is_shown_beside_the_question() => Run(async (host, records) =>
    {
        host.Studio.Records.Problem = "Qwen trả lời quá lâu. Thử lại sau.";
        records.Question = "D21";
        await records.AskAsync();
        Host.Settle();
        Assert.Equal("Qwen trả lời quá lâu. Thử lại sau.", host.Find<TextBlock>("FailureText").Text);
        Assert.Equal("D21", records.Question);
        Assert.True(records.AskCommand.CanExecute(null));
    });

    // ---- Dừng và huỷ ----

    [Fact]
    public Task Escape_and_the_button_stop_the_search() => Run(async (host, records) =>
    {
        host.Studio.Records.Held = "ask";
        host.Type("D21");
        host.Press(Key.Enter);
        Assert.True(records.IsBusy);
        // Nhấn Enter lần nữa không gửi thêm.
        host.Press(Key.Enter);
        Assert.Equal(2, host.Studio.Records.Calls.Count);
        host.Press(Key.Escape);
        await Host.Until(() => host.Studio.Records.Stopped == 1);
        Assert.False(records.IsBusy || records.HasFailure || records.HasAnswer);
        host.Click(Named(host, "Hỏi", inside: "AskButton"));
        Assert.True(records.IsBusy);
        host.Click(Named(host, "Dừng", inside: "StopButton"));
        await Host.Until(() => host.Studio.Records.Stopped == 2);
        Assert.True(host.Find<TextBox>("QuestionBox").IsFocused);
        Assert.True(host.Model.Launch.IsRecords);
    });

    static Button Named(Host host, string name, string inside)
    {
        var button = host.Find<Button>(inside);
        Assert.True(button.IsEffectivelyVisible && button.Content as string == name);
        return button;
    }

    [Theory]
    [InlineData("trang khác")]
    [InlineData("dự án X-Launch")]
    [InlineData("dọn nhánh")]
    [InlineData("đổi dự án")]
    [InlineData("thẻ bộ nhớ")]
    [InlineData("đóng")]
    public Task Leaving_drops_the_search_and_its_late_answer(string way) => Run(async (host, records) =>
    {
        host.Studio.Records.Held = "ask";
        records.Question = "D21";
        var asking = records.AskAsync();
        switch (way)
        {
            case "trang khác": host.Press(Key.E, RawInputModifiers.Control | RawInputModifiers.Shift); break;
            case "dự án X-Launch": host.Model.Launch.ShowProjects(); break;
            case "dọn nhánh": host.Model.Launch.Clean(); break;
            case "đổi dự án": records.Project = records.Projects[2]; break;
            case "thẻ bộ nhớ": host.Click(Named(host, "Bộ nhớ")); break;
            default: host.Model.Shutdown(); break;
        }
        Assert.False(records.IsBusy);
        host.Studio.Records.Gate.TrySetResult();
        await asking;
        Assert.Equal(1, host.Studio.Records.Stopped);
        Assert.False(records.HasAnswer || records.HasFailure);
    });

    /// <summary>Bộ máy không nghe lệnh dừng: câu trả lời vẫn tới, nhưng không được đổ vào chỗ mới.</summary>
    sealed class Deaf : IStudio
    {
        public List<TaskCompletionSource<string>> Asked { get; } = [];
        public async IAsyncEnumerable<JsonElement> RunAsync(string tool, IReadOnlyList<string> arguments, string? input, [EnumeratorCancellation] CancellationToken cancel)
        {
            if (arguments[0] == "status")
            {
                foreach (string name in new[] { "DA01", "DA03" }) yield return JsonDocument.Parse($$"""{"project": "{{name}}", "ready": true, "reason": ""}""").RootElement;
                yield break;
            }
            var answer = new TaskCompletionSource<string>();
            Asked.Add(answer);
            yield return JsonDocument.Parse(await answer.Task).RootElement;
        }
        public bool Play(string path) => false;
        public bool IsPlaying => false;
        public void StopPlaying() { }
    }

    [Fact]
    public Task A_late_answer_never_lands_on_the_next_question() => Host.Run(async host =>
    {
        var engine = new Deaf();
        var records = new RecordsViewModel(engine, _ => { }, _ => { }, (_, _, _) => { });
        records.Enter(host.Folder);
        records.Question = "câu một";
        var first = records.AskAsync();
        records.Project = records.Projects[1];
        records.Question = "câu hai";
        var second = records.AskAsync();
        engine.Asked[0].SetResult("""{"kind": "drawing", "title": "", "text": "của DA01", "sources": [], "files": [], "more": false}""");
        await first;
        Assert.True(records.IsBusy);
        Assert.False(records.HasAnswer);
        engine.Asked[1].SetResult("""{"kind": "drawing", "title": "", "text": "của DA03", "sources": [], "files": [], "more": false}""");
        await second;
        Assert.Equal(("câu hai", "của DA03"), (records.Answer!.Question, records.Answer.Text));
    });

    [Fact]
    public Task An_interrupted_project_list_is_read_again() => Host.Run(async host =>
    {
        var records = host.Model.Launch.Records;
        host.Studio.Records.Held = "status";
        host.Model.Launch.ShowTool(Tool(host));
        host.Press(Key.A, RawInputModifiers.Control | RawInputModifiers.Shift);
        await Host.Until(() => host.Studio.Records.Stopped == 1);
        Assert.False(records.IsLoading);
        host.Studio.Records.Held = "";
        host.Press(Key.L, RawInputModifiers.Control | RawInputModifiers.Shift);
        await Host.Until(() => records.Projects.Count == 3);
    }, prepare: host => host.Launcher.Local.Add(Tool(host)), page: AppPage.Launch);

    [Fact]
    public Task Nothing_asked_or_answered_reaches_the_disk() => Run(async (host, records) =>
    {
        host.Studio.Records.Answer = """{"kind": "drawing", "title": "", "text": "ZZTRALOI", "sources": [], "files": [], "more": false}""";
        host.Type("ZZCAUHOI");
        host.Press(Key.Enter);
        await Host.Until(() => records.HasAnswer);
        host.Press(Key.E, RawInputModifiers.Control | RawInputModifiers.Shift);
        host.Press(Key.B, RawInputModifiers.Control);
        host.Model.Shutdown();
        foreach (string file in Directory.EnumerateFiles(host.Folder, "*", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            Assert.False(text.Contains("ZZCAUHOI", StringComparison.OrdinalIgnoreCase) || text.Contains("ZZTRALOI", StringComparison.OrdinalIgnoreCase), file);
        }
        // Câu hỏi đi qua đầu vào, không nằm trên dòng lệnh mà chương trình khác xem được.
        Assert.DoesNotContain(host.Studio.Records.Calls, call => call.Arguments.Any(argument => argument.Contains("ZZCAUHOI", StringComparison.OrdinalIgnoreCase)));
    });

    [Fact]
    public void Closing_the_app_leaves_no_scratch_folder()
    {
        Assert.SkipUnless(LocalStudio.HasPython, "Máy này chưa có môi trường Python của dự án");
        // Chỉ theo dõi thư mục của chính lượt này: các lớp test chạy song song dùng chung thư mục tạm của máy.
        string[] before = [.. LocalStudio.Scratches.Keys];
        // Lượt đọc đầu mở tiến trình rồi bị bỏ mặc, như khi ứng dụng đóng giữa chừng.
        using var closing = new CancellationTokenSource();
        var run = new LocalStudio().RunAsync("khong-co", [], null, closing.Token).GetAsyncEnumerator(closing.Token);
        var pending = run.MoveNextAsync().AsTask();
        string mine = Assert.Single(LocalStudio.Scratches.Keys.Except(before));
        Assert.True(Directory.Exists(mine));
        closing.Cancel();
        LocalStudio.RemoveAll();
        Assert.False(Directory.Exists(mine));
        Assert.ThrowsAny<Exception>(() => pending.GetAwaiter().GetResult());
    }

    // ---- Bộ nhớ ----

    internal static async Task<MemoryViewModel> Open(Host host, RecordsViewModel records)
    {
        host.Click(Named(host, "Bộ nhớ"));
        await Host.Until(() => !records.Memory.IsReading);
        return records.Memory;
    }

    [Fact]
    public Task The_list_follows_the_project_and_the_filter() => Run(async (host, records) =>
    {
        var memory = await Open(host, records);
        Assert.Equal("projects/DA01", memory.Scope!.Id);
        Assert.Equal(["Nháp", "Đã thu hồi", "Đang dùng"], memory.Items.Select(item => item.StateName));
        Assert.Equal("#3 · file:DU-AN.md#12 · local · 23/12/2026 · dựa trên #1", memory.Items[0].Facts);
        Assert.True(host.Find<TextBox>("FilterBox").IsFocused);
        host.Type("-quatj");
        await Host.Until(() => Last(host).Arguments[^1] == "--find=-quạt" && !memory.IsReading);
        memory.Filter = "";
        Host.Settle();
        host.Type("quatj");
        // Gõ chậm thì chữ dở dang cũng được lọc trước, nên chờ đúng chữ cuối.
        await Host.Until(() => Last(host).Arguments[^1] == "--find=quạt" && !memory.IsReading);
        Assert.Single(memory.Items);
        Assert.Equal(["memory", "list", "projects/DA01", "--find=quạt"], Last(host).Arguments);
        memory.Scope = memory.Scopes[0];
        await Host.Until(() => !memory.IsReading);
        Assert.Equal("Không có mục nào khớp.", memory.Note);
        host.Click(Named(host, "Hỏi", inside: "AskTab"));
        records.Project = records.Projects[2];
        await Open(host, records);
        Assert.Equal("projects/DA03", memory.Scope!.Id);
    });

    [Fact]
    public Task Approving_asks_first_and_sends_the_digest_on_screen() => Run(async (host, records) =>
    {
        var memory = await Open(host, records);
        int calls = host.Studio.Records.Calls.Count;
        var approve = Named(host, "Duyệt #3");
        var at = approve.TranslatePoint(new(approve.Bounds.Width / 2, approve.Bounds.Height / 2), host.Window)!.Value;
        host.Click(approve);
        Assert.True(memory.Items[0].IsAsking);
        // Thôi nằm đúng chỗ vừa bấm và đang có tiêu điểm: bấm đúp hay nhấn Enter đều không duyệt.
        var keep = host.Window.GetVisualDescendants().OfType<Button>().First(button => button.IsEffectivelyVisible && button.Classes.Contains("keep"));
        Assert.True(keep.IsFocused);
        Assert.True(new Rect(keep.TranslatePoint(default, host.Window)!.Value, keep.Bounds.Size).Contains(at));
        host.Press(Key.Enter);
        Assert.False(memory.Items[0].IsAsking);
        Assert.True(Named(host, "Duyệt #3").IsFocused);
        host.Press(Key.Enter);
        host.Press(Key.Escape);
        Assert.False(memory.Items[0].IsAsking);
        Assert.Equal(calls, host.Studio.Records.Calls.Count);

        host.Click(Named(host, "Duyệt #3"));
        host.Click(Named(host, "Duyệt"));
        await Host.Until(() => memory.Items.Count > 0 && memory.Items[0].IsActive);
        Assert.Equal(["memory", "approve", "projects/DA01", "3", "--digest=d3draft"], host.Studio.Records.Calls[calls].Arguments);
        Assert.Equal("Đã duyệt #3.", host.Model.Toast);
        host.Click(Named(host, "Thu hồi #1"));
        host.Click(Named(host, "Thu hồi"));
        await Host.Until(() => memory.Items.Count > 0 && memory.Items[^1].State == "withdrawn");
        Assert.Contains(host.Studio.Records.Calls, call => call.Arguments.SequenceEqual(["memory", "withdraw", "projects/DA01", "1", "--digest=d1active"]));
    });

    [Fact]
    public Task An_entry_changed_elsewhere_is_refused_and_read_again() => Run(async (host, records) =>
    {
        var memory = await Open(host, records);
        host.Studio.Records.Memory[0]["digest"] = "khác";
        host.Studio.Records.Memory[0]["body"] = "Nội dung khác.";
        memory.Ask(memory.Items[0]);
        await memory.ConfirmAsync(memory.Items[0]);
        Assert.Equal("Mục này vừa thay đổi. Xem lại rồi duyệt.", memory.Problem);
        Assert.Equal(("draft", "Nội dung khác."), (memory.Items[0].State, memory.Items[0].Body));
        // Chưa hỏi lại thì không duyệt được.
        int calls = host.Studio.Records.Calls.Count;
        await memory.ConfirmAsync(memory.Items[0]);
        Assert.Equal(calls, host.Studio.Records.Calls.Count);
    });

    [Fact]
    public Task Leaving_does_not_cut_a_write_and_the_list_is_read_on_return() => Run(async (host, records) =>
    {
        var memory = await Open(host, records);
        host.Studio.Records.Held = "approve";
        memory.Ask(memory.Items[0]);
        var writing = memory.ConfirmAsync(memory.Items[0]);
        Assert.True(memory.IsWriting);
        // Đang ghi thì không ghi thêm.
        await memory.RejectAsync(memory.Items[0]);
        host.Press(Key.E, RawInputModifiers.Control | RawInputModifiers.Shift);
        host.Studio.Records.Gate.SetResult();
        await writing;
        Assert.Equal(0, host.Studio.Records.Stopped);
        Assert.Equal("Đã duyệt #3.", host.Model.Toast);
        host.Press(Key.L, RawInputModifiers.Control | RawInputModifiers.Shift);
        await Host.Until(() => memory.Items.Count > 0 && memory.Items[0].IsActive);
    });

    [Fact]
    public Task A_draft_is_written_with_its_base_and_can_come_back() => Run(async (host, records) =>
    {
        var memory = await Open(host, records);
        host.Click(Named(host, "Soạn bản mới từ #1"));
        Assert.True(host.Find<TextBox>("TopicBox").IsFocused);
        Assert.Equal(("Bảo ôn ống D21", "1"), (memory.Topic, memory.Base));
        // Đang soạn thì kho đứng yên, để không ghi nhầm sang kho chung.
        Assert.False(host.Find<ComboBox>("ScopePicker").IsEffectivelyEnabled);
        host.Press(Key.Escape);
        Assert.False(memory.IsDrafting);
        host.Model.RunToast();
        Assert.True(memory.IsDrafting);
        memory.Base = "#một";
        await memory.StoreAsync();
        Assert.Contains("mã số", memory.DraftProblem);
        memory.Base = "1";
        Host.Settle();
        var store = host.Find<Button>("StoreButton");
        store.BringIntoView();
        Host.Settle();
        host.Click(store);
        await Host.Until(() => !memory.IsDrafting && !memory.IsReading);
        var call = host.Studio.Records.Calls.Last(call => call.Arguments[1..].Contains("add"));
        Assert.Equal(["memory", "add", "projects/DA01"], call.Arguments);
        var sent = JsonNode.Parse(call.Input!)!;
        Assert.Equal(("Bảo ôn ống D21", "file:DU-AN.md#11", 1), ((string)sent["topic"]!, (string)sent["source"]!, (int)sent["base"]!));
        Assert.Contains("Đã ghi nháp #4", host.Model.Toast);
        // Bộ máy từ chối thì bản đang soạn còn nguyên.
        memory.Draft();
        (memory.Topic, memory.Body, memory.Source) = ("a", "b", "c");
        host.Studio.Records.Problem = "Xung đột phiên bản. Kiểm tra lại bản nền.";
        await memory.StoreAsync();
        Assert.Equal(("Xung đột phiên bản. Kiểm tra lại bản nền.", true, "b"), (memory.DraftProblem, memory.IsDrafting, memory.Body));
    });

    [Fact]
    public Task Qwen_suggests_only_for_the_project_just_asked() => Run(async (host, records) =>
    {
        var memory = await Open(host, records);
        memory.Draft();
        Assert.False(memory.SuggestCommand.CanExecute(null));
        records.ShowAsk();
        records.Question = "D21";
        await records.AskAsync();
        records.ShowMemory();
        Host.Settle();
        memory.Body = "đang gõ dở";
        host.Click(Named(host, "Gợi ý từ câu trả lời"));
        await Host.Until(() => !memory.IsThinking && memory.Body.StartsWith("Ống", StringComparison.Ordinal));
        var call = host.Studio.Records.Calls.Last(call => call.Arguments[^1] == "suggest");
        Assert.Contains("13 mm", (string)JsonNode.Parse(call.Input!)!["answer"]!);
        Assert.Equal("file:DA01 - Tra cứu vật tư.xlsx#12", memory.Source);
        host.Model.RunToast();
        Assert.Equal("đang gõ dở", memory.Body);

        // Dừng giữa chừng thì gợi ý tới muộn không đè lên chữ đang soạn.
        host.Studio.Records.Held = "suggest";
        var thinking = memory.SuggestAsync();
        host.Press(Key.Escape);
        await thinking;
        Assert.Equal((false, true, "đang gõ dở"), (memory.IsThinking, memory.IsDrafting, memory.Body));

        memory.CancelDraft();
        memory.Scope = memory.Scopes[0];
        Assert.False(memory.SuggestCommand.CanExecute(null));
    });

    [Fact]
    public Task A_new_project_shows_up_on_return() => Run(async (host, records) =>
    {
        records.Project = records.Projects[2];
        host.Studio.Records.Projects.Add("""{"project": "DA04", "ready": true, "reason": ""}""");
        host.Press(Key.E, RawInputModifiers.Control | RawInputModifiers.Shift);
        host.Press(Key.L, RawInputModifiers.Control | RawInputModifiers.Shift);
        await Host.Until(() => records.Projects.Count == 4);
        Assert.Equal("DA03", records.Project!.Name);
        Assert.Contains(records.Memory.Scopes, scope => scope.Id == "projects/DA04");
    });

    [Fact]
    public Task Storing_a_draft_drops_the_suggestion_still_on_its_way() => Run(async (host, records) =>
    {
        records.Question = "D21";
        await records.AskAsync();
        var memory = await Open(host, records);
        memory.Draft();
        (memory.Topic, memory.Body, memory.Source) = ("a", "b", "c");
        host.Studio.Records.Held = "suggest";
        var thinking = memory.SuggestAsync();
        await memory.StoreAsync();
        memory.Draft();
        memory.Body = "bản nháp thứ hai";
        host.Studio.Records.Gate.TrySetResult();
        await thinking;
        Assert.Equal((false, "bản nháp thứ hai", ""), (memory.IsThinking, memory.Body, memory.Source));
        // Đang ghi thì không xin gợi ý mới.
        host.Studio.Records.Held = "add";
        host.Studio.Records.Gate = new();
        (memory.Topic, memory.Source) = ("a", "c");
        Assert.True(memory.SuggestCommand.CanExecute(null));
        var writing = memory.StoreAsync();
        Assert.False(memory.SuggestCommand.CanExecute(null));
        host.Studio.Records.Gate.SetResult();
        await writing;
    });

    [Fact]
    public Task Undoing_a_suggestion_also_returns_the_source() => Run(async (host, records) =>
    {
        records.Question = "D21";
        await records.AskAsync();
        var memory = await Open(host, records);
        memory.Draft();
        memory.Body = "tự viết";
        await memory.SuggestAsync();
        Assert.StartsWith("file:", memory.Source);
        host.Model.RunToast();
        Assert.Equal(("tự viết", ""), (memory.Body, memory.Source));
        // Căn cứ gõ sau khi có gợi ý thì giữ.
        await memory.SuggestAsync();
        memory.Source = "Biên bản 14/12";
        host.Model.RunToast();
        Assert.Equal(("tự viết", "Biên bản 14/12"), (memory.Body, memory.Source));
    });

    [Fact]
    public Task Bringing_a_draft_back_keeps_the_one_being_written() => Run(async (host, records) =>
    {
        var memory = await Open(host, records);
        memory.Draft();
        memory.Topic = "A";
        host.Press(Key.Escape);
        memory.Draft();
        (memory.Topic, memory.Body) = ("B", "bản B dài");
        host.Model.RunToast();
        Assert.Equal(("A", true), (memory.Topic, memory.IsDrafting));
        host.Model.RunToast();
        Assert.Equal(("B", "bản B dài", true), (memory.Topic, memory.Body, memory.IsDrafting));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_draft_asked_back_during_a_write_is_not_lost(bool refused) => Run(async (host, records) =>
    {
        var memory = await Open(host, records);
        memory.Draft();
        memory.Topic = "A";
        host.Press(Key.Escape);
        memory.Draft();
        (memory.Topic, memory.Body, memory.Source) = ("B", "b", "c");
        host.Studio.Records.Held = "add";
        var writing = memory.StoreAsync();
        host.Model.RunToast();
        // Bản đang ghi đứng yên cho tới khi ghi xong.
        Assert.Equal(("B", true), (memory.Topic, memory.IsWriting));
        if (refused) host.Studio.Records.Problem = "Xung đột phiên bản.";
        host.Studio.Records.Gate.SetResult();
        await writing;
        if (refused)
        {
            // Bị từ chối thì B còn nguyên cùng lý do, và A lại chờ trong thông báo.
            Assert.Equal(("B", "Xung đột phiên bản."), (memory.Topic, memory.DraftProblem));
            host.Model.RunToast();
        }
        Assert.Equal(("A", true), (memory.Topic, memory.IsDrafting));
        // Lần ghi sau không mở lại A nữa.
        (memory.Topic, memory.Body, memory.Source) = ("C", "b", "c");
        host.Studio.Records.Problem = null;
        await memory.StoreAsync();
        Assert.False(memory.IsDrafting);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_draft_stays_with_its_project_when_the_folder_is_gone(bool cancelled) => Run(async (host, records) =>
    {
        records.Project = records.Projects[2];
        var memory = await Open(host, records);
        memory.Draft();
        (memory.Topic, memory.Body, memory.Source) = ("chuyện riêng DA03", "b", "c");
        if (cancelled) memory.CancelDraft();
        host.Studio.Records.Projects.RemoveAt(2);
        await records.LoadAsync();
        Host.Settle();
        Assert.Equal("DA01", records.Project!.Name);
        if (cancelled) host.Model.RunToast();
        Host.Settle();
        Assert.Equal("projects/DA03", memory.Scope?.Id);
        await memory.StoreAsync();
        Assert.Contains(host.Studio.Records.Calls, call => call.Arguments.SequenceEqual(["memory", "add", "projects/DA03"]));
    });

    [Fact]
    public Task A_late_project_list_leaves_the_chosen_scope_alone() => Host.Run(async host =>
    {
        var records = host.Model.Launch.Records;
        host.Studio.Records.Held = "status";
        host.Model.Launch.ShowTool(Tool(host));
        Host.Settle();
        var memory = await Open(host, records);
        memory.Scope = memory.Scopes[1];
        host.Studio.Records.Gate.SetResult();
        await Host.Until(() => records.Projects.Count == 3);
        Assert.Equal("office", memory.Scope!.Id);
        // Rời trang rồi quay lại cũng đọc lại danh sách.
        host.Press(Key.E, RawInputModifiers.Control | RawInputModifiers.Shift);
        host.Press(Key.L, RawInputModifiers.Control | RawInputModifiers.Shift);
        await Host.Until(() => !records.IsLoading && !memory.IsReading);
        Assert.Equal("office", memory.Scope!.Id);
        // Đổi dự án ở thẻ Hỏi thì kho lại theo dự án.
        records.ShowAsk();
        records.Project = records.Projects[2];
        Assert.Equal("projects/DA03", memory.Scope!.Id);
    }, prepare: host => host.Launcher.Local.Add(Tool(host)), page: AppPage.Launch);

    [Fact]
    public Task Pasted_lines_all_reach_the_question() => Run(async (host, records) =>
    {
        records.Question = "Hỏi: ";
        host.Find<TextBox>("QuestionBox").CaretIndex = 5;
        await host.Window.Clipboard!.SetTextAsync("D21 dùng bảo ôn nào?\r\nD25 dùng bảo ôn nào?\nD27?");
        host.Press(Key.V, RawInputModifiers.Control);
        await Host.Until(() => records.Question.Length > 5);
        Assert.Equal("Hỏi: D21 dùng bảo ôn nào? D25 dùng bảo ôn nào? D27?", records.Question);
        host.Press(Key.Z, RawInputModifiers.Control);
        Assert.Equal("Hỏi: ", records.Question);
    });

    [Theory]
    [InlineData("FilterBox")]
    [InlineData("TopicBox")]
    [InlineData("SourceBox")]
    public Task Pasted_lines_all_reach_the_memory_boxes(string name) => Run(async (host, records) =>
    {
        var memory = await Open(host, records);
        memory.Draft();
        Host.Settle();
        var box = host.Find<TextBox>(name);
        box.Focus();
        await host.Window.Clipboard!.SetTextAsync("Bảo ôn ống D21\r\ntầng hầm 2");
        host.Press(Key.V, RawInputModifiers.Control);
        await Host.Until(() => box.Text?.Length > 0);
        Assert.Equal("Bảo ôn ống D21 tầng hầm 2", box.Text);
    });

    [Fact]
    public Task Coming_back_reads_the_projects_without_moving_the_page() => Run(async (host, records) =>
    {
        host.Press(Key.E, RawInputModifiers.Control | RawInputModifiers.Shift);
        host.Studio.Records.Held = "status";
        host.Studio.Records.Projects.Add("""{"project": "DA04", "ready": true, "reason": ""}""");
        host.Press(Key.L, RawInputModifiers.Control | RawInputModifiers.Shift);
        Host.Settle();
        var box = host.Find<TextBox>("QuestionBox");
        double before = box.TranslatePoint(default, host.Window)!.Value.Y;
        Assert.Equal(2, host.Studio.Records.Calls.Count(call => call.Arguments[0] == "status"));
        Assert.False(records.IsLoading);
        host.Studio.Records.Gate.SetResult();
        await Host.Until(() => records.Projects.Count == 4);
        Assert.Equal(before, box.TranslatePoint(default, host.Window)!.Value.Y);
    });

    [Fact]
    public Task A_long_memory_shows_the_newest_and_says_so() => Run(async (host, records) =>
    {
        for (int i = 4; i <= 200; i++)
        {
            var item = host.Studio.Records.Memory[^1].DeepClone().AsObject();
            item["id"] = i;
            host.Studio.Records.Memory.Insert(0, item);
        }
        var memory = await Open(host, records);
        Assert.Equal((50, 200L), (memory.Items.Count, memory.Items[0].Id));
        Assert.Contains("50 mục mới nhất", memory.Note);
    });

    [Fact]
    public Task A_stored_draft_is_seen_even_after_filtering() => Run(async (host, records) =>
    {
        var memory = await Open(host, records);
        memory.Filter = "quat";
        await Host.Until(() => memory.Items.Count == 1);
        memory.Draft();
        (memory.Topic, memory.Body, memory.Source) = ("Van gió", "b", "c");
        int calls = host.Studio.Records.Calls.Count;
        await memory.StoreAsync();
        Assert.Equal(("", "Van gió"), (memory.Filter, memory.Items[0].Topic));
        // Xoá ô lọc không làm đọc danh sách thêm lần nữa.
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(calls + 2, host.Studio.Records.Calls.Count);
    });

    [Fact]
    public Task A_refusal_is_told_even_when_an_old_draft_takes_over_the_scope() => Run(async (host, records) =>
    {
        var memory = await Open(host, records);
        var project = memory.Scope!;
        memory.Scope = memory.Scopes[0];
        memory.Draft();
        memory.Topic = "chung";
        memory.CancelDraft();
        var resume = host.Model.RunToast;
        memory.Scope = project;
        await Host.Until(() => memory.Items.Count == 3 && !memory.IsReading);
        host.Studio.Records.Held = "reject";
        var rejecting = memory.RejectAsync(memory.Items[0]);
        resume();
        host.Studio.Records.Problem = "Mục này vừa thay đổi.";
        host.Studio.Records.Gate.SetResult();
        await rejecting;
        Assert.Equal(memory.Scopes[0], memory.Scope);
        Assert.Equal("Mục này vừa thay đổi.", host.Model.Toast);
    });

    [Fact]
    public Task Closing_the_app_does_not_cut_a_write() => Run(async (host, records) =>
    {
        var memory = await Open(host, records);
        memory.Draft();
        (memory.Topic, memory.Body, memory.Source) = ("a", "b", "c");
        host.Studio.Records.Held = "add";
        var writing = memory.StoreAsync();
        host.Model.Shutdown();
        Assert.Equal(0, host.Studio.Records.Stopped);
        host.Studio.Records.Gate.SetResult();
        await writing;
        Assert.Equal(4, host.Studio.Records.Memory.Count);
    });

    // ---- Hợp đồng với launcher/records.py thật ----

    /// <summary>
    /// Chạy đúng launcher.records bằng tiến trình con, với dự án giả và XMCP_HOME tạm. Hub và Qwen được thay ngay trong tiến trình đó.
    /// </summary>
    sealed class RealRecords(string home) : IStudio
    {
        const string Start = """
            import sys
            from pathlib import Path
            from launcher import knowledge, reader, records
            from src.xmcp.config import data_dir
            from src.xmcp.memory import Memory
            async def lookup(project, question, queries, office=False, files=False, memory_only=False):
                return {"notes": [], "files": ["B2/mặt bằng.pdf"], "more": False}
            reader.lookup = lookup
            knowledge.run = lambda *_, **__: "A"
            if sys.argv[2] == "cap-quyen":
                Memory(data_dir() / "memory").grant("projects/Demo", "qwen-local", "read")
            else:
                records.main(sys.argv[2:], Path(sys.argv[1]))
            """;

        public async IAsyncEnumerable<JsonElement> RunAsync(string tool, IReadOnlyList<string> arguments, string? input, [EnumeratorCancellation] CancellationToken cancel)
        {
            string root = LocalStudio.Root!;
            var utf8 = new UTF8Encoding(false);
            var start = new ProcessStartInfo(Path.Combine(root, ".venv", "Scripts", "python.exe"), ["-X", "utf8", "-c", Start, Path.Combine(home, "x-workspaces", "projects"), .. tool == "records" ? ["--json"] : Array.Empty<string>(), .. arguments])
            {
                WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8,
            };
            start.Environment["XMCP_HOME"] = Path.Combine(home, "xmcp");
            start.Environment["LOCALAPPDATA"] = home;
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync(cancel);
            await process.StandardInput.WriteAsync(input ?? "");
            process.StandardInput.Close();
            string said = await process.StandardOutput.ReadToEndAsync(cancel);
            await process.WaitForExitAsync(cancel);
            foreach (string line in said.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var found = JsonDocument.Parse(line).RootElement;
                if (found.TryGetProperty("error", out var error)) throw new StudioProblem(error.GetString()!);
                yield return found;
            }
            Assert.True(process.ExitCode == 0, await errors);
        }
        public bool Play(string path) => false;
        public bool IsPlaying => false;
        public void StopPlaying() { }
    }

    [Fact]
    public Task The_page_speaks_the_language_of_the_real_engine() => Host.Run(async host =>
    {
        Assert.SkipUnless(LocalStudio.HasPython, "Máy này chưa có môi trường Python của dự án");
        string home = host.Folder, demo = Path.Combine(home, "x-workspaces", "projects", "Demo");
        Directory.CreateDirectory(demo);
        Directory.CreateDirectory(Path.Combine(home, "x-workspaces", "office"));
        File.WriteAllText(Path.Combine(demo, "DU-AN.md"), "## Ống\nD21 âm dài 10 m\nD21 nổi dài 13 m");
        var engine = new RealRecords(home);
        List<string> toasts = [];
        var records = new RecordsViewModel(engine, _ => { }, _ => { }, (text, _, _) => toasts.Add(text));
        records.Memory.Pause = TimeSpan.Zero;
        records.Enter(home);
        await Host.Until(() => records.Project is not null || records.HasProblem);
        Assert.Null(records.Problem);
        Assert.StartsWith("Qwen3.5 4B", records.About);
        Assert.Contains("Chưa đăng ký", records.Project!.Reason);
        records.ShowMemory();
        await Host.Until(() => records.Memory.HasProblem);
        Assert.Contains("thẻ Hỏi", records.Memory.Problem);
        records.ShowAsk();
        await records.RegisterAsync();
        Assert.Contains("connect_qwen.py Demo", records.Project.Reason);
        await foreach (var _ in engine.RunAsync("quyen", ["cap-quyen"], null, CancellationToken.None)) { }
        await records.LoadAsync();
        Assert.True(records.Project.IsReady, records.Project.Reason);

        records.Question = "D21";
        records.SourcesOnly = records.WithOffice = true;
        await records.AskAsync();
        Assert.Null(records.Failure);
        Assert.Equal("sources", records.Answer!.Kind);
        Assert.Contains(records.Answer.Sources, source => source is { File: "DU-AN.md", Line: 3, HasText: true });
        records.PlaceIndex = 2;
        await records.AskAsync();
        Assert.Equal("B2/mặt bằng.pdf", Assert.Single(records.Answer!.Files).Path);
        records.AttachPath(Path.Combine(demo, "không có.pdf"));
        await records.AskAsync();
        Assert.NotNull(records.Failure);

        var memory = records.Memory;
        Assert.Equal("projects/Demo", memory.Scope!.Id);
        memory.Draft();
        (memory.Topic, memory.Body, memory.Source) = ("Ống D21", "Dài 13 m khi đi nổi", "file:DU-AN.md#3");
        await memory.StoreAsync();
        Assert.Null(memory.DraftProblem);
        memory.Enter();
        await Host.Until(() => !memory.IsReading);
        var draft = Assert.Single(memory.Items);
        Assert.Equal(("Ống D21", true, 64), (draft.Topic, draft.IsDraft, draft.Digest.Length));
        memory.Ask(draft);
        await memory.ConfirmAsync(draft);
        Assert.Null(memory.Problem);
        Assert.True(Assert.Single(memory.Items).IsActive);
        // Dùng lại dấu cũ thì bộ máy từ chối.
        memory.Ask(draft);
        await memory.ConfirmAsync(draft);
        Assert.Contains("vừa thay đổi", memory.Problem);
        memory.Revise(memory.Items[0]);
        memory.Body = "Dài 14 m khi đi nổi";
        await memory.StoreAsync();
        Assert.Null(memory.DraftProblem);
        Assert.Equal((2, 1L), (memory.Items.Count, memory.Items[0].Base));
        await memory.RejectAsync(memory.Items[0]);
        memory.Ask(memory.Items[1]);
        await memory.ConfirmAsync(memory.Items[1]);
        Assert.Equal(["Đã bỏ", "Đã thu hồi"], memory.Items.Select(item => item.StateName));
        memory.Filter = "-khong co";
        await Host.Until(() => memory.Note == "Không có mục nào khớp.");
        records.Leave();
    });
}
