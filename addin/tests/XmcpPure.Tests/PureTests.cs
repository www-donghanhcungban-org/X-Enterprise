using System.Text.Json.Nodes;
using Xmcp;

namespace XmcpPure.Tests;

public class PurgeGuardTests
{
    private static readonly Pure.DrawingItem[] Original =
        [new(1, 1, "Layout"), new(2, 2, "Layout"), new(1, 3, "Line"), new(2, 4, "Polyline")];

    [Fact]
    public void ComparesAfterEraseIgnoringEnumerationOrder()
    {
        var erased = false;
        Assert.True(Pure.GuardPurge(() => erased ? Original.Reverse() : Original, () => erased = true));
        Assert.True(erased);
    }

    [Theory]
    [InlineData(1, 5, "Line")]
    [InlineData(2, 3, "Line")]
    [InlineData(1, 3, "Polyline")]
    public void RejectsReplacementEvenWhenTotalIsUnchanged(long layout, long handle, string type)
    {
        var items = Original.ToArray();
        Assert.False(Pure.GuardPurge(() => items, () => items[2] = new(layout, handle, type)));
    }

    [Fact]
    public void RejectsLossAdditionAndDuplicate()
    {
        var items = Original.ToList();
        Assert.False(Pure.GuardPurge(() => items, () => items.RemoveAt(3)));
        Assert.False(Pure.GuardPurge(() => items, () => items.Add(Original[3])));
        Assert.False(Pure.GuardPurge(() => items, () => items.Add(Original[3])));
    }

    [Fact]
    public void InvalidBaselineNeverStartsErase()
    {
        Assert.False(Pure.GuardPurge(() => [], () => Assert.Fail()));
        Assert.False(Pure.GuardPurge(() => Original.Append(Original[0]), () => Assert.Fail()));
    }
}

public class MepTests
{
    [Theory]
    [InlineData("A-DOOR", "A-WALL", false)]
    [InlineData("A-DOOR", "0", false)]
    [InlineData("A-DOOR", "M-HVAC", true)]
    [InlineData("PCCC-01", "0", true)]
    [InlineData("2F_VHT_E_Light", "0", true)]
    [InlineData("A-DOOR", "thoát nước", true)]
    public void InsertionDependsOnNameAndLayer(string name, string layer, bool expected)
        => Assert.Equal(expected, Pure.IsMep(name) || Pure.IsMep(layer));
}

public class FingerprintTests
{
    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;

    [Fact]
    public void KeyOrderAndDryRunDoNotMatter()
    {
        var a = Pure.Fingerprint("c", Obj("""{"a":1,"b":[1,2],"dryRun":true}"""), "d");
        var b = Pure.Fingerprint("c", Obj("""{"dryRun":false,"b":[1,2],"a":1}"""), "d");
        Assert.Equal(a, b);
    }

    [Fact]
    public void DifferentMeaningGivesDifferentFingerprint()
    {
        var baseline = Pure.Fingerprint("c", Obj("""{"a":1,"b":[1,2]}"""), "d");
        Assert.NotEqual(baseline, Pure.Fingerprint("c", Obj("""{"a":1,"b":[2,1]}"""), "d")); // thứ tự mảng có nghĩa
        Assert.NotEqual(baseline, Pure.Fingerprint("c", Obj("""{"a":2,"b":[1,2]}"""), "d"));
        Assert.NotEqual(baseline, Pure.Fingerprint("x", Obj("""{"a":1,"b":[1,2]}"""), "d"));
        Assert.NotEqual(baseline, Pure.Fingerprint("c", Obj("""{"a":1,"b":[1,2]}"""), "e"));
        Assert.NotEqual(
            Pure.Fingerprint("c", Obj("""{"a":1}"""), "d"), Pure.Fingerprint("c", Obj("""{"a":1.0}"""), "d"));
    }

