using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Tests;

/// <summary>Ứng dụng khác giữ clipboard, hoặc đổi nó trong lúc ứng dụng này đang làm việc.</summary>
[Collection("ui")]
public class ClipboardTests
{
    /// <summary>Như Windows khi ứng dụng khác đang giữ clipboard: mọi lời gọi đều báo CLIPBRD_E_CANT_OPEN.</summary>
    public class HeldClipboard : DispatchProxy
    {
        public IClipboard Real = null!;
        public bool Held;
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            Held ? throw new COMException("OpenClipboard Failed", unchecked((int)0x800401D0)) : method!.Invoke(Real, args);
    }

    const string Busy = "Clipboard đang bận. Thử lại.";

    static async Task Run(AppPage page, Func<Host, string, HeldClipboard, Task> test)
    {
        string root = Directory.CreateTempSubdirectory("xe-files-").FullName;
        Directory.CreateDirectory(Path.Combine(root, "đích"));
        foreach (string name in new[] { "a.txt", "b.txt" }) File.WriteAllText(Path.Combine(root, name), name);
        try
        {
            await Host.Run(async host =>
            {
                var real = host.Window.Clipboard!;
                var held = DispatchProxy.Create<IClipboard, HeldClipboard>();
                ((HeldClipboard)(object)held).Real = real;
                SplitTests.Use(held);
                try { await test(host, root, (HeldClipboard)(object)held); }
                finally { SplitTests.Use(real); host.Model.Files.Dispose(); }
            }, page: page);
        }
        finally { Directory.Delete(root, true); }
    }

    static async Task Pick(Host host, string folder, string? name = null)
    {
        var files = host.Model.Files;
        await files.GoAsync(folder);
        await Host.Until(() => !files.Current.IsLoading);
        var list = host.Find<ListBox>("List");
        list.Focus();
        if (name is null) return;
        list.SelectedItem = files.Current.Items.Single(item => item.Name == name);
        await Host.Until(() => files.Current.Selected is [var one] && one.Name == name);
    }

    [Theory]
    [InlineData(Key.X, RawInputModifiers.Control)]
    [InlineData(Key.C, RawInputModifiers.Control)]
    [InlineData(Key.C, RawInputModifiers.Control | RawInputModifiers.Shift)]
    public Task Nothing_is_called_copied_when_the_clipboard_refused(Key key, RawInputModifiers modifiers) => Run(AppPage.Files, async (host, root, clipboard) =>
    {
        await Pick(host, root, "b.txt");
        clipboard.Held = true;
        host.Press(key, modifiers);
        await Host.Until(() => host.Model.HasToast);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Host.Settle();
        Assert.Equal(Busy, host.Model.Toast);
    });

    /// <summary>Clipboard cắt đuôi tên như Windows, nên “b.txt.” mà lọt vào đó thì lần dán chuyển nhầm “b.txt” nằm cạnh.</summary>
    [Theory]
    [InlineData(Key.X, ".")]
    [InlineData(Key.C, ".")]
    [InlineData(Key.X, " ")]
    public Task A_name_windows_would_shorten_never_reaches_the_clipboard(Key key, string tail) => Run(AppPage.Files, async (host, root, clipboard) =>
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Chỉ Windows cắt đuôi tên");
        string raw = @"\\?\" + Path.Combine(root, "b.txt" + tail);
        File.WriteAllText(raw, "đang chọn");
        try
        {
            await Pick(host, root, "b.txt" + tail);
            host.Press(key, RawInputModifiers.Control);
            await Host.Until(() => host.Model.HasToast);
            Assert.Contains("dấu chấm hoặc dấu cách", host.Model.Toast, StringComparison.Ordinal);
            Assert.Empty(await clipboard.Real.GetDataFormatsAsync());
            await Pick(host, Path.Combine(root, "đích"));
            host.Press(Key.V, RawInputModifiers.Control);
            await Host.Until(() => host.Model.Toast == "Clipboard chưa có tệp nào.");
            Assert.Empty(host.Files.Transfers);
        }
        finally { File.Delete(raw); }
    });

    [Fact]
    public Task A_file_that_just_vanished_is_not_called_cut() => Run(AppPage.Files, async (host, root, clipboard) =>
    {
        await Pick(host, root, "b.txt");
        File.Delete(Path.Combine(root, "b.txt"));
        host.Press(Key.X, RawInputModifiers.Control);
        await Host.Until(() => host.Model.HasToast);
        Assert.StartsWith("Không còn thấy “b.txt”", host.Model.Toast, StringComparison.Ordinal);
        Assert.Empty(await clipboard.Real.GetDataFormatsAsync());
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Pasting_a_cut_file_clears_only_its_own_clipboard(bool copiedMeanwhile) => Run(AppPage.Files, async (host, root, clipboard) =>
    {
        await Pick(host, root, "a.txt");
        host.Press(Key.X, RawInputModifiers.Control);
        await Host.Until(() => host.Model.Toast?.StartsWith("Đã cắt", StringComparison.Ordinal) == true);
        await Pick(host, Path.Combine(root, "đích"));
        var gate = new TaskCompletionSource();
        (host.Files.ReallyMoves, host.Files.BeforeShell) = (true, () => gate.Task);
        host.Press(Key.V, RawInputModifiers.Control);
        await Host.Until(() => host.Files.Transfers.Count == 1);
        if (copiedMeanwhile) await clipboard.Real.SetTextAsync("vừa sao chép");
        gate.SetResult();
        await Host.Until(() => host.Model.Toast?.StartsWith("Đã chuyển", StringComparison.Ordinal) == true);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Host.Settle();
        Assert.Equal(copiedMeanwhile ? "vừa sao chép" : null, await clipboard.Real.TryGetTextAsync());
        Assert.Equal(copiedMeanwhile, (await clipboard.Real.GetDataFormatsAsync()).Count > 0);
    });

    /// <summary>Hàm nhận phím là “async void”, nên lỗi thoát ra khỏi đó làm sập cả ứng dụng.</summary>
    [Theory]
    [InlineData("TitleBox")]
    [InlineData("AddPictures")]
    public Task A_held_clipboard_does_not_close_the_app_while_writing_a_lesson(string from) => Run(AppPage.Studio, async (host, _, clipboard) =>
    {
        await Host.Until(() => host.Model.Studio.IsReady);
        host.Model.Studio.Show(StudioSection.Video);
        host.Model.Studio.NewLesson();
        Host.Settle();
        host.Find<Control>(from).Focus();
        clipboard.Held = true;
        host.Press(Key.V, RawInputModifiers.Control);
        await Host.Until(() => host.Model.Toast == Busy);
    });
}
