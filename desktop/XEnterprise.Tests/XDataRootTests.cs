using XEnterprise.Services;

namespace XEnterprise.Tests;

public sealed class XDataRootTests
{
    [Fact]
    public void Selection_is_idempotent_and_only_creates_on_confirmation()
    {
        var parent = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var target = XDataRoot.Target(parent);
        Assert.Equal(Path.Combine(parent, "X-Data"), target);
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
