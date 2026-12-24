using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace XEnterprise.Services;

public enum FileKind { Folder, Drive, Document, Sheet, Image, Media, Cad, Archive, Code, Other }

/// <summary>Một dòng trong danh sách tệp. Place là thư mục chứa, tính từ nơi bắt đầu tìm; trống khi xem thư mục bình thường.</summary>
public sealed record FileItem(string Name, string Path, FileKind Kind, string Type, long? Size, DateTime? Modified, bool Hidden = false, string Place = "")
{
    public bool IsFolder => Kind is FileKind.Folder or FileKind.Drive;
    public string SizeText => Size is { } size ? FileText.Bytes(size) : "";
    public string PlaceText => Place.Length == 0 ? "" : "    " + Place;
    public string ModifiedText => Modified?.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) ?? "";
}

public sealed record FolderSize(int Files, int Folders, long Bytes);

/// <summary>Lỗi tệp đã viết thành câu cho người dùng.</summary>
public sealed class FileProblem(string message) : Exception(message);

/// <summary>Mọi thao tác chạm ổ đĩa, tách riêng để bài test thay được phần của Windows.</summary>
public interface IFiles
{
    /// <summary>Tìm trong cây thư mục dừng ở số này. Nhiều hơn thì gõ thêm chữ nhanh hơn là cuộn.</summary>
    const int MostFound = 5000;

    Task<IReadOnlyList<FileItem>> ListAsync(string folder, CancellationToken cancel);
    IAsyncEnumerable<IReadOnlyList<FileItem>> FindAsync(string folder, string name, bool hidden, CancellationToken cancel);
    Task<Preview> PreviewAsync(FileItem item, CancellationToken cancel);
    /// <summary>Ảnh nhỏ cho lưới. Null khi loại tệp này không có ảnh.</summary>
    Task<Avalonia.Media.Imaging.Bitmap?> ThumbAsync(FileItem item, CancellationToken cancel);
    Task<FolderSize> MeasureAsync(string folder, CancellationToken cancel);
    IReadOnlyList<FileItem> Drives();
    bool FolderExists(string path);
    bool FileExists(string path);
    void Open(string path);
    string CreateFolder(string parent);
    string Rename(string path, string name);
    /// <summary>Nơi này có Thùng rác. Không có thì <see cref="RecycleAsync"/> xoá hẳn.</summary>
    bool HasBin(string path);
    /// <summary>Đưa vào Thùng rác. False khi người dùng bấm Hủy.</summary>
    Task<bool> RecycleAsync(IReadOnlyList<string> paths, nint owner);
    Task<bool> TransferAsync(IReadOnlyList<string> paths, string folder, bool move, nint owner);
}

public static class FileText
{
    static readonly Dictionary<string, (FileKind Kind, string Type)> Known = Build(
        (FileKind.Document, "PDF", ".pdf"), (FileKind.Document, "Word", ".doc .docx .docm .rtf"),
        (FileKind.Document, "Văn bản", ".txt .log .md"), (FileKind.Document, "PowerPoint", ".ppt .pptx .pptm"),
        (FileKind.Sheet, "Excel", ".xls .xlsx .xlsm .xlsb"), (FileKind.Sheet, "Bảng CSV", ".csv .tsv"),
        (FileKind.Cad, "Bản vẽ AutoCAD", ".dwg .dxf .dwt"), (FileKind.Cad, "Bản lưu tự động AutoCAD", ".sv$"), (FileKind.Other, "Bản sao lưu", ".bak"),
        (FileKind.Cad, "Revit", ".rvt .rfa .rte .rft"), (FileKind.Cad, "Mô hình IFC", ".ifc .nwd .nwc .nwf"),
        (FileKind.Image, "Ảnh", ".png .jpg .jpeg .gif .bmp .webp .svg .ico .tif .tiff .heic"),
        (FileKind.Media, "Video", ".mp4 .mkv .mov .avi .webm .wmv"), (FileKind.Media, "Âm thanh", ".mp3 .wav .m4a .flac .ogg"),
        (FileKind.Media, "Phụ đề", ".srt .ass .vtt"), (FileKind.Archive, "Tệp nén", ".zip .rar .7z .tar .gz .xz"),
        (FileKind.Code, "Mã nguồn", ".cs .py .js .ts .tsx .html .css .axaml .xaml .sql .lsp .csproj"),
        (FileKind.Code, "Dữ liệu", ".json .yaml .yml .xml .toml .ini"), (FileKind.Code, "Tập lệnh", ".ps1 .bat .cmd .sh"),
        (FileKind.Other, "Ứng dụng", ".exe .msi"), (FileKind.Other, "Lối tắt", ".lnk .url"));

