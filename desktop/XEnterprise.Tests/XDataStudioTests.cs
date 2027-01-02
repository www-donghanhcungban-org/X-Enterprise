using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using XEnterprise.Launch;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

[Collection("ui")]
public sealed class XDataStudioTests
{
    static async Task Vault(Func<Host, XDataRoot, string, string, Task> test)
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory("xe-studio-vault-").FullName;
        string video = Path.Combine(temp, "Video");
        Directory.CreateDirectory(video);
        var store = new XDataRoot(Path.Combine(temp, "profile"));
        var root = store.Create(Path.Combine(temp, "x-workspaces"));
        try
        {
            await Host.Run(host => test(host, store, root.Path, video),
                prepare: host => host.Studio.Folder = video, page: AppPage.Studio);
        }
        finally { Directory.Delete(temp, true); }
    }

    static string[] Saved(string root) => [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .Select(path => Path.GetRelativePath(root, path)).Order(StringComparer.Ordinal)];

    static StudioView View(Host host, XDataRoot store)
    {
        var view = host.Window.GetVisualDescendants().OfType<StudioView>().Single();
        view.Vault = store;
        return view;
    }

    static XDataWindow Picker(Host host) => host.Window.OwnedWindows.OfType<XDataWindow>().Single();

    static void Click(Window window, string text)
    {
        Host.Listed(window);
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == text)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Host.Settle();
        Host.Listed(window);
    }

    static void ClickNamed(Host host, string name)
    {
        host.Window.GetVisualDescendants().OfType<Button>()
            .Single(b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == name)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Host.Settle();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Outside_items_are_not_opened_or_shown_while_browsing_the_vault(bool standalone) => Vault((host, store, _, video) =>
    {
        string film = Path.Combine(video, "phim.mp4");
        File.WriteAllText(film, "fake");
        var model = ((App)Application.Current!).Compose(new FakeChat(), new Storage(Path.Combine(host.Folder, "khác")), new FakeSystem(),
            new VaultBrowser(store), new FakeStudio { Folder = video }, new ProjectBook(host.LaunchFolder), new FakeLauncher(),
            standalone ? AppPage.Studio : null);
        model.ShowPage(AppPage.Studio);
        int tabs = model.Files.Tabs.Count;

        model.Studio.Reveal(new StudioOutput(film, DateTime.Now));
        Assert.Equal("Mục này nằm ngoài x-workspaces nên không mở.", model.Toast);
        Assert.Equal((tabs, true), (model.Files.Tabs.Count, model.IsStudio));

        model.Toast = null;
        model.Studio.Open(new StudioOutput(film, DateTime.Now));
        Assert.Equal("Chưa mở được tệp này từ ứng dụng. Tệp vẫn ở thư mục Video của Studio.", model.Toast);
        Assert.True(model.IsStudio);
        return Task.CompletedTask;
    });

    // App thật duyệt bằng VaultBrowser, nơi mọi đường dẫn ngoài kho đều "không có".
    [Theory]
    [InlineData("Xin chào.mp3")]
    [InlineData("Xin chào.mp3.json")]
    public Task An_earlier_result_is_never_overwritten_while_browsing_the_vault(string existing) => Vault(async (host, store, _, video) =>
    {
        File.WriteAllText(Path.Combine(video, existing), "bản cũ");
        var engine = new FakeStudio { Folder = video };
        var studio = ((App)Application.Current!).Compose(new FakeChat(), new Storage(Path.Combine(host.Folder, "khác")), new FakeSystem(),
            new VaultBrowser(store), engine, new ProjectBook(host.LaunchFolder), new FakeLauncher()).Studio;
        await studio.LoadAsync();
        await Host.Until(() => studio.IsReady && studio.Voice is not null);
        studio.Script = "Xin chào";
        studio.ReadCommand.Execute(null);
        var arguments = Assert.Single(engine.Jobs).Arguments;
        Assert.Equal("Xin chào (2).mp3", Path.GetFileName(arguments[Array.IndexOf(arguments, "--out") + 1]));
        engine.End();
        await Host.Until(() => !studio.IsBusy);
    });

    [Fact]
    public Task Deleting_a_result_says_it_is_locked_and_keeps_the_file() => Vault(async (host, store, _, video) =>
    {
        string film = Path.Combine(video, "phim.mp4");
        File.WriteAllText(film, "fake");
        var model = ((App)Application.Current!).Compose(new FakeChat(), new Storage(Path.Combine(host.Folder, "khác")), new FakeSystem(),
            new VaultBrowser(store), new FakeStudio { Folder = video }, new ProjectBook(host.LaunchFolder), new FakeLauncher());

        await model.Studio.RemoveAsync(new StudioOutput(film, DateTime.Now));

        Assert.Equal("Chưa xóa được tệp từ ứng dụng. Tệp còn nguyên trong thư mục Video của Studio.", model.Toast);
        Assert.True(File.Exists(film));
    });

    [Fact]
    public Task A_made_file_is_saved_only_into_the_chosen_folder() => Vault(async (host, store, root, video) =>
    {
        var view = View(host, store);
        string made = Path.Combine(video, "Bản đọc số 1.mp3");
        File.WriteAllText(made, "âm thanh");
        var studio = host.Model.Studio;
        await Host.Until(() => studio.IsReady);
        studio.Script = "Xin chào";
        studio.ReadCommand.Execute(null);
        host.Studio.Say(System.Text.Json.JsonSerializer.Serialize(new { file = made }));
        host.Studio.End();
        await Host.Until(() => !studio.IsBusy && studio.HasResult);

        ClickNamed(host, "Lưu vào x-workspaces");
        Click(Picker(host), "Hủy");
        Assert.Empty(Saved(root));
        Assert.Null(studio.Failure);

        ClickNamed(host, "Lưu vào x-workspaces");
        Click(Picker(host), "Exports   ›");
        Click(Picker(host), "Lưu tại đây");
        string copy = Path.Combine(root, "Exports", "Bản đọc số 1.mp3");
        await Host.Until(() => host.Model.Toast == "Đã lưu vào x-workspaces › Exports.");
        Assert.Equal("âm thanh", File.ReadAllText(copy));
        Assert.True(File.Exists(made));

        // Trùng tên thì từ chối, bản đã lưu giữ nguyên.
        File.WriteAllText(made, "bản mới");
        var again = view.SaveAsync([made]);
        Click(Picker(host), "Exports   ›");
        Click(Picker(host), "Lưu tại đây");
        await again;
        Assert.Contains("Bản đọc số 1.mp3", studio.Failure, StringComparison.Ordinal);
        Assert.Equal("âm thanh", File.ReadAllText(copy));

        // Nguồn không còn thì không ghi gì thêm.
        var gone = view.SaveAsync([Path.Combine(video, "đã mất.mp3")]);
        Click(Picker(host), "Office   ›");
        Click(Picker(host), "Lưu tại đây");
        await gone;
        Assert.StartsWith("Chưa lưu được vào x-workspaces.", studio.Failure, StringComparison.Ordinal);
        Assert.Equal([Path.Combine("Exports", "Bản đọc số 1.mp3")], Saved(root));
    });

    [Fact]
    public Task A_lesson_is_saved_with_its_pictures_or_not_at_all() => Vault(async (host, store, root, video) =>
    {
        View(host, store);
        var studio = host.Model.Studio;
        await Host.Until(() => studio.IsReady && studio.Lesson is not null);
        studio.Section = StudioSection.Video;
        string folder = Directory.CreateDirectory(Path.Combine(video, "bai")).FullName;
        File.WriteAllText(Path.Combine(folder, "anh-1.png"), "một");
        File.WriteAllText(Path.Combine(folder, "anh-2.png"), "hai");
        File.WriteAllText(Path.Combine(folder, "nháp.png"), "không dùng");
        string lesson = Path.Combine(folder, "bai.json");
        File.WriteAllText(lesson, """
            {"title":"Bài","lang":"vi","size":[10,10],"scenes":[
              {"title":"a","tip":"","say":"a","image":"anh-1.png","after":"anh-2.png"},
              {"title":"b","tip":"","say":"b","image":"anh-1.png"}]}
            """);
        var mine = new Lesson(lesson, "Bài", "vi", "huong-dan");
        studio.Lessons.Add(mine);
        studio.Lesson = mine;
        Host.Settle();
        Assert.Equal(lesson, studio.Lesson?.Path);
        Assert.Equal(["anh-1.png", "anh-2.png", "bai.json"], studio.LessonFiles().Select(Path.GetFileName));

        ClickNamed(host, "Lưu bài vào x-workspaces");
        Click(Picker(host), "Hủy");
        Assert.Empty(Saved(root));

        File.WriteAllText(Path.Combine(root, "Exports", "bai.json"), "có sẵn");
        ClickNamed(host, "Lưu bài vào x-workspaces");
        Click(Picker(host), "Exports   ›");
        Click(Picker(host), "Lưu tại đây");
        await Host.Until(() => studio.Failure is not null);
        Assert.Equal("Đã có “bai.json” trong thư mục đó. Đổi tên tệp hoặc chọn thư mục khác.", studio.Failure);
        Assert.Equal([Path.Combine("Exports", "bai.json")], Saved(root));
        Assert.Equal("có sẵn", File.ReadAllText(Path.Combine(root, "Exports", "bai.json")));

        ClickNamed(host, "Lưu bài vào x-workspaces");
        Click(Picker(host), "Office   ›");
        Click(Picker(host), "Lưu tại đây");
        await Host.Until(() => host.Model.Toast == "Đã lưu vào x-workspaces › Office.");
        Assert.Equal([Path.Combine("Exports", "bai.json"), Path.Combine("Office", "anh-1.png"),
            Path.Combine("Office", "anh-2.png"), Path.Combine("Office", "bai.json")], Saved(root));

        // Tệp bài hỏng thì không mở hộp lưu.
        File.WriteAllText(lesson, "{");
        ClickNamed(host, "Lưu bài vào x-workspaces");
        Assert.Empty(host.Window.OwnedWindows.OfType<XDataWindow>());
        Assert.NotNull(studio.Failure);
    });

    // Mọi bài đều đặt tên ảnh từ anh-1, nên bài thứ hai luôn trùng tên ảnh với bài đầu.
    [Fact]
    public Task A_second_lesson_is_saved_beside_the_first_with_its_own_pictures() => Vault(async (host, store, root, video) =>
    {
        var view = View(host, store);
        string exports = Path.Combine(root, "Exports");
        async Task<string> Save(string name, string words)
        {
            string folder = Directory.CreateDirectory(Path.Combine(video, name)).FullName;
            File.WriteAllText(Path.Combine(folder, "anh-1.png"), words + " một");
            File.WriteAllText(Path.Combine(folder, "ANH-2.PNG"), words + " hai");
            string lesson = Path.Combine(folder, "bai.json");
            File.WriteAllText(lesson, """
                {"title":"Ống gió","lang":"vi","size":[10,10],"thêm":"giữ","scenes":[
                  {"title":"a","tip":"","say":"anh-1.png","image":"anh-1.png","after":"anh-2.png","click":[1,2]},
                  {"title":"b","tip":"","say":"b"},
                  {"title":"c","tip":"","say":"c","image":"anh-1.png"}]}
                """);
            var saving = view.SaveAsync([Path.Combine(folder, "anh-1.png"), Path.Combine(folder, "anh-2.png"), lesson], renameCompanions: false);
            Click(Picker(host), "Exports   ›");
            Picker(host).GetVisualDescendants().OfType<TextBox>().Single().Text = name;
            Click(Picker(host), "Lưu tại đây");
            await saving;
            Assert.Null(host.Model.Studio.Failure);
            return lesson;
        }

        string first = await Save("Bài đầu", "đầu");
        // Không phải đổi tên ảnh thì tệp bài được chép nguyên từng byte.
        Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(Path.Combine(exports, "Bài đầu.json")));
        await Save("Bài sau", "sau");
        await Save("Bài cuối", "cuối");

        foreach (var (name, words) in new[] { ("Bài đầu", "đầu"), ("Bài sau", "sau"), ("Bài cuối", "cuối") })
        {
            string path = Path.Combine(exports, name + ".json");
            var scenes = LessonFile.Load(path).Scenes;
            Assert.Equal(words + " một", File.ReadAllText(scenes[0].Image!));
            Assert.Equal(words + " hai", File.ReadAllText(scenes[0].After!));
            Assert.Null(scenes[1].Image);
            Assert.Equal(scenes[0].Image, scenes[2].Image);
            // Chỉ tên ảnh đổi, chữ trùng tên ảnh và trường lạ giữ nguyên.
            Assert.Equal("anh-1.png", scenes[0].Say);
            Assert.Equal("[1,2]", scenes[0].Source!["click"]!.ToJsonString());
            Assert.Equal("giữ", (string?)System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!["thêm"]);
        }
        Assert.Equal(9, Saved(root).Length);
    });
}
