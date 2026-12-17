using System.Security.Claims;
using CoWork.Server;
using Dapper;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);
var dataDir = builder.Configuration["COWORK_DATA"] ?? Path.Combine(Directory.GetCurrentDirectory(), "data");
var dbPath = builder.Configuration["COWORK_DB"] ?? Path.Combine(dataDir, "cowork.db");
if (builder.Configuration["urls"] is null && Environment.GetEnvironmentVariable("ASPNETCORE_URLS") is null)
    builder.WebHost.UseUrls("http://localhost:5880");

var db = new Db(dbPath);
var migrated = db.Migrate();
builder.Services.AddSingleton(db);
builder.Services.AddSingleton<Realtime>();
builder.Services.AddSingleton(CoWork.Contracts.BuildVersion.Of(typeof(Program).Assembly));   // which version this server is (Hosting)
builder.Services.AddSingleton<VoicePresence>();
builder.Services.AddSingleton<CanvasPresence>();
builder.Services.AddSingleton<DocumentArtifacts>();
builder.Services.AddSingleton<DocumentVersions>();
builder.Services.AddSingleton<DocumentAgents>();
builder.Services.AddSingleton<DocumentSources>();
builder.Services.AddHostedService<DocumentSourcesChecker>();
builder.Services.AddSingleton<DocumentTools>();
builder.Services.AddSingleton<WhiteboardAgents>();
builder.Services.AddSingleton<WhiteboardPictures>();
builder.Services.AddSingleton<WhiteboardTools>();
builder.Services.AddSingleton(VoiceOptions.From(builder.Configuration));
builder.Services.AddSingleton<IInlineProjection, DirectoryProjection>();        // projections run in this order, inside the transaction that appended the event
builder.Services.AddSingleton<IInlineProjection, ProjectProjection>();
builder.Services.AddSingleton<IInlineProjection, WhoAgentsTakeWorkFrom>();    // Agents' view of who each agent takes work from
builder.Services.AddSingleton<IInlineProjection, ThreadProjection>();
builder.Services.AddSingleton<IInlineProjection, ThreadsToArchive>();         // Conversation's Threads to archive, which the archive timers work through
builder.Services.AddSingleton<IInlineProjection, TaskStates>();               // Agents' task states, after the thread's own tables
builder.Services.AddSingleton<IInlineProjection, SandboxProjection>();
builder.Services.AddSingleton<IInlineProjection, ArtifactProjection>();
builder.Services.AddSingleton<IInlineProjection, CanvasHistory>();           // Artifacts' canvas history, before Canvas state (which empties a deleted channel's canvases)
builder.Services.AddSingleton<IInlineProjection, CanvasProjection>();
builder.Services.AddSingleton<IInlineProjection, CanvasPackageProjection>();
builder.Services.AddSingleton<IInlineProjection, ConnectionPackageProjection>();
builder.Services.AddSingleton<IInlineProjection, ConnectionServiceProjection>();
builder.Services.AddSingleton<IInlineProjection, CanvasActionProjection>();
builder.Services.AddSingleton<IInlineProjection, CanvasServiceProjection>();
builder.Services.AddSingleton<IInlineProjection, ConnectionProjection>();
builder.Services.AddSingleton<IInlineProjection, AccessProjection>();
builder.Services.AddSingleton<IInlineProjection, ModelProviderProjection>();
builder.Services.AddSingleton<IInlineProjection, HostingProjection>();
builder.Services.AddSingleton<IInlineProjection, ServiceProjection>();
builder.Services.AddSingleton<IInlineProjection, LaterProjection>();
builder.Services.AddSingleton<IInlineProjection, DraftReplyProjection>();     // Conversation's draft replies, from a person's own stream
builder.Services.AddSingleton<IInlineProjection, DirectProjection>();
builder.Services.AddSingleton<IInlineProjection, SideReadProjection>();       // side conversations: how far each one's agent read the thread it's about
builder.Services.AddSingleton<IInlineProjection, FileProjection>();
builder.Services.AddSingleton<IInlineProjection, CustomEmojiProjection>();
builder.Services.AddSingleton<IInlineProjection, MemoryProjection>();        // Agents' memory: layers, days of use (from TaskAccepted), what harness sessions started with
builder.Services.AddHostedService<ForgetPeopleWhoLeft>();                     // Agents' memory: whenever a person leaves, forget their memory and delete its texts
builder.Services.AddHostedService<SuggestForLumenLabs>();                     // Agents' memory: whenever the same lesson is saved in two projects, suggest it for the server's memory
builder.Services.AddSingleton<IInlineProjection, AutomationProjection>();     // Automations: automations, their to-do and run states
builder.Services.AddSingleton<IInlineProjection, LibraryProjection>();        // Library: project libraries and who holds the librarian role
builder.Services.AddSingleton<IInlineProjection, CardSources>();              // Library: cards' sources and the posts facts cite; withdrawals due
builder.Services.AddSingleton<IEventStore, SqliteEventStore>();
builder.Services.AddSingleton<IAsyncProjection, AuditProjection>();          // async projections: after the commit, from a checkpoint, rebuildable from zero
builder.Services.AddSingleton<IAsyncProjection, UnreadProjection>();
builder.Services.AddSingleton<IAsyncProjection, ActivityProjection>();
builder.Services.AddSingleton<IAsyncProjection, SearchProjection>();
builder.Services.AddSingleton<IAsyncProjection, RefusalProjection>();
builder.Services.AddSingleton<IAsyncProjection, CanvasReadProjection>();
builder.Services.AddSingleton<IAsyncProjection, CatalogueProjection>();     // Library: the catalogue of cards, rebuildable from library-{project}
builder.Services.AddSingleton<ProjectionRunner>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ProjectionRunner>());
builder.Services.AddSingleton<LiveQueue>();
builder.Services.AddSingleton<ThreadViews>();
builder.Services.AddHostedService<LivePublisher>();
builder.Services.AddSingleton<RunnerRegistry>();
builder.Services.AddSingleton<PoolRegistry>();
builder.Services.AddSingleton<SandboxRegistry>();
builder.Services.AddSingleton<Sandboxes>();
builder.Services.AddSingleton<ArchiveTimers>();
builder.Services.AddSingleton<FilingRoundTimer>();                              // Library: an hourly filing round per audience with sources waiting
builder.Services.AddHostedService(sp => sp.GetRequiredService<FilingRoundTimer>());
builder.Services.AddHostedService<SandboxReaper>();
if (int.TryParse(builder.Configuration["COWORK_POOL_GRACE_SECONDS"], out var graceSeconds) && graceSeconds > 0) Sandboxes.PoolGrace = TimeSpan.FromSeconds(graceSeconds);
// model providers: any number, each of one kind behind IModelProviderKind; the gateway forwards a team agent's calls to its own provider
var modelHttp = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan };
// your Copilot plan on this machine: the sign-in OpenCode keeps there (COWORK_COPILOT_AUTH), and GitHub's API (COWORK_COPILOT_GITHUB_API: a stand-in)
builder.Services.AddSingleton(sp => new CopilotSignIn(modelHttp, sp.GetRequiredService<ILoggerFactory>().CreateLogger("CoWork.Server.ModelProviders"),
    builder.Configuration["COWORK_COPILOT_AUTH"], builder.Configuration["COWORK_COPILOT_GITHUB_API"]));
