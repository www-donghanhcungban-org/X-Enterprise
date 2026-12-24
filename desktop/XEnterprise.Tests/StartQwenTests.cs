using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using XEnterprise.Launch;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Tests;

[Collection("ui")]
public class StartQwenTests
{
    const string Start = "Khởi động Qwen 9B", Starting = "Đang khởi động Qwen 9B…", Stopped = "Chưa kết nối được LM Studio.";
    const string Memory = "Thiếu bộ nhớ an toàn. RAM trống 1024 MiB, VRAM trống 512 MiB.";

    static LocalTool Tool(params string[] missing) => new(LocalTools.Qwen, "Công cụ trên máy", "Qwen", "", "pwsh", [], "") { Missing = missing };

    internal static void Offline(Host host)
    {
        host.Chat.Problem = Stopped;
        host.Launcher.Local.Add(Tool());
        host.Launcher.Gate = new();
    }

    static Button[] Buttons(Host host, string text) => [.. host.Window.GetVisualDescendants().OfType<Button>()
        .Where(button => button.IsEffectivelyVisible && button.Content as string == text)];

    static bool Shows(Host host, string text) => host.Window.GetVisualDescendants().OfType<TextBlock>()
        .Any(block => block.IsEffectivelyVisible && block.Text?.Contains(text, StringComparison.Ordinal) == true);

    static async Task Ask(Host host)
    {
        await Host.Until(() => host.Model.IsOnline);
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        host.Chat.Say("A");
        host.Chat.End();
        await Host.Until(() => !host.Model.Current.IsBusy);
    }

    // ---- Khi nào có nút ----

    [Theory]
    [InlineData("chưa chạy", true)]
    [InlineData("chưa có model", true)]
    [InlineData("viết localhost", true)]
    [InlineData("đã nối", false)]
    [InlineData("sai mã truy cập", false)]
    [InlineData("thiếu tệp", false)]
    [InlineData("không có trên máy", false)]
    [InlineData("địa chỉ khác", false)]
    public Task The_button_is_there_only_when_it_can_help(string how, bool there) => Host.Run(async host =>
    {
        switch (how)
        {
            case "chưa có model": host.Chat.Problem = null; host.Chat.Models.Clear(); break;
            case "viết localhost": host.Model.Options.Server = "localhost:1234"; break;
            case "đã nối": host.Chat.Problem = null; break;
            case "sai mã truy cập": host.Chat.Unreachable = false; break;
            case "thiếu tệp": host.Launcher.Local[0] = Tool("lmstudio-9b.enabled"); break;
            case "không có trên máy": host.Launcher.Local.Clear(); break;
            case "địa chỉ khác": host.Model.Options.Server = "http://127.0.0.1:4321"; break;
        }
        await host.Model.RefreshModelsAsync();
        Host.Settle();
        Assert.Equal(there ? 1 : 0, Buttons(host, Start).Length);
        host.Type("/khoidong");
        Assert.Equal(there, host.Model.Slash.Any(command => command.Name == "/khoidong"));
    }, prepare: Offline);

    [Fact]
    public Task It_is_also_above_the_composer_and_in_the_model_menu() => Host.Run(async host =>
    {
        host.Launcher.Local.Add(Tool());
        await Ask(host);
        host.Chat.Problem = Stopped;
        await host.Model.RefreshModelsAsync();
        Host.Settle();
        Assert.Single(Buttons(host, Start));
        host.Model.IsModelMenuOpen = true;
        Host.Settle();
        Assert.Equal(2, Buttons(host, Start).Length);
    });

    [Fact]
    public Task A_running_server_with_nothing_loaded_still_offers_it_in_the_model_menu() => Host.Run(async host =>
    {
        host.Chat.Problem = null;
        for (int i = 0; i < host.Chat.Models.Count; i++) host.Chat.Models[i] = host.Chat.Models[i] with { Loaded = false };
        await host.Model.RefreshModelsAsync();
        Host.Settle();
        Assert.Empty(Buttons(host, Start));
        host.Model.IsModelMenuOpen = true;
        Host.Settle();
        host.Click(Assert.Single(Buttons(host, Start)));
        Assert.Equal(1, host.Launcher.Starts);
        host.Launcher.Gate!.SetResult();
    }, prepare: Offline);

