using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace XEnterprise.Services;

/// <summary>Nội dung xem trước của một tệp: hình, chữ, hoặc lời giải thích khi không xem được.</summary>
public sealed record Preview(Bitmap? Picture = null, string? Text = null, string? Note = null)
{
    public IReadOnlyList<PreviewFact> Facts { get; init; } = [];
}

public sealed record PreviewFact(string Name, string Value);

public static class PreviewText
{
    public const int MostBytes = 64 * 1024, MostLines = 400, MostColumns = 400;

    static PreviewText() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Đọc phần đầu tệp thành chữ, hoặc null khi đây là tệp nhị phân.</summary>
    public static string? Read(ReadOnlySpan<byte> head, bool cut)
    {
        string text;
        if (head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) text = Encoding.Unicode.GetString(head[2..(head.Length & ~1)]);
        else if (head.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) text = Encoding.BigEndianUnicode.GetString(head[2..(head.Length & ~1)]);
        else
        {
            if (head.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) head = head[3..];
            if (head.Contains((byte)0)) return null;
            try
            {
                var decoder = new UTF8Encoding(false, throwOnInvalidBytes: true).GetDecoder();
                var letters = new char[head.Length];
                // Chỗ cắt có thể rơi giữa một chữ có dấu; không flush thì phần dở đó được bỏ qua thay vì báo lỗi.
                text = new string(letters, 0, decoder.GetChars(head, letters, flush: !cut));
            }
            // Tệp cũ của Windows tiếng Việt: dấu thanh là ký tự riêng, phải ghép lại.
            catch (DecoderFallbackException) { text = Encoding.GetEncoding(1258).GetString(head).Normalize(NormalizationForm.FormC); }
        }
        if (text.Count(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t' or '\f')) > text.Length / 100) return null;
        return Shorten(text);
    }

    /// <summary>Vài trăm dòng đầu, dòng quá dài thì cắt, để tệp một dòng vài MB không làm đứng cửa sổ.</summary>
    static string Shorten(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var shown = lines.Take(MostLines).Select(line => line.Length > MostColumns ? line[..MostColumns] + "…" : line);
        return string.Join('\n', shown).Replace("\t", "    ").TrimEnd();
    }
}

public sealed partial class LocalFiles
{
    const int PictureSize = 1024;
    // Chữ trên trang giấy nhỏ hơn nét ảnh chụp, nên vẽ lớn hơn để kéo rộng khung vẫn đọc được.
    const int PdfSize = 1600;
    // Ô lưới cao 96 điểm, đủ nét tới màn hình phóng 200%.
    const int ThumbSize = 256;

    // Tệp chỉ có trên mây (OneDrive, Google Drive): đọc nội dung là tải cả tệp về.
    const FileAttributes InCloud = FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    // Bộ tạo ảnh của ứng dụng khác có thể chậm; hai việc một lúc là đủ để một tệp chậm không chặn tệp kế.
    static readonly SemaphoreSlim Pictures = new(2);
    // PDF có hàng riêng, để vài bản vẽ nặng không chặn ảnh thu nhỏ của tệp khác.
    internal static readonly SemaphoreSlim Papers = new(2);
    static readonly TimeSpan PdfPatience = TimeSpan.FromSeconds(20);
    // Lưới có hàng riêng, để một thư mục đầy bản vẽ không làm khung xem trước phải chờ.
    static readonly SemaphoreSlim Thumbs = new(3), PaperThumbs = new(1);
    static readonly TimeSpan ThumbPatience = TimeSpan.FromSeconds(8);

    public async Task<Bitmap?> ThumbAsync(FileItem item, CancellationToken cancel)
    {
        bool office = item.Type is "Word" or "Excel" or "PowerPoint", paper = item.Type == "PDF";
        if (!OperatingSystem.IsWindows() && item.Kind != FileKind.Image) return null;
        if (!office && !paper && item.Kind is not (FileKind.Image or FileKind.Cad or FileKind.Media)) return null;
        try
        {
            if ((await Task.Run(() => File.GetAttributes(item.Path), cancel) & InCloud) != 0) return null;
            var made = await ShellThumbAsync(item, cancel);
            if (made is not null || !paper) return made;
            return (await PageAsync(item.Path, ThumbSize, PaperThumbs, ThumbPatience, cancel)).Picture;
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return null; }
        catch (Exception ex) when (Expected(ex) || Undrawable(ex)) { return null; }
    }

    static async Task<Bitmap?> ShellThumbAsync(FileItem item, CancellationToken cancel)
    {
        await Thumbs.WaitAsync(cancel);
        try
        {
            var made = await OnThread(() => OperatingSystem.IsWindows() ? Thumbnail(item.Path, ThumbSize, trim: item.Kind == FileKind.Cad) : null, ApartmentState.STA);
            if (made is null && item.Kind == FileKind.Image) made = await Task.Run(() => Decode(item.Path, null, ThumbSize).Item1, CancellationToken.None);
            if (cancel.IsCancellationRequested) { made?.Dispose(); cancel.ThrowIfCancellationRequested(); }
            return made;
        }
        finally { Thumbs.Release(); }
    }

    public async Task<Preview> PreviewAsync(FileItem item, CancellationToken cancel)
    {
        try
        {
            if ((await Task.Run(() => File.GetAttributes(item.Path), cancel) & InCloud) != 0)
                return new Preview(Note: "Tệp đang ở trên mây. Mở tệp để tải về máy.");
            if (item.Type == "PDF" && OperatingSystem.IsWindows() && await PdfAsync(item, cancel) is { } page) return page;
            if (item.Type == "Excel" && Path.GetExtension(item.Path).ToLowerInvariant() is ".xlsx" or ".xlsm")
                return await Task.Run(() => SheetOf(item.Path, cancel), cancel);
            if (item.Kind == FileKind.Image && await PictureAsync(item, cancel) is { } image) return image;
            bool words = item.Kind is FileKind.Code or FileKind.Image || item.Type is "Văn bản" or "Bảng CSV" or "Phụ đề"
                || item.Kind == FileKind.Other && item.Type.StartsWith("Tệp", StringComparison.Ordinal);
            if (words && await Task.Run(() => TextOf(item.Path), cancel) is { } text)
                return text.Length > 0 ? new Preview(Text: text) : new Preview(Note: "Tệp này trống.");
            if (item.Kind != FileKind.Image && await PictureAsync(item, cancel) is { } picture) return picture;
            return new Preview(Note: "Loại tệp này chưa có hình xem trước.");
        }
        catch (Exception ex) when (Expected(ex)) { return new Preview(Note: Explain(ex, item.Name)); }
    }

    static string? TextOf(string path)
    {
        // Cho phép ứng dụng khác ghi, đổi tên hoặc xoá tệp trong lúc xem.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var head = new byte[PreviewText.MostBytes];
        int length = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return PreviewText.Read(head.AsSpan(0, length), cut: length == head.Length);
    }

    static Preview SheetOf(string path, CancellationToken cancel)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var (text, shown, sheets) = SheetPreview.Read(stream, cancel);
            var fact = new PreviewFact("Trang tính", sheets.Length == 1 ? shown : "“" + shown + "”, trong " + sheets.Length.ToString("N0", Vietnamese.Culture) + " trang");
            return text.Length > 0 ? new Preview(Text: text) { Facts = [fact] } : new Preview(Note: "Phần đầu trang tính này trống.") { Facts = [fact] };
        }
        catch (InvalidDataException) { return new Preview(Note: "Không đọc được tệp Excel này. Có thể tệp có mật khẩu, bị hỏng hoặc quá lớn."); }
    }