builder.Services.AddSingleton(sp => new ModelProviderKinds(ModelProviderKinds.BuiltIn(modelHttp, sp.GetRequiredService<CopilotSignIn>(), builder.Configuration)));
builder.Services.AddSingleton<ModelProviders>();
builder.Services.AddSingleton<Gateway>();
builder.Services.AddSingleton<Mcp>();
// files beside the database: under the data directory (beside the database when only COWORK_DB is given)
var filesDir = builder.Configuration["COWORK_DATA"] ?? (builder.Configuration["COWORK_DB"] is not null ? Path.GetDirectoryName(Path.GetFullPath(dbPath))! : dataDir);
// Library: the embedding model the server runs for cards' and documents' vectors (COWORK_LIBRARY__VECTORS=off: words alone), and the vectoriser
// that loads it and makes the vectors the catalogue and the search index are missing
builder.Services.AddSingleton(VectorOptions.From(builder.Configuration, filesDir));
builder.Services.AddSingleton<Vectors>();
builder.Services.AddSingleton<VectorFiller>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<VectorFiller>());
// the key ring that encrypts the server's secrets and signs the sign-in cookie: files under the data directory, never in the database, so a copy
// of the database alone gives no secret away. Keys are only ever added, so an older copy of the database put back still decrypts.
var keyRing = KeyRing.Path(builder.Configuration, filesDir);
builder.Services.AddDataProtection().SetApplicationName("cowork").PersistKeysToFileSystem(KeyRing.Folder(keyRing));
builder.Services.AddSingleton<ServerSecrets>();
// the updater's own token: written to the data folder at start if missing, readable only by the server's user; the server keeps its hash (Hosting)
builder.Services.AddSingleton(sp => new UpdaterToken(builder.Configuration["COWORK_UPDATER_TOKEN"] ?? Path.Combine(filesDir, CoWork.Contracts.UpdaterProtocol.TokenFile),
    sp.GetRequiredService<ILogger<UpdaterToken>>()));
