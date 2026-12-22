using Avalonia;
using Avalonia.Input;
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
}
