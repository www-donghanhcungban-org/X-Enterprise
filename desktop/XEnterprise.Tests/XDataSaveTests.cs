using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.Win32.SafeHandles;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

// Lưu vào x-workspaces và hộp chọn trong kho khi có sự cố.
[Collection("ui")]
public sealed class XDataSaveTests
{
    static async Task Vault(Func<Host, XDataRoot, XDataRoot.Location, string, Task> test)
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory("xe-save-").FullName;
        string video = Path.Combine(temp, "Video");
        Directory.CreateDirectory(video);
        var store = new XDataRoot(Path.Combine(temp, "profile"));
        var root = store.Create(Path.Combine(temp, "x-workspaces"));
        try
        {
            await Host.Run(host => test(host, store, root, video),
                prepare: host => host.Studio.Folder = video, page: AppPage.Studio);
        }
        finally { Directory.Delete(temp, true); }
    }

    static void Click(Window window, string text)
    {
        Host.Listed(window);
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == text)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Host.Settle();
        Host.Listed(window);
    }

    [Fact]
    public Task A_file_open_for_writing_does_not_break_the_picker() => Vault(async (host, store, root, _) =>
    {
        string folder = Path.Combine(root.Path, "Exports");
        File.WriteAllText(Path.Combine(folder, "đang mở.txt"), "sổ");
        File.WriteAllText(Path.Combine(folder, "rảnh.txt"), "rảnh");
        using var editor = new FileStream(Path.Combine(folder, "đang mở.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        var picker = new XDataWindow(store) { Extensions = [".txt"] };
        var picking = picker.ShowDialog<XDataRoot.FileRef?>(host.Window);
        Host.Settle();
        Click(picker, "Exports   ›");
        Click(picker, "rảnh.txt");
        var selected = Assert.IsType<XDataRoot.FileRef>(await picking);
        Assert.Equal("rảnh"u8.ToArray(), store.Read(selected, 16));
        // Tệp đang được ghi vẫn chọn được, nhưng chưa đọc được cho tới khi chương trình kia đóng.
        var busy = store.SelectFile(selected.Parent, "đang mở.txt");
        Assert.Throws<IOException>(() => store.Read(busy, 16));
    });

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, byte[] data, uint length);

    [Fact]
    public Task A_half_written_copy_disappears_if_the_app_dies() => Vault((_, store, root, _) =>
    {
        var folder = store.SelectFolder(root, "Exports");
        bool pending = false;
        Action<Stream> write = output =>
        {
            output.Write([1, 2, 3]);
            // FILE_STANDARD_INFO: byte thứ 20 là DeletePending. Windows tự xóa khi handle đóng, kể cả lúc tiến trình bị tắt.
            var info = new byte[24];
            Assert.True(GetFileInformationByHandleEx(((FileStream)output).SafeFileHandle, 1, info, 24));
            pending = info[20] == 1;
        };
        typeof(XDataRoot).GetMethod("Publish", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(store, [folder, "bản.bin", write]);
        Assert.True(pending);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(root.Path, "Exports", "bản.bin")));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Closing_while_saving_asks_first() => Vault(async (host, store, root, video) =>
    {
        string made = Path.Combine(video, "bản.mp3");
        File.WriteAllText(made, "âm thanh");
        var studio = host.Model.Studio;
        var saving = studio.SaveToVaultAsync(store, store.SelectFolder(root, "Exports"), [made]);
        Assert.True(studio.IsSaving);
        Assert.True(studio.HasFooter);

        host.Window.Close();
        Assert.True(host.Window.IsVisible);
        Assert.Equal("Đang lưu vào x-workspaces, thoát lúc này thì bản lưu bị bỏ. Đóng lần nữa nếu vẫn muốn thoát.", host.Model.Toast);

        await saving;
        Host.Settle();
        Assert.False(studio.IsSaving);
        Assert.True(File.Exists(Path.Combine(root.Path, "Exports", "bản.mp3")));
    });

    [Fact]
    public Task A_video_is_saved_with_the_files_beside_it_or_not_at_all() => Vault(async (host, store, root, video) =>
    {
        var view = host.Window.GetVisualDescendants().OfType<StudioView>().Single();
        view.Vault = store;
        string[] group = ["phim.mp4", "phim.mp4.json", "phim.srt", "phim.jpg"];
        foreach (string name in group) File.WriteAllText(Path.Combine(video, name), name);
        File.WriteAllText(Path.Combine(video, "khác.srt"), "không liên quan");
        string exports = Path.Combine(root.Path, "Exports");
        string[] Saved() => [.. Directory.EnumerateFiles(exports).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)];
        async Task Save()
        {
            var saving = view.SaveOutputAsync(Path.Combine(video, "phim.mp4"));
            var picker = host.Window.OwnedWindows.OfType<XDataWindow>().Single();
            Click(picker, "Exports   ›");
            Click(picker, "Lưu tại đây");
            await saving;
        }

        File.WriteAllText(Path.Combine(exports, "phim.srt"), "có sẵn");
        await Save();
        Assert.Equal(["phim.srt"], Saved());
        Assert.Contains("phim.srt", host.Model.Studio.Failure, StringComparison.Ordinal);

        File.Delete(Path.Combine(exports, "phim.srt"));
        await Save();
        Assert.Equal(group.Order(StringComparer.Ordinal), Saved());
    });

    [Fact]
    public Task A_failure_part_way_removes_what_was_written() => Vault((_, store, root, video) =>
    {
        // Hai nguồn trùng tên: tệp thứ hai không đổi tên được, nên tệp thứ nhất cũng phải bỏ.
        string first = Path.Combine(video, "a.txt");
        string second = Path.Combine(Directory.CreateDirectory(Path.Combine(video, "khác")).FullName, "a.txt");
        File.WriteAllText(first, "một");
        File.WriteAllText(second, "hai");
        Assert.Throws<IOException>(() => store.Import(store.SelectFolder(root, "Exports"), [first, second]));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(root.Path, "Exports")));
        return Task.CompletedTask;
    });
}
