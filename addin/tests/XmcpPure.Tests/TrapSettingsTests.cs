using XMEP.BoLenh;

public sealed class TrapSettingsTests
{
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("-10")]
    [InlineData("0")]
    [InlineData("3.99")]
    [InlineData("10000,1")]
    [InlineData("1,23.4")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e3")]
    public void Reject_invalid_dimension_in_either_field(string text)
    {
        Assert.False(TrapSettings.TryRead(text, "150", out _));
        Assert.False(TrapSettings.TryRead("150", text, out _));
    }

    [Fact]
    public void Settings_change_only_the_two_runs_and_cannot_leak_pipe_dimensions()
    {
        Assert.True(TrapSettings.TryRead(" 125,5 ", "175.25", out var settings));
        var used = settings.Sizes();
        used[0] = 34;
        used[2] = 100;
        used[5] = -2;
        Assert.Equal(new double[] { 27, 125.5, 200, 175.25, 200, 1 }, settings.Sizes());
        Assert.Equal(new double[] { 27, 150, 200, 150, 200, 1 }, TrapSettings.Default.Sizes());
    }

    [Fact]
    public void Accept_inclusive_bounds()
    {
        Assert.True(TrapSettings.TryRead("4", "10000", out var settings));
        Assert.Equal(4, settings.Inlet);
        Assert.Equal(10000, settings.Bridge);
    }
}
