using System.Diagnostics;

namespace CoWork.Runner;

/// <summary>
/// Inside a sandbox (access on demand: the git proxy): plain git to a host one of the company's connections serves goes through CoWork, so the
/// harness runs <c>git clone https://github.com/lumen-labs/checkout-app</c> as usual and holds no credential. git rewrites the address to
/// <c>http://127.0.0.1:3129/git/github.com/lumen-labs/checkout-app</c>: the loopback port onto server.sock, where the pool host adds the
/// thread token, and the server's git proxy checks the task's access and adds a short-lived credential. The hosts come from the pool
/// (<c>COWORK_GIT_HOSTS</c>, from the sandbox spec); the setting goes into the sandbox's own global git config, in the thread's home.
/// </summary>
public static class GitThroughCoWork
{
    /// <summary>The git settings, as key and value: <c>url.&lt;proxy&gt;.insteadOf</c> for each host.</summary>
    public static IReadOnlyList<(string Key, string Value)> Settings(string server, IEnumerable<string> hosts) =>
        hosts.Select(h => h.Trim().Trim('/').ToLowerInvariant()).Where(h => h.Length > 0 && !h.Contains('/') && !h.Contains(' ')).Distinct()
            .Select(h => ($"url.{server.TrimEnd('/')}/git/{h}/.insteadOf", $"https://{h}/")).ToList();

    /// <summary>Who commits in the sandbox, unless the agent says otherwise: the agent, as CoWork's (the person who asked is named as
    /// co-author in each commit's message).</summary>
    public static IReadOnlyList<(string Key, string Value)> Identity(string handle) =>
        [("user.name", $"{handle} (CoWork)"), ("user.email", $"{handle}@agents.cowork.invalid")];

    /// <summary>Writes the settings with <c>git config --global</c>. Returns the hosts it set up, or why it couldn't.</summary>
    public static async Task<string> Apply(string server, string hostList, string handle)
    {
        var settings = Settings(server, hostList.Split(',', StringSplitOptions.RemoveEmptyEntries));
        if (settings.Count == 0) return "no repository hosts";
        foreach (var (key, value) in settings.Concat(Identity(handle)))
        {
            var psi = new ProcessStartInfo("git") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
            foreach (var a in new[] { "config", "--global", "--replace-all", key, value }) psi.ArgumentList.Add(a);
            try
            {
                using var p = Process.Start(psi)!;
                var err = await p.StandardError.ReadToEndAsync();
                await p.WaitForExitAsync();
                if (p.ExitCode != 0) return $"git config failed: {err.Trim()}";
            }
            catch (Exception e) { return $"git isn't usable here ({e.Message})"; }
        }
        return "git to " + string.Join(", ", settings.Select(s => s.Value)) + " goes through CoWork's git proxy";
    }
}
