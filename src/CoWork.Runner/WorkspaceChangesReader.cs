using System.Diagnostics;
using System.Text;
using CoWork.Contracts;

namespace CoWork.Runner;

/// <summary>
/// The Workspace view's changes (docs/architecture/model/contexts/runners.c4, workspaceView): what changed in a thread's workspace since its
/// branch left its base, for the Changes canvas. It compares the workspace as it is on disk (commits on the branch, edits not committed yet and
/// new files, not what .gitignore ignores) with the merge base of the branch and its base, so the answer is what a pull request of it would show
/// once everything is committed. New files are counted through a copy of the index (intent-to-add), so the workspace's own index, and what the
/// agent has staged, are never touched. Sizes are capped (<see cref="WorkspaceView"/>).
/// </summary>
public static class WorkspaceChangesReader
{
    public static TimeSpan Timeout = TimeSpan.FromSeconds(20);
    /// <summary>The most a git command's output is read; past it the diff is cut (and its files say so).</summary>
    private const int MaxOutputBytes = 4 * 1024 * 1024;

    public static async Task<WorkspaceChanges> Read(string? workspace, string? baseBranch, CancellationToken ct = default)
    {
        if (workspace is null || !Directory.Exists(workspace)) return Nothing("The thread's workspace isn't on this machine yet: it's made when the agent first works in the thread.");
        if ((await Git(workspace, null, ct, "rev-parse", "--show-toplevel")).Code != 0) return Nothing("The workspace isn't a git repository, so there's no branch to compare.");
        var branch = (await Git(workspace, null, ct, "rev-parse", "--abbrev-ref", "HEAD")).Out.Trim();
        var (baseName, baseRef) = await BaseOf(workspace, baseBranch, ct);
        var hasHead = (await Git(workspace, null, ct, "rev-parse", "--verify", "--quiet", "HEAD")).Code == 0;
        string from;
        if (baseRef is not null && hasHead && (await Git(workspace, null, ct, "merge-base", "HEAD", baseRef)) is { Code: 0 } mb) from = mb.Out.Trim();
        else if (hasHead) { from = "HEAD"; baseName = "the last commit"; }
        else { from = EmptyTree; baseName = "nothing yet"; }

        // a copy of the index with every file that isn't ignored marked as intended: new files show as added, and the real index stays as it is
        var index = Path.Combine(Path.GetTempPath(), $"cowork-changes-{Guid.NewGuid():N}.index");
        try
        {
            var real = (await Git(workspace, null, ct, "rev-parse", "--path-format=absolute", "--git-path", "index")).Out.Trim();
            if (File.Exists(real)) File.Copy(real, index);
            await Git(workspace, index, ct, "add", "--all", "--intent-to-add");
            var names = await Git(workspace, index, ct, "diff", "-M", "-z", "--name-status", from);
            var counts = await Git(workspace, index, ct, "diff", "-M", "-z", "--numstat", from);
            var patch = await Git(workspace, index, ct, "diff", "-M", "--no-color", "--no-ext-diff", "--no-textconv", "--unified=3", from);
            if (names.Code != 0) return Nothing($"git couldn't compare the workspace with {baseName}: {names.Err.Trim()}");
            return Build(branch == "HEAD" ? null : branch, baseName, ParseNames(names.Out), ParseCounts(counts.Out), SplitPatch(patch.Out), patch.Cut);
        }
        finally { try { File.Delete(index); } catch { } }
    }

    static WorkspaceChanges Nothing(string why) => new(null, null, [], 0, 0, 0, why);

    /// <summary>git's empty tree: what a branch with no commits yet is compared with.</summary>
    const string EmptyTree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";

    /// <summary>The base the thread's branch started from: the project's branch as the remote has it, else the local one; for a folder's
    /// worktree, the branch its hook protects; else main.</summary>
    static async Task<(string Name, string? Ref)> BaseOf(string ws, string? baseBranch, CancellationToken ct)
    {
        var name = !string.IsNullOrWhiteSpace(baseBranch) ? baseBranch.Trim()
            : (await Git(ws, null, ct, "config", "--get", "cowork.protectedBranch")).Out.Trim() is { Length: > 0 } p ? p : "main";
        foreach (var candidate in new[] { $"refs/remotes/origin/{name}", $"refs/heads/{name}" })
            if ((await Git(ws, null, ct, "rev-parse", "--verify", "--quiet", candidate)).Code == 0) return (name, candidate);
        return (name, null);
    }

