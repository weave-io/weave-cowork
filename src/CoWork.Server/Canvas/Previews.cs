using Microsoft.AspNetCore.SignalR;
using CoWork.Contracts;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dapper;
using Yarp.ReverseProxy.Forwarder;

namespace CoWork.Server;

/// <summary>
/// Where previews are served (decided 13 December 2026): each on a host of its own, never the app's or the artifacts'. COWORK_PREVIEW_ORIGIN is a
/// wildcard origin, <c>https://*.cowork-preview.example</c> (wildcard DNS and a wildcard certificate, best on a domain apart from CoWork's, so a
/// preview's page can't set cookies on CoWork's), and each preview's host is a signed label under it. Unset, a preview is served at
/// <c>{label}.localhost</c> on the port the app was reached on: browsers resolve *.localhost to this machine, so it works on a dev machine and in
/// CI, and only there.
/// </summary>
public sealed record PreviewOptions(string? Scheme, string? Suffix, int? Port)
{
    public bool Configured => Suffix is not null;

    public static PreviewOptions From(IConfiguration cfg, ILogger? log = null)
    {
        var o = cfg["COWORK_PREVIEW_ORIGIN"]?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(o)) return new(null, null, null);
        var m = Regex.Match(o, @"^(https?)://\*(\.[a-z0-9.-]+?)(?::(\d+))?$", RegexOptions.IgnoreCase);
        if (!m.Success) { log?.LogWarning("COWORK_PREVIEW_ORIGIN is a wildcard origin like https://*.cowork-preview.example; {Value} isn't, so previews use *.localhost", o); return new(null, null, null); }
        return new(m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value.ToLowerInvariant(), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : null);
    }

    /// <summary>A preview's address for a label, as reached from the app at <paramref name="app"/>.</summary>
    public string AddressFor(string label, HttpRequest app) => Configured
        ? $"{Scheme}://{label}{Suffix}{(Port is { } p ? $":{p}" : "")}"
        : $"{app.Scheme}://{label}.localhost{(app.Host.Port is { } port ? $":{port}" : "")}";

    /// <summary>Whether a preview can be shown to someone who reached the app at <paramref name="app"/>: with a wildcard origin set, always;
    /// without one, only on this machine (localhost, a *.localhost name, a loopback address), since *.localhost resolves to the browser's own
    /// machine.</summary>
    public bool Reachable(HttpRequest app)
    {
        if (Configured) return true;
        var host = app.Host.Host.ToLowerInvariant();
        return host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal)
            || (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out var ip) && System.Net.IPAddress.IsLoopback(ip));
    }

    public const string NeedsOrigin = "Preview needs a host name for previews on this server: an admin sets COWORK_PREVIEW_ORIGIN, a wildcard like https://*.cowork-preview.example (the README says how).";

    /// <summary>The label of a request to a preview host, or null for anything else (the app, the artifacts).</summary>
    public string? LabelOf(HttpRequest r)
    {
        var host = r.Host.Host.ToLowerInvariant();
        var suffix = Suffix ?? ".localhost";
        if (!host.EndsWith(suffix, StringComparison.Ordinal) || host.Length == suffix.Length) return null;
        if (Port is { } p && r.Host.Port != p) return null;
        var label = host[..^suffix.Length];
        return label.Contains('.') ? null : label;
    }
}

/// <summary>What a preview is now: its address for this person (signed, 30 minutes), and what the dev server answered, or who it waits for, or
/// why nothing shows.</summary>
public sealed record PreviewAnswer(string? Address, long? Expires, int? Status, string? Title, string? WaitingFor, string? Problem);