// artifacts: the bytes under the data directory
builder.Services.AddSingleton(ArtifactOptions.From(builder.Configuration, filesDir));
builder.Services.AddSingleton<ArtifactStore>();
builder.Services.AddSingleton<ArtifactSigner>();
builder.Services.AddSingleton<Artifacts>();
// the canvas registry: every canvas kind behind ICanvasKind (the built-in Artifact kind, and the frame kinds of the canvas packages that ship
// with CoWork), the Canvas kinds view, and the commands on a canvas
builder.Services.AddSingleton<ICanvasKind, ArtifactCanvas>();
// slice 4: the built-in kinds that show an agent's workspace, from its runner (the Workspace view)
builder.Services.AddSingleton<WorkspaceViews>();
builder.Services.AddSingleton<WorkspaceCanvasesLive>();
builder.Services.AddSingleton<ICanvasKind, ChangesCanvas>();
builder.Services.AddHttpForwarder();
builder.Services.AddSingleton(sp => PreviewOptions.From(builder.Configuration));
builder.Services.AddSingleton<PreviewTunnels>();
builder.Services.AddSingleton<Previews>();
builder.Services.AddSingleton<ICanvasKind, PreviewCanvas>();
builder.Services.AddSingleton(sp => new CanvasPackages(CanvasPackages.ReadShipped(), sp.GetRequiredService<Db>(), sp.GetRequiredService<ArtifactStore>(), sp.GetRequiredService<IEventStore>()));
builder.Services.AddSingleton<CanvasPackageCommands>();
builder.Services.AddSingleton(sp => new CanvasRegistry(sp.GetServices<ICanvasKind>(), sp.GetRequiredService<CanvasPackages>()));
builder.Services.AddSingleton<CanvasKinds>();
builder.Services.AddSingleton<Canvases>();
// writing together: the Document kind, whose state is shared (a Yjs document), and Edit document's live documents and batches
builder.Services.AddSingleton<ICanvasKind, DocumentCanvas>();
builder.Services.AddSingleton<ICanvasKind, WhiteboardCanvas>();
builder.Services.AddSingleton<SharedDocuments>();
builder.Services.AddHostedService<SharedDocumentsRecorder>();
// slice 5: actions on canvases (Request action, Raise ask, Start action, Record action outcome) and the Run action automation
builder.Services.AddSingleton<CanvasActions>();
// slice 5: canvas services, a package's own process that connects out to /hubs/canvas (the canvas protocol, CoWork.Contracts/CanvasProtocol.cs)
builder.Services.AddSingleton<CanvasServices>();
builder.Services.AddHostedService<CanvasServiceGrace>();
if (int.TryParse(builder.Configuration["COWORK_CANVAS_SERVICE_GRACE_SECONDS"], out var serviceGrace) && serviceGrace > 0) CanvasServices.Grace = TimeSpan.FromSeconds(serviceGrace);
builder.Services.AddSingleton<RunAction>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<RunAction>());
if (int.TryParse(builder.Configuration["COWORK_CANVAS_ACT_WAIT_SECONDS"], out var actWait) && actWait > 0) CanvasTools.ActWait = TimeSpan.FromSeconds(actWait);
builder.Services.AddSingleton<CanvasTools>();
builder.Services.AddSingleton<CanvasFrames>();
builder.Services.AddSingleton<PackageViewers>();
builder.Services.AddSingleton<Delivery>();          // Runners: Send prompt
builder.Services.AddSingleton<Dispatcher>();
builder.Services.AddSingleton<EndHarnessSessions>();  // Runners: End harness sessions (an archived thread's, on a personal agent's runner)
builder.Services.AddHostedService(sp => sp.GetRequiredService<EndHarnessSessions>());
// Connections: the company's accounts in outside services, every service a connection kind behind IConnectionKind (GitHub's app built in;
// every other service a connection package's kind, Linear's shipping with CoWork)
builder.Services.AddHttpClient();
builder.Services.AddSingleton<ConnectionSecrets>();
builder.Services.AddSingleton(GitHubOptions.From(builder.Configuration));
builder.Services.AddSingleton<IConnectionKind, GitHubConnections>();
// connection services (connection packages, slice 2): a service package's own process, which connects out to /hubs/connections (the connection
// protocol, CoWork.Contracts/ConnectionProtocol.cs)
builder.Services.AddSingleton<ConnectionServices>();
builder.Services.AddHostedService<ConnectionServiceGrace>();
if (int.TryParse(builder.Configuration["COWORK_CONNECTION_SERVICE_GRACE_SECONDS"], out var connectionServiceGrace) && connectionServiceGrace > 0)
    ConnectionServices.Grace = TimeSpan.FromSeconds(connectionServiceGrace);
