using Avalonia.Input;
using XEnterprise.Services;

namespace XEnterprise.Tests;

/// <summary>Gõ qua cửa sổ thật để kiểm phần nối; quy tắc ghép chữ đã có bộ kiểm riêng ở repo X-typing.</summary>
[Collection("ui")]
public class TypingTests
{
    [Theory]
    [InlineData("Tieengs Vieetj", "Tiếng Việt")]
    [InlineData("dduwowngf ddi", "Đường đi")]
    [InlineData("toio dduowcj nghir", "Tôi được nghỉ")]
    [InlineData("TOOI YEEU VIEETJ NAM", "TÔI YÊU VIỆT NAM")]
    [InlineData("tooi dungf google vaf reset ", "Tôi dùng google và reset ")] // từ tiếng Anh giữ nguyên
    [InlineData("nghanhf dduowfg ", "Ngành đường ")]          // tự sửa khi bấm dấu cách
    [InlineData("tooii \b", "Tôii")]                          // Backspace lấy lại từ đã sửa
    [InlineData("chao \bf", "Chào")]                          // quay lại từ trước để thêm dấu
    [InlineData("tieengs\b\b", "Tiế")]                        // mỗi lần xoá đúng một chữ đang thấy
    [InlineData("D21 daif 10mm", "D21 dài 10mm")]
    [InlineData("HDDQT", "HĐQT")]
    [InlineData("a@tooi", "a@tooi")]                          // địa chỉ không bị ghép, không bị viết hoa
    [InlineData("nam123", "nam123")]
    [InlineData("iPhone", "iPhone")]
    [InlineData("tooi gox tieengs vieetj webchat", "Tôi gõ tiếng việt webchat")]
    [InlineData("webapp webmail webhook", "Webapp webmail webhook")]
    [InlineData("xong! ass", "Xong! As")]
    [InlineData("vd. mootj, hai", "Vd. một, hai")]            // dấu chấm viết tắt không kết thúc câu
    [InlineData("t\bt", "t")]                                 // xoá chữ hoa rồi gõ lại thì giữ chữ thường
    [InlineData("(kool)", "(Kool)")]                          // ngoặc cũng trả lại phím gốc
    public Task Telex_composes_in_the_composer(string keys, string expected) => Host.Run(host =>
    {
        host.Type(keys);
        Assert.Equal(expected, host.Composer.Text);
        Assert.Equal(host.Composer.Text!.Length, host.Composer.CaretIndex);
    });

    [Fact]
    public Task Editing_in_the_middle_changes_only_that_word() => Host.Run(host =>
    {
        host.Type("ban hocj");
        for (int i = 0; i < 4; i++) host.Press(Key.Left);
        host.Type("j");
        Assert.Equal("Bạn học", host.Composer.Text);
        Assert.Equal(3, host.Composer.CaretIndex);
    });

    /// <summary>Dán bằng menu chuột phải hay chọn mẫu câu dời con trỏ mà không có phím nào để báo trước.</summary>
    [Fact]
    public Task Caret_moved_by_something_else_starts_a_new_word() => Host.Run(host =>
    {
        host.Type("ab hoa");
        host.Composer.CaretIndex = 3;
        host.Type("f");
        Assert.Equal("Ab fhoa", host.Composer.Text);
    });

    [Fact]
    public Task Selected_text_is_replaced_not_composed() => Host.Run(host =>
    {
        host.Type("vieetj");
        host.Press(Key.A, RawInputModifiers.Control);
        host.Type("s");
        Assert.Equal("S", host.Composer.Text);
    });

    [Fact]
    public Task F9_switches_between_word_and_raw_keys() => Host.Run(host =>
    {
        host.Type("reset");
        Assert.Equal("Reset", host.Composer.Text);
        host.Press(Key.F9);
        Assert.Equal("Rết", host.Composer.Text);
        host.Press(Key.F9);
        Assert.Equal("Reset", host.Composer.Text);
    });

    [Fact]
    public Task Ctrl_space_toggles_and_is_remembered() => Host.Run(host =>
    {
        host.Press(Key.Space, RawInputModifiers.Control);
        host.Type("tooi");
        Assert.Equal("tooi", host.Composer.Text);
        Assert.Equal("EN", host.Model.TypingLabel);
        host.Press(Key.Space, RawInputModifiers.Control);
        host.Type(" tooi");
        Assert.Equal("tooi tôi", host.Composer.Text);
    });

    [Fact]
    public Task Undo_gives_back_text_without_breaking_the_caret() => Host.Run(host =>
    {
        host.Type("tooi ddi");
        host.Press(Key.Z, RawInputModifiers.Control);
        Assert.InRange(host.Composer.CaretIndex, 0, host.Composer.Text?.Length ?? 0);
        host.Press(Key.End);
        host.Type(" hocj");
        Assert.EndsWith("học", host.Composer.Text, StringComparison.Ordinal);
    });

    [Fact]
    public Task Built_in_mode_keeps_web_compounds_while_typing() => Host.Run(host =>
    {
        host.Model.Options.TypingIndex = (int)TypingMode.BuiltIn;
        Assert.True(host.Model.Typing.Active);
        host.Type("tooi gox webhoo");
        Assert.Equal("Tôi gõ webhoo", host.Composer.Text);
        host.Type("k tieengs vieetj");
        Assert.Equal("Tôi gõ webhook tiếng việt", host.Composer.Text);
    }, prepare: host => host.System.Running = true);

