using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace XEnterprise.Tests;

// Git Bash mở bằng quyền cao bật sẵn đặc quyền sao lưu và khôi phục, tiến trình con được thừa kế.
// CreateDirectoryW khi đó bỏ qua ACL, nên bài kiểm mất quyền phải tắt chúng rồi trả lại như cũ.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
sealed class BackupPrivileges : IDisposable
{
    const uint Enabled = 0x2;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct Privilege
    {
        public uint Count;
        public long Luid;
        public uint Attributes;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool LookupPrivilegeValueW(string? system, string name, out long luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool AdjustTokenPrivileges(nint token, bool disableAll, ref Privilege state, uint length,
        out Privilege previous, out uint needed);

    readonly WindowsIdentity identity =
        WindowsIdentity.GetCurrent(TokenAccessLevels.AdjustPrivileges | TokenAccessLevels.Query);
    readonly List<Privilege> restore = [];

    public BackupPrivileges()
    {
        foreach (var name in new[] { "SeBackupPrivilege", "SeRestorePrivilege" })
        {
            if (!LookupPrivilegeValueW(null, name, out var luid)) throw new Win32Exception();
            var off = new Privilege { Count = 1, Luid = luid };
            if (!AdjustTokenPrivileges(identity.Token, false, ref off, (uint)Marshal.SizeOf<Privilege>(),
                out var previous, out _)) throw new Win32Exception();
            if (previous.Count == 1 && (previous.Attributes & Enabled) != 0) restore.Add(previous);
        }
    }

    public void Dispose()
    {
        foreach (var item in restore)
        {
            var state = item;
            AdjustTokenPrivileges(identity.Token, false, ref state, 0, out _, out _);
        }
        identity.Dispose();
    }
}
