using System.Text.Json.Nodes;

namespace Xmcp.Tests;

public class PureDraftTests
{
    private static JsonObject J(string json) => Pure.ParseObject(json)!;

    [Fact]
    public void HandlesMergeDuplicatesAndKeepOrder()
    {
        Assert.Null(Pure.ParseHandles(JsonNode.Parse("""["1f","A","001F"]"""), "handles", 10, out var handles));
        Assert.Equal(["1F", "A"], handles.Select(h => h.Text));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""["A","B","C","D"]""")] // quá trần 3
    [InlineData("""["A",5]""")]
    [InlineData("""["A","XYZ"]""")]
    [InlineData("""["0"]""")]
    public void BadHandlesRejectWholeList(string json)
    {
        Assert.StartsWith("E-ARGS: handles", Pure.ParseHandles(JsonNode.Parse(json), "handles", 3, out var handles));
        Assert.Empty(handles);
    }

    [Fact]
    public void ShiftsAreGroupedAndDzDefaultsToZero()
    {
        Assert.Null(Pure.ParseShifts(
            J("""{"groups":[{"handles":["A","B"],"dx":180000,"dy":0},{"handles":["C"],"dx":0,"dy":-5,"dz":2.5}]}"""), false, out var shifts));
        Assert.Equal(2, shifts.Count);
        Assert.Equal(0, shifts[0].Dz);
        Assert.Equal(2.5, shifts[1].Dz);
    }

    [Fact]
    public void MoveRejectsHandleInTwoGroupsButCopyAllowsDifferentTargets()
    {
        const string TwoTargets = """{"groups":[{"handles":["A"],"dx":1,"dy":0},{"handles":["0a"],"dx":2,"dy":0}]}""";
        Assert.Contains("nhóm khác", Pure.ParseShifts(J(TwoTargets), false, out _));
        Assert.Null(Pure.ParseShifts(J(TwoTargets), true, out var shifts));
        Assert.Equal(2, shifts.Count);
    }

    [Fact]
    public void CopyRejectsTwoCopiesOnTheSameSpot()
    {
        const string Same = """{"groups":[{"handles":["A"],"dx":1,"dy":0},{"handles":["A"],"dx":1,"dy":0,"dz":0}]}""";
        Assert.Contains("cùng một chỗ", Pure.ParseShifts(J(Same), true, out var shifts));
        Assert.Empty(shifts);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"groups":[]}""")]
    [InlineData("""{"groups":[5]}""")]
    [InlineData("""{"groups":[{"handles":["A"],"dx":0,"dy":0}]}""")]
    [InlineData("""{"groups":[{"handles":["A"],"dx":1}]}""")]
    [InlineData("""{"groups":[{"handles":["A"],"dx":"1","dy":0}]}""")]
    [InlineData("""{"groups":[{"handles":["A"],"dx":1e10,"dy":0}]}""")]
    [InlineData("""{"groups":[{"handles":["A"],"dx":1,"dy":0,"angle":5}]}""")]
    [InlineData("""{"handles":["A"],"groups":[{"handles":["A"],"dx":1,"dy":0}]}""")]
    public void BadShiftsAreRejected(string json) => Assert.StartsWith("E-ARGS", Pure.ParseShifts(J(json), true, out _));

    [Fact]
    public void ShiftTotalIsCapped()
    {
        static JsonNode Group(int from, int dx) => new JsonObject
        {
            ["handles"] = new JsonArray(Enumerable.Range(from, 2501).Select(i => (JsonNode)JsonValue.Create(i.ToString("X"))!).ToArray()),
            ["dx"] = dx,
            ["dy"] = 0,
        };
        var config = new JsonObject { ["groups"] = new JsonArray(Group(1, 1), Group(5000, 2)) };
        Assert.Contains("chia thành nhiều lần", Pure.ParseShifts(J(config.ToJsonString()), false, out _));
    }

    [Theory]
    [InlineData(10, 0, 0)]
    [InlineData(-10, 0, 0)] // vẽ từ phải sang trái: chữ vẫn xuôi
    [InlineData(0, 10, 90)]
    [InlineData(0, -10, 90)]
    [InlineData(10, 10, 45)]
    [InlineData(-10, 10, -45)]
    [InlineData(-10, -10, 45)]
    public void AngleIsReadable(double dx, double dy, double expected) => Assert.Equal(expected, Pure.ReadableAngle(dx, dy), 9);

    [Fact]
    public void DimensionMeasuresAlongGivenOrNaturalDirection()
    {
        Assert.Null(Pure.ParseDimensions(J("""
            {"dimensions":[
              {"x1":0,"y1":0,"x2":3,"y2":4,"px":0,"py":9,"layer":" 0 DIM "},
              {"x1":0,"y1":0,"x2":3,"y2":4,"px":0,"py":9,"layer":"0 DIM","rotationDeg":0,"style":" ","text":"<> mm"},
              {"x1":0,"y1":0,"x2":3,"y2":4,"px":0,"py":9,"layer":"0 DIM","rotationDeg":90,"style":"TCVN"}]}
            """), out var rows));
        Assert.Equal([5.0, 3.0, 4.0], rows.Select(r => Math.Round(r.Measurement, 9)));
        Assert.Equal("0 DIM", rows[0].Layer);
        Assert.Null(rows[1].Style);
        Assert.Equal("<> mm", rows[1].Text);
        Assert.Equal("TCVN", rows[2].Style);
    }

    [Theory]
    [InlineData("""{"x1":0,"y1":0,"x2":0,"y2":0,"px":0,"py":9,"layer":"D"}""", "E-DIM-ZERO")]
    [InlineData("""{"x1":0,"y1":0,"x2":10,"y2":0,"px":0,"py":9,"layer":"D","rotationDeg":90}""", "E-DIM-ZERO")]
    [InlineData("""{"x1":0,"y1":0,"x2":10,"y2":0,"px":0,"layer":"D"}""", "py")]
    [InlineData("""{"x1":0,"y1":0,"x2":10,"y2":0,"px":0,"py":9}""", "E-LAYER-NAME")]
    [InlineData("""{"x1":0,"y1":0,"x2":10,"y2":0,"px":0,"py":9,"layer":"X|D"}""", "E-LAYER-NAME")]
    [InlineData("""{"x1":0,"y1":0,"x2":10,"y2":0,"px":0,"py":9,"layer":"D","text":"a\nb"}""", "text")]
    [InlineData("""{"x1":0,"y1":0,"x2":10,"y2":0,"px":0,"py":9,"layer":"D","colour":1}""", "colour")]
    public void BadDimensionsAreRejected(string row, string expected)
    {
        Assert.Contains(expected, Pure.ParseDimensions(J("{\"dimensions\":[" + row + "]}"), out var rows));
        Assert.Empty(rows);
    }

    [Theory]
    [InlineData("AC1021", 36)]
    [InlineData("AC1032", 64)]
    [InlineData("AC1014", null)] // R14: AutoCAD 2026 không ghi lại được
    [InlineData("AC9999", null)]
    public void SaveKeepsKnownFormatsOnly(string format, int? expected) => Assert.Equal(expected, Pure.SaveAsType(format));

    [Fact]
    public void PlacementDefaults()
    {
        Assert.Null(Pure.ParsePlacement(J("""{"name":" B2 ","x":1,"y":2,"layer":"0"}"""), out var p));
        Assert.Equal(new Pure.Placement("B2", 1, 2, 0, 0, 1, "0"), p);
    }

    [Theory]
    [InlineData("""{"x":1,"y":2,"layer":"0"}""", "E-BLOCK-NAME")]
    [InlineData("""{"name":"*U12","x":1,"y":2,"layer":"0"}""", "E-BLOCK-NAME")]
    [InlineData("""{"name":"KT|B2","x":1,"y":2,"layer":"0"}""", "E-BLOCK-NAME")]
    [InlineData("""{"name":"B2","x":1,"layer":"0"}""", "x và y")]
    [InlineData("""{"name":"B2","x":1,"y":2}""", "E-LAYER-NAME")]
    [InlineData("""{"name":"B2","x":1,"y":2,"layer":"0","scale":0}""", "scale")]
    [InlineData("""{"name":"B2","x":1,"y":2,"layer":"0","rotationDeg":400}""", "rotationDeg")]
    [InlineData("""{"name":"B2","x":1,"y":2,"layer":"0","khoPath":"C:\\a.dwg"}""", "khoPath")]
    public void BadPlacementIsRejected(string json, string expected)
    {
        Assert.Contains(expected, Pure.ParsePlacement(J(json), out var p));
        Assert.Null(p);
    }
}
