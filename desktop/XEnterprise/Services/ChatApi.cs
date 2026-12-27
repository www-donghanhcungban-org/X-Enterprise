using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace XEnterprise.Services;

internal sealed class ChatApi : IChatClient
{
    static readonly HttpClient Shared = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false
    }) { Timeout = Timeout.InfiniteTimeSpan };

    readonly HttpClient http;
    readonly Func<string> readKey;
    internal Uri Endpoint { get; }
    internal string Scope { get; }

    internal ChatApi(string address, Func<string> readKey, HttpClient? transport = null)
    {
        address = address.Trim().TrimEnd('/');
        if (!Uri.TryCreate(address + "/", UriKind.Absolute, out var uri) ||
            string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length > 0 ||
            address.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '?' or '#' or '\\' or '@') ||
            !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback &&
                uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6))
            throw new ChatException("Nhập URL HTTPS gốc, không kèm tài khoản, tham số hoặc khóa. HTTP chỉ dùng với IP loopback.");
        this.readKey = readKey;
        Endpoint = uri;
        Scope = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));
        http = transport ?? Shared;
    }

    async Task<HttpResponseMessage> RequestAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        string key = readKey();
        if (key.Any(c => c is < '!' or > '~')) throw new ChatException("Kiểm tra lại định dạng khóa API.");
        if (key.Length != 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (response.IsSuccessStatusCode) return response;
        response.Dispose();
        throw new ChatException((int)response.StatusCode switch
        {
            401 or 403 => "Kiểm tra khóa API và quyền truy cập model.",
            429 => "Đã đạt giới hạn API. Kiểm tra hạn mức hoặc thử lại sau.",
            _ => $"API trả về HTTP {(int)response.StatusCode}. Kiểm tra địa chỉ và ID model."
        });
    }

    static ChatException Failure(Exception ex) => ex switch
    {
        OperationCanceledException => new("API quá thời gian chờ."),
        _ => new("Không đọc được phản hồi API. Kiểm tra kết nối và định dạng Chat Completions.")
    };

    public async Task<IReadOnlyList<ModelInfo>> ListModelsAsync(string server, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Endpoint, "models"));
        try
        {
            using var response = await RequestAsync(request, limit.Token);
            var json = await response.Content.ReadAsStringAsync(limit.Token);
            var models = LmStudioClient.ParseOpenAi(json)?.Where(m => !string.IsNullOrWhiteSpace(m.Id)).ToArray();
            return models is { Length: > 0 } ? models : throw new ChatException("Không tìm thấy model.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or FormatException or InvalidOperationException)
        {
            cancel.ThrowIfCancellationRequested();
            throw Failure(ex);
        }
    }

    public async IAsyncEnumerable<ChatChunk> ChatAsync(string server, string model, IReadOnlyList<ChatTurn> turns,
        [EnumeratorCancellation] CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromMinutes(5));
        await using var reader = StreamAsync(model, turns, limit.Token).GetAsyncEnumerator();
        while (true)
        {
            bool more;
            try { more = await reader.MoveNextAsync(); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or FormatException or InvalidOperationException)
            {
                cancel.ThrowIfCancellationRequested();
                throw Failure(ex);
            }
            if (!more) yield break;
            yield return reader.Current;
        }
    }

    async IAsyncEnumerable<ChatChunk> StreamAsync(string model, IReadOnlyList<ChatTurn> turns,
        [EnumeratorCancellation] CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Endpoint, "chat/completions"))
        {
            Content = JsonContent.Create(new { model, messages = turns, stream = true })
        };
        using var response = await RequestAsync(request, cancel);
        using var stream = await response.Content.ReadAsStreamAsync(cancel);
        using var reader = new StreamReader(stream);
        if (response.Content.Headers.ContentType?.MediaType == "application/json")
        {
            yield return Parse(await reader.ReadToEndAsync(cancel)) ?? throw new ChatException("Phản hồi API không có câu trả lời.");
            yield break;
        }
        bool finished = false;
        while (await reader.ReadLineAsync(cancel) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            string data = line[5..].Trim();
            if (data == "[DONE]") yield break;
            if (Parse(data) is not { } chunk) continue;
            finished |= chunk.Finish != null;
            yield return chunk;
        }
        if (!finished) throw new ChatException("Luồng trả lời API bị ngắt.");
    }

    static ChatChunk? Parse(string data)
    {
        try { return LmStudioClient.ParseChunk(data); }
        catch (ChatException) { throw new ChatException("API từ chối yêu cầu. Kiểm tra model, khóa và hạn mức."); }
    }
}
