using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.VisualTree;
using SkiaSharp;
using XEnterprise.Controls;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

/// <summary>Soạn bài hướng dẫn: đọc, ghi, khoanh vùng nhấn.</summary>
[Collection("ui")]
public sealed class LessonTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("xe-bai-").FullName;
    static string Shipped => Path.Combine(LocalStudio.FindRoot(AppContext.BaseDirectory)!, "launcher", "lessons", "explorer");

    public void Dispose() => Directory.Delete(root, true);

    string Picture(string name, int width, int height, SKColor? color = null)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color ?? SKColors.Teal);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        string path = Path.Combine(root, name);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    static LessonScene Scene(string? image = null, Rect? focus = null) => new("Tiêu đề", "Gợi ý", "Lời đọc.", image, null, focus);
    static JsonObject Json(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();

    // ---- Tệp bài ----

    public static TheoryData<string> Lessons => [.. Directory.GetFiles(Shipped, "*.json").Select(path => Path.GetFileName(path))];

    [Theory]
    [MemberData(nameof(Lessons))]
    public void Shipped_lessons_survive_a_round_trip(string name)
    {
        string copy = Path.Combine(root, "bản sao", "bai.json");
        LessonFile.Save(LessonFile.Load(Path.Combine(Shipped, name)), copy);
        JsonObject before = Json(Path.Combine(Shipped, name)), after = Json(copy);
        Assert.Equal(before["title"]!.ToJsonString(), after["title"]!.ToJsonString());
        Assert.Equal(before["size"]!.ToJsonString(), after["size"]!.ToJsonString());
        Assert.Equal((string?)before["kind"] ?? "huong-dan", (string?)after["kind"]);
        foreach (var (old, made) in before["scenes"]!.AsArray().Zip(after["scenes"]!.AsArray()))
        {
            Assert.Equal(old!.AsObject().Select(pair => pair.Key).Order(), made!.AsObject().Select(pair => pair.Key).Order());
            foreach (string field in new[] { "title", "tip", "say", "points", "click", "transition" })
                Assert.Equal(old[field]?.ToJsonString(), made[field]?.ToJsonString());
            if (old["focus"] is { } focus)
                Assert.All(focus.AsArray().Zip(made["focus"]!.AsArray()), pair => Assert.InRange((double)pair.Second!, (double)pair.First! - 1, (double)pair.First! + 1));
            foreach (string field in new[] { "image", "after" })
                if ((string?)old[field] is { } image)
                    Assert.Equal(File.ReadAllBytes(Path.Combine(Shipped, image)), File.ReadAllBytes(Path.Combine(root, "bản sao", (string)made[field]!)));
        }
        // Ảnh dùng ở nhiều cảnh chỉ chép một lần.
        int used = before["scenes"]!.AsArray().SelectMany(scene => new[] { (string?)scene!["image"], (string?)scene["after"] }).OfType<string>().Distinct().Count();
        Assert.Equal(used + 1, Directory.GetFiles(Path.Combine(root, "bản sao")).Length);
    }

    [Fact]
    public void A_picture_of_another_shape_is_centred_instead_of_stretched()
    {
        string wide = Picture("ngang.png", 1000, 500), tall = Picture("doc.png", 200, 400, SKColors.Red), path = Path.Combine(root, "bai", "bai.json");
        LessonFile.Save(new LessonContent("Bài", "vi", "huong-dan", [Scene(wide), Scene(tall, new Rect(0, 0, 0.5, 0.5)), Scene()]), path);
        var lesson = Json(path);
        Assert.Equal("[1000,500]", lesson["size"]!.ToJsonString());
        // Ảnh 200×400 vào khung 1000×500 còn 250×500, bắt đầu từ cột 375.
        Assert.Equal("[375,0,500,250]", lesson["scenes"]![1]!["focus"]!.ToJsonString());
        using var made = SKBitmap.Decode(Path.Combine(root, "bai", (string)lesson["scenes"]![1]!["image"]!));
        Assert.Equal((1000, 500), (made.Width, made.Height));
        Assert.Equal(SKColors.Red, made.GetPixel(500, 250));
        Assert.NotEqual(SKColors.Red, made.GetPixel(300, 250));
        Assert.Null(lesson["scenes"]![2]!["image"]);
    }

    [Fact]
    public void Saving_again_in_place_copies_nothing_and_a_new_picture_drops_the_old_click()
    {
        string path = Path.Combine(root, "bai", "bai.json");
        LessonFile.Save(new LessonContent("Bài", "vi", "meo", [Scene(Picture("a.png", 400, 200)), Scene(Picture("b.png", 400, 200)), Scene()]), path);
        var file = Json(path);
        file["scenes"]![0]!["click"] = new JsonArray(10, 20);
        file["scenes"]![1]!["click"] = new JsonArray(30, 40);
        File.WriteAllText(path, file.ToJsonString());
        string[] before = Directory.GetFiles(Path.Combine(root, "bai"));

        LessonFile.Save(LessonFile.Load(path), path);
        Assert.Equal(before, Directory.GetFiles(Path.Combine(root, "bai")));

        var lesson = LessonFile.Load(path);
        LessonFile.Save(lesson with { Scenes = [lesson.Scenes[0] with { Image = Picture("c.png", 800, 400) }, .. lesson.Scenes.Skip(1)] }, path);
        file = Json(path);
        Assert.Null(file["scenes"]![0]!["click"]);
        Assert.Equal("[30,40]", file["scenes"]![1]!["click"]!.ToJsonString());
        Assert.Equal("[400,200]", file["size"]!.ToJsonString());
    }

    [Fact]
    public void A_failed_save_keeps_the_old_lesson()
    {
        string path = Path.Combine(root, "bai", "bai.json"), broken = Path.Combine(root, "hong.png");
        LessonFile.Save(new LessonContent("Bài", "vi", "meo", [Scene(Picture("a.png", 400, 200)), Scene(), Scene()]), path);
        string before = File.ReadAllText(path);
        File.WriteAllText(broken, "không phải ảnh");
        Assert.Throws<InvalidDataException>(() => LessonFile.Save(new LessonContent("Khác", "vi", "meo", [Scene(broken), Scene(), Scene()]), path));
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"title": 7, "lang": ["vi"], "size": [1], "scenes": [null]}""")]
    [InlineData("""{"title": "a", "lang": "vi", "size": [10, 10], "scenes": [{"title": null}]}""")]
    public void A_damaged_lesson_is_a_message(string content)
    {
        string path = Path.Combine(root, "hong.json");
        File.WriteAllText(path, content);
        Assert.Contains("hong.json", Assert.Throws<InvalidDataException>(() => LessonFile.Load(path)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stale_editor_preserves_the_newer_lesson_and_can_save_a_copy()
    {
        string path = Path.Combine(root, "Bài", "bai.json");
        LessonFile.Save(new LessonContent("Bài", "vi", "meo", [Scene(), Scene(), Scene()]), path);
        var initial = LessonFile.Load(path);
        LessonEditorViewModel Editor() => new(root, root, [], null, initial, path);
        var first = Editor();
        var second = Editor();
        first.Scenes[0].Title = "Cửa sổ thứ nhất";
        second.Scenes[1].Title = "Cửa sổ thứ hai";
        var restored = LessonEditorViewModel.Restore(second.Draft(), root, root, []);
        await first.SaveAsync();
        await restored.SaveAsync();
        Assert.Equal("Cửa sổ thứ nhất", LessonFile.Load(path).Scenes[0].Title);
        Assert.True(restored.IsChanged);
        Assert.Null(restored.Path);
        await restored.SaveAsync();
        Assert.NotEqual(path, restored.Path);
        Assert.Equal("Cửa sổ thứ hai", LessonFile.Load(restored.Path!).Scenes[1].Title);
        first.Scenes[2].Title = "Sửa tiếp";
        await first.SaveAsync();
        Assert.Equal("Sửa tiếp", LessonFile.Load(path).Scenes[2].Title);
    }

    [Fact]
    public async Task The_renderer_accepts_what_the_editor_writes()
    {
        Assert.SkipUnless(LocalStudio.HasPython, "Máy này chưa có môi trường Python của dự án");
        string path = Path.Combine(root, "bai", "bai.json");
        LessonFile.Save(new LessonContent("Ống gió tầng 6", "vi", "co-gi-moi",
            [Scene(Picture("a.png", 1280, 720), new Rect(0.95, 0.95, 0.05, 0.05)), Scene(Picture("b.png", 300, 900), new Rect(0, 0, 1, 1)) with { Points = ["Một", "Hai"] }, Scene()]), path);
        // Xin một cảnh không có: bài phải qua hết các bước kiểm rồi mới báo số cảnh.
        var problem = await Assert.ThrowsAsync<StudioProblem>(async () =>
        {
            await foreach (var _ in new LocalStudio().RunAsync("tutorial", ["preview", path, "--scene", "99", "--out", Path.Combine(root, "a.png")], null, TestContext.Current.CancellationToken)) { }
        });
        Assert.Equal("Bài có 3 cảnh.", problem.Message);
    }

    [Fact]
    public async Task The_real_engine_builds_a_lesson_from_the_editor()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("XE_STUDIO_REAL") == "1", "Đặt XE_STUDIO_REAL=1 trên máy đã cài giọng đọc");
        string path = Path.Combine(root, "Ống gió tầng 6", "bai.json"), video = Path.Combine(root, "Ống gió tầng 6.mp4");
        LessonFile.Save(new LessonContent("Ống gió tầng 6", "vi", "huong-dan",
        [
            new("Bài do trình soạn ghi", "Ba cảnh ngắn", "Đây là cảnh mở đầu, chỉ có chữ."),
            new("Khoanh vùng cần nhấn", "Kéo chuột trên ảnh", "Video phóng tới đúng chỗ đã khoanh.", Path.Combine(Shipped, "thu-muc.webp"), null, new Rect(0.22, 0.15, 0.7, 0.14)),
            new("Ảnh khác tỷ lệ", "Ảnh dọc nằm giữa khung", "Ảnh dọc nằm giữa khung, không bị kéo méo.", Picture("doc.png", 300, 700, SKColors.Orange), null, new Rect(0, 0, 1, 0.5)),
        ]), path);
        string? done = null;
        await foreach (var line in new LocalStudio().RunAsync("tutorial", ["build", path, "--out", video], null, TestContext.Current.CancellationToken))
            done = line.GetRawText();
        Assert.True(new FileInfo(video).Length > 100_000, done);
        Assert.True(File.Exists(video + ".json"));
        if (Environment.GetEnvironmentVariable("XE_SHOTS") is { Length: > 0 } shots) File.Copy(video, Path.Combine(shots, "trinh-soan.mp4"), overwrite: true);
    }

    // ---- Giao diện ----

    static Task Run(Func<Host, StudioViewModel, Task> test, double height = 780) => Host.Run(async host =>
    {
        await Host.Until(() => host.Model.Studio.IsReady);
        host.Model.Studio.Show(StudioSection.Video);
        Host.Settle();
        await test(host, host.Model.Studio);
    }, height: height, prepare: host => { host.Studio.Folder = Path.Combine(host.Folder, "Video"); Directory.CreateDirectory(host.Studio.Folder); }, page: AppPage.Studio);

    static void Fill(LessonEditorViewModel editor)
    {
        foreach (var scene in editor.Scenes) (scene.Title, scene.Tip, scene.Say) = ("Tiêu đề", "Gợi ý", "Lời đọc của cảnh này.");
    }

    [Fact]
    public Task Pictures_become_a_lesson_ready_to_build() => Run(async (host, studio) =>
    {
        studio.NewLesson();
        Host.Settle();
        var editor = studio.Editor!;
        Assert.False(studio.ShowBuild);
        Assert.Equal("Đặt tên cho bài.", host.Find<TextBlock>("LessonProblem").Text);
        // Ô tên bài nhận bàn phím ngay, gõ được tiếng Việt.
        host.Type("Oongs gios taangf 6");
        Assert.Equal("Ống gió tầng 6", editor.Title);
        Assert.Equal("Cần ít nhất ba cảnh, hiện có 0.", editor.Problem);

        editor.AddPictures([Picture("1.png", 1180, 780), Picture("2.png", 1180, 780)]);
        editor.AddText();
        Assert.Equal([1, 2, 3], editor.Scenes.Select(scene => scene.Number));
        Assert.Equal("Cảnh 1 chưa có tiêu đề, còn 2 cảnh khác chưa xong.", editor.Problem);
        Fill(editor);
        Assert.Null(editor.Problem);
        editor.Scene = editor.Scenes[0];
        await Host.Until(() => editor.Scene.Picture is not null);

        // Kéo chuột trên ảnh để khoanh, bấm một cái để bỏ.
        var box = host.Find<FocusBox>("FocusBox");
        Point At(double x, double y) => box.TranslatePoint(new Point(box.Bounds.Width * x, box.Bounds.Height * y), host.Window)!.Value;
        host.Window.MouseDown(At(0.25, 0.25), MouseButton.Left);
        host.Window.MouseMove(At(0.6, 0.6));
        host.Window.MouseUp(At(0.75, 0.5), MouseButton.Left);
        Host.Settle();
        var area = editor.Scene.Focus!.Value;
        Assert.Equal((0.25, 0.25, 0.5, 0.25), (Math.Round(area.X, 2), Math.Round(area.Y, 2), Math.Round(area.Width, 2), Math.Round(area.Height, 2)));

        string expected = Path.Combine(host.Studio.Folder, "bai-hoc", "Ống gió tầng 6", "bai.json");
        host.Studio.MoreLessons.Add(new JsonObject { ["path"] = expected, ["title"] = "Ống gió tầng 6", ["lang"] = "vi", ["kind"] = "huong-dan" }.ToJsonString());
        await editor.SaveCommand.ExecuteAsync(null);
        await Host.Until(() => studio.Lesson?.Path == expected);
        Assert.Null(studio.Editor);
        Assert.True(studio.ShowBuild);
        Assert.Equal(3, LessonFile.Load(expected).Scenes.Count);

        // Sửa lại thì ghi vào đúng bài đó, không tạo bài thứ hai.
        await studio.EditLessonAsync();
        Assert.Equal(area.X, studio.Editor!.Scenes[0].Focus!.Value.X, 2);
        studio.Editor.Scenes[0].Title = "Đã sửa";
        await studio.Editor.SaveCommand.ExecuteAsync(null);
        await Host.Until(() => studio.Editor is null, 60);
        Assert.Equal("Đã sửa", LessonFile.Load(expected).Scenes[0].Title);
        Assert.Single(Directory.GetDirectories(Path.Combine(host.Studio.Folder, "bai-hoc")));
    });

    [Fact]
    public Task Shipped_lessons_open_as_a_copy() => Run(async (host, studio) =>
    {
        string original = Path.Combine(Shipped, "meo.json"), before = File.ReadAllText(original);
        host.Studio.MoreLessons.Add(new JsonObject { ["path"] = original, ["title"] = "Mẹo", ["lang"] = "vi", ["kind"] = "meo" }.ToJsonString());
        studio.Show(StudioSection.Read);
        studio.Show(StudioSection.Video);
        await Host.Until(() => studio.Lessons.Count == 3);
        studio.Lesson = studio.Lessons[2];
        await studio.EditLessonAsync();
        Assert.EndsWith("(bản sao)", studio.Editor!.Title, StringComparison.Ordinal);
        Assert.Equal("meo", studio.Editor.Kind!.Id);
        await studio.Editor.SaveCommand.ExecuteAsync(null);
        await Host.Until(() => studio.Editor is null, 60);
        Assert.Equal(before, File.ReadAllText(original));
        Assert.Single(Directory.GetFiles(host.Studio.Folder, "bai.json", SearchOption.AllDirectories));
    });

    [Fact]
    public Task Closing_an_unsaved_lesson_can_be_undone() => Run((host, studio) =>
    {
        studio.NewLesson();
        var editor = studio.Editor!;
        editor.Close();
        Assert.Null(studio.Editor);
        Assert.False(host.Model.HasToast);

        studio.NewLesson();
        editor = studio.Editor!;
        editor.Title = "Bài đang dở";
        editor.Close();
        Assert.Equal("Mở lại", host.Model.ToastAction);
        host.Model.RunToast();
        Assert.Same(editor, studio.Editor);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task An_unsaved_lesson_comes_back_after_a_restart()
    {
        string data = Path.Combine(root, "dữ liệu"), video = Path.Combine(root, "Video"), pasted = "";
        void Prepare(Host host) => host.Studio.Folder = Directory.CreateDirectory(video).FullName;
        await Host.Run(async host =>
        {
            await Host.Until(() => host.Model.Studio.IsReady);
            host.Model.Studio.NewLesson();
            var editor = host.Model.Studio.Editor!;
            editor.Title = "Bài đang dở";
            editor.Paste(path => File.Copy(Picture("chụp.png", 640, 360), path));
            pasted = editor.Scene!.Image!;
            (editor.Scene.Focus, editor.Scene.Points, editor.Scene.Say) = (new Rect(0.1, 0.2, 0.3, 0.4), "Một\nHai", "Lời đọc.");
            host.Model.Studio.Dispose();
        }, folder: data, prepare: Prepare, page: AppPage.Studio);

        await Host.Run(async host =>
        {
            await Host.Until(() => host.Model.Studio.Editor is not null);
            var studio = host.Model.Studio;
            var editor = studio.Editor!;
            Assert.Equal(("Bài đang dở", true), (editor.Title, editor.IsChanged));
            Assert.Equal((pasted, new Rect(0.1, 0.2, 0.3, 0.4), "Một\nHai", "Lời đọc."), (editor.Scene!.Image, editor.Scene.Focus!.Value, editor.Scene.Points, editor.Scene.Say));
            editor.AddText();
            editor.AddText();
            Fill(editor);
            await editor.SaveCommand.ExecuteAsync(null);
            await Host.Until(() => studio.Editor is null, 60);
            // Lưu xong thì bản nháp và ảnh dán không còn, bài đã có bản chép của ảnh.
            studio.Dispose();
            Assert.False(File.Exists(pasted));
            Assert.False(File.Exists(Path.Combine(data, "bai-dang-soan.json")));
            Assert.True(File.Exists(LessonFile.Load(Path.Combine(video, "bai-hoc", "Bài đang dở", "bai.json")).Scenes[0].Image));
        }, folder: data, prepare: Prepare, page: AppPage.Studio);

        await Host.Run(async host =>
        {
            await Host.Until(() => host.Model.Studio.IsReady);
            Assert.Null(host.Model.Studio.Editor);
        }, folder: data, prepare: Prepare, page: AppPage.Studio);
    }

    [Theory]
    [InlineData("hỏng")]
    [InlineData("null")]
    [InlineData("""{"Title": null}""")]
    [InlineData("""{"Title": "a", "Scenes": [null]}""")]
    [InlineData("""{"Title": "a", "Scenes": [{"Focus": [1]}]}""")]
    public void A_damaged_draft_is_ignored(string content)
    {
        File.WriteAllText(Path.Combine(root, "bai-dang-soan.json"), content);
        Assert.Null(new Storage(root).LoadDraft());
    }

    string[] KeptDrafts => Directory.GetFiles(root, "bai-dang-soan.hong-*.json");

    /// <summary>Bản nháp là công soạn chưa lưu ở đâu khác. Không đọc được thì cũng không được ghi đè hay xoá mất.</summary>
    [Theory]
    [InlineData("{\"Title\": \"dở", false)]
    [InlineData("{\"Title\": \"dở", true)]
    [InlineData("null", false)]
    [InlineData("""{"Title": "a", "Scenes": [{"Focus": [1]}]}""", true)]
    public void An_unreadable_draft_is_kept(string content, bool delete)
    {
        string file = Path.Combine(root, "bai-dang-soan.json");
        File.WriteAllText(file, content);
        var storage = new Storage(root);
        Assert.Null(storage.LoadDraft());
        if (delete) storage.DeleteDraft();
        else Assert.True(storage.Save(new StoredDraft { Title = "mới" }));
        Assert.Equal(content, File.ReadAllText(Assert.Single(KeptDrafts)));
        Assert.Contains(root, storage.DraftProblem, StringComparison.Ordinal);
        // Bản nháp mới là của lượt này, nên ghi và xoá như thường.
        Assert.True(storage.Save(new StoredDraft { Title = "mới" }));
        Assert.Equal("mới", new Storage(root).LoadDraft()!.Title);
        storage.DeleteDraft();
        Assert.False(File.Exists(file));
        Assert.Single(KeptDrafts);
    }

    [Fact]
    public async Task A_draft_held_by_another_program_is_waited_for_and_never_lost()
    {
        string file = Path.Combine(root, "bai-dang-soan.json");
        new Storage(root).Save(new StoredDraft { Title = "giữ" });
        var held = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
        var letting = Task.Run(async () => { await Task.Delay(60); held.Dispose(); }, TestContext.Current.CancellationToken);
        Assert.Equal("giữ", new Storage(root).LoadDraft()!.Title);
        await letting;

        var storage = new Storage(root);
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(storage.LoadDraft());
            // Linux cho đổi tên tệp đang mở, nên ở đó tệp đã được cất ngay.
            if (OperatingSystem.IsWindows()) Assert.False(storage.Save(new StoredDraft { Title = "mới" }));
        }
        if (OperatingSystem.IsWindows())
        {
            // Đọc lại được thì bản nháp cũ trở về, không bị coi là hỏng nữa.
            Assert.Equal("giữ", storage.LoadDraft()!.Title);
            Assert.Null(storage.DraftProblem);
            Assert.True(storage.Save(new StoredDraft { Title = "sửa tiếp" }));
            Assert.Empty(KeptDrafts);
        }
    }

    [Fact]
    public Task An_unreadable_draft_is_reported_and_survives_a_new_lesson() => Host.Run(async host =>
    {
        await Host.Until(() => host.Model.Studio.IsReady && host.Model.HasToast);
        Assert.Contains("bai-dang-soan.hong-", host.Model.Toast, StringComparison.Ordinal);
        var studio = host.Model.Studio;
        studio.NewLesson();
        studio.Editor!.Close();
        Assert.Equal("{dở", File.ReadAllText(Assert.Single(Directory.GetFiles(host.Folder, "bai-dang-soan.hong-*.json"))));
    }, prepare: host => File.WriteAllText(Path.Combine(host.Folder, "bai-dang-soan.json"), "{dở"), page: AppPage.Studio);

    [Fact]
    public Task A_draft_is_written_while_editing() => Run(async (host, studio) =>
    {
        var before = StudioViewModel.DraftDelay;
        StudioViewModel.DraftDelay = TimeSpan.FromMilliseconds(20);
        try
        {
            string file = Path.Combine(host.Folder, "bai-dang-soan.json");
            studio.NewLesson();
            studio.Editor!.Title = "Đang gõ";
            await Host.Until(() => File.Exists(file));
            Assert.Equal("Đang gõ", new Storage(host.Folder).LoadDraft()!.Title);
            studio.Editor.Close();
            Assert.False(File.Exists(file));
        }
        finally { StudioViewModel.DraftDelay = before; }
    });

    [Fact]
    public Task Scenes_move_and_leave_with_their_numbers() => Run((host, studio) =>
    {
        studio.NewLesson();
        var editor = studio.Editor!;
        for (int i = 0; i < 3; i++) { editor.AddText(); editor.Scene!.Title = "Cảnh " + (char)('A' + i); }
        string Order() => string.Concat(editor.Scenes.Select(scene => scene.Number + scene.Title[^1..]));
        Assert.Equal("1A2B3C", Order());
        Assert.False(editor.LaterCommand.CanExecute(null));
        editor.Earlier();
        Host.Settle();
        Assert.Equal(("1A2C3B", "Cảnh C"), (Order(), editor.Scene!.Title));
        editor.Remove();
        Host.Settle();
        Assert.Equal(("1A2B", "Cảnh B"), (Order(), editor.Scene!.Title));
        // Lời quá dài được báo ngay lúc gõ.
        editor.Scene.Say = string.Join(' ', Enumerable.Repeat("từ", 70));
        Assert.True(editor.Scene.IsLong);
        Assert.Contains("Tách thành hai cảnh", editor.Scene.Length, StringComparison.Ordinal);
        editor.AddPictures([Path.Combine(root, "khong-co.png")]);
        Assert.Contains("Không mở được ảnh khong-co.png", host.Model.Toast, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_removed_scene_can_be_put_back() => Run((host, studio) =>
    {
        studio.NewLesson();
        var editor = studio.Editor!;
        for (int i = 0; i < 3; i++) { editor.AddText(); editor.Scene!.Title = "Cảnh " + (char)('A' + i); }
        editor.Scene = editor.Scenes[1];
        var scene = editor.Scene;
        Host.Settle();
        host.Click(Named(host, "Bỏ cảnh này"));
        Assert.Equal(["Cảnh A", "Cảnh C"], editor.Scenes.Select(one => one.Title));
        Assert.Equal(("Đã bỏ cảnh 2.", "Hoàn tác"), (host.Model.Toast, host.Model.ToastAction));
        host.Click(Named(host, "Hoàn tác"));
        Assert.Equal([(1, "Cảnh A"), (2, "Cảnh B"), (3, "Cảnh C")], editor.Scenes.Select(one => (one.Number, one.Title)));
        Assert.Same(scene, editor.Scene);
        // Cảnh lấy lại không được theo dõi hai lần, nếu không mỗi chữ gõ ghi nháp gấp đôi.
        int touched = 0;
        editor.Changed += () => touched++;
        scene.After = "a.png";
        int again = touched;
        editor.Scenes[0].After = "a.png";
        Assert.Equal(again, touched - again);
        return Task.CompletedTask;
    });

    static Button Named(Host host, string name) => host.Window.GetVisualDescendants().OfType<Button>()
        .First(button => button.IsEffectivelyVisible && (button.Content as string ?? AutomationProperties.GetName(button)) == name);

    [Fact]
    public Task The_warning_leads_to_the_empty_box() => Run(async (host, studio) =>
    {
        studio.NewLesson();
        Host.Settle();
        var editor = studio.Editor!;
        void Go() => host.Click(host.Find<TextBlock>("LessonProblem").FindAncestorOfType<Button>()!);
        async Task Lands(string box)
        {
            // FocusProblem chuyển tiêu điểm qua Dispatcher sau khi bố cục đổi.
            string? Current() => (host.Window.FocusManager!.GetFocusedElement() as Control)?.Name;
            await Host.Until(() => Current() == box);
            Assert.Equal(box, Current());
        }
        host.Find<TextBlock>("LessonProblem").FindAncestorOfType<Button>()!.Focus();
        Go();
        await Lands("TitleBox");
        host.Type("Bai");
        await Host.Until(() => editor.Title == "Bai" &&
            host.Find<TextBlock>("LessonProblem").Text == "Cần ít nhất ba cảnh, hiện có 0.");
        Go();
        await Lands("AddPictures");
        for (int i = 0; i < 4; i++) editor.AddText();
        Fill(editor);
        Assert.False(host.Find<TextBlock>("LessonProblem").IsEffectivelyVisible);
        (editor.Scenes[1].Say, editor.Scenes[2].Tip) = ("", "");
        editor.Scene = editor.Scenes[3];
        Host.Settle();
        Assert.Equal([false, true, true, false], Dots(host));
        Assert.Equal("Cảnh 2 chưa có lời đọc, còn 1 cảnh khác chưa xong.", host.Find<TextBlock>("LessonProblem").Text);
        Go();
        Assert.Same(editor.Scenes[1], editor.Scene);
        await Lands("SayBox");
        host.Type("xong");
        Assert.Equal([false, false, true, false], Dots(host));
        Assert.Equal("Cảnh 3 chưa có dòng gợi ý.", editor.Problem);
        Go();
        await Lands("TipBox");
        host.Type("xong");
        Assert.Equal([false, false, false, false], Dots(host));
    });

    /// <summary>Các ý còn trong bài thì máy dựng vẫn kiểm và vẫn vẽ, dù thể loại nào.</summary>
    [Fact]
    public Task Points_stay_in_reach_when_the_kind_changes() => Run((host, studio) =>
    {
        studio.NewLesson();
        var editor = studio.Editor!;
        editor.Title = "Bài";
        for (int i = 0; i < 3; i++) editor.AddText();
        Fill(editor);
        Host.Settle();
        var box = host.Find<TextBox>("PointsBox");
        editor.Kind = editor.Kinds.Single(kind => kind.Id == "huong-dan");
        Host.Settle();
        Assert.False(box.IsEffectivelyVisible);
        editor.Scenes[1].Points = "1\n2\n3\n4\n5\n6";
        Host.Settle();
        Assert.Equal("Cảnh 2 có quá 5 ý.", editor.Problem);
        host.Click(host.Find<TextBlock>("LessonProblem").FindAncestorOfType<Button>()!);
        Assert.Same(editor.Scenes[1], editor.Scene);
        Assert.True(box.IsFocused);
        // Xoá hết để gõ lại thì ô không biến mất giữa chừng.
        host.Press(Key.A, RawInputModifiers.Control);
        host.Press(Key.Back);
        host.Type("7");
        Assert.True(box.IsFocused);
        Assert.Equal("7", editor.Scene!.Points);
        Assert.True(editor.SaveCommand.CanExecute(null));
        return Task.CompletedTask;
    }, height: 1240);

    /// <summary>Ô các ý vừa xoá trống mà tự ẩn thì trang nhảy ngay lúc đang nhấn chuột, và cú bấm thành bôi đen.</summary>
    [Theory]
    [InlineData(1000, 700)]
    [InlineData(600, 720)]
    [InlineData(1180, 780)]
    public Task Emptying_the_points_moves_nothing_under_the_mouse(double width, double height) => Run(async (host, studio) =>
    {
        const string Words = "Câu thứ nhất của lời đọc.\nCâu thứ hai.\nCâu thứ ba";
        host.Window.Width = width;
        studio.NewLesson();
        var editor = studio.Editor!;
        editor.Title = "Bài";
        editor.AddPictures(new[] { "thu-muc", "chon", "loc" }.Select(picture => Path.Combine(Shipped, picture + ".webp")));
        Fill(editor);
        editor.Kind = editor.Kinds.Single(kind => kind.Id == "huong-dan");
        (editor.Scenes[1].Say, editor.Scenes[1].Points) = (Words, "1\n2\n3\n4\n5\n6");
        await Host.Until(() => editor.Scenes.All(scene => scene.Picture is not null), 60);
        host.Click(host.Find<TextBlock>("LessonProblem").FindAncestorOfType<Button>()!);
        TextBox points = host.Find<TextBox>("PointsBox"), say = host.Find<LessonEditor>("LessonEditor").GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "SayBox");
        Assert.True(points.IsFocused);
        host.Press(Key.A, RawInputModifiers.Control);
        host.Press(Key.Back);
        Point Top() => say.TranslatePoint(default, host.Window)!.Value;
        var before = Top();
        var end = before + new Point(say.Bounds.Width - 30, say.Bounds.Height - 12);
        host.Window.MouseDown(end, MouseButton.Left);
        Host.Settle();
        Assert.Equal(before, Top());
        host.Window.MouseMove(end + new Point(1, 0));
        host.Window.MouseUp(end + new Point(1, 0), MouseButton.Left);
        host.Type(" k");
        Assert.Equal(Words + " k", editor.Scenes[1].Say);

        // Nhấn chuột phải để dán: ô và menu còn nguyên.
        var middle = points.TranslatePoint(new(20, 20), host.Window)!.Value;
        host.Window.MouseDown(middle, MouseButton.Right);
        host.Window.MouseUp(middle, MouseButton.Right);
        Host.Settle();
        Assert.True(points.IsEffectivelyVisible);
        // Cảnh chưa từng có ý thì không bày ô này.
        editor.Scene = editor.Scenes[0];
        Host.Settle();
        Assert.False(points.IsEffectivelyVisible);
    }, height: height);

    /// <summary>Ảnh lớn khác cỡ phải vẽ lại nên lưu mất cả giây. Form vẫn gõ được trong lúc đó.</summary>
    LessonEditorViewModel Slow(Host host, StudioViewModel studio)
    {
        studio.NewLesson();
        var editor = studio.Editor!;
        editor.Title = "Bài";
        editor.AddPictures([Picture("0.png", 3840, 2160), .. Enumerable.Range(1, 4).Select(number => Picture(number + ".png", 3000 - number, 3000))]);
        Fill(editor);
        editor.Scene = editor.Scenes[0];
        Host.Settle();
        host.Click(Named(host, "Lưu bài"));
        Assert.True(editor.SaveCommand.IsRunning);
        return editor;
    }

    [Fact]
    public Task Words_typed_while_saving_are_kept_for_the_next_save() => Run(async (host, studio) =>
    {
        var editor = Slow(host, studio);
        string own = Path.Combine(host.Studio.Folder, "bai-hoc"), file = Path.Combine(own, "Bài", "bai.json");
        host.Studio.MoreLessons.Add(new JsonObject { ["path"] = file, ["title"] = "Bài", ["lang"] = "vi", ["kind"] = "huong-dan" }.ToJsonString());
        host.Find<TextBox>("TipBox").Focus();
        host.Press(Key.End);
        host.Type(" them");
        // Bấm Lưu lần nữa hay Đóng khi đang ghi đều không có tác dụng.
        host.Click(Named(host, "Lưu bài"));
        host.Click(Named(host, "Đóng"));
        Assert.True(editor.SaveCommand.IsRunning);
        Assert.Same(editor, studio.Editor);
        await Host.Until(() => !editor.SaveCommand.IsRunning, 60);
        Assert.Same(editor, studio.Editor);
        Assert.True(editor.IsChanged);
        Assert.Equal("Đã lưu bài, trừ phần vừa sửa trong lúc ghi. Bấm Lưu bài lần nữa.", host.Model.Toast);
        Assert.Equal("Gợi ý", LessonFile.Load(file).Scenes[0].Tip);

        host.Click(Named(host, "Lưu bài"));
        await Host.Until(() => studio.Editor is null, 60);
        Assert.False(editor.IsChanged);
        Assert.Equal("Gợi ý them", LessonFile.Load(file).Scenes[0].Tip);
        Assert.Single(Directory.GetDirectories(own));
    });

    [Fact]
    public Task A_scene_put_back_while_saving_is_not_lost() => Run(async (host, studio) =>
    {
        var editor = Slow(host, studio);
        host.Click(Named(host, "Bỏ cảnh này"));
        host.Click(Named(host, "Hoàn tác"));
        Assert.True(editor.SaveCommand.IsRunning);
        await Host.Until(() => !editor.SaveCommand.IsRunning, 60);
        Assert.Same(editor, studio.Editor);
        Assert.True(editor.IsChanged);
        Assert.Equal(5, editor.Scenes.Count);
    });

    /// <summary>Thoát khi đang ghi: bản nháp giữ đủ, và nhớ thư mục đã chọn nên lần sau không thành bài thứ hai.</summary>
    [Fact]
    public Task Leaving_while_saving_keeps_a_draft_of_the_same_lesson() => Run(async (host, studio) =>
    {
        var editor = Slow(host, studio);
        host.Find<TextBox>("TipBox").Focus();
        host.Press(Key.End);
        host.Type(" them");
        studio.Dispose();
        Assert.True(editor.SaveCommand.IsRunning);
        var draft = new Storage(host.Folder).LoadDraft()!;
        Assert.Equal("Gợi ý them", draft.Scenes[0].Tip);
        Assert.Equal(Path.Combine(host.Studio.Folder, "bai-hoc", "Bài", "bai.json"), draft.Path);
        await Host.Until(() => !editor.SaveCommand.IsRunning, 60);
    });

    [Fact]
    public Task A_failed_save_can_be_tried_again_in_the_same_folder() => Run(async (host, studio) =>
    {
        studio.NewLesson();
        var editor = studio.Editor!;
        editor.Title = "Bài";
        string picture = Picture("a.png", 640, 360);
        editor.AddPictures([picture, picture, picture]);
        Fill(editor);
        Host.Settle();
        File.Move(picture, picture + ".cất");
        host.Click(Named(host, "Lưu bài"));
        await Host.Until(() => host.Model.HasToast);
        Assert.StartsWith("Chưa lưu được bài", host.Model.Toast, StringComparison.Ordinal);
        Assert.True(editor.IsChanged);
        File.Move(picture + ".cất", picture);
        host.Click(Named(host, "Lưu bài"));
        await Host.Until(() => studio.Editor is null, 60);
        Assert.Single(Directory.GetDirectories(Path.Combine(host.Studio.Folder, "bai-hoc")));
    });

    [Fact]
    public Task A_removed_scene_cannot_be_put_back_into_a_saved_lesson() => Run(async (host, studio) =>
    {
        studio.NewLesson();
        var editor = studio.Editor!;
        editor.Title = "Bài";
        for (int i = 0; i < 4; i++) editor.AddText();
        Fill(editor);
        Host.Settle();
        host.Click(Named(host, "Bỏ cảnh này"));
        Assert.Equal("Hoàn tác", host.Model.ToastAction);
        host.Studio.ListGate = new TaskCompletionSource();
        host.Click(Named(host, "Lưu bài"));
        await Host.Until(() => studio.Editor is null, 60);
        // Máy còn đang đọc lại danh sách, nhưng bài đã đóng rồi.
        Assert.Equal(("Đã lưu bài “Bài”.", null), (host.Model.Toast, host.Model.ToastAction));
        host.Studio.ListGate.SetResult();
        await Host.Until(() => host.Model.Toast!.Contains("máy dựng chưa nhận", StringComparison.Ordinal));
    });

    /// <summary>Bỏ nhầm cảnh lúc đang ghi: báo ghi xong hay ghi hỏng đều không được lấy mất nút Hoàn tác.</summary>
    [Theory]
    [InlineData(false, "Đã bỏ cảnh 1. Đã lưu bài, trừ phần vừa sửa trong lúc ghi. Bấm Lưu bài lần nữa.")]
    [InlineData(true, "Đã bỏ cảnh 1. Chưa lưu được bài: Không tìm thấy ảnh 4.png.")]
    public Task A_scene_removed_while_saving_can_still_be_put_back(bool fails, string said) => Run(async (host, studio) =>
    {
        var editor = Slow(host, studio);
        // Ảnh cuối, chưa tới lượt chép.
        if (fails) File.Delete(Path.Combine(root, "4.png"));
        host.Click(Named(host, "Bỏ cảnh này"));
        Assert.True(editor.SaveCommand.IsRunning);
        await Host.Until(() => !editor.SaveCommand.IsRunning, 60);
        Assert.Equal((said, "Hoàn tác"), (host.Model.Toast, host.Model.ToastAction));
        host.Click(Named(host, "Hoàn tác"));
        Assert.Equal((5, 1), (editor.Scenes.Count, editor.Scene!.Number));
    });

    [Fact]
    public Task Saving_says_so_beside_the_button() => Run(async (host, studio) =>
    {
        var editor = Slow(host, studio);
        var saving = host.Find<TextBlock>("SavingNote");
        Assert.True(saving.IsEffectivelyVisible);
        Assert.Equal("Đang lưu bài…", saving.Text);
        host.Shot("wide-44-editor-saving");
        // Sửa thành thiếu ngay lúc đang ghi: hai câu không đè lên nhau.
        editor.Title = "";
        Host.Settle();
        var problem = host.Find<TextBlock>("LessonProblem");
        Assert.True(editor.SaveCommand.IsRunning && problem.IsEffectivelyVisible);
        double Top(Control control) => control.TranslatePoint(default, host.Window)!.Value.Y;
        Assert.True(Top(problem) >= Top(saving) + saving.Bounds.Height);
        await Host.Until(() => !editor.SaveCommand.IsRunning, 60);
        Assert.False(saving.IsEffectivelyVisible);
    });

    [Fact]
    public Task Saving_again_does_not_copy_the_pictures_again() => Run(async (host, studio) =>
    {
        var editor = Slow(host, studio);
        host.Find<TextBox>("TipBox").Focus();
        host.Type("them");
        await Host.Until(() => !editor.SaveCommand.IsRunning, 60);
        Assert.Same(editor, studio.Editor);
        host.Click(Named(host, "Lưu bài"));
        await Host.Until(() => studio.Editor is null, 60);
        string folder = Path.Combine(host.Studio.Folder, "bai-hoc", "Bài");
        Assert.Equal(5, Directory.GetFiles(folder, "anh-*").Length);
        Assert.All(LessonFile.Load(Path.Combine(folder, "bai.json")).Scenes, scene => Assert.True(File.Exists(scene.Image)));
    });

    /// <summary>Ảnh đã chép chỉ dùng lại khi vẫn đúng: tệp gốc chưa sửa, cỡ khung bài chưa đổi, bản chép còn đó.</summary>
    [Fact]
    public void A_copied_picture_is_used_again_only_while_it_is_right()
    {
        string wide = Picture("a.png", 640, 360), tall = Picture("b.png", 360, 640), path = Path.Combine(root, "bai", "bai.json");
        var copies = new LessonFile.Copies();
        string?[] Save(params string[] pictures)
        {
            LessonFile.Save(new LessonContent("Bài", "vi", "huong-dan", [.. pictures.Select(picture => Scene(picture))]), path, copies);
            return [.. LessonFile.Load(path).Scenes.Select(scene => scene.Image)];
        }
        var first = Save(wide, tall);
        Assert.Equal(first, Save(wide, tall));
        File.Delete(first[1]!);
        Assert.All(Save(wide, tall), picture => Assert.True(File.Exists(picture)));
        Picture("a.png", 640, 360, SKColors.Orange);
        File.SetLastWriteTimeUtc(wide, DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(File.ReadAllBytes(wide), File.ReadAllBytes(Save(wide, tall)[0]!));
        Assert.All(Save(tall, wide), picture => Assert.Equal(new PixelSize(360, 640), LessonFile.SizeOf(picture!)));
    }

    [Fact]
    public Task A_failed_save_leaves_the_keyboard_on_the_button() => Run(async (host, studio) =>
    {
        studio.NewLesson();
        var editor = studio.Editor!;
        editor.Title = "Bài";
        string picture = Picture("a.png", 640, 360);
        editor.AddPictures([picture, picture, picture]);
        Fill(editor);
        Host.Settle();
        File.Move(picture, picture + ".cất");
        var button = Named(host, "Lưu bài");
        button.Focus();
        host.Press(Key.Enter);
        await Host.Until(() => host.Model.HasToast);
        Assert.True(button.IsFocused);
        File.Move(picture + ".cất", picture);
        host.Press(Key.Enter);
        await Host.Until(() => studio.Editor is null, 60);
    });

    /// <summary>Soạn bài A rồi đóng khi chưa lưu. Lời mời Mở lại còn trên màn hình.</summary>
    static LessonEditorViewModel Closed(Host host, StudioViewModel studio)
    {
        // Bài kiểm làm việc chậm giữa lúc lời mời hiện và lúc bấm nó.
        host.Model.ToastTime = TimeSpan.FromMinutes(5);
        host.Click(Named(host, "Soạn bài mới"));
        host.Type("Baif A");
        var editor = studio.Editor!;
        host.Click(Named(host, "Đóng"));
        return editor;
    }

    [Fact]
    public Task Reopening_a_lesson_swaps_it_with_the_unsaved_one() => Run(async (host, studio) =>
    {
        var first = Closed(host, studio);
        host.Click(Named(host, "Soạn bài mới"));
        host.Type("Baif B");
        var second = studio.Editor!;
        host.Click(Named(host, "Mở lại"));
        Assert.Same(first, studio.Editor);
        // Hai lần bấm có chủ ý, cách nhau lâu hơn một cú bấm đúp.
        await Task.Delay(700, TestContext.Current.CancellationToken);
        host.Click(Named(host, "Mở lại"));
        Assert.Same(second, studio.Editor);
        Assert.Equal("Bài B", second.Title);
    });

    [Fact]
    public Task A_double_click_on_reopen_swaps_only_once() => Run(async (host, studio) =>
    {
        var first = Closed(host, studio);
        host.Click(Named(host, "Soạn bài mới"));
        host.Type("Baif B");
        host.Click(Named(host, "Mở lại"));
        await Task.Delay(120, TestContext.Current.CancellationToken);
        host.Click(Named(host, "Mở lại"));
        Assert.Same(first, studio.Editor);
    });

    /// <summary>Câu báo dài ở cửa sổ hẹp nhất: chữ xuống dòng, nút vẫn trọn trong khung.</summary>
    [Fact]
    public Task A_long_message_keeps_its_button_inside_at_the_narrowest_width() => Host.Run(host =>
    {
        host.Model.ShowToast("Đã lưu bài, trừ phần vừa sửa trong lúc ghi. Bấm Lưu bài lần nữa.", "Hoàn tác", () => { });
        Host.Settle();
        var card = host.Find<Border>("ToastCard");
        var button = FrameTests.Named(host, "Hoàn tác");
        double Right(Control control) => control.TranslatePoint(new(control.Bounds.Width, 0), host.Window)!.Value.X;
        Assert.True(Right(card) <= host.Window.Bounds.Width);
        Assert.True(Right(button) <= Right(card));
    }, width: 560);

    /// <summary>Ghi xong chỉ đóng đúng bài vừa ghi.</summary>
    [Fact]
    public Task A_lesson_opened_while_another_is_saving_stays_open() => Run(async (host, studio) =>
    {
        var first = Closed(host, studio);
        var second = Slow(host, studio);
        host.Click(Named(host, "Mở lại"));
        Assert.True(second.SaveCommand.IsRunning);
        await Host.Until(() => !second.SaveCommand.IsRunning, 60);
        Assert.False(second.IsChanged);
        Assert.Same(first, studio.Editor);
    });

    /// <summary>Bài không còn trên trang mà ghi hỏng thì phải mở lại được, nếu không phần đang soạn mất.</summary>
    [Fact]
    public Task A_save_that_fails_after_the_swap_offers_the_lesson_back() => Run(async (host, studio) =>
    {
        Closed(host, studio);
        var second = Slow(host, studio);
        File.Delete(Path.Combine(root, "4.png"));
        host.Click(Named(host, "Mở lại"));
        await Host.Until(() => !second.SaveCommand.IsRunning, 60);
        Assert.StartsWith("Chưa lưu được bài", host.Model.Toast, StringComparison.Ordinal);
        host.Click(Named(host, "Mở lại"));
        Assert.Same(second, studio.Editor);
    });

    static bool[] Dots(Host host) => [.. host.Find<ListBox>("SceneList").GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Select(dot => dot.IsEffectivelyVisible)];

    /// <summary>Cỡ cửa sổ mặc định: thấy ảnh và cả ba ô chữ cùng lúc. Hẹp hơn thì ảnh ở trên, vẫn khoanh được.</summary>
    [Theory]
    [InlineData(1180, true)]
    [InlineData(600, false)]
    public Task Picture_and_words_are_seen_together(double width, bool beside) => Host.Run(async host =>
    {
        await Host.Until(() => host.Model.Studio.IsReady);
        var studio = host.Model.Studio;
        studio.Show(StudioSection.Video);
        studio.NewLesson();
        var editor = studio.Editor!;
        editor.Title = "Làm quen với trang Tệp";
        editor.AddPictures(new[] { "thu-muc", "chon", "loc" }.Select(picture => Path.Combine(Shipped, picture + ".webp")));
        Fill(editor);
        editor.Scenes[2].Say = "";
        editor.Scene = editor.Scenes[1];
        await Host.Until(() => editor.Scenes.All(scene => scene.Picture is not null), 60);
        host.Shot((beside ? "wide" : "narrow") + "-43-editor");

        var box = host.Find<FocusBox>("FocusBox");
        Rect On(Control control) => new(control.TranslatePoint(default, host.Window)!.Value, control.Bounds.Size);
        var title = On(host.Find<TextBox>("SceneTitle"));
        if (beside)
        {
            double floor = On(host.Find<Border>("Footer")).Top;
            Assert.All(new Control[] { box, host.Find<TextBox>("SceneTitle"), host.Find<TextBox>("TipBox"), host.Find<TextBox>("SayBox") }, control => Assert.True(On(control).Bottom <= floor, control.Name));
            Assert.True(title.Left > On(box).Right);
        }
        else Assert.True(title.Top > On(box).Bottom && box.Bounds.Height <= 260);

        Point At(double x, double y) => On(box).TopLeft + new Point(box.Bounds.Width * x, box.Bounds.Height * y);
        host.Window.MouseDown(At(0.25, 0.25), MouseButton.Left);
        host.Window.MouseMove(At(0.6, 0.6));
        host.Window.MouseUp(At(0.75, 0.5), MouseButton.Left);
        Host.Settle();
        Assert.Equal((0.25, 0.5), (Math.Round(editor.Scene.Focus!.Value.X, 2), Math.Round(editor.Scene.Focus.Value.Width, 2)));

        // Trang khác của Studio không rộng ra theo.
        double Column() => host.Find<Border>("Footer").Child!.Bounds.Width;
        double wide = Column();
        editor.Close();
        Host.Settle();
        Assert.True(Column() <= Math.Min(wide, 760));
    }, width: width, prepare: host => { host.Studio.Folder = Path.Combine(host.Folder, "Video"); Directory.CreateDirectory(host.Studio.Folder); }, page: AppPage.Studio);

    [Theory]
    [InlineData(ThemeChoice.Dark)]
    [InlineData(ThemeChoice.Light)]
    public Task The_editor_renders(ThemeChoice theme) => Run(async (host, studio) =>
    {
        string name = theme.ToString().ToLowerInvariant();
        host.Model.Options.ThemeIndex = (int)theme;
        studio.NewLesson();
        Host.Settle();
        host.Shot(name + "-40-editor-empty");
        var editor = studio.Editor!;
        editor.Title = "Làm quen với trang Tệp";
        editor.AddPictures(new[] { "thu-muc", "chon", "loc" }.Select(picture => Path.Combine(Shipped, picture + ".webp")));
        editor.AddText();
        Fill(editor);
        editor.Scenes[1].Title = "Chọn nhiều tệp một lúc";
        editor.Scenes[1].Focus = new Rect(0.22, 0.15, 0.7, 0.14);
        editor.Scene = editor.Scenes[1];
        await Host.Until(() => editor.Scenes.Take(3).All(scene => scene.Picture is not null), 60);
        host.Shot(name + "-41-editor");
        editor.Kind = editor.Kinds.Single(kind => kind.Id == "co-gi-moi");
        host.Shot(name + "-42-editor-points");
    }, height: 1240);
}