builder.Services.AddSingleton(sp => new ConnectionPackages(ConnectionPackages.ReadShipped(), sp.GetRequiredService<ConnectionSecrets>(),
    sp.GetRequiredService<IHttpClientFactory>(), builder.Configuration, sp.GetRequiredService<Db>(), sp.GetRequiredService<IEventStore>(),
    sp.GetRequiredService<ConnectionServices>()));
builder.Services.AddSingleton<ConnectionPackageCommands>();
builder.Services.AddSingleton<ConnectionKinds>();
builder.Services.AddSingleton<ConnectionReach>();
builder.Services.AddSingleton<TaskAccess>();
builder.Services.AddSingleton<CredentialBroker>();
builder.Services.AddSingleton<GitProxy>();
builder.Services.AddSingleton<ToolGateway>();
builder.Services.AddSingleton<AccessTools>();
builder.Services.AddHostedService<AccessAutomations>();
builder.Services.AddSingleton<WithdrawOnRemoval>();                            // Library's automations: a source goes away, its card is withdrawn at once;
builder.Services.AddHostedService(sp => sp.GetRequiredService<WithdrawOnRemoval>());
builder.Services.AddSingleton<FlagStaleFacts>();                               // and facts nobody has touched in six months are flagged
builder.Services.AddHostedService(sp => sp.GetRequiredService<FlagStaleFacts>());
// Identity: services, callers that are neither people nor agents (CI jobs), known by an OIDC issuer and the claims to match
builder.Services.AddHttpClient(ServiceTokens.HttpClientName, h => h.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddSingleton<ServicePresets>();
builder.Services.AddSingleton<ServiceTokens>();
builder.Services.AddSingleton<Services>();
builder.Services.AddSingleton<SendWhatsDue>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SendWhatsDue>());
// Automations: work that starts without a mention (its clock: the hourly limit, the grouping window, how long runs are kept)
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Automations>();
builder.Services.AddSingleton<AutomationRuns>();
builder.Services.AddSingleton<Hooks>();
builder.Services.AddSingleton<Forms>();
builder.Services.AddSingleton<AutomationReplay>();
if (builder.Configuration["COWORK_WEBHOOK_RETRY_MINUTES"] is { } retries && retries.Split(',') is [var first, var second]
    && double.TryParse(first, System.Globalization.CultureInfo.InvariantCulture, out var f1) && double.TryParse(second, System.Globalization.CultureInfo.InvariantCulture, out var f2))
    (AutomationRuns.FirstRetry, AutomationRuns.SecondRetry) = (TimeSpan.FromMinutes(f1), TimeSpan.FromMinutes(f2));