    static Dictionary<string, (FileKind, string)> Build(params (FileKind Kind, string Type, string Extensions)[] rows) =>
        rows.SelectMany(row => row.Extensions.Split(' ').Select(e => (e, row)))
            .ToDictionary(p => p.e, p => (p.row.Kind, p.row.Type), StringComparer.OrdinalIgnoreCase);

    public static (FileKind Kind, string Type) Describe(string name)
    {
        string extension = Path.GetExtension(name);
        return Known.TryGetValue(extension, out var known) ? known
            : (FileKind.Other, extension.Length > 1 ? "Tệp " + extension[1..].ToUpperInvariant() : "Tệp");
    }

    public static string Bytes(long size)
    {
        if (size < 1024) return size.ToString("N0", Vietnamese.Culture) + " B";
        double value = size;
        int unit = -1;
        while (value >= 1024 && unit < 4) { value /= 1024; unit++; }
        return value.ToString(value < 10 ? "0.#" : "0", Vietnamese.Culture) + " " + new[] { "KB", "MB", "GB", "TB", "PB" }[unit];
    }

    /// <summary>Đường dẫn gõ hoặc dán vào: bỏ ngoặc kép, mở biến môi trường, trả đường dẫn đầy đủ hoặc null.</summary>
    public static string? Clean(string? text)
    {
        string path = Environment.ExpandEnvironmentVariables(text?.Trim().Trim('"').Trim() ?? "");
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith(@"~\", StringComparison.Ordinal))
            path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..];
        // “C:” trỏ tới thư mục hiện hành của ổ C, không phải gốc ổ.
        if (path.Length == 2 && path[1] == ':') path += Path.DirectorySeparatorChar;
        try { return Path.IsPathFullyQualified(path) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) : null; }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    /// <summary>Thả tệp vào thư mục thì chuyển hay chép, theo đúng thói quen của Windows. Null khi không thả được vào đó.</summary>
    public static bool? DropMoves(IReadOnlyList<string> paths, string folder, bool control, bool shift)
    {
        if (paths.Count == 0 || folder.Length == 0 || paths.Any(path => LocalFiles.Inside(folder, path))) return null;
        // Cùng ổ đĩa thì chuyển, khác ổ thì chép. Ctrl ép chép, Shift ép chuyển.
        bool move = !control && (shift || paths.All(path =>
            string.Equals(Path.GetPathRoot(path), Path.GetPathRoot(folder), StringComparison.OrdinalIgnoreCase)));
        return move && paths.All(path => string.Equals(Path.GetDirectoryName(path), folder, StringComparison.OrdinalIgnoreCase)) ? null : move;
    }

    /// <summary>Khổ giấy theo milimét. Khổ A quen thuộc thì gọi tên, vì người đọc bản vẽ nghĩ theo A1, A3.</summary>
    public static string Paper(double width, double height)
    {
        string size = Math.Round(width).ToString("0", Vietnamese.Culture) + " × " + Math.Round(height).ToString("0", Vietnamese.Culture) + " mm";
        var (shorter, longer) = width <= height ? (width, height) : (height, width);
        double[] sides = [1189, 841, 594, 420, 297, 210, 148];
        for (int i = 0; i + 1 < sides.Length; i++)
            if (Math.Abs(longer - sides[i]) <= 3 && Math.Abs(shorter - sides[i + 1]) <= 3)
                return "A" + i + (width > height ? " ngang" : " dọc") + " (" + size + ")";
        return size;
    }

    /// <summary>
    /// Bỏ những mục nằm trong một thư mục cũng đang được chọn, vì chúng đi theo thư mục đó.
    /// Giữ lại thì Windows báo lỗi giữa chừng, và hoàn tác không trả được tệp về đúng chỗ.
    /// </summary>
    public static string[] Outermost(IEnumerable<string> paths)
    {
        // Trong Linux, “a” và “A” là hai tệp khác nhau.
        string[] every = [.. paths];
        var same = every.All(path => path.StartsWith(@"\\wsl", StringComparison.OrdinalIgnoreCase)) ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        string[] each = [.. every.Distinct(same)];
        var all = each.ToHashSet(same);
        return [.. each.Where(path =>
        {
            for (string? up = Path.GetDirectoryName(path); up is not null; up = Path.GetDirectoryName(up))
                if (all.Contains(up)) return false;
            return true;
        })];
    }

