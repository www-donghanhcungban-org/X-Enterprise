using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

// Cài đặt › Xuất danh sách dự án vào x-workspaces.
[Collection("ui")]
public sealed class XDataExportTests
{
    static void Click(Window window, string text)
    {
        Host.Listed(window);
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == text)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Host.Settle();
        Host.Listed(window);
    }

    [Fact]
    public async Task The_export_uses_the_name_typed_in_the_box()
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory("xe-export-vault-").FullName;
        var store = new XDataRoot(Path.Combine(temp, "profile"));
        string exports = Path.Combine(store.Create(Path.Combine(temp, "x-workspaces")).Path, "Exports");
        try
        {
            await Host.Run(async host =>
            {
                host.Model.IsSettingsOpen = true;
                Host.Settle();
                var view = host.Find<SettingsView>("SettingsLayer");
                view.Vault = store;

                var saving = view.ExportAsync();
                var picker = host.Window.OwnedWindows.OfType<XDataWindow>().Single();
                Click(picker, "Exports   ›");
                picker.GetVisualDescendants().OfType<TextBox>().Single().Text = "Danh sách tháng 1";
                Click(picker, "Lưu tại đây");
                await saving;

                Assert.Equal("Danh sách tháng 1.json", Path.GetFileName(Assert.Single(Directory.EnumerateFiles(exports))));
                Assert.Equal("Đã lưu Danh sách tháng 1.json trong x-workspaces. Tệp chứa cả nội dung lệnh.", host.Model.Toast);
            });
        }
        finally { Directory.Delete(temp, true); }
    }
}
