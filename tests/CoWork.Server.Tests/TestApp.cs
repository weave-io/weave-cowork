using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Dapper;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using System.Net;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace CoWork.Server.Tests;

/// <summary>A throwaway server on a temp SQLite file, with helpers to act as people and fake runners.</summary>
public sealed class TestApp : WebApplicationFactory<Program>
{
    public string DbPath { get; }
    /// <summary>Where this server keeps artifact files (beside its database, so a restart on the same database finds them).</summary>
    public string ArtifactsDir { get; }
    /// <summary>Where this server keeps its Data Protection key ring (beside its database, like <see cref="ArtifactsDir"/>), unless it was given another.</summary>
    public string KeyRingDir { get; }
    /// <summary>Where this server writes the updater's token (beside its database, like <see cref="KeyRingDir"/>).</summary>
    public string UpdaterTokenPath { get; }
    public const string VectorsSetting = "COWORK_LIBRARY__VECTORS";
    public const string VoiceKey = "testkey", VoiceSecret = "test-secret-test-secret-test-secret-1234";
    private readonly bool _owns;
    /// <summary>The server's OpenID Connect provider (<see cref="FakeIssuer"/>), unless the app was made without one.</summary>
    public FakeIssuer Issuer { get; } = new();
    /// <param name="existingDb">Start a second server on a database another one left behind (a restart); it isn't deleted on dispose.</param>
    /// <param name="sso">false: a server nobody set a sign-in provider up for.</param>
    /// <param name="keyRing">The key ring folder another server left behind (a restart on a copy of its database).</param>
    /// <param name="settings">More configuration, as environment variables (COWORK_GITHUB__APIURL …), for this server only.</param>
    /// <param name="services">More services for this server only, like a canvas kind that exists only in tests.</param>
    public TestApp(bool voice = false, string? existingDb = null, bool sso = true, string? keyRing = null, IReadOnlyDictionary<string, string>? settings = null,
        Action<IServiceCollection>? services = null)
    {
        _services = services;
        foreach (var (k, v) in settings ?? new Dictionary<string, string>()) Environment.SetEnvironmentVariable(k, v);
        _owns = existingDb is null;
        DbPath = existingDb ?? Path.Combine(Path.GetTempPath(), $"cowork-test-{Guid.NewGuid():N}.db");
        if (existingDb is null) File.Copy(MigratedDb.Value, DbPath);
        Environment.SetEnvironmentVariable("COWORK_DB", DbPath);
        Environment.SetEnvironmentVariable("COWORK_FILING_ROUNDS", "manual");      // tests start filing rounds themselves (FilingRoundTimer.StartDue)
        ArtifactsDir = Path.Combine(Path.GetDirectoryName(DbPath)!, Path.GetFileNameWithoutExtension(DbPath) + "-artifacts");
        Environment.SetEnvironmentVariable("COWORK_ARTIFACTS", ArtifactsDir);
        KeyRingDir = keyRing ?? Path.Combine(Path.GetDirectoryName(DbPath)!, Path.GetFileNameWithoutExtension(DbPath) + "-keys");
        Environment.SetEnvironmentVariable("COWORK_KEYS", KeyRingDir);
        UpdaterTokenPath = Path.Combine(Path.GetDirectoryName(DbPath)!, Path.GetFileNameWithoutExtension(DbPath) + "-updater.token");
        Environment.SetEnvironmentVariable("COWORK_UPDATER_TOKEN", UpdaterTokenPath);
        Environment.SetEnvironmentVariable("LIVEKIT_API_KEY", voice ? VoiceKey : null);
        Environment.SetEnvironmentVariable("LIVEKIT_API_SECRET", voice ? VoiceSecret : null);
        Environment.SetEnvironmentVariable("LIVEKIT_URL", voice ? "ws://livekit.test:7880" : null);
        Environment.SetEnvironmentVariable("COWORK_OIDC__AUTHORITY", sso ? FakeIssuer.Authority : null);
        Environment.SetEnvironmentVariable("COWORK_OIDC__CLIENTID", sso ? FakeIssuer.ClientId : null);
        Environment.SetEnvironmentVariable("COWORK_OIDC__CLIENTSECRET", sso ? FakeIssuer.ClientSecret : null);
        // no embedding model unless a test asks for it (settings) or gives a fake one (services): a server never fetches one in a test it isn't for
        if (settings?.ContainsKey(VectorsSetting) != true) Environment.SetEnvironmentVariable(VectorsSetting, "off");
        _ = Server;
        Environment.SetEnvironmentVariable(VectorsSetting, null);
        foreach (var k in new[] { "COWORK_OIDC__AUTHORITY", "COWORK_OIDC__CLIENTID", "COWORK_OIDC__CLIENTSECRET" }) Environment.SetEnvironmentVariable(k, null);
        Environment.SetEnvironmentVariable("LIVEKIT_API_KEY", null); Environment.SetEnvironmentVariable("LIVEKIT_API_SECRET", null); Environment.SetEnvironmentVariable("LIVEKIT_URL", null);
        foreach (var k in (settings ?? new Dictionary<string, string>()).Keys) Environment.SetEnvironmentVariable(k, null);
    }

