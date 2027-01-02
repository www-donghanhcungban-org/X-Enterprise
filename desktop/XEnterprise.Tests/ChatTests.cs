using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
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

    // XD02: Trò chuyện không đính kèm tệp. Tệp dán hay thả vào ô soạn không được thành nội dung gửi cho model.
    [Theory]
    [InlineData("")]
    [InlineData("Nháp ")]
    public Task Composer_takes_no_outside_file_by_paste_or_drop(string draft) => Host.Run(async host =>
    {
        string path = Path.Combine(host.Folder, "ngoài kho.txt");
        File.WriteAllText(path, "bí mật ngoài kho");
        var file = await host.Window.StorageProvider.TryGetFileFromPathAsync(path);
        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateFile(file!));
        host.Composer.Text = draft;
        host.Composer.CaretIndex = draft.Length;
        host.Composer.Focus();

        await host.Window.Clipboard!.SetDataAsync(data);
        host.Press(Key.V, RawInputModifiers.Control);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Host.Settle();
        Assert.Equal(draft, host.Composer.Text ?? "");

        var at = host.Composer.TranslatePoint(new(host.Composer.Bounds.Width / 2, host.Composer.Bounds.Height / 2), host.Window)!.Value;
        foreach (var stage in new[] { RawDragEventType.DragEnter, RawDragEventType.DragOver, RawDragEventType.Drop })
            host.Window.DragDrop(at, stage, data, DragDropEffects.Copy | DragDropEffects.Move, RawInputModifiers.None);
        Host.Settle();
        Assert.Equal(draft, host.Composer.Text ?? "");
        Assert.DoesNotContain(host.Composer.GetSelfAndVisualAncestors().OfType<Control>(), DragDrop.GetAllowDrop);
        Assert.Empty(host.Model.Current.Messages);
        Assert.Empty(host.Chat.Requests);

        // Đường dán chữ vẫn chạy, nên kết quả trên không phải do phím Ctrl+V bị bỏ qua.
        await host.Window.Clipboard!.SetTextAsync("chữ");
        host.Press(Key.V, RawInputModifiers.Control);
        await Host.Until(() => host.Composer.Text == draft + "chữ");
    });

    [Fact]
    public Task Enter_sends_shift_enter_breaks_the_line() => Host.Run(async host =>
    {
        host.Type("mootj");
        host.Press(Key.Enter, RawInputModifiers.Shift);
        host.Type("hai");
        Assert.Equal(2, host.Composer.Text!.Split('\n').Length);
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        Assert.Equal("Một\nHai", host.Chat.Requests[0][^1].Content);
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
        Assert.Contains("Hỏi", host.Composer.Text, StringComparison.Ordinal);
        Assert.True(host.Model.IsOffline);
    });

    /// <summary>Cửa sổ hỏi lại mỗi ba giây, còn máy chủ được chờ tới tám giây.</summary>
    [Fact]
    public Task A_slow_model_list_is_not_dropped_by_the_next_check()
    {
        var first = new TaskCompletionSource();
        return Host.Run(async host =>
        {
            Assert.False(host.Model.IsOnline);
            var second = host.Chat.Gate = new();
            host.Model.CheckModels();
            host.Model.CheckModels();
            first.SetResult();
            await Host.Until(() => host.Model.IsOnline);
            // Trả lời xong thì lại hỏi được, và đổi địa chỉ thì không phải chờ câu trả lời của địa chỉ cũ.
            host.Model.CheckModels();
            host.Chat.Gate = null;
            host.Chat.Models.RemoveAt(1);
            host.Model.Options.Server = "http://127.0.0.1:4321";
            await Host.Until(() => host.Model.Models.Count == 1);
            second.SetResult();
            host.Chat.Models.RemoveAt(0);
            await Host.Until(() => { host.Model.CheckModels(); return host.Model.HasNoModel; });
        }, prepare: host => host.Chat.Gate = first);
    }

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
        Assert.Equal(["Một", "Đáp án.", "Hai"], host.Chat.Requests[1].Select(t => t.Content));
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
        Assert.Equal("Một", host.Composer.Text);
        Assert.True(host.Model.Current.IsEmpty);
    });

    // ---- Không mất chữ, không mất câu trả lời ----

    static Button Row(Host host, string title) => host.Window.GetVisualDescendants().OfType<Button>()
        .First(button => button.IsEffectivelyVisible && button.Classes.Contains("row") && button.DataContext is ChatViewModel chat && chat.Title == title);
    static void Undo(Host host) => host.Press(Key.Z, RawInputModifiers.Control);
    static string[] Saved(Host host) => [.. new Storage(host.Folder).LoadChats().Single().Messages.Select(m => m.Text)];

    [Fact]
    public Task A_draft_survives_a_look_at_another_chat() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "A");
        host.Press(Key.N, RawInputModifiers.Control);
        host.Type("nhaps daif");
        FrameTests.Click(host, Row(host, "Một"));
        Assert.Equal("Một", host.Model.Current.Title);
        Assert.True(string.IsNullOrEmpty(host.Composer.Text));
        // Ctrl+Z ở đây không được kéo chữ của hội thoại kia sang.
        Undo(host);
        Assert.True(string.IsNullOrEmpty(host.Composer.Text));
        host.Press(Key.N, RawInputModifiers.Control);
        Assert.Equal("Nháp dài", host.Composer.Text);
    });

    [Fact]
    public Task Undo_after_editing_brings_the_answer_back() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "A");
        await Ask(host, "hai", "B");
        host.Press(Key.Up);
        Assert.Equal(2, host.Model.Current.Messages.Count);
        // Con trỏ thật và con trỏ được vẽ phải cùng ở cuối câu.
        Assert.Equal("Hai".Length, host.Composer.CaretIndex);
        Assert.Equal("Hai".Length, host.Composer.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().Single().CaretIndex);
        Undo(host);
        Assert.Equal(["Một", "A", "Hai", "B"], host.Model.Current.Messages.Select(m => m.Answer));
        Assert.True(string.IsNullOrEmpty(host.Composer.Text));
        Assert.Equal(["Một", "A", "Hai", "B"], Saved(host));
        // Đã gõ thêm thì Ctrl+Z trả chữ trong ô trước, rồi mới tới câu trả lời.
        host.Press(Key.Up);
        host.Type(" x");
        Undo(host);
        Assert.Equal(2, host.Model.Current.Messages.Count);
        for (int i = 0; i < 3 && host.Model.Current.Messages.Count == 2; i++) Undo(host);
        Assert.Equal(4, host.Model.Current.Messages.Count);
    });

    [Fact]
    public Task The_pencil_gives_the_draft_back_and_never_overwrites_a_newer_question() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "A");
        host.Type("nhaps");
        FrameTests.Click(host, FrameTests.Named(host, "Sửa câu hỏi"));
        Assert.Equal("Một", host.Composer.Text);
        FrameTests.Click(host, FrameTests.Named(host, "Hoàn tác"));
        Assert.Equal("Nháp", host.Composer.Text);
        Assert.Equal(2, host.Model.Current.Messages.Count);

        FrameTests.Click(host, FrameTests.Named(host, "Sửa câu hỏi"));
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 2);
        host.Chat.Say("B");
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
        FrameTests.Click(host, FrameTests.Named(host, "Hoàn tác"));
        Assert.StartsWith("Hội thoại đã có câu hỏi mới", host.Model.Toast);
        Assert.Equal(["Một", "B"], host.Model.Current.Messages.Select(m => m.Answer));
    });

    [Theory]
    [InlineData("lỗi")]
    [InlineData("dừng")]
    [InlineData("chỉ nghĩ")]
    public Task A_failed_retry_keeps_the_old_answer(string how) => Host.Run(async host =>
    {
        await Ask(host, "mootj", "Câu cũ");
        host.Press(Key.R, RawInputModifiers.Control);
        await Host.Until(() => host.Chat.Requests.Count == 2);
        // Đóng ứng dụng lúc này cũng không mất.
        Assert.Equal(["Một", "Câu cũ"], Saved(host));
        if (how == "lỗi") host.Chat.Fail("Mất kết nối với LM Studio khi đang trả lời.");
        else if (how == "dừng") host.Press(Key.Escape);
        else { host.Chat.Think("nghĩ mãi"); host.Chat.End(); }
        await Host.Until(() => !host.Model.Current.IsBusy);
        Assert.Equal(["Một", "Câu cũ"], host.Model.Current.Messages.Select(m => m.Answer));
        Assert.Equal(["Một", "Câu cũ"], Saved(host));
        Assert.StartsWith("Vẫn giữ câu trả lời cũ. " + how switch { "lỗi" => "Mất kết nối", "dừng" => "Đã dừng", _ => "Model chỉ suy nghĩ" }, host.Model.Toast);
    });

    [Fact]
    public Task A_retry_with_words_replaces_the_old_answer() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "Câu cũ");
        host.Press(Key.R, RawInputModifiers.Control);
        await Host.Until(() => host.Chat.Requests.Count == 2);
        host.Chat.Say("Câu mới");
        await Host.Until(() => host.Model.Current.Messages[^1].HasText);
        host.Press(Key.Escape);
        await Host.Until(() => !host.Model.Current.IsBusy);
        Assert.Equal(["Một", "Câu mới"], Saved(host));
    });

    [Fact]
    public Task Closing_during_a_retry_saves_only_one_answer() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "Câu cũ");
        host.Press(Key.R, RawInputModifiers.Control);
        await Host.Until(() => host.Chat.Requests.Count == 2);
        host.Chat.Think("đang nghĩ");
        await Host.Until(() => host.Model.Current.Messages[^1].HasText);
        host.Model.Shutdown();
        Assert.Equal(["Một", "Câu cũ"], Saved(host));
    });

    [Fact]
    public Task A_chat_emptied_by_editing_can_be_deleted_and_restored() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "A");
        var chat = host.Model.Current;
        host.Press(Key.Up);
        // Hội thoại đang sửa dở không được dùng lại làm hội thoại mới.
        host.Press(Key.N, RawInputModifiers.Control);
        Assert.NotSame(chat, host.Model.Current);
        Assert.Equal("", host.Model.Current.Title);
        FrameTests.Click(host, Row(host, "Một"));
        host.Press(Key.A, RawInputModifiers.Control);
        host.Type("/xoa");
        host.Press(Key.Enter);
        Assert.Empty(host.Model.Sidebar);
        Assert.Empty(new Storage(host.Folder).LoadChats());
        Undo(host);
        Assert.Same(chat, host.Model.Current);
        Assert.Single(host.Model.Sidebar.OfType<ChatViewModel>());
        Assert.Equal(["Một", "A"], chat.Messages.Select(m => m.Answer));
        Assert.Equal(["Một", "A"], Saved(host));
    });

    [Fact]
    public Task Deleting_right_after_editing_can_be_undone_in_full() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "Câu trả lời dài");
        host.Press(Key.Up);
        FrameTests.Click(host, FrameTests.Named(host, "Xoá"));
        Assert.Empty(new Storage(host.Folder).LoadChats());
        FrameTests.Click(host, FrameTests.Named(host, "Hoàn tác"));
        Assert.Equal(["Một", "Câu trả lời dài"], host.Model.Current.Messages.Select(m => m.Answer));
        Assert.Equal(["Một", "Câu trả lời dài"], Saved(host));
        // Còn lượt khác thì trả hội thoại về như lúc xoá, rồi mời lấy lại nốt phần vừa gỡ.
        await Ask(host, "hai", "B");
        host.Press(Key.Up);
        FrameTests.Click(host, FrameTests.Named(host, "Xoá"));
        Undo(host);
        Assert.Equal(2, host.Model.Current.Messages.Count);
        FrameTests.Click(host, FrameTests.Named(host, "Hoàn tác"));
        Assert.Equal(["Một", "Câu trả lời dài", "Hai", "B"], Saved(host));
        Assert.False(host.Model.HasToast);
    });

    [Theory]
    [InlineData("lỗi")]
    [InlineData("dừng")]
    public Task A_retry_cut_short_offers_the_old_answer(string how) => Host.Run(async host =>
    {
        await Ask(host, "mootj", "Câu cũ");
        host.Press(Key.R, RawInputModifiers.Control);
        await Host.Until(() => host.Chat.Requests.Count == 2);
        host.Chat.Say("C");
        await Host.Until(() => host.Model.Current.Messages[^1].HasText);
        if (how == "lỗi") host.Chat.Fail("Mất kết nối với LM Studio khi đang trả lời.");
        else host.Press(Key.Escape);
        await Host.Until(() => !host.Model.Current.IsBusy);
        Assert.Equal(["Một", "C"], Saved(host));
        Undo(host);
        Assert.Equal(["Một", "Câu cũ"], host.Model.Current.Messages.Select(m => m.Answer));
        Assert.Equal(["Một", "Câu cũ"], Saved(host));
        Assert.False(host.Model.HasToast);
    });

    static async Task Retry(Host host, string answer, bool stop, string finish = "stop")
    {
        int before = host.Chat.Requests.Count;
        host.Press(Key.R, RawInputModifiers.Control);
        await Host.Until(() => host.Chat.Requests.Count == before + 1);
        host.Chat.Say(answer);
        if (answer.Length > 0) await Host.Until(() => host.Model.Current.Messages[^1].HasText);
        if (stop) host.Press(Key.Escape);
        else host.Chat.End(finish: finish);
        await Host.Until(() => !host.Model.Current.IsBusy);
    }

    [Fact]
    public Task The_last_full_answer_comes_back_after_many_cut_retries() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "Câu cũ");
        await Retry(host, "Dở một", stop: true);
        await Retry(host, "Dở hai", stop: false, finish: "length");
        await Retry(host, "Dở ba", stop: true);
        Assert.Equal(["Một", "Dở ba"], Saved(host));
        // Từng câu đã hiện đều trở lại, câu trọn vẹn ở cuối.
        foreach (string back in new[] { "Dở hai", "Dở một", "Câu cũ" })
        {
            Undo(host);
            Assert.Equal(["Một", back], host.Model.Current.Messages.Select(m => m.Answer));
            Assert.Equal(["Một", back], Saved(host));
        }
        Assert.False(host.Model.HasToast);
        // Lượt mới đã trọn vẹn thì nút của lần dở dang trước không được gỡ nó.
        await Retry(host, "Dở bốn", stop: true);
        await Retry(host, "Trọn vẹn", stop: false);
        Undo(host);
        Assert.StartsWith("Hội thoại đã có câu hỏi mới hoặc câu trả lời mới", host.Model.Toast);
        Assert.Equal(["Một", "Trọn vẹn"], Saved(host));
        // Từ đây câu trọn vẹn gần nhất là câu mới.
        await Retry(host, "Dở năm", stop: true);
        await Retry(host, "Dở sáu", stop: true);
        Undo(host);
        Undo(host);
        Assert.Equal(["Một", "Trọn vẹn"], Saved(host));
        Assert.False(host.Model.HasToast);
    });

    [Theory]
    [InlineData("stop")]
    [InlineData("length")]
    public Task A_retry_without_words_after_a_cut_one_keeps_the_full_answer(string finish) => Host.Run(async host =>
    {
        await Ask(host, "mootj", "Câu cũ");
        await Retry(host, "Câu mới rất dài", stop: finish == "stop", finish);
        await Retry(host, "", stop: true);
        // Đang chờ lần tạo lại kế thì tệp chỉ giữ một câu trả lời, là câu đang hiện trước đó.
        host.Press(Key.R, RawInputModifiers.Control);
        await Host.Until(() => host.Chat.Requests.Count == 4);
        Assert.Equal(["Một", "Câu mới rất dài"], Saved(host));
        host.Press(Key.Escape);
        await Host.Until(() => !host.Model.Current.IsBusy);
        Assert.Equal("Vẫn giữ câu đang hiện. Đã dừng. Bấm Hoàn tác để về câu trước nó.", host.Model.Toast);
        // Câu đang hiện ở nguyên chỗ, câu trọn vẹn trước nó còn lấy lại được.
        Assert.Equal(["Một", "Câu mới rất dài"], host.Model.Current.Messages.Select(m => m.Answer));
        Assert.Equal(["Một", "Câu mới rất dài"], Saved(host));
        Undo(host);
        Assert.Equal(["Một", "Câu cũ"], host.Model.Current.Messages.Select(m => m.Answer));
        Assert.Equal(["Một", "Câu cũ"], Saved(host));
    });

    [Fact]
    public Task Editing_changes_the_file_only_when_a_new_question_is_sent() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "A");
        await Ask(host, "hai", "B");
        host.Press(Key.Up);
        Assert.Equal(2, host.Model.Current.Messages.Count);
        Assert.Equal(["Một", "A", "Hai", "B"], Saved(host));
        FrameTests.Click(host, FrameTests.Named(host, "Đổi tên"));
        host.Type("teen");
        host.Press(Key.Enter);
        Assert.Equal(["Một", "A", "Hai", "B"], Saved(host));
        // Gỡ thêm một lượt nữa vẫn giữ đúng thứ tự.
        host.Press(Key.A, RawInputModifiers.Control);
        host.Press(Key.Back);
        host.Press(Key.Up);
        Assert.True(host.Model.Current.IsEmpty);
        host.Model.Shutdown();
        Assert.Equal(["Một", "A", "Hai", "B"], Saved(host));
        host.Press(Key.A, RawInputModifiers.Control);
        host.Press(Key.Back);
        await Ask(host, "ba", "C");
        Assert.Equal(["Ba", "C"], Saved(host));
    });

    [Fact]
    public Task Closing_during_a_retry_keeps_the_turn_taken_out_for_editing() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "A");
        await Ask(host, "hai", "B");
        host.Press(Key.Up);
        host.Press(Key.R, RawInputModifiers.Control);
        await Host.Until(() => host.Chat.Requests.Count == 3);
        Assert.Equal(["Một", "A", "Hai", "B"], Saved(host));
        host.Chat.Say("Dở");
        await Host.Until(() => host.Model.Current.Messages[^1].HasText);
        host.Model.Shutdown();
        Assert.Equal(["Một", "A", "Hai", "B"], Saved(host));
    });

    [Fact]
    public Task Closing_during_a_retry_with_words_keeps_the_full_answer() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "Câu trọn vẹn");
        host.Press(Key.R, RawInputModifiers.Control);
        await Host.Until(() => host.Chat.Requests.Count == 2);
        host.Chat.Say("mẩu");
        await Host.Until(() => host.Model.Current.Messages[^1].HasText);
        host.Model.Shutdown();
        Assert.Equal(["Một", "Câu trọn vẹn"], Saved(host));
    });

    [Fact]
    public Task Renaming_a_chat_emptied_by_editing_keeps_its_messages_on_disk() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "Câu trả lời dài");
        host.Press(Key.Up);
        Assert.Equal(["Một", "Câu trả lời dài"], Saved(host));
        FrameTests.Click(host, FrameTests.Named(host, "Đổi tên"));
        host.Type("teen");
        host.Press(Key.Enter);
        Assert.Equal("tên", new Storage(host.Folder).LoadChats().Single().Title);
        Assert.Equal(["Một", "Câu trả lời dài"], Saved(host));
    });

    [Fact]
    public Task Undo_of_a_delete_restores_the_file_even_in_private_mode() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "A");
        host.Press(Key.OemComma, RawInputModifiers.Control);
        FrameTests.Click(host, host.Window.GetVisualDescendants().OfType<ToggleSwitch>()
            .Single(toggle => Avalonia.Automation.AutomationProperties.GetName(toggle) == "Lưu hội thoại trên máy này"));
        host.Press(Key.Escape);
        Assert.False(host.Model.Options.SaveHistory);
        await Ask(host, "hai", "B");
        FrameTests.Click(host, FrameTests.Named(host, "Xoá"));
        Assert.Empty(new Storage(host.Folder).LoadChats());
        Undo(host);
        Assert.Equal(["Một", "A", "Hai", "B"], host.Model.Current.Messages.Select(m => m.Answer));
        // Đúng bản đã lưu trước đó. Lượt hỏi sau khi tắt lưu không được ghi ra.
        Assert.Equal(["Một", "A"], Saved(host));
        // Hội thoại chưa từng lưu thì hoàn tác cũng không ghi.
        host.Press(Key.N, RawInputModifiers.Control);
        await Ask(host, "ba", "C");
        FrameTests.Click(host, FrameTests.Named(host, "Xoá"));
        Undo(host);
        Assert.Equal(["Ba", "C"], host.Model.Current.Messages.Select(m => m.Answer));
        Assert.Equal(["Một", "A"], Saved(host));
    });

    [Fact]
    public Task Undo_during_an_answer_waits_and_keeps_its_button() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "A");
        await Ask(host, "hai", "B");
        host.Press(Key.Up);
        host.Press(Key.R, RawInputModifiers.Control);
        await Host.Until(() => host.Chat.Requests.Count == 3);
        Undo(host);
        Assert.StartsWith("Đợi trả lời xong", host.Model.Toast);
        Assert.Equal("Hoàn tác", host.Model.ToastAction);
        Assert.Equal(2, host.Model.Current.Messages.Count);
        host.Press(Key.Escape);
        await Host.Until(() => !host.Model.Current.IsBusy);
        Assert.StartsWith("Vẫn giữ câu trả lời cũ. Đã dừng", host.Model.Toast);
        Undo(host);
        Assert.Equal(["Một", "A", "Hai", "B"], host.Model.Current.Messages.Select(m => m.Answer));
        Assert.Equal(["Một", "A", "Hai", "B"], Saved(host));
    });

    [Theory]
    [InlineData("")]
    [InlineData("C")]
    public Task Deleting_during_a_retry_keeps_the_undo_button(string arrived) => Host.Run(async host =>
    {
        await Ask(host, "mootj", "Câu cũ");
        host.Press(Key.R, RawInputModifiers.Control);
        await Host.Until(() => host.Chat.Requests.Count == 2);
        host.Chat.Say(arrived);
        if (arrived.Length > 0) await Host.Until(() => host.Model.Current.Messages[^1].HasText);
        var chat = host.Model.Current;
        FrameTests.Click(host, FrameTests.Named(host, "Xoá"));
        await Host.Until(() => !chat.IsBusy);
        Assert.StartsWith("Đã xoá", host.Model.Toast);
        Assert.Empty(new Storage(host.Folder).LoadChats());
        Undo(host);
        if (arrived.Length > 0) Undo(host);
        Assert.Equal(["Một", "Câu cũ"], chat.Messages.Select(m => m.Answer));
        Assert.Equal(["Một", "Câu cũ"], Saved(host));
    });

    [Fact]
    public Task Undo_after_the_pencil_keeps_words_typed_since() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "A");
        FrameTests.Click(host, FrameTests.Named(host, "Sửa câu hỏi"));
        host.Type(" them");
        FrameTests.Click(host, FrameTests.Named(host, "Hoàn tác"));
        Assert.Equal("Một them", host.Composer.Text);
        Assert.Equal(["Một", "A"], host.Model.Current.Messages.Select(m => m.Answer));
    });

    [Fact]
    public Task Renaming_during_an_answer_never_stops_it() => Host.Run(async host =>
    {
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        void Rename(string text)
        {
            FrameTests.Click(host, FrameTests.Named(host, "Đổi tên"));
            var box = (TextBox)host.Window.FocusManager!.GetFocusedElement()!;
            Assert.Equal("Tên hội thoại", Avalonia.Automation.AutomationProperties.GetName(box));
            host.Type(text);
        }
        string Title() => host.Model.Sidebar.OfType<ChatViewModel>().Single().Title;
        Rename("bor");
        host.Press(Key.Escape);
        Assert.Equal("Một", Title());
        Assert.False(host.Model.IsRenaming);
        Assert.True(host.Composer.IsFocused);
        Assert.True(host.Model.Current.IsBusy);
        Rename("phims enter");
        host.Press(Key.Enter);
        Assert.Equal("phím enter", Title());
        Assert.True(host.Composer.IsFocused);
        Rename("rowif oo");
        FrameTests.Click(host, host.Composer);
        Assert.Equal("rời ô", Title());
        Assert.False(host.Model.IsRenaming);
        Assert.Equal("rời ô", new Storage(host.Folder).LoadChats().Single().Title);
        Assert.True(host.Model.Current.IsBusy);
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
    });

    [Fact]
    public Task A_starter_wraps_what_is_already_there() => Host.Run(host =>
    {
        host.Composer.Text = "Biên bản họp";
        FrameTests.Click(host, FrameTests.Named(host, "Tóm tắt văn bản"));
        Assert.EndsWith("ngoại lệ:\n\nBiên bản họp", host.Composer.Text);
        // Bấm nhầm thẻ thì đổi mẫu, không lồng vào nhau.
        FrameTests.Click(host, FrameTests.Named(host, "Giải thích đoạn mã"));
        Assert.Equal("Giải thích đoạn mã sau làm gì và chỉ ra lỗi nếu có:\n\n```\nBiên bản họp\n```", host.Composer.Text);
        host.Composer.Text = "";
        FrameTests.Click(host, FrameTests.Named(host, "Giải thích đoạn mã"));
        host.Type("1");
        Assert.EndsWith("```\n1\n```", host.Composer.Text);
        host.Composer.Text = "";
        FrameTests.Click(host, FrameTests.Named(host, "Đối chiếu số liệu"));
        host.Type("1");
        Assert.EndsWith("Bảng 1:\n1\n\nBảng 2:\n", host.Composer.Text);
    });

    // ---- Trạng thái model ----

    static string[] Texts(Host host) => [.. host.Window.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible && text.Text is not null).Select(text => text.Text!)];

    [Fact]
    public Task A_wrong_token_is_not_explained_as_a_stopped_server() => Host.Run(async host =>
    {
        const string reason = "LM Studio đang yêu cầu mã truy cập. Đặt biến môi trường LM_API_TOKEN rồi mở lại ứng dụng.";
        host.Chat.Problem = reason;
        host.Chat.Unreachable = false;
        await host.Model.RefreshModelsAsync();
        host.Type("hoir");
        host.Press(Key.Enter);
        Assert.Empty(host.Chat.Requests);
        Assert.Equal(reason, host.Window.GetVisualDescendants().OfType<TextBlock>().First(text => text.IsEffectivelyVisible && text.Classes.Contains("heading")).Text);
        Assert.DoesNotContain(Texts(host), text => text.StartsWith("1.  Mở LM Studio", StringComparison.Ordinal));
        // Lý do chưa gửi được phải thấy ngay cạnh nút Gửi, kể cả khi trang hẹp.
        var hint = host.Find<TextBlock>("SendProblem");
        Assert.True(hint.IsEffectivelyVisible && hint.Bounds.Width > 0 && hint.Opacity > 0);
        Assert.Equal("LM Studio chưa sẵn sàng", hint.Text);
        Assert.Contains("Chưa nối LM Studio", Texts(host));
        host.Chat.Problem = "Chưa kết nối được LM Studio.";
        host.Chat.Unreachable = true;
        await host.Model.RefreshModelsAsync();
        Host.Settle();
        Assert.Contains("Bật LM Studio để bắt đầu", Texts(host));
        Assert.Contains(Texts(host), text => text.StartsWith("1.  Mở LM Studio", StringComparison.Ordinal));
        Assert.Equal("LM Studio chưa chạy", hint.Text);
    }, width: 560, height: 700);

    [Fact]
    public Task Running_out_of_models_is_told_inside_a_chat() => Host.Run(async host =>
    {
        await Ask(host, "mootj", "A");
        host.Chat.Models.Clear();
        await host.Model.RefreshModelsAsync();
        Host.Settle();
        Assert.Contains("LM Studio đang chạy nhưng chưa có model. Tải một model trong LM Studio.", Texts(host));
        Assert.True(FrameTests.Named(host, "Thử lại").IsEffectivelyVisible);
    });

    [Fact]
    public Task Loading_a_big_model_is_told_once() => Host.Run(async host =>
    {
        const string loading = "Đang nạp Gemma 4 26B A4B, có thể mất vài phút.";
        host.Model.PickModel(host.Model.Models[1]);
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        Assert.Contains(loading, Texts(host));
        host.Chat.Models[1] = host.Chat.Models[1] with { Loaded = true };
        host.Chat.Say("A");
        host.Chat.End();
        await Host.Until(() => host.Model.Model is { Loaded: true, Name: "Gemma 4 26B A4B" });
        host.Type("hai");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 2);
        Assert.Contains("Đang chờ model…", Texts(host));
        Assert.DoesNotContain(loading, Texts(host));
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
    });

    [Fact]
    public void An_unknown_load_state_is_not_guessed() =>
        Assert.Null(LmStudioClient.ParseOpenAi("""{"data":[{"id":"qwen"}]}""")!.Single().Loaded);

    [Fact]
    public Task Coming_back_or_opening_the_list_asks_for_models_again() => Host.Run(host =>
    {
        Assert.Equal(2, host.Model.Models.Count);
        host.Chat.Models.Add(new("moi", "Model mới", "", false));
        host.Press(Key.M, RawInputModifiers.Control);
        Assert.Equal(3, host.Model.Models.Count);
        var list = host.Find<ItemsControl>("ModelList");
        Button Current() => list.GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("current"));
        Assert.True(Current().IsFocused);
        // Danh sách đổi trong lúc đang mở: vẫn đánh dấu đúng, tiêu điểm không rơi mất.
        host.Chat.Models[0] = host.Chat.Models[0] with { Detail = "khác" };
        _ = host.Model.RefreshModelsAsync();
        Host.Settle();
        Assert.Equal("qwen-a", ((ModelInfo)Current().DataContext!).Id);
        Assert.True(Current().IsFocused);
        host.Model.IsModelMenuOpen = false;

        host.Chat.Models.RemoveAt(2);
        var other = new Window();
        other.Show();
        other.Activate();
        Host.Settle();
        host.Window.Activate();
        Host.Settle();
        Assert.Equal(2, host.Model.Models.Count);
        other.Close();
    });

    static Button ModelRow(Host host, string id) => host.Find<ItemsControl>("ModelList").GetVisualDescendants().OfType<Button>()
        .Single(button => ((ModelInfo)button.DataContext!).Id == id);

    [Fact]
    public async Task Two_builds_with_the_same_name_are_never_swapped()
    {
        string folder = Directory.CreateTempSubdirectory("xe-test-").FullName;
        void Twins(Host host)
        {
            host.Chat.Models.Clear();
            host.Chat.Models.Add(new("qwen@q4", "Qwen3.5 9B", "Q4_K_M", false));
            host.Chat.Models.Add(new("qwen@q8", "Qwen3.5 9B", "Q8_0", false));
        }
        try
        {
            await Host.Run(async host =>
            {
                host.Press(Key.M, RawInputModifiers.Control);
                ModelRow(host, "qwen@q8").Focus();
                host.Press(Key.Enter);
                await Ask(host, "mootj", "A");
                await Ask(host, "hai", "B");
                Assert.Equal(["qwen@q8", "qwen@q8"], host.Chat.RequestedModels);
                // LM Studio tắt rồi bật lại cũng không đổi lựa chọn. Mã của model đổi khi được nạp.
                host.Chat.Problem = "Chưa kết nối được LM Studio.";
                await host.Model.RefreshModelsAsync();
                host.Chat.Problem = null;
                host.Chat.Models[1] = host.Chat.Models[1] with { Id = "qwen@q8:2", Loaded = true };
                await host.Model.RefreshModelsAsync();
                Assert.Equal("qwen@q8:2", host.Model.Model!.Id);
            }, folder: folder, prepare: Twins);
            await Host.Run(host => Assert.Equal("qwen@q8", host.Model.Model!.Id), folder: folder, prepare: Twins);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Two_models_alike_in_every_word_are_told_apart_by_id()
    {
        string folder = Directory.CreateTempSubdirectory("xe-test-").FullName;
        void Twins(Host host)
        {
            host.Chat.Models.Clear();
            host.Chat.Models.Add(new("lmstudio-community/qwen3.5-9b", "Qwen3.5 9B", "9B · Q4_K_M · 5,6 GB", false));
            host.Chat.Models.Add(new("unsloth/qwen3.5-9b", "Qwen3.5 9B", "9B · Q4_K_M · 5,6 GB", false));
        }
        const string chosen = "unsloth/qwen3.5-9b";
        try
        {
            await Host.Run(async host =>
            {
                host.Press(Key.M, RawInputModifiers.Control);
                host.Press(Key.Tab);
                // Danh sách làm mới lúc đang mở thì tiêu điểm vẫn ở dòng đó.
                host.Chat.Models[1] = host.Chat.Models[1] with { Loaded = true };
                await host.Model.RefreshModelsAsync();
                Host.Settle();
                Assert.True(ModelRow(host, chosen).IsFocused);
                host.Press(Key.Enter);
                await Ask(host, "mootj", "A");
                await host.Model.RefreshModelsAsync();
                await Ask(host, "hai", "B");
                host.Chat.Problem = "Chưa kết nối được LM Studio.";
                await host.Model.RefreshModelsAsync();
                host.Chat.Problem = null;
                await host.Model.RefreshModelsAsync();
                await Ask(host, "ba", "C");
                Assert.Equal([chosen, chosen, chosen], host.Chat.RequestedModels);
            }, folder: folder, prepare: Twins);
            await Host.Run(host => Assert.Equal(chosen, host.Model.Model!.Id), folder: folder, prepare: Twins);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public Task A_refreshed_model_list_keeps_the_row_being_chosen() => Host.Run(async host =>
    {
        host.Press(Key.M, RawInputModifiers.Control);
        host.Press(Key.Tab);
        Assert.True(ModelRow(host, "gemma-b").IsFocused);
        host.Chat.Models[1] = host.Chat.Models[1] with { Loaded = true };
        await host.Model.RefreshModelsAsync();
        Host.Settle();
        Assert.True(ModelRow(host, "gemma-b").IsFocused);
        host.Press(Key.Enter);
        Assert.Equal("gemma-b", host.Model.Model!.Id);
        // Lần mở sau lại bắt đầu ở dòng đang dùng.
        host.Model.PickModel(host.Model.Models[0]);
        host.Press(Key.M, RawInputModifiers.Control);
        Assert.True(ModelRow(host, "qwen-a").IsFocused);
    });

    [Fact]
    public Task The_send_button_never_sends_a_command() => Host.Run(async host =>
    {
        var slash = FrameTests.Named(host, "Xem lệnh");
        Assert.True(slash.IsEffectivelyEnabled);
        host.Type("/xoa");
        FrameTests.Click(host, FrameTests.Named(host, "Gửi"));
        Assert.Empty(host.Chat.Requests);
        Assert.Equal("/xoa", host.Composer.Text);
        Assert.True(slash.IsEffectivelyEnabled);
        host.Press(Key.Escape);
        host.Type("/home/a");
        Assert.False(slash.IsEffectivelyEnabled);
        FrameTests.Click(host, FrameTests.Named(host, "Gửi"));
        await Host.Until(() => host.Chat.Requests.Count == 1);
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
    });

    [Fact]
    public Task A_new_chat_uncovers_the_composer_when_narrow() => Host.Run(host =>
    {
        host.Press(Key.B, RawInputModifiers.Control);
        Assert.True(host.Model.IsNarrowPaneOpen);
        FrameTests.Click(host, FrameTests.Named(host, "Hội thoại mới"));
        Assert.False(host.Model.IsSidebarOpen);
        Assert.True(host.Composer.IsFocused);
    }, width: 600);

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
                Assert.Equal("Một", chat.Title);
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
