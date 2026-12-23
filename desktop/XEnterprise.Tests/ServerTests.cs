using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using XEnterprise.Launch;
using XEnterprise.Services;

namespace XEnterprise.Tests;

/// <summary>Trang của từng máy chủ trong X-Launch.</summary>
[Collection("ui")]
public class ServerTests
{
    internal static LocalTool Qwen(params string[] missing) => new("qwen", "Công cụ trên máy", "Qwen", "Nạp model và trò chuyện", "pwsh.exe", [], "") { Missing = missing };
    internal static LocalTool Private(params string[] missing) => new("dhcb", "Máy chủ", "DHCB", "4CPUx24GB", "powershell.exe", [], "")
        { About = @"Kết nối bằng tập lệnh C:\VPS\Connect-Vps.ps1.", Missing = missing };

    static Task Run(Func<Host, LaunchViewModel, Task> test, params LocalTool[] tools) => Run(test, 1180, tools);
    internal static Task Run(Func<Host, LaunchViewModel, Task> test, double width, params LocalTool[] tools) => Host.Run(async host =>
    {
        host.Model.Launch.Pause = TimeSpan.FromMilliseconds(50);
        await test(host, host.Model.Launch);
    }, width: width, prepare: host =>
    {
        Directory.CreateDirectory(host.LaunchFolder);
        File.WriteAllText(Path.Combine(host.LaunchFolder, "config.json"), LaunchTests.Saved);
        host.Launcher.Local.AddRange(tools);
    }, page: AppPage.Launch);

