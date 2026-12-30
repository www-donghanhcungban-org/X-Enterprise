public class LayerPolicyTests
{
    static Dictionary<string,string> Table(string name, string value) =>
        new(StringComparer.OrdinalIgnoreCase) { [name] = value };

    [Fact]
    public void MergeAllowsDistinctNamesButNeverReplacesAnExistingDefinition()
    {
        var basis = Table("M-DUCT", "7|Continuous");
        LayerPolicy.Check(basis, Table("P-PIPE", "3|Hidden"), "M001");
        LayerPolicy.Check(basis, Table("m-duct", "7|Continuous"), "M001", true);
        var error = Assert.Throws<InvalidOperationException>(() =>
            LayerPolicy.Check(basis, Table("m-duct", "3|Continuous"), "M001"));
        Assert.Contains("M001", error.Message);
        Assert.Contains("m-duct", error.Message);
        Assert.Single(basis);
    }

    [Fact]
    public void DeliveryRejectsMissingAddedChangedAndEmptyTables()
    {
        var original = Table("0", "7");
        var extra = Table("0", "7");
        extra.Add("A-WALL", "3");
        Assert.Throws<InvalidOperationException>(() => LayerPolicy.Check(original, extra, "A", true));
        Assert.Throws<InvalidOperationException>(() => LayerPolicy.Check(extra, original, "A", true));
        Assert.Throws<InvalidOperationException>(() => LayerPolicy.Check(original, Table("0", "2"), "A", true));
        Assert.Throws<InvalidOperationException>(() => LayerPolicy.Check(original, new(), "A"));
        Assert.Throws<InvalidOperationException>(() => LayerPolicy.Check(new(), original, "A"));
    }
}
