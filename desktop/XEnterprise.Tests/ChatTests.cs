using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using MarkView.Avalonia;
using XEnterprise.Controls;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Tests;

[Collection("ui")]
public class ChatTests
{
    static async Task Ask(Host host, string text, string answer)
    {
        int before = host.Chat.Requests.Count;
        host.Type(text);
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == before + 1);
        host.Chat.Say(answer);
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
    }

    [Fact]
    public Task Enter_sends_shift_enter_breaks_the_line() => Host.Run(async host =>
    {
        host.Type("mootj");
        host.Press(Key.Enter, RawInputModifiers.Shift);
        host.Type("hai");
        Assert.Equal(2, host.Composer.Text!.Split('\n').Length);
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        Assert.StartsWith("một", host.Chat.Requests[0][^1].Content, StringComparison.Ordinal);
        Assert.Equal("qwen-a", host.Chat.RequestedModels[0]);
        Assert.True(string.IsNullOrEmpty(host.Composer.Text));
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
    });

    [Fact]
    public Task Empty_or_offline_never_sends() => Host.Run(async host =>
    {
        host.Press(Key.Enter);
        host.Type("   ");
        host.Press(Key.Enter);
        host.Chat.Problem = "Chưa kết nối được LM Studio.";
        await host.Model.RefreshModelsAsync();
        host.Type("hoir");
        host.Press(Key.Enter);
        Assert.Empty(host.Chat.Requests);
        Assert.Contains("hỏi", host.Composer.Text, StringComparison.Ordinal);
        Assert.True(host.Model.IsOffline);
    });

    [Fact]
    public Task Reasoning_is_folded_and_not_sent_back() => Host.Run(async host =>
    {
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        host.Chat.Think("nháp trong đầu");
        host.Chat.Say("Đáp án.");
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
        Assert.Equal("Đáp án.", host.Model.Current.Messages[^1].Answer);
        await Ask(host, "hai", "Tiếp.");
        Assert.Equal(["một", "Đáp án.", "hai"], host.Chat.Requests[1].Select(t => t.Content));
    });

    [Fact]
    public Task Escape_stops_and_keeps_what_arrived() => Host.Run(async host =>
    {
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        host.Chat.Say("Phần đầu");
        await Host.Until(() => host.Model.Current.Messages[^1].HasText);
        host.Press(Key.Escape);
        await Host.Until(() => !host.Model.Current.IsBusy);
        var answer = host.Model.Current.Messages[^1];
        Assert.Equal("Phần đầu", answer.Answer);
        Assert.Equal("Đã dừng.", answer.Notice);
    });

    [Fact]
    public Task Failure_is_explained_and_can_be_retried() => Host.Run(async host =>
    {
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        host.Chat.Fail("Mất kết nối với LM Studio khi đang trả lời.");
        await Host.Until(() => !host.Model.Current.IsBusy);
        Assert.True(host.Model.Current.Messages[^1].HasNotice);
        host.Press(Key.R, RawInputModifiers.Control);
        await Host.Until(() => host.Chat.Requests.Count == 2);
        host.Chat.Say("Được rồi.");
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
        Assert.Equal(2, host.Model.Current.Messages.Count);
        Assert.Single(host.Chat.Requests[1]);
    });

    [Fact]
    public Task Up_arrow_edits_the_last_question() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "A");
        host.Press(Key.Up);
        Assert.Equal("một", host.Composer.Text);
        Assert.True(host.Model.Current.IsEmpty);
    });

    [Fact]
    public Task Switching_chats_keeps_the_answer_running() => Host.Run(async host =>
    {
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        var first = host.Model.Current;
        host.Press(Key.N, RawInputModifiers.Control);
        Assert.NotSame(first, host.Model.Current);
        host.Chat.Say("Xong ở nền");
        host.Chat.End();
        await Host.Until(() => !first.IsBusy);
        host.Model.Open(first);
        await Host.Until(() => host.Window.GetVisualDescendants().OfType<MarkdownViewer>()
            .Any(v => v.Markdown == "Xong ở nền"));
    });

    [Fact]
    public Task Deleting_while_answering_stays_deleted_until_undo() => Host.Run(async host =>
    {
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        var chat = host.Model.Current;
        host.Model.Delete(chat);
        await Host.Until(() => !chat.IsBusy);
        Assert.Empty(host.Model.Sidebar);
        Assert.Empty(new Storage(host.Folder).LoadChats());
        host.Model.RunToast();
        Assert.Single(new Storage(host.Folder).LoadChats());
        Assert.Equal(chat.Id, host.Model.Current.Id);
    });

    [Fact]
    public Task Slash_menu_runs_the_picked_command_by_keyboard() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "A");
        host.Type("/");
        Assert.True(host.Model.IsSlashOpen);
        host.Press(Key.Up);
        Assert.Equal(host.Model.Slash.Count - 1, host.Model.SlashIndex);
        host.Press(Key.Escape);
        Assert.False(host.Model.IsSlashOpen);
        host.Type("/moi");
        host.Press(Key.Enter);
        Assert.True(host.Model.Current.IsEmpty);
        Assert.Single(host.Chat.Requests);
        // Đường dẫn hay phân số không phải lệnh.
        host.Type("/home/a");
        Assert.False(host.Model.IsSlashOpen);
    });

    [Theory]
    [InlineData("/moi")] [InlineData("/model")] [InlineData("/taolai")] [InlineData("/sua")] [InlineData("/saochep")]
    [InlineData("/xoa")] [InlineData("/gotv")] [InlineData("/caidat")] [InlineData("/phimtat")]
    public Task Every_command_can_be_typed_with_telex_on(string name) => Host.Run(host =>
    {
        host.Type(name);
        Assert.Equal(name, host.Model.Slash[0].Name);
    });

    [Fact]
    public Task Search_ignores_marks_and_reads_answers() => Host.Run(async host =>
    {
        await Ask(host, "baor oon", "Dày 25 mm, loại cao su lưu hoá.");
        foreach (string wanted in new[] { "bao on", "LƯU HOÁ", "cao su" })
        {
            host.Model.Search = wanted;
            Assert.Single(host.Model.Sidebar.OfType<ChatViewModel>());
        }
        host.Model.Search = "quạt";
        Assert.True(host.Model.NothingFound);
    });

    [Fact]
    public async Task History_survives_restart_and_a_broken_file()
    {
        string folder = Directory.CreateTempSubdirectory("xe-test-").FullName;
        try
        {
            await Host.Run(host => Ask(host, "mootj", "**Đáp**"), folder: folder);
            await File.WriteAllTextAsync(Path.Combine(folder, "chats", "hong.json"), "{ dở dang",
                TestContext.Current.CancellationToken);
            await Host.Run(host =>
            {
                var chat = Assert.Single(host.Model.Sidebar.OfType<ChatViewModel>());
                Assert.Equal("một", chat.Title);
                Assert.Equal("**Đáp**", chat.Messages[1].Answer);
            }, folder: folder);
            Assert.True(File.Exists(Path.Combine(folder, "chats", "hong.json")));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public Task Private_mode_writes_no_conversation() => Host.Run(async host =>
    {
        host.Model.Options.SaveHistory = false;
        await Ask(host, "mootj", "A");
        Assert.Empty(new Storage(host.Folder).LoadChats());
    });

    [Fact]
    public Task Closing_mid_answer_saves_the_partial_text() => Host.Run(async host =>
    {
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        host.Chat.Say("Dở");
        await Host.Until(() => host.Model.Current.Messages[^1].HasText);
        host.Model.Shutdown();
        var saved = Assert.Single(new Storage(host.Folder).LoadChats());
        Assert.Equal("Dở", saved.Messages[^1].Text);
    });

    [Fact]
    public Task Long_answers_are_followed_until_the_reader_scrolls_up() => Host.Run(async host =>
    {
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        var thread = host.Find<ScrollViewer>("Thread");
        double Left() => thread.Extent.Height - thread.Viewport.Height - thread.Offset.Y;
        host.Chat.Say(string.Concat(Enumerable.Range(0, 60).Select(i => $"Dòng {i}\n\n")));
        await Host.Until(() => thread.Extent.Height > thread.Viewport.Height * 2 && Left() < 2);
        thread.Offset = default;
        Host.Settle();
        host.Chat.Say(string.Concat(Enumerable.Range(60, 30).Select(i => $"Dòng {i}\n\n")));
        double before = thread.Extent.Height;
        await Host.Until(() => thread.Extent.Height > before);
        Assert.Equal(0, thread.Offset.Y);
        Assert.True(host.Find<Button>("ToEnd").IsVisible);
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
    });

    [Theory]
    [InlineData("https://evil.example/p.png?q=bi-mat", MarkdownUrlKind.Image, false)]
    [InlineData("file:///C:/Windows/win.ini", MarkdownUrlKind.Image, false)]
    [InlineData("file:///C:/Windows/system32/calc.exe", MarkdownUrlKind.Link, false)]
    [InlineData("javascript:alert(1)", MarkdownUrlKind.Link, false)]
    [InlineData(@"\\may-khac\chia-se", MarkdownUrlKind.Link, false)]
    [InlineData("https://learn.microsoft.com/", MarkdownUrlKind.Link, true)]
    [InlineData("mailto:a@b.vn", MarkdownUrlKind.Link, true)]
    public void Model_output_cannot_fetch_images_or_open_programs(string url, MarkdownUrlKind kind, bool kept) =>
        Assert.Equal(kept ? url : null, AnswerView.Filter(url, kind));
}
