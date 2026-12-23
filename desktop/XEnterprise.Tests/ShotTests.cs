using Avalonia;
using Avalonia.Input;
using XEnterprise.Launch;
using XEnterprise.Records;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Tests;

/// <summary>
/// Đi qua các màn chính ở cả hai chủ đề. Bài test bắt lỗi dựng giao diện; đặt XE_SHOTS để ghi ảnh ra thư mục.
/// </summary>
[Collection("ui")]
public class ShotTests
{
    const string Sample = """
        Hai bảng **lệch ở 2 dòng**, tổng chênh **+1,6 m²**:

        | Hạng mục | Bảng 1 | Bảng 2 | Chênh |
        |---|---:|---:|---:|
        | Bảo ôn ống gió 25 mm | 128,4 | 129,6 | +1,2 |
        | Bảo ôn ống nước D21 | 42,0 | 42,4 | +0,4 |

        Việc nên làm tiếp:

        1. Đo lại đoạn ống gió tầng 6 trên bản vẽ gốc.
        2. Kiểm tra dòng D21 đã tính phụ kiện chưa.

        Có thể tính lại nhanh bằng `python`:

        ```python
        def chenh(cu: float, moi: float) -> float:
            # làm tròn 1 số lẻ như trong bảng
            return round(moi - cu, 1)
        ```
        """;

    static void Seed(Host host)
    {
        var storage = new Storage(host.Folder);
        string[] titles = ["Soạn email xin gia hạn hồ sơ tầng 6", "Tóm tắt biên bản họp giao ban tuần 51",
            "Quy đổi đơn vị áp suất quạt tăng áp", "Giải thích lỗi khi xuất bảng khối lượng", "So sánh hai loại bảo ôn cho ống D21"];
        for (int i = 0; i < titles.Length; i++)
            storage.Save(new StoredChat
            {
                Title = titles[i], Updated = DateTimeOffset.Now.AddHours(-i * 17 - 1),
                Messages = [new() { Text = titles[i] }, new() { Role = "assistant", Text = "Xong." }],
            });
    }

