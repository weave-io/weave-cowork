using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CoWork.Contracts;
using Dapper;

namespace CoWork.Server;

/// <summary>
/// The tool gateway (Connections): each of the company's tool connections as an MCP server of its own at <c>/connections/{connection}/mcp</c>
/// (Streamable HTTP, JSON answers), in front of the tool's hosted MCP server. A sandbox's runner lists the project's tool connections in ACP
/// <c>session/new</c> beside CoWork's own tools, so the harness calls them as it would any MCP server; the pool host adds the thread token as the
/// request leaves through server.sock, and that token says which task is calling. The sandbox holds no tool credential. For each call it
/// <list type="bullet">
/// <item>asks the connection's kind what the call touches (decided 14 December 2026: tool scope per team, per tool kind): the teams it names,
/// and whether it writes (the tool's <c>readOnlyHint</c>, else the kind's list);</item>
/// <item>checks the task's access to each: the project's tools (standing access: read, and write where "Agents may write" is on) or what was
/// allowed for this task. With none it sends Request access (cause <c>gateway</c>): a team the project has is asked for a write, any other team
/// for read or write, and a team no connection reaches is refused. The call is then answered with an MCP tool error saying whom CoWork asked;</item>
/// <item>refuses a write it can't place in a team, and lets a read that names no team through only when the task may read some team, leaving
/// out of the result what names a team the task can't read;</item>
/// <item>adds who asked to what people read (a comment's body) and a short-lived company token on the way out, from the credential broker;</item>
/// <item>records every call: OutsideToolCalled (agent, on whose behalf, task, tool, teams, level, outcome; never its arguments), with a row in
/// the thread for what it did.</item>
/// </list>
/// </summary>
public sealed class ToolGateway(Db db, ConnectionKinds kinds, ConnectionReach reach, TaskAccess access, CredentialBroker broker, IEventStore store,
    IHttpClientFactory http, ILogger<ToolGateway> log)
{
    public const string Protocol = "2025-06-18";
    public static TimeSpan ToolsKeptFor = TimeSpan.FromMinutes(5);
    readonly ConcurrentDictionary<long, Upstream> _upstreams = new();

    sealed class Upstream
    {
        public string? Session;
        public JsonArray? Tools;
        public DateTime ToolsAt;
        public readonly SemaphoreSlim Starting = new(1, 1);
    }

    /// <summary>What the tool's own server answered with a JSON-RPC error.</summary>
    sealed class ToolServerError(string message) : Exception(message);

    public static void Map(WebApplication app)
    {
        app.MapPost("/connections/{id:long}/mcp", (long id, HttpContext ctx, ToolGateway g) => g.Handle(ctx, id));
        app.MapGet("/connections/{id:long}/mcp", () => Results.StatusCode(405));       // no server-sent stream: every answer comes back on its request
        app.MapDelete("/connections/{id:long}/mcp", () => Results.Ok());
    }

    /// <summary>The tool servers a sandbox's harness session gets for a thread in <paramref name="project"/>: each live tool connection the
    /// project has a tool from, named after its kind (linear, linear-2 …).</summary>
    public static ToolServer[]? ServersFor(IDecisionContext ctx, long project, ConnectionKinds kinds)
    {
        var servers = new List<ToolServer>();
        foreach (var (id, kind) in ctx.Query<(long Id, string Kind)>(@"SELECT DISTINCT k.id, k.kind FROM standing_tools s JOIN connections k ON k.id=s.connection_id
                WHERE s.project_id=@project AND k.removed_at IS NULL ORDER BY k.id", new { project }))
        {
            if (kinds.Find(kind) is not IToolKind k) continue;
            var name = k.Id; var n = 2;
            while (servers.Any(s => s.Name == name)) name = $"{k.Id}-{n++}";
            servers.Add(new ToolServer(name, $"/connections/{id}/mcp"));
        }
        return servers.Count == 0 ? null : servers.ToArray();
    }

    async Task Handle(HttpContext ctx, long connectionId)
    {
        ThreadTokenRow? task; ConnectionRow? connection; IToolKind? kind = null; KindSetup? setup = null;
        var bearer = ctx.Request.Headers.Authorization.ToString();
        using (var c = db.Open())
        {
            task = bearer.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? ThreadTokens.Find(c, Tokens.Hash(bearer[7..].Trim())) : null;
            connection = ConnectionKinds.Get(c, connectionId) is { RemovedAt: null } con ? con : null;
            if (connection is not null && kinds.Find(connection.Kind) is IToolKind k) { kind = k; setup = kinds.Setup(c, k); }
        }
        // never a 401: an MCP client would start signing in; the pool host adds the thread token to everything a sandbox sends
        if (task is null) { await Json(ctx, 403, new JsonObject { ["error"] = "CoWork's tool gateway serves the agents in sandboxes, and this request didn't come from one." }); return; }
        if (connection is null || kind is null || setup is null) { await Json(ctx, 404, new JsonObject { ["error"] = "This outside tool's connection was removed, or isn't set up on this server." }); return; }
        JsonNode? body;
        try { body = await JsonNode.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted); } catch (JsonException) { ctx.Response.StatusCode = 400; return; }
        var batch = body as JsonArray;
        var answers = new JsonArray();
        foreach (var msg in batch?.ToList() ?? [body])
            if (msg is JsonObject o && await Dispatch(task, connection, kind, setup, o, ctx.RequestAborted) is { } a) answers.Add(a);
        if (answers.Count == 0) { ctx.Response.StatusCode = 202; return; }
        await Json(ctx, 200, batch is null ? answers[0]!.DeepClone() : answers);
    }

    static async Task Json(HttpContext ctx, int status, JsonNode body)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json";
        await ctx.Response.WriteAsync(body.ToJsonString());
    }

    async Task<JsonObject?> Dispatch(ThreadTokenRow task, ConnectionRow con, IToolKind kind, KindSetup setup, JsonObject m, CancellationToken ct)
    {
        var id = m["id"]?.DeepClone();
        if (id is null) return null;                                             // a notification
        JsonObject Result(JsonNode r) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = r };
        JsonObject Error(int code, string message) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };
        switch ((string?)m["method"])
        {
            case "initialize":
                return Result(new JsonObject
                {
                    ["protocolVersion"] = (string?)m["params"]?["protocolVersion"] ?? Protocol,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = new JsonObject { ["name"] = kind.Id, ["version"] = "0.1" },
                    ["instructions"] = Instructions(kind),
                });
            case "ping": return Result(new JsonObject());
            case "tools/list":
                try { return Result(new JsonObject { ["tools"] = (await ToolsOf(kind, setup, con, ct)).DeepClone() }); }
                catch (Exception e) when (e is ConnectionException or ToolServerError) { return Error(-32603, $"CoWork couldn't list {kind.Name}'s tools: {e.Message}"); }
            case "tools/call":
                return Result(await Call(task, con, kind, setup, (string?)m["params"]?["name"] ?? "", m["params"]?["arguments"] as JsonObject ?? new JsonObject(), ct));
            default:
                return Error(-32601, "Method not found: " + (string?)m["method"]);
        }
    }

    public static string Instructions(IToolKind kind) =>
        $"{kind.Name}'s tools, through CoWork and as CoWork (the company's app): you hold no token and need none. The project's own {kind.ResourceNoun.Many} " +
        $"you read without asking; a write, or any other {kind.ResourceNoun.One}, asks whoever answers for you, and the call fails until they allow it: then end " +
        "your turn, and you get a message when they answer. Name what you work on by its identifier (an issue like LUM-142) or its " +
        $"{kind.ResourceNoun.One}, so CoWork can check it. CoWork adds a line saying who asked to what you write.";

    static JsonObject ToolError(string text) => new() { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }), ["isError"] = true };

    // ---- one call ----------------------------------------------------------------------------------------------------------------------------

    async Task<JsonObject> Call(ThreadTokenRow task, ConnectionRow con, IToolKind kind, KindSetup setup, string name, JsonObject args, CancellationToken ct)
    {
        string handle, company; bool resolved;
        using (var c = db.Open())
        {
            handle = c.ExecuteScalar<string?>("SELECT handle FROM members WHERE id=@a", new { a = task.AgentId }) ?? "the agent";
            company = c.ExecuteScalar<string?>("SELECT value FROM settings WHERE key='server_name'") ?? "the company";
            resolved = c.ExecuteScalar<long?>("SELECT resolved_at FROM threads WHERE root_id=@t", new { t = task.ThreadId }) is not null;
        }
        var through = $"{ProjectTools.Possessive(company)} {kind.Name}";
        bool? hint = null;
        try { hint = (await ToolsOf(kind, setup, con, ct)).OfType<JsonObject>().FirstOrDefault(t => (string?)t["name"] == name)?["annotations"]?["readOnlyHint"]?.GetValue<bool>(); }
        catch (Exception e) when (e is ConnectionException or ToolServerError or InvalidOperationException) { }
        var call = new ToolCall(name, args, hint);
        var scope = kind.Scope(call);
        var level = scope.Writes ? "write" : "read";
        JsonObject Refuse(string text, IReadOnlyList<Resource>? teams = null, string outcome = "refused") { Record(task, con, kind, call, teams ?? [], level, outcome); return ToolError(text); }

        if (resolved) return Refuse("This thread is resolved, so its task is over: CoWork sends nothing to " + kind.Name + " for it until someone reopens it.");
        IReadOnlyList<Resource>? reachable; string? error;
        using (var c = db.Open()) (reachable, error) = await reach.Get(c, kind, con, ct);
        if (reachable is null) return Refuse($"CoWork couldn't ask {kind.Name} which {kind.ResourceNoun.Many} it reaches ({error}). Try again in a minute.");

        // the teams the call names: each one the connection reaches, and this task's access to it
        var teams = new List<Resource>();
        foreach (var named in scope.Named)
        {
            if (kind.Resolve(named, reachable) is { } r) { if (!teams.Contains(r)) teams.Add(r); continue; }
            return Refuse($"{through} reaches no {kind.ResourceNoun.One} {named}, so nothing can reach it and CoWork didn't ask for it.");
        }
        if (scope.Writes && (teams.Count == 0 || scope.Unclear))
            return Refuse($"CoWork can't tell which {kind.Name} {kind.ResourceNoun.One} this would write to, so it didn't send it. Name the {kind.ResourceNoun.One}, " +
                "or what you change by its identifier (an issue like LUM-142), so CoWork can check this task's access to it.", teams);
        foreach (var team in teams.Where(t => !May(task, con.Id, t.Id, level)).ToList())
        {
            var text = kind.Text(call) is { Length: > 0 } t ? t.Length > 200 ? t[..200] + "…" : t : "";
            var outcome = access.RequestForCall(task.ThreadId, task.AgentId, new TaskAccess.Reached(con, kind, team), level, text, $"{handle} wants to {kind.Describe(call)} in {kind.Name}");
            if (outcome.Granted) continue;
            return Refuse(outcome.State == "asking" ? outcome.Text + " End your turn now rather than waiting: you get a message when they answer." : outcome.Text,
                teams, outcome.State == "asking" ? "asked" : "refused");
        }
        if (!scope.Writes && teams.Count == 0 && !MayReadAny(task, con.Id))
            return Refuse($"This task can't read any {kind.Name} {kind.ResourceNoun.One} yet. Name the {kind.ResourceNoun.One} you need, or an item in it by its identifier, and CoWork asks for it.");

        // on the way out: who asked, in what people read, and the company's token
        var sent = scope.Writes ? kind.Attribute(call, Line(task)) : args;
        JsonNode result;
        try { result = await Send(kind, setup, con, "tools/call", new JsonObject { ["name"] = name, ["arguments"] = sent.DeepClone() }, ct); }
        catch (Exception e) when (e is ConnectionException or ToolServerError)
        {
            log.LogWarning("tool gateway: {Kind} {Tool} for thread {Thread}: {Message}", kind.Name, name, task.ThreadId, e.Message);
            return Refuse(e is ToolServerError ? $"{kind.Name} said: {e.Message}" : e.Message, teams, "failed");
        }

        // on the way back: what names a team this task can't read is left out, or, when the whole answer is about one, asked for
        var leftOut = 0;
        if (result["content"] is JsonArray content)
            foreach (var item in content.OfType<JsonObject>().Where(i => (string?)i["type"] == "text").ToList())
            {
                var shown = kind.Filter((string?)item["text"] ?? "", reachable, id => May(task, con.Id, id, "read"));
                if (shown.RefusedFor.Count > 0 && reachable.FirstOrDefault(r => r.Id == shown.RefusedFor[0]) is { } other)
                {
                    var outcome = access.RequestForCall(task.ThreadId, task.AgentId, new TaskAccess.Reached(con, kind, other), "read", "", $"{handle} wants to read the {other.Name} {kind.ResourceNoun.One} in {kind.Name}");
                    var said = $"That is in {kind.Name}'s {other.Name} {kind.ResourceNoun.One}, which this task can't read. ";
                    return Refuse(said + (outcome.State == "asking" ? outcome.Text + " End your turn now rather than waiting: you get a message when they answer." : outcome.Text),
                        [.. teams, other], outcome.State == "asking" ? "asked" : "refused");
                }
                if (shown.RefusedFor.Count > 0) return Refuse($"That names a {kind.Name} {kind.ResourceNoun.One} this task can't read, and nothing reaches it.", teams);
                item["text"] = shown.Text; leftOut += shown.LeftOut;
            }
        if (leftOut > 0 && result["content"] is JsonArray more)
            more.Add(new JsonObject { ["type"] = "text", ["text"] = $"CoWork left out {leftOut} item{(leftOut == 1 ? "" : "s")} from {kind.ResourceNoun.Many} this task can't read. Name one to ask for it." });
        Record(task, con, kind, call, teams, level, (bool?)result["isError"] == true ? "failed" : "done");
        return result as JsonObject ?? new JsonObject { ["content"] = new JsonArray() };
    }

    /// <summary>Whether the task may use the resource at the level: the project's tools (read; write where "Agents may write" is on), or
    /// access granted in this task.</summary>
    bool May(ThreadTokenRow task, long connection, string resource, string level)
    {
        using var c = db.Open();
        return c.ExecuteScalar<int>(@"SELECT
              (SELECT COUNT(*) FROM standing_tools s JOIN channels ch ON ch.project_id=s.project_id JOIN threads th ON th.channel_id=ch.id
                WHERE th.root_id=@t AND s.connection_id=@connection AND s.resource=@resource AND (s.writes=1 OR @level='read'))
            + (SELECT COUNT(*) FROM task_access WHERE thread_id=@t AND agent_id=@a AND connection_id=@connection AND resource=@resource AND state='granted'
                AND task_over=0 AND connection_gone=0 AND (level='write' OR @level='read'))",
            new { t = task.ThreadId, a = task.AgentId, connection, resource, level }) > 0;
    }

    /// <summary>Whether the task may read any resource of the connection.</summary>
    bool MayReadAny(ThreadTokenRow task, long connection)
    {
        using var c = db.Open();
        return c.ExecuteScalar<int>(@"SELECT
              (SELECT COUNT(*) FROM standing_tools s JOIN channels ch ON ch.project_id=s.project_id JOIN threads th ON th.channel_id=ch.id WHERE th.root_id=@t AND s.connection_id=@connection)
            + (SELECT COUNT(*) FROM task_access WHERE thread_id=@t AND agent_id=@a AND connection_id=@connection AND state='granted' AND task_over=0 AND connection_gone=0)",
            new { t = task.ThreadId, a = task.AgentId, connection }) > 0;
    }

    /// <summary>The line that says who asked, for what people read in the tool: "Asked by Rosa Delgado in #checkout-app · done by builder".</summary>
    string Line(ThreadTokenRow task)
    {
        using var c = db.Open();
        var behalf = c.ExecuteScalar<long?>("SELECT behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = task.ThreadId, a = task.AgentId })
            ?? c.ExecuteScalar<long?>("SELECT started_by FROM threads WHERE root_id=@t", new { t = task.ThreadId });
        var who = c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@behalf", new { behalf }) ?? "someone";
        var channel = c.ExecuteScalar<string?>("SELECT ch.name FROM threads th JOIN channels ch ON ch.id=th.channel_id WHERE th.root_id=@t", new { t = task.ThreadId });
        var handle = c.ExecuteScalar<string?>("SELECT handle FROM members WHERE id=@a", new { a = task.AgentId }) ?? "an agent";
        return $"Asked by {who}{(channel is null ? "" : $" in #{channel}")} · done by {handle}";
    }

    /// <summary>OutsideToolCalled, in the task's stream: the agent, on whose behalf, the connection, the tool, the teams and level, and what came
    /// of it (done, failed, asked, refused). Never the call's arguments, which could hold anything. What it did, or failed to, gets a row in the
    /// thread.</summary>
    void Record(ThreadTokenRow task, ConnectionRow con, IToolKind kind, ToolCall call, IReadOnlyList<Resource> teams, string level, string outcome)
    {
        try
        {
            store.Append(ctx =>
            {
                var t = task.ThreadId; var a = task.AgentId;
                var turn = ctx.Query<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t, a }).FirstOrDefault();
                var behalf = turn.Behalf ?? ctx.Scalar<long?>("SELECT started_by FROM threads WHERE root_id=@t", new { t });
                var asker = ctx.Scalar<string?>("SELECT display_name FROM members WHERE id=@behalf", new { behalf });
                var row = outcome is "done" or "failed";
                var summary = outcome == "done" ? $"{kind.Done(call)} in {kind.Name}" : $"Couldn't {kind.Describe(call)} in {kind.Name}";
                return new[]
                {
                    new NewEvent($"access-{t}-{a}", "OutsideToolCalled", new
                    {
                        threadId = t, agentId = a, connectionId = con.Id, kind = kind.Id, tool = call.Tool, level, outcome,
                        resources = teams.Select(r => new { id = r.Id, name = r.Name }).ToArray(),
                        summary, via = $"as CoWork{(asker is null ? "" : $" · asked by {asker}")}", askedBy = behalf,
                        postId = row ? ctx.NextId("posts") : (long?)null,
                        channelId = ctx.Scalar<long>("SELECT channel_id FROM threads WHERE root_id=@t", new { t }),
                    }, a, behalf, turn.Turn),
                };
            });
        }
        catch (Exception e) { log.LogWarning(e, "couldn't record an outside tool call for thread {Thread}", task.ThreadId); }
    }

    // ---- the tool's own MCP server -----------------------------------------------------------------------------------------------------------

    /// <summary>The tool's tools, as its server lists them, kept for a few minutes per connection.</summary>
    async Task<JsonArray> ToolsOf(IToolKind kind, KindSetup setup, ConnectionRow con, CancellationToken ct)
    {
        var u = _upstreams.GetOrAdd(con.Id, _ => new Upstream());
        if (u.Tools is { } kept && DateTime.UtcNow - u.ToolsAt < ToolsKeptFor) return kept;
        var res = await Send(kind, setup, con, "tools/list", new JsonObject(), ct);
        u.Tools = res["tools"] as JsonArray ?? new JsonArray(); u.ToolsAt = DateTime.UtcNow;
        return u.Tools;
    }

    /// <summary>One request to the tool's MCP server, as the company: its session (started once, and again when the server forgets it), a
    /// short-lived token from the credential broker (a new one when the server refuses it), and the answer, as JSON or as an event stream.</summary>
    async Task<JsonNode> Send(IToolKind kind, KindSetup setup, ConnectionRow con, string method, JsonNode @params, CancellationToken ct)
    {
        var u = _upstreams.GetOrAdd(con.Id, _ => new Upstream());
        var renew = false;
        for (var attempt = 0; ; attempt++)
        {
            if (u.Session is null && method != "initialize") await Start(kind, setup, con, u, renew, ct);
            var token = renew ? await kind.TokenAsync(setup, con, true, ct) : await broker.For(con.Id, "*", AccessLevel.Read, ct);
            var (status, answer, session) = await Post(kind, token.Password, u.Session, method, @params, true, ct);
            if (status == HttpStatusCode.Unauthorized && attempt < 2) { broker.Forget(con.Id); renew = true; u.Session = null; continue; }
            if (status == HttpStatusCode.NotFound && u.Session is not null && attempt < 2) { u.Session = null; continue; }     // the server forgot the session
            if (status == HttpStatusCode.Unauthorized) throw new ConnectionException($"{kind.Name} refused CoWork's token for {con.Account}. An admin checks the connection in Connections.");
            if ((int)status >= 400 || answer is null) throw new ConnectionException($"{kind.Name} said {(int)status}.");
            if (session is not null) u.Session = session;
            if (answer["error"] is { } e) throw new ToolServerError((string?)e["message"] ?? "an error");
            return answer["result"]?.DeepClone() ?? new JsonObject();
        }
    }

    async Task Start(IToolKind kind, KindSetup setup, ConnectionRow con, Upstream u, bool renew, CancellationToken ct)
    {
        await u.Starting.WaitAsync(ct);
        try
        {
            if (u.Session is not null) return;
            var token = renew ? await kind.TokenAsync(setup, con, true, ct) : await broker.For(con.Id, "*", AccessLevel.Read, ct);
            var init = new JsonObject { ["protocolVersion"] = Protocol, ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "cowork-tool-gateway", ["version"] = "0.1" } };
            var (status, answer, session) = await Post(kind, token.Password, null, "initialize", init, true, ct);
            if (status == HttpStatusCode.Unauthorized) { broker.Forget(con.Id); token = await kind.TokenAsync(setup, con, true, ct); (status, answer, session) = await Post(kind, token.Password, null, "initialize", init, true, ct); }
            if ((int)status >= 400 || answer?["result"] is null) throw new ConnectionException($"{kind.Name}'s MCP server said {(int)status} to CoWork.");
            u.Session = session ?? "";
            await Post(kind, token.Password, u.Session.Length == 0 ? null : u.Session, "notifications/initialized", null, false, ct);
        }
        finally { u.Starting.Release(); }
    }

    async Task<(HttpStatusCode Status, JsonNode? Answer, string? Session)> Post(IToolKind kind, string token, string? session, string method, JsonNode? @params, bool request, CancellationToken ct)
    {
        var id = request ? Guid.NewGuid().ToString("N")[..12] : null;
        var msg = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
        if (id is not null) msg["id"] = id;
        if (@params is not null) msg["params"] = @params.DeepClone();
        using var req = new HttpRequestMessage(HttpMethod.Post, kind.McpUrl) { Content = new StringContent(msg.ToJsonString(), Encoding.UTF8, "application/json") };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Accept.ParseAdd("application/json"); req.Headers.Accept.ParseAdd("text/event-stream");
        req.Headers.TryAddWithoutValidation("MCP-Protocol-Version", Protocol);
        if (!string.IsNullOrEmpty(session)) req.Headers.TryAddWithoutValidation("Mcp-Session-Id", session);
        HttpResponseMessage res;
        try { res = await http.CreateClient("tool-gateway").SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (HttpRequestException e) { throw new ConnectionException($"{kind.Name} couldn't be reached ({e.Message})."); }
        using (res)
        {
            var newSession = res.Headers.TryGetValues("Mcp-Session-Id", out var s) ? s.FirstOrDefault() : null;
            if (!res.IsSuccessStatusCode || id is null) return (res.StatusCode, null, newSession);
            if (res.Content.Headers.ContentType?.MediaType == "text/event-stream")
            {
                // an event stream: the message that answers this request, among whatever else the server sends first
                using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(ct));
                var data = new StringBuilder();
                while (await reader.ReadLineAsync(ct) is { } line)
                {
                    if (line.StartsWith("data:")) { data.Append(line[5..].TrimStart()); continue; }
                    if (line.Length > 0 || data.Length == 0) continue;
                    JsonNode? m = null;
                    try { m = JsonNode.Parse(data.ToString()); } catch (JsonException) { }
                    data.Clear();
                    if (m is JsonObject o && (string?)o["id"] == id) return (res.StatusCode, o, newSession);
                }
                return (HttpStatusCode.BadGateway, null, newSession);
            }
            var text = await res.Content.ReadAsStringAsync(ct);
            try { return (res.StatusCode, JsonNode.Parse(text), newSession); }
            catch (JsonException) { return (HttpStatusCode.BadGateway, null, newSession); }
        }
    }
}
