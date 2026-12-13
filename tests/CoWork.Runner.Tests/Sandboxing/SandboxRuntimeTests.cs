using CoWork.Contracts;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Sandboxing;

/// <summary>
/// The runtime a pool's sandboxes run on (access on demand, decision 9): gVisor's runsc unless the pool's admin chose another, and never a
/// quiet fallback to the machine's shared kernel when runsc isn't there. Under rootless podman runsc can't make cgroups, so a gVisor sandbox's
/// limits are held by a systemd user scope around it.
/// </summary>
public class SandboxRuntimeTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), $"cw-rt-{Guid.NewGuid():N}");

    string[] AMachineWithRunscIn(string folder)
    {
        var bin = Path.Combine(_dir, folder);
        AnExecutable(Path.Combine(bin, "runsc"), "echo 'runsc version release-20261207.4'");
        return new[] { bin };
    }

    string[] AMachineWithoutRunsc()
    {
        var bin = Path.Combine(_dir, "bin");
        Directory.CreateDirectory(bin);
        return new[] { bin };
    }

    static SandboxRuntime GVisorAt(string path) => new("runsc", path, true);
    static SandboxRuntime Crun() => new("crun", "crun", false);
    static SandboxLimits OneAndAHalfGigabytes(double? cpus = null) => new(1500, cpus);

    string AnExecutable(string path, string body)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"#!/bin/sh\n{body}\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    // ---- choosing it ----

    [Fact]
    public void Choose_WhenNobodyChose_IsGVisorsRunscWhereItIsInstalled()
    {
        var folders = AMachineWithRunscIn("local-bin");

        var runtime = Choose(null, folders);

        Assert.Equal(new SandboxRuntime("runsc", Path.Combine(folders[0], "runsc"), true), runtime);
    }

    [Fact]
    public void Choose_WhenNobodyChoseAndRunscIsNotInstalled_RefusesSayingHowToInstallIt()
    {
        var folders = AMachineWithoutRunsc();

        var refusal = Assert.Throws<SandboxRuntimeMissing>(() => Choose(null, folders));

        Assert.Contains("deploy/sandbox/fetch-gvisor.sh", refusal.Message);
    }

    [Fact]
    public void Choose_WhenNobodyChoseAndRunscIsNotInstalled_SaysHowToChooseTheSharedKernelOnPurpose()
    {
        var folders = AMachineWithoutRunsc();

        var refusal = Assert.Throws<SandboxRuntimeMissing>(() => Choose(null, folders));

        Assert.Contains("--runtime crun", refusal.Message);
    }

    [Fact]
    public void Choose_RunscWhenItIsNotInstalled_Refuses()
    {
        var folders = AMachineWithoutRunsc();

        Assert.Throws<SandboxRuntimeMissing>(() => Choose("runsc", folders));
    }

    [Fact]
    public void Choose_Crun_IsCrunByNameWithoutNeedingRunsc()
    {
        var folders = AMachineWithoutRunsc();

        var runtime = Choose("crun", folders);

        Assert.Equal(new SandboxRuntime("crun", "crun", false), runtime);
    }

    [Fact]
    public void Choose_APathToRunsc_IsGVisorFromThatPath()
    {
        var runsc = Path.Combine(AMachineWithRunscIn("opt-gvisor")[0], "runsc");

        var runtime = Choose(runsc, AMachineWithoutRunsc());

        Assert.Equal(new SandboxRuntime("runsc", runsc, true), runtime);
    }

    [Fact]
    public void Choose_APathWithNothingThere_Refuses()
    {
        var missing = Path.Combine(_dir, "nowhere", "runsc");

        Assert.Throws<SandboxRuntimeMissing>(() => Choose(missing, AMachineWithoutRunsc()));
    }

    static SandboxRuntime Choose(string? chosen, string[] folders) => SandboxRuntime.Choose(chosen, folders);

    // ---- what podman is told ----

    [Fact]
    public void PodmanArgs_UnderGVisor_RunRunscWithoutCgroupsWithOnlyALoopbackAndOpenToTheMountedSockets()
    {
        var args = GVisorAt("/home/alex/.local/bin/runsc").PodmanArgs();

        Assert.Equal(new[] { "--runtime", "/home/alex/.local/bin/runsc", "--runtime-flag", "ignore-cgroups", "--runtime-flag", "network=none", "--runtime-flag", "host-uds=open" }, args);
    }

    [Fact]
    public void PodmanArgs_OnCrun_OnlyNameTheRuntime()
    {
        var args = Crun().PodmanArgs();

        Assert.Equal(new[] { "--runtime", "crun" }, args);
    }

    [Fact]
    public void SandboxArgs_UnderGVisor_KeepConmonInTheSandboxsScope()
    {
        var args = GVisorAt("/usr/local/bin/runsc").SandboxArgs();

        Assert.Contains("--cgroups=no-conmon", args);
    }

    [Fact]
    public void SandboxArgs_OnCrun_LeaveConmonWherePodmanPutsIt()
    {
        var args = Crun().SandboxArgs();

        Assert.DoesNotContain("--cgroups=no-conmon", args);
    }

    // ---- the scope that holds a gVisor sandbox's limits ----

    [Fact]
    public void Scope_UnderGVisor_IsASystemdUserScopeThatCleansUpAfterItself()
    {
        var scope = GVisorAt("/usr/local/bin/runsc").Scope(OneAndAHalfGigabytes(), 512, "cowork-ab12cd34-p1-sb-7");

        Assert.Equal(new[] { "systemd-run", "--user", "--scope", "--quiet", "--collect" }, scope[..5]);
    }

    [Fact]
    public void Scope_UnderGVisor_HoldsTheSandboxsMemoryWithNoSwap()
    {
        var scope = GVisorAt("/usr/local/bin/runsc").Scope(OneAndAHalfGigabytes(), 512, "cowork-ab12cd34-p1-sb-7");

        Assert.Subset(scope.ToHashSet(), new HashSet<string> { "MemoryMax=1500M", "MemorySwapMax=0" });
    }

    [Fact]
    public void Scope_UnderGVisor_LeavesRoomForGVisorsOwnTasksAboveThePidsLimit()
    {
        var scope = GVisorAt("/usr/local/bin/runsc").Scope(OneAndAHalfGigabytes(), 512, "cowork-ab12cd34-p1-sb-7");

        Assert.Contains("TasksMax=768", scope);
    }

    [Fact]
    public void Scope_UnderGVisorWithACpuLimit_HoldsItAsAQuota()
    {
        var scope = GVisorAt("/usr/local/bin/runsc").Scope(OneAndAHalfGigabytes(cpus: 1.5), 512, "cowork-ab12cd34-p1-sb-7");

        Assert.Contains("CPUQuota=150%", scope);
    }

    [Fact]
    public void Scope_UnderGVisor_EndsWhereThePodmanCommandBegins()
    {
        var scope = GVisorAt("/usr/local/bin/runsc").Scope(OneAndAHalfGigabytes(), 512, "cowork-ab12cd34-p1-sb-7");

        Assert.Equal("--", scope[^1]);
    }

    [Fact]
    public void Scope_OnCrun_IsNothingBecauseCrunMakesItsOwnCgroups()
    {
        var scope = Crun().Scope(OneAndAHalfGigabytes(), 512, "cowork-ab12cd34-p1-sb-7");

        Assert.Empty(scope);
    }

    // ---- whether this machine can run it ----

    [UnixFact]
    public async Task Problem_UnderGVisorWhenSystemdCantMakeUserScopes_SaysSoAndHowToChooseAnotherRuntime()
    {
        var runsc = Path.Combine(AMachineWithRunscIn("bin")[0], "runsc");
        var systemdRun = AnExecutable(Path.Combine(_dir, "systemd-run"), "echo 'Failed to connect to bus: No medium found' >&2; exit 1");

        var problem = await GVisorAt(runsc).Problem(systemdRun);

        Assert.Contains("--runtime crun", problem);
    }

    [UnixFact]
    public async Task Problem_UnderGVisorWhenRunscRunsAndSystemdMakesScopes_IsNone()
    {
        var runsc = Path.Combine(AMachineWithRunscIn("bin")[0], "runsc");
        var systemdRun = AnExecutable(Path.Combine(_dir, "systemd-run"), "exit 0");

        var problem = await GVisorAt(runsc).Problem(systemdRun);

        Assert.Null(problem);
    }

    [UnixFact]
    public async Task Problem_UnderGVisorWhenRunscDoesNotRun_SaysToInstallItAgain()
    {
        var runsc = AnExecutable(Path.Combine(_dir, "broken", "runsc"), "echo 'sidecar gvisor_sentry not usable' >&2; exit 1");
        var systemdRun = AnExecutable(Path.Combine(_dir, "systemd-run"), "exit 0");

        var problem = await GVisorAt(runsc).Problem(systemdRun);

        Assert.Contains("fetch-gvisor.sh", problem);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }
}