    [Fact]
    public void PlanDigestDependsOnContentAndOrder()
    {
        Assert.Equal(Pure.PlanDigest(["a", "b"]), Pure.PlanDigest(["a", "b"]));
        Assert.NotEqual(Pure.PlanDigest(["a", "b"]), Pure.PlanDigest(["b", "a"]));
        Assert.NotEqual(Pure.PlanDigest(["a"]), Pure.PlanDigest(["a", "locked:0"]));
    }
}

public class HandleTests
{
    [Theory]
    [InlineData("1A", "1A")]
    [InlineData("1a", "1A")]
    [InlineData("001A", "1A")]
    [InlineData(" 2a81 ", "2A81")]
    [InlineData("7FFFFFFFFFFFFFFF", "7FFFFFFFFFFFFFFF")]
    public void AcceptsAndNormalises(string input, string expected)
    {
        Assert.True(Pure.TryParseHandle(input, out _, out var canonical));
        Assert.Equal(expected, canonical);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("0x1A")]
    [InlineData("-1")]
    [InlineData("FFFFFFFFFFFFFFFF")] // thành -1 nếu không chặn
    [InlineData("10000000000000000")] // 17 chữ số
    [InlineData("1G")]
    [InlineData("1 A")]
    public void Rejects(string? input) => Assert.False(Pure.TryParseHandle(input, out _, out _));
}

public class MTextTests
{
    [Fact]
    public void ReplacesOnlyInPlainSegments()
    {
        var result = Pure.ReplaceInMText(@"\A1;Tầng 1\PPhòng A", "1", "2", out var count);
        Assert.Equal(@"\A1;Tầng 2\PPhòng A", result); // \A1; giữ nguyên, chỉ "Tầng 1" → "Tầng 2"
        Assert.Equal(1, count);
    }

    [Fact]
    public void ControlLettersAreNotText()
    {
        var result = Pure.ReplaceInMText(@"A\PB", "P", "Q", out var count);
        Assert.Equal(@"A\PB", result); // \P là xuống dòng, không phải chữ P
        Assert.Equal(0, count);
    }

    [Fact]
    public void HeightAndFontCodesAreUntouched()
    {
        var result = Pure.ReplaceInMText(@"{\H2.5x;Cao 2.5m}", "2.5", "3", out var count);
        Assert.Equal(@"{\H2.5x;Cao 3m}", result);
        Assert.Equal(1, count);
    }

    [Fact]
    public void ParagraphCodesAreUntouched()
    {
        var result = Pure.ReplaceInMText(@"\pi-3,l3,t3;Cao 3\PRộng 3", "3", "4", out var count);
        Assert.Equal(@"\pi-3,l3,t3;Cao 4\PRộng 4", result);
        Assert.Equal(2, count);
    }

    [Fact]
    public void CharacterCodesAreUntouched()
    {
        var result = Pure.ReplaceInMText(@"\U+2205200 \M+1826F2 \U+22", "2", "3", out var count);
        Assert.Equal(@"\U+2205300 \M+1826F3 \U+22", result);
        Assert.Equal(2, count);
    }

    [Fact]
    public void FindNeverSpansAcrossACode()
    {
        var result = Pure.ReplaceInMText(@"AB\PCD", @"B\PC", "X", out var count);
        Assert.Equal(@"AB\PCD", result);
        Assert.Equal(0, count);
    }

    [Fact]
    public void PlainTextBehavesLikeReplace()
    {
        Assert.Equal("Y Y", Pure.ReplaceInMText("x x", "x", "Y", out var n));
        Assert.Equal(2, n);
    }

    [Fact]
    public void UnterminatedCodeAndTrailingBackslashDoNotCrash()
    {
        Assert.Equal(@"ab\H2", Pure.ReplaceInMText(@"ab\H2", "2", "3", out var c1)); // mã chưa đóng: coi là mã
        Assert.Equal(0, c1);
        Assert.Equal(@"zz\", Pure.ReplaceInMText(@"aa\", "a", "z", out var c2));
        Assert.Equal(2, c2);
    }

    [Theory]
    [InlineData(@"a\b", true)]
    [InlineData("a{b", true)]
    [InlineData("a}b", true)]
    [InlineData("abc", false)]
    public void DetectsFormatChars(string text, bool expected) => Assert.Equal(expected, Pure.HasFormatChars(text));
}

public class ArgsTests
{
    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;

