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

    sealed class Releases(string tag, bool corrupt = false, bool preview = false) : HttpMessageHandler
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
                    assets = new[] { new { name = "XMCP-Setup-90.0.0.exe", size = data.Length,
                        digest = "sha256:" + Convert.ToHexString(SHA256.HashData(data)), browser_download_url = "https://other.invalid/file" } }
                };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body)) });
            }
            Assert.Equal("https://github.com/www-donghanhcungban-org/X-Enterprise/releases/download/v90.0.0/XMCP-Setup-90.0.0.exe",
                request.RequestUri.AbsoluteUri);
            Downloads++;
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_verified_updates_can_be_queued_and_cancelled(bool corrupt)
    {
        using var server = new Releases("v90.0.0", corrupt);
        using var client = new HttpClient(server);
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var vm = new UpdatesViewModel { Client = client, Folder = folder };
            await vm.UpdateAsync();
            Assert.Equal(!corrupt, vm.CanCancel);
            if (corrupt) Assert.Empty(Directory.GetFiles(folder));
            else
            {
                await vm.UpdateAsync();
                var path = Assert.Single(Directory.GetFiles(folder));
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