    /// <summary>
    /// Windows cắt mọi dấu chấm và dấu cách ở cuối đường dẫn, và một dấu chấm lẻ ở cuối mỗi cấp bên trong.
    /// Tên như vậy chỉ do Linux hoặc công cụ khác tạo ra, và mọi lệnh nhắm vào nó sẽ rơi vào mục có tên đã cắt.
    /// </summary>
    internal static bool IsShortened(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return false;
        string[] parts = path.Split('\\', '/');
        // Tên máy chủ và tên chia sẻ thì Windows giữ nguyên, ví dụ “\\nas.local.\du-an”.
        if (parts is ["", "", ..]) parts = parts[Math.Min(4, parts.Length)..];
        if (parts.Length == 0) return false;
        return parts[^1] is not ("." or "..") && parts[^1].EndsWith('.') || parts[^1].EndsWith(' ')
            || parts[..^1].Any(part => part != "." && part.EndsWith('.') && !part.EndsWith("..", StringComparison.Ordinal));
    }

    /// <summary>Câu báo sau khi xoá: nói đúng là còn lấy lại được hay không.</summary>
    public static string Deleted(string what, bool bin) => bin ? "Đã đưa " + what + " vào Thùng rác." : "Đã xoá hẳn " + what + ".";

    static readonly HashSet<string> Reserved = new(
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(i => new[] { "COM" + i, "LPT" + i })],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Lý do tên không dùng được trên Windows, hoặc null. Kiểm giống nhau trên mọi hệ điều hành.</summary>
    public static string? NameProblem(string name) =>
        name.Length == 0 ? "Hãy nhập tên."
        : name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0 || name.Any(char.IsControl)
            ? "Tên không được chứa \\ / : * ? \" < > |"
        : name[^1] is '.' or ' ' ? "Tên không được kết thúc bằng dấu chấm hoặc dấu cách."
        : Reserved.Contains(name.Split('.')[0]) ? "Windows dành riêng tên này."
        : null;
}

public sealed partial class LocalFiles : IFiles
{
    /// <summary>
    /// Chỉ bài kiểm đặt: phần đầu của những đường dẫn được phép ghi. Ứng dụng thật để null.
    /// Một phép thử bấm ngẫu nhiên từng đi ra khỏi thư mục tạm và xoá tệp của Windows.
    /// </summary>
    internal static string? OnlyUnder { get; set; }