    /// <summary>A database with every migration applied, made once per test run: a new server starts on a copy of it, where the server's own
    /// migrations then find nothing left to do, instead of applying each migration (a commit to disk each) for every test.</summary>
    static readonly Lazy<string> MigratedDb = new(() =>
    {
        var path = Path.Combine(Path.GetTempPath(), $"cowork-test-migrated-{Environment.ProcessId}-{Guid.NewGuid():N}.db");
        new Db(path).Migrate();
        SqliteConnection.ClearAllPools();
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False")) { c.Open(); c.Execute("PRAGMA wal_checkpoint(TRUNCATE)"); }
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) try { File.Delete(f); } catch { } };
        return path;
    });

    public SqliteConnection Sql() { var c = new SqliteConnection($"Data Source={DbPath}"); c.Open(); return c; }

    private readonly Action<IServiceCollection>? _services;

    // the server's backchannel (discovery, keys, tokens, userinfo) goes to the fake provider
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(s =>
        {
            s.Configure<OpenIdConnectOptions>(CoWork.Server.Sso.Scheme, o => o.BackchannelHttpHandler = Issuer);
            _services?.Invoke(s);
        });

    /// <summary>What a browser does for "Continue with single sign-on": to the server, to the provider (signing in as <paramref name="who"/>),
    /// back to the server's callback, and on. Returns where the server finally sends the browser.</summary>
    public async Task<string> Sso(Person p, FakeIssuer.Identity who, string intent = "signin", string? code = null, string? serverName = null, bool refuse = false)
    {
        var url = $"/auth/sso?intent={intent}" + (code is null ? "" : $"&code={code}") + (serverName is null ? "" : $"&serverName={Uri.EscapeDataString(serverName)}");
        var toProvider = await p.Http.GetAsync(url);
        Assert.Equal(HttpStatusCode.Redirect, toProvider.StatusCode);
        var authorize = toProvider.Headers.Location!;
        Assert.StartsWith(FakeIssuer.Authority + "/authorize", authorize.ToString());
        var back = new Uri(refuse ? FakeIssuer.Refuse(authorize) : Issuer.SignInAt(authorize, who));
        var callback = await p.Http.GetAsync(back.PathAndQuery);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        var next = PathOf(callback.Headers.Location!);
        if (next != "/auth/sso/done") return next;
        var done = await p.Http.GetAsync(next);
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        p.CaptureCookie(done);
        return PathOf(done.Headers.Location!);
    }
    static string PathOf(Uri u) => u.IsAbsoluteUri ? u.PathAndQuery : u.OriginalString;

    public async Task<Person> Setup(string user = "alex", string name = "Alex")
    {
        var p = new Person(this, user);
        await Sso(p, FakeIssuer.For(user, name), "setup", serverName: "Lumen Labs");
        var r = await p.Http.PostAsJsonAsync("/api/setup", new { serverName = "Lumen Labs", handle = user, displayName = name });
        r.EnsureSuccessStatusCode(); p.CaptureCookie(r);
        return p;
    }

    public async Task<string> Invite(Person admin) => (await (await admin.Http.PostAsJsonAsync("/api/invites", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

    public async Task<Person> Join(Person admin, string user, string name)
    {
        var code = await Invite(admin);
        var p = new Person(this, user);
        await Sso(p, FakeIssuer.For(user, name), "invite", code);
        var r = await p.Http.PostAsJsonAsync($"/api/invites/{code}/accept", new { handle = user, displayName = name });
        r.EnsureSuccessStatusCode(); p.CaptureCookie(r);
        return p;
    }

    /// <summary>A member signs in again, in a new browser, with single sign-on.</summary>
    public async Task<Person> SignIn(string user)
    {
        var p = new Person(this, user);
        Assert.Equal("/", await Sso(p, FakeIssuer.For(user)));
        Assert.Equal(HttpStatusCode.OK, (await p.Http.GetAsync("/api/bootstrap")).StatusCode);
        return p;
    }

    /// <summary>Gives a member who has no sign-in (a person in a database from before single sign-on) the test provider's identity for their handle.</summary>
    public void LinkSso(string user)
    {
        using var c = Sql();
        c.Execute("INSERT OR IGNORE INTO logins(issuer, subject, member_id, email, created_at) SELECT @iss, @sub, id, @email, 0 FROM members WHERE handle=@user",
            new { iss = FakeIssuer.Authority, sub = FakeIssuer.For(user).Subject, email = FakeIssuer.For(user).Email, user });
    }

    private bool _keepFiles;
    /// <summary>The server stops, as a process does, and leaves its database and folders for another one to start on; disposing it later cleans up.</summary>
    public void Stop() { _keepFiles = true; try { Dispose(); } finally { _keepFiles = false; } }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        // SQLite keeps a pool of open connections per database for the whole process, and its timer roots every server that used one: without
        // this, each server stays in memory (with its database's page cache) until the test run ends, and the run slows down as it goes
        SqliteConnection.ClearAllPools();
        if (_keepFiles) return;
        if (_owns) foreach (var f in new[] { DbPath, DbPath + "-wal", DbPath + "-shm" }) try { File.Delete(f); } catch { }
        if (_owns) try { Directory.Delete(ArtifactsDir, recursive: true); } catch { }
        if (_owns) try { Directory.Delete(KeyRingDir, recursive: true); } catch { }
        if (_owns) try { File.Delete(UpdaterTokenPath); } catch { }
    }
}

public sealed class Person
{
    private readonly TestApp _app;
    public HttpClient Http { get; }
    public string Handle { get; }
    public string? Cookie { get; private set; }
    public long Id => _app.Sql().ExecuteScalar<long>("SELECT id FROM members WHERE handle=@Handle", new { Handle });

    public Person(TestApp app, string handle)
    {
        _app = app; Handle = handle;
        Http = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
    }
    /// <summary>Keeps the session cookie for SignalR connections (the pending sign-in cookie, set or cleared beside it, isn't it).</summary>
    public void CaptureCookie(HttpResponseMessage r)
    {
        if (r.Headers.TryGetValues("Set-Cookie", out var v) && v.FirstOrDefault(x => x.StartsWith("cowork=")) is { } c) Cookie = c.Split(';')[0];
    }

    public async Task<long> Channel(string name, bool priv = false)
    {
        var r = await Http.PostAsJsonAsync("/api/channels", new { name, isPrivate = priv });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }
    public async Task<long> VoiceChannel(string name, bool priv = false)
    {
        var r = await Http.PostAsJsonAsync("/api/channels", new { name, isPrivate = priv, kind = "voice" });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }
    public async Task<JsonElement> Post(long channel, string body, long? thread = null)
    {
        var r = await Http.PostAsJsonAsync($"/api/channels/{channel}/posts", new { body, threadId = thread });
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>A SignalR connection to /hubs/app as this person.</summary>
    public HubConnection Hub()
    {
        return new HubConnectionBuilder().WithUrl(new Uri(_app.Server.BaseAddress, "/hubs/app"), o =>
        {
            o.HttpMessageHandlerFactory = _ => _app.Server.CreateHandler();
            o.Headers["Cookie"] = Cookie!;
            o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
        }).Build();
    }
}

/// <summary>A pretend runner for one agent: enrols, connects, records deliveries.</summary>
public sealed class FakeRunner : IAsyncDisposable
{
    public long AgentId; public string Handle = ""; public string Token = "";
    public HubConnection? Conn;
    public readonly System.Threading.Channels.Channel<DeliverMessage> Delivered = System.Threading.Channels.Channel.CreateUnbounded<DeliverMessage>();
    public readonly System.Threading.Channels.Channel<PermissionAnswerMsg> Answers = System.Threading.Channels.Channel.CreateUnbounded<PermissionAnswerMsg>();
    public readonly System.Threading.Channels.Channel<CollectArtifact> Collects = System.Threading.Channels.Channel.CreateUnbounded<CollectArtifact>();
    /// <summary>How it answers the Workspace view (the thread's changes), and what it was asked.</summary>
    public readonly FakeWorkspace Workspace = new();
    /// <summary>The server told this runner its token no longer works (listened for from before it connects: the server may say so while it does).</summary>
    public readonly TaskCompletionSource Revoked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>What it says its version is as it connects (the X-Cowork-Version header as it sends it); none, as a runner from before.</summary>
    public string? Version;
    private readonly TestApp _app;
    public FakeRunner(TestApp app) { _app = app; }

    public static async Task<FakeRunner> Enrol(TestApp app, Person owner, string handle)
    {
        var r = await owner.Http.PostAsJsonAsync("/api/agents", new { handle, instructions = "Be brief.", harnessCommand = "opencode acp", agentFolder = "/tmp" });
        r.EnsureSuccessStatusCode();
        var code = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
        var f = new FakeRunner(app);
        var e = await app.CreateClient().PostAsJsonAsync("/api/runner/enrol", new EnrolRequest(code, "testbox"));
        e.EnsureSuccessStatusCode();
        var er = (await e.Content.ReadFromJsonAsync<EnrolResponse>())!;
        f.AgentId = er.AgentId; f.Handle = er.Handle; f.Token = er.Token;
        return f;
    }

    /// <summary>Connects over long polling, which is quick to set up in tests. Every poll is a request of its own that shows the runner token, so a
    /// runner whose token was just revoked can be refused before it hears "Revoked": wait for that with <see cref="ConnectOverWebSockets"/>.</summary>
    public Task Connect() => Connect(webSockets: false);

    /// <summary>Connects over a WebSocket, as the real runner does (its token is shown once, when the socket opens, and anything the server says
    /// afterwards reaches it).</summary>
    public Task ConnectOverWebSockets() => Connect(webSockets: true);

    private async Task Connect(bool webSockets)
    {
        Conn = new HubConnectionBuilder().WithUrl(new Uri(_app.Server.BaseAddress, "/hubs/runner"), o =>
        {
            o.HttpMessageHandlerFactory = _ => _app.Server.CreateHandler();
            o.Headers["Authorization"] = "Bearer " + Token; o.Headers["X-Cowork-Host"] = "testbox";
            if (Version is not null) o.Headers[RunnerVersion.Header] = Version;
            if (webSockets)
            {
                o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets;
                o.SkipNegotiation = true;
                o.WebSocketFactory = (context, ct) =>
                {
                    var ws = _app.Server.CreateWebSocketClient();
                    ws.ConfigureRequest = r => { r.Headers["Authorization"] = "Bearer " + Token; r.Headers["X-Cowork-Host"] = "testbox"; };
                    return new ValueTask<System.Net.WebSockets.WebSocket>(ws.ConnectAsync(context.Uri, ct));
                };
            }
            else o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
        }).Build();
        Conn.On<DeliverMessage>("Deliver", m => Delivered.Writer.TryWrite(m));
        Conn.On<PermissionAnswerMsg>("PermissionAnswer", m => Answers.Writer.TryWrite(m));
        Conn.On<CollectArtifact>("CollectArtifact", m => Collects.Writer.TryWrite(m));
        Conn.On<StopTurn>("StopTurn", m => Stops.Writer.TryWrite(m));
        if (HearsEndThread && KnowsKeepWorkspace) Conn.On<EndThread>(ThreadEnd.EndThread, m => Ends.Writer.TryWrite(m));
        else if (HearsEndThread) Conn.On<EndThreadBeforeKeepWorkspace>(ThreadEnd.EndThread, m => EndsBeforeKeepWorkspace.Writer.TryWrite(m));
        Workspace.Answer(Conn);
        Conn.On("Revoked", () => Revoked.TrySetResult());
        await Conn.StartAsync();
    }

    /// <summary>Each EndThread the server sent this runner (an archived thread), unless it doesn't know the message (<see cref="HearsEndThread"/>).</summary>
    public readonly System.Threading.Channels.Channel<EndThread> Ends = System.Threading.Channels.Channel.CreateUnbounded<EndThread>();
    /// <summary>False: a runner from before EndThread, which has no handler for it.</summary>
    public bool HearsEndThread = true;
    /// <summary>False: a runner from between EndThread (#246) and KeepWorkspace (#253), which reads EndThread in its first shape and ignores
    /// the field it doesn't know. What it hears is in <see cref="EndsBeforeKeepWorkspace"/>.</summary>
    public bool KnowsKeepWorkspace = true;
    /// <summary>EndThread as a runner from before KeepWorkspace reads it: everything but KeepWorkspace.</summary>
    public sealed record EndThreadBeforeKeepWorkspace(long ThreadId, long? ProjectId = null, ThreadWorkspace? ThreadWorkspace = null, string? AgentFolder = null,
        string? BaseBranch = null);
    public readonly System.Threading.Channels.Channel<EndThreadBeforeKeepWorkspace> EndsBeforeKeepWorkspace =
        System.Threading.Channels.Channel.CreateUnbounded<EndThreadBeforeKeepWorkspace>();
    public async Task<EndThreadBeforeKeepWorkspace> NextEndBeforeKeepWorkspace(int seconds = 10)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        return await EndsBeforeKeepWorkspace.Reader.ReadAsync(cts.Token);
    }
    public async Task<EndThread> NextEnd(int seconds = 10)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        return await Ends.Reader.ReadAsync(cts.Token);
    }
    /// <summary>The runner's answer to EndThread: it ended the thread's harness session, and what became of its worktree.</summary>
    public Task EndedThread(long thread, string worktree = ThreadEnd.Removed, string? branch = "cowork/rounding", bool branchKept = false, string? reason = null) =>
        Conn!.InvokeAsync(ThreadEnd.HarnessSessionEnded, new HarnessSessionEnded(thread, worktree, branch, branchKept, reason));
    /// <summary>Drops its connection, as a runner whose machine went to sleep.</summary>
    public async Task Disconnect() { if (Conn is not null) { await Conn.DisposeAsync(); Conn = null; } }

    /// <summary>Each StopTurn the server sent this runner (a 🛑 from whoever answers for its agent).</summary>
    public readonly System.Threading.Channels.Channel<StopTurn> Stops = System.Threading.Channels.Channel.CreateUnbounded<StopTurn>();

    public async Task<DeliverMessage> NextDelivery(int seconds = 10)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        return await Delivered.Reader.ReadAsync(cts.Token);
    }
    public Task Say(long thread, string text) => Conn!.InvokeAsync("Stream", new StreamEvent(thread, StreamKinds.Text, text));
    public Task End(long thread) => Conn!.InvokeAsync("Stream", new StreamEvent(thread, StreamKinds.TurnEnded));
    /// <summary>The runner made the thread's worktree on <paramref name="branch"/> (ThreadWorkspaceReady).</summary>
    public Task WorkspaceReady(long thread, string branch) => Conn!.InvokeAsync("Stream", new StreamEvent(thread, StreamKinds.Workspace, "/work/app", null, branch, null, "worktree"));
    /// <summary>A tool call that started and finished (ToolCallStarted, ToolCallFinished): the agent worked in the thread.</summary>
    public async Task UsedATool(long thread, string toolId = "edit-1")
    {
        await Conn!.InvokeAsync("Stream", new StreamEvent(thread, StreamKinds.ToolStart, ToolId: toolId, Title: "Edit src/tax.ts", ToolKind: "edit"));
        await Conn!.InvokeAsync("Stream", new StreamEvent(thread, StreamKinds.ToolEnd, ToolId: toolId, Status: "completed"));
    }
    public async ValueTask DisposeAsync() { if (Conn is not null) await Conn.DisposeAsync(); }
}

