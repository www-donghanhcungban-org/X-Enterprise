using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using XEnterprise.Launch;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

/// <summary>Phần khung chung của bốn trang: thông báo, Esc, Ctrl+Z, ô tìm, Cài đặt và Phím tắt.</summary>
[Collection("ui")]
public class FrameTests
{
    internal static void Click(Host host, Control control)
    {
        Host.Settle();
        var point = control.TranslatePoint(new(control.Bounds.Width / 2, control.Bounds.Height / 2), host.Window)!.Value;
        host.Window.MouseDown(point, MouseButton.Left);
        host.Window.MouseUp(point, MouseButton.Left);
        Host.Settle();
    }

    internal static Button Named(Host host, string name) => host.Window.GetVisualDescendants().OfType<Button>()
        .First(button => button.IsEffectivelyVisible && (AutomationProperties.GetName(button) ?? button.Content as string) == name);

    static double Top(Host host, Control control) => control.TranslatePoint(default, host.Window)!.Value.Y;
    static IInputElement? Focused(Host host) => host.Window.FocusManager?.GetFocusedElement();
    static void SeedProjects(Host host)
    {
        Directory.CreateDirectory(host.LaunchFolder);
        File.WriteAllText(Path.Combine(host.LaunchFolder, "config.json"), LaunchTests.Saved);
    }

    // ---- Thông báo ----

