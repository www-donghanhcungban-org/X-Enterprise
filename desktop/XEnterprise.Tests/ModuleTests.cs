using Avalonia.Controls;
using XEnterprise.Services;
using XEnterprise.Typing;

namespace XEnterprise.Tests;

[Collection("ui")]
public class ModuleTests
{
    [Fact]
    public Task Each_page_offers_a_separate_process_and_profile() => Host.Run(host =>
    {
        Assert.Equal("X-Enterprise", host.Window.Title);
        var profiles = new HashSet<string> { Program.Profile(host.Folder, null) };
        foreach (var page in Enum.GetValues<AppPage>())
        {
            host.Model.ShowPage(page);
            Host.Settle();
            var button = host.Find<Button>("RunStandaloneButton");
            Assert.True(button.IsEffectivelyVisible);
            Assert.Same(host.Model.RunStandaloneCommand, button.Command);
            var start = Program.ModuleStart("X-Enterprise.exe", host.Model.Page);
            Assert.False(start.UseShellExecute);
            Assert.Equal("X-Enterprise.exe", start.FileName);
            Assert.Equal(page, Program.ModuleOf(start.ArgumentList.ToArray()));
            Assert.True(profiles.Add(Program.Profile(host.Folder, page)));
        }
    });

    [Fact]
    public Task Running_typing_app_is_not_started_twice() => Host.Run(async host =>
    {
        host.Model.Options.TypingIndex = (int)TypingMode.BuiltIn;
        host.System.Running = true;
        host.Model.PickTyping = () => throw new InvalidOperationException("Unexpected picker");
        await host.Model.RunTypingAsync();
        Assert.Contains("khay hệ thống", host.Model.Toast);
        Assert.True(host.Model.Typing.Yielding);
        Assert.False(host.Model.Typing.Active);
        host.Model.Options.TypingIndex = (int)TypingMode.Off;
        await host.Model.RunTypingAsync();
        Assert.Equal((int)TypingMode.Off, host.Model.Options.TypingIndex);
    });

    [Theory]
    [InlineData(AppPage.Files)]
    [InlineData(AppPage.Studio)]
    [InlineData(AppPage.Launch)]
    public Task Non_chat_modules_never_query_the_model_server(AppPage page) => Host.Run(async host =>
    {
        Assert.True(host.Model.IsStandalone);
        Assert.False(host.Model.SupportsChat);
        host.Model.ShowPage(AppPage.Chat);
        Assert.Equal(page, host.Model.Page);
        host.Model.Options.Server = "http://127.0.0.1:3322";
        await host.Model.RefreshModelsAsync();
        Assert.Equal(0, host.Chat.ModelQueries);
    }, page: page, standalone: true);

    [Fact]
    public Task Standalone_chat_still_finds_models() => Host.Run(host =>
    {
        Assert.True(host.Model.IsStandalone);
        Assert.True(host.Model.SupportsChat);
        Assert.True(host.Chat.ModelQueries > 0);
        Assert.NotNull(host.Model.Model);
    }, standalone: true);

    [Fact]
    public void External_typing_receives_only_windows_environment()
    {
        string[] names = ["XMCP_TOKEN_CODEX", "LEGACY_BRIDGE_TOKEN", "XMCP_AUTOCAD_BRIDGE_TOKEN", "OTHER_SECRET"];
        var before = names.ToDictionary(key => key, key => Environment.GetEnvironmentVariable(key));
        try
        {
            foreach (var key in names) Environment.SetEnvironmentVariable(key, "test-value");
            var start = TypingApp.StartInfo(Path.GetFullPath("X-Typing.exe"));
            foreach (var key in names) Assert.False(start.Environment.ContainsKey(key));
            if (OperatingSystem.IsWindows()) Assert.True(start.Environment.ContainsKey("SystemRoot"));
        }
        finally
        {
            foreach (var (key, value) in before) Environment.SetEnvironmentVariable(key, value);
        }
    }

    [Fact]
    public Task Changed_typing_executable_requires_selection_again() => Host.Run(host =>
    {
        var path = Path.Combine(host.Folder, "X-Typing.exe");
        File.WriteAllText(path, "replacement");
        Assert.Null(TypingApp.Start(path, new string('0', 64)));
        Assert.False(TypingApp.ValidPath("X-Typing.exe"));
        Assert.False(TypingApp.ValidPath(path + ".cmd"));
        var start = TypingApp.StartInfo(path);
        Assert.False(start.UseShellExecute);
        Assert.False(start.Environment.ContainsKey("LM_API_TOKEN"));
        Assert.False(start.Environment.ContainsKey("XMCP_TOKEN"));
    });

    [Fact]
    public void Only_known_module_names_open_standalone()
    {
        Assert.Null(Program.ModuleOf(["--page", "launch"]));
        Assert.Null(Program.ModuleOf(["--module", "1"]));
        Assert.Null(Program.ModuleOf(["--module", "../chat"]));
        Assert.Null(Program.ModuleOf(["--module", "chat", "--page", "files"]));
        Assert.Equal(AppPage.Launch, Program.ModuleOf(["--module", "Launch"]));
        var start = Program.ModuleStart("dotnet.exe", AppPage.Studio);
        Assert.Equal("X-Enterprise.dll", Path.GetFileName(start.ArgumentList[0]));
        Assert.Equal(AppPage.Studio, Program.ModuleOf(start.ArgumentList.Skip(1).ToArray()));
    }
}
