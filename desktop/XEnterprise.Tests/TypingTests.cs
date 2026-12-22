using Avalonia.Input;
using XEnterprise.Services;

namespace XEnterprise.Tests;

/// <summary>Gõ qua cửa sổ thật để kiểm phần nối; quy tắc ghép chữ đã có bộ kiểm riêng ở repo X-typing.</summary>
[Collection("ui")]
public class TypingTests
{
    [Theory]
    [InlineData("Tieengs Vieetj", "Tiếng Việt")]
    [InlineData("dduwowngf ddi", "đường đi")]
    [InlineData("toio dduowcj nghir", "tôi được nghỉ")]
    [InlineData("TOOI YEEU VIEETJ NAM", "TÔI YÊU VIỆT NAM")]
    [InlineData("reset password ", "reset password ")]        // từ tiếng Anh giữ nguyên
    [InlineData("dduocwcj ", "được ")]                        // tự sửa khi bấm dấu cách
    [InlineData("tooii \b", "tôii")]                          // Backspace lấy lại từ đã sửa
    [InlineData("chao \bf", "chào")]                          // quay lại từ trước để thêm dấu
    [InlineData("tieengs\b\b", "tiên")]                       // lùi theo phím gốc: bỏ dấu sắc, rồi chữ g
    [InlineData("D21 daif 10mm", "D21 dài 10mm")]
    [InlineData("a@tooi", "a@tooi")]                          // địa chỉ không bị ghép
    [InlineData("xong! ass", "xong! as")]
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
        Assert.Equal("bạn học", host.Composer.Text);
        Assert.Equal(3, host.Composer.CaretIndex);
    });

    /// <summary>Dán bằng menu chuột phải hay chọn mẫu câu dời con trỏ mà không có phím nào để báo trước.</summary>
    [Fact]
    public Task Caret_moved_by_something_else_starts_a_new_word() => Host.Run(host =>
    {
        host.Type("ab hoa");
        host.Composer.CaretIndex = 3;
        host.Type("f");
        Assert.Equal("ab fhoa", host.Composer.Text);
    });

    [Fact]
    public Task Selected_text_is_replaced_not_composed() => Host.Run(host =>
    {
        host.Type("vieetj");
        host.Press(Key.A, RawInputModifiers.Control);
        host.Type("s");
        Assert.Equal("s", host.Composer.Text);
    });

    [Fact]
    public Task F9_switches_between_word_and_raw_keys() => Host.Run(host =>
    {
        host.Type("two");
        Assert.Equal("tưo", host.Composer.Text);
        host.Press(Key.F9);
        Assert.Equal("two", host.Composer.Text);
        host.Press(Key.F9);
        Assert.Equal("tưo", host.Composer.Text);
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
        Assert.Equal("tiếng việt", host.Composer.Text);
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

    [Fact]
    public Task Turning_typing_off_is_respected() => Host.Run(host =>
    {
        host.Model.Options.TypingIndex = (int)TypingMode.Off;
        host.Type("tooi");
        Assert.Equal("tooi", host.Composer.Text);
        Assert.False(host.Model.Typing.Toggle());
    });
}
