using System.Diagnostics;
using System.Globalization;
using CoWork.Contracts;

namespace CoWork.Runner;

/// <summary>
/// The OCI runtime a pool runs its containers on (access on demand, decision 9: the pool picks its runtime; the podman pool defaults to
/// gVisor). gVisor's <c>runsc</c> puts a kernel in user space between the agent and the machine's kernel; <c>crun</c> or <c>runc</c> share the
/// machine's kernel, as rootless containers do.
///
/// Under rootless podman runsc can't make cgroups of its own, so it runs with <c>--ignore-cgroups</c> and the pool puts each sandbox in a
/// systemd user scope that holds its limits (memory, no swap, tasks, CPU). runsc also gets <c>--network=none</c> (a loopback only, which the
/// runner inside listens on) and <c>--host-uds=open</c> (so the sandbox may connect to the two sockets mounted at /run/cowork, and nothing else
/// of the machine's is mounted).
/// </summary>
/// <param name="Name">What the pool tells the server it runs on: runsc, crun, or the name or file the admin chose.</param>
/// <param name="Path">What podman's <c>--runtime</c> gets: runsc's own path (podman only looks for it in /usr/bin and the like), or the name.</param>
public sealed record SandboxRuntime(string Name, string Path, bool IsGVisor)
{
    public const string GVisor = "runsc";

    /// <summary>Tasks a gVisor sandbox's own processes (its kernel, file proxy, systrap stubs) take beyond the container's pids limit.</summary>
    public const int GVisorTasks = 256;

    /// <summary>Where runsc is looked for besides PATH: a service manager's PATH often leaves out the user's own bin folder.</summary>
    public static IEnumerable<string> Folders()
    {
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)) yield return d;
        yield return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin");
        yield return "/usr/local/bin";
        yield return "/usr/bin";
        yield return "/usr/sbin";
    }

    /// <summary>The first executable file called <paramref name="name"/> in <paramref name="folders"/>.</summary>
    public static string? Find(string name, IEnumerable<string> folders) =>
        folders.Select(d => System.IO.Path.Combine(d, name)).FirstOrDefault(IsExecutable);

    /// <summary>The runtime the admin chose (<c>--runtime</c>, or the pool's saved choice), or gVisor when nobody chose. gVisor that isn't
    /// installed is refused with how to install it: the pool never falls back to the shared kernel on its own.</summary>
    /// <exception cref="SandboxRuntimeMissing">runsc, or the file chosen, isn't there.</exception>
    public static SandboxRuntime Choose(string? chosen, IEnumerable<string> folders)
    {
        var choice = string.IsNullOrWhiteSpace(chosen) ? GVisor : chosen.Trim();
        if (choice.Contains('/'))
        {
            if (!IsExecutable(choice)) throw new SandboxRuntimeMissing($"The pool's runtime {choice} isn't an executable file on this machine.");
            var file = System.IO.Path.GetFileName(choice);
            return new SandboxRuntime(file, choice, file == GVisor);
        }
        if (choice != GVisor) return new SandboxRuntime(choice, choice, false);         // crun, runc, kata…: podman knows them by name
        var runsc = Find(GVisor, folders) ?? throw new SandboxRuntimeMissing(NoGVisor(folders, explicitly: !string.IsNullOrWhiteSpace(chosen)));
        return new SandboxRuntime(GVisor, runsc, true);
    }

    static string NoGVisor(IEnumerable<string> folders, bool explicitly) =>
        $"""
        The pool runs sandboxes under gVisor (runsc){(explicitly ? "" : " unless you choose another runtime")}, and runsc isn't installed on this machine (looked in {string.Join(", ", folders.Distinct())}).
        Install it, then start the pool again:
          deploy/sandbox/fetch-gvisor.sh ~/.local/bin      (from CoWork's repository: gVisor's release, checked against its SHA-512)
          or see https://gvisor.dev/docs/user_guide/install/
        To run sandboxes on the machine's shared kernel instead (less isolated), say so: --runtime crun
        """;

    /// <summary>What every <c>podman run</c> of the pool says about the runtime.</summary>
    public string[] PodmanArgs() => IsGVisor
        ? new[] { "--runtime", Path, "--runtime-flag", "ignore-cgroups", "--runtime-flag", "network=none", "--runtime-flag", "host-uds=open" }
        : new[] { "--runtime", Path };

    /// <summary>The command a sandbox's container starts under, before <c>podman</c>: for gVisor, a systemd user scope with the sandbox's
    /// limits (conmon stays in it, see <see cref="SandboxArgs"/>); nothing for a runtime that makes its own cgroups.</summary>
    public string[] Scope(SandboxLimits limits, int pidsLimit, string container, string systemdRun = "systemd-run")
    {
        if (!IsGVisor) return Array.Empty<string>();
        var scope = new List<string> { systemdRun, "--user", "--scope", "--quiet", "--collect", "--description", $"Weave CoWork sandbox {container}",
            "-p", $"MemoryMax={limits.MemoryMb}M", "-p", "MemorySwapMax=0", "-p", $"TasksMax={pidsLimit + GVisorTasks}" };
        if (limits.Cpus is { } cpus) scope.AddRange(new[] { "-p", $"CPUQuota={Math.Round(cpus * 100).ToString(CultureInfo.InvariantCulture)}%" });
        scope.Add("--");
        return scope.ToArray();
    }

    /// <summary>What a sandbox's <c>podman run</c> says about the runtime: for gVisor conmon stays in the scope, so the scope holds the sandbox.</summary>
    public string[] SandboxArgs() => IsGVisor ? PodmanArgs().Append("--cgroups=no-conmon").ToArray() : PodmanArgs();

    /// <summary>Why this machine can't run sandboxes on this runtime, or null if it can: runsc must run, and systemd must make user scopes
    /// (they hold a gVisor sandbox's limits).</summary>
    public async Task<string?> Problem(string systemdRun = "systemd-run")
    {
        if (!IsGVisor) return null;
        var (code, _, err) = await Run(Path, "--version");
        if (code != 0) return $"{Path} --version failed ({err.Trim()}): gVisor isn't usable here. Install it again (deploy/sandbox/fetch-gvisor.sh).";
        (code, _, err) = await Run(systemdRun, "--user", "--scope", "--quiet", "--collect", "--", "true");
        if (code != 0)
            return $"""
                The pool holds each gVisor sandbox's memory and task limits in a systemd user scope, and `systemd-run --user --scope` doesn't work here ({err.Trim()}).
                Run the pool as a user with a systemd user session (loginctl enable-linger <user>), or choose another runtime: --runtime crun
                """;
        return null;
    }

    static bool IsExecutable(string path)
    {
        if (!File.Exists(path)) return false;
        if (OperatingSystem.IsWindows()) return true;
        return (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
    }

    static async Task<(int Code, string Out, string Err)> Run(string exe, params string[] args)
    {
        var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await p.WaitForExitAsync(cts.Token);
            return (p.ExitCode, await o, await e);
        }
        catch (Exception x) { return (-1, "", x.Message); }
    }
}

/// <summary>The pool's runtime isn't on this machine: the message says what's missing and how to install it.</summary>
public sealed class SandboxRuntimeMissing(string message) : Exception(message);
