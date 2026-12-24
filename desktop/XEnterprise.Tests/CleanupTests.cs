using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using XEnterprise.Cleanup;
using XEnterprise.Launch;
using XEnterprise.Services;

namespace XEnterprise.Tests;

/// <summary>Chuyển tiếp tới Git thật, trừ những lệnh bài kiểm muốn làm hỏng hoặc muốn chen việc vào trước.</summary>
sealed class Twist(IGitHost inner) : IGitHost
{
    /// <summary>Nhận tên lệnh Git, ví dụ “status”. Trả về null thì chạy thật.</summary>
    public Func<string, GitResult?> Answer { get; set; } = _ => null;
    public Func<string, Task> Before { get; set; } = _ => Task.CompletedTask;
    public bool? Gone { get; set; }

    public string Name => inner.Name;
    public string Show(string path) => inner.Show(path);
    /// <summary>Nơi này không trả lời nữa.</summary>
    public bool Down { get; set; }
    public Task<IReadOnlyList<string>> FindAsync() => Down ? throw new LaunchProblem("Quá hạn chờ.") : inner.FindAsync();
    public async Task<GitResult> GitAsync(string folder, IReadOnlyList<string> arguments, int seconds)
    {
        string command = arguments[0] is "worktree" or "branch" or "config" ? arguments[0] + " " + arguments[1] : arguments[0];
        await Before(command);
        return Answer(command) ?? await inner.GitAsync(folder, arguments, seconds);
    }
    public Task<Walk?> WalkAsync(string folder) => inner.WalkAsync(folder);
    public Task<bool> HasAnyAsync(string folder, IReadOnlyList<string> names) => inner.HasAnyAsync(folder, names);
    public List<string> Asked { get; } = [];
    public bool? InUse { get; set; }
    public Task<bool> InUseAsync(string folder) { Asked.Add(folder); return InUse is { } said ? Task.FromResult(said) : inner.InUseAsync(folder); }
    public async Task<bool> GoneAsync(string folder) => await inner.GoneAsync(folder) && Gone != false;
    public Task<string?> DiskAsync() => inner.DiskAsync();
}

/// <summary>Mọi kho mã ở đây là kho thật, dựng trong thư mục tạm riêng của từng bài.</summary>
/// <summary>Kho có origin/main giả, một nhánh gộp thường, một nhánh gộp squash có thư mục làm việc, và một nhánh chưa merge.</summary>
public sealed class SampleRepository : IAsyncLifetime
{
    // Đường dẫn thật, vì Git trả đường dẫn thật còn %TEMP% có thể là tên ngắn kiểu 8.3.
    public string Root { get; } = Directory.CreateTempSubdirectory("xe-mau-").FullName;
    public string Squash { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        var host = new LocalGit(CleanupTests.Git, Root);
        string repo = Path.Combine(Root, "kho"), squash = Path.Combine(Root, "kho-squash");
        Directory.CreateDirectory(repo);
        await Run(repo, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(repo, "package.json"), "{}");
        await Commit(repo, ".gitignore", ".env\n*.log\ndata/\nnode_modules/\nbuild/\n*.pyc\n.claude/\n");
        await Run(repo, "switch", "-q", "-c", "gop-thuong");
        await Commit(repo, "thuong.txt", "a");
        await Run(repo, "switch", "-q", "main");
        await Run(repo, "merge", "-q", "--no-ff", "-m", "gop", "gop-thuong");
        await Run(repo, "worktree", "add", "-q", "-b", "gop-squash", squash);
        await Commit(squash, "squash.txt", "a");
        Squash = await Run(squash, "rev-parse", "HEAD");
        await Run(repo, "update-ref", "refs/heads/chua-merge", await Run(repo, "commit-tree", "-p", "main", "-m", "dang lam", "main^{tree}"));
        await Run(repo, "remote", "add", "origin", "https://github.com/ten/kho.git");
        await Run(repo, "update-ref", "refs/remotes/origin/main", "main");

        Task<string> Run(string folder, params string[] arguments) => CleanupTests.Run(host, folder, arguments);
        async Task Commit(string folder, string file, string text)
        {
            File.WriteAllText(Path.Combine(folder, file), text);
            await Run(folder, "add", ".");
            await Run(folder, "commit", "-q", "-m", file);
        }
    }

    public ValueTask DisposeAsync()
    {
        CleanupTests.Remove(Root);
        return ValueTask.CompletedTask;
    }
}

[Collection("ui")]
public sealed class CleanupTests : IClassFixture<SampleRepository>, IDisposable
{
    internal static readonly string Git = GitHosts.Git ?? "";
    static readonly EnumerationOptions All = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
    readonly SampleRepository sample;
    readonly string root = Directory.CreateTempSubdirectory("xe-don-").FullName;
    readonly LocalGit host;
    DateTimeOffset now = DateTimeOffset.UtcNow.AddDays(3);
    List<MergedPull>? pulls = [];

    public CleanupTests(SampleRepository sample) => (this.sample, host) = (sample, new(Git, root));

    public void Dispose() => Remove(root);

    internal static void Remove(string folder)
    {
        // Git để tệp đối tượng ở chế độ chỉ đọc, Windows không cho xoá thẳng.
        foreach (string file in Directory.EnumerateFiles(folder, "*", All)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, true);
    }

    string At(params string[] parts) => Path.Combine([root, .. parts]);
    MergedWork Work => new(_ => Task.FromResult<IReadOnlyList<MergedPull>?>(pulls), () => now);

    Task<string> Run(string folder, params string[] arguments) => Run(host, folder, arguments);

    internal static async Task<string> Run(IGitHost host, string folder, params string[] arguments)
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

