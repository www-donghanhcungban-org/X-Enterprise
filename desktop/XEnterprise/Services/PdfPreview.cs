using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;

namespace XEnterprise.Services;

/// <summary>
/// Trang đầu của tệp PDF, vẽ bằng bộ đọc PDF có sẵn trong Windows 10 và 11 (Windows.Data.Pdf).
/// Gọi thẳng giao diện COM để không phải thêm gói nào và ứng dụng vẫn dựng được trên Linux.
/// </summary>
static unsafe partial class PdfPreview
{
    static readonly Guid
        DocumentStatics = new("433a0b5f-c007-4788-90f2-08143d922599"),
        RenderOptions = new("3c98056f-b7cf-4c29-9a04-52d90267f425"),
        RandomAccessStream = new("905a0fe1-bc53-11df-8c49-001e4fc686da"),
        AsyncInfo = new("00000036-0000-0000-c000-000000000046");

    public const int WrongPassword = unchecked((int)0x8007052B);
    /// <summary>Windows nhân kích thước xin với độ phóng của màn hình. 0 là chưa đo.</summary>
    static double zoom;
    /// <summary>Bị hủy mà Windows vẫn chưa dừng sau chừng này thì thôi chờ, để một tệp treo không giữ chỗ mãi.</summary>
    static readonly TimeSpan Patience = TimeSpan.FromMinutes(2);

    /// <summary>Một con trỏ COM, nhả ngay khi ra khỏi khối để tệp không bị giữ.</summary>
    readonly ref struct Com(nint at)
    {
        public nint At { get; } = at;
        /// <summary>Hàm thứ slot trong bảng hàm. Ba ô đầu là IUnknown, giao diện WinRT thêm ba ô của IInspectable.</summary>
        public void* this[int slot] => (*(void***)At)[slot];
        public void Dispose() { if (At != 0) _ = Marshal.Release(At); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Extent { public float Width, Height; }

    /// <summary>
    /// Vẽ trang đầu, cạnh dài bằng longest điểm ảnh. Kích thước trang tính bằng milimét.
    /// Khi bị hủy, chỉ trả về sau khi Windows đã thật sự ngừng vẽ và nhả tệp, nên gọi ở luồng riêng.
    /// </summary>
    /// <exception cref="COMException">Tệp hỏng hoặc có mật khẩu (<see cref="WrongPassword"/>).</exception>
    public static (Bitmap Picture, int Pages, double Width, double Height) Draw(string path, int longest, CancellationToken cancel)
    {
        const int ReadOnlyShareAll = 0x40, Normal = 0x80;
        Check(SHCreateStreamOnFileEx(path, ReadOnlyShareAll, Normal, 0, 0, out nint file));
        using var source = new Com(file);
        try { return Draw(source, longest, cancel); }
        finally { if (cancel.IsCancellationRequested) Settle(source); }
    }

    /// <summary>Windows báo đã hủy ngay nhưng vẫn vẽ nốt ở luồng của nó. Khi chỉ còn mình ta giữ luồng đọc tệp là nó đã xong.</summary>
    static void Settle(Com source)
    {
        long started = Environment.TickCount64;
        while (Environment.TickCount64 - started < Patience.TotalMilliseconds)
        {
            Marshal.AddRef(source.At);
            if (Marshal.Release(source.At) <= 1) return;
            Thread.Sleep(50);
        }
    }

    static (Bitmap Picture, int Pages, double Width, double Height) Draw(Com source, int longest, CancellationToken cancel)
    {
        Check(CreateRandomAccessStreamOverStream(source.At, 0, RandomAccessStream, out nint opened));
        using var stream = new Com(opened);

        nint text = 0, made = 0;
        Check(WindowsCreateString("Windows.Data.Pdf.PdfDocument", 28, out text));
        try { Check(RoGetActivationFactory(text, DocumentStatics, out made)); }
        finally { _ = WindowsDeleteString(text); }
        using var statics = new Com(made);

        Check(((delegate* unmanaged<nint, nint, nint*, int>)statics[8])(statics.At, stream.At, &made)); // LoadFromStreamAsync
        using var loading = new Com(made);
        Wait(loading, cancel);
        Check(((delegate* unmanaged<nint, nint*, int>)loading[8])(loading.At, &made)); // GetResults
        using var document = new Com(made);

        uint pages = 0;
        Check(((delegate* unmanaged<nint, uint*, int>)document[7])(document.At, &pages)); // PageCount
        Check(((delegate* unmanaged<nint, uint, nint*, int>)document[6])(document.At, 0, &made)); // GetPage
        using var page = new Com(made);
        Extent size = default;
        Check(((delegate* unmanaged<nint, Extent*, int>)page[10])(page.At, &size)); // Size, 96 điểm mỗi inch

        Check(WindowsCreateString("Windows.Data.Pdf.PdfPageRenderOptions", 37, out text));
        try { Check(RoActivateInstance(text, out made)); }
        finally { _ = WindowsDeleteString(text); }
        using var any = new Com(made);
        Check(Marshal.QueryInterface(any.At, RenderOptions, out made));
        using var options = new Com(made);
        // Chế độ tương phản cao của Windows đảo màu bản vẽ; hình xem trước phải đúng màu gốc.
        Check(((delegate* unmanaged<nint, byte, int>)options[15])(options.At, 1)); // IsIgnoringHighContrast

        bool wide = size.Width >= size.Height;
        const int Probe = 64;
        // Bản vẽ nhiều nét mất cả nửa giây mỗi lần vẽ, nên chỉ vẽ thử một lần rồi nhớ hệ số.
        if (zoom == 0) zoom = (double)LongSide(Render(page, options, wide, Probe, cancel)) / Probe;
        int side = Math.Max(1, (int)Math.Round(longest / zoom));
        byte[] drawn = Render(page, options, wide, side, cancel);
        // Người dùng vừa đổi độ phóng màn hình thì lần sau vẽ đúng cỡ.
        zoom = (double)LongSide(drawn) / side;
        using var image = new MemoryStream(drawn);
        const double Millimetres = 25.4 / 96;
        return (new Bitmap(image), (int)pages, size.Width * Millimetres, size.Height * Millimetres);
    }

    /// <summary>Vẽ một trang thành PNG. Đặt cạnh dài, cạnh kia Windows tự tính theo tỷ lệ trang.</summary>
    static byte[] Render(Com page, Com options, bool wide, int side, CancellationToken cancel)
    {
        Check(((delegate* unmanaged<nint, uint, int>)options[wide ? 9 : 11])(options.At, (uint)side)); // DestinationWidth, DestinationHeight
        nint made = 0;
        using var memory = new Com(SHCreateMemStream(0, 0));
        Check(CreateRandomAccessStreamOverStream(memory.At, 0, RandomAccessStream, out made));
        using var target = new Com(made);
        Check(((delegate* unmanaged<nint, nint, nint, nint*, int>)page[7])(page.At, target.At, options.At, &made)); // RenderWithOptionsToStreamAsync
        using var drawing = new Com(made);
        Wait(drawing, cancel);
        Check(((delegate* unmanaged<nint, int>)drawing[8])(drawing.At)); // GetResults
        ulong length = 0;
        var seek = (delegate* unmanaged<nint, long, uint, ulong*, int>)memory[5];
        Check(seek(memory.At, 0, 2, &length));
        Check(seek(memory.At, 0, 0, null));
        var bytes = new byte[length];
        uint read = 0;
        fixed (byte* first = bytes) Check(((delegate* unmanaged<nint, byte*, uint, uint*, int>)memory[3])(memory.At, first, (uint)length, &read));
        return bytes;
    }

    /// <summary>Cạnh dài ghi trong đầu tệp PNG.</summary>
    static int LongSide(byte[] png)
    {
        if (png.Length < 24) throw new COMException("Windows không vẽ được trang PDF.");
        return Math.Max(1, Math.Max(BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20))));
    }

