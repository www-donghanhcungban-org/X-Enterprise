using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using XEnterprise.Launch;
using XEnterprise.Services;
using XEnterprise.Typing;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { Args: ["--x-data"] } preview)
            preview.MainWindow = new XDataWindow();
        else if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var client = new LmStudioClient(Program.Module is null or AppPage.Chat
                ? Environment.GetEnvironmentVariable("LM_API_TOKEN") : null);
            var model = Compose(client, new Storage(Program.DataFolder) { KeyFolder = Storage.DefaultFolder }, new SystemTyping(), VaultBrowser.Create(), new LocalStudio(),
                new ProjectBook(ProjectBook.DefaultFolder), new SystemLauncher(), Program.Module);
            if (Program.Module is null) model.ShowPage(Program.PageOf(desktop.Args ?? []));
            var window = new MainWindow { DataContext = model };
            desktop.MainWindow = window;
            var closing = new CancellationTokenSource();
            if (Program.Module is null && model.Options.AutoUpdate) _ = model.Options.Updates.UpdateAsync();
            window.Closing += (_, e) =>
            {
                if (e.CloseReason == Avalonia.Controls.WindowCloseReason.OSShutdown) model.Options.Updates.Cancel();
            };
            _ = SingleWindow.ListenAsync(SingleWindow.Name, page => { model.ShowPage(page); SingleWindow.Raise(window); }, closing.Token);
            window.Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => SingleWindow.Opened(SingleWindow.Name), Avalonia.Threading.DispatcherPriority.Background);
            desktop.Exit += (_, _) =>
            {
                closing.Cancel();
                model.Shutdown();
                client.Dispose();
                model.Options.Updates.InstallOnExit();
            };
        }
        base.OnFrameworkInitializationCompleted();
    }

    internal MainViewModel Compose(IChatClient client, Storage storage, ISystemTyping system, IFiles files, IStudio studio,
        ProjectBook projects, ILauncher launcher, AppPage? module = null)
    {
        VaultPick.Sweep(VaultPick.StagingOf(storage.Folder));
        var settings = storage.LoadSettings();
        var typing = new TypingService(settings, system);
        TelexInput.Service = typing;
        var model = new MainViewModel(client, storage, settings, typing, files, studio, projects, launcher, module);
        Use(settings.Theme);
        model.Options.ThemeChanged += Use;
        return model;
    }

    void Use(ThemeChoice theme) => RequestedThemeVariant = theme switch
    {
        ThemeChoice.Light => ThemeVariant.Light,
        ThemeChoice.System => ThemeVariant.Default,
        _ => ThemeVariant.Dark,
    };
}
