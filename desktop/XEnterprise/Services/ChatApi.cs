using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace XEnterprise.Services;

internal sealed class ChatApi : IChatClient
{
    internal const int MaxResponseBytes = 16 * 1024 * 1024;

    // Giới hạn dữ liệu trước khi StreamReader ghép một dòng SSE hoặc JSON vào bộ nhớ.
    // HttpResponseMessage sở hữu luồng gốc, kể cả khi hết hạn hay vượt giới hạn.
    sealed class LimitedStream(Stream source) : Stream
    {
        int remaining = MaxResponseBytes;
        int Count(int size)
        {
            remaining -= size;
            if (remaining < 0) throw new ChatException("Phản hồi API quá lớn (tối đa 16 MiB).");
            return size;
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            Count(source.Read(buffer, offset, Math.Min(count, remaining + 1)));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Count(await source.ReadAsync(buffer[..Math.Min(buffer.Length, remaining + 1)], cancellationToken).ConfigureAwait(false));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    static async Task<StreamReader> ReaderAsync(HttpContent content, CancellationToken cancel)
    {
        if (content.Headers.ContentLength > MaxResponseBytes)
            throw new ChatException("Phản hồi API quá lớn (tối đa 16 MiB).");
        return new(new LimitedStream(await content.ReadAsStreamAsync(cancel)), new UTF8Encoding(false, true));
    }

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
        if (response.IsSuccessStatusCode && response.StatusCode != System.Net.HttpStatusCode.PartialContent) return response;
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
            using var reader = await ReaderAsync(response.Content, limit.Token);
            var json = await reader.ReadToEndAsync(limit.Token);
            var models = LmStudioClient.ParseOpenAi(json)?.Where(m => !string.IsNullOrWhiteSpace(m.Id)).ToArray();
            return models is { Length: > 0 } ? models : throw new ChatException("Không tìm thấy model.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or FormatException or InvalidOperationException or DecoderFallbackException)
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
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or FormatException or InvalidOperationException or DecoderFallbackException)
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
        using var reader = await ReaderAsync(response.Content, cancel);
        if (string.Equals(response.Content.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            yield return Parse(await reader.ReadToEndAsync(cancel)) ?? throw new ChatException("Phản hồi API không có câu trả lời.");
            yield break;
        }
        bool finished = false;
        var payload = new StringBuilder();
        while (true)
        {
            var line = await reader.ReadLineAsync(cancel);
            if (line is { Length: > 0 })
            {
                if (line.StartsWith("data:", StringComparison.Ordinal))
                {
                    if (payload.Length != 0) payload.Append('\n');
                    payload.Append(line.AsSpan(5));
                }
                continue;
            }
            // Một sự kiện SSE có thể gồm nhiều dòng data. Chỉ phân tích khi hết sự kiện.
            if (line is null && payload.Length == 0) break;
            if (payload.Length == 0) continue;
            string data = payload.ToString().Trim();
            payload.Clear();
            if (data.Length == 0) continue;
            if (data == "[DONE]") yield break;
            if (Parse(data) is not { } chunk) continue;
            finished |= !string.IsNullOrWhiteSpace(chunk.Finish);
            yield return chunk;
        }
        if (!finished) throw new ChatException("Luồng trả lời API bị ngắt.");
    }

    static ChatChunk? Parse(string data)
    {
        try { return LmStudioClient.ParseChunk(data, strict: true); }
        catch (ChatException) { throw new ChatException("API báo lỗi hoặc trả dữ liệu không hợp lệ. Câu trả lời có thể chưa đủ."); }
    }
}