    [Fact]
    public Task Built_in_typing_yields_to_the_running_app() => Host.Run(host =>
    {
        Assert.True(host.Model.Typing.Yielding);
        host.Type("tooi");
        Assert.Equal("tooi", host.Composer.Text);
        // Ctrl+Space là của X-Typing, ứng dụng không đổi gì theo.
        host.Press(Key.Space, RawInputModifiers.Control);
        Assert.True(host.Model.TypingOn);
        host.System.Vietnamese = false;
        host.Model.Typing.Refresh();
        Assert.Equal("EN", host.Model.TypingLabel);

        host.System.Running = false;
        host.Model.Typing.Refresh();
        host.Type(" tooi");
        Assert.Equal("tooi tôi", host.Composer.Text);
    }, prepare: host => host.System.Running = true);

    /// <summary>
    /// X-Typing vừa khởi động, bộ gõ tích hợp chưa kịp nhường: phím dấu bị X-Typing giữ lại, ứng dụng chỉ nhận
    /// Backspace và chữ đã ghép. Kết quả vẫn phải đúng.
    /// </summary>
    [Fact]
    public Task Keys_already_composed_by_another_input_method_survive() => Host.Run(host =>
    {
        host.Type("tie\bê" + "ng" + "\b\b\bếng" + " vie\bê" + "t" + "\b\bệt");
        Assert.Equal("Tiếng việt", host.Composer.Text);
    });

    [Fact]
    public Task Personal_dictionary_of_the_app_is_shared() => Host.Run(host =>
    {
        host.Type("Revits bt ");
        Assert.Equal("Revits bình ", host.Composer.Text);
        // Tệp đang được sửa dở: giữ từ điển cũ và nói rõ dòng sai.
        host.System.Words = "a=b=c";
        host.Model.Typing.Refresh();
        Assert.Contains("a=b=c", host.Model.Options.TypingStatus, StringComparison.Ordinal);
        host.Type("bt ");
        Assert.EndsWith("bình ", host.Composer.Text, StringComparison.Ordinal);
    }, prepare: host => host.System.Words = "Revits\nbt=bình");

    [Fact]
    public Task Search_and_instructions_also_accept_telex() => Host.Run(host =>
    {
        host.Press(Key.K, RawInputModifiers.Control);
        host.Type("bangr");
        Assert.Equal("bảng", host.Model.Search);
    });

    /// <summary>Gửi bằng Enter không có dấu cách để kết thúc từ cuối, nên phải trả lại từ tiếng Anh trước khi gửi.</summary>
    [Fact]
    public Task Enter_gives_back_a_foreign_word_before_sending() => Host.Run(async host =>
    {
        host.Type("firenze");
        Assert.NotEqual("Firenze", host.Composer.Text);
        host.Press(Key.Enter, RawInputModifiers.Shift);
        Assert.StartsWith("Firenze", host.Composer.Text, StringComparison.Ordinal);
        host.Type("firenze");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        Assert.Equal("Firenze\nFirenze", host.Chat.Requests[0][^1].Content);
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
    });

    [Fact]
    public Task Sentence_check_is_off_until_chosen() => Host.Run(async host =>
    {
        host.Type("xaay duwng nhaf ");
        await Task.Delay(900);
        Host.Settle();
        Assert.Equal("Xây dưng nhà ", host.Composer.Text);
    });

    [Fact]
    public Task Sentence_check_fixes_an_earlier_word_and_backspace_takes_it_back() => Host.Run(async host =>
    {
        host.Model.Options.Sentences = true;
        host.Type("xaay duwng nhaf ");
        await Host.Until(() => host.Composer.Text == "Xây dựng nhà ");
        Assert.Equal(host.Composer.Text!.Length, host.Composer.CaretIndex);
        host.Press(Key.Back);
        Assert.Equal("Xây dưng nhà ", host.Composer.Text);
        // Đã lấy lại thì gõ tiếp cũng không đề nghị nữa.
        host.Type("caof xaay duwng taangf ");
        await Task.Delay(900);
        Host.Settle();
        Assert.Equal("Xây dưng nhà cào xây dưng tầng ", host.Composer.Text);
    });

    /// <summary>Từ cuối chờ một nhịp rồi mới xét; trong lúc đó người dùng có thể đã bắt đầu từ kế tiếp.</summary>
    [Fact]
    public Task Sentence_check_keeps_the_word_being_typed() => Host.Run(async host =>
    {
        host.Model.Options.Sentences = true;
        host.Type("coong trinhf xaay duwng ");
        host.Type("nhaf cao");
        await Host.Until(() => host.Composer.Text!.StartsWith("Công trình xây dựng nhà", StringComparison.Ordinal));
        host.Type("f");
        Assert.Equal("Công trình xây dựng nhà cào", host.Composer.Text);
    });

    [Fact]
    public Task Sentence_check_gives_up_once_the_caret_moved() => Host.Run(async host =>
    {
        host.Model.Options.Sentences = true;
        host.Type("coong trinhf xaay duwng ");
        host.Press(Key.Home);
        await Task.Delay(900);
        Host.Settle();
        Assert.Equal("Công trình xây dưng ", host.Composer.Text);
        Assert.Equal(0, host.Composer.CaretIndex);
    });

    [Fact]
    public Task Capitals_can_be_turned_off() => Host.Run(host =>
    {
        host.Model.Options.Capitals = false;
        host.Type("tooi. banj");
        Assert.Equal("tôi. bạn", host.Composer.Text);
    });

    [Fact]
    public Task Turning_typing_off_is_respected() => Host.Run(host =>
    {
        host.Model.Options.TypingIndex = (int)TypingMode.Off;
        host.Type("tooi");
        Assert.Equal("tooi", host.Composer.Text);
        Assert.False(host.Model.Typing.Toggle());
    });
}
