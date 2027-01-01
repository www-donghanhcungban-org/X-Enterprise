using XEnterprise.Mep.AutoCAD.Core;

public sealed class ZoneNamesTests
{
    [Theory]
    [InlineData("STT")]
    [InlineData("Hạng mục")]
    [InlineData("Đơn vị")]
    [InlineData("Ngoài vùng")]
    [InlineData("Tổng")]
    public void Headers_are_reserved(string header)
    {
        var names = new ZoneNames();
        Assert.Equal(header + " (2)", names.Add(" " + header + " "));
        Assert.Equal(header.ToUpperInvariant() + " (3)", names.Add(header.ToUpperInvariant()));
    }

    [Fact]
    public void Generated_suffixes_cannot_duplicate_a_zone()
    {
        var names = new ZoneNames();
        Assert.Equal("A", names.Add("A"));
        Assert.Equal("A (2)", names.Add("A"));
        Assert.Equal("A (2) (2)", names.Add("A (2)"));
        Assert.Equal("A (3)", names.Add("A"));
    }
}