/// <summary>A pretend runner's side of the Workspace view: the changes it answers with (null: it can't answer, like a runner from before), and the
/// questions it was asked.</summary>
public sealed class FakeWorkspace
{
    public Func<ReadWorkspaceChanges, WorkspaceChanges>? Changes = _ => new WorkspaceChanges("cowork/tax-apis", "main", [], 0, 0);
    /// <summary>How it answers a preview tunnel (null: it can't, like a runner from before); tunnels it was asked for.</summary>
    public Func<OpenPreviewTunnel, Task<PreviewTunnelOpened>>? Tunnel = _ => Task.FromResult(new PreviewTunnelOpened(false, "Nothing is listening there."));
    public int Tunnels;
    /// <summary>How it carries out Preview's actions (null: it can't, like a runner from before), and the ones it was asked for. By default the
    /// page is the shop's checkout, with its Pay button; a screenshot is a one-pixel PNG.</summary>
    public Func<PreviewAct, PreviewActed>? PreviewAct = r => new PreviewActed(true, null, "Lumen shop", $"http://localhost:{r.Port}{r.Path}", "Checkout\nTotal $71.40",
        [new PreviewControl("button", "Pay $71.40", "#pay")], r.Action == "screenshot" ? OnePixelPng : null);
    public const string OnePixelPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=";
    public readonly System.Threading.Channels.Channel<PreviewAct> PreviewActs = System.Threading.Channels.Channel.CreateUnbounded<PreviewAct>();
    public readonly System.Threading.Channels.Channel<ReadWorkspaceChanges> Asked = System.Threading.Channels.Channel.CreateUnbounded<ReadWorkspaceChanges>();
    public int Times;

