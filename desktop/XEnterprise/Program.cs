using System.Diagnostics;
using Avalonia;
using XEnterprise.Services;

namespace XEnterprise;

internal static class Program
{
    internal static AppPage? Module { get; private set; }
    internal static string DataFolder => Profile(Storage.DefaultFolder, Module);

    internal static string Profile(string root, AppPage? page) =>
        page is null ? root : Path.Combine(root, "modules", page.Value.ToString().ToLowerInvariant());

    internal static AppPage? ModuleOf(IReadOnlyList<string> args)
    {
        if (args is ["--module", var name])
            foreach (var page in Enum.GetValues<AppPage>())
                if (page.ToString().Equals(name, StringComparison.OrdinalIgnoreCase)) return page;
        return null;
    }

    internal static ProcessStartInfo ModuleStart(string executable, AppPage page)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "X-Enterprise.dll"));
        start.ArgumentList.Add("--module");
        start.ArgumentList.Add(page.ToString().ToLowerInvariant());
        return start;
    }

    [STAThread]
    public static void Main(string[] args)
    {
        if (OperatingSystem.IsWindows() && Mutex.TryOpenExisting("XEnterprise.Setup.6F1D0C52", out var setup))
        {
            setup.Dispose();
            return;
        }
        if (args is ["--x-data"])
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return;
        }
        if (Launch.Shortcut.Handle(args)) return;
        Module = ModuleOf(args);
        if (args is ["--module", ..] && Module is null) return;
        try
        {
            if (Services.SingleWindow.Hand(Services.SingleWindow.Name, PageOf(args))) return;
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            Services.SingleWindow.ReportDenied();
            return;
        }
        // Từ điển gõ nặng hơn 1 MB. Nạp trong lúc Avalonia khởi động để cửa sổ không phải chờ.
        _ = Task.Run(() => new XTyping.Bilingual().Choose("tooi"));
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Trang ghi sau --page, ví dụ X-Enterprise.exe --page launch. Rỗng khi không ghi.</summary>
    internal static string PageOf(IReadOnlyList<string> args) => args is ["--page", var page, ..] ? page : "";

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();
}
