using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace XEnterprise.Services;

/// <summary>
/// Nhóm một tiến trình với mọi tiến trình nó mở về sau, để dừng được cả nhóm. Kill(entireProcessTree) lần theo tiến trình cha
/// nên bỏ sót cháu khi tiến trình ở giữa chết trước, như python.exe của .venv. Đóng nhóm thì không dừng ai:
/// ứng dụng thoát giữa lúc ghi bộ nhớ thì lượt ghi vẫn chạy cho xong. Ứng dụng cài từ Microsoft Store, như pwsh, do Windows chạy ngoài nhóm.
/// </summary>
sealed partial class ProcessJob : IDisposable
{
    readonly SafeFileHandle? job = OperatingSystem.IsWindows() ? CreateJobObject(0, 0) : null;
    bool holds;

    /// <summary>Tiến trình con mở trước lúc này không vào nhóm, nên tiến trình phải chờ được gán rồi mới mở gì khác.</summary>
    public void Add(Process process) => holds = job is { IsInvalid: false } && AssignProcessToJobObject(job, process.SafeHandle);

    /// <summary>False khi nhóm không giữ tiến trình nào, như trên hệ khác Windows.</summary>
    public bool Terminate() => holds && TerminateJobObject(job!, 1);

    public void Dispose() => job?.Dispose();

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW")]
    private static partial SafeFileHandle CreateJobObject(nint security, nint name);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(SafeFileHandle job, uint code);
}
