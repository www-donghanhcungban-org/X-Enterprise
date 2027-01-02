using System.Text.Json.Nodes;
using Xmcp;

namespace XmcpPure.Tests;

public class PureEditTests
{
    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    [Fact]
    public void Dynamic_edits_accept_number_and_text()
    {
        Assert.Null(Pure.ParseDynamicEdits(Json("""{"edits":[{"handle":"2E6","name":"R","value":100},{"handle":"2E6","name":"Kieu","value":"A"}]}"""), out var edits));
        Assert.Equal(100, edits[0].Number);
        Assert.Equal("A", edits[1].Text);
    }

    [Theory]
    [InlineData("""{"edits":[]}""")]
    [InlineData("""{"edits":[{"handle":"zz","name":"R","value":1}]}""")]
    [InlineData("""{"edits":[{"handle":"1","name":" ","value":1}]}""")]
    [InlineData("""{"edits":[{"handle":"1","name":"R","value":true}]}""")]
    [InlineData("""{"edits":[{"handle":"1","name":"R","value":1e10}]}""")]
    [InlineData("""{"edits":[{"handle":"1","name":"R","value":1},{"handle":"01","name":"r","value":2}]}""")]
    public void Dynamic_edits_reject_bad_input(string config) =>
        Assert.NotNull(Pure.ParseDynamicEdits(Json(config), out _));

    [Theory]
    [InlineData("""\\\\may\\chia-se\\a.dwg""")]
    [InlineData("""\\\\?\\C:\\a.dwg""")]
    [InlineData("a.dwg")]
    [InlineData("""C:\\a.dxf""")]
    [InlineData("""C:\\a.dwg:luong.dwg""")]
    public void Import_rejects_paths_outside_a_local_drive(string path) =>
        Assert.StartsWith("E-ARGS", Pure.ParseImport(Json($$"""{"path":"{{path}}","names":["X"]}"""), out _));

    [Fact]
    public void Import_merges_repeated_names_and_rejects_anonymous()
    {
        Assert.Null(Pure.ParseImport(Json("""{"path":"C:\\a.dwg","names":["Co","CO"]}"""), out var plan));
        Assert.Equal(["Co"], plan!.Names);
        Assert.StartsWith("E-BLOCK-NAME", Pure.ParseImport(Json("""{"path":"C:\\a.dwg","names":["*U1"]}"""), out _));
    }

    [Fact]
    public void New_entities_parse_each_type()
    {
        Assert.Null(Pure.ParseNewEntities(Json("""
            {"entities":[{"type":"line","layer":"L","x1":0,"y1":0,"x2":1,"y2":0},
                         {"type":"polyline","layer":"L","points":[[0,0],[1,0],[1,1]],"closed":true},
                         {"type":"text","layer":"L","x":0,"y":0,"text":"12","height":2.5}]}
            """), out var rows));
        Assert.Equal(3, rows.Count);
        Assert.True(rows[1].Closed);
    }

    [Theory]
    [InlineData("""{"type":"circle","layer":"L","x":0,"y":0,"radius":0}""")]
    [InlineData("""{"type":"line","layer":"L","x1":0,"y1":0,"x2":0,"y2":0}""")]
    [InlineData("""{"type":"polyline","layer":"L","points":[[0,0]]}""")]
    [InlineData("""{"type":"polyline","layer":"L","points":[[0,0],[1]]}""")]
    [InlineData("""{"type":"text","layer":"L","x":0,"y":0,"text":"a","height":0}""")]
    [InlineData("""{"type":"line","x1":0,"y1":0,"x2":1,"y2":0}""")]
    public void New_entities_reject_bad_rows(string row) =>
        Assert.NotNull(Pure.ParseNewEntities(Json($$"""{"entities":[{{row}}]}"""), out _));

    [Theory]
    [InlineData("""\\\\may\\a.pdf""")]
    [InlineData("""C:\\a.pdf:stream.pdf""")]
    [InlineData("""C:\\a.dwg""")]
    public void Plot_rejects_unsafe_paths(string path) =>
        Assert.StartsWith("E-ARGS", Pure.ParsePlot(Json($$"""{"path":"{{path}}","window":{"x1":0,"y1":0,"x2":1,"y2":1} }"""), out _));

    [Fact]
    public void Second_batch_parsers_accept_valid_input()
    {
        Assert.Null(Pure.ParsePlot(Json("""{"path":"C:\\a.pdf","window":{"x1":0,"y1":0,"x2":1,"y2":1} }"""), out var plot));
        Assert.Equal("A3", plot!.Media);
        Assert.Null(Pure.ParseHatch(Json("""{"boundaries":["1"],"layer":"L"}"""), out var hatch));
        Assert.Equal("SOLID", hatch!.Pattern);
        Assert.Null(Pure.ParseTextEdits(Json("""{"edits":[{"handle":"1","text":""}]}"""), out _));
        Assert.NotNull(Pure.ParseAppearance(Json("""{"handles":["1"]}"""), out _));
        Assert.NotNull(Pure.ParseOffset(Json("""{"handles":["1"],"distance":0}"""), out _));
        Assert.NotNull(Pure.ParseBlockDefine(Json("""{"name":"a*","handles":["1"],"x":0,"y":0}"""), out _));
    }

