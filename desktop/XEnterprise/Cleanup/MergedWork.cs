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
/// <param name="Along">Các thư mục tạo lại được sẽ mất theo, để người dùng biết.</param>
public sealed record Leftover(IGitHost Host, string Repo, string Commit, string? Branch, string? Folder, string Why, Fate Fate, string Note, Walk? Files = null, string Along = "");

/// <summary>Những gì đã thật sự bị xoá, kể cả khi việc xoá dừng giữa chừng.</summary>
public sealed record Removal(bool BranchGone, bool FolderGone, string? Problem);

public sealed record RepoReport(IGitHost Host, string Repo, IReadOnlyList<Leftover> Items, int Unmerged, string? Problem = null);

/// <summary>Tìm nhánh đã merge và xoá chúng. Mọi điều không chắc đều dẫn tới giữ lại.</summary>
sealed partial class MergedWork(Func<string, Task<IReadOnlyList<MergedPull>?>> pulls, Func<DateTimeOffset> now)
{
    // Nhiều bản sao của cùng một kho chỉ hỏi GitHub một lần cho mỗi lượt quét.
    readonly Dictionary<string, Task<IReadOnlyList<MergedPull>?>> asked = new(StringComparer.OrdinalIgnoreCase);
    public void Refresh() => asked.Clear();
    Task<IReadOnlyList<MergedPull>?> PullsAsync(string repository) => asked.TryGetValue(repository, out var known) ? known : asked[repository] = pulls(repository);

    const string Heads = "refs/heads/", Origin = "refs/remotes/origin/";

    sealed record Tree(string Folder, string Commit, string? Branch, bool Bare, bool Locked, bool Missing);

    [GeneratedRegex(@"\A(?:main|master|trunk|dev|develop|development|staging|stable|next|qa|prod|production|gh-pages|hotfix|v\d[\w.-]*|releases?(?:[/-].*)?)\z", RegexOptions.IgnoreCase)]
    private static partial Regex LongLived { get; }

    [GeneratedRegex(@"(?:\A|[/@])github\.com[:/]([\w.-]+/[\w.-]+?)(?:\.git)?/?\z", RegexOptions.IgnoreCase)]
    private static partial Regex GitHub { get; }

    // Những thứ công cụ tự tạo lại được. Mọi thứ khác bị Git bỏ qua đều coi là của người dùng, ví dụ .env.
    [GeneratedRegex(@"(?:\A|/)(?:(?:\.venv|venv|node_modules|\.next|\.nuxt|\.turbo|\.gradle|\.husky/_|__pycache__|\.(?:mypy|ruff|pytest)_cache)/|(?:htmlcov|[^/]+\.egg-info)/\z|(?:\.coverage|next-env\.d\.ts|\.DS_Store|Thumbs\.db|[^/]+\.(?:pyc|pyo|tsbuildinfo))\z)")]
    private static partial Regex Rebuildable { get; }

    // Thư mục có tên chung chung chỉ tính là kết quả dựng khi cả thư mục bị bỏ qua và ngay cạnh nó có tệp dự án.
    [GeneratedRegex(@"\A(.*/)?(?:bin|obj|\.build|build|dist|target)/\z")]
    private static partial Regex Output { get; }

    [GeneratedRegex(@"\A(.*/)?(?:[^/]+\.(?:csproj|fsproj|vbproj|vcxproj|slnx?)|Cargo\.toml|package\.json|pyproject\.toml|setup\.py|pom\.xml|build\.gradle(?:\.kts)?|CMakeLists\.txt|Makefile|go\.mod)\z")]
    private static partial Regex ProjectFile { get; }

