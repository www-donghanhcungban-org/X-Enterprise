using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace XEnterprise.Services;

/// <summary><c>Loaded</c> là null khi máy chủ không cho biết model đã nạp hay chưa.</summary>
public sealed record ModelInfo(string Id, string Name, string Detail, bool? Loaded)
{
    public bool IsLoaded => Loaded == true;
}

public sealed record ChatTurn(string Role, string Content);

/// <summary>Một mẩu của câu trả lời. <c>Finish</c> và <c>Tokens</c> chỉ có ở cuối.</summary>
public sealed record ChatChunk(string Reasoning = "", string Text = "", string? Finish = null, int? Tokens = null);

public interface IChatClient
{
    Task<IReadOnlyList<ModelInfo>> ListModelsAsync(string server, CancellationToken cancel);
    IAsyncEnumerable<ChatChunk> ChatAsync(string server, string model, IReadOnlyList<ChatTurn> turns,
        CancellationToken cancel);
}

/// <summary>Lỗi có câu chữ dành cho người dùng.</summary>
public sealed class ChatException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Không có gì trả lời ở địa chỉ đó. Các lỗi khác nghĩa là máy chủ đang chạy, bật lại không giúp được.</summary>
    public bool Unreachable { get; init; }
}

/// <summary>
/// Nói chuyện với LM Studio trên chính máy này. Chỉ nhận địa chỉ loopback, không qua proxy và không theo
/// chuyển hướng, nên nội dung hội thoại không rời máy.
/// </summary>
public sealed class LmStudioClient : IChatClient, IDisposable
{
    public const string DefaultServer = "http://127.0.0.1:1234";
    readonly HttpClient http;

