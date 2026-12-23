using System.Text.Json;
using System.Text.RegularExpressions;
using XEnterprise.Launch;
using XEnterprise.Services;

namespace XEnterprise.Cleanup;

/// <summary>PR đã merge trên GitHub. Cần tới nó vì PR gộp kiểu squash không để lại dấu vết gì trong lịch sử của nhánh chính.</summary>
public sealed record MergedPull(int Number, string Branch, string Head, string Base);

public enum Fate
{
    /// <summary>Xoá không mất gì.</summary>
    Ready,
    /// <summary>Nên xem trước. Chỉ xoá khi người dùng tự đánh dấu.</summary>
    Look,
    /// <summary>Không cho xoá.</summary>
    Keep,
}

/// <summary>Một nhánh đã merge, cùng thư mục làm việc của nó nếu có.</summary>
public sealed record Leftover(IGitHost Host, string Repo, string Commit, string? Branch, string? Folder, string Why, Fate Fate, string Note);

public sealed record RepoReport(IGitHost Host, string Repo, IReadOnlyList<Leftover> Items, int Unmerged, string? Problem = null);

/// <summary>Tìm nhánh đã merge và xoá chúng. Mọi điều không chắc đều dẫn tới giữ lại.</summary>
sealed partial class MergedWork(Func<string, Task<IReadOnlyList<MergedPull>?>> pulls, Func<DateTimeOffset> now)
{
    const string Heads = "refs/heads/", Origin = "refs/remotes/origin/";

    sealed record Tree(string Folder, string Commit, string? Branch, bool Locked, bool Missing);

    [GeneratedRegex(@"\A(?:main|master|trunk|dev|develop|development|staging|production|gh-pages|release(?:[/-].*)?)\z")]
    private static partial Regex LongLived { get; }

    [GeneratedRegex(@"(?:\A|[/@])github\.com[:/]([\w.-]+/[\w.-]+?)(?:\.git)?/?\z", RegexOptions.IgnoreCase)]
    private static partial Regex GitHub { get; }

    // Những thứ công cụ tự tạo lại được. Tệp bị Git bỏ qua mà không có ở đây thì coi là của người dùng, ví dụ .env.
    // Thư mục có tên chung chung như build chỉ tính khi cả thư mục bị bỏ qua, vì người dùng có thể để tệp riêng trong đó.
    [GeneratedRegex(@"(?:\A|/)(?:(?:\.venv|venv|node_modules|\.next|\.nuxt|\.turbo|\.gradle|\.husky/_|__pycache__|\.(?:mypy|ruff|pytest)_cache)/|(?:bin|obj|\.build|build|dist|target|htmlcov|[^/]+\.egg-info)/\z|(?:\.coverage|next-env\.d\.ts|\.DS_Store|Thumbs\.db|[^/]+\.(?:pyc|pyo|tsbuildinfo))\z)")]
    private static partial Regex Rebuildable { get; }

    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex Stamp { get; }

    /// <summary>Trả về null khi kho không có gì để xét.</summary>
    public async Task<RepoReport?> InspectAsync(IGitHost host, string repo)
    {
        var said = await host.GitAsync(repo, "for-each-ref", "--format=%(refname)%00%(objectname)%00%(symref)", "refs/heads", "refs/remotes/origin");
        if (!said.Ok) return new(host, repo, [], 0, said.Error);
        var refs = said.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('\0')).ToDictionary(part => part[0], part => (Commit: part[1], Target: part[2]));
        if (await TreesAsync(host, repo) is not { } trees) return new(host, repo, [], 0, "Không đọc được danh sách thư mục làm việc.");
        string[] heads = [.. refs.Keys.Where(name => name.StartsWith(Heads, StringComparison.Ordinal))];
        if (trees.Count < 2 && heads.All(name => LongLived.IsMatch(name[Heads.Length..]))) return null;

        string? trunk = refs.TryGetValue(Origin + "HEAD", out var head) && refs.ContainsKey(head.Target) ? head.Target
            : new[] { Origin + "main", Origin + "master" }.FirstOrDefault(refs.ContainsKey)
            ?? (refs.Keys.Any(name => name.StartsWith(Origin, StringComparison.Ordinal)) ? null : new[] { Heads + "main", Heads + "master" }.FirstOrDefault(refs.ContainsKey));
        if (trunk is null) return new(host, repo, [], 0, "Không xác định được nhánh chính.");
        string trunkName = trunk[(trunk.StartsWith(Heads, StringComparison.Ordinal) ? Heads : Origin).Length..];

