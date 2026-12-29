using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using XEnterprise.Services;
using XEnterprise.Typing;
using XEnterprise.ViewModels;

namespace XEnterprise.Tests;

public class UpdateTests
{
    sealed class Offline : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException();
        }
    }

    [Fact]
    public void Opt_in_starts_one_check_and_switching_off_cancels_it()
    {
        using var server = new Offline();
        using var client = new HttpClient(server);
        var settings = new Settings();
        var vm = new SettingsViewModel(settings, new TypingService(settings, new FakeSystem()))
        {
            Updates = new UpdatesViewModel { Client = client }
        };
        Assert.False(vm.AutoUpdate);
        Assert.Equal(0, server.Requests);
        vm.AutoUpdate = true;
        vm.AutoUpdate = true;
        Assert.True(settings.AutoUpdate);
        Assert.True(vm.Updates.CanCancel);
        Assert.Equal(1, server.Requests);
        vm.AutoUpdate = false;
        Assert.False(settings.AutoUpdate);
        Assert.False(vm.Updates.CanCancel);
    }

    sealed class Releases(string tag, bool corrupt = false, bool preview = false,
        string prefix = "XMCP", int sizeDelta = 0, CancellationTokenSource? cancel = null) : HttpMessageHandler
    {
        public int Downloads { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            byte[] data = "installer"u8.ToArray();
            if (request.RequestUri!.Host == "api.github.com")
            {
                var body = new
                {
                    tag_name = tag, draft = false, prerelease = preview,
                    assets = new[] { new { name = $"{prefix}-Setup-90.0.0.exe", size = data.Length + sizeDelta,
                        digest = "sha256:" + Convert.ToHexString(SHA256.HashData(data)), browser_download_url = "https://other.invalid/file" } }
                };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body)) });
            }
            Assert.Equal($"https://github.com/www-donghanhcungban-org/X-Enterprise/releases/download/v90.0.0/{prefix}-Setup-90.0.0.exe",
                request.RequestUri.AbsoluteUri);
            Downloads++;
            cancel?.Cancel();
            if (corrupt) data[0]++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
        }
    }

    [Theory]
    [InlineData("v0.0.1", false)]
    [InlineData("v90.0.0", true)]
    [InlineData("v90.0.0/other", false)]
    [InlineData("v90.0.0-beta", false)]
    public async Task Older_or_invalid_releases_never_download(string tag, bool preview)
    {
        using var server = new Releases(tag, preview: preview);
        using var client = new HttpClient(server);
        var vm = new UpdatesViewModel { Client = client };
        await vm.UpdateAsync();
        Assert.Equal(0, server.Downloads);
        Assert.False(vm.CanCancel);
    }

    [Fact]
    public async Task Retry_after_cancel_reuses_only_verified_bytes()
    {
        using var server = new Releases("v90.0.0", prefix: "X-Enterprise");
        using var client = new HttpClient(server);
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var vm = new UpdatesViewModel { Client = client, Folder = folder };
            await vm.UpdateAsync();
            vm.Cancel();
            await vm.UpdateAsync();
            Assert.Equal(1, server.Downloads);
            Assert.True(vm.CanCancel);
            vm.Cancel();
            var path = Assert.Single(Directory.GetFiles(folder));
            File.WriteAllText(path, "tampered!");
            await vm.UpdateAsync();
            Assert.Equal(2, server.Downloads);
            Assert.Equal("installer", File.ReadAllText(path));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Cancellation_during_download_does_not_replace_an_existing_installer()
    {
        using var cancel = new CancellationTokenSource();
        using var client = new HttpClient(new Releases("v90.0.0", prefix: "X-Enterprise", cancel: cancel));
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string path = Path.Combine(folder, "X-Enterprise-Setup-90.0.0.exe");
            File.WriteAllText(path, "previous");
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                ReleaseUpdate.DownloadAsync(client, folder, cancel.Token));
            Assert.Equal(path, Assert.Single(Directory.GetFiles(folder)));
            Assert.Equal("previous", File.ReadAllText(path));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData("XMCP", true, 0)]
    [InlineData("XMCP", false, 0)]
    [InlineData("X-Enterprise", false, 0)]
    [InlineData("X-Enterprise", true, 0)]
    [InlineData("X-Enterprise", false, 1)]
    [InlineData("X-Enterprise", false, -1)]
    public async Task Only_verified_updates_can_be_queued_and_cancelled(string prefix, bool corrupt, int sizeDelta)
    {
        using var server = new Releases("v90.0.0", corrupt, prefix: prefix, sizeDelta: sizeDelta);
        using var client = new HttpClient(server);
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var vm = new UpdatesViewModel { Client = client, Folder = folder };
            await vm.UpdateAsync();
            bool valid = !corrupt && sizeDelta == 0;
            Assert.Equal(valid, vm.CanCancel);
            if (!valid) Assert.Empty(Directory.GetFiles(folder));
            else
            {
                await vm.UpdateAsync();
                var path = Assert.Single(Directory.GetFiles(folder));
                Assert.Equal($"{prefix}-Setup-90.0.0.exe", Path.GetFileName(path));
                Assert.Equal("installer", File.ReadAllText(path));
                Assert.Contains("90.0.0", vm.Status);
                var update = new ReleaseUpdate(new Version(90, 0, 0), path, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
                File.WriteAllText(path, "changed");
                Assert.Throws<InvalidDataException>(update.Start);
                vm.Cancel();
                Assert.False(vm.CanCancel);
            }
            Assert.Equal(1, server.Downloads);
        }
        finally { Directory.Delete(folder, true); }
    }
}
