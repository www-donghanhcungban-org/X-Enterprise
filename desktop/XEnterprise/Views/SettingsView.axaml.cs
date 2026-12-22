using Avalonia.Controls;
using Avalonia.Input;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

public sealed partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();
    public void FocusFirst() => Close.Focus();
    void OnScrim(object? sender, PointerPressedEventArgs e) => (DataContext as MainViewModel)?.Escape();
}