// outgoing webhooks: never follow a redirect (it could lead off the allowed hosts)
builder.Services.AddHttpClient(AutomationRuns.OutgoingClient, h => h.Timeout = TimeSpan.FromSeconds(10)).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHostedService<AutomationWork>();
var sso = SsoOptions.From(builder.Configuration);
builder.Services.AddSingleton(sso);
builder.Services.AddSignalR().AddHubOptions<AppHub>(o =>
{
    // an edit of a shared document (up to 256 KB, in base64) rides on one message; a bigger one would close the connection before the server could
    // refuse it in words, so a browser never sends one (OpenDocument tells it the most)
    o.MaximumReceiveMessageSize = 512 * 1024;
}).AddHubOptions<RunnerHub>(o =>
{
    // a runner that dies hard (or whose connection is dropped silently, e.g. behind a port proxy) is noticed within seconds
    o.KeepAliveInterval = TimeSpan.FromSeconds(3);
    o.ClientTimeoutInterval = TimeSpan.FromSeconds(10);
    o.MaximumReceiveMessageSize = 1024 * 1024;       // a tool's output (up to 64 kB) rides on one message
    o.AddFilter<DroppedConnectionLog>();
}).AddHubOptions<PoolHub>(o =>
{
    o.KeepAliveInterval = TimeSpan.FromSeconds(3);
    o.ClientTimeoutInterval = TimeSpan.FromSeconds(10);
    o.AddFilter<DroppedConnectionLog>();
}).AddHubOptions<ConnectionHub>(o =>
{
    // a connection service is anyone's process on any SignalR client, pinging at its client's default (every 15 s): the hub waits twice that
    o.KeepAliveInterval = TimeSpan.FromSeconds(3);
    o.ClientTimeoutInterval = CoWork.Contracts.ConnectionProtocol.ClientTimeout;
    o.MaximumReceiveMessageSize = 2 * 1024 * 1024;      // a call's answer rides on one message
    o.AddFilter<DroppedConnectionLog>();
}).AddHubOptions<CanvasHub>(o =>
{
    // a canvas service is anyone's process on any SignalR client, pinging at its client's default (every 15 s): the hub waits twice that
    o.KeepAliveInterval = TimeSpan.FromSeconds(3);
    o.ClientTimeoutInterval = CoWork.Contracts.CanvasProtocol.ClientTimeout;
    o.MaximumReceiveMessageSize = 2 * 1024 * 1024;      // a state, up to a kind's most (1 MB), rides on one message
    o.AddFilter<DroppedConnectionLog>();
});
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);
builder.Services.AddAuthorization();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "cowork";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.ExpireTimeSpan = TimeSpan.FromDays(30);
        o.SlidingExpiration = true;
        o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
        o.Events.OnValidatePrincipal = async ctx =>
        {
            var id = long.Parse(ctx.Principal!.FindFirstValue(ClaimTypes.NameIdentifier)!);
            using var c = ctx.HttpContext.RequestServices.GetRequiredService<Db>().Open();
            if (!Access.IsActivePerson(c, id)) { ctx.RejectPrincipal(); await ctx.HttpContext.SignOutAsync(); }
        };
    })
    .AddSso(sso);

