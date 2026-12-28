using System.Net;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Input;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Tests;

[Collection("ui")]
public class ProviderTests
{
    sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            => respond(request);
    }

    [Theory]
    [InlineData("http://example.com/v1")]
    [InlineData("https://key@example.com")]
    [InlineData("https://example.com?api_key=test")]
    [InlineData("https://example.com/#fragment")]
    [InlineData("file:///C:/keys")]
    [InlineData("http://127.0.0.1.evil.example")]
    public void Reject_unsafe_endpoints(string address) =>
        Assert.Throws<ChatException>(() => new ChatApi(address, () => ""));

    [Fact]
    public void Presets_are_distinct_and_secure()
    {
        var options = new ProviderOptions("");
        var scopes = new HashSet<string>();
        foreach (var name in options.Providers.Skip(2))
        {
            options.Selected = name;
            var api = new ChatApi(options.Address, () => "");
            Assert.Equal(name == "Ollama" ? "http" : "https", api.Endpoint.Scheme);
            Assert.True(scopes.Add(api.Scope));
        }
        Assert.Equal(37, scopes.Count);
    }

    [Fact]
    public void Invalid_key_is_cleared_without_activating_provider()
    {
        var ai = new ProviderOptions("") { Selected = "OpenAI", Token = "invalid key" };
        ai.SaveKeyCommand.Execute(null);
        Assert.Empty(ai.Token);
        Assert.False(ai.HasToken);
        Assert.Contains("không hợp lệ", ai.Status);
        Assert.False(ai.External);
    }

    [Fact]
    public Task Save_encrypts_offline_and_failed_replacement_keeps_previous_key() => Host.Run(async host =>
    {
        if (!OperatingSystem.IsWindows()) return;
        var ai = host.Model.Options.AI;
        using var http = new HttpClient(new Handler(_ => throw new InvalidOperationException("Unexpected request")));
        ai.Transport = http;
        ai.Selected = "OpenAI";
        ai.Token = "first-test-secret";
        ai.SaveKeyCommand.Execute(null);
        Assert.Empty(ai.Token);
        Assert.True(ai.HasKey, ai.Status);
        Assert.False(ai.External);
        var file = Assert.Single(Directory.GetFiles(Path.Combine(host.Folder, "api-keys")));
        Assert.DoesNotContain("first-test-secret", Encoding.UTF8.GetString(File.ReadAllBytes(file)));
        ai.ModelId = "test-model";
        await ai.ApplyAsync();
        Assert.True(ai.External);
        var keys = new ApiKeys(host.Folder);
        Assert.Equal("first-test-secret", keys.Read(ai.Scope));
        ai.Token = "replacement";
        ai.SaveKeyCommand.Execute(null);
        Assert.Empty(ai.Token);
        Assert.Equal("replacement", keys.Read(ai.Scope));
        ai.Token = "bad replacement";
        ai.SaveKeyCommand.Execute(null);
        Assert.Empty(ai.Token);
        Assert.Equal("replacement", keys.Read(ai.Scope));
    });

    [Fact]
    public Task Encrypted_key_survives_restart_and_is_bound_to_the_endpoint() => Host.Run(async host =>
    {
        if (!OperatingSystem.IsWindows()) return;
        var ai = host.Model.Options.AI;
        host.Press(Key.OemComma, RawInputModifiers.Control);
        ai.Selected = "OpenAI";
        ai.ModelId = "test-model";
        ai.Token = "test-secret-only";
        await ai.ApplyAsync();
        Assert.True(ai.HasKey, ai.Status);
        Assert.Empty(ai.Token);
        host.Shot("api-settings");
        var folder = Path.Combine(host.Folder, "api-keys");
        var file = Assert.Single(Directory.GetFiles(folder));
        Assert.DoesNotContain("test-secret-only", Encoding.UTF8.GetString(File.ReadAllBytes(file)));
        var next = new ProviderOptions(host.Folder) { Selected = "OpenAI" };
        Assert.True(next.HasKey);
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal("Bearer test-secret-only", request.Headers.Authorization?.ToString());
            Assert.Equal("https://api.openai.com/v1/models", request.RequestUri?.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent("""{"data":[{"id":"test-model"}]}""") });
        }));
        next.Transport = http;
        await next.ApplyAsync();
        Assert.Equal("test-model", Assert.Single(next.Models).Id);
        next.Selected = "DeepSeek";
        Assert.False(next.HasKey);
        var other = new ChatApi(next.Address, () => "");
        File.Copy(file, Path.Combine(folder, other.Scope + ".bin"));
        Assert.Throws<CryptographicException>(() => new ApiKeys(host.Folder).Read(other.Scope));
        await next.ApplyAsync();
        Assert.Contains("Không mở được khóa", next.Status);
        next.Selected = "OpenAI";
        next.ForgetCommand.Execute(null);
        Assert.False(next.HasKey);
        Assert.False(next.External);
        ai.Token = "unsaved";
        host.Model.IsSettingsOpen = false;
        Assert.Empty(ai.Token);
    }, width: 680, height: 720);

    [Fact]
    public Task Switch_separates_drafts_instructions_and_requests() => Host.Run(async host =>
    {
        var vm = host.Model;
        var ai = vm.Options.AI;
        vm.Current.Draft = "private-local";
        var local = vm.Current;
        vm.Options.Instructions = "local-instructions";
        ai.Selected = "API tùy chỉnh";
        ai.Token = "old";
        ai.Address = "https://service.example/api/v1/";
        Assert.Empty(ai.Token);
        ai.ModelId = "remote";
        using var http = new HttpClient(new Handler(async request =>
        {
            Assert.Null(request.Headers.Authorization);
            Assert.Equal("https://service.example/api/v1/chat/completions", request.RequestUri?.AbsoluteUri);
            var body = await request.Content!.ReadAsStringAsync();
            Assert.Contains("\"content\":\"hello\"", body);
            Assert.DoesNotContain("local", body);
            return new HttpResponseMessage { Content = new StringContent("data: {\"choices\":[{\"delta\":{\"content\":\"yes\"}}]}\n\ndata: [DONE]\n\n") };
        }));
        ai.Transport = http;
        await ai.ApplyAsync();
        Assert.Empty(vm.Current.Draft);
        vm.Open(local);
        Assert.NotSame(local, vm.Current);
        vm.Current.Draft = "hello";
        await vm.SendAsync();
        Assert.Equal("yes", vm.Current.Messages.Last().Text);
        Assert.Equal(ai.Scope, vm.Current.Store().Provider);
        await vm.RegenerateAsync();
        Assert.Equal("yes", vm.Current.Messages.Last().Text);
        host.Shot("api-chat");
        Assert.Empty(host.Chat.Requests);
        ai.Selected = "LM Studio";
        await ai.ApplyAsync();
        Assert.Same(local, vm.Current);
        Assert.Equal("private-local", vm.Current.Draft);
        Assert.Equal("qwen-a", vm.Model?.Id);
    });

    [Fact]
    public async Task Changed_endpoint_cannot_activate_a_late_model_list()
    {
        var response = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new Handler(_ => response.Task));
        var ai = new ProviderOptions("") { Selected = "API tùy chỉnh", Address = "https://old.example/v1", Transport = http };
        var pending = ai.ApplyAsync();
        Assert.True(ai.Busy);
        ai.Address = "https://new.example/v1";
        response.SetResult(new HttpResponseMessage
        {
            Content = new StringContent("""{"data":[{"id":"old"}]}""")
        });
        await pending;
        Assert.False(ai.Busy);
        Assert.False(ai.External);
        Assert.Empty(ai.Models);
        Assert.Empty(ai.Status);
    }

    [Fact]
    public async Task A_multi_line_event_is_parsed_as_one_message()
    {
        const string data = ": heartbeat\n\ndata: {\"choices\":[\ndata: {\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n";
        using var http = new HttpClient(new Handler(_ => Task.FromResult(new HttpResponseMessage
        {
            Content = new StringContent(data)
        })));
        var api = new ChatApi("https://example.com/v1", () => "", http);
        var received = "";
        await foreach (var part in api.ChatAsync("", "m", [], TestContext.Current.CancellationToken))
            received += part.Text;
        Assert.Equal("ok", received);
    }

    [Theory]
    [InlineData("{private")]
    [InlineData("""{"choices":[{"delta":{"content":42},"finish_reason":"stop"}]}""")]
    [InlineData("""{"choices":[{"delta":"private","finish_reason":"stop"}]}""")]
    [InlineData("""{"choices":[{"message":{"content":[]},"finish_reason":"stop"}]}""")]
    [InlineData("""{"choices":[{"delta":{},"finish_reason":false}]}""")]
    public async Task Damaged_stream_is_not_treated_as_a_complete_answer(string malformed)
    {
        string data = "data: {\"choices\":[{\"delta\":{\"content\":\"first\"}}]}\n\n" +
            $"data: {malformed}\n\ndata: [DONE]\n\n";
        using var http = new HttpClient(new Handler(_ => Task.FromResult(new HttpResponseMessage
        {
            Content = new StringContent(data)
        })));
        var api = new ChatApi("https://example.com/v1", () => "", http);
        var received = "";
        var error = await Assert.ThrowsAsync<ChatException>(async () =>
        {
            await foreach (var part in api.ChatAsync("", "m", [], TestContext.Current.CancellationToken))
                received += part.Text;
        });
        Assert.Equal("first", received);
        Assert.DoesNotContain("private", error.Message);
    }

    [Theory]
    [InlineData("content_filter", false, false)]
    [InlineData("tool_calls", false, false)]
    [InlineData("length", false, false)]
    [InlineData("error", false, false)]
    [InlineData("error", true, false)]
    [InlineData("error", true, true)]
    public async Task Partial_regeneration_can_be_undone(string finish, bool stream, bool done)
    {
        var field = stream ? "delta" : "message";
        var json = $$"""{"choices":[{"{{field}}":{"content":"partial"},"finish_reason":"{{finish}}"}]}""";
        using var http = new HttpClient(new Handler(_ => Task.FromResult(new HttpResponseMessage
        {
            Content = stream
                ? new StringContent($"data: {json}\n\n" + (done ? "data: [DONE]\n\n" : ""), Encoding.UTF8, "text/event-stream")
                : new StringContent(json, Encoding.UTF8, "application/json")
        })));
        var api = new ChatApi("https://example.com/v1", () => "", http);
        var chat = new ChatViewModel(api, new StoredChat
        {
            Messages = [new() { Text = "question" }, new() { Role = "assistant", Text = "original" }]
        });
        Assert.False(chat.Messages[0].IsLast);
        Assert.True(chat.Messages[1].IsLast);
        Assert.NotNull(await chat.RegenerateAsync("", new ModelInfo("m", "m", "", null), "", api));
        Assert.True(chat.Messages[^1].HasNotice);
        Assert.True(chat.PutBack());
        Assert.Equal("original", chat.Messages[^1].Text);
        Assert.True(chat.Messages[^1].IsLast);
    }

    sealed class Unseekable(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }

    [Fact]
    public async Task Streaming_response_has_a_limit_without_content_length()
    {
        using var stream = new Unseekable(new byte[ChatApi.MaxResponseBytes + 32]);
        using var http = new HttpClient(new Handler(_ => Task.FromResult(new HttpResponseMessage
        {
            Content = new StreamContent(stream)
        })));
        var api = new ChatApi("https://example.com/v1", () => "", http);
        var error = await Assert.ThrowsAsync<ChatException>(async () =>
        {
            await foreach (var chunk in api.ChatAsync("", "m", [], TestContext.Current.CancellationToken)) Assert.Fail();
        });
        Assert.Contains("quá lớn", error.Message);
    }

    [Fact]
    public async Task Model_list_rejects_oversized_body_before_reading_it()
    {
        using var http = new HttpClient(new Handler(_ =>
        {
            var content = new StringContent("""{"data":[{"id":"small"}]}""");
            content.Headers.ContentLength = ChatApi.MaxResponseBytes + 1;
            return Task.FromResult(new HttpResponseMessage { Content = content });
        }));
        var api = new ChatApi("https://example.com/v1", () => "", http);
        var error = await Assert.ThrowsAsync<ChatException>(() => api.ListModelsAsync("", TestContext.Current.CancellationToken));
        Assert.Contains("quá lớn", error.Message);
    }

    [Fact]
    public void Restored_history_keeps_only_one_last_message_after_edits()
    {
        var saved = new StoredChat();
        for (int i = 0; i < 400; i++)
            saved.Messages.Add(new StoredMessage { Role = i % 2 == 0 ? "user" : "assistant", Text = "text" });
        var chat = new ChatViewModel(new FakeChat(), saved);
        Assert.Same(chat.Messages[^1], Assert.Single(chat.Messages, m => m.IsLast));
        Assert.True(chat.EditLast());
        Assert.Same(chat.Messages[^1], Assert.Single(chat.Messages, m => m.IsLast));
        Assert.True(chat.PutBack());
        Assert.Same(chat.Messages[^1], Assert.Single(chat.Messages, m => m.IsLast));
    }

    [Fact]
    public async Task Non_streaming_json_and_cancellation()
    {
        using var http = new HttpClient(new Handler(_ => Task.FromResult(new HttpResponseMessage
        {
            Content = new StringContent("""{"choices":[{"message":{"content":"ok"}}]}""", Encoding.UTF8, "application/json")
        })));
        var api = new ChatApi("http://127.0.0.1:11434/v1", () => "", http);
        var text = "";
        await foreach (var chunk in api.ChatAsync("", "m", [], TestContext.Current.CancellationToken)) text += chunk.Text;
        Assert.Equal("ok", text);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var chunk in api.ChatAsync("", "m", [], cancel.Token)) Assert.Fail();
        });
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Redirect)]
    [InlineData(HttpStatusCode.OK)]
    public async Task Remote_errors_never_echo_credentials(HttpStatusCode code)
    {
        using var http = new HttpClient(new Handler(_ => Task.FromResult(new HttpResponseMessage(code)
        {
            Content = new StringContent("data: {\"error\":{\"message\":\"fake-secret\"}}\n")
        })));
        var api = new ChatApi("https://example.com/v1", () => "fake-secret", http);
        var error = await Assert.ThrowsAsync<ChatException>(async () =>
        {
            await foreach (var chunk in api.ChatAsync("", "m", [], TestContext.Current.CancellationToken)) Assert.Fail();
        });
        Assert.DoesNotContain("fake-secret", error.Message);
    }
}
