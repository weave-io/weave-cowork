using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace CoWork.Contracts;

/// <summary>Which version of CoWork a build is (Hosting): the commit it was built from and that commit's date, stamped at build time
/// (src/Directory.Build.targets). A version is named by the date and the short commit, "14 Dec 2026 · 4f2c9e1"; there are no numbered
/// releases. A build that knew neither has neither.</summary>
public sealed partial record BuildVersion(string? Commit, DateTimeOffset? Date)
{
    /// <summary>The first 7 characters of the commit, as people read it.</summary>
    public string? ShortCommit => Commit is { Length: > 7 } c ? c[..7] : Commit;

    /// <summary>The version an assembly was built as.</summary>
    public static BuildVersion Of(Assembly assembly) => From(
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>().GroupBy(a => a.Key).ToDictionary(g => g.Key, g => g.Last().Value),
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>From the build's metadata (<c>CoWorkCommit</c>, <c>CoWorkCommitDate</c>); without a commit there, from the commit the SDK
    /// puts after the "+" of the informational version ("1.0.0+4f2c9e1…"). Anything that isn't a commit id is ignored.</summary>
    public static BuildVersion From(IReadOnlyDictionary<string, string?> metadata, string? informationalVersion)
    {
        var commit = metadata.GetValueOrDefault("CoWorkCommit");
        if (!IsCommit(commit)) commit = informationalVersion?.Split('+', 2) is [_, var after] ? after : null;
        DateTimeOffset? date = DateTimeOffset.TryParse(metadata.GetValueOrDefault("CoWorkCommitDate"), CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var d) ? d : null;
        return IsCommit(commit) ? new(commit!.ToLowerInvariant(), date) : new(null, null);
    }

    static bool IsCommit(string? s) => s is not null && CommitId().IsMatch(s);

    [GeneratedRegex("^[0-9a-fA-F]{7,64}$")]
    private static partial Regex CommitId();
}