var app = builder.Build();
// what an older build kept in plain text is encrypted before anything reads it; a secret this key ring can't read is reported, not fatal
app.Services.GetRequiredService<ServerSecrets>().OnStart(db, keyRing);
// the artifact signing key is written, or closed to other users if an older build left it open, at start rather than on the first artifact
app.Services.GetRequiredService<ArtifactSigner>();
app.Services.GetRequiredService<UpdaterToken>();               // and so is the updater's token, so the updater can read it before its first report
app.Services.GetRequiredService<WorkspaceCanvasesLive>();      // keeps workspace canvases live: it listens to the event store from the start
app.Services.GetRequiredService<CanvasServices>();             // sends Open and Close to canvas services: it listens to the event store from the start
if (!sso.Configured)
    app.Logger.LogWarning("Single sign-on isn't set up, so nobody can sign in: set COWORK_OIDC__AUTHORITY, COWORK_OIDC__CLIENTID and COWORK_OIDC__CLIENTSECRET");

// behind a reverse proxy that ends TLS (deploy/Caddyfile.example), the request was https: the provider's redirect URL and the cookies need to know
var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedProto };
forwarded.KnownIPNetworks.Clear(); forwarded.KnownProxies.Clear();       // the proxy is wherever compose puts it; only the scheme is taken from it
app.UseForwardedHeaders(forwarded);

// a preview's own host (COWORK_PREVIEW_ORIGIN, or *.localhost): relayed to the dev server in an agent's workspace, before anything of the app's
// (sign-in, files, routes) sees it
var previewHosts = app.Services.GetRequiredService<Previews>();
app.Use(async (ctx, next) =>
{
    if (previewHosts.Options.LabelOf(ctx.Request) is { } label) { await previewHosts.Serve(ctx, label); return; }
    await next();
});
app.UseWebSockets();           // a runner's preview tunnel (/api/runner/tunnels/{id})

// a server that kept its state in tables (before the events) is written down as events once, and checked, before anything else reads it
LegacyImporter.Run(db, app.Services.GetRequiredService<IEventStore>(), m => app.Logger.LogInformation("{Message}", m));

// a server that had people before the unread view existed: everything written so far counts as read, once
if (migrated.Any(m => m.EndsWith("005_views.sql")) && db.Open().Using(c => c.ExecuteScalar<int>("SELECT COUNT(*) FROM people") > 0))
    app.Services.GetRequiredService<IEventStore>().Append(new[] { new NewEvent("server", "UnreadBaselineSet", new { }) });

