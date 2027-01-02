using System.Reflection;
using XEnterprise.Services;

namespace XEnterprise.Tests;

// XD03: thứ đang được ghim phải giữ nguyên tới khi xong việc.
[Collection("ui")]
public sealed class XDataPinTests
{
    static void Vault(Action<XDataRoot, XDataRoot.Location, string> test)
    {
        if (!OperatingSystem.IsWindows()) return;
        string temp = Directory.CreateTempSubdirectory("xe-pin-").FullName;
        try
        {
            var store = new XDataRoot(Path.Combine(temp, "profile"));
            var root = store.Create(Path.Combine(temp, "x-workspaces"));
            string folder = Directory.CreateDirectory(Path.Combine(root.Path, "Projects", "DA01")).FullName;
            File.WriteAllText(Path.Combine(folder, "ghim.txt"), "gốc");
            test(store, root, folder);
        }
        finally { Directory.Delete(temp, true); }
    }

    // Chuỗi ghim là chi tiết riêng của dịch vụ tệp; bài kiểm cần giữ nó mở để thử thay đổi từ bên ngoài.
    static IDisposable Hold(string folder, string? file)
    {
        var type = typeof(XDataRoot).GetNestedType("Chain", BindingFlags.NonPublic)!;
        var chain = (IDisposable)Activator.CreateInstance(type, nonPublic: true)!;
        type.GetMethod("Enter")!.Invoke(chain, [folder]);
        if (file is not null) type.GetMethod("Pin")!.Invoke(chain, [Path.Combine(folder, file), false, 0x80u]);
        return chain;
    }

    static void Refused(Action change)
    {
        var error = Record.Exception(change);
        Assert.True(error is IOException or UnauthorizedAccessException, "Thay đổi lọt qua ghim: " + (error?.GetType().Name ?? "không lỗi"));
    }

    [Theory]
    [InlineData("write")]
    [InlineData("rename")]
    [InlineData("delete")]
    [InlineData("replace")]
    public void A_pinned_file_cannot_be_changed(string change) => Vault((_, _, folder) =>
    {
        string path = Path.Combine(folder, "ghim.txt"), other = Path.Combine(folder, "khác.txt");
        File.WriteAllText(other, "mới");
        using (Hold(folder, "ghim.txt"))
        {
            Refused(change switch
            {
                "write" => () => File.WriteAllText(path, "bị sửa"),
                "rename" => () => File.Move(path, path + ".cũ"),
                "delete" => () => File.Delete(path),
                _ => () => File.Replace(other, path, null),
            });
            Assert.Equal("gốc", File.ReadAllText(path));
        }
        // Nhả ghim rồi thì đổi được như thường.
        File.WriteAllText(path, "sau");
    });

    [Theory]
    [InlineData("rename")]
    [InlineData("delete")]
    public void A_pinned_folder_cannot_be_moved_away(string change) => Vault((_, _, folder) =>
    {
        File.Delete(Path.Combine(folder, "ghim.txt"));
        using (Hold(folder, null))
        {
            Refused(change == "rename" ? () => Directory.Move(folder, folder + ".cũ") : () => Directory.Delete(folder));
            Assert.True(Directory.Exists(folder));
        }
        Directory.Delete(folder);
    });

    [Fact]
    public void Other_files_are_still_saved_into_a_pinned_folder() => Vault((store, root, folder) =>
    {
        var chosen = store.SelectFolder(root, "Projects", "DA01");
        string outside = Path.Combine(Path.GetDirectoryName(root.Path)!, "nguồn.txt");
        File.WriteAllText(outside, "nhập");
        using (Hold(folder, "ghim.txt"))
        {
            store.CreateFile(chosen, "mới.txt", [1]);
            Assert.Null(store.Import(chosen, [outside]));
            store.Copy(store.SelectFile(chosen, "mới.txt"), chosen, "chép.txt");
            store.Move(store.SelectFile(chosen, "chép.txt"), chosen, "đổi.txt");
            store.Delete(store.SelectFile(chosen, "đổi.txt"));
            Assert.Equal("gốc"u8.ToArray(), store.Read(store.SelectFile(chosen, "ghim.txt"), 16));
        }
        Assert.Equal(["ghim.txt", "mới.txt", "nguồn.txt"],
            Directory.EnumerateFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    });

    [Fact]
    public void A_file_open_in_another_program_is_still_listed() => Vault((store, root, folder) =>
    {
        using var editor = new FileStream(Path.Combine(folder, "ghim.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        Assert.Equal(["ghim.txt"], store.List(root, ["Projects", "DA01"]).Select(entry => entry.Name));
    });
}
