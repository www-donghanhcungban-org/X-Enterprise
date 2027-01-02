using System.Security.AccessControl;
using System.Security.Principal;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using XEnterprise.Services;
using XEnterprise.Views;
using XEnterprise.ViewModels;

namespace XEnterprise.Tests;

[Collection("ui")]
public sealed class XDataRootTests
{
    [Fact]
    public Task Project_picker_cannot_go_to_siblings_and_refuses_a_late_selection() => Host.Run(async host =>
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory("xe-project-").FullName;
        try
        {
            var store = new XDataRoot(Path.Combine(temp, "profile"));
            var root = store.Create(Path.Combine(temp, "x-workspaces"));
            var project = Directory.CreateDirectory(Path.Combine(root.Path, "Projects", "A"));
            Directory.CreateDirectory(Path.Combine(root.Path, "Projects", "B"));
            File.WriteAllText(Path.Combine(project.FullName, "demo.pdf"), "fake");
            var picker = new XDataWindow(store) { Project = "A", Extensions = [".pdf"] };
            var pending = picker.ShowDialog<XDataRoot.FileRef?>(host.Window);
            Host.Settle();
            Host.Listed(picker);
            var buttons = picker.GetVisualDescendants().OfType<Button>().ToArray();
            Assert.DoesNotContain(buttons, b => b.Content as string is "Lên một cấp" or "B   ›");
            buttons.Single(b => b.Content as string == "demo.pdf").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Host.Settle();
            var selected = Assert.IsType<XDataRoot.FileRef>(await pending);
            var records = host.Model.Launch.Records;
            records.VaultOnly = true;
            records.Project = new("B");
            records.AttachSelected(selected);
            Assert.False(records.IsAttached);
            records.Project = new("A");
            records.AttachSelected(selected);
            Assert.Equal("demo.pdf", records.Attached);
        }
        finally { Directory.Delete(temp, true); }
    });

    [Fact]
    public Task Picker_returns_only_bound_files_and_child_destinations() => Host.Run(async host =>
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory("xe-picker-").FullName;
        try
        {
            var store = new XDataRoot(Path.Combine(temp, "profile"));
            var root = store.Create(Path.Combine(temp, "x-workspaces"));
            var file = Path.Combine(root.Path, "Exports", "demo.json");
            File.WriteAllText(file, "{}");
            File.WriteAllText(file + ".txt", "bait");
            static Button[] Buttons(Window w) => [.. w.GetVisualDescendants().OfType<Button>()];
            static void Click(Window w, string text)
            {
                Buttons(w).Single(b => b.Content as string == text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Host.Settle();
                Host.Listed(w);
            }
            var open = new XDataWindow(store) { Extensions = [".json"] };
            var reading = open.ShowDialog<XDataRoot.FileRef?>(host.Window);
            Host.Settle();
            Host.Listed(open);
            Click(open, "Exports   ›");
            Assert.DoesNotContain(Buttons(open), b => b.Content as string == "demo.json.txt");
            Click(open, "demo.json");
            var selected = Assert.IsType<XDataRoot.FileRef>(await reading);
            Assert.Equal("{}"u8.ToArray(), store.Read(selected, 10));
            File.Move(file, file + ".old");
            File.WriteAllText(file, "replacement");
            Assert.Throws<IOException>(() => store.Read(selected, 50));
            var save = new XDataWindow(store) { SaveName = "new.json" };
            var writing = save.ShowDialog<XDataRoot.FolderRef?>(host.Window);
            Host.Settle();
            Host.Listed(save);
            Assert.DoesNotContain(Buttons(save), b => b.Content as string == "Lưu tại đây");
            Click(save, "Exports   ›");
            Click(save, "Lưu tại đây");
            var folder = Assert.IsType<XDataRoot.FolderRef>(await writing);
            store.CreateFile(folder, "new.json", [42]);
            Assert.Equal(new byte[] { 42 }, File.ReadAllBytes(Path.Combine(root.Path, "Exports", "new.json")));
        }
        finally { Directory.Delete(temp, true); }
    });

    [Fact]
    public Task Vault_pick_hands_out_a_private_copy_and_refuses_a_swapped_file() => Host.Run(async host =>
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory("xe-pick-").FullName;
        try
        {
            var store = new XDataRoot(Path.Combine(temp, "profile"));
            var root = store.Create(Path.Combine(temp, "x-workspaces"));
            var source = Path.Combine(root.Path, "Projects", "scene.png");
            File.WriteAllBytes(source, [1, 2, 3]);
            var problems = new List<string>();
            var picking = VaultPick.CopyAsync(host.Window, store, "Chọn ảnh", [".png"], problems.Add);
            Host.Settle();
            var dialog = Assert.Single(host.Window.OwnedWindows.OfType<XDataWindow>());
            dialog.Close();
            Assert.Null(await picking);
            var file = store.SelectFile(store.SelectFolder(root, "Projects"), "scene.png");
            var staging = Path.Combine(temp, "staging");
            var old = Directory.CreateDirectory(Path.Combine(staging, "old"));
            old.CreationTimeUtc = DateTime.UtcNow.AddDays(-2);
            var copy = VaultPick.Stage(store, file, staging);
            Assert.False(Directory.Exists(old.FullName));
            Assert.Equal("scene.png", Path.GetFileName(copy));
            Assert.StartsWith(staging, copy);
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(copy));
            File.Move(source, source + ".old");
            File.WriteAllBytes(source, [9]);
            Assert.Throws<IOException>(() => VaultPick.Stage(store, file, staging));
            Assert.Empty(problems);
        }
        finally { Directory.Delete(temp, true); }
    });

    [Fact]
    public Task Browser_filters_state_before_display_and_searches_only_virtual_children() => Host.Run(async host =>
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory("xe-browser-").FullName;
        try
        {
            var store = new XDataRoot(Path.Combine(temp, "profile"));
            var root = store.Create(Path.Combine(temp, "x-workspaces"));
            var browser = new VaultBrowser(store);
            string projects = @"x-workspaces\Projects";
            var folder = Directory.CreateDirectory(Path.Combine(root.Path, "Projects", "DA01"));
            File.WriteAllText(Path.Combine(folder.FullName, "inside.pdf"), "inside");
            File.WriteAllText(Path.Combine(temp, "outside.pdf"), "outside");
            var settings = new Settings { Tabs = [temp, projects], Pins = [temp, projects] };
            var storage = new Storage(Path.Combine(temp, "state"));
            Assert.True(storage.Save(settings));
            settings = storage.LoadSettings();
            using var model = new FilesViewModel(browser, settings, () => { }, (_, _, _) => { });
            Assert.Equal(projects, Assert.Single(model.Tabs).Path);
            Assert.Equal(projects, Assert.Single(settings.Pins));
            Assert.False(model.OpenTab(temp));
            Assert.False(await model.GoToTextAsync(@"x-workspaces\Projects\..\.."));
            Assert.False(await model.GoToTextAsync(folder.FullName));
            Assert.True(await model.GoToTextAsync(projects + @"\DA01"));
            Assert.Equal("x-workspaces", model.Current.Crumbs.First().Name);
            var hits = new List<FileItem>();
            await foreach (var batch in browser.FindAsync(projects, ".pdf", true, TestContext.Current.CancellationToken))
                hits.AddRange(batch);
            Assert.Equal(projects + @"\DA01\inside.pdf", Assert.Single(hits).Path);
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                await foreach (var _ in browser.FindAsync(projects, ".pdf", false, cancelled.Token)) { }
            });
            await model.UpAsync();
            await model.UpAsync();
            await model.UpAsync();
            Assert.True(model.Current.IsHome);
            Assert.Equal("x-workspaces", model.Current.Title);
            Assert.All(browser.Drives(), item => Assert.StartsWith(@"x-workspaces\", item.Path, StringComparison.Ordinal));
            Directory.Move(folder.FullName, folder.FullName + "-old");
            await model.Current.BackAsync();
            await model.Current.BackAsync();
            Assert.True(model.Current.IsHome);
        }
        finally { Directory.Delete(temp, true); }
    });

    [Fact]
    public void File_operations_recheck_the_selected_parent_and_never_replace()
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory("xe-xdata-").FullName;
        try
        {
            var store = new XDataRoot(Path.Combine(temp, "profile"));
            var root = store.Create(Path.Combine(temp, "x-workspaces"));
            var source = store.SelectFolder(root, "Projects");
            var dest = store.SelectFolder(root, "Office");
            store.CreateFile(source, "a.txt", [42]);
            var file = store.SelectFile(source, "a.txt");
            Assert.Equal(new byte[] { 42 }, store.Read(file, 1));
            Assert.Throws<IOException>(() => store.Read(file, 0));
            Assert.Throws<IOException>(() => store.CreateFile(dest, "../escape", [1]));
            store.Copy(file, dest, "copy.txt");
            Assert.Throws<IOException>(() => store.Move(file, dest, "copy.txt"));
            Assert.Throws<IOException>(() => store.CreateFile(dest, "copy.txt", [0]));
            Assert.Single(Directory.GetFiles(Path.Combine(root.Path, "Office")));
            store.Move(file, source, "b.txt");
            file = store.SelectFile(source, "b.txt");
            store.Move(store.SelectFile(dest, "copy.txt"), source, "moved.txt");
            store.Delete(store.SelectFile(source, "moved.txt"));
            var parent = Path.Combine(root.Path, "Projects");
            Directory.Move(parent, parent + "-old");
            Directory.CreateDirectory(parent);
            File.WriteAllText(Path.Combine(parent, "b.txt"), "bait");
            Assert.Throws<IOException>(() => store.CreateFile(source, "new.txt", [1]));
            Assert.Throws<IOException>(() => store.Read(file, 10));
            Assert.Throws<IOException>(() => store.Copy(file, dest, "new.txt"));
            Assert.Throws<IOException>(() => store.Move(file, dest, "new.txt"));
            Assert.Throws<IOException>(() => store.Move(file, source, "rename.txt"));
            Assert.Throws<IOException>(() => store.Delete(file));
            Assert.Equal("bait", File.ReadAllText(Path.Combine(parent, "b.txt")));
            Assert.Single(Directory.GetFiles(parent));
            Assert.Empty(Directory.GetFiles(Path.Combine(root.Path, "Office")));
            var current = store.SelectFolder(root, "Projects");
            var reopened = store.SelectFile(current, "b.txt");
            var path = Path.Combine(parent, "b.txt");
            File.Move(path, path + ".old");
            File.WriteAllText(path, "replacement");
            Assert.Throws<IOException>(() => store.Delete(reopened));
            Assert.Throws<IOException>(() => store.Read(reopened, 20));
            Assert.Throws<FileProblem>(() => new LocalFiles().Open(path));
            Assert.Equal("replacement", File.ReadAllText(path));
        }
        finally { Directory.Delete(temp, true); }
    }

    [Fact]
    public void Lost_write_permission_keeps_the_destination_empty()
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var store = new XDataRoot(Path.Combine(temp, "profile"));
            var parent = Directory.CreateDirectory(Path.Combine(temp, "deny"));
            var selected = store.Preview(parent.FullName);
            using var user = WindowsIdentity.GetCurrent();
            var acl = parent.GetAccessControl();
            acl.AddAccessRule(new FileSystemAccessRule(user.User!, FileSystemRights.CreateDirectories, AccessControlType.Deny));
            parent.SetAccessControl(acl);
            using var privileges = new BackupPrivileges();
            Assert.Throws<IOException>(() => store.Confirm(selected));
            Assert.False(store.Configured);
            Assert.Empty(parent.GetFileSystemInfos());
        }
        finally { Directory.Delete(temp, true); }
    }

    [Fact]
    public Task Cancelling_the_preview_does_not_create_a_vault() => Host.Run(host =>
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory().FullName;
        var store = new XDataRoot(Path.Combine(temp, "profile"));
        var window = new XDataWindow(store);
        try
        {
            window.Show(host.Window);
            Host.Settle();
            window.Preview(temp);
            Host.Settle();
            var cancel = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Hủy");
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Host.Settle();
            Assert.Empty(Directory.EnumerateFileSystemEntries(temp));
            Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Content as string == "Chọn thư mục…");
        }
        finally { window.Close(); Directory.Delete(temp, true); }
    });

    [Fact]
    public void A_second_setup_cannot_override_the_first_or_leak_a_second_vault()
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string profile = Path.Combine(temp, "profile");
            var first = new XDataRoot(profile);
            var other = new XDataRoot(profile);
            var one = first.Preview(Directory.CreateDirectory(Path.Combine(temp, "Kho dữ liệu")).FullName);
            var two = other.Preview(Directory.CreateDirectory(Path.Combine(temp, "Other")).FullName);
            Directory.CreateDirectory(profile);
            using (File.Open(Path.Combine(profile, "xdata-location.json.lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                Assert.Throws<IOException>(() => first.Confirm(one));
            Assert.False(Path.Exists(one.Path));
            var actual = first.Confirm(one);
            Assert.Throws<IOException>(() => other.Confirm(two));
            Assert.False(Path.Exists(two.Path));
            Assert.Equal(actual, other.Load());
            Assert.Equal(8, Directory.GetDirectories(actual.Path).Length);
        }
        finally { Directory.Delete(temp, true); }
    }

    [Fact]
    public void Parent_swapped_before_confirmation_is_rejected()
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var store = new XDataRoot(Path.Combine(temp, "profile"));
            string parent = Directory.CreateDirectory(Path.Combine(temp, "one")).FullName;
            var pick = store.Preview(parent);
            Directory.Move(parent, parent + "-old");
            Directory.CreateDirectory(parent);
            Assert.Throws<IOException>(() => store.Confirm(pick));
            Assert.False(store.Configured);
            Assert.False(Directory.Exists(pick.Path));
        }
        finally { Directory.Delete(temp, true); }
    }

    [Fact]
    public void Reconnect_requires_the_original_directory_and_invalidates_old_requests()
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var store = new XDataRoot(Path.Combine(temp, "profile"));
            string parent = Directory.CreateDirectory(Path.Combine(temp, "one")).FullName;
            var old = store.Confirm(store.Preview(parent));
            Assert.Equal(old, store.Confirm(store.Preview(old.Path, old)));
            Directory.Move(parent, parent + "-moved");
            Assert.Throws<IOException>(() => store.List(old, []));
            Directory.CreateDirectory(old.Path);
            Assert.Throws<IOException>(() => store.Preview(old.Path, old));
            var next = store.Preview(parent + "-moved", old);
            Assert.Equal(old, store.Load());
            var connected = store.Confirm(next);
            Assert.Equal(old.Id, connected.Id);
            Assert.Equal(old.Generation + 1, connected.Generation);
            Assert.Equal(connected, store.Load());
            Assert.NotEmpty(store.List(connected, []));
            Assert.Throws<IOException>(() => store.List(old, []));
            Assert.Throws<IOException>(() => store.Confirm(next));
        }
        finally { Directory.Delete(temp, true); }
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"Generation\":0")]
    [InlineData(",\"Generation\":1,\"Schema\":2")]
    [InlineData(",\"Generation\":1,\"Generation\":2")]
    public void Corrupt_configuration_is_never_replaced(string extra)
    {
        string temp = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var store = new XDataRoot(temp);
            string path = Path.Combine(temp, "xdata-location.json");
            string target = XDataRoot.Target(temp);
            var valid = System.Text.Json.JsonSerializer.Serialize(new
            {
                Path = target, Identity = "AB123456-0000000000000001", Id = Guid.NewGuid()
            });
            string broken = valid[..^1] + extra + "}";
            File.WriteAllText(path, broken);
            Assert.Throws<IOException>(() => store.Load());
            Assert.Throws<IOException>(() => store.Create(target));
            Assert.False(Path.Exists(target));
            Assert.Equal(broken, File.ReadAllText(path));
        }
        finally { Directory.Delete(temp, true); }
    }

    [Fact]
    public void Selection_is_idempotent_and_only_creates_on_confirmation()
    {
        var parent = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var target = XDataRoot.Target(parent);
        Assert.Equal(Path.Combine(parent, "x-workspaces"), target);
        Assert.Equal(target, XDataRoot.Target(target));
        Assert.False(Directory.Exists(parent));
        Assert.Throws<IOException>(() => XDataRoot.Target("relative"));
    }

    [Fact]
    public void Existing_data_is_not_adopted_or_overwritten()
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var store = new XDataRoot(Path.Combine(temp, "profile"));
            string target = XDataRoot.Target(temp);
            Directory.CreateDirectory(target);
            string sentinel = Path.Combine(target, "original.txt");
            File.WriteAllText(sentinel, "unchanged");
            Assert.Throws<IOException>(() => store.Create(target));
            Assert.False(store.Configured);
            Assert.Equal("unchanged", File.ReadAllText(sentinel));
            Assert.Single(Directory.GetFileSystemEntries(target));
        }
        finally { Directory.Delete(temp, true); }
    }

    [Fact]
    public void Only_children_of_the_same_vault_are_visible()
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var store = new XDataRoot(Path.Combine(temp, "profile"));
            string target = XDataRoot.Target(temp);
            var vault = store.Create(target);
            Assert.Equal(vault, store.Load());
            Assert.Throws<IOException>(() => store.Create(target));
            File.WriteAllText(Path.Combine(target, "private.txt"), "hidden");
            Assert.Equal(["Exports", "Library", "Office", "Projects"], store.List(vault, []).Select(x => x.Name));
            Directory.CreateDirectory(Path.Combine(target, "Projects", "Công trình"));
            Assert.Equal("Công trình", Assert.Single(store.List(vault, ["Projects"])).Name);
            foreach (string part in new[] { "..", ".", @"..\Office", @"C:\", "file:stream", "link.lnk", "end. " })
                Assert.Throws<IOException>(() => store.List(vault, ["Projects", part]));
            Assert.Throws<IOException>(() => store.List(vault, ["Temp"]));
            Directory.Move(target, target + "-old");
            Directory.CreateDirectory(target);
            Assert.Throws<IOException>(() => store.List(vault, []));
        }
        finally { Directory.Delete(temp, true); }
    }
}
