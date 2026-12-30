public class PrintSpecTests
{
    [Theory]
    [InlineData("A0",1189,841)]
    [InlineData("A1",841,594)]
    [InlineData("A2",594,420)]
    [InlineData("A3",420,297)]
    [InlineData("A4",297,210)]
    public void ChecksBothOrientationsAndRejectsWrongMedia(string paper,int w,int h)
    {
        Assert.True(PrintSpec.Matches(paper,w,h));
        Assert.True(PrintSpec.Matches(paper,h,w));
        Assert.True(PrintSpec.Matches(paper,w+1,h-1));
        Assert.False(PrintSpec.Matches(paper,w+1.01,h));
        Assert.False(PrintSpec.Matches(paper,215.9,279.4));
        Assert.False(PrintSpec.Matches(paper,double.NaN,h));
    }

    [Fact]
    public void DefaultsToA3AndNeverGuessesForUnknownSizes()
    {
        Assert.Equal("A3",PrintSpec.Names[0]);
        Assert.Throws<InvalidOperationException>(()=>PrintSpec.Size("Letter"));
        Assert.Throws<InvalidOperationException>(()=>PrintSpec.Size(PrintSpec.Native));
    }
}
