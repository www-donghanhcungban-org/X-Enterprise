using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.VisualTree;
using XEnterprise.Launch;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Tests;

/// <summary>Những điều phải đúng trên mọi trang.</summary>
[Collection("ui")]
public class LookTests
{
    static double Right(Host host, Control control) => control.TranslatePoint(new(control.Bounds.Width, 0), host.Window)!.Value.X;

    [Fact]
    public Task Every_button_has_a_name() => Host.Run(async host =>
    {
        var bad = new SortedSet<string>(StringComparer.Ordinal);
        void Look(string where)
        {
            Host.Settle();
            // Nút nằm trong mẫu của theme (thanh cuộn, ô chọn) không phải của ứng dụng.
            foreach (var button in host.Window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.TemplatedParent is null))
            {
                string? name = ControlAutomationPeer.CreatePeerForElement(button).GetName();
                if (string.IsNullOrWhiteSpace(name) || name.StartsWith("Avalonia.", StringComparison.Ordinal) || name.StartsWith("XEnterprise.", StringComparison.Ordinal))
                    bad.Add($"{where}: {string.Join(' ', button.Classes)} \"{name}\"");
            }
        }

        await Host.Until(() => host.Model.IsOnline);
        Look("Trò chuyện trống");
        host.Type("/");
        Look("Lệnh");
        host.Composer.Text = "Xin chào";
        host.Press(Avalonia.Input.Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        host.Chat.Say("Chào bạn.");
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
        Look("Trò chuyện");
        host.Model.IsModelMenuOpen = true;
        Look("Danh sách model");
        host.Model.IsModelMenuOpen = false;

        host.Model.ShowPage(AppPage.Files);
        await host.Model.Files.GoAsync(host.Folder);
        Look("Tệp");
        host.Model.ShowPage(AppPage.Studio);
        foreach (var section in Enum.GetValues<StudioSection>())
        {
            host.Model.Studio.Show(section);
            Look("Studio " + section);
        }
        host.Model.ShowPage(AppPage.Launch);
        Look("X-Launch");
        host.Model.Launch.Add();
        Look("Thêm dự án");
        host.Model.Launch.Clean();
        Look("Dọn nhánh");
        host.Model.Launch.ShowTool(LaunchTests.Server("web"));
        Look("Máy chủ");
        host.Model.Launch.ShowTool(RecordsTests.Tool(host));
        var records = host.Model.Launch.Records;
        await Host.Until(() => records.Projects.Count > 0);
        records.Question = "D21";
        await records.AskAsync();
        Assert.True(records.HasAnswer);
        Look("Trợ lý hồ sơ");
        records.ShowMemory();
        await Host.Until(() => records.Memory.Items.Count > 0);
        records.Memory.Draft();
        records.Memory.Ask(records.Memory.Items[0]);
        Look("Bộ nhớ");
        host.Model.ToggleSettings();
        Look("Cài đặt");
        host.Model.ToggleHelp();
        Look("Phím tắt");
        Assert.True(bad.Count == 0, string.Join('\n', bad));
    });

    [Fact]
    public Task The_title_bar_fits_the_smallest_window() => Host.Run(host =>
    {
        var bar = host.Find<Grid>("TopBar");
        foreach (var button in bar.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible))
            Assert.True(Right(host, button) <= Right(host, bar), $"{AutomationProperties.GetName(button) ?? button.Content} tới {Right(host, button)}, thanh chỉ tới {Right(host, bar)}");
        host.Shot("smallest-studio");
    }, width: 560, height: 480, page: AppPage.Studio);

    /// <summary>Đường kẻ chân thanh bên và chân trang là một đường liền, ở mọi trang có chân một hàng.</summary>
    [Fact]
    public Task Footers_share_one_line() => Host.Run(async host =>
    {
        void Look(string where, bool footer = true)
        {
            Host.Settle();
            var tops = host.Window.GetVisualDescendants().OfType<Border>().Where(b => b.IsEffectivelyVisible && b.BorderThickness == new Thickness(0, 1, 0, 0) && b.Bounds.Height > 30 && !b.Classes.Contains("item"))
                .Select(b => b.TranslatePoint(default, host.Window)!.Value.Y).ToArray();
            Assert.True(tops.Length == (footer ? 2 : 1) && tops.Distinct().Count() == 1, $"{where}: {string.Join(", ", tops)}");
        }

        await Host.Until(() => host.Model.IsOnline);
        Look("Trò chuyện", footer: false);
        host.Model.ShowPage(AppPage.Files);
        Look("Tệp");
        host.Model.ShowPage(AppPage.Studio);
        await Host.Until(() => host.Model.Studio.IsReady);
        host.Model.Studio.Show(StudioSection.Video);
        Look("Dựng video");
        host.Model.Studio.NewLesson();
        Look("Soạn bài");
        host.Model.ShowPage(AppPage.Launch);
        host.Model.Launch.Add();
        Look("Thêm dự án");
    }, prepare: host => { host.Studio.Folder = Path.Combine(host.Folder, "Video"); Directory.CreateDirectory(host.Studio.Folder); });

    [Theory]
    [InlineData(1180)]
    [InlineData(560)]
    public Task Fields_of_a_project_end_at_the_same_edge(double width) => Host.Run(host =>
    {
        host.Model.Launch.Add();
        Host.Settle();
        Control Named(string name) => host.Window.GetVisualDescendants().OfType<Control>().First(c => c is TextBox or ComboBox && c.IsEffectivelyVisible && AutomationProperties.GetName(c) == name);
        Assert.Equal(Right(host, Named("Mô tả")), Right(host, Named("Bản Linux")), 0.5);
        Assert.Equal(Named("Cách mở mặc định").Bounds.Width, Named("Bản Linux").Bounds.Width, 0.5);
    }, width: width, page: AppPage.Launch);

    [Fact]
    public Task Pages_share_the_left_edge() => Host.Run(async host =>
    {
        double Left(Control control) => control.TranslatePoint(default, host.Window)!.Value.X;
        double chat = Left(host.Window.GetVisualDescendants().OfType<Border>().First(b => b.IsEffectivelyVisible && b.Classes.Contains("box")));
        host.Model.ShowPage(AppPage.Studio);
        Host.Settle();
        Assert.Equal(chat, Left(host.Window.GetVisualDescendants().OfType<Border>().First(b => b.IsEffectivelyVisible && b.Classes.Contains("box"))), 0.5);
        host.Model.ShowPage(AppPage.Launch);
        host.Model.Launch.Clean();
        Host.Settle();
        Assert.Equal(chat, Left(host.Window.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t.Classes.Contains("title"))), 0.5);
        await Host.Until(() => !host.Model.Launch.Cleanup.IsBusy);
    });
}