    // ---- Trong lúc chạy ----

    [Fact]
    public Task Pressing_twice_starts_once_and_the_button_says_so() => Host.Run(async host =>
    {
        host.Click(Assert.Single(Buttons(host, Start)));
        var button = Assert.Single(Buttons(host, Starting));
        Assert.False(button.IsEffectivelyEnabled);
        host.Click(button);
        await host.Model.StartQwenAsync();
        Assert.Equal(1, host.Launcher.Starts);
        Assert.Contains("Đang khởi động", host.Find<TextBlock>("SendProblem").Text);
        Assert.Empty(Buttons(host, "Thử lại"));
        // Chờ vài phút thì soạn sẵn câu hỏi được luôn.
        Assert.True(host.Composer.IsFocused);
        host.Launcher.Gate!.SetResult();
        await Host.Until(() => !host.Model.IsStarting);
    }, prepare: Offline);

    [Fact]
    public Task The_server_answering_early_does_not_let_a_question_load_a_second_model() => Host.Run(async host =>
    {
        host.Click(Assert.Single(Buttons(host, Start)));
        // AI.ps1 mở máy chủ trước, nạp model sau.
        host.Chat.Problem = null;
        await host.Model.RefreshModelsAsync();
        Host.Settle();
        Assert.False(host.Model.IsOnline);
        Assert.Single(Buttons(host, Starting));
        host.Launcher.Gate!.SetResult();
        await Host.Until(() => host.Model.IsOnline);
    }, prepare: Offline);

    [Fact]
    public Task Another_address_can_still_be_used_while_it_starts() => Host.Run(async host =>
    {
        host.Click(Assert.Single(Buttons(host, Start)));
        host.Chat.Problem = null;
        host.Model.Options.Server = "http://127.0.0.1:4321";
        await host.Model.RefreshModelsAsync();
        Assert.True(host.Model.IsOnline);
        host.Launcher.Gate!.SetResult();
        await Host.Until(() => !host.Model.IsStarting);
    }, prepare: Offline);

    [Fact]
    public Task Coming_back_from_another_address_does_not_keep_its_models() => Host.Run(async host =>
    {
        host.Click(Assert.Single(Buttons(host, Start)));
        host.Chat.Problem = null;
        host.Model.Options.Server = "http://127.0.0.1:4321";
        await Host.Until(() => host.Model.IsOnline);
        // Địa chỉ kia trả lời chậm hơn lúc đổi về thì câu trả lời của nó cũng bị bỏ.
        var slow = host.Chat.Gate = new();
        var late = host.Model.RefreshModelsAsync();
        host.Model.Options.Server = LmStudioClient.DefaultServer;
        slow.SetResult();
        await late;
        host.Type("mootj");
        host.Press(Key.Enter);
        Assert.False(host.Model.IsOnline);
        Assert.Null(host.Model.Model);
        Assert.Empty(host.Chat.Requests);
        host.Launcher.Gate!.SetResult();
        await Host.Until(() => host.Model.IsOnline);
    }, prepare: Offline);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task It_is_starting_until_the_model_list_has_answered(bool addressChanged) => Host.Run(async host =>
    {
        host.Click(Assert.Single(Buttons(host, Start)));
        host.Chat.Problem = null;
        host.Chat.Gate = new();
        host.Launcher.Gate!.SetResult();
        for (int i = 0; i < 10; i++) { await Task.Delay(10); Host.Settle(); }
        if (addressChanged)
        {
            host.Model.Options.Server = "http://127.0.0.1:4321";
            host.Model.Options.Server = LmStudioClient.DefaultServer;
            Host.Settle();
        }
        Assert.Empty(Buttons(host, Start));
        Assert.False(Assert.Single(Buttons(host, Starting)).IsEffectivelyEnabled);
        host.Chat.Gate.SetResult();
        await Host.Until(() => !host.Model.IsStarting);
        Assert.True(host.Model.IsOnline);
        Assert.Equal(1, host.Launcher.Starts);
    }, prepare: Offline);

    // ---- Khi xong ----

