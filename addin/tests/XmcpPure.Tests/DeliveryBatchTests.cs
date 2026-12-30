using XMEP.Issue;

public sealed class DeliveryBatchTests : IDisposable
{
    readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    readonly string stage, target;
    readonly string[] names = [Path.Combine("PDF", "A.pdf"), Path.Combine("DWG", "B.dwg")];
    public DeliveryBatchTests()
    {
        stage = root.CreateSubdirectory("stage").FullName;
        target = root.CreateSubdirectory("out").FullName;
        foreach (var name in names)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(stage, name))!);
            File.WriteAllText(Path.Combine(stage, name), name);
        }
    }
    public void Dispose() => root.Delete(true);
    static void NoOp() { }
    void Copy(Action? check = null, Action? verify = null, Action? finish = null) =>
        DeliveryBatch.Copy(stage, target, names, check ?? NoOp, verify ?? NoOp, finish ?? NoOp);
    string[] Files() => Directory.GetFiles(target, "*", SearchOption.AllDirectories);

    [Fact]
    public void Locked_second_source_leaves_nothing_and_retry_works()
    {
        using (File.Open(Path.Combine(stage, names[1]), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => Copy());
        Assert.Empty(Files());
        Copy();
        Assert.Equal(2, Files().Length);
        foreach (var name in names) Assert.Equal(name, File.ReadAllText(Path.Combine(target, name)));
    }

    [Fact]
    public void Collision_during_delivery_keeps_other_writer()
    {
        var other = Path.Combine(target, names[1]);
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllText(other, "other");
        Assert.ThrowsAny<IOException>(() => Copy());
        Assert.Equal(other, Assert.Single(Files()));
        Assert.Equal("other", File.ReadAllText(other));
    }

    [Fact]
    public void Cancel_before_commit_rolls_back_but_after_commit_is_rejected()
    {
        var control = new DeliveryControl();
        Assert.Throws<OperationCanceledException>(() =>
            Copy(control.Check, () => Assert.True(control.Cancel()), control.Commit));
        Assert.Empty(Files());
        var next = new DeliveryControl();
        Copy(next.Check, NoOp, next.Commit);
        Assert.False(next.Cancel());
        Assert.Equal(2, Files().Length);
    }

    [Fact]
    public void Changed_output_is_preserved_during_rollback()
    {
        var first = Path.Combine(target, names[0]);
        Assert.Throws<AggregateException>(() => Copy(verify: () =>
        {
            File.WriteAllText(first, "changed");
            throw new InvalidDataException();
        }));
        Assert.Equal(first, Assert.Single(Files()));
        Assert.Equal("changed", File.ReadAllText(first));
    }

    [Fact]
    public void Cancellation_and_failed_verification_roll_back()
    {
        Assert.Throws<OperationCanceledException>(() => Copy(() => throw new OperationCanceledException()));
        Assert.Empty(Files());
        Assert.Throws<InvalidDataException>(() => Copy(verify: () => throw new InvalidDataException()));
        Assert.Empty(Files());
        Assert.Throws<OperationCanceledException>(() => Copy(finish: () => throw new OperationCanceledException()));
        Assert.Empty(Files());
    }
}
