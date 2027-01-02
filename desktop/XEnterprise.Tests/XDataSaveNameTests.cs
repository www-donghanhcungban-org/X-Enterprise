using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

// Đặt tên tệp trong hộp "Lưu vào x-workspaces".
[Collection("ui")]
public sealed class XDataSaveNameTests
{
    static async Task Vault(Func<Host, StudioView, string, string, Task> test)
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory("xe-save-name-").FullName;
        string video = Directory.CreateDirectory(Path.Combine(temp, "Video")).FullName;
        var store = new XDataRoot(Path.Combine(temp, "profile"));
        string root = store.Create(Path.Combine(temp, "x-workspaces")).Path;
        try
        {
            await Host.Run(async host =>
            {
                var view = host.Window.GetVisualDescendants().OfType<StudioView>().Single();
                view.Vault = store;
                await test(host, view, Path.Combine(root, "Exports"), video);
            }, prepare: host => host.Studio.Folder = video, page: AppPage.Studio);
        }
        finally { Directory.Delete(temp, true); }
    }

    static void Click(Window window, string text)
    {
        Host.Listed(window);
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == text)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Host.Settle();
        Host.Listed(window);
    }

    static async Task Save(Host host, Task saving, string typed)
    {
        var picker = host.Window.OwnedWindows.OfType<XDataWindow>().Single();
        Click(picker, "Exports   ›");
        picker.GetVisualDescendants().OfType<TextBox>().Single().Text = typed;
        Click(picker, "Lưu tại đây");
        await saving;
    }

    static string[] Names(string folder) => [.. Directory.EnumerateFiles(folder).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData("Bản chốt", "Bản chốt")]
    [InlineData("  Bản chốt.MP4  ", "Bản chốt")]
    public Task A_new_name_carries_to_the_files_beside_the_video(string typed, string stem) => Vault(async (host, view, exports, video) =>
    {
        foreach (string name in new[] { "phim.mp4", "phim.mp4.json", "phim.srt", "phim.jpg" }) File.WriteAllText(Path.Combine(video, name), name);

        await Save(host, view.SaveOutputAsync(Path.Combine(video, "phim.mp4")), typed);

        string main = typed.EndsWith(".MP4  ", StringComparison.Ordinal) ? stem + ".MP4" : stem + ".mp4";
        Assert.Equal(new[] { main, main + ".json", stem + ".srt", stem + ".jpg" }.Order(StringComparer.Ordinal), Names(exports));
        Assert.Equal("phim.mp4", File.ReadAllText(Path.Combine(exports, main)));
    });

    [Fact]
    public Task Renaming_a_lesson_keeps_the_picture_names_it_points_to() => Vault(async (host, view, exports, video) =>
    {
        string picture = Path.Combine(video, "bai.png");
        string lesson = Path.Combine(video, "bai.json");
        File.WriteAllText(picture, "ảnh");
        File.WriteAllText(lesson, "{}");

        await Save(host, view.SaveAsync([picture, lesson], renameCompanions: false), "Bài mới");

        Assert.Equal(["Bài mới.json", "bai.png"], Names(exports));
    });

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"..\ngoài")]
    [InlineData("a:b")]
    [InlineData("CON")]
    public Task A_name_Windows_refuses_keeps_the_box_open_and_writes_nothing(string typed) => Vault(async (host, view, exports, video) =>
    {
        string made = Path.Combine(video, "bản.mp3");
        File.WriteAllText(made, "âm thanh");
        var saving = view.SaveAsync([made]);
        var picker = host.Window.OwnedWindows.OfType<XDataWindow>().Single();
        Click(picker, "Exports   ›");
        picker.GetVisualDescendants().OfType<TextBox>().Single().Text = typed;
        Click(picker, "Lưu tại đây");

        Assert.True(picker.IsVisible);
        Assert.False(saving.IsCompleted);
        Assert.Contains(picker.GetVisualDescendants().OfType<TextBlock>(), block => block.Text?.StartsWith("Tên tệp không dùng được.", StringComparison.Ordinal) == true);
        Assert.Empty(Names(exports));
        Click(picker, "Hủy");
        await saving;
    });
}