    public void Answer(HubConnection conn)
    {
        conn.On<ReadWorkspaceChanges, WorkspaceChanges>(WorkspaceView.ReadChanges, r =>
        {
            Interlocked.Increment(ref Times);
            Asked.Writer.TryWrite(r);
            return (Changes ?? throw new InvalidOperationException("This runner can't read workspaces."))(r);
        });
        conn.On<OpenPreviewTunnel, PreviewTunnelOpened>(WorkspaceView.OpenPreviewTunnel, r =>
        {
            Interlocked.Increment(ref Tunnels);
            return (Tunnel ?? throw new InvalidOperationException("This runner can't relay previews."))(r);
        });
        conn.On<PreviewAct, PreviewActed>(WorkspaceView.PreviewAct, r =>
        {
            PreviewActs.Writer.TryWrite(r);
            return (PreviewAct ?? throw new InvalidOperationException("This runner can't act on previews."))(r);
        });
    }
}

/// <summary>A pretend pool: enrols with a code, connects to /hubs/pool, records the sandbox commands it is sent and reports state.</summary>
public sealed class FakePool : IAsyncDisposable
{
    public long PoolId; public string Name = ""; public string Token = "";
    public HubConnection? Conn;
    public readonly System.Threading.Channels.Channel<object> Commands = System.Threading.Channels.Channel.CreateUnbounded<object>();
    private readonly TestApp _app;
    private FakePool(TestApp app) { _app = app; }