// a server that had mentions refused before requests existed: those stay private lines and make no requests, once
if (migrated.Any(m => m.EndsWith("020_mentions_that_cant_reach.sql")) && db.Open().Using(c => c.ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type IN ('WorkRefused', 'MentionUnreachable')") > 0))
    app.Services.GetRequiredService<IEventStore>().Append(new[] { new NewEvent("server", "RequestsBaselineSet", new { }) });

// a server that had projects with tools before account-wide existed: each gets its connections' account-wide resource, read, once
if (migrated.Any(m => m.EndsWith("039_account_wide.sql")))
    ProjectTools.GiveAccountWideToProjectsWithTools(app.Services.GetRequiredService<IEventStore>(), app.Services.GetRequiredService<ConnectionKinds>());

// a server that had threads before tasks: its task states are read from the log once (an agent in a thread is an accepted task)
if (migrated.Any(m => m.EndsWith("040_tasks.sql") || m.EndsWith("041_take_reply.sql")))
    app.Services.GetRequiredService<IEventStore>().Replay(app.Services.GetServices<IInlineProjection>().OfType<TaskStates>().Single(), "tasks", "task_threads");

// a server that had canvases before canvas history: their versions are read from the log once
if (migrated.Any(m => m.EndsWith("053_canvas_history.sql")))
{
    app.Services.GetRequiredService<IEventStore>().Replay(app.Services.GetServices<IInlineProjection>().OfType<CanvasHistory>().Single(), "canvas_history");
    // (replayed alone, a deleted channel's canvases were already gone: their versions go too)
    db.Open().Using(c => c.Execute("DELETE FROM canvas_history WHERE canvas_id NOT IN (SELECT id FROM canvases)"));
}

// a server that had team agents and projects before the Library: its view of them is read from the log once
if (migrated.Any(m => m.EndsWith("058_library.sql")))
    app.Services.GetRequiredService<IEventStore>().Replay(app.Services.GetServices<IInlineProjection>().OfType<LibraryProjection>().Single(), "libraries", "library_team_agents", "library_enabled");

// a server that had cards before withdrawing (Library, slice 6): Card sources is read from the log once, and a post redacted since then
// withdraws its card
if (migrated.Any(m => m.EndsWith("066_library_withdraw.sql") || m.EndsWith("071_library_card_sources.sql")))
    app.Services.GetRequiredService<IEventStore>().Replay(app.Services.GetServices<IInlineProjection>().OfType<CardSources>().Single(), CardSources.Tables);

// a server that had libraries before filing: its filing queue, and the facts and topics the librarian's commands decide from, are read from the log
// once (Library, slices 4 and 5), with Project libraries, which the queue reads as each event comes
if (migrated.Any(m => m.EndsWith("070_library_filing.sql")))
    app.Services.GetRequiredService<IEventStore>().Replay(app.Services.GetServices<IInlineProjection>().OfType<LibraryProjection>().Single(),
        "libraries", "library_team_agents", "library_enabled", "filing_queue", "library_topics", "library_topic_changes", "library_channels", "filing_rounds");

// a server that had threads before the archive timers: Threads to archive is read from the log once (thread archive, slice 4); the timers then
// archive its old done and quiet threads, a round at a time
if (migrated.Any(m => m.EndsWith("059_threads_to_archive.sql")))
    app.Services.GetRequiredService<IEventStore>().Replay(app.Services.GetServices<IInlineProjection>().OfType<ThreadsToArchive>().Single(), "threads_to_archive");

// Start server (Hosting): the server says when it starts on a version it hasn't run before
Hosting.StartServer(app.Services.GetRequiredService<IEventStore>(), app.Services.GetRequiredService<CoWork.Contracts.BuildVersion>());

// a turn that started and never ended was cut off by a crash or a restart: the thread says so
app.Services.GetRequiredService<Dispatcher>().RecoverInterruptedTurns();

// runners, sandboxes, pools and canvas services authenticate with a token, stored only as a hash. Each kind of token opens one door: a personal
// agent's runner token and a sandbox's thread token the runner hub (the thread token for its own thread only), a pool's token the pool hub, a
// canvas service's token the canvas hub (for its own package). The gateway checks thread tokens itself.
app.Use(async (ctx, next) =>
{
    var runner = ctx.Request.Path.StartsWithSegments("/hubs/runner");
    var pool = ctx.Request.Path.StartsWithSegments("/hubs/pool");
    var canvasService = ctx.Request.Path.StartsWithSegments(CoWork.Contracts.CanvasProtocol.Hub);
    var connectionService = ctx.Request.Path.StartsWithSegments(CoWork.Contracts.ConnectionProtocol.Hub);
    if (runner || pool || canvasService || connectionService)
    {
        var h = ctx.Request.Headers.Authorization.ToString();
        var token = h.StartsWith("Bearer ") ? h[7..] : ctx.Request.Query["access_token"].ToString();
        var ok = false;
        if (!string.IsNullOrEmpty(token))
        {
            using var c = ctx.RequestServices.GetRequiredService<Db>().Open();
            var hash = Tokens.Hash(token);
            if (runner)
            {
                if (RunnerTokens.Find(c, hash) is { } agentId)
                { ctx.Items["agentId"] = agentId; ctx.Items["runnerTokenHash"] = hash; ok = true; }
                else if (ThreadTokens.Find(c, hash) is { } t)
                { ctx.Items["agentId"] = t.AgentId; ctx.Items["threadId"] = t.ThreadId; ctx.Items["sandboxId"] = t.SandboxId; ok = true; }
            }
            else if (connectionService)
            {
                if (c.QueryFirstOrDefault<string?>("SELECT s.package_id FROM connection_service_secrets s JOIN connection_packages p ON p.id=s.package_id WHERE s.token_hash=@hash AND p.status='installed'", new { hash }) is { } package)
                { ctx.Items["connectionPackage"] = package; ok = true; }
            }
            else if (canvasService)
            {
                if (c.QueryFirstOrDefault<string?>("SELECT s.package_id FROM canvas_service_secrets s JOIN canvas_packages p ON p.id=s.package_id WHERE s.token_hash=@hash AND p.status='installed'", new { hash }) is { } package)
                { ctx.Items["canvasPackage"] = package; ok = true; }
            }
            else if (c.QueryFirstOrDefault<long?>("SELECT ps.pool_id FROM pool_secrets ps JOIN pools p ON p.id=ps.pool_id WHERE ps.token_hash=@hash AND p.removed=0", new { hash }) is { } poolId)
            { ctx.Items["poolId"] = poolId; ok = true; }
        }
        if (!ok) { ctx.Response.StatusCode = 401; return; }
    }
    await next();
});

app.UseAuthentication();
app.UseAuthorization();

var wwwroot = Path.Combine(app.Environment.ContentRootPath, "wwwroot");
if (Directory.Exists(wwwroot))
{
    var fp = new PhysicalFileProvider(wwwroot);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fp });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = fp });
}

