using System.Text;
using Xmcp;

namespace XmcpPure.Tests;

/// <summary>Cửa HTTP của bridge: tiến trình nào trên máy cũng gọi được, nên từng phép từ chối phải có bài (BASE-SEC-001).</summary>
public class HttpTests
{
    private const int Port = 8776;
    private static readonly string Token = new('t', 43);

    private static int? Status(
        string method = "POST", string path = "/query", string? origin = null, string? fetchSite = null,
        string? host = "127.0.0.1:8776", string? authorization = "", string? contentType = "application/json", long length = 2)
    {
        authorization = authorization == "" ? "Bearer " + Token : authorization;
        return PureHttp.Refuse(method, path, origin, fetchSite, host, authorization, contentType, length, Port, Encoding.UTF8.GetBytes(Token))?.Status;
    }

    [Fact]
    public void Good_requests_pass()
    {
        Assert.Null(Status());
        Assert.Null(Status(path: "/execute", contentType: "Application/JSON; charset=utf-8"));
        Assert.Null(Status(method: "GET", path: "/tools", contentType: null, length: 0));
        Assert.Null(Status(host: "LOCALHOST:8776", authorization: "bearer " + Token));
        Assert.Null(Status(length: -1)); // gửi theo khúc: trần nằm ở bước đọc thân
    }

    [Fact]
    public void Health_needs_no_token_but_still_refuses_browsers_and_foreign_hosts()
    {
        Assert.Null(Status(method: "GET", path: "/health", authorization: null, contentType: null));
        Assert.Equal(405, Status(path: "/health", authorization: null));
        Assert.Equal(403, Status(method: "GET", path: "/health", origin: "null"));
        Assert.Equal(421, Status(method: "GET", path: "/health", host: "evil.example"));
    }

    [Theory]
    [InlineData("https://evil.example", null)]
    [InlineData("", null)]
    [InlineData(null, "same-origin")]
    public void Browser_like_requests_are_refused(string? origin, string? fetchSite) =>
        Assert.Equal(403, Status(origin: origin, fetchSite: fetchSite));

    /// <summary>Từng đường dẫn một, nhất là đường ghi: bỏ phép kiểm ở riêng một đường thì phải có bài đỏ.</summary>
    [Theory]
    [InlineData("GET", "/tools")]
    [InlineData("POST", "/query")]
    [InlineData("POST", "/execute")]
    public void Every_path_checks_browser_host_and_token(string method, string path)
    {
        Assert.Null(Status(method, path));
        Assert.Equal(401, Status(method, path, authorization: null));
        Assert.Equal(401, Status(method, path, authorization: "Bearer sai"));
        Assert.Equal(403, Status(method, path, origin: "https://evil.example"));
        Assert.Equal(421, Status(method, path, host: "evil.example"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.1:1")]
    [InlineData("127.0.0.1:87760")]
    [InlineData("localhost")]
    [InlineData("localhost:1")]
    [InlineData("evil.localhost:8776")]
    [InlineData("evil.example:8776")]
    [InlineData("127.0.0.1.evil.example:8776")]
    public void Foreign_hosts_are_refused(string? host) => Assert.Equal(421, Status(host: host));

    [Theory]
    [InlineData(null)]
    [InlineData("Bearer")]
    [InlineData("Bearer ")]
    [InlineData("Basic dDp0")]
    [InlineData("Bearer sai")]
    public void Missing_or_wrong_token_is_refused(string? header) => Assert.Equal(401, Status(authorization: header));

    [Fact]
    public void Token_of_the_wrong_length_or_content_is_refused()
    {
        Assert.Equal(401, Status(authorization: "Bearer " + Token + "x"));
        Assert.Equal(401, Status(authorization: "Bearer " + new string('t', 100_000)));
        Assert.Equal(401, Status(authorization: "Bearer " + new string('u', Token.Length)));
    }

    [Fact]
    public void Routes_methods_content_type_and_size()
    {
        Assert.Equal(401, Status(path: "/khong-co", authorization: null)); // chưa xác thực thì không lộ đường dẫn nào có
        Assert.Equal(404, Status(path: "/khong-co"));
        Assert.Equal(405, Status(method: "GET", path: "/query"));
        Assert.Equal(405, Status(method: "DELETE", path: "/execute"));
        Assert.Equal(405, Status(method: "POST", path: "/tools"));
        Assert.Equal(415, Status(contentType: null));
        Assert.Equal(415, Status(path: "/execute", contentType: "text/plain"));
        Assert.Equal(413, Status(length: PureHttp.MaxBodyBytes + 1L));
        Assert.Null(Status(length: PureHttp.MaxBodyBytes));
    }

    [Fact]
    public async Task Body_is_read_only_up_to_the_limit()
    {
        Assert.Equal("{\"ống\":1}", await PureHttp.ReadCapped(new MemoryStream(Encoding.UTF8.GetBytes("{\"ống\":1}"))));
        Assert.Equal(PureHttp.MaxBodyBytes, (await PureHttp.ReadCapped(new MemoryStream(new byte[PureHttp.MaxBodyBytes])))!.Length);
        var endless = new MemoryStream(new byte[PureHttp.MaxBodyBytes * 4]);
        Assert.Null(await PureHttp.ReadCapped(endless));
        Assert.True(endless.Position < PureHttp.MaxBodyBytes + 16_384, $"đọc tới {endless.Position}");
    }
}
