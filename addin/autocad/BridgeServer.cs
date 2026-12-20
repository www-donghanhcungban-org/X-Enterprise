using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Xmcp;

/// <summary>
/// Bridge HTTP của X-MCP chạy trong AutoCAD. Chỉ nghe 127.0.0.1, bắt buộc token, từ chối yêu cầu giống trình duyệt
/// (Origin/Sec-Fetch-Site) và Host lạ (chống DNS rebinding). Hợp đồng cùng dạng bridge hiện có: /health, /tools, /query.
/// /execute chạy lệnh ghi có xem trước (xem Writes.cs); chưa có job/cancel.
/// </summary>
public sealed class BridgeServer(MainThread main) : IDisposable
{
    public const int DefaultPort = 8776;
    public const string Version = "0.4.1-mep-preview";
    private const int MaxBodyBytes = 1 << 20;
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ExecuteTimeout = TimeSpan.FromSeconds(60);
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly CancellationTokenSource _stop = new();
    private HttpListener? _listener;
    private byte[] _token = [];
    private int _port;

    public string Prefix { get; private set; } = "";

    public void Start()
    {
        _port = ReadPort();
        _token = Encoding.UTF8.GetBytes(LoadToken());
        Prefix = $"http://127.0.0.1:{_port}/";
        _listener = new HttpListener();
        _listener.Prefixes.Add(Prefix);
        _listener.Start();
        _ = Task.Run(AcceptLoop);
    }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            _listener?.Close();
        }
        catch (ObjectDisposedException)
        {
            // đã đóng
        }
    }

    internal static int ReadPort()
    {
        var raw = Environment.GetEnvironmentVariable("XMCP_AUTOCAD_PORT");
        return int.TryParse(raw, out var port) && port is >= 1024 and <= 65535 ? port : DefaultPort;
    }

    /// <summary>Token từ biến môi trường hoặc file riêng của X-MCP; chưa có thì tạo (256 bit ngẫu nhiên).</summary>
    internal static string LoadToken()
    {
        var fromEnv = Environment.GetEnvironmentVariable("XMCP_AUTOCAD_BRIDGE_TOKEN")?.Trim();
        if (!string.IsNullOrEmpty(fromEnv))
        {
            return fromEnv.Length >= 32 ? fromEnv : throw new InvalidOperationException("token bridge quá ngắn (cần ≥ 32 ký tự)");
        }

        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XMCP");
        var file = Path.Combine(dir, "autocad-bridge-token.txt");
        if (File.Exists(file))
        {
            var existing = File.ReadAllText(file, Encoding.UTF8).Trim();
            if (existing.Length >= 32)
            {
                return existing;
            }
        }

        Directory.CreateDirectory(dir);
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        File.WriteAllText(file, token, new UTF8Encoding(false));
        return token;
    }

    private async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested && _listener is { IsListening: true })
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception) when (_stop.IsCancellationRequested || _listener is not { IsListening: true })
            {
                return;
            }

            _ = Task.Run(() => Handle(context));
        }
    }

    private async Task Handle(HttpListenerContext context)
    {
        try
        {
            await Route(context);
        }
        catch (Exception)
        {
            TryWrite(context, 500, new JsonObject { ["error"] = "Lỗi nội bộ của bridge" });
        }
    }

    private async Task Route(HttpListenerContext context)
    {
        var request = context.Request;
        if (request.Headers["Origin"] is not null || request.Headers["Sec-Fetch-Site"] is not null)
        {
            TryWrite(context, 403, new JsonObject { ["error"] = "Yêu cầu giống trình duyệt bị từ chối" });
            return;
        }

        if (!HostAllowed(request.Headers["Host"]))
        {
            TryWrite(context, 421, new JsonObject { ["error"] = "Host không hợp lệ" });
            return;
        }

        var path = request.Url?.AbsolutePath ?? "/";
        if (path == "/health")
        {
            if (request.HttpMethod != "GET")
            {
                TryWrite(context, 405, new JsonObject { ["error"] = "Chỉ GET" });
                return;
            }

            TryWrite(context, 200, new JsonObject { ["status"] = "ok", ["app"] = "AutoCAD", ["version"] = Version, ["bridge"] = "xmcp" });
            return;
        }

        if (!Authorized(request.Headers["Authorization"]))
        {
            TryWrite(context, 401, new JsonObject { ["error"] = "Thiếu hoặc sai token" });
            return;
        }

        switch (path)
        {
            case "/tools" when request.HttpMethod == "GET":
                TryWrite(context, 200, ToolsDocument());
                break;
            case "/query" when request.HttpMethod == "POST":
                await HandleQuery(context);
                break;
            case "/execute" when request.HttpMethod == "POST":
                await HandleExecute(context);
                break;
            case "/tools" or "/query" or "/execute":
                TryWrite(context, 405, new JsonObject { ["error"] = "Sai phương thức" });
                break;
            default:
                TryWrite(context, 404, new JsonObject { ["error"] = "Không có đường dẫn này (bridge xmcp chưa có job/cancel)" });
                break;
        }
    }

    private async Task HandleExecute(HttpListenerContext context)
    {
        var request = context.Request;
        if (request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) != true)
        {
            TryWrite(context, 415, new JsonObject { ["error"] = "Cần Content-Type: application/json" });
            return;
        }

        if (request.ContentLength64 > MaxBodyBytes || await ReadBody(request) is not { } body)
        {
            TryWrite(context, 413, new JsonObject { ["error"] = "Thân yêu cầu quá lớn" });
            return;
        }

        JsonObject? input;
        try
        {
            input = Pure.ParseObject(body);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException) // ArgumentException: khoá JSON trùng
        {
            input = null;
        }

        if (input is null)
        {
            TryWrite(context, 400, new JsonObject { ["error"] = "Thân phải là JSON có trường command" });
            return;
        }

        try
        {
            var result = await main.Run(() => Writes.Run(input), ExecuteTimeout);
            TryWrite(context, 200, result);
        }
        catch (NotStartedException)
        {
            TryWrite(context, 503, new JsonObject { ["error"] = "AutoCAD bận: việc ghi CHƯA được bắt đầu, chưa có gì thay đổi" });
        }
        catch (TimeoutException)
        {
            // Việc đã bắt đầu thì chạy tới cùng dù quá hạn: người gọi phải coi là CHƯA RÕ.
            TryWrite(context, 504, new JsonObject { ["error"] = "Timeout: kết quả ghi chưa rõ, đừng gửi lại; đọc lại mô hình để kiểm" });
        }
        catch (ApiException ex)
        {
            TryWrite(context, ex.Status, new JsonObject { ["error"] = ex.Message });
        }
        catch (Exception ex)
        {
            TryWrite(context, 500, new JsonObject { ["success"] = false, ["errors"] = new JsonArray("E-EXECUTE: lỗi khi ghi (" + ex.GetType().Name + "); giao dịch đã huỷ") });
        }
    }

    private async Task HandleQuery(HttpListenerContext context)
    {
        var request = context.Request;
        if (request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) != true)
        {
            TryWrite(context, 415, new JsonObject { ["error"] = "Cần Content-Type: application/json" });
            return;
        }

        if (request.ContentLength64 > MaxBodyBytes)
        {
            TryWrite(context, 413, new JsonObject { ["error"] = "Thân yêu cầu quá lớn" });
            return;
        }

        var body = await ReadBody(request);
        if (body is null)
        {
            TryWrite(context, 413, new JsonObject { ["error"] = "Thân yêu cầu quá lớn" });
            return;
        }

        JsonObject? input;
        try
        {
            input = Pure.ParseObject(body);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException) // ArgumentException: khoá JSON trùng
        {
            input = null;
        }

        if (input?["query"] is not JsonValue q || !q.TryGetValue<string>(out var name) || string.IsNullOrWhiteSpace(name))
        {
            TryWrite(context, 400, new JsonObject { ["error"] = "Thân phải là JSON có trường query" });
            return;
        }

        var args = input["params"] as JsonObject;
        string? documentId = input["documentId"] is JsonValue d && d.TryGetValue<string>(out var id) ? id : null;
        try
        {
            var result = await main.Run(() => Queries.Run(name, args, documentId), QueryTimeout);
            TryWrite(context, 200, result);
        }
        catch (TimeoutException)
        {
            TryWrite(context, 504, new JsonObject { ["error"] = "Timeout: AutoCAD không xử lý trong 30 giây. Truy vấn đã bị huỷ, không chạy." });
        }
        catch (ApiException ex)
        {
            TryWrite(context, ex.Status, new JsonObject { ["error"] = ex.Message });
        }
        catch (Exception ex)
        {
            TryWrite(context, 500, new JsonObject { ["error"] = "Lỗi khi chạy truy vấn (" + ex.GetType().Name + ")" });
        }
    }

    private static async Task<string?> ReadBody(HttpListenerRequest request)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await request.InputStream.ReadAsync(chunk)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBodyBytes)
            {
                return null;
            }
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private bool HostAllowed(string? host) =>
        host is not null
        && (host.Equals($"127.0.0.1:{_port}", StringComparison.OrdinalIgnoreCase)
            || host.Equals($"localhost:{_port}", StringComparison.OrdinalIgnoreCase));

    private bool Authorized(string? header)
    {
        const string Scheme = "Bearer ";
        if (header is null || !header.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var presented = Encoding.UTF8.GetBytes(header[Scheme.Length..].Trim());
        return presented.Length == _token.Length && CryptographicOperations.FixedTimeEquals(presented, _token);
    }

    private static JsonObject ToolsDocument()
    {
        var tools = new JsonArray();
        foreach (var (name, description) in Queries.Catalog)
        {
            tools.Add(new JsonObject
            {
                ["name"] = name,
                ["aliases"] = new JsonArray(),
                ["description"] = description,
                ["writesModel"] = false,
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["limit"] = new JsonObject { ["type"] = "integer" },
                        ["offset"] = new JsonObject { ["type"] = "integer" },
                    },
                },
            });
        }

        foreach (var (name, description, schema) in Writes.Catalog)
        {
            tools.Add(new JsonObject
            {
                ["name"] = name,
                ["aliases"] = new JsonArray(),
                ["description"] = description,
                ["writesModel"] = true,
                ["inputSchema"] = schema.DeepClone(), // một JsonNode chỉ có một cha: dùng lại bản tĩnh sẽ lỗi từ lần gọi thứ hai
            });
        }

        return new JsonObject { ["app"] = "autocad", ["tools"] = tools };
    }

    private static void TryWrite(HttpListenerContext context, int status, JsonNode body)
    {
        try
        {
            var bytes = Encoding.UTF8.GetBytes(body.ToJsonString(Json));
            var response = context.Response;
            response.StatusCode = status;
            response.ContentType = "application/json; charset=utf-8";
            response.Headers["Cache-Control"] = "no-store";
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.ContentLength64 = bytes.Length;
            response.OutputStream.Write(bytes, 0, bytes.Length);
            response.OutputStream.Close();
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
        {
            // client đã ngắt
        }
    }
}
