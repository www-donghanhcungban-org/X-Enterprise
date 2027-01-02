using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using XEnterprise.Launch;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

// ADR-0013: kho tên x-workspaces, dùng lại thư mục đang có, và tab mở nhanh lấy một thư mục con làm gốc.
[Collection("ui")]
public sealed class XDataWorkspaceTests
{
    const string Projects = @"x-workspaces\Projects", One = Projects + @"\DA01", Two = Projects + @"\DA02";

    static async Task Temp(Func<string, Task> test)
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory("xe-ws-").FullName;
        try { await test(temp); }
        finally { Directory.Delete(temp, true); }
    }

    static Task Vault(Func<XDataRoot, XDataRoot.Location, Task> test) => Temp(async temp =>
    {
        var store = new XDataRoot(Path.Combine(temp, "profile"));
        var root = store.Create(Path.Combine(temp, "x-workspaces"));
        foreach (string name in new[] { "DA01", "DA02" })
        {
            string folder = Directory.CreateDirectory(Path.Combine(root.Path, "Projects", name, "Bản vẽ")).FullName;
            File.WriteAllText(Path.Combine(folder, name + ".dwg"), "");
        }
        await test(store, root);
    });

    static FilesViewModel Open(XDataRoot store, Settings settings, List<string>? said = null) =>
        new(new VaultBrowser(store), settings, () => { }, (text, _, _) => said?.Add(text));

    static Task Quiet(FilesViewModel model) => Host.Until(() => !model.Tabs.Any(tab => tab.IsLoading));

    // ---- Dùng lại thư mục x-workspaces đang có ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task An_existing_lowercase_folder_is_adopted_untouched(bool repo) => Temp(temp =>
    {
        string home = Path.Combine(temp, "x-workspaces"), project = Directory.CreateDirectory(Path.Combine(home, "projects", "DA01")).FullName;
        Directory.CreateDirectory(Path.Combine(home, "office"));
        Directory.CreateDirectory(Path.Combine(home, "temp"));
        File.WriteAllText(Path.Combine(project, "ghi chú.md"), "gốc");
        if (repo) Directory.CreateDirectory(Path.Combine(temp, ".git"));
        var store = new XDataRoot(Path.Combine(temp, "profile"));
        var picked = store.Preview(temp);
        Assert.Equal((home, true, repo), (picked.Path, picked.Adopt, picked.InRepo));
        Assert.Equal(3, Directory.GetDirectories(home).Length);
        var root = store.Confirm(picked);
        Assert.Equal(root, store.Load());

        // Tên và nội dung đang có giữ nguyên, chỉ thêm thư mục còn thiếu.
        string[] names = [.. Directory.GetDirectories(home).Select(path => Path.GetFileName(path)!)];
        Assert.Equal(8, names.Length);
        foreach (string kept in new[] { "projects", "office", "temp" }) Assert.Contains(kept, names);
        Assert.Equal("gốc", File.ReadAllText(Path.Combine(project, "ghi chú.md")));

        // Thư mục viết thường hiện, đọc và ghi được như tên chuẩn. temp thì vẫn khóa.
        Assert.Equal(["Exports", "Library", "office", "projects"], store.List(root, []).Select(item => item.Name));
        store.CreateFile(store.SelectFolder(root, "projects", "DA01"), "mới.txt", [1]);
        Assert.Throws<IOException>(() => store.List(root, ["temp"]));
        var browser = new VaultBrowser(store);
        Assert.True(browser.FolderExists(@"x-workspaces\projects\DA01"));
        // Trợ lý hồ sơ luôn gọi Projects.
        Assert.True(browser.FolderExists(One));
        Assert.True(browser.FileExists(One + @"\mới.txt"));
        Assert.False(browser.FolderExists(Projects + @"\da01"));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Only_a_folder_that_already_holds_projects_is_adopted() => Temp(temp =>
    {
        var store = new XDataRoot(Path.Combine(temp, "profile"));
        string repo = Directory.CreateDirectory(Path.Combine(temp, "repo")).FullName;
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        // Không tạo kho mới trong kho mã.
        Assert.Throws<IOException>(() => store.Preview(repo));
        // Không lồng kho trong kho, kể cả kho tên cũ.
        foreach (string outer in new[] { "x-workspaces", "X-Workspaces", "X-Data" })
        {
            string inside = Directory.CreateDirectory(Path.Combine(temp, outer + "-nơi", outer, "projects")).FullName;
            Assert.Throws<IOException>(() => store.Preview(Path.Combine(inside, "x-workspaces")));
        }
        // Một tệp trùng tên thư mục chuẩn thì không tạo gì thêm.
        string odd = Directory.CreateDirectory(Path.Combine(temp, "lạ", "x-workspaces", "projects")).FullName;
        string file = Path.Combine(Path.GetDirectoryName(odd)!, "Office");
        File.WriteAllText(file, "");
        Assert.Throws<IOException>(() => store.Confirm(store.Preview(Path.GetDirectoryName(odd)!)));
        Assert.Equal(2, Directory.GetFileSystemEntries(Path.GetDirectoryName(odd)!).Length);
        Assert.False(store.Configured);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_vault_registered_under_the_old_name_keeps_working_and_can_be_renamed() => Vault((store, root) =>
    {
        // Như người đã dùng: cùng tệp cấu hình, thư mục còn tên X-Data.
        string parent = Path.GetDirectoryName(root.Path)!, old = Path.Combine(parent, "X-Data"), config = Path.Combine(parent, "profile", "xdata-location.json");
        Directory.Move(root.Path, old);
        File.WriteAllText(config, System.Text.Json.JsonSerializer.Serialize(root with { Path = old }));
        var known = store.Load();
        Assert.Equal(old, known.Path);
        Assert.Contains("DA01", store.List(known, ["Projects"]).Select(item => item.Name));
        Assert.All(new VaultBrowser(store).Drives(), item => Assert.StartsWith(@"x-workspaces\", item.Path, StringComparison.Ordinal));
        // Chọn lại đúng thư mục hoặc thư mục cha đều về kho cũ.
        Assert.Equal(known, store.Confirm(store.Preview(old, known)));
        Assert.Equal(known, store.Confirm(store.Preview(parent, known)));
        // Đổi tên thư mục rồi nối lại: cùng một kho, hồ sơ còn nguyên.
        Directory.Move(old, root.Path);
        var moved = store.Confirm(store.Preview(root.Path, known));
        Assert.Equal((root.Id, root.Path, known.Generation + 1), (moved.Id, moved.Path, moved.Generation));
        Assert.Contains("DA01", store.List(moved, ["Projects"]).Select(item => item.Name));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Tabs_and_pins_saved_under_the_old_name_are_kept() => Temp(temp =>
    {
        var storage = new Storage(temp);
        Assert.True(storage.Save(new Settings { Tabs = [@"X-Data\Projects\DA01", "", "hỏng"], Pins = [@"X-Data\Office", "X-Data"] }));
        var settings = storage.LoadSettings();
        Assert.Equal([One, ""], settings.Tabs);
        Assert.Equal(["", ""], settings.TabRoots);
        Assert.Equal([@"x-workspaces\Office"], settings.Pins);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_records_page_opens_files_in_a_lowercase_projects_folder() => Temp(temp =>
    {
        string project = Directory.CreateDirectory(Path.Combine(temp, "x-workspaces", "projects", "DA01")).FullName;
        File.WriteAllText(Path.Combine(project, "bảng.pdf"), "");
        var store = new XDataRoot(Path.Combine(temp, "profile"));
        var root = store.Create(Path.Combine(temp, "x-workspaces"));
        var file = store.SelectFile(store.SelectFolder(root, "projects", "DA01"), "bảng.pdf");
        return Host.Run(host =>
        {
            var records = host.Model.Launch.Records;
            records.VaultOnly = true;
            records.Project = new("DA01");
            records.AttachSelected(file);
            Assert.Equal("bảng.pdf", records.Attached);
        });
    });

    // ---- Tab mở nhanh ----

    [Fact]
    public Task A_tab_opened_from_a_folder_never_leaves_it() => Host.Run(_ => Vault(async (store, root) =>
    {
        List<string> said = [];
        using var model = Open(store, new Settings(), said);
        Assert.True(model.OpenTab(One));
        var tab = model.Current;
        await Quiet(model);
        Assert.Equal("DA01", tab.Title);
        Assert.False(tab.CanGoUp);
        Assert.Equal(["Bản vẽ"], tab.Items.Select(item => item.Name));
        Assert.Equal([new Crumb("DA01", One)], tab.Crumbs);

        await model.GoAsync(One + @"\Bản vẽ");
        Assert.Equal(["DA01", "Bản vẽ"], tab.Crumbs.Select(crumb => crumb.Name));
        Assert.True(tab.CanGoUp);
        await model.UpAsync();
        await model.UpAsync();
        Assert.Equal(One, tab.Path);

        // Thanh địa chỉ, kể cả tên cùng tiền tố, thư mục cha và cả kho.
        Directory.CreateDirectory(Path.Combine(root.Path, "Projects", "DA01-cũ"));
        foreach (string outside in new[] { "x-workspaces", Projects, Two, One + "-cũ", One + @"\..\DA02", root.Path })
        {
            Assert.False(await model.GoToTextAsync(outside), outside);
            await model.GoAsync(outside);
            Assert.Equal(One, tab.Path);
        }
        Assert.Contains(said, text => text.Contains("chỉ duyệt trong “DA01”", StringComparison.Ordinal));
        Assert.True(await model.GoToTextAsync(One + @"\Bản vẽ\DA01.dwg"));
        Assert.Equal(One + @"\Bản vẽ", tab.Path);

        // Tìm sâu chỉ thấy bên trong.
        await model.UpAsync();
        tab.Deep = true;
        tab.Filter = "dwg";
        await Host.Until(() => !tab.IsSearching && tab.Items.Count > 0);
        Assert.Equal("DA01.dwg", Assert.Single(tab.Items).Name);

        // Khung thứ hai và tab mở lại giữ cùng giới hạn. Ctrl+T vẫn là cả kho.
        model.IsSplit = true;
        Assert.All(model.Tabs.Where(each => each.Path == One), each => Assert.False(each.CanGoUp));
        model.IsSplit = false;
        await model.GoAsync(One + @"\Bản vẽ");
        model.CloseTab(null);
        model.ReopenTab();
        Assert.Equal((One + @"\Bản vẽ", One), (model.Current.Path, model.Current.Root));
        model.NewTab();
        Assert.True(model.Current.IsHome);
        await Quiet(model);
        Assert.Contains(model.Current.Items, item => item.Path == Projects);
        await model.GoAsync(Two);
        Assert.Equal(Two, model.Current.Path);
        await Quiet(model);
    }));

    [Fact]
    public Task A_quick_folder_opens_its_own_tab_and_comes_back_after_a_restart() => Host.Run(_ => Vault(async (store, root) =>
    {
        var storage = new Storage(Path.Combine(Path.GetDirectoryName(root.Path)!, "state"));
        var settings = new Settings();
        using (var model = Open(store, settings))
        {
            model.TogglePin(One);
            await model.OpenPlaceAsync(model.Places.OfType<Place>().Single(place => place.Path == One));
            Assert.Equal(["", One], model.Tabs.Select(tab => tab.Path));
            Assert.True(model.Places.OfType<Place>().Single(place => place.Path == One).IsHere);
            await model.GoAsync(One + @"\Bản vẽ");
            // Về cả kho thì dùng lại tab cả kho, không đổi tab riêng.
            await model.OpenPlaceAsync(model.Places.OfType<Place>().First());
            Assert.True(model.Current.IsHome);
            Assert.Equal(2, model.Tabs.Count);
            // Bấm lại mục đó thì sang tab đang có.
            await model.OpenPlaceAsync(model.Places.OfType<Place>().Single(place => place.Path == One));
            Assert.Equal((2, One), (model.Tabs.Count, model.Current.Path));
            await model.GoAsync(One + @"\Bản vẽ");
            Assert.True(storage.Save(settings));
            await Quiet(model);
        }
        settings = storage.LoadSettings();
        using (var model = Open(store, settings))
        {
            Assert.Equal((One + @"\Bản vẽ", One), (model.Current.Path, model.Current.Root));
            await model.UpAsync();
            await model.UpAsync();
            Assert.Equal(One, model.Current.Path);
            await Quiet(model);

            // Gỡ mục: đĩa còn nguyên, tab đang mở vẫn dùng được.
            model.TogglePin(One);
            Assert.DoesNotContain(model.Places.OfType<Place>(), place => place.Path == One);
            Assert.True(File.Exists(Path.Combine(root.Path, "Projects", "DA01", "Bản vẽ", "DA01.dwg")));
            Assert.Equal(One, model.Current.Path);
        }
    }));

    [Fact]
    public Task A_forged_root_in_the_settings_never_widens_or_breaks_a_tab() => Host.Run(_ => Vault(async (store, root) =>
    {
        var settings = new Settings { Tabs = [One, One, One, One], TabRoots = [Two, root.Path, One[..^1]] };
        using var model = Open(store, settings);
        Assert.All(model.Tabs, tab => Assert.Equal("", tab.Root));
        await Quiet(model);
    }));

    [Fact]
    public Task A_missing_folder_keeps_its_place_and_says_why() => Host.Run(_ => Vault(async (store, root) =>
    {
        var settings = new Settings { Pins = [One], Tabs = ["", One], TabRoots = ["", One] };
        string real = Path.Combine(root.Path, "Projects", "DA01");
        Directory.Move(real, real + "-rút");
        using var model = Open(store, settings);
        await model.OpenPlaceAsync(model.Places.OfType<Place>().Single(place => place.Path == One));
        await Quiet(model);
        Assert.Equal(One, model.Current.Path);
        Assert.StartsWith("Chưa mở được thư mục này.", model.Current.Problem, StringComparison.Ordinal);
        Assert.Equal([One], settings.Pins);
        Directory.Move(real + "-rút", real);
        await model.RefreshAsync();
        Assert.Null(model.Current.Problem);
        Assert.Equal(["Bản vẽ"], model.Current.Items.Select(item => item.Name));

        // Thư mục bị ẩn không hiện trong kho thì tab lưu sẵn cũng không mở, kể cả khi bấm Thử lại.
        File.SetAttributes(real, File.GetAttributes(real) | FileAttributes.Hidden);
        model.OpenTab(One);
        await Quiet(model);
        await model.RefreshAsync();
        Assert.NotNull(model.Current.Problem);
        Assert.Empty(model.Current.Items);
        File.SetAttributes(real, FileAttributes.Directory);
    }));

    [Fact]
    public Task Tabs_can_be_added_again_and_again_and_only_the_shown_one_reads_the_disk() => Host.Run(_ => Vault(async (store, root) =>
    {
        var settings = new Settings();
        List<string> said = [];
        using (var model = Open(store, settings, said))
        {
            for (int i = 0; i < 300; i++) Assert.True(model.OpenTab(i % 2 == 0 ? One : Two, activate: false));
            Assert.Equal(301, model.Tabs.Count);
            Assert.Empty(said);
            await Quiet(model);
            Assert.All(model.Tabs.Skip(1), tab => Assert.Empty(tab.Items));
        }
        using (var model = Open(store, settings))
        {
            Assert.Equal(301, model.Tabs.Count);
            await Quiet(model);
            Assert.All(model.Tabs.Skip(1), tab => Assert.Empty(tab.Items));
            model.PickTab(9);
            await Host.Until(() => model.Current.Items.Count == 1);
        }
    }));

    [Fact]
    public Task Ctrl_D_pins_the_chosen_folder_or_the_open_one() => Host.Run(host =>
    {
        var files = host.Model.Files;
        string folder = Directory.CreateDirectory(Path.Combine(host.Folder, "hồ sơ")).FullName;
        host.Model.ShowPage(AppPage.Files);
        files.OpenTab(folder);
        Host.Settle();
        host.Press(Key.D, RawInputModifiers.Control);
        Assert.True(files.IsPinned(folder));
        host.Press(Key.D, RawInputModifiers.Control);
        Assert.False(files.IsPinned(folder));
        files.Current.Selected = [new FileItem("con", Path.Combine(folder, "con"), FileKind.Folder, "Thư mục", null, null)];
        files.PinHere();
        Assert.True(files.IsPinned(Path.Combine(folder, "con")));
        // Tệp không ghim được.
        files.Current.Selected = [new FileItem("a.txt", Path.Combine(folder, "a.txt"), FileKind.Document, "Văn bản", 1, null)];
        files.PinHere();
        Assert.False(files.IsPinned(Path.Combine(folder, "a.txt")));
    });

    [Fact]
    public Task Ctrl_click_on_a_place_adds_a_tab_every_time() => Host.Run(host =>
    {
        var files = host.Model.Files;
        string folder = Directory.CreateDirectory(Path.Combine(host.Folder, "hồ sơ")).FullName;
        host.Model.ShowPage(AppPage.Files);
        files.TogglePin(folder);
        Host.Settle();
        var button = host.Find<ItemsControl>("PlaceList").GetVisualDescendants().OfType<Button>().Last(each => each.DataContext is Place { Pinned: true });
        var at = button.TranslatePoint(new(20, button.Bounds.Height / 2), host.Window)!.Value;
        int before = files.Tabs.Count;
        var current = files.Current;
        for (int i = 1; i <= 3; i++)
        {
            host.Window.MouseDown(at, MouseButton.Left, RawInputModifiers.Control);
            host.Window.MouseUp(at, MouseButton.Left, RawInputModifiers.Control);
            Host.Settle();
            Assert.Equal(before + i, files.Tabs.Count);
        }
        Assert.Same(current, files.Current);
        host.Window.MouseDown(at, MouseButton.Left);
        host.Window.MouseUp(at, MouseButton.Left);
        Host.Settle();
        Assert.Equal(before + 3, files.Tabs.Count);
        Assert.Equal(folder, files.Current.Path);
    });
}