    [Fact]
    public Task A_message_never_covers_the_composer_or_the_close_button() => Host.Run(host =>
    {
        host.Model.ShowToast("Đã xoá “Soạn email xin gia hạn hồ sơ tầng 6”.", "Hoàn tác", () => { });
        Host.Settle();
        var card = host.Find<Border>("ToastCard");
        Assert.True(Top(host, card) + card.Bounds.Height < Top(host, host.Composer));
        host.Press(Key.OemComma, RawInputModifiers.Control);
        var close = Named(host, "Đóng");
        Assert.True(Top(host, card) > Top(host, close) + close.Bounds.Height);
        Assert.True(Top(host, card) > host.Window.Bounds.Height / 2);
        host.Press(Key.E, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.True(Top(host, card) > host.Window.Bounds.Height / 2);
    }, width: 600, height: 720);

    [Fact]
    public Task A_message_with_a_button_stays_longer() => Host.Run(async host =>
    {
        host.Model.ToastTime = TimeSpan.FromMilliseconds(400);
        host.Model.ShowToast("Đã sao chép.");
        await Task.Delay(600, TestContext.Current.CancellationToken);
        Assert.False(host.Model.HasToast);
        host.Model.ShowToast("Đã xoá.", "Hoàn tác", () => { });
        await Task.Delay(600, TestContext.Current.CancellationToken);
        Assert.True(host.Model.HasToast);
        await Host.Until(() => !host.Model.HasToast);
    });

    /// <summary>Câu báo của trang dưới không nổi lên lớp phủ. Có nút lấy lại, hay là lời cảnh báo khi thoát, thì vẫn ở lại.</summary>
    [Theory]
    [InlineData(Key.OemComma, RawInputModifiers.Control)]
    [InlineData(Key.F1, RawInputModifiers.None)]
    public Task Opening_a_layer_drops_an_old_message(Key key, RawInputModifiers modifiers) => Host.Run(host =>
    {
        host.Model.ShowToast("Chưa cài trong Linux: Codex.");
        host.Press(key, modifiers);
        Assert.False(host.Model.HasToast);
        // Câu báo sinh ra trong lớp phủ thì hiện như thường, và đóng lớp phủ không làm mất nó.
        host.Model.ShowToast("Đã xuất danh sách.");
        host.Press(key, modifiers);
        Assert.True(host.Model.HasToast);
        host.Model.ShowToast("Đã xoá.", "Hoàn tác", () => { });
        host.Press(key, modifiers);
        Assert.True(host.Model.HasToast);
        host.Press(key, modifiers);
        host.Model.HoldToast("Đang tải kho mã. Đóng lần nữa nếu vẫn muốn thoát.");
        host.Press(key, modifiers);
        Assert.True(host.Model.HasToast);
    });

    /// <summary>Trang đã nói vì sao chưa có model, nên danh sách model không nhắc lại nguyên câu.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_model_problem_is_told_once(bool started) => Host.Run(async host =>
    {
        await Host.Until(() => host.Model.IsOnline);
        if (started)
        {
            host.Type("mootj");
            host.Press(Key.Enter);
            await Host.Until(() => host.Chat.Requests.Count == 1);
            host.Chat.End();
            await Host.Until(() => !host.Model.Current.IsBusy);
        }
        host.Chat.Problem = "LM Studio đang yêu cầu mã truy cập.";
        host.Chat.Unreachable = false;
        await host.Model.RefreshModelsAsync();
        host.Model.IsModelMenuOpen = true;
        Host.Settle();
        var told = host.Window.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible && text.Text?.Contains(host.Chat.Problem, StringComparison.Ordinal) == true);
        Assert.Single(told);
        Assert.Equal(2, host.Window.GetVisualDescendants().OfType<Button>().Count(button => button.IsEffectivelyVisible && button.Content as string == "Thử lại"));
    });

    [Fact]
    public Task Undo_key_only_takes_back_and_never_opens_things() => Host.Run(host =>
    {
        int ran = 0;
        host.Model.ShowToast("Đã tải xong.", "Xem", () => ran++);
        host.Press(Key.Z, RawInputModifiers.Control);
        Assert.Equal(0, ran);
        host.Model.ShowToast("Đã chuyển.", "Hoàn tác", () => ran++);
        host.Press(Key.Z, RawInputModifiers.Control);
        Assert.Equal(1, ran);
        Assert.False(host.Model.HasToast);
        host.Press(Key.Z, RawInputModifiers.Control);
        Assert.Equal(1, ran);
        // Lời cảnh báo khi đóng cửa sổ không được mang nút của thông báo trước.
        host.Model.ShowToast("Đã chuyển.", "Hoàn tác", () => ran++);
        host.Model.HoldToast("Đang tải kho mã.");
        Assert.Null(host.Model.ToastAction);
        host.Press(Key.Z, RawInputModifiers.Control);
        Assert.Equal(1, ran);
    }, page: AppPage.Files);

    [Fact]
    public Task Undo_key_restores_a_dropped_project_draft() => Host.Run(host =>
    {
        host.Model.Launch.Edit();
        host.Model.Launch.Editor!.Name = "Tên khác";
        host.Press(Key.Escape);
        host.Press(Key.Z, RawInputModifiers.Control);
        Assert.Equal("Tên khác", host.Model.Launch.Editor!.Name);
    }, prepare: SeedProjects, page: AppPage.Launch);

    // ---- Esc và tiêu điểm ----

    [Fact]
    public Task Escape_closes_an_open_choice_before_the_settings() => Host.Run(host =>
    {
        host.Press(Key.OemComma, RawInputModifiers.Control);
        var theme = host.Window.GetVisualDescendants().OfType<ComboBox>().First(box => AutomationProperties.GetName(box) == "Chủ đề");
        theme.Focus();
        theme.IsDropDownOpen = true;
        host.Press(Key.Escape);
        Assert.False(theme.IsDropDownOpen);
        Assert.True(host.Model.IsSettingsOpen);
        host.Press(Key.Escape);
        Assert.False(host.Model.IsSettingsOpen);
        Assert.True(host.Composer.IsFocused);
    });

    [Theory]
    [InlineData(AppPage.Files)]
    [InlineData(AppPage.Studio)]
    [InlineData(AppPage.Launch)]
    public Task Escape_on_another_page_leaves_the_chat_alone(AppPage page) => Host.Run(async host =>
    {
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        host.Type("/");
        host.Model.ShowPage(page);
        Host.Settle();
        for (int i = 0; i < 4; i++) host.Press(Key.Escape);
        Assert.True(host.Model.Current.IsBusy);
        Assert.Equal("/", host.Model.Current.Draft);
        host.Chat.Say("Xong.");
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
        Assert.Equal("Xong.", host.Model.Current.Messages[^1].Answer);
    });

    [Fact]
    public Task Closing_a_layer_gives_the_focus_back_to_the_page() => Host.Run(host =>
    {
        host.Press(Key.OemComma, RawInputModifiers.Control);
        Assert.False(host.Composer.IsFocused);
        Click(host, Named(host, "Đóng"));
        Assert.True(host.Composer.IsFocused);
        host.Press(Key.OemComma, RawInputModifiers.Control);
        // Từ Cài đặt sang Phím tắt thì tiêu điểm ở lại trong lớp phủ.
        host.Press(Key.F1);
        Assert.True(host.Model.IsHelpOpen);
        Assert.False(host.Composer.IsFocused);
        host.Press(Key.F1);
        Assert.True(host.Composer.IsFocused);
        host.Press(Key.F1);
        host.Press(Key.A, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.False(host.Model.IsHelpOpen);
        Assert.True(host.Composer.IsFocused);
    });

    [Fact]
    public Task Closing_the_settings_by_keyboard_keeps_the_folder_being_typed() => Host.Run(host =>
    {
        host.Press(Key.OemComma, RawInputModifiers.Control);
        var box = host.Find<TextBox>("ParentFolder");
        box.Focus();
        box.Text = "~/khac";
        host.Press(Key.OemComma, RawInputModifiers.Control);
        Assert.False(host.Model.IsSettingsOpen);
        Assert.Equal("~/khac", host.Model.Launch.Parent);
        Assert.Contains("\"~/khac\"", File.ReadAllText(Path.Combine(host.LaunchFolder, "config.json")));
    }, prepare: SeedProjects, page: AppPage.Launch);

    // ---- Ô tìm ----

    [Fact]
    public Task Search_then_enter_twice_opens_the_project() => Host.Run(host =>
    {
        Assert.Equal("X-Hub", host.Model.Launch.Selected!.Name);
        host.Press(Key.K, RawInputModifiers.Control);
        host.Type("banr vex");
        host.Press(Key.Enter);
        Assert.Equal("Bản vẽ", (Focused(host) as Button)?.DataContext is ProjectRow row ? row.Name : "");
        Assert.Equal("X-Hub", host.Model.Launch.Selected!.Name);
        host.Press(Key.Enter);
        Assert.Equal("Bản vẽ", host.Model.Launch.Selected!.Name);
        Assert.True(host.Find<Button>("WayTerminal").IsFocused);
    }, prepare: SeedProjects, page: AppPage.Launch);

    [Fact]
    public Task Search_then_down_reaches_the_conversation() => Host.Run(host =>
    {
        host.Press(Key.K, RawInputModifiers.Control);
        // Từ nước ngoài chỉ trở lại đúng chữ khi ô tìm được kết thúc, nên phải tìm lại rồi mới chọn dòng.
        host.Type("firenze");
        host.Press(Key.Down);
        Assert.Equal("firenze", host.Model.Search);
        Assert.Equal("Firenze", (Focused(host) as Button)?.DataContext is ChatViewModel chat ? chat.Title : "");
        host.Press(Key.Enter);
        Assert.Equal("Firenze", host.Model.Current.Title);
        Assert.True(host.Composer.IsFocused);
    }, prepare: host =>
    {
        foreach (string title in new[] { "Firenze", "Hà Nội" })
            new Storage(host.Folder).Save(new StoredChat { Title = title, Messages = [new() { Text = title }] });
    });

    [Fact]
    public Task Arrows_walk_through_the_conversations_found() => Host.Run(host =>
    {
        string Here() => (Focused(host) as Button)?.DataContext is ChatViewModel chat ? chat.Title : "";
        host.Press(Key.K, RawInputModifiers.Control);
        host.Type("ho");
        foreach (string title in new[] { "Hồ ba", "Hồ hai", "Hồ một", "Hồ một" })
        {
            host.Press(Key.Down);
            Assert.Equal(title, Here());
        }
        host.Press(Key.Up);
        Assert.Equal("Hồ hai", Here());
        // Đang ở nút Đổi tên của một dòng thì mũi tên vẫn đi từ dòng đó.
        host.Press(Key.Tab);
        Assert.Equal("Đổi tên", AutomationProperties.GetName((Button)Focused(host)!));
        host.Press(Key.Up);
        Assert.Equal("Hồ ba", Here());
        host.Press(Key.Up);
        Assert.True(host.Find<TextBox>("SearchBox").IsFocused);
        Assert.Equal("ho", host.Model.Search);
        // Trong ô đổi tên, mũi tên là của ô đó.
        host.Press(Key.Down);
        host.Press(Key.Tab);
        host.Press(Key.Enter);
        Assert.True(host.Model.IsRenaming);
        host.Press(Key.Down);
        Assert.True(host.Model.IsRenaming);
    }, prepare: host =>
    {
        int week = 1;
        foreach (string title in new[] { "Hồ một", "Hồ hai", "Hồ ba" })
            new Storage(host.Folder).Save(new StoredChat { Title = title, Updated = DateTimeOffset.UtcNow.AddDays(7 * week++ - 30), Messages = [new() { Text = title }] });
    });

    [Fact]
    public Task Arrows_walk_through_the_projects_found() => Host.Run(host =>
    {
        host.Press(Key.K, RawInputModifiers.Control);
        host.Press(Key.Down);
        var first = Focused(host);
        host.Press(Key.Down);
        Assert.IsType<ProjectRow>((Focused(host) as Button)?.DataContext);
        Assert.NotSame(first, Focused(host));
        host.Press(Key.Up);
        Assert.Same(first, Focused(host));
        host.Press(Key.Up);
        Assert.True(host.Find<TextBox>("ProjectSearch").IsFocused);
    }, prepare: SeedProjects, page: AppPage.Launch);

    // ---- Thanh bên ----

    static void SeedLongChat(Host host) => new Storage(host.Folder).Save(new StoredChat
    {
        Title = "Soạn email xin gia hạn hồ sơ tầng 6 gửi chủ đầu tư, kèm bảng khối lượng ống gió đã sửa theo góp ý", Messages = [new() { Text = "Một" }],
    });

    [Fact]
    public Task A_message_never_covers_the_open_sidebar() => Host.Run(async host =>
    {
        host.Press(Key.B, RawInputModifiers.Control);
        await Task.Delay(400, TestContext.Current.CancellationToken);
        Click(host, Named(host, "Xoá"));
        Assert.StartsWith("Đã xoá", host.Model.Toast);
        host.Shot("frame-narrow-toast-sidebar");
        Click(host, host.Find<TextBox>("SearchBox"));
        Assert.True(host.Find<TextBox>("SearchBox").IsFocused);
        Assert.True(host.Model.HasToast);
        Click(host, Named(host, "Hội thoại mới"));
        Assert.False(host.Model.IsSidebarOpen);
        // Thanh bên đóng lại thì đáy là ô soạn.
        var card = host.Find<Border>("ToastCard");
        Assert.True(Top(host, card) + card.Bounds.Height < Top(host, host.Composer));
    }, width: 600, height: 720, prepare: SeedLongChat);

    [Fact]
    public Task A_message_stays_beside_a_fixed_sidebar() => Host.Run(host =>
    {
        Click(host, Named(host, "Xoá"));
        host.Shot("frame-860-toast");
        var card = host.Find<Border>("ToastCard");
        // Dòng chữ dài nhất cũng không được đẩy nút ra khỏi thẻ.
        host.Model.ShowToast(new string('m', 120), "Hoàn tác", () => { });
        Host.Settle();
        Assert.True(card.TranslatePoint(default, host.Window)!.Value.X >= 248);
        Assert.True(card.TranslatePoint(new(card.Bounds.Width, 0), host.Window)!.Value.X <= host.Window.Bounds.Width);
        var undo = Named(host, "Hoàn tác");
        Assert.True(undo.TranslatePoint(new(undo.Bounds.Width, 0), host.Window)!.Value.X <= card.TranslatePoint(new(card.Bounds.Width, 0), host.Window)!.Value.X);
    }, width: 860, height: 720, prepare: SeedLongChat);

    [Fact]
    public Task Clicking_beside_the_sidebar_really_closes_it() => Host.Run(async host =>
    {
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        var split = host.Find<SplitView>("Split");
        for (int i = 0; i < 2; i++)
        {
            host.Press(Key.K, RawInputModifiers.Control);
            await Task.Delay(400, TestContext.Current.CancellationToken);
            Assert.True(split.IsPaneOpen);
            Assert.True(host.Find<TextBox>("SearchBox").IsFocused);
            host.Window.MouseDown(new(500, 400), MouseButton.Left);
            host.Window.MouseUp(new(500, 400), MouseButton.Left);
            Host.Settle();
            Assert.False(split.IsPaneOpen);
            Assert.False(host.Model.IsSidebarOpen);
            // Chữ gõ tiếp không được rơi vào ô tìm đang khuất.
            Assert.True(host.Composer.IsFocused);
        }
        host.Press(Key.Escape);
        await Host.Until(() => !host.Model.Current.IsBusy);
    }, width: 600, height: 720);

    [Fact]
    public Task Undo_behind_the_settings_keeps_the_focus_out_of_the_page() => Host.Run(async host =>
    {
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        host.Chat.Say("A");
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
        host.Press(Key.Up);
        host.Press(Key.OemComma, RawInputModifiers.Control);
        host.Press(Key.Z, RawInputModifiers.Control);
        Assert.Equal(2, host.Model.Current.Messages.Count);
        Assert.True(host.Model.IsSettingsOpen);
        host.Type("xyz");
        Assert.Equal("", host.Model.Current.Draft);
        host.Press(Key.Escape);
        Assert.True(host.Composer.IsFocused);
    });

    [Theory]
    [InlineData(Key.OemComma, RawInputModifiers.Control)]
    [InlineData(Key.F1, RawInputModifiers.None)]
    public Task Chat_keys_do_nothing_behind_a_layer(Key open, RawInputModifiers with) => Host.Run(async host =>
    {
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        host.Chat.Say("A");
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
        host.Press(open, with);
        foreach (var key in new[] { Key.K, Key.R, Key.M })
        {
            host.Press(key, RawInputModifiers.Control);
            host.Type("abc");
        }
        Assert.True(host.Model.IsSettingsOpen || host.Model.IsHelpOpen);
        Assert.Equal("", host.Model.Search);
        Assert.False(host.Model.IsModelMenuOpen);
        Assert.Single(host.Chat.Requests);
        host.Press(Key.Escape);
        Assert.True(host.Composer.IsFocused);
        host.Press(Key.K, RawInputModifiers.Control);
        Assert.True(host.Find<TextBox>("SearchBox").IsFocused);
    });

    [Theory]
    [InlineData(Key.OemComma, RawInputModifiers.Control)]
    [InlineData(Key.F1, RawInputModifiers.None)]
    public Task Opening_a_layer_closes_the_model_list(Key open, RawInputModifiers with) => Host.Run(host =>
    {
        host.Press(Key.M, RawInputModifiers.Control);
        Assert.True(host.Model.IsModelMenuOpen);
        host.Press(open, with);
        Assert.True(host.Model.IsSettingsOpen || host.Model.IsHelpOpen);
        Assert.False(host.Model.IsModelMenuOpen);
        host.Type("abc");
        Assert.Equal("", host.Model.Current.Draft);
        // Một lần Esc là về lại ô soạn.
        host.Press(Key.Escape);
        Assert.False(host.Model.IsSettingsOpen || host.Model.IsHelpOpen);
        Assert.True(host.Composer.IsFocused);
    });

    [Theory]
    [InlineData(Key.E)]
    [InlineData(Key.G)]
    [InlineData(Key.L)]
    public Task Changing_the_page_closes_the_model_list(Key page) => Host.Run(host =>
    {
        host.Press(Key.M, RawInputModifiers.Control);
        Assert.True(host.Model.IsModelMenuOpen);
        host.Press(page, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.NotEqual(AppPage.Chat, host.Model.Page);
        Assert.False(host.Model.IsModelMenuOpen);
    });

    // ---- Cài đặt và phím tắt ----

    static string Section(Host host) => host.Find<SettingsView>("SettingsLayer").GetVisualDescendants().OfType<Button>()
        .Single(button => button.Classes.Contains("page") && button.Classes.Contains("current")).Content as string ?? "";

    [Theory]
    [InlineData(AppPage.Launch, "X-Launch")]
    [InlineData(AppPage.Chat, "Trò chuyện")]
    [InlineData(AppPage.Files, "Chung")]
    public Task Settings_open_at_the_section_of_the_page(AppPage page, string section) => Host.Run(host =>
    {
        host.Press(Key.OemComma, RawInputModifiers.Control);
        Assert.Equal(section, Section(host));
        var layer = host.Find<SettingsView>("SettingsLayer");
        var scroller = layer.GetVisualDescendants().OfType<ScrollViewer>().First(view => view.Name == "Scroller");
        foreach (string name in new[] { "Gõ tiếng Việt", "X-Launch", "Chung", "Trò chuyện" })
        {
            Click(host, layer.GetVisualDescendants().OfType<Button>().First(button => button.Content as string == name));
            Assert.Equal(name, Section(host));
            var title = layer.GetVisualDescendants().OfType<TextBlock>().First(text => text.Classes.Contains("section") && text.Text == name);
            Assert.InRange(Top(host, title) - Top(host, scroller), 0, 8);
        }
    }, page: page, prepare: SeedProjects);

    [Fact]
    public Task Reading_on_after_the_index_never_changes_a_setting() => Host.Run(host =>
    {
        host.Press(Key.OemComma, RawInputModifiers.Control);
        var layer = host.Find<SettingsView>("SettingsLayer");
        var scroller = layer.GetVisualDescendants().OfType<ScrollViewer>().First(view => view.Name == "Scroller");
        var options = host.Model.Options;
        (int, int, double, int) Now() => (options.ThemeIndex, options.TypingIndex, options.TextSize, host.Model.Launch.TerminalIndex);
        var before = Now();
        foreach (var (name, first) in new[] { ("Chung", "Chủ đề"), ("Gõ tiếng Việt", "Bộ gõ X-Typing"), ("Trò chuyện", "Cỡ chữ hội thoại"), ("X-Launch", "Mở lệnh trong") })
        {
            void Index() => Click(host, layer.GetVisualDescendants().OfType<Button>().First(button => button.Content as string == name));
            Index();
            var box = layer.GetVisualDescendants().OfType<Control>().First(control => AutomationProperties.GetName(control) == first);
            host.Window.MouseWheel(box.TranslatePoint(new(20, box.Bounds.Height / 2), host.Window)!.Value, new(0, -1));
            Host.Settle();
            Assert.Equal(before, Now());
            Index();
            double from = scroller.Offset.Y;
            host.Press(Key.Down);
            if (name != "X-Launch") Assert.True(scroller.Offset.Y > from);
            foreach (var key in new[] { Key.PageDown, Key.Up, Key.End, Key.Home, Key.Down }) host.Press(key);
            Assert.Equal(before, Now());
        }
    }, prepare: SeedProjects);

    [Theory]
    [InlineData(AppPage.Launch, "Mở lệnh trong", "X-Launch")]
    [InlineData(AppPage.Chat, "Cỡ chữ hội thoại", "Trò chuyện")]
    [InlineData(AppPage.Files, "Chủ đề", "Chung")]
    public Task Tab_goes_on_inside_the_section_just_opened(AppPage page, string first, string section) => Host.Run(host =>
    {
        host.Press(Key.OemComma, RawInputModifiers.Control);
        host.Press(Key.Tab);
        Assert.Equal(first, AutomationProperties.GetName((Control)Focused(host)!));
        Assert.Equal(section, Section(host));
        Click(host, Named(host, "Gõ tiếng Việt"));
        host.Press(Key.Tab);
        Assert.Equal("Bộ gõ X-Typing", AutomationProperties.GetName((Control)Focused(host)!));
        Assert.Equal("Gõ tiếng Việt", Section(host));
    }, page: page, prepare: SeedProjects);

    [Fact]
    public Task The_key_list_starts_with_this_page_and_scrolls_by_keyboard() => Host.Run(host =>
    {
        host.Press(Key.F1);
        var layer = host.Find<HelpView>("HelpLayer");
        string[] Titles() => [.. layer.GetVisualDescendants().OfType<TextBlock>().Where(text => text.DataContext is GroupHeader).Select(text => text.Text!)];
        Assert.Equal(["Trò chuyện", "Mọi trang", "Tệp", "Studio", "X-Launch"], Titles());
        var scroller = layer.GetVisualDescendants().OfType<ScrollViewer>().First(view => view.Name == "Scroller");
        host.Press(Key.Down);
        double line = scroller.Offset.Y;
        Assert.True(line > 0);
        host.Press(Key.PageDown);
        Assert.True(scroller.Offset.Y > line);
        host.Press(Key.Escape);
        host.Press(Key.L, RawInputModifiers.Control | RawInputModifiers.Shift);
        host.Press(Key.F1);
        Assert.Equal("X-Launch", Titles()[0]);
        Assert.Equal(0, scroller.Offset.Y);
    });

    // ---- Ảnh ----

    [Theory]
    [InlineData(ThemeChoice.Dark, 1180)]
    [InlineData(ThemeChoice.Light, 1180)]
    [InlineData(ThemeChoice.Dark, 600)]
    public Task Frame_shots(ThemeChoice theme, double width) => Host.Run(async host =>
    {
        string name = "frame-" + (width < 860 ? "narrow" : theme.ToString().ToLowerInvariant());
        host.Model.Options.ThemeIndex = (int)theme;
        host.Type("mootj caau hoir");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        host.Chat.Say("Câu trả lời đã chờ lâu.");
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
        host.Press(Key.Up);
        host.Shot(name + "-1-toast");
        host.Press(Key.Z, RawInputModifiers.Control);
        host.Model.PickModel(host.Model.Models[1]);
        host.Type("hai");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 2);
        host.Shot(name + "-2-loading");
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
        host.Chat.Models.Clear();
        await host.Model.RefreshModelsAsync();
        host.Type("ba");
        host.Shot(name + "-3-no-model");
        host.Chat.Problem = "LM Studio đang yêu cầu mã truy cập. Đặt biến môi trường LM_API_TOKEN rồi mở lại ứng dụng.";
        host.Chat.Unreachable = false;
        await host.Model.RefreshModelsAsync();
        host.Shot(name + "-4-token");
        host.Model.IsModelMenuOpen = true;
        host.Shot(name + "-5-models");
        host.Model.IsModelMenuOpen = false;
        host.Press(Key.N, RawInputModifiers.Control);
        host.Shot(name + "-6-token-start");
        host.Chat.Problem = "Chưa kết nối được LM Studio.";
        host.Chat.Unreachable = true;
        await host.Model.RefreshModelsAsync();
        host.Shot(name + "-7-offline-start");
        if (width < 860)
        {
            host.Press(Key.B, RawInputModifiers.Control);
            await Task.Delay(400, TestContext.Current.CancellationToken);
            host.Shot(name + "-8-sidebar");
            host.Model.Options.ThemeIndex = (int)ThemeChoice.Light;
            host.Shot(name + "-8-sidebar-light");
            host.Press(Key.Escape);
        }
        foreach (var page in new[] { AppPage.Files, AppPage.Chat, AppPage.Launch })
        {
            host.Model.ShowPage(page);
            host.Press(Key.OemComma, RawInputModifiers.Control);
            host.Shot(name + "-9-settings-" + page);
            host.Press(Key.F1);
            host.Shot(name + "-9-help-" + page);
            host.Press(Key.Escape);
        }
    }, width: width, height: width < 860 ? 720 : 780, prepare: SeedProjects);
}
