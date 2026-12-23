using Avalonia.Controls;
using Avalonia.VisualTree;
using XEnterprise.Cleanup;
using XEnterprise.Launch;
using XEnterprise.Services;

namespace XEnterprise.Tests;

/// <summary>Mọi kho mã ở đây là kho thật, dựng trong thư mục tạm riêng của từng bài.</summary>
[Collection("ui")]
public sealed class CleanupTests : IDisposable
{
    static readonly string Git = GitHosts.Git ?? "";
    readonly string root = Directory.CreateTempSubdirectory("xe-don-").FullName;
    readonly LocalGit host;
    DateTimeOffset now = DateTimeOffset.UtcNow.AddDays(3);
    List<MergedPull>? pulls = [];

    public CleanupTests() => host = new(Git, root);

    public void Dispose()
    {
        // Git để tệp đối tượng ở chế độ chỉ đọc, Windows không cho xoá thẳng.
        foreach (string file in Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(root, true);
    }

    string At(params string[] parts) => Path.Combine([root, .. parts]);
    MergedWork Work => new(_ => Task.FromResult<IReadOnlyList<MergedPull>?>(pulls), () => now);

    async Task<string> Run(string folder, params string[] arguments)
    {
        var said = await host.GitAsync(folder, ["-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgSign=false", .. arguments]);
        Assert.True(said.Ok, string.Join(' ', arguments) + ": " + said.Error);
        return said.Output.Trim();
    }

    async Task<string> Commit(string folder, string file, string text = "a")
    {
        File.WriteAllText(Path.Combine(folder, file), text);
        await Run(folder, "add", ".");
        await Run(folder, "commit", "-q", "-m", file);
        return await Run(folder, "rev-parse", "HEAD");
    }

    /// <summary>Kho có origin/main giả, một nhánh gộp thường, một nhánh gộp squash và một nhánh chưa merge.</summary>
    async Task<string> Seed(string name = "kho")
    {
        string repo = At(name);
        Directory.CreateDirectory(repo);
        await Run(repo, "init", "-q", "-b", "main");
        await Commit(repo, ".gitignore", ".env\nnode_modules/\nbuild/\n*.pyc\n");
        await Run(repo, "switch", "-q", "-c", "gop-thuong");
        await Commit(repo, "thuong.txt");
        await Run(repo, "switch", "-q", "main");
        await Run(repo, "merge", "-q", "--no-ff", "-m", "gop", "gop-thuong");
        await Run(repo, "branch", "gop-squash");
        await Run(repo, "worktree", "add", "-q", At(name + "-squash"), "gop-squash");
        string head = await Commit(At(name + "-squash"), "squash.txt");
        await Run(repo, "update-ref", "refs/heads/chua-merge", await Run(repo, "commit-tree", "-p", "main", "-m", "dang lam", "main^{tree}"));
        await Run(repo, "remote", "add", "origin", "https://github.com/ten/" + name + ".git");
        await Run(repo, "update-ref", "refs/remotes/origin/main", "main");
        pulls!.Add(new(7, "gop-squash", head, "main"));
        return repo;
    }

    async Task<Leftover?> Find(string repo, string? branch) => (await Work.InspectAsync(host, repo))!.Items.SingleOrDefault(item => item.Branch == branch);

    [Fact]
    public async Task Only_merged_branches_are_offered()
    {
        string repo = await Seed();
        var report = (await Work.InspectAsync(host, repo))!;
        Assert.Null(report.Problem);
        Assert.Equal(1, report.Unmerged);
        Assert.Equal([("gop-squash", "PR #7 đã merge", Fate.Ready), ("gop-thuong", "Đã nằm trong main", Fate.Ready)], report.Items.Select(item => (item.Branch, item.Why, item.Fate)));
        Assert.Equal([Path.GetFullPath(repo)], (await host.FindAsync()).Select(Path.GetFullPath));

        // Không hỏi được GitHub thì nhánh squash coi như chưa merge, và phải nói ra.
        pulls = null;
        report = (await Work.InspectAsync(host, repo))!;
        Assert.Equal(["gop-thuong"], report.Items.Select(item => item.Branch));
        Assert.Contains("GitHub", report.Problem);
    }

    [Fact]
    public async Task A_branch_with_work_after_the_merge_stays()
    {
        string repo = await Seed();
        string merged = pulls![0].Head;
        await Commit(At("kho-squash"), "them.txt");
        Assert.Null(await Find(repo, "gop-squash"));
        // Bản trên máy cũ hơn bản đã merge thì không có gì để mất.
        pulls = [new(7, "gop-squash", await Run(At("kho-squash"), "rev-parse", "HEAD"), "main")];
        await Run(At("kho-squash"), "reset", "-q", "--hard", merged);
        Assert.Equal("PR #7 đã merge", (await Find(repo, "gop-squash"))!.Why);
        // PR gộp vào một nhánh khác thì chưa vào nhánh chính.
        pulls = [new(7, "gop-squash", merged, "phat-trien")];
        Assert.Null(await Find(repo, "gop-squash"));
    }

    [Fact]
    public async Task Long_lived_branches_and_the_main_folder_are_never_offered()
    {
        string repo = await Seed();
        foreach (string name in new[] { "develop", "release/1.0", "staging" }) await Run(repo, "branch", name);
        Assert.Equal(["gop-squash", "gop-thuong"], (await Work.InspectAsync(host, repo))!.Items.Select(item => item.Branch));
        await Run(repo, "switch", "-q", "gop-thuong");
        var item = (await Find(repo, "gop-thuong"))!;
        Assert.Equal(Fate.Keep, item.Fate);
        await Assert.ThrowsAsync<LaunchProblem>(() => Work.DeleteAsync(item));
        Assert.True(File.Exists(Path.Combine(repo, "thuong.txt")));
    }

    [Theory]
    [InlineData("moi.txt", Fate.Keep, "Còn 1 thay đổi chưa commit.")]
    [InlineData("squash.txt", Fate.Keep, "Còn 1 thay đổi chưa commit.")]
    [InlineData(".env", Fate.Look, "Có tệp ngoài Git: .env.")]
    [InlineData("build/ghi chú.pyc", Fate.Ready, "")]
    [InlineData("node_modules/a/b.js", Fate.Ready, "")]
    public async Task Files_in_the_folder_decide_what_happens(string file, Fate fate, string note)
    {
        string repo = await Seed(), path = At("kho-squash", file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "của tôi");
        var item = (await Find(repo, "gop-squash"))!;
        Assert.Equal((fate, note), (item.Fate, item.Note));
    }

    [Fact]
    public async Task A_folder_used_today_or_locked_is_not_chosen()
    {
        string repo = await Seed();
        now = DateTimeOffset.UtcNow;
        var item = (await Find(repo, "gop-squash"))!;
        Assert.Equal(Fate.Look, item.Fate);
        Assert.StartsWith("Vừa dùng lúc", item.Note);
        now = now.AddDays(3);
        await Run(repo, "worktree", "lock", At("kho-squash"));
        Assert.Equal(Fate.Keep, (await Find(repo, "gop-squash"))!.Fate);
        await Run(repo, "worktree", "unlock", At("kho-squash"));
        await Run(At("kho-squash"), "switch", "-q", "--detach");
        Assert.Equal((Fate.Look, "Không nằm trên nhánh nào."), (await Find(repo, null)) is { } loose ? (loose.Fate, loose.Note) : default);
    }

    [Fact]
    public async Task Deleting_removes_the_folder_and_the_branch_and_the_branch_can_come_back()
    {
        string repo = await Seed();
        Directory.CreateDirectory(At("kho-squash", "node_modules", "a"));
        File.WriteAllText(At("kho-squash", "node_modules", "a", "b.js"), "1");
        var item = (await Find(repo, "gop-squash"))!;
        await Work.DeleteAsync(item);
        Assert.False(Directory.Exists(At("kho-squash")));
        Assert.Null(await Find(repo, "gop-squash"));
        Assert.Equal(1, (await Work.InspectAsync(host, repo))!.Unmerged);
        await MergedWork.RestoreAsync(item);
        Assert.Equal(item.Commit, await Run(repo, "rev-parse", "gop-squash"));
    }

    [Fact]
    public async Task Anything_that_changed_after_the_scan_stops_the_deletion()
    {
        string repo = await Seed();
        var item = (await Find(repo, "gop-squash"))!;
        File.WriteAllText(At("kho-squash", "moi.txt"), "vừa viết");
        Assert.Contains("chưa commit", (await Assert.ThrowsAsync<LaunchProblem>(() => Work.DeleteAsync(item))).Message);
        File.Delete(At("kho-squash", "moi.txt"));
        File.WriteAllText(At("kho-squash", ".env"), "khoá");
        Assert.Contains(".env", (await Assert.ThrowsAsync<LaunchProblem>(() => Work.DeleteAsync(item))).Message);
        File.Delete(At("kho-squash", ".env"));
        await Commit(At("kho-squash"), "them.txt");
        Assert.Contains("vừa thay đổi", (await Assert.ThrowsAsync<LaunchProblem>(() => Work.DeleteAsync(item))).Message);
        Assert.True(File.Exists(At("kho-squash", "them.txt")));

        // Người dùng đã thấy tệp riêng và vẫn chọn thì xoá được, nhưng thêm một tệp nữa thì lại dừng.
        await Run(At("kho-squash"), "reset", "-q", "--hard", item.Commit);
        File.WriteAllText(At("kho-squash", ".env"), "khoá");
        item = (await Find(repo, "gop-squash"))!;
        await Work.DeleteAsync(item);
        Assert.False(Directory.Exists(At("kho-squash")));
    }

    [Fact]
    public async Task A_folder_with_an_open_file_is_left_whole()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Linux cho đổi tên thư mục đang dùng");
        string repo = await Seed();
        var item = (await Find(repo, "gop-squash"))!;
        using (File.Open(At("kho-squash", "squash.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("đang dùng", (await Assert.ThrowsAsync<LaunchProblem>(() => Work.DeleteAsync(item))).Message);
        Assert.True(File.Exists(At("kho-squash", ".gitignore")));
        await Work.DeleteAsync(item);
        Assert.False(Directory.Exists(At("kho-squash")));
    }

    [Fact]
    public async Task What_a_link_points_to_survives()
    {
        string repo = await Seed();
        Directory.CreateDirectory(At("quy"));
        File.WriteAllText(At("quy", "quy.txt"), "quý");
        try { Directory.CreateSymbolicLink(At("kho-squash", "node_modules"), At("quy")); }
        catch (IOException) { Assert.Skip("Máy này không cho tạo liên kết"); }
        var item = (await Find(repo, "gop-squash"))!;
        if (item.Fate == Fate.Keep) { File.AppendAllText(At("kho", ".git", "info", "exclude"), "node_modules\n"); item = (await Find(repo, "gop-squash"))!; }
        await Work.DeleteAsync(item);
        Assert.False(Directory.Exists(At("kho-squash")));
        Assert.Equal("quý", File.ReadAllText(At("quy", "quy.txt")));
    }

    [Fact]
    public async Task Sweeping_never_removes_a_real_file()
    {
        Directory.CreateDirectory(At("con", "rong"));
        Assert.True(await host.GoneAsync(At("con")));
        Assert.False(Directory.Exists(At("con")));
        Directory.CreateDirectory(At("con", "sau"));
        File.WriteAllText(At("con", "sau", "a.txt"), "a");
        Assert.False(await host.GoneAsync(At("con")));
        Assert.True(File.Exists(At("con", "sau", "a.txt")));
    }

    [Fact]
    public Task The_page_asks_twice_and_reports_what_happened() => Host.Run(async window =>
    {
        now = DateTimeOffset.UtcNow.AddDays(-1);
        string repo = await Seed();
        File.WriteAllText(At("kho-squash", ".env"), "khoá");
        window.Launcher.Hosts.Add(host);
        window.Launcher.Pulls = pulls;
        var launch = window.Model.Launch;
        var clean = launch.Cleanup;
        launch.Clean();
        await Host.Until(() => clean.HasGroups && !clean.IsBusy);
        Assert.True(launch.IsCleaning);
        var rows = clean.Groups.Single().Rows;
        // Mục an toàn đứng trước, mục cần xem đứng sau.
        Assert.Equal([("gop-thuong", true), ("gop-squash", false)], rows.Select(row => (row.Name, row.IsChosen)));
        Assert.Equal("Đã chọn 1 nhánh", clean.ChosenText);
        Assert.Contains("1 nhánh chưa merge", clean.Summary);
        var squash = rows[1];
        Assert.True(squash.Size > 0);
        window.Shot("launch-wide-8-clean");

        // Chưa hỏi thì lệnh xoá không làm gì.
        await clean.DeleteAsync();
        Assert.NotNull(await Find(repo, "gop-thuong"));
        squash.IsChosen = true;
        clean.Ask();
        Host.Settle();
        Assert.StartsWith("Xoá 2 nhánh và 1 thư mục, ", clean.Question);
        window.Shot("launch-wide-9-clean-ask");
        // Đổi lựa chọn sau khi hỏi thì phải hỏi lại.
        squash.IsChosen = false;
        Assert.False(clean.IsAsking);
        squash.IsChosen = true;
        File.WriteAllText(At("kho-squash", "moi.txt"), "vừa viết");
        clean.Ask();
        await clean.DeleteAsync();
        Assert.StartsWith("Đã xoá 1 nhánh. Giữ lại 1 mục", window.Model.Toast);
        Assert.Contains("chưa commit", clean.Groups.Single().Rows.Single().Note);
        Assert.True(File.Exists(At("kho-squash", ".env")));
        window.Model.RunToast();
        await Host.Until(() => window.Model.Toast?.StartsWith("Đã lấy lại", StringComparison.Ordinal) == true);
        Assert.NotNull(await Find(repo, "gop-thuong"));

        launch.Add();
        Assert.False(launch.IsCleaning);
    }, page: AppPage.Launch);

    [Fact]
    public void Linux_disks_sit_beside_the_windows_drives()
    {
        var disks = WslDisks.Find();
        Assert.SkipWhen(disks.Count == 0, "Máy này không có WSL");
        var drives = new LocalFiles().Drives();
        Assert.All(disks, disk => Assert.Contains(drives, drive => drive.Name == disk.Name && drive.Path == @"\\wsl.localhost\" + disk.Name));
    }

    [Fact]
    public async Task The_same_rules_hold_inside_linux()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("XE_REAL_WSL") == "1", "Cần XE_REAL_WSL=1");
        string name = "/tmp/xe-don-" + Guid.NewGuid().ToString("N")[..8];
        var linux = new WslGit("Ubuntu", name);
        async Task<string> Go(string folder, params string[] arguments)
        {
            var said = await linux.GitAsync(folder, ["-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgSign=false", .. arguments]);
            Assert.True(said.Ok, said.Error);
            return said.Output.Trim();
        }
        await Go("/tmp", "init", "-q", "-b", "main", name + "/kho có dấu");
        string repo = Assert.Single(await linux.FindAsync());
        Assert.Equal(name + "/kho có dấu", repo);
        try
        {
            await Go(repo, "commit", "-q", "--allow-empty", "-m", "a");
            await Go(repo, "worktree", "add", "-q", "-b", "xong", name + "/kho's xong");
            var item = Assert.Single((await Work.InspectAsync(linux, repo))!.Items);
            Assert.Equal(("xong", name + "/kho's xong", Fate.Ready), (item.Branch, item.Folder, item.Fate));
            Assert.True(await linux.SizeAsync(item.Folder!) > 0);
            Assert.False(await linux.InUseAsync(item.Folder!));
            await Work.DeleteAsync(item);
            Assert.True(await linux.GoneAsync(item.Folder!));
            Assert.Null(await Work.InspectAsync(linux, repo));
        }
        finally { Directory.Delete(@"\\wsl.localhost\Ubuntu" + name.Replace('/', '\\'), true); }
    }
}