    static async Task Converse(Host host)
    {
        host.Type("So sanhs hai bangr baor oon taangf 6 vaf chir ra choox leechj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        host.Chat.Think("Cần so từng dòng của hai bảng rồi cộng phần chênh.");
        await Host.Until(() => host.Model.Current.Messages[^1].HasText);
        host.Chat.Say(Sample);
    }

    [Theory]
    [InlineData(ThemeChoice.Dark)]
    [InlineData(ThemeChoice.Light)]
    public Task Every_screen_renders(ThemeChoice theme) => Host.Run(async host =>
    {
        string name = theme.ToString().ToLowerInvariant();
        host.Model.Options.ThemeIndex = (int)theme;
        await Host.Until(() => host.Model.IsOnline);
        host.Shot(name + "-1-start");

        await Converse(host);
        await Host.Until(() => host.Model.Current.Messages[^1].Text.Contains("round", StringComparison.Ordinal));
        await Task.Delay(120, TestContext.Current.CancellationToken);
        host.Shot(name + "-2-streaming");
        host.Chat.End(412);
        await Host.Until(() => !host.Model.Current.IsBusy);
        await Task.Delay(120, TestContext.Current.CancellationToken);
        host.Shot(name + "-3-answer");

        host.Type("/");
        host.Shot(name + "-4-slash");
        host.Press(Key.Escape);
        host.Model.IsModelMenuOpen = true;
        host.Shot(name + "-5-models");
        host.Press(Key.Escape);
        host.Model.IsModelMenuOpen = false;
        host.Press(Key.OemComma, RawInputModifiers.Control);
        host.Shot(name + "-6-settings");
        host.Press(Key.F1);
        host.Shot(name + "-7-help");
    }, prepare: Seed);

    [Fact]
    public Task Offline_and_narrow_windows_render() => Host.Run(async host =>
    {
        host.Shot("narrow-1-offline");
        host.Chat.Problem = null;
        await host.Model.RefreshModelsAsync();
        host.Shot("narrow-2-start");
        await Converse(host);
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
        await Task.Delay(120, TestContext.Current.CancellationToken);
        host.Shot("narrow-3-answer");
        host.Press(Key.B, RawInputModifiers.Control);
        await Task.Delay(400, TestContext.Current.CancellationToken);
        host.Shot("narrow-4-sidebar");
    }, width: 600, height: 720, prepare: host => { Seed(host); host.Chat.Problem = "Chưa kết nối được LM Studio."; });

    /// <summary>Cây thư mục giống một dự án thật: tên dài, nhiều loại tệp, số tầng để thấy cách sắp xếp.</summary>
    static string Project()
    {
        // Hai cấp thư mục ở giữa đẩy tên thư mục tạm ra khỏi thanh đường dẫn, để ảnh dùng được trong video hướng dẫn.
        string root = Path.Combine(Directory.CreateTempSubdirectory("xe-shot-").FullName, "Công trình 2026", "Khu công nghiệp Sóng Thần", "DA01 Nhà máy Bình Dương");
        foreach (string folder in new[] { "01 Bản vẽ", "02 Khối lượng", "03 Hồ sơ trình duyệt", "04 Ảnh công trường" })
            Directory.CreateDirectory(Path.Combine(root, folder));
        (string, int)[] files = [("Tầng 2 - Thông gió.dwg", 4_812_000), ("Tầng 10 - Thông gió.dwg", 6_204_000), ("Bảng khối lượng ống gió.xlsx", 218_000),
            ("Biên bản họp giao ban tuần 51 về tiến độ lắp đặt ống gió và bảo ôn tầng kỹ thuật.docx", 64_000), ("Thuyết minh thiết kế.pdf", 2_300_000),
            ("Hiện trạng trục A5.png", 912_000), ("Hướng dẫn nghiệm thu.mp4", 9_400_000), ("Kiểm tra lưu lượng.py", 3_100), ("Hồ sơ gửi tư vấn.zip", 7_700_000)];
        for (int i = 0; i < files.Length; i++)
        {
            string path = Path.Combine(root, files[i].Item1);
            using (var stream = File.Create(path)) stream.SetLength(files[i].Item2);
            File.SetLastWriteTime(path, new DateTime(2026, 12, 21 - i, 16 - i, 5 * i, 0));
        }
        return root;
    }

    static async Task ShowFiles(Host host, Func<string, Task> show)
    {
        string root = Project();
        try
        {
            var files = host.Model.Files;
            files.TogglePin(root);
            await files.GoAsync(root);
            files.OpenTab(Path.Combine(root, "02 Khối lượng"), activate: false);
            files.OpenTab(Path.Combine(root, "04 Ảnh công trường"), activate: false);
            await Host.Until(() => files.Current.Items.Count == 13);
            await show(root);
        }
        finally
        {
            host.Model.Files.Dispose();
            Directory.Delete(Path.GetFullPath(Path.Combine(root, "..", "..", "..")), true);
        }
    }

    [Theory]
    [InlineData(ThemeChoice.Dark)]
    [InlineData(ThemeChoice.Light)]
    public Task Files_page_renders(ThemeChoice theme) => Host.Run(host => ShowFiles(host, async root =>
    {
        string name = theme.ToString().ToLowerInvariant();
        host.Model.Options.ThemeIndex = (int)theme;
        host.Shot(name + "-files-1-folder");
        var list = host.Find<Avalonia.Controls.ListBox>("List");
        list.Focus();
        list.SelectedIndex = 4;
        list.SelectedItems!.Add(host.Model.Files.Current.Items[6]);
        host.Shot(name + "-files-2-selected");
        host.Press(Key.L, RawInputModifiers.Control);
        // Đường dẫn thật chứa tên tài khoản Windows của người chụp, không được lọt vào ảnh.
        var box = host.Find<Avalonia.Controls.TextBox>("PathBox");
        box.Text = @"C:\Công trình 2026\Khu công nghiệp Sóng Thần\DA01 Nhà máy Bình Dương";
        box.SelectAll();
        host.Shot(name + "-files-3-path");
        host.Press(Key.Escape);
        host.Press(Key.F, RawInputModifiers.Control);
        host.Type("khong co");
        host.Shot(name + "-files-4-nothing");
        host.Press(Key.Escape);
        host.Type("tang");
        host.Shot(name + "-files-7-filter");
        host.Press(Key.Escape);
        await host.Model.Files.GoAsync(Path.Combine(root, "Đã xoá"));
        host.Shot(name + "-files-5-missing");
        for (int i = 0; i < 9; i++) host.Model.Files.NewTab();
        await Host.Until(() => host.Model.Files.Current.Items.Count > 0);
        host.Shot(name + "-files-6-many-tabs");
    }), page: AppPage.Files);

    [Fact]
    public Task Files_page_fits_a_narrow_window() => Host.Run(host => ShowFiles(host, async _ =>
    {
        host.Shot("narrow-files-1");
        host.Press(Key.B, RawInputModifiers.Control);
        await Task.Delay(400, TestContext.Current.CancellationToken);
        host.Shot("narrow-files-2-sidebar");
    }), width: 600, height: 720, page: AppPage.Files);

    static void SeedStudio(Host host)
    {
        host.Studio.Folder = Path.Combine(host.Folder, "Video");
        Directory.CreateDirectory(host.Studio.Folder);
        string[] made = ["Explorer duyệt tệp bằng nhiều tab.mp4", "Thông báo họp giao ban tuần 52.mp3", "Mẹo tìm tệp không cần dấu.mp4"];
        for (int i = 0; i < made.Length; i++)
        {
            string path = Path.Combine(host.Studio.Folder, made[i]);
            File.WriteAllText(path, "");
            File.SetLastWriteTime(path, DateTime.Now.AddHours(-i * 20));
        }
    }

    static async Task ShowStudio(Host host, string name)
    {
        var studio = host.Model.Studio;
        await Host.Until(() => studio.IsReady);
        studio.Script = "Kính gửi các anh chị,\n\nHọp giao ban tuần 52 bắt đầu lúc 8 giờ sáng thứ Sáu tại phòng họp tầng 3. Mỗi tổ chuẩn bị báo cáo tiến độ lắp đặt ống gió và danh sách vật tư còn thiếu.";
        host.Shot(name + "-studio-1-read");
        studio.ReadCommand.Execute(null);
        await Host.Until(() => host.Studio.Jobs.Count == 1);
        host.Studio.Say("""{"progress": 0.42, "note": "Đọc câu 1/2"}""");
        await Host.Until(() => studio.Progress > 40);
        host.Shot(name + "-studio-2-busy");
        host.Studio.Say(System.Text.Json.JsonSerializer.Serialize(new { file = Path.Combine(host.Studio.Folder, "Thông báo họp giao ban tuần 52.mp3"), duration = 14.0, errors = 0.0 }));
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy);
        host.Shot(name + "-studio-3-result");
        studio.DismissResult();
        studio.Show(StudioSection.Video);
        await Host.Until(() => studio.Picture is not null);
        host.Shot(name + "-studio-4-video");
        studio.Show(StudioSection.Voices);
        studio.ToggleAdding();
        studio.VoiceOwner = "Nguyễn Lan";
        host.Shot(name + "-studio-5-voices");
        host.Studio.OwnWords.Clear();
        host.Studio.OwnWords.Add("""{"word": "AHU", "say": "a hát u", "own": true}""");
        studio.Show(StudioSection.Words);
        await Host.Until(() => studio.Words.Count == 3);
        studio.EditWord(studio.Words[0]);
        host.Shot(name + "-studio-6-words");
    }