    /// <param name="protocol">The pool protocol version it says it speaks: the current one, or null, as a pool from before versions.</param>
    public static async Task<FakePool> Enrol(TestApp app, Person admin, int slots = 2, long memoryMb = 1500, int? protocol = PoolProtocol.Version)
    {
        var r = await admin.Http.PostAsJsonAsync("/api/pools", new { });
        r.EnsureSuccessStatusCode();
        var code = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
        var e = await app.CreateClient().PostAsJsonAsync("/api/pools/enrol", new PoolEnrolRequest(code, "pool-box", slots, memoryMb));
        e.EnsureSuccessStatusCode();
        var pr = (await e.Content.ReadFromJsonAsync<PoolEnrolResponse>())!;
        var p = new FakePool(app) { PoolId = pr.PoolId, Name = pr.Name, Token = pr.Token };
        await p.Connect(slots, memoryMb, protocol: protocol);
        return p;
    }

    private async Task Connect(int slots, long memoryMb, string[]? running = null, string? runtime = null, RunnerVersion? version = null, int? protocol = PoolProtocol.Version)
    {
        Conn = HubFor(_app, "/hubs/pool", Token);
        Conn.On<CreateSandbox>("CreateSandbox", c => Commands.Writer.TryWrite(c));
        Conn.On<ResumeSandbox>("ResumeSandbox", c => Commands.Writer.TryWrite(c));
        Conn.On<SuspendSandbox>("SuspendSandbox", c => Commands.Writer.TryWrite(c));
        Conn.On<DeleteSandbox>("DeleteSandbox", c => Commands.Writer.TryWrite(c));
        Conn.On<AllowEgress>("AllowEgress", c => Commands.Writer.TryWrite(c));
        await Conn.StartAsync();
        await Conn.InvokeAsync("Hello", new PoolHello(slots, memoryMb, running ?? Array.Empty<string>(), runtime, version, protocol));
    }

