using Avalonia;

namespace XEnterprise;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (Launch.Shortcut.Handle(args)) return;
        // Từ điển gõ nặng hơn 1 MB. Nạp trong lúc Avalonia khởi động để cửa sổ không phải chờ.
        _ = Task.Run(() => new XTyping.Bilingual().Choose("tooi"));
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();
}
