using System.Text.Json;
using XEnterprise.Services;

namespace XEnterprise.Records;

/// <summary>Kết quả của một lượt gọi. <c>Problem</c> là câu cho người dùng, null khi xong.</summary>
internal sealed record EngineReply(IReadOnlyList<JsonElement> Lines, string? Problem);

/// <summary>Gọi launcher.records, mỗi lúc một lượt. Lượt mới hoặc <see cref="Stop"/> bỏ hẳn lượt cũ.</summary>
internal sealed class RecordEngine(IStudio studio)
{
    CancellationTokenSource? turn;

    /// <summary>Null khi lượt này đã bị bỏ: người gọi không được đụng vào giao diện nữa.</summary>
    public async Task<EngineReply?> RunAsync(string? input, params string[] arguments)
    {
        Stop();
        using var mine = turn = new CancellationTokenSource();
        try
        {
            var lines = new List<JsonElement>();
            await foreach (var line in studio.RunAsync("records", arguments, input, mine.Token)) lines.Add(line);
            return mine.IsCancellationRequested ? null : new(lines, null);
        }
        // Tiến trình bị dừng có thể báo lỗi theo nhiều kiểu, đều không còn ý nghĩa.
        catch (Exception) when (mine.IsCancellationRequested) { return null; }
        catch (StudioProblem ex) { return new([], ex.Message); }
        finally { if (turn == mine) turn = null; }
    }

    public void Stop()
    {
        var old = turn;
        turn = null;
        old?.Cancel();
    }

    internal static string Text(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
    internal static long Number(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number) ? number : 0;
    internal static bool Flag(JsonElement from, string name) => from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
    internal static JsonElement[] List(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray()] : [];
}