    /// <summary>The pool's process stops: its connection closes, and it returns once the server counts the pool as offline.</summary>
    public async Task GoOffline()
    {
        await Conn!.DisposeAsync();
        var pools = _app.Services.GetRequiredService<PoolRegistry>();
        var end = DateTime.UtcNow.AddSeconds(15);
        while (pools.IsOnline(PoolId)) { if (DateTime.UtcNow > end) throw new Xunit.Sdk.XunitException($"{Name} still online"); await Task.Delay(25); }
    }

    /// <summary>The pool's process starts again with its token and says hello, running nothing (a fresh process stopped what the last one left)
    /// unless <paramref name="running"/> says otherwise. <paramref name="runtime"/>: what it says its sandboxes run on (none, as a pool from
    /// before the runtime was in its hello). <paramref name="version"/>: which build it says it is (none, as a pool from before versions).</summary>
    /// <param name="protocol">The pool protocol version it says it speaks (null: a pool from before versions).</param>
    public Task ComeBack(int slots = 2, long memoryMb = 1500, string[]? running = null, string? runtime = null, RunnerVersion? version = null, int? protocol = PoolProtocol.Version) =>
        Connect(slots, memoryMb, running, runtime, version, protocol);

    /// <param name="version">The X-Cowork-Version header it sends as it connects (a runner's build); none, as one from before.</param>
    public static HubConnection HubFor(TestApp app, string path, string token, string? version = null) =>
        new HubConnectionBuilder().WithUrl(new Uri(app.Server.BaseAddress, path), o =>
        {
            o.HttpMessageHandlerFactory = _ => app.Server.CreateHandler();
            o.Headers["Authorization"] = "Bearer " + token;
            if (version is not null) o.Headers[RunnerVersion.Header] = version;
            o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
        }).Build();