    [Theory]
    [InlineData(ThemeChoice.Dark)]
    [InlineData(ThemeChoice.Light)]
    public Task Studio_page_renders(ThemeChoice theme) => Host.Run(async host =>
    {
        host.Model.Options.ThemeIndex = (int)theme;
        await ShowStudio(host, theme.ToString().ToLowerInvariant());
    }, prepare: SeedStudio, page: AppPage.Studio);

    [Fact]
    public Task Studio_fits_a_narrow_window_and_explains_setup() => Host.Run(async host =>
    {
        await Host.Until(() => host.Model.Studio.NeedsSetup);
        host.Shot("narrow-studio-0-setup");
        host.Studio.Installed = true;
        await host.Model.Studio.Reload();
        await ShowStudio(host, "narrow");
    }, width: 600, height: 720, prepare: host => { SeedStudio(host); host.Studio.Installed = false; }, page: AppPage.Studio);

    [Theory]
    [InlineData(1180, ThemeChoice.Dark)]
    [InlineData(1180, ThemeChoice.Light)]
    [InlineData(560, ThemeChoice.Dark)]
    [InlineData(560, ThemeChoice.Light)]
    public Task Records_page_renders(double width, ThemeChoice theme) => RecordsTests.Run(async (host, records) =>
    {
        string name = "records-" + width + "-" + theme.ToString().ToLowerInvariant();
        host.Model.Options.ThemeIndex = (int)theme;
        var page = host.Find<RecordsView>("RecordsPage");
        void Shot(string what) { Host.Settle(); RecordsTests.Fits(host, page); host.Shot(name + "-" + what); }
        Shot("1-start");
        records.Question = "D21 nổi dùng bảo ôn nào?";
        host.Studio.Records.Answer = """{"kind": "model", "title": "Qwen · trích theo nguồn · DA01", "text": "Mã: D21 • Vị trí: nổi ngoài trời • Bảo ôn: 13 mm, bọc thêm lớp nhôm theo ghi chú của tư vấn ngày 14/12", "sources": [{"ref": "DA01 - Tra cứu vật tư.xlsx › Vật tư!12", "text": "Mã: D21 • Vị trí: nổi ngoài trời • Bảo ôn: 13 mm, bọc thêm lớp nhôm theo ghi chú của tư vấn ngày 14/12", "file": "DA01 - Tra cứu vật tư.xlsx", "line": 12, "chosen": true}, {"ref": "[projects/DA01 #4]", "text": "Ống D21 âm tường dùng 10 mm.", "file": "", "line": 0, "chosen": false}], "files": [], "more": false}""";
        await records.AskAsync();
        Shot("2-answer");
        records.Project = records.Projects[1];
        await records.RegisterAsync();
        Shot("3-blocked");
        records.Project = records.Projects[0];
        records.PlaceIndex = 2;
        records.Question = "mặt bằng B2";
        host.Studio.Records.Answer = """{"kind": "files", "title": "Tệp · DA01", "text": "", "sources": [], "files": ["02 Bản vẽ/B2/Mặt bằng thông gió tầng hầm B2 - phát hành lần 3.dwg", "03 Thuyết minh/B2 thuyết minh.pdf"], "more": true}""";
        await records.AskAsync();
        Shot("4-files");
        records.Read(records.Answer!.Files[1]);
        host.Studio.Records.Held = "read";
        records.Question = new string('ố', 210);
        Shot("5-too-long");
        records.Question = "tầng B2";
        var reading = records.AskAsync();
        Shot("6-busy");
        records.Stop();
        await reading;
        var memory = await RecordsTests.Open(host, records);
        memory.Ask(memory.Items[0]);
        Shot("7-memory");
        memory.Revise(memory.Items[2]);
        Shot("8-draft");
    }, width);