app.MapHub<AppHub>("/hubs/app");
app.MapHub<RunnerHub>("/hubs/runner");
app.MapHub<PoolHub>("/hubs/pool");
app.MapHub<CanvasHub>(CoWork.Contracts.CanvasProtocol.Hub);
app.MapHub<ConnectionHub>(CoWork.Contracts.ConnectionProtocol.Hub);
Gateway.Map(app);
Mcp.Map(app);
Artifacts.Map(app);
CanvasApi.Map(app);
PreviewTunnels.Map(app);
CanvasFrames.Map(app);
CanvasPackagesApi.Map(app);
ConnectionPackagesApi.Map(app);
ProjectCanvases.Map(app);
Connections.Map(app);
ProjectTools.Map(app);
GitProxy.Map(app);
ToolGateway.Map(app);
HostingApi.Map(app);
ServicesApi.Map(app);
AutomationsApi.Map(app);
MemoryApi.Map(app);
LibraryApi.Map(app);
DraftReplies.Notify(app);
Api.Map(app);
app.MapFallback(async ctx =>
{
    if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/hubs") || ctx.Request.Path.StartsWithSegments("/gateway") || ctx.Request.Path.StartsWithSegments("/git")) { ctx.Response.StatusCode = 404; return; }
    var index = Path.Combine(wwwroot, "index.html");
    if (!File.Exists(index)) { ctx.Response.StatusCode = 404; await ctx.Response.WriteAsync("The web app isn't built. Run `bun run build` in web/."); return; }
    ctx.Response.ContentType = "text/html";
    await ctx.Response.SendFileAsync(index);
});

app.Run();

public partial class Program { }

static class DbExtensions { public static T Using<T>(this Microsoft.Data.Sqlite.SqliteConnection c, Func<Microsoft.Data.Sqlite.SqliteConnection, T> f) { using (c) return f(c); } }