    /// <summary>Gọi trước mọi việc có thể đổi máy: ghi, đổi tên, xoá, chép và mở tệp bằng ứng dụng khác.</summary>
    internal static void Writable(params IEnumerable<string> paths)
    {
        if (OnlyUnder is not { } start) return;
        foreach (string path in paths)
            if (!Path.GetFullPath(path).StartsWith(start, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Bài kiểm định ghi ra ngoài thư mục tạm: " + path);
    }

    /// <summary>Gọi trước mọi việc nhắm vào một tên cụ thể, để không làm nhầm sang mục nằm cạnh.</summary>
    internal static void Exact(params IEnumerable<string> paths)
    {
        if (OperatingSystem.IsWindows() && paths.FirstOrDefault(FileText.IsShortened) is { } path)
            throw new FileProblem("“" + path + "” có tên kết thúc bằng dấu chấm hoặc dấu cách. Windows sẽ nhầm nó với tên không có phần đuôi đó, nên chưa làm gì cả.");
    }

    /// <summary>Lỗi hay gặp thì nói cách xử lý. .NET không có lời báo tiếng Việt, nên câu gốc chỉ dùng cho lỗi lạ.</summary>
    /// <param name="failed">Mở đầu câu khi gặp lỗi lạ. Bỏ trống là đọc không được.</param>
    static string Explain(Exception ex, string path, string? failed = null) =>
        (ex is System.ComponentModel.Win32Exception native ? native.NativeErrorCode : ex.HResult & 0xFFFF) switch
        {
            2 or 3 => "Không còn thấy “" + path + "”. Có thể đã bị đổi tên hoặc xoá.",
            5 => "Bạn chưa có quyền vào “" + path + "”.",
            // Bản vẽ đang mở trong AutoCAD, bảng tính đang mở trong Excel.
            32 or 33 => "“" + path + "” đang mở trong chương trình khác. Đóng tệp đó rồi thử lại.",
            _ => (failed ?? "Chưa đọc được “" + path + "”") + ": " + ex.Message,
        };

    static bool Expected(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.ComponentModel.Win32Exception;

    public Task<IReadOnlyList<FileItem>> ListAsync(string folder, CancellationToken cancel) => Task.Run<IReadOnlyList<FileItem>>(() =>
    {
        try
        {
            Exact(folder);
            var items = new List<FileItem>();
            var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
            {
                cancel.ThrowIfCancellationRequested();
                bool hidden = (entry.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;
                if (entry is FileInfo file)
                {
                    var (kind, type) = FileText.Describe(file.Name);
                    items.Add(new FileItem(file.Name, file.FullName, kind, type, file.Length, file.LastWriteTime, hidden));
                }
                else items.Add(new FileItem(entry.Name, entry.FullName, FileKind.Folder, "Thư mục", null, entry.LastWriteTime, hidden));
            }
            return items;
        }
        catch (Exception ex) when (Expected(ex)) { throw new FileProblem(Explain(ex, folder)); }
    }, cancel);

    public IReadOnlyList<FileItem> Drives()
    {
        // Ổ mạng mất kết nối bắt chờ hơn 20 giây mới trả lời. Hỏi mọi ổ cùng lúc và không đợi ổ mạng quá một giây.
        var asked = DriveInfo.GetDrives().Select(drive => (Network: drive.DriveType == DriveType.Network, Answer: Task.Run(() => Describe(drive)))).ToArray();
        var limit = Task.Delay(1000);
        List<FileItem> drives = [.. asked.Where(one => !one.Network || Task.WaitAny(one.Answer, limit) == 0).Select(one => one.Answer.Result).OfType<FileItem>()];
        // Không hỏi dung lượng ở đây, vì chạm vào là WSL khởi động.
        foreach (var (name, _) in WslDisks.Find()) drives.Add(new FileItem(name, @"\\wsl.localhost\" + name, FileKind.Drive, "Linux trong WSL", null, null));
        return drives;

        static FileItem? Describe(DriveInfo drive)
        {
            try
            {
                if (!drive.IsReady) return null;
                string label = drive.VolumeLabel is { Length: > 0 } name ? name : "Ổ đĩa";
                return new FileItem(label + " (" + drive.Name.TrimEnd('\\') + ")", drive.RootDirectory.FullName, FileKind.Drive,
                    "Trống " + FileText.Bytes(drive.AvailableFreeSpace) + " / " + FileText.Bytes(drive.TotalSize), null, null);
            }
            // Ổ mạng rớt hoặc thẻ nhớ rút giữa chừng: bỏ qua ổ đó.
            catch (Exception ex) when (Expected(ex)) { return null; }
        }
    }

    public bool FolderExists(string path) => Directory.Exists(path);
    public bool FileExists(string path) => File.Exists(path);

    public void Open(string path)
    {
        Writable(path);
        Exact(path);
        try { using var _ = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) ?? "" }); }
        catch (Exception ex) when (Expected(ex) || ex is InvalidOperationException) { throw new FileProblem(Explain(ex, Path.GetFileName(path), "Chưa mở được “" + Path.GetFileName(path) + "”")); }
    }

    public string CreateFolder(string parent)
    {
        Writable(parent);
        Exact(parent);
        try
        {
            // Tạo thư mục sẽ tạo luôn cả thư mục cha đã bị đổi tên hoặc xoá.
            if (!Directory.Exists(parent)) throw new FileProblem("Thư mục này không còn ở chỗ cũ. Nhấn F5 để làm mới.");
            string name = "Thư mục mới";
            for (int i = 2; Path.Exists(Path.Combine(parent, name)); i++) name = "Thư mục mới (" + i + ")";
            return Directory.CreateDirectory(Path.Combine(parent, name)).FullName;
        }
        catch (Exception ex) when (Expected(ex)) { throw new FileProblem(Explain(ex, parent, "Chưa tạo được thư mục")); }
    }

    public string Rename(string path, string name)
    {
        if (FileText.NameProblem(name) is { } problem) throw new FileProblem(problem);
        string target = Path.Combine(Path.GetDirectoryName(path)!, name);
        if (target == path) return path;
        Writable(path, target);
        Exact(path);
        // Chỉ đổi hoa thường thì đích chính là tệp này trên Windows, không phải trùng tên.
        if (!string.Equals(target, path, StringComparison.OrdinalIgnoreCase) && Path.Exists(target))
            throw new FileProblem("Đã có “" + name + "” trong thư mục này.");
        try
        {
            if (Directory.Exists(path)) Directory.Move(path, target);
            else File.Move(path, target);
            return target;
        }
        // Tệp bên trong đang mở thì Windows báo thiếu quyền trên cả thư mục.
        catch (IOException ex) when ((ex.HResult & 0xFFFF) == 5 && Directory.Exists(path))
        { throw new FileProblem("Chưa đổi được tên “" + Path.GetFileName(path) + "”. Có thể một tệp bên trong đang mở. Đóng tệp đó rồi thử lại."); }
        catch (Exception ex) when (Expected(ex)) { throw new FileProblem(Explain(ex, Path.GetFileName(path), "Chưa đổi được tên")); }
    }

    public bool HasBin(string path)
    {
        // Linux trong WSL và máy khác trong mạng.
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        try { return new DriveInfo(Path.GetPathRoot(path) ?? "").DriveType == DriveType.Fixed; }
        catch (ArgumentException) { return true; }
    }

    public Task<bool> RecycleAsync(IReadOnlyList<string> paths, nint owner) => Shell(Delete, paths, null, owner);

    public async Task<bool> TransferAsync(IReadOnlyList<string> paths, string folder, bool move, nint owner)
    {
        foreach (string path in paths)
            if (Inside(folder, path)) throw new FileProblem("Không thể đưa “" + Path.GetFileName(path) + "” vào chính nó.");
        // Thư mục đích không còn thì Windows lặng lẽ đổi tên tệp thành tên thư mục đó.
        if (!await Task.Run(() => Directory.Exists(folder)))
            throw new FileProblem("Không còn thấy thư mục “" + folder + "”, nên chưa " + (move ? "chuyển" : "chép") + " gì.");
        return await Shell(move ? Move : Copy, paths, folder, owner);
    }

    /// <summary>Thư mục đích nằm trong (hoặc chính là) mục đang chuyển.</summary>
    internal static bool Inside(string folder, string path) =>
        (Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar)
            .StartsWith(Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    // Windows tự hiện tiến độ, hỏi khi trùng tên và cho Ctrl+Z trong File Explorer.
    const uint Move = 1, Copy = 2, Delete = 3;
    const ushort AllowUndo = 0x40, RenameOnCollision = 0x8, WarnIfPermanent = 0x4000;

    static Task<bool> Shell(uint action, IReadOnlyList<string> paths, string? folder, nint owner)
    {
        var touched = folder is null ? paths : paths.Append(folder);
        Writable(touched);
        Exact(touched);
        if (!OperatingSystem.IsWindows()) throw new FileProblem("Thao tác này chỉ chạy trên Windows.");
        ushort flags = AllowUndo;
        if (action == Delete) flags |= WarnIfPermanent;
        // Dán vào đúng thư mục nguồn: tạo “… - Copy” thay vì báo trùng.
        else if (action == Copy && paths.All(p => string.Equals(Path.GetDirectoryName(p), folder, StringComparison.OrdinalIgnoreCase)))
            flags |= RenameOnCollision;
        var done = new TaskCompletionSource<bool>();
        var thread = Worker(() =>
        {
            var from = Marshal.StringToHGlobalUni(string.Join('\0', paths) + "\0\0");
            var to = folder is null ? 0 : Marshal.StringToHGlobalUni(folder + "\0\0");
            try
            {
                var request = new Operation { Owner = owner, Action = action, From = from, To = to, Flags = flags };
                int code = SHFileOperation(ref request);
                // 1223 và 0x75: người dùng bấm Hủy.
                if (code is 0 or 1223 or 0x75) done.SetResult(code == 0 && request.Aborted == 0);
                else done.SetException(new FileProblem("Windows chưa làm được thao tác này (mã " + code + ")."));
            }
            finally { Marshal.FreeHGlobal(from); Marshal.FreeHGlobal(to); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    /// <summary>Tiến trình chỉ thoát khi luồng này xong. Cắt ngang thì tệp đích có thể đủ kích thước mà sai nội dung.</summary>
    internal static Thread Worker(ThreadStart work) => new(work) { IsBackground = false };

    [StructLayout(LayoutKind.Sequential)]
    struct Operation
    {
        public nint Owner;
        public uint Action;
        public nint From, To;
        public ushort Flags;
        public int Aborted;
        public nint Mappings, Title;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHFileOperationW")]
    private static partial int SHFileOperation(ref Operation request);
}