    [Theory]
    [InlineData(1180, ThemeChoice.Dark)]
    [InlineData(1180, ThemeChoice.Light)]
    [InlineData(560, ThemeChoice.Dark)]
    [InlineData(560, ThemeChoice.Light)]
    public Task Server_page_renders(double width, ThemeChoice theme) => ServerTests.Run(async (host, launch) =>
    {
        string name = "server-" + width + "-" + theme.ToString().ToLowerInvariant();
        host.Model.Options.ThemeIndex = (int)theme;
        launch.ShowTool(host.Launcher.Local[0]);
        Host.Settle();
        RecordsTests.Fits(host, host.Find<ServerView>("ServerPage"));
        host.Shot(name + "-1");
        launch.ShowTool(host.Launcher.Local[1]);
        host.Launcher.Local[2] = ServerTests.Qwen(@"C:\Users\ten\LocalAI9B\AI.ps1", @"C:\Users\ten\AppData\Local\XMCP\offline-ai\lmstudio-9b.enabled");
        launch.Reload();
        Host.Settle();
        RecordsTests.Fits(host, host.Find<ServerView>("ServerPage"));
        host.Shot(name + "-2-missing");
        await Task.CompletedTask;
    }, width, LaunchTests.Server("web") with { About = "Kết nối bằng OpenSSH, theo mục Host web trong tệp cấu hình SSH." },
        ServerTests.Private(@"C:\VPS\Connect-Vps.ps1", @"C:\VPS\4CPUx24GB\.env"), ServerTests.Qwen());
}
