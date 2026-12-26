using Avalonia;

namespace XEnterprise;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (OperatingSystem.IsWindows() && Mutex.TryOpenExisting("XEnterprise.Setup.6F1D0C52", out var setup))
        {
            setup.Dispose();
            return;
        }
        if (Launch.Shortcut.Handle(args)) return;
        if (Services.SingleWindow.Hand(Services.SingleWindow.Name, PageOf(args))) return;
        // Từ điển gõ nặng hơn 1 MB. Nạp trong lúc Avalonia khởi động để cửa sổ không phải chờ.
        _ = Task.Run(() => new XTyping.Bilingual().Choose("tooi"));
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Trang ghi sau --page, ví dụ X-Explorer.exe --page launch. Rỗng khi không ghi.</summary>
    internal static string PageOf(IReadOnlyList<string> args) => args is ["--page", var page, ..] ? page : "";

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();
}
