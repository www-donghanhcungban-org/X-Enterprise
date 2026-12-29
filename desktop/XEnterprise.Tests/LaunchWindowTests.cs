using System.Security.Cryptography;
using Avalonia;
using XEnterprise.Launch;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

public class LaunchWindowTests(ITestOutputHelper output)
{
    [Fact]
    public void Two_windows_keep_edits_and_exports_isolated() => RealWindowTests.RunWindows(CheckImport);

    async Task CheckImport(string root, string store)
    {
        string shared = Directory.CreateDirectory(Path.Combine(root, "Dự án thử")).FullName;
        string config = Path.Combine(shared, "config.json");
        string incoming = Path.Combine(root, "Nhập.json");
        File.WriteAllText(config, """{"version":1,"projects":[]}""");
        File.WriteAllText(incoming, LaunchTests.Saved);

        string video = Directory.CreateDirectory(Path.Combine(root, "Phim thử")).FullName;
        var engineA = new FakeStudio { Folder = video };
        var engineB = new FakeStudio { Folder = video };
        MainViewModel Model(string id, FakeStudio studio) => ((App)Application.Current!).Compose(new FakeChat(),
            new Storage(Directory.CreateDirectory(Path.Combine(store, id)).FullName), new FakeSystem(),
            new FakeFiles(), studio, new ProjectBook(shared), new FakeLauncher());
        var first = Model("A", engineA);
        var second = Model("B", engineB);
        first.ShowPage(AppPage.Launch);
        second.ShowPage(AppPage.Launch);
        var a = new MainWindow { DataContext = first };
        var b = new MainWindow { DataContext = second };
        try
        {
            a.Show();
            b.Show();
            await Task.Delay(150);
            Assert.True(a.IsVisible && b.IsVisible);
            Assert.NotEqual(a.TryGetPlatformHandle()!.Handle, b.TryGetPlatformHandle()!.Handle);
            first.Launch.Import(incoming);
            Assert.Equal(2, new ProjectBook(shared).Load().Projects.Count);
            second.Launch.Reload();
            var edited = second.Launch.Rows.OfType<ProjectRow>().Single(row => row.Project.Id == "ban-ve");
            second.Launch.Select(edited.Project);
            string Hash() => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(config)));
            string imported = Hash();
            second.Launch.ToggleFavorite();
            string changed = Hash();
            Assert.NotEqual(imported, changed);
            first.RunToast();
            Assert.Contains("Chưa hoàn tác dự án nào", first.Toast);
            string after = Hash();
            output.WriteLine($"import={imported} edit={changed} undo={after}");
            Assert.Equal(changed, after);
            var reopened = new ProjectBook(shared).Load().Projects;
            Assert.Equal(2, reopened.Count);
            Assert.False(reopened.Single(p => p.Id == "ban-ve").Favorite);
            first.ShowPage(AppPage.Studio);
            second.ShowPage(AppPage.Studio);
            static async Task Until(Func<bool> ready)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                while (!ready()) await Task.Delay(25, timeout.Token);
            }
            await Until(() => first.Studio.Problem != "Đang kiểm tra giọng đọc…" &&
                second.Studio.Problem != "Đang kiểm tra giọng đọc…");
            first.Studio.Show(StudioSection.Video);
            second.Studio.Show(StudioSection.Video);
            var jobA = first.Studio.BuildCommand.ExecuteAsync(null);
            var jobB = second.Studio.BuildCommand.ExecuteAsync(null);
            try
            {
                await Until(() => engineA.Jobs.Count == 1 && engineB.Jobs.Count == 1);
                string Stage(FakeStudio engine)
                {
                    string[] args = engine.Jobs.Single().Arguments;
                    var name = Path.GetFileName(args[Array.IndexOf(args, "--out") + 1]);
                    var folder = Directory.CreateDirectory(engine.ExportFolder!);
                    return Path.Combine(folder.FullName, name);
                }
                string partA = Stage(engineA), partB = Stage(engineB);
                Assert.Equal(Path.GetFileNameWithoutExtension(partA) + " (2).mp4", Path.GetFileName(partB));
                Assert.NotEqual(Path.GetDirectoryName(partA), Path.GetDirectoryName(partB));
                File.WriteAllText(partA, "A");
                File.WriteAllText(partB, "B");
                string other = Path.Combine(video, ".xmcp-" + Path.GetFileName(partA));
                File.WriteAllText(other, "ngoài");
                string PartsHash() => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(partB)));
                string before = PartsHash();
                first.Studio.Cancel();
                await jobA;
                Assert.False(File.Exists(partA));
                Assert.True(second.Studio.IsBusy);
                Assert.Equal(before, PartsHash());
                output.WriteLine($"B before={before} after={PartsHash()}");
                Assert.Equal("ngoài", File.ReadAllText(other));
            }
            finally
            {
                first.Studio.Cancel();
                second.Studio.Cancel();
                await Task.WhenAll(jobA, jobB);
            }
        }
        finally
        {
            b.Close();
            a.Close();
            second.Shutdown();
            first.Shutdown();
        }
    }
}
