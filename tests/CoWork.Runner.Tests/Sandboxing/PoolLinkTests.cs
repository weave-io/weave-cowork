using System.Threading.Channels;
using CoWork.Contracts;
using CoWork.Runner.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Runner.Tests.Sandboxing;

/// <summary>
/// The pool talking to a stand-in server over the real pool protocol, with a stand-in podman: a script that keeps containers and volumes as files
/// and, like podman, refuses a second container with a name already in use, and a stand-in systemd-run that writes down the scope it was asked
/// for and runs the command in it. Real podman, gVisor and systemd are checked by the live check (phase9).
/// </summary>
public class PoolLinkTests : IAsyncDisposable
{
    // short: the sandbox's unix sockets live under it, and a socket path has a length limit
    readonly string _dir = Path.Combine(Path.GetTempPath(), $"cwp-{Guid.NewGuid():N}"[..12]);
    readonly Heard _heard = new();
    WebApplication? _server;
    PoolLink? _pool;
    PoolHello? _hello;

    string Runsc => Path.Combine(_dir, "bin", "runsc");
    SandboxRuntime GVisor() => new("runsc", Runsc, true);
    static SandboxRuntime Crun() => new("crun", "crun", false);
    string ContainerArgsOf(PoolLink pool, string sandboxId) => File.ReadAllLines(Path.Combine(_dir, "podman", "containers", PoolLink.ContainerName(pool.Key, sandboxId))).Single(l => l.StartsWith("args="));
    string ScopesAskedFor() => File.Exists(Path.Combine(_dir, "scopes.log")) ? File.ReadAllText(Path.Combine(_dir, "scopes.log")) : "";

    [Fact]
    public async Task Create_ASandbox_ReportsItRunning()
    {
        await APoolConnectedToTheServer();

        await Send(new CreateSandbox(ASpec("sb-7", token: "first-token")));

        Assert.Equal(SandboxStates.Running, (await _heard.NextReport()).State);
    }

    [Fact]
    public async Task Create_ASandbox_StartsItsContainerWithoutTheThreadToken()
    {
        var pool = await APoolConnectedToTheServer();

        await Send(new CreateSandbox(ASpec("sb-7", token: "first-token")));
        await _heard.NextReport();

        Assert.DoesNotContain("first-token", File.ReadAllText(Path.Combine(_dir, "podman", "containers", PoolLink.ContainerName(pool.Key, "sb-7"))));
    }

    [Fact]
    public async Task Create_SentTwiceForTheSameSandbox_LeavesOneContainer()
    {
        var pool = await APoolConnectedToTheServer();
        await Send(new CreateSandbox(ASpec("sb-7", token: "first-token")));
        await _heard.NextReport();

        await Send(new CreateSandbox(ASpec("sb-7", token: "second-token")));
        var second = await _heard.NextReport();

        Assert.Equal(SandboxStates.Running, second.State);
        var container = Assert.Single(Directory.GetFiles(Path.Combine(_dir, "podman", "containers")));
        Assert.Equal(PoolLink.ContainerName(pool.Key, "sb-7"), Path.GetFileName(container));
    }

    [Fact]
    public async Task Create_SentTwiceForTheSameSandbox_AddsTheLatestTokenToWhatTheSandboxSendsTheServer()
    {
        var pool = await APoolConnectedToTheServer();
        await Send(new CreateSandbox(ASpec("sb-7", token: "first-token")));
        await _heard.NextReport();
        await Send(new CreateSandbox(ASpec("sb-7", token: "second-token")));
        await _heard.NextReport();
        using var sandbox = InsideTheSandbox.AClient(TheServerSocketOf(pool, "sb-7"));

        var token = await sandbox.GetStringAsync("/who");

        Assert.Equal("Bearer second-token", token);
    }

    [Fact]
    public async Task Resume_WhenTheSandboxsWorkspaceIsGone_ReportsRunningSayingItsWorkspaceWasGone()
    {
        await APoolConnectedToTheServer();

        await Send("ResumeSandbox", new ResumeSandbox(ASpec("sb-8", token: "a-token")));
        var report = await _heard.NextReport();

        Assert.Equal((SandboxStates.Running, SandboxReasons.WorkspaceGone), (report.State, report.Reason));
    }

