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
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var client = new LmStudioClient(Environment.GetEnvironmentVariable("LM_API_TOKEN"));
            var model = Compose(client, new Storage(Storage.DefaultFolder), new SystemTyping(), new LocalFiles(), new LocalStudio(),
                new ProjectBook(ProjectBook.DefaultFolder), new SystemLauncher());
            desktop.MainWindow = new MainWindow { DataContext = model };
            desktop.Exit += (_, _) => { model.Shutdown(); client.Dispose(); };
        }
        base.OnFrameworkInitializationCompleted();
    }

    internal MainViewModel Compose(IChatClient client, Storage storage, ISystemTyping system, IFiles files, IStudio studio,
        ProjectBook projects, ILauncher launcher)
    {
        var settings = storage.LoadSettings();
        var typing = new TypingService(settings, system);
        TelexInput.Service = typing;
        var model = new MainViewModel(client, storage, settings, typing, files, studio, projects, launcher);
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
