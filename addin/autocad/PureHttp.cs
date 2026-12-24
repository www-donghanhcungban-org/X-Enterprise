using System.Security.Cryptography;
using System.Text;

namespace Xmcp;

/// <summary>Phép kiểm yêu cầu HTTP của bridge, không đụng AutoCAD để kiểm được bằng bài tự động.</summary>
public static class PureHttp
{
    public const int MaxBodyBytes = 1 << 20;

    /// <summary>
    /// <c>null</c> khi yêu cầu được đi tiếp. Thứ tự là một phần của phép kiểm: trình duyệt và Host lạ bị chặn trước,
    /// chỉ /health khỏi cần token, và chưa xác thực thì không biết được đường dẫn nào có thật.
    /// </summary>
    public static (int Status, string Error)? Refuse(
        string method, string path, string? origin, string? fetchSite, string? host, string? authorization,
        string? contentType, long contentLength, int port, byte[] token)
    {
        if (origin is not null || fetchSite is not null)
        {
            return (403, "Yêu cầu giống trình duyệt bị từ chối");
        }

        if (!HostAllowed(host, port))
        {
            return (421, "Host không hợp lệ");
        }

        if (path == "/health")
        {
            return method == "GET" ? null : (405, "Chỉ GET");
        }

        if (!Authorized(authorization, token))
        {
            return (401, "Thiếu hoặc sai token");
        }

        switch (path)
        {
            case "/tools":
                return method == "GET" ? null : (405, "Sai phương thức");
            case "/query" or "/execute":
                if (method != "POST")
                {
                    return (405, "Sai phương thức");
                }

                if (contentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) != true)
                {
                    return (415, "Cần Content-Type: application/json");
                }

                return contentLength > MaxBodyBytes ? (413, "Thân yêu cầu quá lớn") : null;
            default:
                return (404, "Không có đường dẫn này (bridge xmcp chưa có job/cancel)");
        }
    }

    /// <summary>Đọc thân UTF-8, dừng ngay khi vượt trần (<c>null</c>): độ dài khai báo có thể thiếu hoặc sai.</summary>
    public static async Task<string?> ReadCapped(Stream input)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await input.ReadAsync(chunk)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBodyBytes)
            {
                return null;
            }
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private static bool HostAllowed(string? host, int port) =>
        host is not null
        && (host.Equals($"127.0.0.1:{port}", StringComparison.OrdinalIgnoreCase)
            || host.Equals($"localhost:{port}", StringComparison.OrdinalIgnoreCase));

    private static bool Authorized(string? header, byte[] token)
    {
        const string Scheme = "Bearer ";
        if (header is null || !header.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var presented = Encoding.UTF8.GetBytes(header[Scheme.Length..].Trim());
        return presented.Length == token.Length && CryptographicOperations.FixedTimeEquals(presented, token);
    }
}