    [Fact]
    public async Task Resume_WithTheSandboxsWorkspaceStillThere_ReportsRunningWithNoReason()
    {
        await APoolConnectedToTheServer();
        await Send(new CreateSandbox(ASpec("sb-9", token: "first-token")));
        await _heard.NextReport();

        await Send("ResumeSandbox", new ResumeSandbox(ASpec("sb-9", token: "second-token")));
        var report = await _heard.NextReport();

        Assert.Equal((SandboxStates.Running, (string?)null), (report.State, report.Reason));
    }

    // ---- where the sandboxes' sockets go ----

    [Fact]
    public async Task Create_WithTheDataFolderOnALongPath_ReportsItRunning()
    {
        await APoolConnectedToTheServer(dataRoot: ALongDataFolder(), runtimeDir: ARuntimeFolder());

        await Send(new CreateSandbox(ASpec("sb-7", token: "first-token")));
        var report = await _heard.NextReport();

        Assert.Equal((SandboxStates.Running, (string?)null), (report.State, report.Reason));
    }

    [Fact]
    public async Task Create_WithARuntimeFolder_MountsTheSandboxsSocketsFromIt()
    {
        var pool = await APoolConnectedToTheServer(runtimeDir: ARuntimeFolder());

        await Send(new CreateSandbox(ASpec("sb-7", token: "first-token")));
        await _heard.NextReport();

        Assert.Contains($"-v {Path.Combine(ARuntimeFolder(), "cowork-runner", pool.Key, "sb-7")}:/run/cowork:ro", ContainerArgsOf(pool, "sb-7"));
    }