    /// <summary>Trang đầu của PDF. Null khi Windows không vẽ được, để thử tiếp bộ tạo ảnh thu nhỏ.</summary>
    static async Task<Preview?> PdfAsync(FileItem item, CancellationToken cancel)
    {
        try
        {
            var (picture, pages, width, height) = await PageAsync(item.Path, PdfSize, Papers, PdfPatience, cancel);
            return new Preview(Picture: picture)
            {
                Facts = [new("Số trang", pages.ToString("N0", Vietnamese.Culture)), new("Khổ giấy", FileText.Paper(width, height))],
            };
        }
        catch (COMException ex) when (ex.HResult == PdfPreview.WrongPassword) { return new Preview(Note: "Tệp PDF này có mật khẩu."); }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return await PictureAsync(item, cancel) ?? new Preview(Note: "Trang đầu quá nặng nên chưa vẽ kịp. Mở tệp để xem.");
        }
        // Trang quá dẹt hoặc hỏng: thử tiếp bộ tạo ảnh thu nhỏ của máy.
        catch (Exception ex) when (Undrawable(ex)) { return null; }
    }

    static bool Undrawable(Exception ex) => ex is COMException or ArgumentException or DllNotFoundException or EntryPointNotFoundException;

    /// <summary>Vẽ trang đầu PDF trong hàng chờ của nơi gọi. Bị hủy khi quá thời gian chờ hoặc khi nơi gọi thôi cần.</summary>
    static async Task<(Bitmap Picture, int Pages, double Width, double Height)> PageAsync(string path, int size, SemaphoreSlim line, TimeSpan patience, CancellationToken cancel)
    {
        await line.WaitAsync(cancel);
        var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        stop.CancelAfter(patience);
        var halt = stop.Token;
        var drawing = OnThread(() => PdfPreview.Draw(path, size, halt), ApartmentState.MTA);
        // Bị hủy rồi Windows vẫn vẽ nốt. Giữ chỗ tới lúc nó dừng hẳn, để lướt qua nhiều bản vẽ nặng không dồn thành chục lượt vẽ cùng lúc.
        _ = drawing.ContinueWith(done => { _ = done.Exception; line.Release(); stop.Dispose(); }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        try
        {
            var made = await drawing.WaitAsync(halt);
            if (cancel.IsCancellationRequested) { made.Picture.Dispose(); cancel.ThrowIfCancellationRequested(); }
            return made;
        }
        catch (OperationCanceledException)
        {
            // Hình vẽ xong đúng lúc bị hủy thì không còn ai nhận.
            _ = drawing.ContinueWith(done => done.Result.Picture.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
            throw;
        }
    }

    static async Task<Preview?> PictureAsync(FileItem item, CancellationToken cancel)
    {
        await Pictures.WaitAsync(cancel);
        try
        {
            // Bộ tạo ảnh của AutoCAD và Office cần luồng STA.
            var made = await OnThread(() => OperatingSystem.IsWindows() ? Thumbnail(item.Path, PictureSize, trim: item.Kind == FileKind.Cad) : null, ApartmentState.STA);
            string? pixels = null;
            if (item.Kind == FileKind.Image) (made, pixels) = await Task.Run(() => Decode(item.Path, made, PictureSize), CancellationToken.None);
            if (cancel.IsCancellationRequested) { made?.Dispose(); cancel.ThrowIfCancellationRequested(); }
            return made is null ? null : new Preview(Picture: made) { Facts = pixels is null ? [] : [new("Khổ ảnh", pixels)] };
        }
        finally { Pictures.Release(); }
    }

    /// <summary>Kích thước thật của ảnh, và tự giải mã khi Windows không có ảnh thu nhỏ.</summary>
    static (Bitmap?, string?) Decode(string path, Bitmap? made, int size)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var codec = SKCodec.Create(stream);
        if (codec is null) return (made, null);
        // Ảnh chụp dọc bằng điện thoại thường lưu nằm ngang kèm cờ xoay.
        bool turned = codec.EncodedOrigin >= SKEncodedOrigin.LeftTop;
        var (width, height) = turned ? (codec.Info.Height, codec.Info.Width) : (codec.Info.Width, codec.Info.Height);
        if (made is null)
        {
            using var again = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            made = codec.Info.Width > size ? Bitmap.DecodeToWidth(again, size) : new Bitmap(again);
        }
        return (made, width.ToString("N0", Vietnamese.Culture) + " × " + height.ToString("N0", Vietnamese.Culture) + " px");
    }

    static Task<T> OnThread<T>(Func<T> work, ApartmentState state)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { done.SetResult(work()); }
            catch (Exception ex) { done.SetException(ex); }
        }) { IsBackground = true };
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(state);
        thread.Start();
        return done.Task;
    }

    // ---- Ảnh thu nhỏ của Windows ----

    /// <summary>Phần ảnh còn lại sau khi bỏ viền trắng. AutoCAD đặt bản vẽ vào khung vuông và để trắng phần thừa.</summary>
    internal static PixelRect Trim(ReadOnlySpan<uint> pixels, int width, int height)
    {
        const uint white = 0xFFFFFF;
        int top = 0, bottom = height, left = 0, right = width;
        while (top < bottom && Blank(pixels, top * width, 1, width)) top++;
        // Cả ảnh đều trắng thì để nguyên.
        if (top == bottom) return new PixelRect(0, 0, width, height);
        while (Blank(pixels, (bottom - 1) * width, 1, width)) bottom--;
        while (Blank(pixels, top * width + left, width, bottom - top)) left++;
        while (Blank(pixels, top * width + right - 1, width, bottom - top)) right--;
        // Hình trong bản vẽ chỉ rộng 256 điểm, Windows phóng lên nên hàng giáp viền bị pha trắng. Bỏ luôn hàng đó.
        int seam = Math.Max(width, height) / 256;
        if (left > 0) left += seam;
        if (top > 0) top += seam;
        if (right < width) right -= seam;
        if (bottom < height) bottom -= seam;
        return right > left && bottom > top ? new PixelRect(left, top, right - left, bottom - top) : new PixelRect(0, 0, width, height);

        static bool Blank(ReadOnlySpan<uint> pixels, int start, int step, int count)
        {
            for (int i = 0; i < count; i++)
                if ((pixels[start + i * step] & white) != white) return false;
            return true;
        }
    }

    static unsafe Bitmap? Thumbnail(string path, int size, bool trim)
    {
        const int BiggerIsFine = 1, ThumbnailOnly = 8;
        if (SHCreateItemFromParsingName(path, 0, typeof(IShellItemImageFactory).GUID, out var factory) != 0) return null;
        // Khung xem trước nhận ảnh lớn hơn cỡ xin; lưới thì không, vì phải giữ hàng trăm ảnh.
        if (factory.GetImage(new Extent { Width = size, Height = size }, (size == PictureSize ? BiggerIsFine : 0) | ThumbnailOnly, out nint handle) != 0) return null;
        nint screen = 0;
        try
        {
            if (GetObject(handle, sizeof(BitmapInfo), out var info) == 0 || info.Width <= 0 || info.Height == 0) return null;
            int width = info.Width, height = Math.Abs(info.Height);
            // Chiều cao âm: dòng đầu ở trên cùng, đúng thứ tự Avalonia cần.
            var header = new BitmapHeader { Size = sizeof(BitmapHeader), Width = width, Height = -height, Planes = 1, Bits = 32 };
            var pixels = new uint[width * height];
            screen = GetDC(0);
            fixed (uint* first = pixels)
            {
                if (GetDIBits(screen, handle, 0, (uint)height, (nint)first, ref header, 0) != height) return null;
                // Nhiều bộ tạo ảnh để trống kênh trong suốt; coi như ảnh đặc thay vì vô hình.
                bool blank = !pixels.AsSpan().ContainsAnyInRange(0x01000000u, uint.MaxValue);
                var kept = trim ? Trim(pixels, width, height) : new PixelRect(0, 0, width, height);
                return new Bitmap(PixelFormat.Bgra8888, blank ? AlphaFormat.Opaque : AlphaFormat.Premul, (nint)(first + kept.Y * width + kept.X),
                    kept.Size, new Vector(96, 96), width * 4);
            }
        }
        finally
        {
            if (screen != 0) _ = ReleaseDC(0, screen);
            _ = DeleteObject(handle);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfo { public int Type, Width, Height, Stride; public ushort Planes, Bits; public nint Pixels; }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapHeader { public int Size, Width, Height; public ushort Planes, Bits; public int Compression, Length, PerMeterX, PerMeterY, Used, Important; }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint context, in Guid kind, out IShellItemImageFactory factory);
    [LibraryImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static partial int GetObject(nint handle, int size, out BitmapInfo info);
    [LibraryImport("gdi32.dll")]
    private static partial int GetDIBits(nint context, nint bitmap, uint start, uint lines, nint pixels, ref BitmapHeader header, uint usage);
    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint handle);
    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint context);
}

[StructLayout(LayoutKind.Sequential)]
struct Extent { public int Width, Height; }

[GeneratedComInterface, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
partial interface IShellItemImageFactory
{
    [PreserveSig]
    int GetImage(Extent size, int flags, out nint bitmap);
}