    [Theory]
    [InlineData("""{"handles":["1"]}""")]
    [InlineData("""{"handles":["1"],"rotate":{"x":0,"y":0,"angleDeg":360}}""")]
    [InlineData("""{"handles":["1"],"mirror":{"x1":1,"y1":1,"x2":1,"y2":1}}""")]
    [InlineData("""{"handles":["1"],"rotate":{"x":0,"y":0,"angleDeg":90},"mirror":{"x1":0,"y1":0,"x2":1,"y2":0}}""")]
    public void Transform_rejects_ambiguous_or_empty(string config) =>
        Assert.NotNull(Pure.ParseTransform(Json(config), out _));

    [Fact]
    public void Stretch_normalizes_window_and_requires_movement()
    {
        Assert.Null(Pure.ParseStretch(Json("""{"handles":["1"],"window":{"x1":10,"y1":10,"x2":0,"y2":0},"dx":5,"dy":0}"""), out var s));
        Assert.True(s!.Holds(0, 10));
        Assert.False(s.Holds(11, 0));
        Assert.NotNull(Pure.ParseStretch(Json("""{"handles":["1"],"window":{"x1":0,"y1":0,"x2":1,"y2":1},"dx":0,"dy":0}"""), out _));
    }

    [Theory]
    [InlineData("OG-PK-CO-400")]
    [InlineData("og-ong-w150")] // AutoCAD so tên block không phân biệt hoa thường
    [InlineData("NN-PK-TE-D27")]
    public void Kho_names_only_come_from_block_insert(string name)
    {
        Assert.StartsWith("E-BLOCK-KHO", Pure.ParseImport(Json($$"""{"path":"C:\\a.dwg","names":["Co","{{name}}"]}"""), out _));
        Assert.StartsWith("E-BLOCK-KHO", Pure.ParseBlockDefine(Json($$"""{"name":" {{name}} ","handles":["1"],"x":0,"y":0}"""), out _));
    }

    [Fact]
    public void Dynamic_block_names_outside_the_kho_still_import()
    {
        Assert.Null(Pure.ParseImport(Json("""{"path":"C:\\a.dwg","names":["OG-CO-DONG"]}"""), out _));
        Assert.Null(Pure.ParseBlockDefine(Json("""{"name":"XT_MOI","handles":["1"],"x":0,"y":0}"""), out _));
    }

    [Theory]
    [InlineData("FCU-01")]
    [InlineData("M-PUMP")]
    public void Block_define_rejects_mep_names(string name) =>
        Assert.StartsWith("E-FLAT-BLOCK", Pure.ParseBlockDefine(Json($$"""{"name":"{{name}}","handles":["1"],"x":0,"y":0}"""), out _));

    [Fact]
    public void Nested_names_already_in_the_drawing_are_listed_once()
    {
        var drawing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Van", "Tay", "*U1" };
        Assert.Equal(["tay", "VAN"], Pure.NestedClashes(["VAN", "van", "*U1", "Moi", "tay"], drawing.Contains));
        Assert.Empty(Pure.NestedClashes([], drawing.Contains));
    }

    [Fact]
    public void Plot_area_is_the_box_of_all_four_mapped_corners()
    {
        var w = new Pure.Window(100, 200, 300, 250);
        Assert.Equal(w, Pure.PlotArea(w, (x, y) => (x, y)));
        // Khung nhìn xoay 90°: vùng nằm ngang thành vùng đứng, toạ độ đổi chỗ.
        Assert.Equal(new Pure.Window(-250, 100, -200, 300), Pure.PlotArea(w, (x, y) => (-y, x)));
        // Khung nhìn dời đích.
        Assert.Equal(new Pure.Window(0, 0, 200, 50), Pure.PlotArea(w, (x, y) => (x - 100, y - 200)));
        // Xoay 45°: hai góc đối không đủ, phải xét cả bốn góc.
        var h = Math.Sqrt(0.5);
        var turned = Pure.PlotArea(new(0, 0, 10, 10), (x, y) => (h * (x - y), h * (x + y)))!.Value;
        Assert.Equal(-10 * h, turned.MinX, 9);
        Assert.Equal(10 * h, turned.MaxX, 9);
        Assert.Equal(20 * h, turned.MaxY, 9);
    }

    [Fact]
    public void Plot_area_seen_edge_on_or_not_finite_is_refused()
    {
        var w = new Pure.Window(0, 0, 10, 10);
        Assert.Null(Pure.PlotArea(w, (x, _) => (x, 0)));
        Assert.Null(Pure.PlotArea(w, (x, y) => (x, double.NaN)));
    }

    [Theory]
    [InlineData(false, null, "")]
    [InlineData(true, null, " (chỉ đọc)")]
    [InlineData(true, true, " (chỉ đọc)")]
    [InlineData(false, true, " (chỉ đọc)")]
    [InlineData(false, false, "")]
    [InlineData(true, false, " (tab đang mở để ghi, không đổi sang chỉ đọc)")]
    public void Open_note_reports_the_real_mode(bool asked, bool? opened, string expected) =>
        Assert.Equal(expected, Pure.OpenNote(asked, opened));

    [Fact]
    public void Missing_tags_ignore_case_and_extra_tags()
    {
        Assert.Equal(["E", "R"], Pure.MissingTags(["hxw", "TEN"], ["R", "HXW", "E"]));
        Assert.Empty(Pure.MissingTags(["r"], ["R"]));
        Assert.Empty(Pure.MissingTags(["R"], []));
    }
}
