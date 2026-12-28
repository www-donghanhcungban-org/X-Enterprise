using System.Runtime.InteropServices;
using XEnterprise.Services;

namespace XEnterprise.Launch;

/// <summary>Lối tắt trên màn hình nền: mở thẳng một lệnh của dự án mà không hiện cửa sổ ứng dụng.</summary>
public static partial class Shortcut
{
    const string Launch = "--launch", Command = "--command";

    internal static string Arguments(Project project, ProjectCommand command) => Launch + " " + project.Id + " " + Command + " " + command.Id;

    internal static string FileName(Project project, ProjectCommand command)
    {
        string name = string.Concat((project.Name + " - " + command.Label).Select(c => c < 32 || @"<>:""/\|?*".Contains(c) ? '-' : c));
        return name[..Math.Min(name.Length, 100)].Trim(' ', '.');
    }

    public static void Create(Project project, ProjectCommand command)
    {
        if (!OperatingSystem.IsWindows()) throw new LaunchProblem("Lối tắt chỉ tạo được trên Windows.");
        if (Environment.ProcessPath is not { } program || Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            throw new LaunchProblem("Mở ứng dụng bằng X-Enterprise.exe rồi tạo lối tắt.");
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!Directory.Exists(desktop)) throw new LaunchProblem("Không tìm thấy thư mục Màn hình nền.");
        LocalFiles.Writable(desktop);
        string name = FileName(project, command), path = Path.Combine(desktop, name + ".lnk");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(desktop, name + " (" + i + ").lnk");
        try { Write(path, program, Arguments(project, command), "Mở " + project.Name + " với " + command.Label); }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException) { throw new LaunchProblem("Chưa tạo được lối tắt. " + ex.Message); }
    }

    /// <summary>Dùng thẳng IShellLinkW, vì WScript.Shell làm hỏng đường dẫn có dấu tiếng Việt.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static void Write(string path, string program, string arguments, string about)
    {
        object made = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"), throwOnError: true)!)!;
        try
        {
            var link = (IShellLink)made;
            link.SetPath(program);
            link.SetArguments(arguments);
            link.SetWorkingDirectory(Path.GetDirectoryName(program)!);
            link.SetIconLocation(program, 0);
            link.SetDescription(about);
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(path, true);
        }
        finally { Marshal.FinalReleaseComObject(made); }
    }

    /// <summary>Thứ tự hàm là thứ tự trong shobjidl_core.h, không được đổi. Hàm không dùng chỉ giữ chỗ.</summary>
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLink
    {
        void GetPath();
        void GetIDList();
        void SetIDList();
        void GetDescription();
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory();
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments();
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey();
        void SetHotkey();
        void GetShowCmd();
        void SetShowCmd();
        void GetIconLocation();
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath();
        void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }

    // ---- Khi ứng dụng được gọi từ lối tắt ----

    /// <summary>True khi đây là lệnh mở từ lối tắt và đã xử lý xong, ứng dụng không cần hiện cửa sổ.</summary>
    public static bool Handle(string[] args)
    {
        if (args is not [Launch, var project, ..]) return false;
        string? command = args is [_, _, Command, var id, ..] ? id : null;
        string? problem;
        try { problem = Task.Run(() => OpenAsync(new ProjectBook(ProjectBook.DefaultFolder), new SystemLauncher(), project, command)).GetAwaiter().GetResult(); }
        // Không có cửa sổ nào để hiện lỗi, nên bắt tất cả. Lối tắt không được chết mà không nói gì.
        catch (Exception ex) { problem = "Chưa mở được. " + ex.Message; }
        if (problem is not null && OperatingSystem.IsWindows()) _ = MessageBoxW(0, problem, "X-Launch", 0x30);
        return true;
    }

    internal static async Task<string?> OpenAsync(ProjectBook book, ILauncher launcher, string project, string? command)
    {
        try
        {
            var saved = book.Load();
            var found = saved.Projects.FirstOrDefault(one => one.Id == project) ?? throw new LaunchProblem("Dự án của lối tắt này không còn trong danh sách.");
            var run = (command is null ? found.Default : found.Commands.FirstOrDefault(one => one.Id == command)) ?? throw new LaunchProblem("Lệnh của lối tắt này không còn trong " + found.Name + ".");
            await launcher.TerminalAsync(found, run, saved.Options);
        }
        catch (LaunchProblem ex) { return ex.Message; }
        try { book.MarkOpened(project, DateTimeOffset.UtcNow); }
        catch (LaunchProblem) { }
        return null;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint window, string text, string title, uint kind);
}
