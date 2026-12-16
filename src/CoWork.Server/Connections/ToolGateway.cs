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
    IHttpClientFactory http, ConnectionServices services, ILogger<ToolGateway> log)
{
    public const string Protocol = McpClient.Protocol;
    public static TimeSpan ToolsKeptFor = TimeSpan.FromMinutes(5);
    readonly ConcurrentDictionary<string, Upstream> _upstreams = new();           // per connection and MCP server: "{connection}/{server}"
    readonly ConcurrentDictionary<long, Tools> _tools = new();                     // per connection: its servers' tools, as the harness sees them
    // what each lookup said, kept for the task: (thread, agent, connection, value) → the resource's id, or "" for none (account-wide)
    readonly ConcurrentDictionary<(long Thread, long Agent, long Connection, string Value), string> _lookedUp = new();
    // which of those a row in the thread has said yet: the first call that goes out after a lookup says it, even when that call first had to ask
    readonly ConcurrentDictionary<(long Thread, long Agent, long Connection, string Value), bool> _lookupShown = new();

    /// <summary>A connection's tools across its package's MCP servers: as the harness sees them, and which server and tool each name is. A name
    /// two servers share is given as {server}_{name} for both.</summary>
    sealed class Tools
    {
        public JsonArray Listed = new();
        public Dictionary<string, (string Server, string Tool)> Route = new(StringComparer.Ordinal);
        public DateTime At;
    }

    sealed class Upstream
    {
        public string? Session;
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
        $"your turn, and you get a message when they answer. Name what you work on by its identifier{(kind.Example is { } e ? $" ({e})" : "")} or its " +
        $"{kind.ResourceNoun.One}, so CoWork can check it." +
        (kind.AccountWide is { } wide ? $" A call that names no {kind.ResourceNoun.One} is about {kind.Name}'s account-wide resource ({wide}): the project may read it, and writes there always ask." : "") +
        " CoWork adds a line saying who asked to what you write.";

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
        // which of the package's MCP servers has the tool, and its own name there; a package's rules name tools as their servers do
        var (server, tool) = RouteOf(kind, con, name);
        var call = new ToolCall(tool, args, hint);
        var scope = kind.Scope(call);
        var level = scope.Writes ? "write" : "read";
        JsonObject Refuse(string text, IReadOnlyList<Resource>? teams = null, string outcome = "refused") { Record(task, con, kind, call, teams ?? [], level, outcome); return ToolError(text); }
        var service = kind as ServiceKind;
        if (service is not null && service.Tool(name) is null) return Refuse($"{kind.Name} has no tool {name}: its package declares {string.Join(", ", (service.Package.Tools ?? []).Select(x => x.Name))}.");

        if (resolved) return Refuse("This thread is resolved, so its task is over: CoWork sends nothing to " + kind.Name + " for it until someone reopens it.");
        IReadOnlyList<Resource>? reachable; string? error;
        using (var c = db.Open()) (reachable, error) = await reach.Get(c, kind, con, ct);
        if (reachable is null) return Refuse($"CoWork couldn't ask {kind.Name} which {kind.ResourceNoun.Many} it reaches ({error}). Try again in a minute.");
        reachable = kind.WithAccountWide(reachable);
        // a call its connection service places: it says which resources the call touches, before anything is carried out
        if (scope.PlacedByService && service is not null)
        {
            IReadOnlyList<string> placed;
            try { placed = await services.PlaceAsync(service.Id, name, args, ct); }
            catch (ConnectionException e) { return Refuse(e.Message, null, "failed"); }
            scope = scope with { Named = placed, Unclear = placed.Count == 0 };
        }

        // what the call names that only the service can place (a file, by its id): ask it first, as the company, and keep the answer for the task
        var lookedUp = new List<(string Tool, string Resource)>();          // what this call asked first, for the thread's row
        var lookedUpKeys = new List<(long, long, long, string)>();
        foreach (var (value, lookup) in scope.Lookups ?? [])
        {
            var key = (task.ThreadId, task.AgentId, con.Id, value);
            if (!_lookedUp.TryGetValue(key, out var found))
            {
                var slash = lookup.Tool.IndexOf('/');
                var (lookupServer, lookupTool) = slash > 0 ? (lookup.Tool[..slash], lookup.Tool[(slash + 1)..]) : (kind.McpServers.FirstOrDefault()?.Name ?? "", lookup.Tool);
                try { found = PackageRules.StringAt(await CallAsCompany(kind, setup, con, lookupServer, lookupTool, new JsonObject { [lookup.With] = value }, ct), lookup.Read) ?? ""; }
                catch (ConnectionException e) { return Refuse($"CoWork couldn't tell which {kind.Name} {kind.ResourceNoun.One} {value} is in, so it didn't send the call: {e.Message}", null, "failed"); }
                _lookedUp[key] = found;
            }
            if (!_lookupShown.ContainsKey(key))
            {
                var at = lookup.Tool.IndexOf('/');
                lookedUp.Add((at > 0 ? lookup.Tool[(at + 1)..] : lookup.Tool, found.Length > 0 ? found : kind.AccountWide is not null ? Resource.AccountWideId : ""));
                lookedUpKeys.Add(key);
            }
            if (found.Length > 0) scope = scope with { Named = [.. scope.Named, found] };
            else if (kind.AccountWide is not null) scope = scope with { Named = [.. scope.Named, Resource.AccountWideId] };
            else scope = scope with { Unclear = true };
        }

        // the teams the call names: each one the connection reaches, and this task's access to it
        var teams = new List<Resource>();
        foreach (var named in scope.Named)
        {
            if (kind.Resolve(named, reachable) is { } r) { if (!teams.Contains(r)) teams.Add(r); continue; }
            return Refuse($"{through} reaches no {kind.ResourceNoun.One} {named}, so nothing can reach it and CoWork didn't ask for it.");
        }
        // a call that names no team, and nothing CoWork can't place, is about the connection's account-wide resource (its projects, documents …)
        if (teams.Count == 0 && !scope.Unclear && kind.AccountWide is not null) teams.Add(Resource.AccountWide);
        if (scope.Writes && (teams.Count == 0 || scope.Unclear))
            return Refuse($"CoWork can't tell which {kind.Name} {kind.ResourceNoun.One} this would write to, so it didn't send it. Name the {kind.ResourceNoun.One}, " +
                $"or what you change by its identifier{(kind.Example is { } e ? $" ({e})" : "")}, so CoWork can check this task's access to it.", teams);
        // a tool that always asks: the project's standing access doesn't count, only what was allowed in this task
        foreach (var team in teams.Where(t => !May(task, con.Id, t.Id, level, standing: !scope.AlwaysAsks)).ToList())
        {
            var text = kind.Text(call) is { Length: > 0 } t ? t.Length > 200 ? t[..200] + "…" : t : "";
            var outcome = access.RequestForCall(task.ThreadId, task.AgentId, new TaskAccess.Reached(con, kind, team), level, text, $"{handle} wants to {kind.Describe(call)} in {kind.Name}",
                alwaysAsks: scope.AlwaysAsks);
            if (outcome.Granted) continue;
            return Refuse(outcome.State == "asking" ? outcome.Text + " End your turn now rather than waiting: you get a message when they answer." : outcome.Text,
                teams, outcome.State == "asking" ? "asked" : "refused");
        }
        if (!scope.Writes && teams.Count == 0 && !MayReadAny(task, con.Id))
            return Refuse($"This task can't read any {kind.Name} {kind.ResourceNoun.One} yet. Name the {kind.ResourceNoun.One} you need, or an item in it by its identifier, and CoWork asks for it.");

        // on the way out: who asked, in what people read, and the company's token
        var sent = scope.Writes ? kind.Attribute(call, Line(task)) : args;
        if (service is not null) return await CallService(task, con, service, call, sent, teams, reachable, level, ct);
        JsonNode result;
        try { result = await Send(kind, setup, con, server, "tools/call", new JsonObject { ["name"] = tool, ["arguments"] = sent.DeepClone() }, ct); }
        catch (Exception e) when (e is ConnectionException or ToolServerError)
        {
            log.LogWarning("tool gateway: {Kind} {Tool} for thread {Thread}: {Message}", kind.Name, name, task.ThreadId, e.Message);
            Record(task, con, kind, call, teams, level, "failed", Said(kind, lookedUp, reachable));
            foreach (var k in lookedUpKeys) _lookupShown[k] = true;
            return ToolError(e is ToolServerError ? $"{kind.Name} said: {e.Message}" : e.Message);
        }

        // on the way back: what names a team this task can't read is left out, or, when the whole answer is about one, asked for
        var leftOut = 0;
        if (result["content"] is JsonArray content)
            foreach (var item in content.OfType<JsonObject>().Where(i => (string?)i["type"] == "text").ToList())
            {
                var shown = kind.Filter((string?)item["text"] ?? "", reachable, id => May(task, con.Id, id, "read"));
                if (shown.RefusedFor.Count > 0 && reachable.FirstOrDefault(r => r.Id == shown.RefusedFor[0]) is { } other)
                {
                    var outcome = access.RequestForCall(task.ThreadId, task.AgentId, new TaskAccess.Reached(con, kind, other), "read", "", $"{handle} wants to read {kind.The(other.Id, other.Name)} in {kind.Name}");
                    var said = $"That is in {kind.Name}'s {kind.Named(other.Id, other.Name)}, which this task can't read. ";
                    return Refuse(said + (outcome.State == "asking" ? outcome.Text + " End your turn now rather than waiting: you get a message when they answer." : outcome.Text),
                        [.. teams, other], outcome.State == "asking" ? "asked" : "refused");
                }
                if (shown.RefusedFor.Count > 0) return Refuse($"That names a {kind.Name} {kind.ResourceNoun.One} this task can't read, and nothing reaches it.", teams);
                item["text"] = shown.Text; leftOut += shown.LeftOut;
            }
        if (leftOut > 0 && result["content"] is JsonArray more)
            more.Add(new JsonObject { ["type"] = "text", ["text"] = $"CoWork left out {leftOut} item{(leftOut == 1 ? "" : "s")} from {kind.ResourceNoun.Many} this task can't read. Name one to ask for it." });
        Record(task, con, kind, call, teams, level, (bool?)result["isError"] == true ? "failed" : "done", Said(kind, lookedUp, reachable));
        foreach (var k in lookedUpKeys) _lookupShown[k] = true;
        return result as JsonObject ?? new JsonObject { ["content"] = new JsonArray() };
    }

    /// <summary>A call its connection service carries out, with who asked already in its arguments: what it answers, with each item tagged with
    /// a resource the task can't read left out. A service that isn't connected, or doesn't answer, fails the call with a sentence.</summary>
    async Task<JsonObject> CallService(ThreadTokenRow task, ConnectionRow con, ServiceKind kind, ToolCall call, JsonObject sent, IReadOnlyList<Resource> teams,
        IReadOnlyList<Resource> reachable, string level, CancellationToken ct)
    {
        ConnectionServiceCall message;
        using (var c = db.Open())
        {
            var behalf = c.ExecuteScalar<long?>("SELECT behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = task.ThreadId, a = task.AgentId })
                ?? c.ExecuteScalar<long?>("SELECT started_by FROM threads WHERE root_id=@t", new { t = task.ThreadId });
            message = new ConnectionServiceCall(call.Tool, JsonDocument.Parse(sent.ToJsonString()).RootElement.Clone(), task.ThreadId,
                ConnectionServices.Member(c, task.AgentId), ConnectionServices.Member(c, behalf));
        }
        ConnectionServiceResult answer;
        try { answer = await services.CallAsync(kind.Id, message, ct); }
        catch (ConnectionException e)
        {
            log.LogWarning("tool gateway: {Kind} {Tool} for thread {Thread}: {Message}", kind.Name, call.Tool, task.ThreadId, e.Message);
            Record(task, con, kind, call, teams, level, "failed");
            return ToolError($"{e.Message} Nothing was sent to {kind.Name}: try again once it's back.");
        }
        var content = new JsonArray();
        if (!string.IsNullOrWhiteSpace(answer.Text)) content.Add(new JsonObject { ["type"] = "text", ["text"] = answer.Text });
        var leftOut = 0;
        if (answer.Items is { ValueKind: JsonValueKind.Array } items)
        {
            // each item names its resource: one this task can't read (or the connection doesn't reach) is left out
            var shown = new JsonArray();
            foreach (var item in items.EnumerateArray())
            {
                var resource = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("resource", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
                if (resource is null || reachable.All(x => x.Id != resource) || !May(task, con.Id, resource, "read")) { leftOut++; continue; }
                shown.Add(JsonNode.Parse(item.GetRawText()));
            }
            content.Add(new JsonObject { ["type"] = "text", ["text"] = shown.ToJsonString() });
        }
        if (leftOut > 0)
            content.Add(new JsonObject { ["type"] = "text", ["text"] = $"CoWork left out {leftOut} item{(leftOut == 1 ? "" : "s")} from {kind.ResourceNoun.Many} this task can't read. Name one to ask for it." });
        if (content.Count == 0) content.Add(new JsonObject { ["type"] = "text", ["text"] = answer.Ok ? "Done." : "It didn't happen." });
        Record(task, con, kind, call, teams, level, answer.Ok ? "done" : "failed");
        return new JsonObject { ["content"] = content, ["isError"] = !answer.Ok };
    }

    /// <summary>Whether the task may use the resource at the level: the project's tools (read; write where "Agents may write" is on), or
    /// access granted in this task. <paramref name="standing"/> false: only what was granted in this task counts (a tool that always asks).</summary>
    bool May(ThreadTokenRow task, long connection, string resource, string level, bool standing = true)
    {
        using var c = db.Open();
        return c.ExecuteScalar<int>(@"SELECT
              (SELECT COUNT(*) FROM standing_tools s JOIN channels ch ON ch.project_id=s.project_id JOIN threads th ON th.channel_id=ch.id
                WHERE @standing=1 AND th.root_id=@t AND s.connection_id=@connection AND s.resource=@resource AND (s.writes=1 OR @level='read'))
            + (SELECT COUNT(*) FROM task_access WHERE thread_id=@t AND agent_id=@a AND connection_id=@connection AND resource=@resource AND state='granted'
                AND task_over=0 AND connection_gone=0 AND (level='write' OR @level='read'))",
            new { t = task.ThreadId, a = task.AgentId, connection, resource, level, standing = standing ? 1 : 0 }) > 0;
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
    /// <summary>What each lookup this call made said, for the thread's row: "get_file_metadata" said "the Checkout shared drive", or that the file
    /// is in no shared drive, so account-wide.</summary>
    static object[] Said(IToolKind kind, IReadOnlyList<(string Tool, string Resource)> lookedUp, IReadOnlyList<Resource> reachable) =>
        lookedUp.Select(l => (object)new
        {
            tool = l.Tool,
            said = l.Resource == Resource.AccountWideId ? $"it's in no {kind.ResourceNoun.One}, so it's account-wide"
                : l.Resource.Length == 0 ? $"it's in no {kind.ResourceNoun.One}"
                : kind.The(l.Resource, reachable.FirstOrDefault(r => r.Id == l.Resource)?.Name),
        }).ToArray();

    void Record(ThreadTokenRow task, ConnectionRow con, IToolKind kind, ToolCall call, IReadOnlyList<Resource> teams, string level, string outcome, object[]? lookups = null)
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
                        // what CoWork asked the service first, to place the call (a lookup), and what it said; never the call's arguments
                        lookups = lookups is { Length: > 0 } ? lookups : null,
                        summary, via = $"{(kind is ServiceKind sk ? sk.Package.ServiceName : "as CoWork")}{(asker is null ? "" : $" · asked by {asker}")}", askedBy = behalf,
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
        if (kind is ServiceKind service) return service.ListTools();         // a connection service's tools: what its package declares
        if (_tools.TryGetValue(con.Id, out var kept) && DateTime.UtcNow - kept.At < ToolsKeptFor) return kept.Listed;
        // every server's tools; a name two of them share is told apart by its server's name
        var lists = new List<(string Server, JsonObject Tool)>();
        foreach (var s in kind.McpServers)
        {
            var res = await Send(kind, setup, con, s.Name, "tools/list", new JsonObject(), ct);
            lists.AddRange((res["tools"] as JsonArray ?? []).OfType<JsonObject>().Select(x => (s.Name, x)));
        }
        var shared = lists.GroupBy(x => (string?)x.Tool["name"] ?? "").Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var tools = new Tools { At = DateTime.UtcNow };
        foreach (var (s, x) in lists)
        {
            var own = (string?)x["name"] ?? "";
            var shown = shared.Contains(own) ? $"{s}_{own}" : own;
            var copy = (JsonObject)x.DeepClone(); copy["name"] = shown;
            tools.Listed.Add(copy); tools.Route[shown] = (s, own);
        }
        _tools[con.Id] = tools;
        return tools.Listed;
    }

    /// <summary>The server and tool a name the harness used is: as listed, or, for a name it wasn't listed under, the first server's.</summary>
    (string Server, string Tool) RouteOf(IToolKind kind, ConnectionRow con, string name) =>
        _tools.TryGetValue(con.Id, out var t) && t.Route.TryGetValue(name, out var r) ? r : (kind.McpServers.FirstOrDefault()?.Name ?? "", name);

    /// <summary>Calls one of the connection's MCP tools as the company, for CoWork itself (a lookup): the JSON its answer holds, from its text or
    /// its structured content. A tool error is a <see cref="ConnectionException"/> saying what the server said.</summary>
    public async Task<JsonNode?> CallAsCompany(IToolKind kind, KindSetup setup, ConnectionRow con, string server, string tool, JsonObject arguments, CancellationToken ct)
    {
        JsonNode result;
        try { result = await Send(kind, setup, con, server, "tools/call", new JsonObject { ["name"] = tool, ["arguments"] = arguments }, ct); }
        catch (ToolServerError e) { throw new ConnectionException($"{kind.Name} said: {e.Message}"); }
        var text = (result["content"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(c => (string?)c["type"] == "text")?["text"]?.GetValue<string>();
        if ((bool?)result["isError"] == true) throw new ConnectionException($"{kind.Name}'s {tool} said: {text ?? "an error"}");
        if (result["structuredContent"] is JsonObject structured) return structured.DeepClone();
        try { return text is null ? null : JsonNode.Parse(text); } catch (JsonException) { return null; }
    }

    /// <summary>One request to the tool's MCP server, as the company: its session (started once, and again when the server forgets it), a
    /// short-lived token from the credential broker (a new one when the server refuses it), and the answer, as JSON or as an event stream.</summary>
    async Task<JsonNode> Send(IToolKind kind, KindSetup setup, ConnectionRow con, string server, string method, JsonNode @params, CancellationToken ct)
    {
        var url = kind.McpServers.FirstOrDefault(s => s.Name == server)?.Url ?? throw new ConnectionException($"{kind.Name} has no MCP server {server}.");
        var u = _upstreams.GetOrAdd($"{con.Id}/{server}", _ => new Upstream());
        var renew = false;
        for (var attempt = 0; ; attempt++)
        {
            if (u.Session is null && method != "initialize") await Start(kind, setup, con, url, u, renew, ct);
            var token = renew ? await kind.TokenAsync(setup, con, true, ct) : await broker.For(con.Id, "*", AccessLevel.Read, ct);
            var (status, answer, session) = await Post(kind, url, token.Password, u.Session, method, @params, true, ct);
            if (status == HttpStatusCode.Unauthorized && attempt < 2) { broker.Forget(con.Id); renew = true; u.Session = null; continue; }
            if (status == HttpStatusCode.NotFound && u.Session is not null && attempt < 2) { u.Session = null; continue; }     // the server forgot the session
            if (status == HttpStatusCode.Unauthorized) throw new ConnectionException($"{kind.Name} refused CoWork's token for {con.Account}. An admin checks the connection in Connections.");
            if ((int)status >= 400 || answer is null) throw new ConnectionException($"{kind.Name} said {(int)status}.");
            if (session is not null) u.Session = session;
            if (answer["error"] is { } e) throw new ToolServerError((string?)e["message"] ?? "an error");
            return answer["result"]?.DeepClone() ?? new JsonObject();
        }
    }

    async Task Start(IToolKind kind, KindSetup setup, ConnectionRow con, string url, Upstream u, bool renew, CancellationToken ct)
    {
        await u.Starting.WaitAsync(ct);
        try
        {
            if (u.Session is not null) return;
            var token = renew ? await kind.TokenAsync(setup, con, true, ct) : await broker.For(con.Id, "*", AccessLevel.Read, ct);
            var init = new JsonObject { ["protocolVersion"] = Protocol, ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "cowork-tool-gateway", ["version"] = "0.1" } };
            var (status, answer, session) = await Post(kind, url, token.Password, null, "initialize", init, true, ct);
            if (status == HttpStatusCode.Unauthorized) { broker.Forget(con.Id); token = await kind.TokenAsync(setup, con, true, ct); (status, answer, session) = await Post(kind, url, token.Password, null, "initialize", init, true, ct); }
            if ((int)status >= 400 || answer?["result"] is null) throw new ConnectionException($"{kind.Name}'s MCP server said {(int)status} to CoWork.");
            u.Session = session ?? "";
            await Post(kind, url, token.Password, u.Session.Length == 0 ? null : u.Session, "notifications/initialized", null, false, ct);
        }
        finally { u.Starting.Release(); }
    }

    Task<(HttpStatusCode Status, JsonNode? Answer, string? Session)> Post(IToolKind kind, string url, string token, string? session, string method, JsonNode? @params, bool request, CancellationToken ct) =>
        McpClient.PostAsync(http.CreateClient("tool-gateway"), new Uri(url), kind.Name, token, session, method, @params, request, ct);
}