    static Button Named(Host host, string name) => FrameTests.Named(host, name);
    static string[] Seen(Host host) => [.. host.Window.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).Select(text => text.Text ?? "")];
    static string[] Marked(Host host) => [.. host.Find<ProjectList>("Projects").GetVisualDescendants().OfType<Button>()
        .Where(button => button.IsEffectivelyVisible && button.Classes.Contains("current")).Select(button => AutomationProperties.GetName(button)!)];

    [Fact]
    public Task A_click_shows_the_page_and_enter_opens_ssh() => Run(async (host, launch) =>
    {
        host.Click(Named(host, "web"));
        Assert.True(launch.IsServer);
        Assert.Empty(host.Launcher.Opened);
        Assert.Equal(["web"], Marked(host));
        Assert.Contains(Seen(host), text => text.Contains("không được tự chia sẻ cho AI", StringComparison.Ordinal));
        Assert.True(host.Find<Button>("SshButton").IsFocused);
        host.Press(Key.Enter);
        await Host.Until(() => launch.Working is null && host.Launcher.Opened.Count > 0);
        Assert.Equal(["công cụ ssh:web"], host.Launcher.Opened);
        // Mở xong thì Enter lại mở tiếp được.
        Assert.True(host.Find<Button>("SshButton").IsFocused);
        host.Click(Named(host, "X-Hub"));
        Assert.True(launch.IsProject);
        Assert.Equal(["X-Hub"], Marked(host));
    }, LaunchTests.Server("web"));

    [Fact]
    public Task A_double_click_or_the_play_button_opens_once() => Run(async (host, launch) =>
    {
        var row = Named(host, "web");
        var at = row.TranslatePoint(new(20, 10), host.Window)!.Value;
        for (int i = 0; i < 2; i++) { host.Window.MouseDown(at, MouseButton.Left); host.Window.MouseUp(at, MouseButton.Left); }
        await Host.Until(() => launch.Working is null && host.Launcher.Opened.Count > 0);
        Assert.Equal(["công cụ ssh:web"], host.Launcher.Opened);
        host.Click(Named(host, "Mở web"));
        await Host.Until(() => launch.Working is null && host.Launcher.Opened.Count > 1);
        Assert.Equal(["công cụ ssh:web", "công cụ ssh:web"], host.Launcher.Opened);
        Assert.True(launch.IsServer);
    }, LaunchTests.Server("web"));

    [Fact]
    public Task The_whole_page_works_from_the_keyboard() => Run(async (host, launch) =>
    {
        host.Press(Key.K, RawInputModifiers.Control);
        host.Type("dhcb");
        host.Press(Key.Enter);
        host.Press(Key.Enter);
        Assert.Equal("DHCB", launch.Server.Name);
        host.Press(Key.Tab);
        Assert.True(host.Find<Button>("SshQwenButton").IsFocused);
        host.Press(Key.Enter);
        await Host.Until(() => launch.Working is null && host.Launcher.Opened.Count > 0);
        Assert.Equal(["công cụ qwen", "công cụ dhcb"], host.Launcher.Opened);
        Assert.Equal("Đã mở terminal cho Qwen và DHCB.", host.Model.Toast);
        host.Find<Button>("EditServersButton").Focus();
        host.Press(Key.Enter);
        Assert.Equal("sửa máy chủ", host.Launcher.Opened[^1]);
    }, Private(), Qwen());

    [Fact]
    public Task Qwen_opened_but_ssh_failed_is_said_exactly() => Run(async (host, launch) =>
    {
        host.Launcher.Broken = "dhcb";
        host.Click(Named(host, "DHCB"));
        host.Click(Named(host, "SSH kèm Qwen"));
        await Host.Until(() => host.Model.HasToast);
        Assert.StartsWith("Đã mở Qwen nhưng chưa mở được SSH.", host.Model.Toast);
        Assert.Contains("powershell.exe", host.Model.Toast);
        Assert.Equal(["công cụ qwen"], host.Launcher.Opened);
        // Qwen hỏng thì chưa mở gì, và không nói là đã mở.
        host.Launcher.Opened.Clear();
        host.Launcher.Broken = "qwen";
        await launch.OpenToolAsync(Private(), withQwen: true);
        Assert.Equal("Chưa mở được pwsh.exe.", host.Model.Toast);
        Assert.Empty(host.Launcher.Opened);
    }, Private(), Qwen());

    [Fact]
    public Task Without_qwen_the_button_is_locked_and_says_why() => Run(async (host, launch) =>
    {
        host.Click(Named(host, "web"));
        Assert.False(host.Find<Button>("SshQwenButton").IsEffectivelyEnabled);
        Assert.Contains(@"C:\ai\AI.ps1", host.Find<TextBlock>("QwenProblem").Text);
        // Thứ chưa dùng được không nằm trong danh sách.
        Assert.DoesNotContain(launch.Rows.OfType<ToolRow>(), row => row.Tool.Id == "qwen");
        host.Launcher.Local[1] = Qwen();
        launch.Reload();
        Host.Settle();
        Assert.True(host.Find<Button>("SshQwenButton").IsEffectivelyEnabled);
        Assert.False(host.Find<TextBlock>("QwenProblem").IsVisible);
        // Qwen vừa mất đi sau khi trang đã dựng.
        host.Launcher.Local.RemoveAt(1);
        await launch.OpenToolAsync(LaunchTests.Server("web"), withQwen: true);
        Assert.Empty(host.Launcher.Opened);
        Assert.Contains("Chưa mở được Qwen", host.Model.Toast);
    }, LaunchTests.Server("web"), Qwen(@"C:\ai\AI.ps1"));

    [Fact]
    public Task A_private_server_without_its_file_is_shown_locked() => Run(async (host, launch) =>
    {
        host.Click(Named(host, "DHCB"));
        Assert.Equal(@"C:\VPS\4CPUx24GB\.env", host.Find<SelectableTextBlock>("MissingFiles").Text);
        Assert.False(host.Find<Button>("SshButton").IsEffectivelyEnabled);
        Assert.False(host.Find<Button>("SshQwenButton").IsEffectivelyEnabled);
        Assert.True(host.Find<Button>("EditServersButton").IsFocused);
        Assert.DoesNotContain(host.Window.GetVisualDescendants().OfType<Button>(), button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "Mở DHCB");
        await launch.OpenToolAsync(Private());
        Assert.Contains(".env", host.Model.Toast);
        Assert.Empty(host.Launcher.Opened);
    }, Private(@"C:\VPS\4CPUx24GB\.env"), Qwen());

    [Fact]
    public Task A_server_removed_from_the_file_closes_its_page() => Run((host, launch) =>
    {
        host.Click(Named(host, "web"));
        host.Launcher.Local.Clear();
        launch.Reload();
        Host.Settle();
        Assert.True(launch.IsProject);
        Assert.Equal(["X-Hub"], Marked(host));
        return Task.CompletedTask;
    }, LaunchTests.Server("web"));
}
