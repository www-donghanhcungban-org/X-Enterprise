using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

/// <summary>
/// Cửa sổ Windows thật, để thử điều mà bản không màn hình làm khác: menu là cửa sổ riêng, và ai nhận bàn phím khi nó đóng.
/// Chỉ chạy khi đặt XE_REAL_WINDOW=1. Phím và chuột gửi thẳng vào cửa sổ của bài, không động tới của người dùng.
/// </summary>
public class RealWindowTests(ITestOutputHelper output)
{
    [DllImport("user32")] static extern nint GetFocus();
    [DllImport("user32")] static extern bool PostMessageW(nint window, uint message, nint wide, nint lengthy);
    const int Enter = 0x0D, Escape = 0x1B, Delete = 0x2E, F2 = 0x71;

    static async Task Beat() { for (int i = 0; i < 3; i++) await Task.Delay(60); }

    static async Task Key(int code)
    {
        PostMessageW(GetFocus(), 0x100, code, 1);
        PostMessageW(GetFocus(), 0x101, code, unchecked((nint)0xC0000001));
        await Beat();
    }

    static async Task Text(string text)
    {
        foreach (char c in text) PostMessageW(GetFocus(), 0x102, c, 1);
        await Beat();
    }

    static async Task Mouse(Control target, bool right = false)
    {
        var top = TopLevel.GetTopLevel(target)!;
        var at = target.TranslatePoint(new Point(40, target.Bounds.Height / 2), top)!.Value * top.RenderScaling;
        nint place = (int)at.Y << 16 | (int)at.X & 0xFFFF, window = top.TryGetPlatformHandle()!.Handle;
        PostMessageW(window, 0x200, 0, place);
        PostMessageW(window, right ? 0x204u : 0x201u, right ? 2 : 1, place);
        PostMessageW(window, right ? 0x205u : 0x202u, 0, place);
        await Beat();
    }

    /// <summary>Avalonia chỉ nhận một nền tảng cho mỗi tiến trình, nên cả bài nằm trong một luồng giao diện riêng.</summary>
    [Fact]
    public void A_menu_never_sends_the_keys_to_the_wrong_half() => RunWindows(Try);

