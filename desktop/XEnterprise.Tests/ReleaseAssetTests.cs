using System.Text.Json;
using XEnterprise.Services;

namespace XEnterprise.Tests;

public class ReleaseAssetTests
{
    const string Current = "X-Enterprise-Setup-1.2.3.exe";
    const string Legacy = "XMCP-Setup-1.2.3.exe";
    static readonly string Hash = new('a', 64);

    static object Asset(string name, long size = 27, string? hash = null) =>
        new { name, size, digest = "sha256:" + (hash ?? Hash) };

    static ReleaseAsset Pick(params object[] assets) =>
        ReleaseAsset.Select(JsonSerializer.SerializeToElement(assets), new Version(1, 2, 3));

    [Theory]
    [InlineData(Current)]
    [InlineData(Legacy)]
    public void Accepts_single_installer(string name)
    {
        var selected = Pick(Asset("bridge.zip"), Asset(name));
        Assert.Equal(name, selected.Name);
        Assert.Equal(27, selected.Size);
        Assert.Equal(Hash, selected.Digest);
    }

    [Fact]
    public void Prefers_new_name_independent_of_order()
    {
        var old = Asset(Legacy, hash: Hash.ToUpperInvariant());
        Assert.Equal(Current, Pick(old, Asset(Current)).Name);
        Assert.Equal(Current, Pick(Asset(Current), old).Name);
    }

    [Fact]
    public void Rejects_missing_wrong_or_duplicate_installer()
    {
        Assert.Throws<InvalidDataException>(() => Pick());
        Assert.Throws<InvalidDataException>(() => Pick(Asset("XMCP-Setup-1.2.4.exe")));
        Assert.Throws<InvalidDataException>(() => Pick(Asset(Current), Asset(Current)));
        Assert.Throws<InvalidDataException>(() => Pick(Asset(Current), Asset(Legacy), Asset(Legacy)));
        Assert.Throws<InvalidDataException>(() => Pick(Asset(Current), Asset("XMCP-Setup-1.2.2.exe")));
    }

    [Fact]
    public void Rejects_mismatch_or_malformed_digest_even_with_valid_alternative()
    {
        Assert.Throws<InvalidDataException>(() => Pick(Asset(Current), Asset(Legacy, 28)));
        Assert.Throws<InvalidDataException>(() => Pick(Asset(Current), Asset(Legacy, hash: new string('b', 64))));
        Assert.Throws<InvalidDataException>(() => Pick(Asset(Legacy), new { name = Current, size = 27 }));
        Assert.Throws<InvalidDataException>(() => Pick(Asset(Current), Asset(Legacy, hash: "")));
        Assert.Throws<InvalidDataException>(() => Pick(Asset(Current, hash: new string('g', 64))));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(268435457)]
    public void Rejects_unsafe_size(long size) =>
        Assert.Throws<InvalidDataException>(() => Pick(Asset(Current, size)));
}
