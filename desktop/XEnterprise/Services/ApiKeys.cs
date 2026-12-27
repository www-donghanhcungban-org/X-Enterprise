using System.Security.Cryptography;
using System.Text;

namespace XEnterprise.Services;

internal sealed class ApiKeys(string folder)
{
    string FileFor(string scope) => Path.Combine(folder, "api-keys", scope + ".bin");

    public bool Has(string scope) => File.Exists(FileFor(scope));

    public void Delete(string scope)
    {
        try { File.Delete(FileFor(scope)); }
        catch (DirectoryNotFoundException) { }
    }

    public void Save(string scope, string token)
    {
        if (!OperatingSystem.IsWindows()) throw new ChatException("Lưu khóa cần Windows DPAPI.");
        var path = FileFor(scope);
        var bytes = Encoding.UTF8.GetBytes(token);
        byte[] cipher;
        try { cipher = ProtectedData.Protect(bytes, Convert.FromHexString(scope), DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(bytes); }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, cipher);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public string Read(string scope)
    {
        if (!OperatingSystem.IsWindows()) throw new ChatException("Đọc khóa cần Windows DPAPI.");
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(FileFor(scope)), Convert.FromHexString(scope), DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}