    public async Task<T> Next<T>(int seconds = 15)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var c = await Commands.Reader.ReadAsync(cts.Token);
        return c is T t ? t : throw new Xunit.Sdk.XunitException($"expected {typeof(T).Name}, got {c.GetType().Name}");
    }
    public bool HasMore => Commands.Reader.TryPeek(out _);
    public Task Refused(string sandboxId, string host, int port = 443) => Conn!.InvokeAsync("EgressRefused", new EgressRefusal(sandboxId, host, port));
    public Task Report(string sandboxId, string state, string? reason = null) => Conn!.InvokeAsync("Report", new SandboxStateReport(sandboxId, state, reason, 120, 340));
    public async ValueTask DisposeAsync() { if (Conn is not null) await Conn.DisposeAsync(); }
}

/// <summary>A pretend runner inside a sandbox: connects with the thread token and records what it is given.</summary>
public sealed class FakeSandbox : IAsyncDisposable
{
    public HubConnection Conn = null!;
    public SandboxSpec Spec = null!;
    public readonly System.Threading.Channels.Channel<DeliverMessage> Delivered = System.Threading.Channels.Channel.CreateUnbounded<DeliverMessage>();
    public readonly System.Threading.Channels.Channel<PermissionAnswerMsg> Answers = System.Threading.Channels.Channel.CreateUnbounded<PermissionAnswerMsg>();
    public readonly System.Threading.Channels.Channel<CollectArtifact> Collects = System.Threading.Channels.Channel.CreateUnbounded<CollectArtifact>();
    public readonly TaskCompletionSource Revoked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource Closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly FakeWorkspace Workspace = new();