    /// <summary>Chép kho mẫu vào thư mục của bài này, vì dựng lại từ đầu mất hơn hai mươi lần gọi Git.</summary>
    Task<string> Seed()
    {
        foreach (string folder in Directory.EnumerateDirectories(sample.Root, "*", All)) Directory.CreateDirectory(folder.Replace(sample.Root, root));
        foreach (string file in Directory.EnumerateFiles(sample.Root, "*", All)) File.Copy(file, file.Replace(sample.Root, root));
        // Hai tệp nối kho với thư mục làm việc ghi đường dẫn đầy đủ.
        foreach (string link in new[] { At("kho-squash", ".git"), At("kho", ".git", "worktrees", "kho-squash", "gitdir") })
            { File.SetAttributes(link, FileAttributes.Normal); File.WriteAllText(link, File.ReadAllText(link).Replace(sample.Root.Replace('\\', '/'), root.Replace('\\', '/'))); }
        pulls = [new(7, "gop-squash", sample.Squash, "main")];
        return Task.FromResult(At("kho"));
    }

    async Task<Leftover?> Find(string repo, string? branch, IGitHost? from = null) => (await Work.InspectAsync(from ?? host, repo))!.Items.SingleOrDefault(item => item.Branch == branch);

    void Write(string text, params string[] parts)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(parts))!);
        File.WriteAllText(At(parts), text);
    }

    /// <summary>Xoá phải bị từ chối với lý do này, và thư mục còn nguyên.</summary>
    async Task Refused(Leftover item, string why)
    {
        var before = item.Folder is { } folder ? await host.WalkAsync(folder) : null;
        var result = await Work.DeleteAsync(item);
        Assert.Equal((false, false), (result.BranchGone, result.FolderGone));
        Assert.Contains(why, result.Problem);
        if (item.Folder is not null) Assert.Equal(before, await host.WalkAsync(item.Folder));
    }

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
    public async Task GitHub_is_asked_once_for_all_copies_until_the_next_scan()
    {
        string repo = await Seed();
        int asked = 0;
        var work = new MergedWork(name => { Assert.Equal("ten/kho", name); asked++; return Task.FromResult<IReadOnlyList<MergedPull>?>(pulls); }, () => now);
        await work.InspectAsync(host, repo);
        await work.InspectAsync(host, repo);
        Assert.Equal(1, asked);
        work.Refresh();
        await work.InspectAsync(host, repo);
        Assert.Equal(2, asked);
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
        foreach (string name in new[] { "develop", "release/1.0", "staging", "v2.x", "Prod" }) await Run(repo, "branch", name);
        Assert.Equal(["gop-squash", "gop-thuong"], (await Work.InspectAsync(host, repo))!.Items.Select(item => item.Branch));
        await Run(repo, "switch", "-q", "gop-thuong");
        var item = (await Find(repo, "gop-thuong"))!;
        Assert.Equal(Fate.Keep, item.Fate);
        await Refused(item, "thư mục chính");
        // Có ai đó sửa lại thành xoá được thì lượt kiểm cuối vẫn chặn.
        await Refused(item with { Fate = Fate.Ready, Note = "" }, "thư mục chính");
    }

    [Theory]
    [InlineData("moi.txt", Fate.Keep, "Còn 1 thay đổi chưa commit.")]
    [InlineData("squash.txt", Fate.Keep, "Còn 1 thay đổi chưa commit.")]
    [InlineData(".env", Fate.Look, "Có tệp ngoài Git, xoá là mất: .env.")]
    [InlineData("build/a.o", Fate.Ready, "")]
    [InlineData("build/tầng 1/bản vẽ.dwg", Fate.Look, "Có tệp ngoài Git, xoá là mất: build/tầng 1/bản vẽ.dwg.")]
    [InlineData("build/.env", Fate.Look, "Có tệp ngoài Git, xoá là mất: build/.env.")]
    [InlineData("phu/build/a.o", Fate.Look, "Có tệp ngoài Git, xoá là mất: phu/build/.")]
    [InlineData("phu/a.pyc", Fate.Ready, "")]
    [InlineData("build/hồ sơ.zip", Fate.Look, "Có tệp ngoài Git, xoá là mất: build/hồ sơ.zip.")]
    [InlineData("node_modules/ban-ve.dwg", Fate.Look, "Có tệp ngoài Git, xoá là mất: node_modules/ban-ve.dwg.")]
    [InlineData("node_modules/goi/README.md", Fate.Ready, "")]
    [InlineData("node_modules/a/b.js", Fate.Ready, "")]
    public async Task Files_in_the_folder_decide_what_happens(string file, Fate fate, string note)
    {
        string repo = await Seed(), path = At("kho-squash", file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "của tôi");
        var item = (await Find(repo, "gop-squash"))!;
        Assert.Equal((fate, note), (item.Fate, item.Note));
    }

    /// <summary>Git liệt kê từng tệp thay vì cả thư mục khi mẫu bỏ qua là “.venv/*”, hoặc khi .venv tự mang .gitignore ghi “*”.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_personal_file_in_a_tool_folder_is_seen_however_it_is_ignored(bool byRepository)
    {
        string repo = await Seed();
        if (byRepository) File.AppendAllText(At("kho", ".git", "info", "exclude"), ".venv/*\n");
        else Write("*\n", "kho-squash", ".venv", ".gitignore");
        Write("home = C", "kho-squash", ".venv", "pyvenv.cfg");
        Write("1", "kho-squash", ".venv", "Lib", "goi", "a.py");
        Assert.Equal(Fate.Ready, (await Find(repo, "gop-squash"))!.Fate);
        Write("của tôi", "kho-squash", ".venv", "ban-ve.dwg");
        var item = (await Find(repo, "gop-squash"))!;
        Assert.Equal((Fate.Look, "Có tệp ngoài Git, xoá là mất: .venv/ban-ve.dwg."), (item.Fate, item.Note));
    }

    /// <summary>pytest tự ghi README.md vào thư mục nhớ tạm của nó. Đó không phải tệp của người dùng.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_readme_pytest_writes_is_not_a_personal_file(bool byRepository)
    {
        string repo = await Seed();
        if (byRepository) File.AppendAllText(At("kho", ".git", "info", "exclude"), ".pytest_cache/\n");
        else Write("*\n", "kho-squash", ".pytest_cache", ".gitignore");
        Write("# pytest cache directory #", "kho-squash", ".pytest_cache", "README.md");
        Write("Signature: 8a477f597d28d172789f06886806bc55", "kho-squash", ".pytest_cache", "CACHEDIR.TAG");
        var item = (await Find(repo, "gop-squash"))!;
        Assert.Equal((Fate.Ready, ""), (item.Fate, item.Note));
        Write("của tôi", "kho-squash", ".pytest_cache", "ghi-chu.md");
        item = (await Find(repo, "gop-squash"))!;
        Assert.Equal((Fate.Look, "Có tệp ngoài Git, xoá là mất: .pytest_cache/ghi-chu.md."), (item.Fate, item.Note));
    }

    /// <summary>
    /// “git status” chạy lệnh khai ở bộ lọc. Lệnh do kho lạ khai thì không được chạy, nên không hỏi trạng thái.
    /// Câu trả lời ở đây là giả, không kho nào trong bài thật sự khai bộ lọc.
    /// </summary>
    [Theory]
    [InlineData(0, "local\0filter.la.clean\0", "filter.la.clean")]
    [InlineData(0, "global\0filter.lfs.clean\0worktree\0filter.x.y.process\0", "filter.x.y.process")]
    [InlineData(0, "global\0filter.lfs.clean\0system\0filter.lfs.process\0", null)]
    [InlineData(1, "", null)]
    [InlineData(-1, "", "Không đọc được cấu hình")]
    [InlineData(0, "local", "Không đọc được cấu hình")]
    public async Task A_command_declared_by_the_repository_is_never_run(int code, string output, string? why)
    {
        string repo = await Seed();
        List<string> ran = [];
        var twist = new Twist(host)
        {
            Answer = command => command == "config --show-scope" ? new(code, output, "") : null,
            Before = command => { ran.Add(command); return Task.CompletedTask; },
        };
        var item = (await Find(repo, "gop-squash", twist))!;
        Assert.Equal(why is null ? Fate.Ready : Fate.Keep, item.Fate);
        Assert.Contains(why ?? "", item.Note, StringComparison.Ordinal);
        Assert.Equal(why is null, ran.Contains("status"));
        if (why is not null) return;
        // Khai thêm sau lúc quét thì lượt kiểm trước khi xoá phải thấy, vì chính lệnh xoá cũng hỏi trạng thái.
        twist.Answer = command => command == "config --show-scope" ? new(0, "local\0filter.la.clean\0", "") : null;
        Assert.Contains("filter.la.clean", (await Work.DeleteAsync(item)).Problem);
        Assert.True(Directory.Exists(At("kho-squash")));
    }

    [Fact]
    public async Task A_repository_cannot_ask_for_signatures_to_be_checked()
    {
        string repo = await Seed();
        // Xem chữ ký là chạy chương trình mà kho khai.
        await Run(repo, "config", "log.showSignature", "true");
        Assert.Equal("false", await Run(repo, "config", "--get", "log.showSignature"));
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

    [Theory]
    [InlineData("--skip-worktree")]
    [InlineData("--assume-unchanged")]
    public async Task A_change_hidden_from_git_keeps_the_folder(string flag)
    {
        string repo = await Seed();
        var item = (await Find(repo, "gop-squash"))!;
        await Run(At("kho-squash"), "update-index", flag, "package.json");
        await Refused(item, "không báo thay đổi");
        Write("mật khẩu riêng", "kho-squash", "package.json");
        Assert.Equal(Fate.Keep, (await Find(repo, "gop-squash"))!.Fate);
    }

    [Theory]
    [InlineData("node_modules/goi")]
    [InlineData("build/_deps/goi")]
    [InlineData(".claude/worktrees/goi")]
    public async Task Another_repository_inside_keeps_the_folder(string inside)
    {
        string repo = await Seed(), path = At("kho-squash", inside);
        Directory.CreateDirectory(path);
        await Run(path, "init", "-q");
        var item = (await Find(repo, "gop-squash"))!;
        Assert.Equal(Fate.Keep, item.Fate);
        Assert.Contains("kho Git khác", item.Note);
    }

    [Fact]
    public async Task A_worktree_inside_another_keeps_the_outer_one()
    {
        string repo = await Seed();
        await Run(repo, "worktree", "add", "-q", At("kho-squash", "build", "viec"), "chua-merge");
        var item = (await Find(repo, "gop-squash"))!;
        Assert.Equal((Fate.Keep, "Có thư mục làm việc khác nằm bên trong."), (item.Fate, item.Note));
    }

    [Fact]
    public async Task An_unfinished_rebase_keeps_the_folder()
    {
        string repo = await Seed();
        var item = (await Find(repo, "gop-squash"))!;
        string place = await Run(At("kho-squash"), "rev-parse", "--absolute-git-dir");
        Directory.CreateDirectory(Path.Combine(place, "rebase-merge"));
        await Refused(item, "dở dang");
    }

    [Fact]
    public async Task A_branch_open_in_two_folders_is_kept()
    {
        string repo = await Seed();
        await Run(repo, "worktree", "add", "-q", "--force", At("kho-hai"), "gop-squash");
        Assert.Equal(Fate.Keep, (await Find(repo, "gop-squash"))!.Fate);
    }

    [Fact]
    public async Task Deleting_removes_the_folder_and_the_branch_and_the_branch_can_come_back()
    {
        string repo = await Seed();
        Write("1", "kho-squash", "node_modules", "a", "b.js");
        var item = (await Find(repo, "gop-squash"))!;
        Assert.Equal(new Removal(true, true, null), await Work.DeleteAsync(item));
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
        foreach (string name in new[] { "a.log", "b.log", "c.log", "d.log", "tam.log" }) Write("1", "kho-squash", name);
        Write("1", "kho-squash", "data", "cu.xlsx");
        var item = (await Find(repo, "gop-squash"))!;
        Assert.EndsWith("và 2 mục khác.", item.Note);

        Write("vừa viết", "kho-squash", "moi.txt");
        await Refused(item, "chưa commit");
        File.Delete(At("kho-squash", "moi.txt"));
        // Ghi chú vẫn y nguyên, nhưng tệp bên trong đã khác.
        Write("2", "kho-squash", "data", "moi.xlsx");
        await Refused(item, "vừa thay đổi");
        File.Delete(At("kho-squash", "data", "moi.xlsx"));
        File.Move(At("kho-squash", "tam.log"), At("kho-squash", "quy.log"));
        await Refused(item, "vừa thay đổi");
        File.Move(At("kho-squash", "quy.log"), At("kho-squash", "tam.log"));
        Write("2", "kho-squash", "a.log");
        await Refused(item, "vừa thay đổi");
        await Commit(At("kho-squash"), "them.txt");
        await Refused(item, "vừa thay đổi");

        // Nhánh không có thư mục cũng vậy.
        var bare = (await Find(repo, "gop-thuong"))!;
        await Run(repo, "update-ref", "refs/heads/gop-thuong", "chua-merge");
        await Refused(bare, "vừa thay đổi");
    }

    [Fact]
    public async Task Files_the_user_saw_and_still_chose_are_deleted()
    {
        string repo = await Seed();
        Write("khoá", "kho-squash", ".env");
        Write("1", "kho-squash", "node_modules", "a", "b.js");
        var item = (await Find(repo, "gop-squash"))!;
        Assert.Equal("node_modules/", item.Along);
        Assert.Null((await Work.DeleteAsync(item)).Problem);
        Assert.False(Directory.Exists(At("kho-squash")));
    }

    [Theory]
    [InlineData("status")]
    [InlineData("ls-files")]
    [InlineData("rev-parse")]
    [InlineData("worktree list")]
    [InlineData("worktree remove")]
    public async Task A_git_command_that_fails_never_means_yes(string broken)
    {
        string repo = await Seed();
        var twist = new Twist(host);
        var item = (await Find(repo, "gop-squash", twist))!;
        twist.Answer = command => command == broken ? new(-1, "", "hỏng") : null;
        var before = await host.WalkAsync(item.Folder!);
        var result = await Work.DeleteAsync(item);
        Assert.Equal((false, false), (result.BranchGone, result.FolderGone));
        Assert.NotNull(result.Problem);
        Assert.Equal(before, await host.WalkAsync(item.Folder!));
        if (broken is "status" or "ls-files" or "rev-parse") Assert.Equal(Fate.Keep, (await Find(repo, "gop-squash", twist))!.Fate);
        if (broken == "worktree list") Assert.NotNull((await Work.InspectAsync(twist, repo))!.Problem);
    }

    [Fact]
    public async Task A_warning_from_git_means_it_did_not_see_everything()
    {
        string repo = await Seed();
        // Git trả mã 0 và đầu ra “sạch” khi có thư mục nó không mở được.
        var twist = new Twist(host) { Answer = command => command == "status" ? new(0, "", "warning: could not open directory 'con/': Invalid argument") : null };
        Assert.Equal(Fate.Keep, (await Find(repo, "gop-squash", twist))!.Fate);
    }

    [Fact]
    public async Task What_cannot_be_asked_is_not_merged()
    {
        string repo = await Seed();
        // Nhánh trùng tên với PR nhưng không đứng sau nó, và lệnh hỏi quan hệ bị hỏng.
        pulls = [new(9, "chua-merge", pulls![0].Head, "main")];
        var twist = new Twist(host) { Answer = command => command == "merge-base" ? new(-1, "", "hỏng") : null };
        Assert.Null(await Find(repo, "chua-merge", twist));
        // Có origin mà không thấy nhánh chính của nó thì không lấy main trên máy thay thế.
        await Run(repo, "update-ref", "refs/remotes/origin/khac", "main");
        await Run(repo, "update-ref", "-d", "refs/remotes/origin/main");
        var report = (await Work.InspectAsync(host, repo))!;
        Assert.Empty(report.Items);
        Assert.Contains("nhánh chính", report.Problem);
        // Thư mục đã mất khỏi đĩa thì chỉ báo, không đụng nhánh.
        await Run(repo, "update-ref", "refs/remotes/origin/main", "main");
        pulls = [new(7, "gop-squash", await Run(repo, "rev-parse", "gop-squash"), "main")];
        Directory.Move(At("kho-squash"), At("cho-khac"));
        Assert.Equal((Fate.Keep, "Không thấy thư mục làm việc."), (await Find(repo, "gop-squash")) is { } lost ? (lost.Fate, lost.Note) : default);
    }

    [Fact]
    public async Task A_process_that_never_answers_or_says_nothing_is_an_error()
    {
        string[] sleep = OperatingSystem.IsWindows() ? ["ping.exe", "-n", "30", "127.0.0.1"] : ["sleep", "30"];
        string program = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, sleep[0]) : "/bin/sleep";
        Assert.False((await GitHosts.RunAsync(program, sleep[1..], 1)).Ok);
        Assert.False((await GitHosts.RunAsync(At("khong-co"), [])).Ok);
        Assert.Null(await host.WalkAsync(At("khong-co")));
        Assert.True(await host.HasAnyAsync(At("khong-co"), ["a"]));
    }

    [Fact]
    public async Task A_commit_made_while_deleting_is_put_back()
    {
        string repo = await Seed();
        var twist = new Twist(host);
        var item = (await Find(repo, "gop-thuong", twist))!;
        string newer = await Run(repo, "rev-parse", "chua-merge");
        twist.Before = async command => { if (command == "branch -D") await Run(repo, "update-ref", "refs/heads/gop-thuong", newer); };
        var result = await Work.DeleteAsync(item);
        Assert.False(result.BranchGone);
        Assert.Contains("commit mới", result.Problem);
        Assert.Equal(newer, await Run(repo, "rev-parse", "gop-thuong"));
    }

    [Fact]
    public async Task A_half_deleted_folder_is_called_that()
    {
        string repo = await Seed();
        var twist = new Twist(host);
        var item = (await Find(repo, "gop-squash", twist))!;
        twist.Before = command => { if (command == "worktree remove") File.Delete(At("kho-squash", "squash.txt")); return Task.CompletedTask; };
        twist.Answer = command => command == "worktree remove" ? new(-1, "", "quá giờ") : null;
        var result = await Work.DeleteAsync(item);
        Assert.False(result.BranchGone);
        Assert.StartsWith("Mới xoá được một phần, còn sót tệp ở", result.Problem);
        Assert.NotNull(await Find(repo, "gop-squash"));
    }

    [Fact]
    public async Task A_refusal_is_not_called_a_deletion()
    {
        string repo = await Seed();
        var twist = new Twist(host);
        var item = (await Find(repo, "gop-squash", twist))!;
        // Tệp mới hiện ra đúng lúc xoá: Git thật từ chối, mọi thứ còn nguyên.
        twist.Before = command => { if (command == "worktree remove") Write("vừa viết", "kho-squash", "moi.txt"); return Task.CompletedTask; };
        var result = await Work.DeleteAsync(item);
        Assert.Equal((false, false), (result.BranchGone, result.FolderGone));
        Assert.StartsWith("Git không xoá thư mục.", result.Problem);
        Assert.True(File.Exists(At("kho-squash", "squash.txt")));
    }

    [Fact]
    public async Task A_loose_folder_with_unknown_history_is_not_offered()
    {
        string repo = await Seed();
        await Run(At("kho-squash"), "switch", "-q", "--detach");
        pulls = [];
        var twist = new Twist(host) { Answer = command => command == "merge-base" ? new(-1, "", "hỏng") : null };
        Assert.Null(await Find(repo, null, twist));
    }

    [Fact]
    public async Task Ubuntu_is_asked_about_a_windows_folder()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Đường dẫn Windows");
        string repo = await Seed();
        var linux = new Twist(host) { InUse = true };
        var both = new LocalGit(Git, root) { Linux = linux };
        var item = (await Find(repo, "gop-squash", both))!;
        Assert.Contains("đang dùng", (await Work.DeleteAsync(item)).Problem);
        Assert.Equal("/mnt/c" + At("kho-squash")[2..].Replace('\\', '/'), Assert.Single(linux.Asked), ignoreCase: true);
        Assert.True(File.Exists(At("kho-squash", "squash.txt")));
    }

    [Fact]
    public async Task Output_held_by_a_child_is_an_error()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Dùng cmd");
        string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        Assert.False((await GitHosts.RunAsync(cmd, ["/c", "start", "/b", "ping", "-n", "6", "127.0.0.1"])).Ok);
        Assert.True((await GitHosts.RunAsync(cmd, ["/c", "echo", "a"])).Ok);
    }

    [Fact]
    public async Task A_folder_with_an_open_file_is_left_whole()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Linux cho đổi tên thư mục đang dùng");
        string repo = await Seed();
        var item = (await Find(repo, "gop-squash"))!;
        using (File.Open(At("kho-squash", "squash.txt"), FileMode.Open, FileAccess.Read, FileShare.Read)) await Refused(item, "đang dùng");
        Assert.Null((await Work.DeleteAsync(item)).Problem);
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
        Assert.Null((await Work.DeleteAsync(item)).Problem);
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

    Task Page(Func<Host, CleanupViewModel, Twist, string, Task> test) => Host.Run(async window =>
    {
        now = DateTimeOffset.UtcNow.AddDays(-1);
        string repo = await Seed();
        Write("khoá", "kho-squash", ".env");
        var twist = new Twist(host);
        window.Launcher.Hosts.Add(twist);
        window.Launcher.Pulls = pulls;
        var clean = window.Model.Launch.Cleanup;
        window.Click(window.Find<Border>("LaunchParts").GetVisualDescendants().OfType<Button>().Last());
        await Host.Until(() => clean.HasGroups && !clean.IsBusy);
        await test(window, clean, twist, repo);
    }, page: AppPage.Launch);

    [Fact]
    public Task Two_quick_clicks_delete_nothing() => Page(async (window, clean, twist, repo) =>
    {
        var button = window.Find<Button>("AskButton");
        var point = button.TranslatePoint(new(button.Bounds.Width / 2, button.Bounds.Height / 2), window.Window)!.Value;
        void Click()
        {
            window.Window.MouseDown(point, MouseButton.Left);
            window.Window.MouseUp(point, MouseButton.Left);
            Host.Settle();
        }
        Click();
        Assert.True(clean.IsAsking);
        // Cú bấm thứ hai rơi đúng vào nút Thôi.
        Click();
        Assert.False(clean.IsAsking);
        Assert.False(clean.IsBusy);
        Assert.NotNull(await Find(repo, "gop-thuong"));
    });

    [Fact]
    public Task The_page_asks_twice_and_reports_what_happened() => Page(async (window, clean, twist, repo) =>
    {
        Assert.True(window.Model.Launch.IsCleaning);
        var rows = clean.Groups.Single().Rows;
        // Mục an toàn đứng trước, mục cần xem đứng sau.
        Assert.Equal([("gop-thuong", true), ("gop-squash", false)], rows.Select(row => (row.Name, row.IsChosen)));
        Assert.Equal("Đã chọn 1 nhánh", clean.ChosenText);
        Assert.Contains("1 nhánh chưa merge", clean.Summary);
        var squash = rows[1];
        Assert.True(squash.Size > 0);
        window.Shot("launch-wide-8-clean");
        clean.Choose(false);
        Assert.False(clean.AskCommand.CanExecute(null));
        clean.Choose(true);
        Assert.Equal([true, false], rows.Select(row => row.IsChosen));

        // Chưa hỏi thì lệnh xoá không làm gì.
        await clean.DeleteAsync();
        Assert.NotNull(await Find(repo, "gop-thuong"));
        squash.IsChosen = true;
        clean.Ask();
        Host.Settle();
        Assert.StartsWith("Xoá 2 nhánh và 1 thư mục, ", clean.Question);
        Assert.Equal("gop-squash: " + squash.Note, window.Find<TextBlock>("AskWarning").Text);
        Assert.Equal("Thư mục và mọi tệp trong đó xoá hẳn, không qua Thùng rác. Nhánh lấy lại được tới khi đóng ứng dụng.", clean.Aftermath);
        window.Shot("launch-wide-9-clean-ask");
        // Đổi lựa chọn sau khi hỏi thì phải hỏi lại.
        squash.IsChosen = false;
        Assert.False(clean.IsAsking);
        squash.IsChosen = true;
        Write("vừa viết", "kho-squash", "moi.txt");
        clean.Ask();
        await clean.DeleteAsync();
        Assert.Equal("Đã xoá 1 nhánh. 1 mục chưa xoá được, xem lý do ở từng dòng.", window.Model.Toast);
        Assert.Contains("chưa commit", clean.Groups.Single().Rows.Single().Note);
        Assert.True(File.Exists(At("kho-squash", ".env")));
        Assert.Equal("Vừa xoá 1 nhánh", clean.LostTitle);
        Host.Settle();
        window.Shot("launch-wide-10-clean-lost");
        // Xử lý lý do rồi quét lại là việc tự nhiên, không được làm mất đường lấy lại nhánh.
        await clean.ScanAsync();
        Host.Settle();
        window.Click(window.Window.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && button.Content as string == "Lấy lại nhánh"));
        await Host.Until(() => !clean.HasLost);
        Assert.NotNull(await Find(repo, "gop-thuong"));

        window.Model.Launch.Add();
        Assert.False(window.Model.Launch.IsCleaning);
    });

    [Fact]
    public Task A_branch_made_again_is_no_longer_offered_back() => Page(async (window, clean, twist, repo) =>
    {
        async Task Press(string name)
        {
            window.Click(window.Window.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && button.Content as string == name));
            await Host.Until(() => !clean.IsBusy);
        }
        async Task Delete()
        {
            await Press("Xoá…");
            await Press("Xoá hẳn");
            Assert.Equal("Vừa xoá 1 nhánh", clean.LostTitle);
        }

        // Tự dựng lại nhánh bằng cách khác thì không còn gì để lấy lại, dù bấm nút ngay hay quét lại trước.
        string first = await Run(repo, "rev-parse", "gop-thuong");
        await Delete();
        await Run(repo, "branch", "gop-thuong", first);
        await Press("Lấy lại nhánh");
        Assert.Equal("Đã lấy lại 0 nhánh. gop-thuong đã có sẵn trong kho.", window.Model.Toast);
        Assert.False(clean.HasLost);
        await Press("Quét");
        await Delete();
        string second = await Run(repo, "commit-tree", "-p", "main", "-m", "viec moi", "main^{tree}");
        await Run(repo, "update-ref", "refs/remotes/origin/main", second);
        await Run(repo, "branch", "gop-thuong", second);
        await Press("Quét");
        Assert.False(clean.HasLost);

        // Tên cũ, việc mới: lấy lại đúng việc mới.
        await Delete();
        await Press("Lấy lại nhánh");
        Assert.Equal(second, await Run(repo, "rev-parse", "gop-thuong"));
        Assert.False(clean.HasLost);
    });

    /// <summary>Tên cũ nay dùng cho việc khác: mã commit cũ là đường duy nhất để lấy lại việc cũ, nên không được biến mất.</summary>
    [Fact]
    public Task A_name_used_for_other_work_does_not_hide_the_old_commit() => Page(async (window, clean, twist, repo) =>
    {
        async Task Press(string name)
        {
            window.Click(window.Window.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && button.Content as string == name));
            await Host.Until(() => !clean.IsBusy);
        }
        clean.Choose(false);
        clean.Groups.Single().Rows.Single(row => row.Name == "gop-squash").IsChosen = true;
        Host.Settle();
        await Press("Xoá…");
        await Press("Xoá hẳn");
        string old = sample.Squash;
        await Run(repo, "branch", "gop-squash", "main");
        await Press("Lấy lại nhánh");
        Assert.Equal("Đã lấy lại 0 nhánh. gop-squash nay ở commit khác. Bản cũ là " + old[..10] + ".", window.Model.Toast);
        Assert.Contains(old[..10], clean.LostText, StringComparison.Ordinal);
        await Press("Quét");
        Assert.Contains(old[..10], clean.LostText, StringComparison.Ordinal);

        // Xoá tiếp việc mới: lấy lại việc mới, mã của việc cũ vẫn còn trên trang.
        clean.Choose(false);
        clean.Groups.Single().Rows.Single(row => row.Name == "gop-squash").IsChosen = true;
        Host.Settle();
        await Press("Xoá…");
        await Press("Xoá hẳn");
        await Press("Lấy lại nhánh");
        Assert.Equal(await Run(repo, "rev-parse", "main"), await Run(repo, "rev-parse", "gop-squash"));
        Assert.Equal([old], clean.Lost.Select(item => item.Commit));

        // Trả tên về cho việc cũ thì hết chỗ phải nhớ.
        await Run(repo, "branch", "-f", "gop-squash", old);
        await Press("Quét");
        Assert.False(clean.HasLost);
    });

    /// <summary>Mỗi lệnh gửi tới nơi đang treo phải chờ hết hạn hai phút.</summary>
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public Task A_place_that_stopped_answering_is_not_asked_about_lost_branches(bool down, int commands) => Page(async (window, clean, twist, repo) =>
    {
        foreach (var row in clean.Groups.Single().Rows) row.IsChosen = true;
        clean.Ask();
        await clean.DeleteAsync();
        Assert.Equal(2, clean.Lost.Count);
        int asked = 0;
        twist.Down = down;
        twist.Answer = _ => { asked++; return new(124, "", "Quá hạn chờ."); };
        window.Click(window.Find<Button>("ScanButton"));
        await Host.Until(() => !clean.IsBusy);
        Assert.Contains("Quá hạn chờ.", clean.Summary, StringComparison.Ordinal);
        Assert.Equal((commands, 2), (asked, clean.Lost.Count));
    });

    /// <summary>Một lệnh hết hạn là đủ biết. Các nhánh còn lại của nơi đó không hỏi nữa, và vẫn còn trên trang để thử lại.</summary>
    [Theory]
    [InlineData("merge-base", 1)]
    [InlineData("branch --", 2)]
    [InlineData("rev-parse", 3)]
    public Task Getting_branches_back_stops_at_a_place_that_does_not_answer(string silent, int commands) => Page(async (window, clean, twist, repo) =>
    {
        foreach (var row in clean.Groups.Single().Rows) row.IsChosen = true;
        clean.Ask();
        await clean.DeleteAsync();
        Assert.Equal(2, clean.Lost.Count);
        int asked = 0;
        twist.Answer = command => { asked++; return command == silent ? new(-1, "", "Quá lâu không trả lời.") : new(128, "", "hỏng"); };
        Host.Settle();
        async Task Press()
        {
            window.Click(window.Window.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && button.Content as string == "Lấy lại nhánh"));
            await Host.Until(() => !clean.IsBusy);
        }
        await Press();
        Assert.Equal((commands, 2), (asked, clean.Lost.Count));
        Assert.Equal("Đã lấy lại 0 nhánh. Windows: Quá lâu không trả lời.", window.Model.Toast);
        twist.Answer = _ => null;
        await Press();
        Assert.False(clean.HasLost);
    });

    [Fact]
    public Task The_question_repeats_the_warning_and_escape_answers_no() => Page(async (window, clean, twist, repo) =>
    {
        Assert.True(window.Find<Button>("ScanButton").IsFocused);
        var rows = clean.Groups.Single().Rows;
        var ask = window.Find<Button>("AskButton");
        // Chỉ có nhánh: không nói về thư mục, không có cảnh báo.
        window.Click(ask);
        Assert.Equal(("", "Nhánh lấy lại được tới khi đóng ứng dụng."), (clean.Warning, clean.Aftermath));
        Assert.False(window.Find<TextBlock>("AskWarning").IsEffectivelyVisible);
        Assert.True(window.Find<Button>("KeepButton").IsFocused);
        window.Press(Key.Escape);
        Assert.False(clean.IsAsking);
        Assert.True(window.Model.Launch.IsCleaning);
        Assert.True(ask.IsFocused);

        clean.Choose(false);
        rows[1].IsChosen = true;
        Host.Settle();
        window.Click(ask);
        Assert.StartsWith("Có tệp ngoài Git, xoá là mất: .env", window.Find<TextBlock>("AskWarning").Text, StringComparison.Ordinal);
        rows[0].Note = "Vừa dùng.";
        rows[0].IsChosen = true;
        clean.Ask();
        Assert.Equal("2 mục có cảnh báo, xem lại trước khi xoá.", clean.Warning);
        Host.Settle();
        await StudioTests.Look(window, "launch-12-clean-ask");
        window.Press(Key.Enter);
        Assert.False(clean.IsAsking || clean.IsBusy);
        Assert.NotNull(await Find(repo, "gop-thuong"));
    });

    [Fact]
    public Task A_deletion_can_be_stopped_and_guards_the_window() => Page(async (window, clean, twist, repo) =>
    {
        foreach (var row in clean.Groups.Single().Rows) row.IsChosen = true;
        var gate = new TaskCompletionSource();
        twist.Before = command => command == "branch -D" ? gate.Task : Task.CompletedTask;
        clean.Ask();
        var deleting = clean.DeleteAsync();
        await Host.Until(() => clean.IsDeleting);
        Assert.False(clean.ChooseCommand.CanExecute(true));
        Assert.False(clean.ScanCommand.CanExecute(null));
        window.Window.Close();
        Assert.True(window.Window.IsVisible);
        Assert.Contains("Đang xoá nhánh", window.Model.Toast);
        clean.Stop();
        gate.SetResult();
        await deleting;
        Assert.Contains("Đã dừng, còn 1 mục.", window.Model.Toast);
        Assert.Equal(["gop-thuong"], clean.Lost.Select(item => item.Branch));
        Assert.True(Directory.Exists(At("kho-squash")));
    });

    /// <summary>Windows không cho đổi tên thư mục khi bên trong có chỗ đang được theo dõi, mà chỗ đó là do trang Tệp mở.</summary>
    [Fact]
    public Task A_folder_open_on_the_files_page_can_still_be_deleted() => Page(async (window, clean, twist, repo) =>
    {
        Write("1", "kho-squash", "node_modules", "a", "b.js");
        await clean.ScanAsync();
        var files = window.Model.Files;
        await files.GoAsync(At("kho-squash", "node_modules", "a"));
        Assert.Null(files.Current.Problem);
        foreach (var row in clean.Groups.Single().Rows) row.IsChosen = row.Name == "gop-squash";
        clean.Ask();
        await clean.DeleteAsync();
        Assert.DoesNotContain("chưa xoá được", window.Model.Toast, StringComparison.Ordinal);
        Assert.False(Directory.Exists(At("kho-squash")));
        // Trang Tệp không được giữ danh sách của thư mục đã mất.
        await Host.Until(() => files.Current.Problem is not null);
    });

    [Fact]
    public Task A_branch_already_gone_can_come_back_even_when_the_rest_failed() => Page(async (window, clean, twist, repo) =>
    {
        // Thư mục còn sót tệp thì dừng ở đó, nhánh vẫn còn.
        twist.Gone = false;
        foreach (var row in clean.Groups.Single().Rows) row.IsChosen = row.Name == "gop-squash";
        clean.Ask();
        await clean.DeleteAsync();
        Assert.Contains("còn sót tệp", clean.Groups.Single().Rows.Single(row => row.Name == "gop-squash").Note);
        Assert.NotNull(await Find(repo, "gop-squash"));
        Assert.StartsWith("Chưa xoá trọn mục nào.", window.Model.Toast);

        // Thư mục đã mất mà nhánh còn thì phải nói cả hai.
        twist.Gone = null;
        await Run(repo, "worktree", "add", "-q", At("kho-squash"), "gop-squash");
        await clean.ScanAsync();
        twist.Answer = command => command == "branch -D" ? new(-1, "", "packed-refs.lock") : null;
        foreach (var row in clean.Groups.Single().Rows) row.IsChosen = row.Name == "gop-squash";
        clean.Ask();
        await clean.DeleteAsync();
        Assert.StartsWith("Đã xoá thư mục. Git không xoá nhánh.", clean.Groups.Single().Rows.Single(row => row.Name == "gop-squash").Note);

        twist.Answer = _ => throw new InvalidOperationException("nổ");
        await clean.ScanAsync();
        Assert.Contains("nổ", clean.Summary);
        Assert.False(clean.IsBusy);
    });

    [Fact]
    public void Linux_disks_sit_beside_the_windows_drives()
    {
        var disks = WslDisks.Find();
        Assert.SkipWhen(disks.Count == 0, "Máy này không có WSL");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var drives = new LocalFiles().Drives();
        // Kể cả khi có ổ mạng mất kết nối.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
        Assert.All(disks, disk => Assert.Contains(drives, drive => drive.Name == disk.Name && drive.Path == @"\\wsl.localhost\" + disk.Name));
    }

    [Fact]
    public async Task The_same_rules_hold_inside_linux()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("XE_REAL_WSL") == "1", "Cần XE_REAL_WSL=1");
        string name = "/tmp/xe-don-" + Guid.NewGuid().ToString("N")[..8];
        var linux = new WslGit("Ubuntu", name);
        Task<string> Go(string folder, params string[] arguments) => Run(linux, folder, arguments);
        await Go("/tmp", "init", "-q", "-b", "main", name + "/kho có dấu");
        string repo = Assert.Single(await linux.FindAsync());
        Assert.Equal(name + "/kho có dấu", repo);
        try
        {
            await Go(repo, "commit", "-q", "--allow-empty", "-m", "a");
            await Go(repo, "worktree", "add", "-q", "-b", "xong", name + "/kho's xong");
            var item = Assert.Single((await Work.InspectAsync(linux, repo))!.Items);
            Assert.Equal(("xong", name + "/kho's xong", Fate.Ready), (item.Branch, item.Folder, item.Fate));
            Assert.True(item.Files!.Size > 0);
            Assert.False(await linux.InUseAsync(item.Folder!));
            // Một chương trình đang đứng trong thư mục, và lệnh hỏng, đều là “đang dùng”.
            using (var inside = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("wsl.exe", ["-d", "Ubuntu", "--cd", item.Folder!, "--exec", "sleep", "4"]) { CreateNoWindow = true })!)
            {
                await Task.Delay(1500, TestContext.Current.CancellationToken);
                Assert.True(await linux.InUseAsync(item.Folder!));
                await inside.WaitForExitAsync(TestContext.Current.CancellationToken);
            }
            await Go(name, "init", "-q", item.Folder + "/node_modules/goi.git", "--bare");
            Assert.Equal("node_modules/goi.git", (await linux.WalkAsync(item.Folder!))!.Nested);
            Assert.Equal(Fate.Keep, (await Work.InspectAsync(linux, repo))!.Items.Single().Fate);
            Assert.False((await Work.DeleteAsync(item)).FolderGone);
            Directory.Delete(@"\\wsl.localhost\Ubuntu" + item.Folder!.Replace('/', '\\') + @"\node_modules", true);
            Assert.Null(await linux.WalkAsync(name + "/khong-co"));
            Assert.True(await linux.HasAnyAsync(name + "/khong-co", ["a"]));
            Assert.False((await new WslGit("Khong-Co-Ban-Nay").GitAsync(repo, "status")).Ok);
            Assert.Equal(new Removal(true, true, null), await Work.DeleteAsync(item));
            Assert.Null(await Work.InspectAsync(linux, repo));
        }
        finally { Directory.Delete(@"\\wsl.localhost\Ubuntu" + name.Replace('/', '\\'), true); }
    }
}