    /// <summary>Chờ một thao tác của Windows. Hỏi trạng thái thay vì đăng ký nhận tin, vì đang ở luồng riêng và chỉ chờ một việc.</summary>
    static void Wait(Com work, CancellationToken cancel)
    {
        Check(Marshal.QueryInterface(work.At, AsyncInfo, out nint made));
        using var info = new Com(made);
        while (true)
        {
            int status = 0, problem = 0;
            Check(((delegate* unmanaged<nint, int*, int>)info[7])(info.At, &status));
            if (status == 1) return;
            if (status != 0)
            {
                Check(((delegate* unmanaged<nint, int*, int>)info[8])(info.At, &problem));
                Check(problem);
                throw new OperationCanceledException(cancel);
            }
            if (cancel.IsCancellationRequested)
            {
                _ = ((delegate* unmanaged<nint, int>)info[9])(info.At); // Cancel
                cancel.ThrowIfCancellationRequested();
            }
            Thread.Sleep(4);
        }
    }

    static void Check(int result) { if (result < 0) Marshal.ThrowExceptionForHR(result); }

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateStreamOnFileEx(string path, uint mode, uint attributes, int create, nint template, out nint stream);
    [LibraryImport("shlwapi.dll")]
    private static partial nint SHCreateMemStream(nint start, uint length);
    [LibraryImport("shcore.dll")]
    private static partial int CreateRandomAccessStreamOverStream(nint stream, uint options, in Guid kind, out nint made);
    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(nint name, in Guid kind, out nint factory);
    [LibraryImport("combase.dll")]
    private static partial int RoActivateInstance(nint name, out nint made);
    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string text, uint length, out nint made);
    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(nint text);
}