    internal static void RunWindows(Func<string, string, Task> exercise)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("XE_REAL_WINDOW") == "1", "Cần XE_REAL_WINDOW=1");
        Exception? problem = null;
        bool finished = false;
        string root = Directory.CreateTempSubdirectory("xe-that-").FullName, store = Directory.CreateTempSubdirectory("xe-that-").FullName;
        var thread = new Thread(() =>
        {
            AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            Dispatcher.UIThread.Post(async () =>
            {
                try { await exercise(root, store); finished = true; }
                catch (Exception ex) { problem = ex; }
                finally { stop.Cancel(); }
            });
            Dispatcher.UIThread.MainLoop(stop.Token);
        });
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Directory.Delete(root, true);
        Directory.Delete(store, true);
        Assert.Null(problem);
        Assert.True(finished, "Quá 45 giây mà chưa xong");
    }

    async Task Try(string root, string store)
    {
        var disk = new FakeFiles();
        var model = ((App)Application.Current!).Compose(new FakeChat(), new Storage(store), new FakeSystem(), disk, new FakeStudio(),
            new XEnterprise.Launch.ProjectBook(Path.Combine(store, "x-launch")), new FakeLauncher());
        model.ShowPage(AppPage.Files);
        var window = new MainWindow { DataContext = model, Width = 1180, Height = 780 };
        try
        {
            foreach (string folder in (string[])["Trái", "Phải"])
            {
                Directory.CreateDirectory(Path.Combine(root, folder));
                for (int i = 0; i < 6; i++) File.WriteAllText(Path.Combine(root, folder, $"{folder} {i}.txt"), folder);
            }
            window.Show();
            var files = model.Files;
            await files.GoAsync(Path.Combine(root, "Phải"));
            files.OpenTab(Path.Combine(root, "Trái"));
            files.IsSplit = true;
            await Beat();
            await Beat();

            FolderPane Pane(string name) => window.GetVisualDescendants().OfType<FolderPane>().First(pane => pane.Name == name);
            ListBox List(string pane) => Pane(pane).FindControl<ListBox>("List")!;
            Control Row(string pane, int index) => List(pane).ContainerFromIndex(index)!;
            Task Pick(string name) => Mouse(List("RightPane").ContextMenu!.Items.OfType<MenuItem>().First(item => item.Name == name));
            void Expect(string step, string title, string chosen, string recycled = "")
            {
                string now = $"{files.Current.Title} | {string.Join(",", files.Current.Selected.Select(item => item.Name))} | {string.Join(",", disk.Recycled)}";
                output.WriteLine(step + ": " + now);
                Assert.Equal($"{title} | {chosen} | {recycled}", now);
            }

            await Mouse(Row("RightPane", 2));
            await Mouse(Row("LeftPane", 1));
            Expect("sẵn sàng", "Trái", "Trái 1.txt");

            await Mouse(Row("LeftPane", 1), right: true);
            Assert.IsType<PopupRoot>(TopLevel.GetTopLevel(List("LeftPane").ContextMenu!));
            await Key(Escape);
            Assert.False(List("LeftPane").ContextMenu!.IsOpen);
            Expect("Esc chỉ đóng menu", "Trái", "Trái 1.txt");

            // Mở menu ở khung này, đổi ý, chuột phải thẳng sang khung kia.
            await Mouse(Row("LeftPane", 1), right: true);
            await Mouse(Row("RightPane", 4), right: true);
            Assert.Equal((false, true), (List("LeftPane").ContextMenu!.IsOpen, List("RightPane").ContextMenu!.IsOpen));
            // Không dùng các mục sao chép: chúng ghi đè clipboard thật của người dùng.
            await Pick("MenuOpen");
            Assert.Equal(["Phải 4.txt"], disk.Opened);
            Expect("chọn trong menu", "Phải", "Phải 4.txt");
            await Key(Delete);
            Expect("Delete", "Phải", "", "Phải 4.txt");

            await Mouse(Row("LeftPane", 1));
            await Mouse(Row("LeftPane", 1), right: true);
            await Mouse(Row("RightPane", 3), right: true);
            await Pick("MenuRename");
            Assert.Equal((false, true), (Pane("LeftPane").FindControl<Popup>("RenamePopup")!.IsOpen, Pane("RightPane").FindControl<Popup>("RenamePopup")!.IsOpen));
            await Key(Escape);
            Expect("Esc ở ô đổi tên", "Phải", "Phải 3.txt", "Phải 4.txt");

            // Ổ đĩa đổi trong lúc gõ thì ô vẫn mở và vẫn nhận phím. Bấm sang khung kia thì tên được ghi.
            var rename = Pane("RightPane").FindControl<Popup>("RenamePopup")!;
            await Key(F2);
            await Text("mo");
            File.WriteAllText(Path.Combine(root, "Phải", "A.txt"), "");
            for (int i = 0; i < 40 && files.Current.Items.All(item => item.Name != "A.txt"); i++) await Beat();
            Assert.True(rename.IsOpen);
            // Danh sách vừa thêm một dòng ở trên: ô là cửa sổ riêng, phải đi theo tệp.
            await Beat();
            var renamed = List("RightPane").GetRealizedContainers().First(row => (row.DataContext as FileItem)?.Name == "Phải 3.txt");
            Assert.InRange(rename.Child!.PointToScreen(default).Y - renamed.PointToScreen(default).Y, -2, 2);
            await Text("i");
            await Mouse(Row("LeftPane", 2));
            Assert.False(rename.IsOpen);
            for (int i = 0; i < 40 && files.Right!.Items.All(item => item.Name != "moi.txt"); i++) await Beat();
            Assert.Equal(["A.txt", "moi.txt", "Phải 0.txt", "Phải 1.txt", "Phải 2.txt", "Phải 5.txt"], files.Right!.Items.Select(item => item.Name));

            // Phím nhấn ngay sau Enter vẫn vào đúng tệp vừa đổi tên.
            await Mouse(Row("RightPane", 1));
            await Key(F2);
            await Text("hai");
            await Key(Enter);
            await Key(F2);
            Assert.Equal((true, "hai.txt"), (rename.IsOpen, ((TextBox)((Border)rename.Child!).Child!).Text));
            await Key(Escape);
            await Key(Delete);
            Assert.Equal(["Phải 4.txt", "hai.txt"], disk.Recycled);

            // Rời ô bằng cách khác thì ô đóng và tên cũ giữ nguyên, kể cả sau cú bấm chuột kế tiếp.
            nint main = window.TryGetPlatformHandle()!.Handle;
            rename = Pane("LeftPane").FindControl<Popup>("RenamePopup")!;
            foreach (var (how, leave, back) in new (string, Func<Task>, Func<Task>)[]
            {
                ("lên một cấp", files.UpAsync, files.BackAsync),
                ("sang trang khác", () => { model.ShowPage(AppPage.Chat); return Task.CompletedTask; }, () => { model.ShowPage(AppPage.Files); return Task.CompletedTask; }),
                ("mở Cài đặt", () => { model.IsSettingsOpen = true; return Task.CompletedTask; }, () => { model.IsSettingsOpen = false; return Task.CompletedTask; }),
                // Gửi cho cửa sổ đúng lời báo Windows gửi khi người dùng sang chương trình khác, rồi quay lại.
                ("cửa sổ mất kích hoạt", () => { PostMessageW(main, 0x6, 0, 0); return Task.CompletedTask; }, () => { PostMessageW(main, 0x6, 1, 0); return Task.CompletedTask; }),
                ("bấm thanh tiêu đề", () => { PostMessageW(main, 0xA1, 0, 0); return Task.CompletedTask; }, () => Task.CompletedTask),
            })
            {
                await Mouse(Row("LeftPane", 1));
                await Key(F2);
                await Text("nua");
                Assert.True(rename.IsOpen, how);
                await leave();
                await Beat();
                output.WriteLine(how + ": " + rename.IsOpen);
                Assert.False(rename.IsOpen, how);
                await Mouse(window);
                await back();
                await Beat();
                Assert.Equal(6, Directory.GetFiles(Path.Combine(root, "Trái"), "Trái *.txt").Length);
            }
        }
        finally
        {
            window.Close();
            model.Shutdown();
            await Beat();
        }
    }
}