    [Fact]
    public async Task Create_WithARuntimeFolder_KeepsTheSocketsFolderToThePoolsOwner()
    {
        var pool = await APoolConnectedToTheServer(runtimeDir: ARuntimeFolder());

        await Send(new CreateSandbox(ASpec("sb-7", token: "first-token")));
        await _heard.NextReport();

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.Combine(ARuntimeFolder(), "cowork-runner", pool.Key)));
    }

    [Fact]
    public void WhySandboxesCantStart_WithTheDataFolderOnALongPathAndNoRuntimeFolder_SaysToShortenIt()
    {
        var pool = APool(dataRoot: ALongDataFolder(), runtimeDir: null);

        var why = pool.WhySandboxesCantStart();

        Assert.Contains("too long a path for a socket", why);
        Assert.Contains("COWORK_RUNNER_DATA", why);
    }

    [Fact]
    public void WhySandboxesCantStart_WithTheDataFolderOnALongPathAndARuntimeFolder_IsNothing()
    {
        var pool = APool(dataRoot: ALongDataFolder(), runtimeDir: ARuntimeFolder());

        Assert.Null(pool.WhySandboxesCantStart());
    }

    // ---- the runtime (access on demand, decision 9) ----

    [Fact]
    public async Task Hello_FromAPoolUnderGVisor_TellsTheServerItsRuntimeIsRunsc()
    {
        await APoolConnectedToTheServer(GVisor());

        Assert.Equal("runsc", _hello!.Runtime);
    }

    // ---- the pool protocol it speaks (thread archive: a continued thread's branch from a kept volume) ----

    [Fact]
    public async Task Hello_TellsTheServerWhichPoolProtocolItSpeaks()
    {
        await APoolConnectedToTheServer(GVisor());

        Assert.Equal(PoolProtocol.ContinuesFromKeptVolume, _hello!.Protocol);
    }

    // ---- its version (ideas/version-and-updates, decision 7) ----

    [Fact]
    public async Task Hello_FromAStampedBuild_TellsTheServerWhichBuildThePoolIs()
    {
        var build = new BuildVersion("1b7d3e0c2a4f6e8d0b1c3a5e7f9d2b4c6a8e0f13", new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));

        await APoolConnectedToTheServer(build: build);

        Assert.Equal(new RunnerVersion(build.Commit, build.Date), _hello!.Version);
    }

    [Fact]
    public async Task Hello_FromABuildThatKnowsNoVersion_SaysNoVersion()
    {
        await APoolConnectedToTheServer(build: new BuildVersion(null, null));

        Assert.Null(_hello!.Version);
    }

    [Fact]
    public async Task Hello_FromAPoolOnCrun_TellsTheServerItsRuntimeIsCrun()
    {
        await APoolConnectedToTheServer(Crun());

        Assert.Equal("crun", _hello!.Runtime);
    }

    [Fact]
    public async Task Create_UnderGVisor_StartsTheContainerOnRunsc()
    {
        var pool = await APoolConnectedToTheServer(GVisor());

        await Send(new CreateSandbox(ASpec("sb-7", token: "a-token")));
        await _heard.NextReport();

        Assert.Contains($"--runtime {Runsc} --runtime-flag ignore-cgroups --runtime-flag network=none --runtime-flag host-uds=open --cgroups=no-conmon", ContainerArgsOf(pool, "sb-7"));
    }

    [Fact]
    public async Task Create_UnderGVisor_StartsTheContainerInAScopeHoldingTheSandboxsMemory()
    {
        await APoolConnectedToTheServer(GVisor());

        await Send(new CreateSandbox(ASpec("sb-7", token: "a-token")));
        await _heard.NextReport();

        Assert.Contains("-p MemoryMax=1500M -p MemorySwapMax=0", ScopesAskedFor());
    }

    [Fact]
    public async Task Create_OnCrun_StartsTheContainerOnCrun()
    {
        var pool = await APoolConnectedToTheServer(Crun());

        await Send(new CreateSandbox(ASpec("sb-7", token: "a-token")));
        await _heard.NextReport();

        Assert.Contains($"args=-d --name {PoolLink.ContainerName(pool.Key, "sb-7")} --runtime crun --label", ContainerArgsOf(pool, "sb-7"));
    }

    [Fact]
    public async Task Create_OnCrun_AsksForNoScopeBecauseCrunHoldsTheLimitsItself()
    {
        await APoolConnectedToTheServer(Crun());

        await Send(new CreateSandbox(ASpec("sb-7", token: "a-token")));
        await _heard.NextReport();

        Assert.Equal("", ScopesAskedFor());
    }

    // ---- which containers are sandboxes ----

    [Fact]
    public async Task Hello_WhileASandboxsSetupContainerIsStillCopyingItsRepository_DoesNotNameThatSandboxRunning()
    {
        ASetupContainerRunning("eager_turing", sandboxId: "sb-7");

        await APoolConnectedToTheServer();

        Assert.Empty(_hello!.Running);
    }

    [Fact]
    public async Task Connect_WithASetupContainerLeftRunningByAnEarlierPoolProcess_StopsIt()
    {
        ASetupContainerRunning("eager_turing", sandboxId: "sb-7");

        await APoolConnectedToTheServer();

        Assert.False(IsRunning("eager_turing"));
    }

    [Fact]
    public async Task Connect_WithASandboxContainerLeftRunningByAnEarlierPoolProcess_RemovesIt()
    {
        ASandboxContainerRunning("sb-7");

        await APoolConnectedToTheServer();

        Assert.False(File.Exists(Path.Combine(_dir, "podman", "containers", PoolLink.ContainerName(PoolKey, "sb-7"))));
    }

    [Fact]
    public async Task Connect_WithAnotherPoolsSetupContainerRunning_LeavesItAlone()
    {
        ASetupContainerRunning("quirky_hopper", sandboxId: "sb-7", pool: "srv99999-p4");

        await APoolConnectedToTheServer();

        Assert.True(IsRunning("quirky_hopper"));
    }

    /// <summary>pool-01's key on the stand-in server (its server id and pool id).</summary>
    const string PoolKey = "srv12345-p1";

    /// <summary>A short-lived container of a pool's (podman named it) copying a repository into a sandbox's volume: it carries the sandbox's labels.</summary>
    void ASetupContainerRunning(string name, string sandboxId, string pool = PoolKey) => AContainerRunning(name, pool, sandboxId);
    void ASandboxContainerRunning(string sandboxId) => AContainerRunning(PoolLink.ContainerName(PoolKey, sandboxId), PoolKey, sandboxId);
    void AContainerRunning(string name, string pool, string sandboxId)
    {
        Directory.CreateDirectory(Path.Combine(_dir, "podman", "containers"));
        File.WriteAllText(Path.Combine(_dir, "podman", "containers", name), $"pool={pool}\nsandbox={sandboxId}\nargs=\nstate=running\n");
    }
    bool IsRunning(string name) => File.Exists(Path.Combine(_dir, "podman", "containers", name))
        && File.ReadAllLines(Path.Combine(_dir, "podman", "containers", name)).Contains("state=running");

    sealed class Heard
    {
        public readonly Channel<PoolHello> Hellos = Channel.CreateUnbounded<PoolHello>();
        public readonly Channel<SandboxStateReport> Reports = Channel.CreateUnbounded<SandboxStateReport>();
        public async Task<SandboxStateReport> NextReport()
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            return await Reports.Reader.ReadAsync(cts.Token);
        }
    }

    sealed class StandInPoolHub(Heard heard) : Hub
    {
        public void Hello(PoolHello h) => heard.Hellos.Writer.TryWrite(h);
        public void Report(SandboxStateReport r) => heard.Reports.Writer.TryWrite(r);
        public void EgressRefused(EgressRefusal r) { }
    }

    /// <summary>pool-01 connected to the stand-in server, its sandboxes on <paramref name="runtime"/> (gVisor, the default, unless a test says).</summary>
    async Task<PoolLink> APoolConnectedToTheServer(SandboxRuntime? runtime = null, string? dataRoot = null, string? runtimeDir = null, BuildVersion? build = null)
    {
        Directory.CreateDirectory(_dir);
        var b = WebApplication.CreateSlimBuilder();
        b.WebHost.UseUrls("http://127.0.0.1:0");
        b.Services.AddSignalR();
        b.Services.AddSingleton(_heard);
        _server = b.Build();
        _server.MapHub<StandInPoolHub>("/hubs/pool");
        _server.MapGet("/who", (Microsoft.AspNetCore.Http.HttpContext ctx) => ctx.Request.Headers.Authorization.ToString());
        await _server.StartAsync();
        var url = _server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

        _pool = new PoolLink(new SavedPool(url, 1, "pool-01", "pool-token", 2, 1500, "srv12345"), dataRoot ?? _dir, runtime ?? GVisor(), StandInPodman(), StandInSystemdRun(), runtimeDir, build) { Log = _ => { } };
        Assert.True(await _pool.ConnectAsync(CancellationToken.None));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        _hello = await _heard.Hellos.Reader.ReadAsync(cts.Token);
        return _pool;
    }

    /// <summary>A data folder (COWORK_RUNNER_DATA) whose path is over 80 characters, as a long home folder or a custom one makes it.</summary>
    string ALongDataFolder() => Path.Combine(_dir, "a-data-folder-on-a-long-path-as-a-long-home-folder-or-COWORK_RUNNER_DATA-makes");

    /// <summary>The user's runtime folder (XDG_RUNTIME_DIR), short as /run/user/1000 is.</summary>
    string ARuntimeFolder() => Directory.CreateDirectory(Path.Combine(_dir, "run")).FullName;

    /// <summary>pool-01, not connected to anything.</summary>
    PoolLink APool(string dataRoot, string? runtimeDir) =>
        _pool = new PoolLink(new SavedPool("http://127.0.0.1:9", 1, "pool-01", "pool-token", 2, 1500, "srv12345"), dataRoot, GVisor(), runtimeDir: runtimeDir);

    string TheServerSocketOf(PoolLink pool, string sandboxId) => Path.Combine(_dir, "pools", pool.Key, "sockets", sandboxId, EgressProxy.ServerSocket);

    Task Send(CreateSandbox c) => Send("CreateSandbox", c);
    Task Send(string command, object message) => _server!.Services.GetRequiredService<IHubContext<StandInPoolHub>>().Clients.All.SendAsync(command, message);

    static SandboxSpec ASpec(string sandboxId, string token) => new(sandboxId, 42, 7, "researcher", null,
        new SandboxTemplate("cowork-sandbox-opencode:2.4.1", new[] { "opencode", "acp" }, null), new SandboxWorkspace("none", null, null, null, "cowork/thread-42"),
        new SandboxLimits(1500), new EgressPolicy(new[] { new EgressRule(new[] { "cowork-server", "cowork-gateway" }) }), token);

    /// <summary>Just enough of podman for a pool: ps (by the pool's label: each running container's name and `cowork.sandbox` label), inspect, stop, rm, volume exists/create and run. Containers are files under podman/containers.</summary>
    string StandInPodman()
    {
        var state = Path.Combine(_dir, "podman");
        Directory.CreateDirectory(Path.Combine(state, "containers")); Directory.CreateDirectory(Path.Combine(state, "volumes"));
        var script = Path.Combine(_dir, "podman.sh");
        File.WriteAllText(script, $$"""
            #!/usr/bin/env bash
            S='{{state}}'
            label() { sed -n "s/^$2=//p" "$1"; }
            case "$1" in
              ps)
                want=""; names=0
                for a in "$@"; do case "$a" in label=cowork.pool=*) want="${a#label=cowork.pool=}" ;; *.Names*) names=1 ;; esac; done
                for f in "$S"/containers/*; do
                  [ -f "$f" ] && grep -qx 'state=running' "$f" && { [ -z "$want" ] || [ "$(label "$f" pool)" = "$want" ]; } || continue
                  if [ "$names" = 1 ]; then echo "$(basename "$f") $(label "$f" sandbox)"; else label "$f" sandbox; fi
                done; exit 0 ;;
              container)
                f="$S/containers/${@: -1}"; [ -f "$f" ] || exit 125; label "$f" pool; exit 0 ;;
              stop)
                f="$S/containers/${@: -1}"; [ -f "$f" ] && sed -i 's/^state=.*/state=exited/' "$f"; exit 0 ;;
              rm)
                rm -f "$S/containers/${@: -1}"; exit 0 ;;
              volume)
                case "$2" in
                  exists) [ -f "$S/volumes/${@: -1}" ]; exit $? ;;
                  create) touch "$S/volumes/${@: -1}"; exit 0 ;;
                esac; exit 125 ;;
              run)
                shift; all="$*"; name=""; pool=""; sandbox=""; detached=0
                while [ $# -gt 0 ]; do
                  case "$1" in
                    -d) detached=1 ;;
                    --name) name="$2"; shift ;;
                    --label) case "$2" in cowork.pool=*) pool="${2#cowork.pool=}" ;; cowork.sandbox=*) sandbox="${2#cowork.sandbox=}" ;; esac; shift ;;
                  esac; shift
                done
                [ "$detached" = 1 ] || exit 0
                f="$S/containers/$name"
                if [ -f "$f" ]; then echo "Error: the container name \"$name\" is already in use" >&2; exit 125; fi
                printf 'pool=%s\nsandbox=%s\nargs=%s\nenv=%s\nstate=running\n' "$pool" "$sandbox" "$all" "$(env)" > "$f"; exit 0 ;;
            esac
            echo "stand-in podman: $* isn't supported" >&2; exit 125
            """);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }

    /// <summary>systemd-run as the pool uses it: writes the scope's arguments to scopes.log, then runs the command after `--`.</summary>
    string StandInSystemdRun()
    {
        var script = Path.Combine(_dir, "systemd-run.sh");
        File.WriteAllText(script, $$"""
            #!/usr/bin/env bash
            scope=()
            while [ $# -gt 0 ] && [ "$1" != "--" ]; do scope+=("$1"); shift; done
            shift
            echo "${scope[*]}" >> '{{Path.Combine(_dir, "scopes.log")}}'
            exec "$@"
            """);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }

    public async ValueTask DisposeAsync()
    {
        if (_pool is not null) await _pool.DisposeAsync();
        if (_server is not null) await _server.DisposeAsync();
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }
}