    [Fact]
    public void MissingKeyIsFine()
    {
        Assert.Null(Pure.GetInt(Obj("{}"), "n", out var v));
        Assert.Null(v);
    }

    [Theory]
    [InlineData("""{"n":10}""", 10)]
    [InlineData("""{"n":-3}""", -3)]
    public void ReadsIntegers(string json, int expected)
    {
        Assert.Null(Pure.GetInt(Obj(json), "n", out var v));
        Assert.Equal(expected, v);
    }

    [Theory]
    [InlineData("""{"n":10.5}""")]
    [InlineData("""{"n":"10"}""")]
    [InlineData("""{"n":true}""")]
    [InlineData("""{"n":[1]}""")]
    public void WrongTypeIsAnErrorNotADefault(string json) =>
        Assert.StartsWith("E-ARGS", Pure.GetInt(Obj(json), "n", out _));

    [Theory]
    [InlineData("""{"b":"true"}""")]
    [InlineData("""{"b":1}""")]
    public void BoolMustBeBool(string json) => Assert.StartsWith("E-ARGS", Pure.GetBool(Obj(json), "b", out _));

    [Fact]
    public void StringMustBeString()
    {
        Assert.StartsWith("E-ARGS", Pure.GetString(Obj("""{"s":5}"""), "s", out _));
        Assert.Null(Pure.GetString(Obj("""{"s":"x"}"""), "s", out var s));
        Assert.Equal("x", s);
    }

    [Fact]
    public void DoubleMustBeFiniteNumber()
    {
        Assert.Null(Pure.GetDouble(Obj("""{"x":1.5}"""), "x", out var x));
        Assert.Equal(1.5, x);
        Assert.Null(Pure.GetDouble(Obj("""{"x":-3}"""), "x", out var n)); // số nguyên cũng là số thực
        Assert.Equal(-3.0, n);
        Assert.Null(Pure.GetDouble(Obj("""{}"""), "x", out var none));
        Assert.Null(none);
        Assert.StartsWith("E-ARGS", Pure.GetDouble(Obj("""{"x":"1"}"""), "x", out _));
        Assert.StartsWith("E-ARGS", Pure.GetDouble(Obj("""{"x":true}"""), "x", out _));
        Assert.StartsWith("E-ARGS", Pure.GetDouble(Obj("""{"x":1e999}"""), "x", out _)); // tràn thành Infinity
    }

    [Theory]
    [InlineData("OG-ONG-W150")]
    [InlineData("OG-PK-CO90-W400")]
    [InlineData("NN-PK-NOI")]
    [InlineData("OD-ONG-D15.9")]
    public void AcceptsKhoBlockNames(string name) => Assert.True(Pure.IsKhoBlockName(name));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("OG-ONG")]
    [InlineData("XX-PK-NOI")]
    [InlineData("OG-PK-")]
    [InlineData("OG-PK--x")]
    [InlineData("../OG-PK-NOI")]
    [InlineData("OG-PK-NOI\\x")]
    [InlineData("OG-PK-NOI x")]
    [InlineData("og-pk-noi")]
    [InlineData("OG-PK-NOI\n")] // `$` của .NET khớp trước dấu xuống dòng cuối; phải dùng \z
    public void RejectsOtherNames(string? name) => Assert.False(Pure.IsKhoBlockName(name));

    [Fact]
    public void KhoBlockNameLengthIsBounded() =>
        Assert.False(Pure.IsKhoBlockName("OG-PK-" + new string('A', 80)));