/// <summary>
/// Preview's relay (pluggable canvas, slice 4): a request to a preview's host goes to the dev server in the agent's workspace, through the
/// server and the runner's tunnel (<see cref="PreviewTunnels"/>), and back. The host's label is signed for one canvas and one person, for 30
/// minutes; every request checks it, that the canvas is an open Preview, and that the person still sees its thread (cached a few seconds), so
/// someone who loses the thread loses the preview. The dev server sees an ordinary request to localhost:{port} (Host, Origin and Referer say
/// so), without CoWork's cookie; WebSocket upgrades pass through (hot reload). Nothing is recorded.
/// </summary>
public sealed class Previews
{
    public static TimeSpan AccessCache = TimeSpan.FromSeconds(5);
    public static TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10);

    private readonly Db _db;
    private readonly PreviewTunnels _tunnels;
    private readonly WorkspaceViews _views;
    private readonly ArtifactSigner _signer;
    private readonly PreviewOptions _opts;
    private readonly ArtifactOptions _artifacts;
    private readonly IHttpForwarder _forwarder;
    private readonly ILogger<Previews> _log;
    private readonly ConcurrentDictionary<(long Thread, long Agent, int Port), HttpMessageInvoker> _invokers = new();
    private readonly ConcurrentDictionary<(long Canvas, long Member), (bool Ok, long At)> _access = new();

    private readonly IHubContext<RunnerHub> _hub;

    public Previews(Db db, PreviewTunnels tunnels, WorkspaceViews views, ArtifactSigner signer, PreviewOptions opts, ArtifactOptions artifacts, IHttpForwarder forwarder,
        IHubContext<RunnerHub> hub, ILogger<Previews> log)
    {
        _db = db; _tunnels = tunnels; _views = views; _signer = signer; _opts = opts; _artifacts = artifacts; _forwarder = forwarder; _hub = hub; _log = log;
    }

    public PreviewOptions Options => _opts;

    /// <summary>One canvas's target: whose workspace, which port and path.</summary>
    public sealed record Target(long CanvasId, long ThreadId, long ChannelId, long AgentId, int Port, string Path);

    public static Target? TargetOf(CanvasRow row) =>
        row.Kind != PreviewCanvas.Id || JsonNode.Parse(row.Input) is not JsonObject input || (int?)input["port"] is not { } port ? null
            : new(row.Id, row.ThreadId, row.ChannelId, row.OpenedBy, port, (string?)input["path"] ?? "/");

    /// <summary>A connection pool per target: each new connection is a tunnel.</summary>
    HttpMessageInvoker Invoker(Target t) => _invokers.GetOrAdd((t.ThreadId, t.AgentId, t.Port), k => new HttpMessageInvoker(new SocketsHttpHandler
    {
        UseProxy = false, AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None, UseCookies = false, ActivityHeadersPropagator = null,
        ConnectTimeout = PreviewTunnels.OpenTimeout + TimeSpan.FromSeconds(5),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30), PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        ConnectCallback = async (_, ct) => await _tunnels.Open(k.Thread, k.Agent, k.Port, ct),
    }));

    /// <summary>The preview as <paramref name="member"/> sees it now: its address, and what the dev server answers at its path.</summary>
    public async Task<PreviewAnswer> Look(Target t, long member, HttpRequest app)
    {
        if (!_opts.Reachable(app)) return new(null, null, null, null, null, PreviewOptions.NeedsOrigin);
        var label = _signer.PreviewLabel(t.CanvasId, member);
        var address = _opts.AddressFor(label, app) + t.Path;
        var expires = _signer.VerifyPreview(label)!.Value.Expires;
        var (status, title, waiting, problem) = await Probe(t);
        return new(address, expires, status, title, waiting, problem);
    }

    public static TimeSpan ActTimeout = TimeSpan.FromSeconds(45);

    /// <summary>One of Preview's actions (read, click, screenshot), carried out by the runner that serves the agent in the thread, in a headless
    /// browser where the dev server is (the Workspace view's PreviewAct, version 3). A runner from before has no handler: it's told to update.</summary>
    public async Task<PreviewActed> Act(Target t, string action, string path, string? target, CancellationToken ct = default)
    {
        if (_views.Locate(t.ThreadId, t.AgentId) is not { } at) return new(false, "That agent is no longer on this server.");
        if (at.Connection is null) return new(false, $"Waiting for {at.WaitingFor}: it can't reach the dev server now. Try again once it's back.");
        var w = at.Workspace;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(ActTimeout);
            return await _hub.Clients.Client(at.Connection).InvokeAsync<PreviewActed>(WorkspaceView.PreviewAct,
                new PreviewAct(t.ThreadId, t.Port, path, action, target, w.ProjectId, w.ThreadWorkspace, w.AgentFolder), cts.Token);
        }
        catch (OperationCanceledException) { return new(false, $"The runner didn't answer within {ActTimeout.TotalSeconds:0} seconds. Try again."); }
        catch (Exception e)
        {
            _log.LogInformation("preview {Action} on canvas {Canvas}: {Message}", action, t.CanvasId, e.Message);
            return new(false, "This agent's runner can't act on a preview: it's older than this server. Update cowork-runner on its machine.");
        }
    }

    /// <summary>What the dev server answers at the target's path: its status and the page's title; or who it waits for; or why not.</summary>
    public async Task<(int? Status, string? Title, string? WaitingFor, string? Problem)> Probe(Target t)
    {
        if (!_views.Connected(t.ThreadId, t.AgentId)) return (null, null, _views.Locate(t.ThreadId, t.AgentId)?.WaitingFor ?? "its runner", null);
        try
        {
            using var cts = new CancellationTokenSource(ProbeTimeout);
            using var req = new HttpRequestMessage(HttpMethod.Get, $"http://localhost:{t.Port}{t.Path}");
            req.Headers.Accept.ParseAdd("text/html");
            using var res = await Invoker(t).SendAsync(req, cts.Token);
            string? title = null;
            if (res.Content.Headers.ContentType?.MediaType == "text/html")
            {
                var buf = new byte[64 * 1024];
                await using var body = await res.Content.ReadAsStreamAsync(cts.Token);
                var n = await body.ReadAtLeastAsync(buf, buf.Length, throwOnEndOfStream: false, cts.Token);
                var m = Regex.Match(Encoding.UTF8.GetString(buf, 0, n), @"<title[^>]*>\s*(.*?)\s*</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (m.Success) title = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            }
            return ((int)res.StatusCode, title is { Length: > 120 } ? title[..120] + "…" : title, null, null);
        }
        catch (Exception e) when (Inner<PreviewWaitingException>(e) is { } w) { return (null, null, w.WaitingFor, null); }
        catch (Exception e) when (Inner<PreviewRefusedException>(e) is { } r) { return (null, null, null, r.Message); }
        catch (Exception e) { return (null, null, null, $"localhost:{t.Port} didn't answer: {e.Message}"); }
    }

    static T? Inner<T>(Exception? e) where T : Exception
    {
        for (; e is not null; e = e.InnerException) if (e is T t) return t;
        return null;
    }

    /// <summary>A request to a preview's host: checked, then relayed to the dev server.</summary>
    public async Task Serve(HttpContext ctx, string label)
    {
        if (_signer.VerifyPreview(label) is not { } token) { await Gone(ctx, "This preview's address isn't valid any more. Reload it from the canvas in CoWork."); return; }
        var t = Allowed(token.CanvasId, token.MemberId);
        if (t is null) { await Gone(ctx, "There's no preview here for you."); return; }
        var error = await _forwarder.SendAsync(ctx, $"http://localhost:{t.Port}", Invoker(t), new ForwarderRequestConfig { ActivityTimeout = TimeSpan.FromMinutes(10) }, new ToTheDevServer(t.Port, _artifacts.AppOrigin));
        if (error != ForwarderError.None && !ctx.Response.HasStarted)
        {
            var e = ctx.Features.Get<IForwarderErrorFeature>()?.Exception;
            var why = Inner<PreviewWaitingException>(e) is { } w ? $"Waiting for {w.WaitingFor}. The preview shows once it's back."
                : Inner<PreviewRefusedException>(e)?.Message ?? $"localhost:{t.Port} didn't answer.";
            await Gone(ctx, why, StatusCodes.Status502BadGateway);
        }
    }

    /// <summary>The canvas's target, if it's an open Preview and the person still sees its thread (cached for a few seconds).</summary>
    Target? Allowed(long canvasId, long member)
    {
        using var c = _db.Open();
        var row = Canvases.Find(c, canvasId);
        if (row is null || row.Status != "open" || TargetOf(row) is not { } t) return null;
        var now = Environment.TickCount64;
        if (!_access.TryGetValue((canvasId, member), out var a) || now - a.At > AccessCache.TotalMilliseconds)
            _access[(canvasId, member)] = a = (Access.CanSee(c, row.ChannelId, member), now);
        return a.Ok ? t : null;
    }

    static async Task Gone(HttpContext ctx, string why, int status = StatusCodes.Status404NotFound)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-store";
        await ctx.Response.WriteAsync($"<!doctype html><meta charset=utf-8><title>Preview</title><body style=\"font:14px system-ui,sans-serif;color:#6b6760;padding:24px\">{WebUtility.HtmlEncode(why)}</body>");
    }

    /// <summary>What the dev server is sent: a request to localhost:{port}, as a browser on that machine would send it, without CoWork's cookie.</summary>
    private sealed class ToTheDevServer(int port, string? appOrigin) : HttpTransformer
    {
        public override async ValueTask TransformRequestAsync(HttpContext ctx, HttpRequestMessage proxy, string destinationPrefix, CancellationToken ct)
        {
            await base.TransformRequestAsync(ctx, proxy, destinationPrefix, ct);
            var local = $"localhost:{port}";
            proxy.Headers.Host = local;
            if (proxy.Headers.Contains("Origin")) { proxy.Headers.Remove("Origin"); proxy.Headers.TryAddWithoutValidation("Origin", $"http://{local}"); }
            if (proxy.Headers.Referrer is { } r) proxy.Headers.Referrer = new UriBuilder(r) { Scheme = "http", Host = "localhost", Port = port }.Uri;
            if (proxy.Headers.TryGetValues("Cookie", out var cookies))
            {
                var kept = string.Join("; ", cookies.SelectMany(v => v.Split(';')).Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("cowork=", StringComparison.Ordinal)));
                proxy.Headers.Remove("Cookie");
                if (kept.Length > 0) proxy.Headers.TryAddWithoutValidation("Cookie", kept);
            }
        }

        public override async ValueTask<bool> TransformResponseAsync(HttpContext ctx, HttpResponseMessage? proxyResponse, CancellationToken ct)
        {
            var go = await base.TransformResponseAsync(ctx, proxyResponse, ct);
            // only CoWork frames a preview, when it knows its own origin; the dev server's own policy is kept beside it
            if (appOrigin is not null) ctx.Response.Headers.Append("Content-Security-Policy", $"frame-ancestors {appOrigin}");
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            return go;
        }
    }
}