    /// <param name="version">What its runner says it is as it connects (its sandbox image's build); none, as a runner from before.</param>
    public static async Task<FakeSandbox> Connect(TestApp app, SandboxSpec spec, RunnerVersion? version = null)
    {
        var s = new FakeSandbox { Spec = spec, Conn = FakePool.HubFor(app, "/hubs/runner", spec.ThreadToken, version?.ToHeader()) };
        s.Conn.On<DeliverMessage>("Deliver", m => s.Delivered.Writer.TryWrite(m));
        s.Conn.On<PermissionAnswerMsg>("PermissionAnswer", m => s.Answers.Writer.TryWrite(m));
        s.Conn.On("Revoked", () => s.Revoked.TrySetResult());
        s.Conn.On<CollectArtifact>("CollectArtifact", m => s.Collects.Writer.TryWrite(m));
        s.Workspace.Answer(s.Conn);
        s.Conn.Closed += _ => { s.Closed.TrySetResult(); return Task.CompletedTask; };
        await s.Conn.StartAsync();
        return s;
    }
    public async Task<DeliverMessage> NextDelivery(int seconds = 10)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        return await Delivered.Reader.ReadAsync(cts.Token);
    }
    public Task Say(string text) => Conn.InvokeAsync("Stream", new StreamEvent(Spec.ThreadId, StreamKinds.Text, text));
    /// <summary>The harness's turn ends. As for the real runner (AcpAdapter logs an event it couldn't send and carries on), the server stopping the
    /// sandbox meanwhile isn't an error: a done thread's sandbox stops as soon as its turn ends, and the server may cut this connection before
    /// its answer to the turn's end arrives. Tests then wait for what the server recorded.</summary>
    public async Task End()
    {
        try { await Conn.InvokeAsync("Stream", new StreamEvent(Spec.ThreadId, StreamKinds.TurnEnded)); }
        catch (Exception)
        {
            if (await Task.WhenAny(Closed.Task, Task.Delay(TimeSpan.FromSeconds(5))) != Closed.Task) throw;
        }
    }
    public async ValueTask DisposeAsync() => await Conn.DisposeAsync();
}

/// <summary>A pretend OpenAI-compatible model provider on a real port: streams a short answer with usage, and remembers what it was sent.</summary>
public sealed class FakeUpstream : IAsyncDisposable
{
    private readonly Microsoft.AspNetCore.Builder.WebApplication _app;
    public string BaseUrl { get; }
    public readonly System.Collections.Concurrent.ConcurrentQueue<(string? Authorization, string Body)> Seen = new();

    private FakeUpstream(Microsoft.AspNetCore.Builder.WebApplication app, string url) { _app = app; BaseUrl = url; }

    public static async Task<FakeUpstream> Start()
    {
        var b = Microsoft.AspNetCore.Builder.WebApplication.CreateSlimBuilder();
        b.WebHost.UseUrls("http://127.0.0.1:0");
        b.Logging.ClearProviders();
        var app = b.Build();
        FakeUpstream? me = null;
        app.MapGet("/v1/models", () => Microsoft.AspNetCore.Http.Results.Json(new { @object = "list", data = new[] { new { id = "claude-haiku-4.5", @object = "model" }, new { id = "gpt-5-mini", @object = "model" } } }));
        app.MapPost("/v1/chat/completions", async (Microsoft.AspNetCore.Http.HttpContext ctx) =>
        {
            var body = await new StreamReader(ctx.Request.Body).ReadToEndAsync();
            me!.Seen.Enqueue((ctx.Request.Headers.Authorization.ToString(), body));
            ctx.Response.ContentType = "text/event-stream";
            foreach (var chunk in new[]
            {
                """{"id":"c1","choices":[{"index":0,"delta":{"role":"assistant","content":"round"}}]}""",
                """{"id":"c1","choices":[{"index":0,"delta":{"content":"Tax"}}]}""",
                """{"id":"c1","choices":[{"index":0,"finish_reason":"stop","delta":{}}],"usage":{"prompt_tokens":120,"completion_tokens":7,"total_tokens":127,"cost":0.0012}}""",
            })
            { await ctx.Response.WriteAsync("data: " + chunk + "\n\n"); await ctx.Response.Body.FlushAsync(); }
            await ctx.Response.WriteAsync("data: [DONE]\n\n");
        });
        await app.StartAsync();
        var addr = app.Urls.First();
        me = new FakeUpstream(app, addr + "/v1");
        return me;
    }
    public async ValueTask DisposeAsync() { await _app.StopAsync(); await _app.DisposeAsync(); }
}