    [Fact]
    public void DefaultPatternAcceptsStandardNamesAndRejectsOthers()
    {
        string[] good = ["0", "Defpoints", "A-WALL", "S-COLS-GRID", "OG-PK-CO90-W400", "OG-ONG-W150", "M-EQPM-1"];
        string[] bad = ["8", "Layer1", "wall", "A-", "TOOLONGPREFIX-WALL", "A-WALL\n", "A-W"];
        Assert.Null(Pure.CheckLayerNames(good.Concat(bad), null, out var invalid, out var skipped));
        Assert.Equal(bad, invalid);
        Assert.Empty(skipped);
    }

    [Fact]
    public void ANameMatchingAnyPatternIsValid()
    {
        Assert.Null(Pure.CheckLayerNames(["X1", "Y2", "Z3"], ["^X", "^Y"], out var invalid, out _));
        Assert.Equal(["Z3"], invalid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("([")]
    public void BadPatternRejectsTheWholeCommand(string pattern) =>
        Assert.StartsWith("E-PATTERN", Pure.CheckLayerNames(["A"], [pattern], out _, out _));

    [Fact]
    public void TooManyOrTooLongPatternsAreRejected()
    {
        Assert.StartsWith("E-ARGS", Pure.CheckLayerNames(["A"], Enumerable.Repeat("a", Pure.MaxPatterns + 1).ToList(), out _, out _));
        Assert.StartsWith("E-PATTERN", Pure.CheckLayerNames(["A"], [new string('a', Pure.MaxPatternLength + 1)], out _, out _));
    }

    [Fact]
    public void CatastrophicPatternTimesOutInsteadOfHanging()
    {
        var evil = new string('A', 40) + "!";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(Pure.CheckLayerNames([evil], ["^(A+)+$"], out var invalid, out var skipped));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
        Assert.Empty(invalid);
        Assert.Equal([evil], skipped); // chưa kiểm được, không tính là hợp lệ lẫn sai
    }

    [Fact]
    public void PurgeNeedsAtLeastOneKindAndRejectsTypos()
    {
        Assert.StartsWith("E-PURGE-NONE", Pure.ParsePurge(Obj("{}"), out _, out _));
        Assert.StartsWith("E-PURGE-NONE", Pure.ParsePurge(Obj("""{"layers":false}"""), out _, out _));
        Assert.StartsWith("E-ARGS", Pure.ParsePurge(Obj("""{"layer":true}"""), out _, out _)); // gõ nhầm tên cờ
        Assert.StartsWith("E-ARGS", Pure.ParsePurge(Obj("""{"layers":"yes"}"""), out _, out _));
    }

    [Fact]
    public void PurgeParsesKindsAndKeepList()
    {
        Assert.Null(Pure.ParsePurge(Obj("""{"layers":true,"blocks":true,"textStyles":false,"keepLayerNameContains":[" ANNO ","x"]}"""),
            out var kinds, out var keep));
        Assert.Equal(["blocks", "layers"], kinds.Order().ToArray());
        Assert.Equal(["ANNO", "x"], keep);
    }

    [Theory]
    [InlineData("""{"layers":true,"keepLayerNameContains":"x"}""")]
    [InlineData("""{"layers":true,"keepLayerNameContains":[""]}""")]
    [InlineData("""{"layers":true,"keepLayerNameContains":[1]}""")]
    public void BadKeepListIsRejected(string json) => Assert.StartsWith("E-ARGS", Pure.ParsePurge(Obj(json), out _, out _));

    [Fact]
    public void KeepLayerProtectsSystemXrefAndListedNames()
    {
        Assert.True(Pure.KeepLayer("0", []));
        Assert.True(Pure.KeepLayer("DEFPOINTS", []));
        Assert.True(Pure.KeepLayer("Xref|Wall", []));
        Assert.True(Pure.KeepLayer("M-HVAC-ANNO", ["anno"]));
        Assert.False(Pure.KeepLayer("M-HVAC-DUCT", ["anno"]));
    }

    private static string? Attrs(string json, out List<Pure.AttrEdit> edits, out List<string> notes) =>
        Pure.ParseAttrEdits(JsonNode.Parse(json), out edits, out notes);

    [Fact]
    public void AttrEditsParseAndDedupe()
    {
        Assert.Null(Attrs("""[{"handle":"1a","tag":"NO","value":"01"},{"handle":"001A","tag":"no","value":"01"},{"handle":"1B","tag":"NO","value":""}]""",
            out var edits, out var notes));
        Assert.Equal(2, edits.Count);
        Assert.Equal("1A", edits[0].HandleText);
        Assert.Equal("", edits[1].Value); // giá trị rỗng hợp lệ (xoá nội dung)
        Assert.Single(notes);
    }

    [Fact]
    public void SameHandleAndTagWithTwoValuesIsAConflict()
    {
        Assert.StartsWith("E-ATTR-CONFLICT",
            Attrs("""[{"handle":"1A","tag":"NO","value":"1"},{"handle":"1a","tag":"No","value":"2"}]""", out var edits, out _));
        Assert.Empty(edits);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("[1]")]
    [InlineData("""[{"tag":"NO","value":"1"}]""")]
    [InlineData("""[{"handle":"1A","value":"1"}]""")]
    [InlineData("""[{"handle":"1A","tag":"NO"}]""")]
    [InlineData("""[{"handle":"1A","tag":"N O","value":"1"}]""")]
    [InlineData("""[{"handle":"1A","tag":"","value":"1"}]""")]
    [InlineData("""[{"handle":"zz","tag":"NO","value":"1"}]""")]
    [InlineData("""[{"handle":"1A","tag":"NO","value":"a\nb"}]""")]
    [InlineData("""[{"handle":"1A","tag":"NO","value":5}]""")]
    [InlineData("""[{"handle":"1A","tag":"NO","value":"1","x":1}]""")]
    public void BadAttrEditsAreRejected(string json) => Assert.NotNull(Attrs(json, out _, out _));

    [Fact]
    public void AttrValueLengthIsBounded()
    {
        Assert.Null(Attrs($$"""[{"handle":"1","tag":"T","value":"{{new string('x', Pure.MaxAttrValueLength)}}"}]""", out _, out _));
        Assert.NotNull(Attrs($$"""[{"handle":"1","tag":"T","value":"{{new string('x', Pure.MaxAttrValueLength + 1)}}"}]""", out _, out _));
    }

    private static string? Map(string json, out List<Pure.MapRule> rules) => Pure.ParseLayerMap(JsonNode.Parse(json), out rules);

    [Fact]
    public void ExactRuleBeatsPrefixRule()
    {
        Assert.Null(Map("""[{"source":"WALL*","target":"A-WALL"},{"source":"wall-old","target":"A-OLD"}]""", out var rules));
        Assert.Null(Pure.ResolveLayer("WALL-OLD", rules, out var rule));
        Assert.Equal("A-OLD", rule!.Target);
        Assert.Null(Pure.ResolveLayer("Wall-1", rules, out var prefix));
        Assert.Equal("A-WALL", prefix!.Target);
        Assert.Null(Pure.ResolveLayer("DOOR", rules, out var none));
        Assert.Null(none);
    }

    [Fact]
    public void OverlappingPrefixesWithDifferentTargetsAreAmbiguous()
    {
        Assert.Null(Map("""[{"source":"W*","target":"A"},{"source":"WA*","target":"B"}]""", out var rules));
        Assert.StartsWith("E-MAP-AMBIGUOUS", Pure.ResolveLayer("WALL", rules, out _));
        Assert.Null(Pure.ResolveLayer("WX", rules, out var ok)); // chỉ khớp W*
        Assert.Equal("A", ok!.Target);
    }

    [Fact]
    public void OverlappingPrefixesWithSameTargetAreFine()
    {
        Assert.Null(Map("""[{"source":"W*","target":"A"},{"source":"WA*","target":"a"}]""", out var rules));
        Assert.Null(Pure.ResolveLayer("WALL", rules, out var rule));
        Assert.NotNull(rule);
    }

    [Fact]
    public void MapRuleDuplicatesAndConflicts()
    {
        Assert.Null(Map("""[{"source":"X","target":"A"},{"source":"x","target":"a"}]""", out var rules));
        Assert.Single(rules);
        Assert.StartsWith("E-MAP-CONFLICT", Map("""[{"source":"X","target":"A"},{"source":"x","target":"B"}]""", out var none));
        Assert.Empty(none);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""[{"source":"*","target":"A"}]""")]
    [InlineData("""[{"source":"A*B","target":"A"}]""")]
    [InlineData("""[{"source":"A**","target":"A"}]""")]
    [InlineData("""[{"source":"0","target":"A"}]""")]
    [InlineData("""[{"source":"defpoints","target":"A"}]""")]
    [InlineData("""[{"source":"X|Y","target":"A"}]""")]
    [InlineData("""[{"source":"X","target":"A*"}]""")]
    [InlineData("""[{"source":"X","target":""}]""")]
    [InlineData("""[{"source":"X","target":"A","colorIndex":0}]""")]
    [InlineData("""[{"source":"X","target":"A","deleteSource":true}]""")]
    public void BadMapRulesAreRejected(string json) => Assert.NotNull(Map(json, out _));

    [Fact]
    public void SystemLayersAreRecognised()
    {
        Assert.True(Pure.IsSystemLayer("0"));
        Assert.True(Pure.IsSystemLayer("DEFPOINTS"));
        Assert.False(Pure.IsSystemLayer("00"));
    }

    private static string? Assign(string json, out List<Pure.Assignment> rows, out List<string> notes) =>
        Pure.ParseAssignments(JsonNode.Parse(json), out rows, out notes);

    [Fact]
    public void AssignmentsParseAndMergeColorPerTargetLayer()
    {
        Assert.Null(Assign("""[{"handle":"1A","layer":"M-DP"},{"handle":"1b","layer":"m-dp","colorIndex":3},{"handle":"1C","layer":"M-GAS"}]""",
            out var rows, out var notes));
        Assert.Equal(3, rows.Count);
        Assert.Equal(26, rows[0].Handle);
        Assert.Equal("1A", rows[0].HandleText);
        Assert.All(rows.Where(r => r.Layer.Equals("M-DP", StringComparison.OrdinalIgnoreCase)), r => Assert.Equal(3, r.ColorIndex));
        Assert.Null(rows[2].ColorIndex);
        Assert.Empty(notes);
    }

    [Fact]
    public void RepeatedHandleSameLayerIsDroppedDifferentLayerRejected()
    {
        Assert.Null(Assign("""[{"handle":"1A","layer":"X"},{"handle":"001a","layer":"x"}]""", out var rows, out var notes));
        Assert.Single(rows);
        Assert.Single(notes);
        Assert.StartsWith("E-ASSIGN-CONFLICT", Assign("""[{"handle":"1A","layer":"X"},{"handle":"1a","layer":"Y"}]""", out var none, out _));
        Assert.Empty(none);
    }

    [Fact]
    public void TwoColorsForTheSameTargetLayerAreRejected() =>
        Assert.StartsWith("E-LAYER-CONFLICT",
            Assign("""[{"handle":"1","layer":"X","colorIndex":1},{"handle":"2","layer":"x","colorIndex":2}]""", out _, out _));

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("[3]")]
    [InlineData("""[{"layer":"X"}]""")]
    [InlineData("""[{"handle":"zz","layer":"X"}]""")]
    [InlineData("""[{"handle":"1"}]""")]
    [InlineData("""[{"handle":"1","layer":"X|Y"}]""")]
    [InlineData("""[{"handle":"1","layer":"X","colorIndex":300}]""")]
    [InlineData("""[{"handle":1,"layer":"X"}]""")]
    [InlineData("""[{"handle":"1","layer":"X","extra":true}]""")]
    public void BadAssignmentsAreRejected(string json) => Assert.NotNull(Assign(json, out _, out _));

    private static string? Rows(string json, out List<Pure.LayerRow> rows, out List<string> notes) =>
        Pure.ParseLayerRows(JsonNode.Parse(json), out rows, out notes);

    [Fact]
    public void LayerRowsParseAllFields()
    {
        const string json = """[{"name":" A ","colorIndex":3,"linetype":"DASHED","lineWeight":25,"isPlottable":false,"description":"d","isFrozen":false,"isOff":true,"isLocked":false}]""";
        Assert.Null(Rows(json, out var rows, out var notes));
        var r = Assert.Single(rows);
        Assert.Equal(new Pure.LayerRow("A", 3, "DASHED", 25, false, "d", false, true, false), r);
        Assert.Empty(notes);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("[1]")]
    [InlineData("""[{"colorIndex":1}]""")]
    [InlineData("""[{"name":""}]""")]
    [InlineData("""[{"name":"X|Y"}]""")]
    [InlineData("""[{"name":"A","colorIndex":0}]""")]
    [InlineData("""[{"name":"A","colorIndex":256}]""")]
    [InlineData("""[{"name":"A","isOff":"yes"}]""")]
    [InlineData("""[{"name":"A","lineWeight":"25"}]""")]
    [InlineData("""[{"name":"A","bogus":1}]""")]
    public void LayerRowsRejectBadInput(string json) =>
        Assert.NotNull(Rows(json, out _, out _));

    [Fact]
    public void LayerRowsRejectMoreThanTheCap()
    {
        var many = "[" + string.Join(",", Enumerable.Range(0, Pure.MaxLayerRows + 1).Select(i => $$"""{"name":"L{{i}}"}""")) + "]";
        Assert.StartsWith("E-ARGS", Rows(many, out _, out _));
        var ok = "[" + string.Join(",", Enumerable.Range(0, Pure.MaxLayerRows).Select(i => $$"""{"name":"L{{i}}"}""")) + "]";
        Assert.Null(Rows(ok, out var rows, out _));
        Assert.Equal(Pure.MaxLayerRows, rows.Count);
    }

    [Fact]
    public void IdenticalDuplicateLayerIsDroppedWithANote()
    {
        Assert.Null(Rows("""[{"name":"Wall","linetype":"Dashed"},{"name":"WALL","linetype":"DASHED"}]""", out var rows, out var notes));
        Assert.Single(rows);
        Assert.Equal("Wall", rows[0].Name); // giữ dòng đầu
        Assert.Single(notes);
    }

    [Theory]
    [InlineData("""[{"name":"Wall","colorIndex":1},{"name":"WALL","colorIndex":2}]""")]
    [InlineData("""[{"name":"Wall","description":""},{"name":"wall"}]""")] // ô trống khác chuỗi rỗng
    [InlineData("""[{"name":"Wall","description":"a"},{"name":"Wall","description":"A"}]""")] // mô tả so từng ký tự
    public void ConflictingDuplicateRejectsEverything(string json)
    {
        Assert.StartsWith("E-LAYER-CONFLICT", Rows(json, out var rows, out _));
        Assert.Empty(rows);
    }

    [Fact]
    public void DuplicateKeysAreRejectedAtParseTime()
    {
        Assert.Throws<System.Text.Json.JsonException>(() => Pure.ParseObject("""{"a":1,"a":2}"""));
        Assert.Throws<System.Text.Json.JsonException>(() => Pure.ParseObject("""{"x":{"a":1,"a":2}}"""));
        Assert.Equal(1, Pure.ParseObject("""{"a":1}""")!["a"]!.GetValue<int>());
        Assert.Null(Pure.ParseObject("[1]")); // không phải đối tượng
    }
}

public class RequestParsingTests
{
    private static string? Query(string json, out JsonObject? args, out string? documentId) =>
        Pure.ParseQueryRequest(Pure.ParseObject(json), out _, out args, out documentId);

    [Theory]
    [InlineData("""{"query":"stats","params":5}""", "params")]
    [InlineData("""{"query":"stats","params":"limit=5"}""", "params")]
    [InlineData("""{"query":"stats","params":[1]}""", "params")]
    [InlineData("""{"query":"stats","params":false}""", "params")]
    [InlineData("""{"query":"stats","documentId":5}""", "documentId")]
    [InlineData("""{"query":"stats","documentId":["a.dwg"]}""", "documentId")]
    [InlineData("""{"query":"stats","documentId":{"name":"a.dwg"}}""", "documentId")]
    [InlineData("""{"query":"stats","documentId":true}""", "documentId")]
    [InlineData("""{"query":"stats","params":{"limit":"5"}}""", "limit")]
    [InlineData("""{"query":"stats","params":{"limit":2.5}}""", "limit")]
    [InlineData("""{"query":"stats","params":{"limit":4294967296}}""", "limit")]
    [InlineData("""{"query":"stats","params":{"offset":"0"}}""", "offset")]
    [InlineData("""{"query":"block_quantity","params":{"nameContains":5}}""", "nameContains")]
    [InlineData("""{"query":"block_attributes","params":{"nameContains":["VAV"]}}""", "nameContains")]
    [InlineData("""{"query":"block_quantity","params":{"groupByAttribute":true}}""", "groupByAttribute")]
    [InlineData("""{"query":"block_quantity","params":{"excludeAnonymous":"true"}}""", "excludeAnonymous")]
    [InlineData("""{"query":"block_quantity","params":{"excludeAnonymous":1}}""", "excludeAnonymous")]
    public void WrongTypedQueryValuesAreRejectedByName(string json, string key)
    {
        var error = Query(json, out _, out _);
        Assert.NotNull(error);
        Assert.StartsWith("E-ARGS", error);
        Assert.Contains(key, error);
    }

    [Theory]
    [InlineData("""{"query":"stats"}""")]
    [InlineData("""{"query":"stats","params":null,"documentId":null}""")]
    [InlineData("""{"query":"layers","params":{"limit":5,"offset":0,"layer":"A"},"documentId":"Bản vẽ 1.dwg"}""")]
    [InlineData("""{"query":"block_quantity","params":{"nameContains":"","groupByAttribute":null,"excludeAnonymous":false}}""")]
    public void ValidQueryRequestsAreAccepted(string json) => Assert.Null(Query(json, out _, out _));

    [Fact]
    public void ValidQueryValuesArePassedThrough()
    {
        Assert.Null(Query("""{"query":"layers","params":{"limit":5},"documentId":"Bản vẽ 1.dwg"}""", out var args, out var documentId));
        Assert.Equal(5, args!["limit"]!.GetValue<int>());
        Assert.Equal("Bản vẽ 1.dwg", documentId);
    }

    [Theory]
    [InlineData("[1]")]
    [InlineData("{}")]
    [InlineData("""{"query":5}""")]
    [InlineData("""{"query":"  "}""")]
    public void QueryNameIsRequired(string json) => Assert.NotNull(Query(json, out _, out _));

    [Theory]
    [InlineData("""{"config":"dryRun"}""", "config")]
    [InlineData("""{"config":[]}""", "config")]
    [InlineData("""{"config":{},"documentId":7}""", "documentId")]
    [InlineData("""{"config":{},"documentId":""}""", "documentId")]
    [InlineData("""{"config":{},"documentId":"  "}""", "documentId")]
    public void WrongTypedExecuteTargetIsRejected(string json, string key)
    {
        var error = Pure.ParseTarget(Pure.ParseObject(json)!, "config", out _, out _);
        Assert.NotNull(error);
        Assert.Contains(key, error);
    }
}
