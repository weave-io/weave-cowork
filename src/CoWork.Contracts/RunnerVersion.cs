using System.Globalization;
using System.Text.RegularExpressions;

namespace CoWork.Contracts;

/// <summary>What a runner says about its build as it connects (Hosting's version, ideas/version-and-updates, decision 7): the commit it was built
/// from, that commit's date, and which <see cref="WorkspaceView"/> it answers. A personal agent's runner sends it in the
/// <see cref="Header"/> header of its runner hub connection; a pool (a runner in pool mode) sends it in <see cref="PoolHello.Version"/>. Both are
/// optional: a runner or a pool from before sends none, and the server reads that as "doesn't say its version".</summary>
/// <param name="WorkspaceViewVersion">The <see cref="WorkspaceView.Version"/> the runner answers, so the server needn't guess what an older
/// runner can't do. A pool says none: its sandboxes' runners answer the workspace view, not the pool.</param>
public sealed partial record RunnerVersion(string? Commit, DateTimeOffset? Date, int? WorkspaceViewVersion = null)
{
    /// <summary>The runner hub header, e.g. <c>commit=4f2c9e1…; date=2026-12-14T18:41:05Z; workspace-view=3</c>. Parts it doesn't know are ignored,
    /// so either side can add one.</summary>
    public const string Header = "X-Cowork-Version";

    /// <summary>A personal agent's runner: its build and the workspace view this build answers.</summary>
    public static RunnerVersion OfRunner(BuildVersion build) => new(build.Commit, build.Date, WorkspaceView.Version);

    /// <summary>A pool: its build only.</summary>
    public static RunnerVersion OfPool(BuildVersion build) => new(build.Commit, build.Date);

    /// <summary>Whether it names a commit; a build that knew none says nothing worth sending.</summary>
    public bool SaysACommit => IsCommit(Commit);

    public string ToHeader()
    {
        var parts = new List<string>();
        if (Commit is not null) parts.Add($"commit={Commit}");
        if (Date is { } d) parts.Add($"date={d.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}");
        if (WorkspaceViewVersion is { } w) parts.Add($"workspace-view={w.ToString(CultureInfo.InvariantCulture)}");
        return string.Join("; ", parts);
    }

    /// <summary>Reads the header. Null when it's missing or names no commit (anything that isn't a commit id counts as none); a date or a
    /// workspace view it can't read is left out.</summary>
    public static RunnerVersion? FromHeader(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 512) return null;
        var parts = value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split('=', 2, StringSplitOptions.TrimEntries)).Where(p => p.Length == 2)
            .GroupBy(p => p[0], StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last()[1], StringComparer.OrdinalIgnoreCase);
        return Checked(new RunnerVersion(parts.GetValueOrDefault("commit"),
            DateTimeOffset.TryParse(parts.GetValueOrDefault("date"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : null,
            int.TryParse(parts.GetValueOrDefault("workspace-view"), NumberStyles.None, CultureInfo.InvariantCulture, out var w) ? w : null));
    }

    /// <summary>What the server keeps of what a runner or a pool said: null unless it names a commit (lower case); a workspace view past any
    /// sensible number is left out.</summary>
    public static RunnerVersion? Checked(RunnerVersion? said) =>
        said is { } v && IsCommit(v.Commit) ? new(v.Commit!.ToLowerInvariant(), v.Date, v.WorkspaceViewVersion is >= 0 and < 10_000 ? v.WorkspaceViewVersion : null) : null;

    static bool IsCommit(string? s) => s is not null && CommitId().IsMatch(s);

    [GeneratedRegex("^[0-9a-fA-F]{7,64}$")]
    private static partial Regex CommitId();
}