    [Fact]
    public Task When_done_it_connects_and_picks_the_model_that_was_loaded() => Host.Run(async host =>
    {
        // Lần trước đang dùng model khác. Người dùng vừa đòi Qwen 9B thì phải dùng Qwen 9B.
        host.Click(Assert.Single(Buttons(host, Start)));
        host.Chat.Problem = null;
        host.Chat.Models[0] = new(LocalTools.QwenModel, "Qwen3.5 9B", "9B", true);
        host.Launcher.Gate!.SetResult();
        await Host.Until(() => host.Model.IsOnline);
        Assert.Equal(LocalTools.QwenModel, host.Model.Model!.Id);
        Assert.Equal(LocalTools.QwenModel, new Storage(host.Folder).LoadSettings().ModelId);
        Assert.Empty(Buttons(host, Start));
        // Sau đó chọn model khác thì lựa chọn mới được giữ.
        host.Model.PickModel(host.Model.Models[1]);
        await host.Model.RefreshModelsAsync();
        Assert.Equal("gemma-b", host.Model.Model!.Id);
    }, prepare: host =>
    {
        Offline(host);
        new Storage(host.Folder).Save(new Settings { Model = "Gemma 4 26B A4B", ModelId = "gemma-b" });
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_failure_stays_in_the_words_of_the_script_until_the_next_try(bool serverIsUp) => Host.Run(async host =>
    {
        host.Launcher.Problem = Memory;
        host.Click(Assert.Single(Buttons(host, Start)));
        // Thiếu bộ nhớ thì máy chủ đã mở rồi: ứng dụng nối được, nhưng lý do vẫn phải còn.
        if (serverIsUp) host.Chat.Problem = null;
        host.Launcher.Gate!.SetResult();
        await Host.Until(() => !host.Model.IsStarting && host.Model.IsOnline == serverIsUp);
        await host.Model.RefreshModelsAsync();
        Host.Settle();
        Assert.True(Shows(host, Memory));
        host.Launcher.Problem = null;
        host.Launcher.Gate = new();
        host.Click(Assert.Single(Buttons(host, Start)));
        Assert.False(Shows(host, Memory));
        Assert.Null(host.Model.Model);
        Assert.Equal(2, host.Launcher.Starts);
        host.Launcher.Gate.SetResult();
        await Host.Until(() => !host.Model.IsStarting);
    }, prepare: Offline);

    [Fact]
    public Task A_failure_ends_when_the_model_was_loaded_another_way() => Host.Run(async host =>
    {
        // START AI đang chạy ở cửa sổ khác. Bấm lại sau khi nó xong thì model đang chạy tốt bị gỡ ra nạp lại.
        const string busy = "Đang đổi chế độ. Hãy đợi.";
        host.Launcher.Problem = busy;
        host.Click(Assert.Single(Buttons(host, Start)));
        host.Launcher.Gate!.SetResult();
        await Host.Until(() => !host.Model.IsStarting);
        Assert.True(Shows(host, busy));
        host.Chat.Problem = null;
        host.Chat.Models[0] = new(LocalTools.QwenModel, "Qwen3.5 9B", "9B", true);
        await host.Model.RefreshModelsAsync();
        Host.Settle();
        Assert.False(Shows(host, busy));
        Assert.Empty(Buttons(host, Start));
        Assert.Equal(LocalTools.QwenModel, host.Model.Model!.Id);
    }, prepare: host =>
    {
        Offline(host);
        new Storage(host.Folder).Save(new Settings { Model = "Gemma 4 26B A4B", ModelId = "gemma-b" });
    });

    [Fact]
    public Task Sending_to_another_model_after_a_failure_keeps_that_model() => Host.Run(async host =>
    {
        host.Launcher.Problem = Memory;
        host.Click(Assert.Single(Buttons(host, Start)));
        host.Chat.Problem = null;
        host.Launcher.Gate!.SetResult();
        await Ask(host);
        host.Chat.Models.Add(new(LocalTools.QwenModel, "Qwen3.5 9B", "9B", true));
        await host.Model.RefreshModelsAsync();
        Assert.Equal("qwen-a", host.Model.Model!.Id);
    }, prepare: Offline);

    [Fact]
    public Task Regenerating_with_another_model_after_a_failure_keeps_that_model() => Host.Run(async host =>
    {
        host.Chat.Problem = null;
        await host.Model.RefreshModelsAsync();
        await Ask(host);
        host.Chat.Problem = Stopped;
        await host.Model.RefreshModelsAsync();
        host.Launcher.Problem = Memory;
        var starting = host.Model.StartQwenAsync();
        host.Chat.Problem = null;
        host.Launcher.Gate!.SetResult();
        await starting;
        var again = host.Model.RegenerateAsync();
        host.Chat.End();
        await again;
        Assert.False(host.Model.HasGuide);
        host.Chat.Models.Add(new(LocalTools.QwenModel, "Qwen3.5 9B", "9B", true));
        await host.Model.RefreshModelsAsync();
        Assert.Equal("qwen-a", host.Model.Model!.Id);
    }, prepare: Offline);

    [Fact]
    public Task A_failure_is_told_on_other_pages_and_ends_when_a_question_is_sent() => Host.Run(async host =>
    {
        host.Launcher.Problem = Memory;
        host.Click(Assert.Single(Buttons(host, Start)));
        host.Model.ShowPage(AppPage.Files);
        host.Chat.Problem = null;
        host.Launcher.Gate!.SetResult();
        await Host.Until(() => host.Model.HasToast);
        Assert.Equal("Chưa khởi động được Qwen 9B. " + Memory, host.Model.Toast);
        host.Model.RunToast();
        Assert.True(host.Model.IsChat);
        await Host.Until(() => host.Model.IsOnline);
        host.Type("mootj");
        host.Press(Key.Enter);
        await Host.Until(() => host.Chat.Requests.Count == 1);
        Assert.False(Shows(host, Memory));
    }, prepare: Offline);

    [Fact]
    public Task The_command_starts_it_too() => Host.Run(async host =>
    {
        host.Type("/khoidong");
        Assert.Equal("/khoidong", host.Model.Slash[0].Name);
        host.Press(Key.Enter);
        Assert.Equal(1, host.Launcher.Starts);
        host.Launcher.Gate!.SetResult();
        await Host.Until(() => !host.Model.IsStarting);
    }, prepare: Offline);

    [Theory]
    [InlineData(560, ThemeChoice.Dark)]
    [InlineData(560, ThemeChoice.Light)]
    [InlineData(1180, ThemeChoice.Dark)]
    [InlineData(1180, ThemeChoice.Light)]
    public Task Every_state_fits_the_window(int width, ThemeChoice theme) => Host.Run(async host =>
    {
        string name = "qwen-" + width + "-" + theme + "-";
        host.Model.Options.ThemeIndex = (int)theme;
        await Go("trong");
        host.Launcher.Problem = null;
        host.Launcher.Gate = null;
        host.Chat.Problem = null;
        await host.Model.StartQwenAsync();
        await Ask(host);
        await Go("hoi-thoai");

        async Task Go(string place)
        {
            host.Chat.Problem = Stopped;
            await host.Model.RefreshModelsAsync();
            Look("1-chua-chay");
            host.Model.IsModelMenuOpen = true;
            Look("2-bang-model");
            host.Launcher.Gate = new();
            host.Launcher.Problem = Memory;
            host.Click(Buttons(host, Start)[^1]);
            Look("3-dang-chay");
            host.Launcher.Gate.SetResult();
            await Host.Until(() => !host.Model.IsStarting);
            Look("4-loi");
            host.Chat.Problem = null;
            await host.Model.RefreshModelsAsync();
            Look("5-loi-da-noi");
            var models = host.Chat.Models.ToArray();
            host.Chat.Models.Clear();
            await host.Model.RefreshModelsAsync();
            Look("6-chua-co-model");
            host.Chat.Models.AddRange(models);

            void Look(string state)
            {
                Host.Settle();
                foreach (var button in Buttons(host, host.Model.IsStarting ? Starting : Start))
                {
                    double left = button.TranslatePoint(default, TopLevel.GetTopLevel(button)!)!.Value.X;
                    Assert.True(left >= 0 && left + button.Bounds.Width <= width && button.Bounds.Width >= button.DesiredSize.Width - button.Margin.Left - button.Margin.Right - 0.5, state);
                }
                host.Shot(name + place + "-" + state);
            }
        }
    }, width: width, height: 700, prepare: Offline);

    // ---- Chạy tập lệnh thật bằng PowerShell, với một AI.ps1 giả trong thư mục tạm ----

    static readonly string? Pwsh = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Where(Path.IsPathFullyQualified)
        .Select(folder => Path.Combine(folder, OperatingSystem.IsWindows() ? "pwsh.exe" : "pwsh")).FirstOrDefault(File.Exists);

    static async Task Script(string text, Func<LocalTool, string, Task> test)
    {
        Assert.SkipUnless(Pwsh is not null, "Máy chưa có PowerShell 7");
        // Dấu nháy trong đường dẫn không được cắt đôi lệnh.
        string folder = Directory.CreateTempSubdirectory("xe-qwen'").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "AI.ps1"), "param([ValidateSet('Max')][string]$Mode,[switch]$Interactive)\nSet-Location ([IO.Path]::GetTempPath())\n" + text);
            await test(Tool() with { Program = Pwsh!, Folder = folder }, folder);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public Task The_script_runs_in_max_mode_without_waiting_for_a_key() => Script(
        "\"$Mode $Interactive\" | Set-Content \"$PSScriptRoot/da-chay.txt\"", async (tool, folder) =>
    {
        await new SystemLauncher().StartQwenAsync(tool);
        Assert.Equal("Max False", File.ReadAllText(Path.Combine(folder, "da-chay.txt")).Trim());
    });

    [Fact]
    public Task The_last_line_of_a_failed_script_is_the_reason_without_colour_codes() => Script(
        "Write-Host 'GPU preferences: Max.'\n[Console]::Error.WriteLine('chi tiết của node')\nWrite-Host \"$([char]27)[31mĐang đổi chế độ. Hãy đợi.$([char]27)[0m\" -ForegroundColor Red\nexit 1", async (tool, _) =>
        Assert.Equal("Đang đổi chế độ. Hãy đợi.", (await Assert.ThrowsAsync<LaunchProblem>(() => new SystemLauncher().StartQwenAsync(tool))).Message));

    [Fact]
    public Task A_missing_command_is_named() => Script(
        "$ErrorActionPreference='Stop'\ntry { xe-khong-co load 1 | Out-Null } catch { Write-Host $_ -ForegroundColor Red; exit 1 }", async (tool, _) =>
        Assert.Equal("Máy chưa có xe-khong-co.", (await Assert.ThrowsAsync<LaunchProblem>(() => new SystemLauncher().StartQwenAsync(tool))).Message));

    [Fact]
    public Task An_error_while_cleaning_up_is_the_reason_too() => Script(
        "$ErrorActionPreference='Stop'\ntry { Write-Host 'GPU preferences: Max.'; throw 'Nạp model thất bại.' } catch { throw 'Không trả lại được thiết lập GPU.' }", async (tool, _) =>
        Assert.Equal("Không trả lại được thiết lập GPU.", (await Assert.ThrowsAsync<LaunchProblem>(() => new SystemLauncher().StartQwenAsync(tool))).Message));

    [Fact]
    public Task A_script_that_cannot_be_read_is_an_error_too() => Script("if(", async (tool, _) =>
        Assert.NotEmpty((await Assert.ThrowsAsync<LaunchProblem>(() => new SystemLauncher().StartQwenAsync(tool))).Message));

    [Fact]
    public Task A_child_holding_the_output_neither_hangs_the_button_nor_hides_the_reason() => Script(
        (OperatingSystem.IsWindows() ? "cmd /c 'start /b cmd /c \"ping -n 12 127.0.0.1 >nul\"'" : "sh -c 'sleep 12 &'") + "\nWrite-Host 'Nạp model thất bại.'\nexit 1", async (tool, _) =>
    {
        var watch = Stopwatch.StartNew();
        var problem = await Assert.ThrowsAsync<LaunchProblem>(() => new SystemLauncher().StartQwenAsync(tool));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
        Assert.Equal("Nạp model thất bại.", problem.Message);
    });

    [Fact]
    public async Task A_missing_powershell_is_told()
    {
        string folder = Path.Combine(Path.GetTempPath(), "xe-khong-co");
        var problem = await Assert.ThrowsAsync<LaunchProblem>(() => new SystemLauncher().StartQwenAsync(Tool() with { Program = Path.Combine(folder, "pwsh.exe"), Folder = folder }));
        Assert.StartsWith("Chưa chạy được PowerShell 7.", problem.Message, StringComparison.Ordinal);
    }
}
