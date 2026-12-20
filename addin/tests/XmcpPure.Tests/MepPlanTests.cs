using static Xmcp.MepPlan;

namespace XmcpPure.Tests;

public class MepPlanTests
{
    private static Item Make(string layer, string name, string owner = "*Model_Space")
        => new(owner, layer, name, "BlockReference", "1", name);

    [Theory]
    [InlineData("8", "3F_HH-Tu dien", true)]
    [InlineData("8", "3F_HH-Cua", false)]
    [InlineData("8", "HH-Tuong", false)]
    [InlineData("XREF_2F", "2F_HH-Pheu_Thu", true)]
    [InlineData("MB$0$F-Symbol", "", true)]
    [InlineData("MB$0$A-WALL", "", false)]
    [InlineData("0 SEAD", "M-HVAC", false)]
    [InlineData("M-EQPM", "3F_DUCT", false)]
    public void Filter(string layer, string name, bool remove)
        => Assert.Equal(remove, Select([Make(layer, name)]).Any());

    [Fact]
    public void SharedNestedBlocksAreProtected()
    {
        var root = Make("XREF_2F", "room");
        var child = Make("0", "bath", "room");
        var drain = Make("0", "FDrain_100", "bath");
        var cycle = Make("0", "room", "bath");
        Assert.Equal(drain, Assert.Single(Select([root, child, drain, cycle])));
        Assert.Empty(Select([root, child, drain, cycle, Make("0", "room")]));
        Assert.Empty(Select([root, child, drain, cycle, Make("8", "bath", "*Paper_Space0")]));
    }
}