        said = await host.GitAsync(repo, "for-each-ref", "--format=%(refname)", "--merged=" + trunk, "refs/heads");
        if (!said.Ok) return new(host, repo, [], 0, said.Error);
        var merged = said.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        heads = [.. heads.Where(name => name[Heads.Length..] is var branch && branch != trunkName && !LongLived.IsMatch(branch))];
        Tree[] loose = [.. trees.Skip(1).Where(tree => tree.Branch is null)];

        IReadOnlyList<MergedPull> known = [];
        string? problem = null;
        if (heads.Any(name => !merged.Contains(name)) || loose.Length > 0)
        {
            string url = (await host.GitAsync(repo, "config", "--get", "remote.origin.url")).Output.Trim();
            if (GitHub.Match(url) is { Success: true } match)
                if (await pulls(match.Groups[1].Value) is { } list) known = [.. list.Where(pull => pull.Base == trunkName)];
                else problem = "Chưa hỏi được GitHub, nên có thể thiếu nhánh gộp kiểu squash.";
        }

        var items = new List<Leftover>();
        int unmerged = 0;
        foreach (string name in heads)
        {
            string commit = refs[name].Commit, branch = name[Heads.Length..];
            string? why = merged.Contains(name) ? "Đã nằm trong " + trunkName : await PullAsync(commit, branch);
            if (why is null) { unmerged++; continue; }
            var tree = trees.FirstOrDefault(tree => tree.Branch == name);
            var (fate, note) = tree is null ? (Fate.Ready, "") : await CheckAsync(host, tree, tree == trees[0]);
            items.Add(new(host, repo, commit, branch, tree?.Folder, why, fate, note));
        }
        foreach (var tree in loose)
        {
            string? why = (await host.GitAsync(repo, "merge-base", "--is-ancestor", tree.Commit, trunk)).Ok ? "Đã nằm trong " + trunkName : await PullAsync(tree.Commit, null);
            if (why is null) { unmerged++; continue; }
            var (fate, note) = await CheckAsync(host, tree, main: false);
            items.Add(new(host, repo, tree.Commit, null, tree.Folder, why, fate, note));
        }
        return new(host, repo, items, unmerged, problem);