    public LmStudioClient(string? token = null)
    {
        http = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(3),
        })
        {
            // Nạp model lớn có thể mất vài phút trước chữ đầu tiên; người dùng dừng bằng Esc.
            Timeout = Timeout.InfiniteTimeSpan,
        };
        if (!string.IsNullOrWhiteSpace(token))
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public void Dispose() => http.Dispose();

    /// <summary>Trả địa chỉ gốc đã chuẩn hoá, hoặc null nếu không phải máy này.</summary>
    public static Uri? ParseServer(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        if (!text.Contains("://", StringComparison.Ordinal)) text = "http://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || !uri.IsLoopback ||
            uri.Scheme != Uri.UriSchemeHttp || uri.UserInfo.Length > 0) return null;
        return new Uri(uri.GetLeftPart(UriPartial.Authority) + "/");
    }

    static Uri Endpoint(string server, string path) => new(ParseServer(server) ??
        throw new ChatException("Địa chỉ LM Studio phải nằm trên máy này, ví dụ " + DefaultServer + "."), path);

    public async Task<IReadOnlyList<ModelInfo>> ListModelsAsync(string server, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            // API riêng cho biết model nào đang nạp. Bản cũ trả lỗi hoặc JSON khác, khi đó dùng API kiểu OpenAI.
            using (var native = await http.GetAsync(Endpoint(server, "api/v1/models"), limit.Token))
            {
                if (native.StatusCode is System.Net.HttpStatusCode.Unauthorized) throw Unauthorized();
                if (native.IsSuccessStatusCode &&
                    ParseNative(await native.Content.ReadAsStringAsync(limit.Token)) is { } models) return models;
            }
            using var reply = await http.GetAsync(Endpoint(server, "v1/models"), limit.Token);
            string body = await reply.Content.ReadAsStringAsync(limit.Token);
            if (!reply.IsSuccessStatusCode) throw Failure(reply, body);
            return ParseOpenAi(body) ??
                throw new ChatException("Có dịch vụ ở địa chỉ này nhưng không phải LM Studio.");
        }
        catch (HttpRequestException ex) { throw Offline(ex); }
        catch (OperationCanceledException ex) when (!cancel.IsCancellationRequested) { throw Offline(ex); }
    }

    internal static IReadOnlyList<ModelInfo>? ParseNative(string json)
    {
        if (Parse(json) is not { ValueKind: JsonValueKind.Object } root ||
            !root.TryGetProperty("models", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        var models = new List<ModelInfo>();
        foreach (var item in list.EnumerateArray())
        {
            string? key = Text(item, "key");
            if (key is null || Text(item, "type") is not "llm") continue;
            string id = key;
            bool loaded = false;
            if (item.TryGetProperty("loaded_instances", out var instances) &&
                instances.ValueKind == JsonValueKind.Array && instances.GetArrayLength() > 0)
            {
                loaded = true;
                id = Text(instances[0], "id") ?? key;
            }
            var detail = new List<string>();
            if (Text(item, "params_string") is { Length: > 0 } size) detail.Add(size);
            if (item.TryGetProperty("quantization", out var quant) && Text(quant, "name") is { Length: > 0 } name)
                detail.Add(name);
            if (item.TryGetProperty("size_bytes", out var bytes) && bytes.ValueKind == JsonValueKind.Number && bytes.TryGetDouble(out double b) && b > 0)
                detail.Add(string.Create(Vietnamese.Culture, $"{b / 1e9:0.#} GB"));
            models.Add(new ModelInfo(id, Text(item, "display_name") ?? key, string.Join("  ·  ", detail), loaded));
        }
        return models;
    }

    internal static IReadOnlyList<ModelInfo>? ParseOpenAi(string json)
    {
        if (Parse(json) is not { ValueKind: JsonValueKind.Object } root ||
            !root.TryGetProperty("data", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        return [.. list.EnumerateArray().Select(item => Text(item, "id")).OfType<string>()
            .Where(id => !id.Contains("embed", StringComparison.OrdinalIgnoreCase))
            .Select(id => new ModelInfo(id, id, "", null))];
    }

    public async IAsyncEnumerable<ChatChunk> ChatAsync(string server, string model, IReadOnlyList<ChatTurn> turns,
        [EnumeratorCancellation] CancellationToken cancel)
    {
        var body = JsonSerializer.Serialize(new
        {
            model,
            messages = turns.Select(t => new { role = t.Role, content = t.Content }),
            stream = true,
            stream_options = new { include_usage = true },
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint(server, "v1/chat/completions"))
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        HttpResponseMessage reply;
        try { reply = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel); }
        catch (HttpRequestException ex) { throw Offline(ex); }
        catch (TaskCanceledException ex) when (!cancel.IsCancellationRequested) { throw Offline(ex); }
        using (reply)
        {
            if (!reply.IsSuccessStatusCode)
            {
                string reason;
                try { reason = await reply.Content.ReadAsStringAsync(cancel); }
                catch (Exception ex) when (ex is IOException or HttpRequestException)
                { throw new ChatException("Mất kết nối với LM Studio khi đang trả lời.", ex); }
                throw Failure(reply, reason);
            }
            using var reader = new StreamReader(await reply.Content.ReadAsStreamAsync(cancel), Encoding.UTF8);
            bool finished = false;
            while (true)
            {
                string? line;
                try { line = await reader.ReadLineAsync(cancel); }
                catch (Exception ex) when (ex is IOException or HttpRequestException)
                { throw new ChatException("Mất kết nối với LM Studio khi đang trả lời.", ex); }
                if (line is null) break;
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                string data = line[5..].Trim();
                if (data == "[DONE]") yield break;
                if (ParseChunk(data) is not { } chunk) continue;
                finished |= chunk.Finish is not null;
                yield return chunk;
            }
            if (!finished) throw new ChatException("LM Studio dừng giữa chừng. Câu trả lời có thể chưa đủ.");
        }
    }

    internal static ChatChunk? ParseChunk(string json, bool strict = false)
    {
        if (Parse(json) is not { ValueKind: JsonValueKind.Object } root)
        {
            if (strict) throw new ChatException("Dữ liệu trả lời không hợp lệ.");
            return null;
        }
        if (root.TryGetProperty("error", out _)) throw new ChatException(strict ? "API báo lỗi." : Explain(json));
        int? tokens = root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object &&
            usage.TryGetProperty("completion_tokens", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out int n) ? n : null;
        bool hasChoices = root.TryGetProperty("choices", out var choices);
        if (strict && hasChoices && choices.ValueKind != JsonValueKind.Array)
            throw new ChatException("Dữ liệu trả lời không hợp lệ.");
        if (!hasChoices || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
            return tokens is null ? null : new ChatChunk(Tokens: tokens);
        var choice = choices[0];
        if (strict && choice.ValueKind != JsonValueKind.Object)
            throw new ChatException("Dữ liệu trả lời không hợp lệ.");
        string text = "", reasoning = "";
        if (choice.ValueKind == JsonValueKind.Object && (choice.TryGetProperty("delta", out var delta) || choice.TryGetProperty("message", out delta)))
        {
            if (strict && delta.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null))
                throw new ChatException("Dữ liệu trả lời không hợp lệ.");
            text = ChunkText(delta, "content") ?? "";
            // Tên trường khác nhau giữa các phiên bản LM Studio.
            reasoning = ChunkText(delta, "reasoning_content") ?? ChunkText(delta, "reasoning") ?? "";
        }
        return new ChatChunk(reasoning, text, ChunkText(choice, "finish_reason"), tokens);

        string? ChunkText(JsonElement item, string name)
        {
            if (strict && item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value)
                && value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                throw new ChatException("Dữ liệu trả lời không hợp lệ.");
            return Text(item, name);
        }
    }

    static JsonElement? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
        catch (JsonException) { return null; }
    }

    static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    static ChatException Offline(Exception inner) => new("Chưa kết nối được LM Studio.", inner) { Unreachable = true };
    static ChatException Unauthorized() =>
        new("LM Studio đang yêu cầu mã truy cập. Đặt biến môi trường LM_API_TOKEN rồi mở lại ứng dụng.");
    static ChatException Failure(HttpResponseMessage reply, string body) =>
        reply.StatusCode is System.Net.HttpStatusCode.Unauthorized ? Unauthorized() : new(Explain(body));

    static string Explain(string body)
    {
        string? detail = null;
        if (Parse(body) is { ValueKind: JsonValueKind.Object } root && root.TryGetProperty("error", out var error))
            detail = error.ValueKind == JsonValueKind.String ? error.GetString() : Text(error, "message");
        if (string.IsNullOrWhiteSpace(detail)) return "LM Studio báo lỗi nhưng không cho biết lý do.";
        if (detail.Contains("context", StringComparison.OrdinalIgnoreCase) &&
            (detail.Contains("length", StringComparison.OrdinalIgnoreCase) ||
             detail.Contains("overflow", StringComparison.OrdinalIgnoreCase)))
            return "Hội thoại dài hơn ngữ cảnh của model. Mở hội thoại mới hoặc tăng Context Length trong LM Studio.";
        return "LM Studio báo lỗi: " + (detail.Length > 300 ? detail[..300] + "…" : detail);
    }
}
