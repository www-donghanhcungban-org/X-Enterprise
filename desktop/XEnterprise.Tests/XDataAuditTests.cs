using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.Win32.SafeHandles;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

// Kho tạm mất, đường dẫn dài, thư mục không đọc được, tệp trùng tên và bản sao riêng của Studio.
[Collection("ui")]
public sealed class XDataAuditTests
{
    const string Projects = @"x-workspaces\Projects";

    static async Task Vault(Func<XDataRoot, XDataRoot.Location, string, Task> test)
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory("xe-audit-").FullName;
        try
        {
            var store = new XDataRoot(Path.Combine(temp, "profile"));
            await test(store, store.Create(Path.Combine(temp, "x-workspaces")), temp);
        }
        finally { Directory.Delete(temp, true); }
    }

    static string Folder(XDataRoot.Location root, params string[] parts) =>
        Directory.CreateDirectory(Path.Combine([root.Path, "Projects", .. parts])).FullName;

    static void Away(XDataRoot.Location root, Action test)
    {
        Directory.Move(root.Path, root.Path + "-rút ổ");
        try { test(); }
        finally { Directory.Move(root.Path + "-rút ổ", root.Path); }
    }

    /// <summary>Tab còn đọc dở thì thư mục tạm chưa xóa được.</summary>
    static Task Quiet(FilesViewModel model) => Host.Until(() => !model.Tabs.Any(tab => tab.IsLoading));

    // ---- Ghim và tab khi kho tạm mất ----

    [Fact]
    public Task Pins_and_tabs_survive_a_start_without_the_vault() => Host.Run(_ => Vault(async (store, root, temp) =>
    {
        Folder(root, "DA01");
        string project = Projects + @"\DA01";
        var settings = new Settings { Tabs = [temp, "", project], Tab = 2, Pins = [temp, project] };
        FilesViewModel Open() => new(new VaultBrowser(store), settings, () => { }, (_, _, _) => { });
        Away(root, () =>
        {
            using var model = Open();
            // Vẫn hiện, bấm vào mới báo chưa mở được.
            Assert.Equal(["", project], model.Tabs.Select(tab => tab.Path));
            Assert.Equal(["", project], model.Places.OfType<Place>().Select(place => place.Path));
            Assert.Equal([project], settings.Pins);
            // Mở thêm tab là lúc danh sách tab được ghi lại.
            model.NewTab();
            Assert.Equal(["", project, ""], settings.Tabs);
        });
        using (var model = Open())
        {
            Assert.Equal(["", project, ""], model.Tabs.Select(tab => tab.Path));
            Assert.Contains(model.Places.OfType<Place>(), place => place.Path == project);
            await Quiet(model);
        }
    }));

    /// <summary>settings.json của 0.6.0: ghim và tab là đường dẫn thật, chưa có TabRoots.</summary>
    static string OldSettings(string folder, string note) => new System.Text.Json.Nodes.JsonObject
    {
        ["Instructions"] = note,
        ["Tabs"] = new System.Text.Json.Nodes.JsonArray(folder, ""),
        ["Tab"] = 0,
        ["Pins"] = new System.Text.Json.Nodes.JsonArray(folder),
    }.ToJsonString();

    [Fact]
    public Task Old_pins_and_tabs_are_copied_once_before_they_are_dropped() => Host.Run(_ => Vault(async (store, root, temp) =>
    {
        string state = Directory.CreateDirectory(Path.Combine(temp, "state")).FullName;
        string file = Path.Combine(state, "settings.json"), copy = Path.Combine(state, "settings.truoc-x-workspaces.json");
        string first = OldSettings(temp, "lần đầu"), second = OldSettings(temp, "lần sau");
        async Task Open()
        {
            var storage = new Storage(state);
            var settings = storage.LoadSettings();
            using var model = new FilesViewModel(new VaultBrowser(store), settings, () => Assert.True(storage.Save(settings)), (_, _, _) => { });
            model.NewTab();
            await Quiet(model);
        }
        File.WriteAllText(file, first);
        await Open();
        Assert.Empty(new Storage(state).LoadSettings().Pins);
        Assert.True(File.Exists(copy), "Không có bản sao của cài đặt cũ");
        Assert.Equal(first, File.ReadAllText(copy));
        // Mở lại bình thường, rồi quay về bản cũ và nâng lần nữa: bản sao đầu tiên vẫn nguyên.
        await Open();
        File.WriteAllText(file, second);
        await Open();
        Assert.Equal(first, File.ReadAllText(copy));
        Assert.Equal([file, copy], Directory.GetFiles(state).Order(StringComparer.Ordinal));
    }));

    /// <summary>Mở cả ứng dụng với cài đặt đó, trả về câu báo lúc mở.</summary>
    static async Task<string?> Told(Host host, XDataRoot store, string state, AppPage? module = null)
    {
        var model = ((App)Avalonia.Application.Current!).Compose(new FakeChat(), new Storage(state), new FakeSystem(), new VaultBrowser(store),
            new FakeStudio { Folder = state }, new XEnterprise.Launch.ProjectBook(host.LaunchFolder), new FakeLauncher(), module);
        string? told = model.Toast;
        await Quiet(model.Files);
        return told;
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppPage.Studio)]
    public Task Dropping_old_pins_and_tabs_is_told_once_with_the_name_of_the_copy(AppPage? module) => Host.Run(host => Vault(async (store, _, temp) =>
    {
        string state = Directory.CreateDirectory(Path.Combine(temp, "state")).FullName;
        string file = Path.Combine(state, "settings.json"), copy = Path.Combine(state, "settings.truoc-x-workspaces.json"), old = OldSettings(temp, "cũ");
        File.WriteAllText(file, old);

        string told = await Told(host, store, state, module) ?? "";
        Assert.Contains("settings.truoc-x-workspaces.json", told, StringComparison.Ordinal);
        Assert.Contains(state, told, StringComparison.Ordinal);
        // Câu báo nêu tên tệp thì tệp đó phải có rồi, dù người dùng chưa bấm gì.
        Assert.Equal(old, File.ReadAllText(copy));
        Assert.Null(await Told(host, store, state, module));

        // Quay về bản cũ rồi nâng lần nữa: bản sao vẫn là của lần đầu, nên không được nói là vừa giữ lại.
        File.WriteAllText(file, OldSettings(temp, "lần sau"));
        string again = await Told(host, store, state, module) ?? "";
        Assert.Contains("lần nâng cấp đầu", again, StringComparison.Ordinal);
        Assert.Null(await Told(host, store, state, module));
    }));

    [Fact]
    public Task Nothing_is_called_kept_when_the_copy_could_not_be_made() => Host.Run(host => Vault(async (store, _, temp) =>
    {
        string state = Directory.CreateDirectory(Path.Combine(temp, "state")).FullName;
        string copy = Directory.CreateDirectory(Path.Combine(state, "settings.truoc-x-workspaces.json")).FullName;
        File.WriteAllText(Path.Combine(state, "settings.json"), OldSettings(temp, "cũ"));
        Assert.StartsWith("Không ghi được vào", await Told(host, store, state), StringComparison.Ordinal);
        Directory.Delete(copy);
        Assert.Contains("settings.truoc-x-workspaces.json", await Told(host, store, state), StringComparison.Ordinal);
    }));

    [Fact]
    public Task A_damaged_old_file_tells_about_both_copies() => Host.Run(host => Vault(async (store, _, temp) =>
    {
        string state = Directory.CreateDirectory(Path.Combine(temp, "state")).FullName;
        File.WriteAllText(Path.Combine(state, "settings.json"), OldSettings(temp, "cũ").Replace("\"Tab\":0", "\"Tab\":\"hỏng\"", StringComparison.Ordinal));
        string told = await Told(host, store, state) ?? "";
        Assert.Contains("settings.hong-", told, StringComparison.Ordinal);
        Assert.Contains("settings.truoc-x-workspaces.json", told, StringComparison.Ordinal);
        Assert.Null(await Told(host, store, state));
    }));

    [Fact]
    public Task Settings_are_not_overwritten_while_the_old_pins_cannot_be_copied() => Vault((_, _, temp) =>
    {
        string state = Directory.CreateDirectory(Path.Combine(temp, "state")).FullName, file = Path.Combine(state, "settings.json");
        string copy = Directory.CreateDirectory(Path.Combine(state, "settings.truoc-x-workspaces.json")).FullName, old = OldSettings(temp, "giữ");
        File.WriteAllText(file, old);
        var storage = new Storage(state);
        var settings = storage.LoadSettings();
        settings.Pins.Clear();
        Assert.False(storage.Save(settings));
        Assert.Equal(old, File.ReadAllText(file));
        Directory.Delete(copy);
        Assert.True(storage.Save(settings));
        Assert.Equal(old, File.ReadAllText(copy));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Settings_with_only_vault_folders_leave_no_copy() => Vault((_, _, temp) =>
    {
        string state = Path.Combine(temp, "state");
        Assert.True(new Storage(state).Save(new Settings { Tabs = ["", Projects], Pins = [@"X-Data\Office"] }));
        var storage = new Storage(state);
        Assert.True(storage.Save(storage.LoadSettings()));
        Assert.Equal("settings.json", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(state))));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_open_tab_is_still_current_after_an_unreachable_one_before_it() => Host.Run(_ => Vault(async (store, root, temp) =>
    {
        Folder(root, "DA01");
        string project = Projects + @"\DA01", gone = Projects + @"\DA02";
        var settings = new Settings { Tabs = [temp, gone, project, ""], Tab = 2, Beside = 3 };
        using var model = new FilesViewModel(new VaultBrowser(store), settings, () => { }, (_, _, _) => { });
        Assert.Equal(project, model.Current.Path);
        Assert.Equal("", model.Other?.Path);
        // Tệp cài đặt ghi lúc này, chưa ai đụng tới tab, vẫn phải chỉ đúng tab.
        Assert.Equal(project, settings.Tabs[settings.Tab]);
        Assert.Equal("", settings.Tabs[settings.Beside]);
        Assert.Contains(gone, settings.Tabs);
        Assert.DoesNotContain(temp, settings.Tabs);
        await Quiet(model);
    }));

    // ---- Bản sao riêng ----

    static string Staged(string data, string file, int days)
    {
        var folder = Directory.CreateDirectory(Path.Combine(data, "xdata-imports", Guid.NewGuid().ToString("N")));
        string path = Path.Combine(folder.FullName, file);
        File.WriteAllText(path, "x");
        folder.CreationTimeUtc = DateTime.UtcNow.AddDays(-days);
        return path;
    }

    [Fact]
    public Task Copies_a_draft_points_to_are_kept_and_the_rest_is_cleaned_at_startup()
    {
        if (!OperatingSystem.IsWindows()) return Task.CompletedTask;
        string kept = "", after = "", old = "", fresh = "", data = "";
        return Host.Run(_ => Vault((store, root, _) =>
        {
            Assert.True(File.Exists(kept));
            Assert.True(File.Exists(after));
            Assert.True(File.Exists(fresh));
            Assert.False(Directory.Exists(Path.GetDirectoryName(old)));

            // Bài đã lưu thì nháp mất, nhưng trình soạn còn mở vẫn dùng ảnh.
            new Storage(data).DeleteDraft();
            File.WriteAllText(Path.Combine(root.Path, "Projects", "nhạc.mp3"), "nhạc");
            string staging = Path.Combine(data, "xdata-imports");
            var source = store.SelectFile(store.SelectFolder(root, "Projects"), "nhạc.mp3");
            string music = VaultPick.Stage(store, source, staging);
            Assert.True(File.Exists(kept));

            // Nhạc và mẫu giọng chỉ nằm trong phiên: ứng dụng mở nhiều ngày vẫn phải còn.
            Directory.SetCreationTimeUtc(Path.GetDirectoryName(music)!, DateTime.UtcNow.AddDays(-3));
            VaultPick.Stage(store, source, staging);
            Assert.True(File.Exists(music));
            return Task.CompletedTask;
        }), prepare: host =>
        {
            data = host.Folder;
            (kept, after, old, fresh) = (Staged(data, "ảnh.png", 9), Staged(data, "sau.png", 9), Staged(data, "bỏ.png", 9), Staged(data, "mới.png", 0));
            Assert.True(new Storage(data).Save(new StoredDraft { Title = "Bài", Scenes = [new() { Image = kept, After = after }] }));
        });
    }

    [Theory]
    [InlineData("bai-dang-soan.json")]
    [InlineData("bai-dang-soan.hong-20270101-000000-000.json")]
    public Task Copies_named_in_a_damaged_draft_are_kept(string draft)
    {
        if (!OperatingSystem.IsWindows()) return Task.CompletedTask;
        string kept = "", old = "";
        return Host.Run(_ =>
        {
            Assert.True(File.Exists(kept));
            Assert.False(File.Exists(old));
        }, prepare: host =>
        {
            (kept, old) = (Staged(host.Folder, "ảnh.png", 9), Staged(host.Folder, "bỏ.png", 9));
            File.WriteAllText(Path.Combine(host.Folder, draft), "{\"Scenes\":[{\"Image\":" + System.Text.Json.JsonSerializer.Serialize(kept));
        });
    }

    [Fact]
    public Task Nothing_is_cleaned_while_the_draft_cannot_be_read() => Host.Run(host => Vault((store, root, _) =>
    {
        string old = Staged(host.Folder, "ảnh.png", 9);
        File.WriteAllText(Path.Combine(root.Path, "Projects", "a.png"), "a");
        var source = store.SelectFile(store.SelectFolder(root, "Projects"), "a.png");
        using (new FileStream(Path.Combine(host.Folder, "bai-dang-soan.json"), FileMode.Create, FileAccess.Write, FileShare.None))
            VaultPick.Stage(store, source, Path.Combine(host.Folder, "xdata-imports"));
        Assert.True(File.Exists(old));
        VaultPick.Stage(store, source, Path.Combine(host.Folder, "xdata-imports"));
        Assert.False(File.Exists(old));
        return Task.CompletedTask;
    }));

    // ---- Đường dẫn dài ----

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, nint security, uint disposition, uint flags, nint template);

    [Fact]
    public Task Paths_longer_than_260_characters_work_in_every_operation() => Vault((store, root, temp) =>
    {
        string name = new('a', 60), last = new string('b', 60) + ".txt";
        string[] parts = ["Projects", name, name, name, name];
        string folder = Folder(root, parts[1..]), path = Path.Combine(folder, last);
        File.WriteAllText(path, "dài");
        using (var raw = CreateFileW(path, 0x80, FileShare.ReadWrite, 0, 3, 0, 0))
            if (!raw.IsInvalid)
            {
                // dotnet.exe tự nhận đường dẫn dài, X-Enterprise.exe thì không, nên chạy thẳng ở đây sẽ che mất lỗi.
                // Chạy lại bài này bằng tệp chạy của bộ kiểm, cùng loại với tệp chạy của ứng dụng.
                string exe = Path.ChangeExtension(typeof(XDataAuditTests).Assembly.Location, ".exe");
                Assert.False(string.Equals(Environment.ProcessPath, exe, StringComparison.OrdinalIgnoreCase), "Tệp chạy của bộ kiểm cũng nhận đường dẫn dài nên không kiểm được.");
                var start = new ProcessStartInfo(exe) { RedirectStandardOutput = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
                start.ArgumentList.Add("-method");
                start.ArgumentList.Add(typeof(XDataAuditTests).FullName + "." + nameof(Paths_longer_than_260_characters_work_in_every_operation));
                start.Environment["DOTNET_ROOT"] = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
                using var child = Process.Start(start)!;
                string output = child.StandardOutput.ReadToEnd();
                Assert.True(child.WaitForExit(60_000));
                Assert.True(child.ExitCode == 0 && output.Contains("Total: 1", StringComparison.Ordinal), output);
                return Task.CompletedTask;
            }

        Assert.Equal([last], store.List(root, parts).Select(entry => entry.Name));
        var at = store.SelectFolder(root, parts);
        var file = store.SelectFile(at, last);
        Assert.Equal("dài", Encoding.UTF8.GetString(store.Read(file, 100)));
        string made = new string('c', 60) + ".txt", moved = new string('d', 60) + ".txt";
        store.CreateFile(at, made, [1]);
        store.Move(store.SelectFile(at, made), at, moved);
        store.Copy(store.SelectFile(at, moved), at, made);
        store.Delete(store.SelectFile(at, moved));
        Assert.Null(store.Import(at, [Path.Combine(temp, "profile", "xdata-location.json")]));
        Assert.Equal([last, made, "xdata-location.json"], Directory.EnumerateFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        var browser = new VaultBrowser(store);
        string place = @"x-workspaces\" + string.Join('\\', parts);
        Assert.True(browser.FolderExists(place));
        Assert.True(browser.FileExists(place + @"\" + last));

        // Kho đặt sẵn ở chỗ sâu.
        string parent = temp;
        while (parent.Length < 260) parent = Path.Combine(parent, name);
        Directory.CreateDirectory(parent);
        var deep = new XDataRoot(Path.Combine(temp, "profile-2"));
        var second = deep.Create(Path.Combine(parent, "x-workspaces"));
        Assert.Equal(4, deep.List(second, []).Length);
        return Task.CompletedTask;
    });

    // ---- Tìm sâu ----

    [Fact]
    public Task Deep_search_skips_an_unreadable_folder_and_says_so() => Host.Run(_ => Vault(async (store, root, _) =>
    {
        if (!OperatingSystem.IsWindows()) return;
        File.WriteAllText(Path.Combine(Folder(root, "A khoá"), "bản 1.pdf"), "");
        File.WriteAllText(Path.Combine(Folder(root, "B mở", "sâu"), "bản 2.pdf"), "");
        var locked = new DirectoryInfo(Folder(root, "A khoá"));
        using var user = WindowsIdentity.GetCurrent();
        var rule = new FileSystemAccessRule(user.User!, FileSystemRights.ListDirectory | FileSystemRights.Traverse, AccessControlType.Deny);
        var acl = locked.GetAccessControl();
        acl.AddAccessRule(rule);
        locked.SetAccessControl(acl);
        try
        {
            using var privileges = new BackupPrivileges();
            var settings = new Settings { Tabs = [Projects] };
            using var model = new FilesViewModel(new VaultBrowser(store), settings, () => { }, (_, _, _) => { });
            await Host.Until(() => model.Current.Items.Count == 2);
            model.Current.Deep = true;
            model.Current.Filter = "pdf";
            await Host.Until(() => !model.Current.IsSearching);
            Assert.Null(model.Current.Problem);
            Assert.Equal("bản 2.pdf", Assert.Single(model.Current.Items).Name);
            Assert.Equal("1 kết quả  ·  bỏ qua 1 thư mục không đọc được", model.Current.Status);

            // Lượt sau không gặp thư mục đó thì thôi báo.
            await model.GoAsync(Projects + @"\B mở");
            model.Current.Filter = "pdf";
            await Host.Until(() => !model.Current.IsSearching);
            Assert.Equal("1 kết quả", model.Current.Status);
        }
        finally
        {
            acl.RemoveAccessRule(rule);
            locked.SetAccessControl(acl);
        }
    }));

    [Fact]
    public Task Deep_search_still_stops_when_the_vault_is_lost() => Vault(async (store, root, _) =>
    {
        File.WriteAllText(Path.Combine(Folder(root, "A"), "một.pdf"), "");
        File.WriteAllText(Path.Combine(Folder(root, "A", "B"), "hai.pdf"), "");
        var browser = new VaultBrowser(store);
        int seen = 0;
        var error = await Assert.ThrowsAsync<FileProblem>(async () =>
        {
            await foreach (var _ in browser.FindAsync(Projects, "pdf", false, TestContext.Current.CancellationToken))
                if (++seen == 1) Directory.Move(root.Path, root.Path + "-mất");
        });
        Assert.Equal(1, seen);
        Assert.StartsWith("Không thể truy cập mục này.", error.Message, StringComparison.Ordinal);
    });

    [Theory]
    [InlineData("bao on")]
    [InlineData("BẢO ÔN")]
    [InlineData("duong")]
    public Task Deep_search_ignores_accents(string typed) => Vault(async (store, root, _) =>
    {
        // Tên ghi bằng dấu rời, như tệp chép từ máy Mac.
        File.WriteAllText(Path.Combine(Folder(root, "DA01"), "Bảo ôn đường ống.pdf".Normalize(NormalizationForm.FormD)), "");
        var hits = new List<FileItem>();
        await foreach (var batch in new VaultBrowser(store).FindAsync(Projects, typed, false, TestContext.Current.CancellationToken)) hits.AddRange(batch);
        Assert.Single(hits);
    });

    // ---- Kiểm một đường dẫn ----

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetShortPathNameW(string path, StringBuilder name, uint length);

    [Fact]
    public Task Checking_a_path_accepts_exactly_what_the_listing_shows() => Vault((store, root, temp) =>
    {
        string folder = Folder(root, "Công trình dài tên");
        File.WriteAllText(Path.Combine(folder, "tệp.txt"), "");
        File.WriteAllText(Path.Combine(folder, "ẩn.txt"), "");
        File.SetAttributes(Path.Combine(folder, "ẩn.txt"), FileAttributes.Hidden);
        Directory.CreateDirectory(Path.Combine(folder, "hệ thống")).Attributes |= FileAttributes.System;
        File.WriteAllText(Path.Combine(folder, "hệ thống", "trong.txt"), "");
        string junction = Path.Combine(folder, "nối");
        using (var link = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", junction, temp]) { CreateNoWindow = true, RedirectStandardOutput = true })!) link.WaitForExit();
        Assert.True(Directory.Exists(junction));
        var browser = new VaultBrowser(store);
        string at = Projects + @"\Công trình dài tên";

        Assert.True(browser.FolderExists(""));
        Assert.False(browser.FileExists(""));
        Assert.True(browser.FolderExists(Projects));
        Assert.True(browser.FolderExists(at));
        Assert.False(browser.FileExists(at));
        Assert.True(browser.FileExists(at + @"\tệp.txt"));
        Assert.False(browser.FolderExists(at + @"\tệp.txt"));
        foreach (string hidden in new[] { at + @"\ẩn.txt", at + @"\hệ thống", at + @"\hệ thống\trong.txt", at + @"\nối", at + @"\nối\profile",
            at + @"\TỆP.txt", at.Replace("Công", "công", StringComparison.Ordinal), at + @"\không có", @"x-workspaces\Temp", @"x-workspaces\Models", at + @"\tệp.txt\x", at + @"\*" })
            Assert.False(browser.FolderExists(hidden) || browser.FileExists(hidden), hidden);
        // Tên ngắn kiểu cũ trỏ cùng thư mục nhưng không phải tên trong danh sách.
        var alias = new StringBuilder(600);
        if (GetShortPathNameW(folder, alias, 600) > 0 && Path.GetFileName(alias.ToString()) is var shortName && shortName != "Công trình dài tên")
            Assert.False(browser.FolderExists(Projects + @"\" + shortName));
        Away(root, () => Assert.False(browser.FolderExists(at)));
        Assert.True(browser.FolderExists(at));
        // Xóa điểm nối trước, để dọn thư mục tạm không đi vòng.
        Directory.Delete(junction);
        return Task.CompletedTask;
    });

    // ---- Xem trước và trùng tên ----

    [Fact]
    public Task Text_previews_read_utf16_and_the_start_of_large_files() => Vault(async (store, root, _) =>
    {
        string folder = Folder(root, "DA01"), at = Projects + @"\DA01";
        File.WriteAllText(Path.Combine(folder, "a.csv"), "Bảo ôn", Encoding.Unicode);
        File.WriteAllText(Path.Combine(folder, "b.txt"), "Đầu tệp\n" + string.Concat(Enumerable.Repeat("dòng có dấu ế\n", 40_000)));
        File.WriteAllText(Path.Combine(folder, "c.txt"), "");
        File.WriteAllBytes(Path.Combine(folder, "d.txt"), [1, 0, 2, 0, 3]);
        var browser = new VaultBrowser(store);
        var items = await browser.ListAsync(at, TestContext.Current.CancellationToken);
        Task<Preview> Show(string name) => browser.PreviewAsync(items.Single(item => item.Name == name), TestContext.Current.CancellationToken);
        Assert.Equal("Bảo ôn", (await Show("a.csv")).Text);
        Assert.StartsWith("Đầu tệp\ndòng có dấu ế\n", (await Show("b.txt")).Text, StringComparison.Ordinal);
        Assert.Equal("Tệp này trống.", (await Show("c.txt")).Note);
        var binary = await Show("d.txt");
        Assert.Null(binary.Text);
        Assert.NotNull(binary.Note);
    });

    [Fact]
    public Task A_taken_name_is_reported_as_taken() => Vault(async (store, root, _) =>
    {
        string folder = Folder(root, "DA01"), at = Projects + @"\DA01";
        File.WriteAllText(Path.Combine(folder, "a.txt"), "a");
        File.WriteAllText(Path.Combine(folder, "b.txt"), "b");
        var browser = new VaultBrowser(store);
        const string taken = "Đã có mục trùng tên trong thư mục này. Hãy chọn tên khác.";
        Assert.Equal(taken, Assert.Throws<FileProblem>(() => browser.Rename(at + @"\a.txt", "b.txt")).Message);
        Assert.Equal(taken, (await Assert.ThrowsAsync<FileProblem>(() => browser.TransferAsync([at + @"\a.txt"], at, false, 0))).Message);
        Assert.Equal(("a", "b"), (File.ReadAllText(Path.Combine(folder, "a.txt")), File.ReadAllText(Path.Combine(folder, "b.txt"))));
        Assert.Equal(2, Directory.GetFileSystemEntries(folder).Length);
        // Tên hỏng vẫn là lỗi truy cập như cũ.
        Assert.NotEqual(taken, Assert.Throws<FileProblem>(() => browser.Rename(at + @"\a.txt", "..")).Message);
    });

    // ---- Hộp chọn ----

    static Button[] Buttons(Window window) => [.. window.GetVisualDescendants().OfType<Button>()];

    static void Press(Window window, string text)
    {
        Buttons(window).Single(b => b.Content as string == text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Host.Settle();
    }

    [Fact]
    public Task A_large_folder_is_read_off_the_ui_thread_and_only_visible_rows_are_built() => Host.Run(host => Vault((store, root, _) =>
    {
        string folder = Folder(root, "DA01");
        for (int i = 0; i < 1000; i++) File.WriteAllText(Path.Combine(folder, $"tệp {i:0000}.txt"), "");
        var picker = new XDataWindow(store) { Extensions = [".txt"], Project = "DA01" };
        picker.Show(host.Window);
        // Chưa chạy vòng giao diện nào thì danh sách chưa thể về.
        Assert.True(picker.IsReading);
        Host.Settle();
        Host.Listed(picker);
        Assert.Contains(Buttons(picker), b => b.Content as string == "tệp 0000.txt");
        Assert.InRange(Buttons(picker).Length, 5, 100);
        var scroll = picker.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Content is ItemsControl);
        scroll.Offset = new(0, scroll.Extent.Height);
        Host.Settle();
        scroll.Offset = new(0, scroll.Extent.Height);
        Host.Settle();
        Assert.Contains(Buttons(picker), b => b.Content as string == "tệp 0999.txt");
        picker.Close();
        return Task.CompletedTask;
    }));

    [Theory]
    [InlineData("replaced")]
    [InlineData("gone")]
    public Task A_file_changed_after_it_was_listed_is_not_picked(string change) => Host.Run(host => Vault(async (store, root, _) =>
    {
        string path = Path.Combine(Folder(root, "DA01"), "a.txt");
        File.WriteAllText(path, "gốc");
        var picker = new XDataWindow(store) { Extensions = [".txt"], Project = "DA01" };
        var picking = picker.ShowDialog<XDataRoot.FileRef?>(host.Window);
        Host.Settle();
        Host.Listed(picker);
        File.Move(path, path + ".cũ");
        if (change == "replaced") File.WriteAllText(path, "bị tráo");
        Press(picker, "a.txt");
        Assert.True(picker.IsVisible);
        Assert.Contains(picker.GetVisualDescendants().OfType<TextBlock>(), block => block.Text?.StartsWith("Chưa chọn được tệp này.", StringComparison.Ordinal) == true);

        Press(picker, "Làm mới");
        Host.Listed(picker);
        if (change == "gone") { Assert.DoesNotContain(Buttons(picker), b => b.Content as string == "a.txt"); picker.Close(); return; }
        Press(picker, "a.txt");
        Assert.Equal("bị tráo", Encoding.UTF8.GetString(store.Read(Assert.IsType<XDataRoot.FileRef>(await picking), 100)));
    }));

    [Fact]
    public Task The_last_folder_clicked_wins_and_a_closed_box_stays_closed() => Host.Run(host => Vault(async (store, root, _) =>
    {
        Folder(root, "A", "trong A");
        Folder(root, "B", "trong B");
        var picker = new XDataWindow(store) { Extensions = [".txt"] };
        picker.Show(host.Window);
        Host.Settle();
        Host.Listed(picker);
        Press(picker, "Projects   ›");
        Host.Listed(picker);
        var (a, b) = (Buttons(picker).Single(x => x.Content as string == "A   ›"), Buttons(picker).Single(x => x.Content as string == "B   ›"));
        a.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Host.Listed(picker);
        Assert.Contains(Buttons(picker), x => x.Content as string == "trong B   ›");
        Assert.DoesNotContain(Buttons(picker), x => x.Content as string == "trong A   ›");

        Buttons(picker).Single(x => x.Content as string == "Lên một cấp").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        picker.Close();
        Assert.False(picker.IsReading);
        // Đóng hộp chỉ bỏ kết quả. Lượt đọc nền vẫn giữ xdata-location.json tới khi xong.
        await Host.Until(() => picker.Reads == 0);
        Assert.False(picker.IsReading);
    }));
}
