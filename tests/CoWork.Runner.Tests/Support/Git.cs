using System.Diagnostics;

namespace CoWork.Runner.Tests.Support;

/// <summary>Real git, as Alex.</summary>
public static class Git
{
    /// <summary>Runs git and returns what it printed; throws if it failed.</summary>
    public static string Run(string cwd, params string[] args)
    {
        var (code, output, error) = Start(cwd, args, asAlex: true);
        if (code != 0) throw new InvalidOperationException($"git {string.Join(' ', args)}: {error}");
        return output.Trim() + error.Trim();
    }

    /// <summary>Runs git that may fail: its exit code and what it said on stderr.</summary>
    public static (int Code, string Err) Try(string cwd, params string[] args)
    {
        var (code, _, error) = Start(cwd, args, asAlex: false);
        return (code, error);
    }

    /// <summary>Commits everything staged as the agent (the reviewer), the way a harness would.</summary>
    public static void CommitAsTheAgent(string cwd, string message) =>
        Run(cwd, "-c", "user.name=reviewer", "-c", "user.email=reviewer@lumen.example", "commit", "-q", "-m", message);

    public static string CurrentBranch(string cwd) => Run(cwd, "rev-parse", "--abbrev-ref", "HEAD");

    /// <summary>The subject of the last commit on a branch of a bare repository.</summary>
    public static string LastCommitOn(string bare, string branch) =>
        Run(Path.GetDirectoryName(bare)!, "--git-dir", bare, "log", "-1", "--format=%s", branch);

    static (int Code, string Output, string Error) Start(string cwd, string[] args, bool asAlex)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (asAlex)
            foreach (var (k, v) in new[] { ("GIT_AUTHOR_NAME", "Alex"), ("GIT_AUTHOR_EMAIL", "alex@lumen.example"), ("GIT_COMMITTER_NAME", "Alex"), ("GIT_COMMITTER_EMAIL", "alex@lumen.example") })
                psi.Environment[k] = v;
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEnd(); var e = p.StandardError.ReadToEnd(); p.WaitForExit();
        return (p.ExitCode, o, e);
    }
}
