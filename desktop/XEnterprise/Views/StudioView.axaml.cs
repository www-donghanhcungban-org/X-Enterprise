using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

public sealed partial class StudioView : UserControl
{
    static readonly string[] Sounds = ["*.wav", "*.mp3", "*.m4a", "*.flac", "*.ogg", "*.mp4"];

    public StudioView()
    {
        InitializeComponent();
        ScriptBox.AddHandler(KeyDownEvent, OnScriptKey, RoutingStrategies.Tunnel);
    }

    StudioViewModel? Model => DataContext as StudioViewModel;

    public void FocusFirst() => Dispatcher.UIThread.Post(() => { if (Model is { IsRead: true }) ScriptBox.Focus(); });

    void OnScriptKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.Control || Model is null) return;
        e.Handled = true;
        if (Model.ReadCommand.CanExecute(null)) Model.ReadCommand.Execute(null);
    }

    async Task<string?> PickAsync(string title, FilePickerFileType? type)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } provider) return null;
        var found = await provider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = type is null ? null : [type] });
        return found.Count == 1 ? found[0].TryGetLocalPath() : null;
    }

    async void OnPickMusic(object? sender, RoutedEventArgs e)
    {
        if (await PickAsync("Chọn nhạc nền", new FilePickerFileType("Âm thanh") { Patterns = Sounds }) is { } path && Model is not null) Model.Music = path;
    }

    async void OnPickSample(object? sender, RoutedEventArgs e)
    {
        if (await PickAsync("Chọn mẫu giọng", new FilePickerFileType("Âm thanh") { Patterns = Sounds }) is { } path && Model is not null) Model.Sample = path;
    }

    async void OnPickConsent(object? sender, RoutedEventArgs e)
    {
        if (await PickAsync("Chọn tệp đồng ý của chủ giọng", null) is { } path && Model is not null) Model.Consent = path;
    }

    static WordInfo? WordOf(object? sender) => (sender as Control)?.DataContext as WordInfo;
    void OnHearWordClick(object? sender, RoutedEventArgs e) { if (WordOf(sender) is { } word) Model?.HearCommand.Execute(word); }
    void OnDropWordClick(object? sender, RoutedEventArgs e) { if (WordOf(sender) is { } word) Model?.DropWordCommand.Execute(word); }
    void OnEditWordClick(object? sender, RoutedEventArgs e)
    {
        if (WordOf(sender) is not { } word || Model is null) return;
        Model.EditWord(word);
        SayBox.Focus();
        SayBox.SelectAll();
    }

    static VoiceInfo? VoiceOf(object? sender) => (sender as Control)?.DataContext as VoiceInfo;
    void OnTryClick(object? sender, RoutedEventArgs e) { if (VoiceOf(sender) is { } voice) Model?.TryVoiceCommand.Execute(voice); }
    void OnForgetClick(object? sender, RoutedEventArgs e) { if (VoiceOf(sender) is { } voice) Model?.ForgetCommand.Execute(voice); }
}