    internal static WorkspaceChanges Build(string? branch, string baseName, IReadOnlyList<(string Status, string Path, string? Old)> names,
        IReadOnlyList<(int? Added, int? Removed)> counts, IReadOnlyList<string> patches, bool outputCut)
    {
        var files = new List<WorkspaceFileChange>();
        int added = 0, removed = 0, budget = WorkspaceView.MaxTotalPatchBytes;
        for (var i = 0; i < names.Count; i++)
        {
            var (status, path, old) = names[i];
            var (a, r) = i < counts.Count ? counts[i] : (0, 0);
            var binary = a is null;
            added += a ?? 0; removed += r ?? 0;
            if (files.Count >= WorkspaceView.MaxFiles) continue;
            var hunks = binary || i >= patches.Count ? null : Hunks(patches[i]);
            var cut = outputCut && i >= patches.Count - 1;
            if (hunks is not null && Encoding.UTF8.GetByteCount(hunks) is var size && size > WorkspaceView.MaxPatchBytes)
            {
                hunks = CutAt(hunks, WorkspaceView.MaxPatchBytes); cut = true;
            }
            if (hunks is not null && budget - Encoding.UTF8.GetByteCount(hunks) < 0) { hunks = null; cut = true; }
            if (hunks is not null) budget -= Encoding.UTF8.GetByteCount(hunks);
            files.Add(new WorkspaceFileChange(path, status, a ?? 0, r ?? 0, old, binary, hunks, cut));
        }
        return new WorkspaceChanges(branch, baseName, files.ToArray(), added, removed, Math.Max(0, names.Count - files.Count));
    }

    /// <summary><c>--name-status -z</c>: a status letter (R and C with a score) then the path, or the old and new paths for a rename.</summary>
    internal static List<(string Status, string Path, string? Old)> ParseNames(string z)
    {
        var parts = z.Split('\0');
        var list = new List<(string, string, string?)>();
        for (var i = 0; i + 1 < parts.Length; i++)
        {
            var code = parts[i];
            if (code.Length == 0) continue;
            if (code[0] is 'R' or 'C' && i + 2 < parts.Length) { list.Add((code[0] == 'R' ? "renamed" : "added", parts[i + 2], parts[i + 1])); i += 2; }
            else { list.Add((code[0] switch { 'A' => "added", 'D' => "deleted", _ => "modified" }, parts[i + 1], null)); i += 1; }
        }
        return list;
    }

    /// <summary><c>--numstat -z</c>: "added TAB removed TAB path NUL", or for a rename "added TAB removed TAB NUL old NUL new NUL"; "-" for a binary file.</summary>
    internal static List<(int? Added, int? Removed)> ParseCounts(string z)
    {
        var parts = z.Split('\0');
        var list = new List<(int?, int?)>();
        for (var i = 0; i < parts.Length; i++)
        {
            var f = parts[i].Split('\t');
            if (f.Length < 3) continue;
            list.Add((int.TryParse(f[0], out var a) ? a : null, int.TryParse(f[1], out var r) ? r : null));
            if (f[2].Length == 0) i += 2;          // a rename: its two paths follow
        }
        return list;
    }

    /// <summary>The patch, one piece per file, in the order git lists them.</summary>
    internal static List<string> SplitPatch(string patch)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        foreach (var line in patch.Split('\n'))
        {
            if (line.StartsWith("diff --git ", StringComparison.Ordinal) && sb.Length > 0) { list.Add(sb.ToString()); sb.Clear(); }
            sb.Append(line).Append('\n');
        }
        if (sb.ToString().Trim().Length > 0) list.Add(sb.ToString());
        return list;
    }

    /// <summary>A file's hunks: from its first "@@" line on (the header lines before it say what the status already says).</summary>
    static string? Hunks(string piece)
    {
        var at = piece.StartsWith("@@", StringComparison.Ordinal) ? 0 : piece.IndexOf("\n@@", StringComparison.Ordinal) is var i and >= 0 ? i + 1 : -1;
        return at < 0 ? null : piece[at..].TrimEnd('\n');
    }

    /// <summary>The first whole lines of <paramref name="s"/> that fit in <paramref name="bytes"/>.</summary>
    static string CutAt(string s, int bytes)
    {
        var sb = new StringBuilder();
        var used = 0;
        foreach (var line in s.Split('\n'))
        {
            var n = Encoding.UTF8.GetByteCount(line) + 1;
            if (used + n > bytes) break;
            sb.Append(line).Append('\n'); used += n;
        }
        return sb.ToString().TrimEnd('\n');
    }

    sealed record Result(int Code, string Out, string Err, bool Cut);

    static async Task<Result> Git(string cwd, string? index, CancellationToken ct, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = cwd };
        foreach (var a in new[] { "-c", "core.quotePath=false", "-c", "core.fsmonitor=false" }.Concat(args)) psi.ArgumentList.Add(a);
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";          // reading never takes the workspace's index lock from the agent
        if (index is not null) psi.Environment["GIT_INDEX_FILE"] = index;
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start git.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Timeout);
        var err = p.StandardError.ReadToEndAsync(cts.Token);
        var (output, cut) = await ReadAtMost(p.StandardOutput, MaxOutputBytes, cts.Token);
        try
        {
            if (cut) try { p.Kill(entireProcessTree: true); } catch { }
            await p.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException) { try { p.Kill(entireProcessTree: true); } catch { } throw new TimeoutException(Workspaces.TookTooLong(args[0], Timeout)); }
        return new(cut ? 0 : p.ExitCode, output, await err, cut);
    }

    static async Task<(string, bool)> ReadAtMost(StreamReader r, int max, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var buf = new char[16 * 1024];
        int n;
        while ((n = await r.ReadAsync(buf, ct)) > 0)
        {
            sb.Append(buf, 0, n);
            if (sb.Length > max) return (sb.ToString(0, max), true);
        }
        return (sb.ToString(), false);
    }
}