    // Loại tệp người dùng hay cất nhờ trong thư mục kết quả dựng.
    [GeneratedRegex(@"(?:(?:\A|/)\.env[^/]*|\.(?:dwg|dxf|rvt|rfa|ifc|xlsx?|xlsm|docx?|pptx?|pdf|db|sqlite3?|mp4|mov|psd|key|pem|pfx|rar|7z|zip|csv|txt|md|nwd|nwf|nwc|dgn|step|stp|msg|bak))\z", RegexOptions.IgnoreCase)]
    private static partial Regex Kept { get; }

    // pytest luôn ghi tệp này vào thư mục nhớ tạm của nó.
    [GeneratedRegex(@"(?:\A|/)\.pytest_cache/README\.md\z")]
    private static partial Regex Generated { get; }

    static bool Personal(string path) => Kept.IsMatch(path) && !Generated.IsMatch(path);

    // Dấu hiệu một thao tác Git đang dừng giữa chừng. Phần tự cất (autostash) nằm trong đó và mất theo thư mục.
    static readonly string[] Unfinished = ["rebase-merge", "rebase-apply", "MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD", "BISECT_LOG", "index.lock"];

    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex Stamp { get; }

    /// <summary>Trả về null khi kho không có gì để xét.</summary>
    public async Task<RepoReport?> InspectAsync(IGitHost host, string repo)
    {
        var said = await host.GitAsync(repo, "for-each-ref", "--format=%(refname)%00%(objectname)%00%(symref)", "refs/heads", "refs/remotes/origin");
        if (!said.Ok) return new(host, repo, [], 0, said.Error);
        var refs = said.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('\0')).ToDictionary(part => part[0], part => (Commit: part[1], Target: part[2]));
        if (await TreesAsync(host, repo) is not { } trees) return new(host, repo, [], 0, "Không đọc được danh sách thư mục làm việc.");
        // Thư mục .git rỗng hoặc hỏng khiến Git leo lên kho bên ngoài.
        if (!Same(trees[0].Folder, repo) && !Same(trees[0].Folder, repo.TrimEnd('/', '\\') + "/.git")) return null;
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
                if (await PullsAsync(match.Groups[1].Value) is { } list) known = [.. list.Where(pull => pull.Base == trunkName)];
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
            var (fate, note, files, along) = tree is null ? new(Fate.Ready, "", null) : await CheckAsync(host, tree, trees);
            items.Add(new(host, repo, commit, branch, tree?.Folder, why, fate, note, files, along));
        }
        foreach (var tree in loose)
        {
            string? why = (await host.GitAsync(repo, "merge-base", "--is-ancestor", tree.Commit, trunk)).Ok ? "Đã nằm trong " + trunkName : await PullAsync(tree.Commit, null);
            if (why is null) { unmerged++; continue; }
            var (fate, note, files, along) = await CheckAsync(host, tree, trees);
            items.Add(new(host, repo, tree.Commit, null, tree.Folder, why, fate, note, files, along));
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
            trees.Add(new(Value("worktree") ?? "", Value("HEAD") ?? "", Value("branch"), Has("bare"), Has("locked"), Has("prunable")));
        }
        return trees.Count > 0 ? trees : null;
    }

    static string Tidy(string path) => path.Replace('\\', '/').TrimEnd('/') + "/";
    static bool Same(string a, string b) => Tidy(a).Equals(Tidy(b), StringComparison.OrdinalIgnoreCase);

    sealed record Verdict(Fate Fate, string Note, Walk? Files, string Along = "");

    async Task<Verdict> CheckAsync(IGitHost host, Tree tree, IReadOnlyList<Tree> trees)
    {
        static Verdict Keep(string note) => new(Fate.Keep, note, null);
        if (tree == trees[0]) return Keep("Đang mở ở thư mục chính của kho.");
        // Git trên Windows không thấy thư mục tạo từ WSL và ngược lại, nên “không thấy” chưa chắc là đã mất.
        if (tree.Missing || tree.Bare) return Keep("Không thấy thư mục làm việc.");
        if (tree.Locked) return Keep("Thư mục đang được khoá.");
        if (tree.Branch is not null && trees.Count(other => other.Branch == tree.Branch) > 1) return Keep("Nhánh đang mở ở nhiều thư mục.");
        if (trees.Any(other => other != tree && Tidy(other.Folder).StartsWith(Tidy(tree.Folder), StringComparison.OrdinalIgnoreCase))) return Keep("Có thư mục làm việc khác nằm bên trong.");

        // Xem trạng thái là chạy các lệnh lọc đang khai. Do người dùng hay máy khai (như Git LFS) thì tin được, do chính kho khai thì không.
        var filters = await host.GitAsync(tree.Folder, "config", "--show-scope", "--name-only", "-z", "--get-regexp", @"^filter\..*\.(clean|process)$");
        string[][] declared = [.. filters.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Chunk(2)];
        // Mã 1 là không khai gì.
        if (filters.Code is not (0 or 1) || declared.Any(pair => pair.Length < 2)) return Keep("Không đọc được cấu hình của kho. " + filters.Error);
        if (declared.FirstOrDefault(pair => pair[0] is not ("system" or "global" or "command")) is { } foreign) return Keep("Kho tự khai lệnh " + foreign[1] + ". Xem trạng thái là chạy lệnh đó, nên không xem.");

        var place = await host.GitAsync(tree.Folder, "rev-parse", "--absolute-git-dir");
        if (!place.Ok) return Keep("Git không nhận ra thư mục này. " + place.Error);
        if (await host.HasAnyAsync(place.Output.Trim(), Unfinished)) return Keep("Đang có thao tác Git dở dang.");
        // Mỗi mục: một chữ trạng thái, kiểu tệp, mã, số thứ tự, tab, đường dẫn.
        var index = await host.GitAsync(tree.Folder, "ls-files", "-v", "-s", "-z");
        if (!index.Ok) return Keep("Không đọc được danh sách tệp. " + index.Error);
        string[] tracked = index.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (tracked.Any(line => line[0] == 'S' || char.IsLower(line[0]))) return Keep("Có tệp được đánh dấu để Git không báo thay đổi.");
        if (tracked.Any(line => line.AsSpan(2).StartsWith("160000 "))) return Keep("Có kho con (submodule), Git không cho xoá kiểu này.");
        var status = await host.GitAsync(tree.Folder, "status", "--porcelain=v1", "-z", "--no-renames", "--untracked-files=normal", "--ignored=matching");
        if (!status.Ok) return Keep("Không đọc được trạng thái. " + status.Error);
        // Git gặp thư mục không mở được thì chỉ cảnh báo, vẫn trả mã 0 và bỏ qua thư mục đó.
        if (status.Error.Split('\n').FirstOrDefault(line => (line.StartsWith("warning:", StringComparison.Ordinal) || line.StartsWith("error:", StringComparison.Ordinal)) && !line.Contains("will be replaced by")) is { } warning)
            return Keep("Git không đọc hết được thư mục. " + warning);
        string[] entries = status.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (entries.Count(entry => !entry.StartsWith("!! ", StringComparison.Ordinal)) is > 0 and var changed) return Keep("Còn " + changed + " thay đổi chưa commit.");
        if (await host.WalkAsync(tree.Folder) is not { } files) return Keep("Có chỗ trong thư mục không đọc được.");
        if (files.Nested is { } nested) return Keep("Có kho Git khác nằm bên trong: " + nested + ".");

        var projects = tracked.Select(line => ProjectFile.Match(line[(line.IndexOf('\t') + 1)..])).Where(match => match.Success).Select(match => match.Groups[1].Value).ToHashSet();
        string[] ignored = [.. entries.Select(entry => entry[3..])];
        string[] outputs = [.. ignored.Where(path => Output.Match(path) is { Success: true } match && projects.Contains(match.Groups[1].Value))];
        List<string> own = [.. ignored.Except(outputs).Where(path => !Rebuildable.IsMatch(path))];
        string[] tools = [.. ignored.Where(path => path.EndsWith('/') && Rebuildable.IsMatch(path))];
        string along = string.Join(", ", outputs.Concat(tools).Take(4)) + (outputs.Length + tools.Length > 4 ? "…" : "");
        // Mẫu “node_modules/*”, hoặc .venv tự mang .gitignore, làm Git kể từng tệp ngay trong thư mục công cụ thay vì cả thư mục.
        own.AddRange(ignored.Where(path => !path.EndsWith('/') && Rebuildable.IsMatch(path) && Personal(path)));
        // Thư mục kết quả dựng thì soi hết. Thư mục gói cài như node_modules chỉ soi cấp đầu, vì tệp bên trong là của gói.
        // Tên có ký tự đại diện thì Git không hiểu đúng, nên coi là của người dùng.
        own.AddRange(tools.Where(path => path.AsSpan().IndexOfAny("*?[\\") >= 0));
        if (outputs.Length + tools.Length > 0)
        {
            var inside = await host.GitAsync(tree.Folder, ["ls-files", "--others", "--ignored", "--exclude-standard", "-z", "--", .. outputs.Select(path => ":(literal)" + path), .. tools.Except(own).Select(path => ":(glob)" + path + "*")]);
            if (!inside.Ok) return Keep("Không đọc được danh sách tệp. " + inside.Error);
            own.AddRange(inside.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(Personal));
        }
        if (own.Count > 0) return new(Fate.Look, "Có tệp ngoài Git, xoá là mất: " + string.Join(", ", own.Take(4)) + (own.Count > 4 ? " và " + (own.Count - 4) + " mục khác" : "") + ".", files, along);
        if (tree.Branch is null) return new(Fate.Look, "Không nằm trên nhánh nào.", files, along);
        // Thư mục vừa tạo cho việc mới trông y hệt nhánh đã merge: sạch và chưa có commit riêng.
        var log = await host.GitAsync(tree.Folder, "log", "-g", "-1", "--format=%gd", "--date=unix", "HEAD");
        if (Stamp.Match(log.Output) is not { Success: true } stamp) return new(Fate.Look, "Không rõ lần dùng cuối.", files, along);
        var used = DateTimeOffset.FromUnixTimeSeconds(long.Parse(stamp.Groups[1].Value));
        return now() - used < TimeSpan.FromDays(1) ? new(Fate.Look, "Vừa dùng lúc " + used.ToLocalTime().ToString("HH:mm, dd/MM", Vietnamese.Culture) + ".", files, along) : new(Fate.Ready, "", files, along);
    }

    [GeneratedRegex(@"\(was ([0-9a-f]{4,64})\)")]
    private static partial Regex Was { get; }

    /// <summary>Kiểm lại rồi mới xoá. Có gì khác lúc người dùng đánh dấu thì dừng, và luôn nói đúng phần nào đã mất.</summary>
    public async Task<Removal> DeleteAsync(Leftover item)
    {
        const string Again = " Quét lại trước khi xoá.";
        static Removal Kept(string why) => new(false, false, why);
        if (item.Fate == Fate.Keep) return Kept(item.Note);
        if (item.Branch is { } name && await CommitAsync(item, name) != item.Commit) return Kept("Nhánh vừa thay đổi." + Again);
        if (item.Folder is { } folder)
        {
            if (await TreesAsync(item.Host, item.Repo) is not { } trees) return Kept("Không đọc được danh sách thư mục làm việc.");
            var tree = trees.FirstOrDefault(tree => tree.Folder == folder);
            if (tree is null || tree.Commit != item.Commit || tree.Branch != (item.Branch is null ? null : Heads + item.Branch)) return Kept("Thư mục vừa thay đổi." + Again);
            if (await item.Host.InUseAsync(folder)) return Kept("Có chương trình đang dùng thư mục này. Đóng nó rồi thử lại.");
            // So dấu vết sau cùng, sát lúc xoá nhất.
            var (fate, note, files, _) = await CheckAsync(item.Host, tree, trees);
            if (fate == Fate.Keep) return Kept(note);
            if (item.Files is null || files != item.Files || fate != item.Fate || note != item.Note) return Kept("Tệp trong thư mục vừa thay đổi." + Again);
            // Dừng giữa chừng thì hỏng dở, nên cho hẳn nửa giờ.
            var removed = await item.Host.GitAsync(item.Repo, ["worktree", "remove", "--", folder], 1800);
            bool known = !removed.Ok && (await TreesAsync(item.Host, item.Repo))?.Any(tree => tree.Folder == folder) != false;
            // Vẫn đủ số tệp thì Git chỉ từ chối, chưa xoá gì.
            if (known && await item.Host.WalkAsync(folder) is { } left && left.Count >= item.Files.Count) return Kept("Git không xoá thư mục. " + removed.Error);
            if (known || !await item.Host.GoneAsync(folder)) return Kept("Mới xoá được một phần, còn sót tệp ở " + item.Host.Show(folder) + ". " + removed.Error);
        }
        bool gone = item.Folder is not null;
        if (item.Branch is not { } branch) return new(false, gone, null);
        if (await CommitAsync(item, branch) != item.Commit) return new(false, gone, "Nhánh vừa có commit mới nên được giữ lại.");
        var said = await item.Host.GitAsync(item.Repo, "branch", "-D", "--", branch);
        if (!said.Ok) return new(false, gone, "Git không xoá nhánh. " + said.Error);
        // Git cho biết nhánh ở commit nào lúc bị xoá. Khác với commit đã kiểm thì dựng lại ngay.
        if (Was.Match(said.Output) is { Success: true } was && !item.Commit.StartsWith(was.Groups[1].Value, StringComparison.Ordinal))
            return (await item.Host.GitAsync(item.Repo, "branch", "--", branch, was.Groups[1].Value)).Ok ? new(false, gone, "Nhánh vừa có commit mới nên được giữ lại.")
                : new(true, gone, "Nhánh vừa có commit mới " + was.Groups[1].Value + " nhưng đã bị xoá. Dựng lại bằng: git branch " + branch + " " + was.Groups[1].Value);
        return new(true, gone, null);
    }

    /// <exception cref="TimeoutException">Nơi đó không trả lời. Hỏi tiếp thì mỗi câu lại chờ hết hạn.</exception>
    static async Task<GitResult> AskAsync(Leftover item, params string[] arguments)
    {
        var said = await item.Host.GitAsync(item.Repo, arguments);
        return said.Code >= 0 ? said : throw new TimeoutException(item.Host.Name + ": " + said.Error);
    }

    /// <summary>Dựng lại nhánh ở đúng commit cũ. Thư mục làm việc thì không dựng lại.</summary>
    /// <exception cref="TimeoutException">Nơi đó không trả lời.</exception>
    public static async Task RestoreAsync(Leftover item)
    {
        if (item.Branch is { } branch && await AskAsync(item, "branch", "--", branch, item.Commit) is { Ok: false } refused)
            throw new LaunchProblem((await AskAsync(item, "rev-parse", "--verify", "--quiet", Heads + branch)).Ok ? branch + " nay ở commit khác. Bản cũ là " + item.Commit[..10] + "." : "Chưa lấy lại được " + branch + ". " + refused.Error);
    }

    /// <summary>Nhánh lại có trong kho và còn chứa commit cũ. Tên ấy nay dùng cho việc khác thì là chưa.</summary>
    /// <exception cref="TimeoutException">Nơi đó không trả lời.</exception>
    public static async Task<bool> IsBackAsync(Leftover item) => (await AskAsync(item, "merge-base", "--is-ancestor", item.Commit, Heads + item.Branch)).Ok;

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