        async Task<string?> PullAsync(string commit, string? branch)
        {
            // Nhánh trên máy phải đúng bằng bản đã merge, hoặc cũ hơn nó. Có thêm commit nào thì vẫn là việc chưa merge.
            foreach (var pull in known.Where(pull => pull.Head == commit)) return "PR #" + pull.Number + " đã merge";
            foreach (var pull in known.Where(pull => pull.Branch == branch))
                if ((await host.GitAsync(repo, "merge-base", "--is-ancestor", commit, pull.Head)).Ok) return "PR #" + pull.Number + " đã merge";
            return null;
        }
    }

    static async Task<IReadOnlyList<Tree>?> TreesAsync(IGitHost host, string repo)
    {
        var said = await host.GitAsync(repo, "worktree", "list", "--porcelain", "-z");
        if (!said.Ok) return null;
        var trees = new List<Tree>();
        foreach (string block in said.Output.Split("\0\0", StringSplitOptions.RemoveEmptyEntries))
        {
            string[] lines = block.Split('\0', StringSplitOptions.RemoveEmptyEntries);
            string? Value(string key) => lines.FirstOrDefault(line => line.StartsWith(key + " ", StringComparison.Ordinal))?[(key.Length + 1)..];
            bool Has(string key) => lines.Any(line => line == key || line.StartsWith(key + " ", StringComparison.Ordinal));
            trees.Add(new(Value("worktree") ?? "", Value("HEAD") ?? "", Value("branch"), Has("locked"), Has("prunable")));
        }
        return trees.Count > 0 ? trees : null;
    }

    async Task<(Fate Fate, string Note)> CheckAsync(IGitHost host, Tree tree, bool main)
    {
        if (main) return (Fate.Keep, "Đang mở ở thư mục chính của kho.");
        // Git trên Windows không thấy thư mục tạo từ WSL và ngược lại, nên “không thấy” chưa chắc là đã mất.
        if (tree.Missing) return (Fate.Keep, "Không thấy thư mục làm việc.");
        if (tree.Locked) return (Fate.Keep, "Thư mục đang được khoá.");
        var status = await host.GitAsync(tree.Folder, "status", "--porcelain=v1", "-z", "--untracked-files=normal", "--ignored=matching");
        if (!status.Ok) return (Fate.Keep, "Không đọc được trạng thái. " + status.Error);
        string[] entries = status.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (entries.Count(entry => !entry.StartsWith("!! ", StringComparison.Ordinal)) is > 0 and var changed) return (Fate.Keep, "Còn " + changed + " thay đổi chưa commit.");
        string[] own = [.. entries.Select(entry => entry[3..]).Where(path => !Rebuildable.IsMatch(path))];
        if (own.Length > 0) return (Fate.Look, "Có tệp ngoài Git: " + string.Join(", ", own.Take(4)) + (own.Length > 4 ? " và " + (own.Length - 4) + " mục khác" : "") + ".");
        if (tree.Branch is null) return (Fate.Look, "Không nằm trên nhánh nào.");
        // Thư mục vừa tạo cho việc mới trông y hệt nhánh đã merge: sạch và chưa có commit riêng.
        var log = await host.GitAsync(tree.Folder, "log", "-g", "-1", "--format=%gd", "--date=unix", "HEAD");
        if (Stamp.Match(log.Output) is not { Success: true } stamp) return (Fate.Look, "Không rõ lần dùng cuối.");
        var used = DateTimeOffset.FromUnixTimeSeconds(long.Parse(stamp.Groups[1].Value));
        return now() - used < TimeSpan.FromDays(1) ? (Fate.Look, "Vừa dùng lúc " + used.ToLocalTime().ToString("HH:mm, dd/MM", Vietnamese.Culture) + ".") : (Fate.Ready, "");
    }

    /// <summary>Kiểm lại rồi mới xoá. Có gì khác lúc người dùng đánh dấu thì dừng.</summary>
    public async Task DeleteAsync(Leftover item)
    {
        if (item.Fate == Fate.Keep) throw new LaunchProblem(item.Note);
        if (item.Branch is { } name && await CommitAsync(item, name) != item.Commit) throw new LaunchProblem("Nhánh vừa thay đổi. Quét lại trước khi xoá.");
        if (item.Folder is { } folder)
        {
            var trees = await TreesAsync(item.Host, item.Repo);
            var tree = trees?.FirstOrDefault(tree => tree.Folder == folder);
            if (tree is null || tree.Commit != item.Commit || tree.Branch != (item.Branch is null ? null : Heads + item.Branch)) throw new LaunchProblem("Thư mục vừa thay đổi. Quét lại trước khi xoá.");
            var (fate, note) = await CheckAsync(item.Host, tree, tree == trees![0]);
            if (fate == Fate.Keep || fate != item.Fate || note != item.Note) throw new LaunchProblem(note.Length > 0 ? note : "Thư mục vừa thay đổi. Quét lại trước khi xoá.");
            if (await item.Host.InUseAsync(folder)) throw new LaunchProblem("Có chương trình đang dùng thư mục này. Đóng nó rồi thử lại.");
            if (await item.Host.GitAsync(item.Repo, "worktree", "remove", "--", folder) is { Ok: false } refused) throw new LaunchProblem("Git không xoá thư mục. " + refused.Error);
        }
        if (item.Branch is { } branch && await item.Host.GitAsync(item.Repo, "branch", "-D", "--", branch) is { Ok: false } kept) throw new LaunchProblem("Git không xoá nhánh. " + kept.Error);
        if (item.Folder is { } left && !await item.Host.GoneAsync(left)) throw new LaunchProblem("Git đã gỡ thư mục khỏi kho, nhưng trên đĩa còn sót tệp ở " + item.Host.Show(left) + ".");
    }

    /// <summary>Dựng lại nhánh ở đúng commit cũ. Thư mục làm việc thì không dựng lại.</summary>
    public static async Task RestoreAsync(Leftover item)
    {
        if (item.Branch is { } branch && await item.Host.GitAsync(item.Repo, "branch", "--", branch, item.Commit) is { Ok: false } refused) throw new LaunchProblem("Chưa lấy lại được " + branch + ". " + refused.Error);
    }

    static async Task<string> CommitAsync(Leftover item, string branch) => (await item.Host.GitAsync(item.Repo, "rev-parse", "--verify", "--quiet", Heads + branch)).Output.Trim();

    /// <summary>Hỏi GitHub bằng gh đã đăng nhập sẵn trên máy. Trả về null khi không hỏi được.</summary>
    public static async Task<IReadOnlyList<MergedPull>?> AskGitHubAsync(string repository)
    {
        if (GitHosts.Program("gh", @"GitHub CLI\gh.exe") is not { } gh) return null;
        var said = await GitHosts.RunAsync(gh, ["pr", "list", "--repo", repository, "--state", "merged", "--limit", "1000", "--json", "number,headRefName,headRefOid,baseRefName"], 60);
        try { return said.Ok ? Read(said.Output) : null; }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    internal static IReadOnlyList<MergedPull> Read(string json)
    {
        using var all = JsonDocument.Parse(json);
        return [.. all.RootElement.EnumerateArray().Select(pull => new MergedPull(pull.GetProperty("number").GetInt32(), pull.GetProperty("headRefName").GetString()!, pull.GetProperty("headRefOid").GetString()!, pull.GetProperty("baseRefName").GetString()!))];
    }
}
