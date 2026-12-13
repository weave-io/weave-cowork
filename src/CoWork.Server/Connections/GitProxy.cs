using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using CoWork.Contracts;
using Dapper;

namespace CoWork.Server;

/// <summary>
/// The git proxy (Connections): git smart HTTP for the repositories of any git host kind, at <c>/git/{host}/{owner}/{repo}</c>. A sandbox's
/// runner points git there (<c>url.&lt;proxy&gt;.insteadOf https://{host}/</c>), so the agent runs plain <c>git clone</c>, <c>fetch</c> and
/// <c>push</c> and holds no credential: the pool host adds the thread token as the request leaves through server.sock, and that token says
/// which task is asking. The proxy
/// <list type="bullet">
/// <item>checks the task's access: a fetch needs read, a push write. With none, it sends Request access for the task: the project's standing
/// access is granted at once and the request goes on; anything else is asked for, and git is answered 403 with whom CoWork asked;</item>
/// <item>lets a push update only the thread's own branch, <c>refs/heads/cowork/&lt;thread&gt;</c>: no other branch, no deletes, no tags (git
/// shows each refused update with the reason);</item>
/// <item>adds a short-lived credential from the credential broker, for that one repository and level, and nothing the sandbox sent;</item>
/// <item>records each branch a push updated (BranchPushed), naming whom the agent was working for.</item>
/// </list>
/// </summary>
public sealed class GitProxy(Db db, ConnectionKinds kinds, TaskAccess access, CredentialBroker broker, IEventStore store, ILogger<GitProxy> log)
{
    public const string ZeroId = "0000000000000000000000000000000000000000";
    static readonly Regex Route = new(@"^(?<owner>[A-Za-z0-9][A-Za-z0-9_.-]*)/(?<repo>[A-Za-z0-9_.-]+?)(?:\.git)?/(?<what>info/refs|git-upload-pack|git-receive-pack)$", RegexOptions.Compiled);
    static readonly HttpClient Upstream = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public static void Map(WebApplication app) =>
        app.Map("/git/{host}/{**path}", (string host, string path, HttpContext ctx, GitProxy proxy) => proxy.Handle(ctx, host, path));

    /// <summary>One update a push asks for: the ref, and the commit it moves from and to.</summary>
    public sealed record RefUpdate(string Old, string New, string Ref);

    async Task Handle(HttpContext ctx, string host, string path)
    {
        var ct = ctx.RequestAborted;
        // a push carries the whole pack: the repository host decides how big one may be
        if (ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) size.MaxRequestBodySize = null;
        ThreadTokenRow? task;
        var bearer = ctx.Request.Headers.Authorization.ToString();
        using (var c = db.Open()) task = bearer.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? ThreadTokens.Find(c, Tokens.Hash(bearer[7..].Trim())) : null;
        // never a 401: git would ask the agent's shell for a password
        if (task is null) { await Say(ctx, 403, "CoWork's git proxy serves the agents in sandboxes, and this request didn't come from one."); return; }
        var m = Route.Match(path);
        if (!m.Success) { await Say(ctx, 404, $"CoWork's git proxy serves git's smart HTTP for repositories, and {path} isn't one."); return; }
        var what = m.Groups["what"].Value;
        var service = what == "info/refs" ? ctx.Request.Query["service"].ToString() : what;
        if (service is not ("git-upload-pack" or "git-receive-pack")) { await Say(ctx, 403, "CoWork's git proxy speaks git's smart HTTP only."); return; }
        if (kinds.ForGitHost(host) is not { } kind) { await Say(ctx, 404, $"CoWork has no connection for {host}."); return; }
        var write = service == "git-receive-pack";
        var level = write ? "write" : "read";
        var resource = $"{m.Groups["owner"].Value}/{m.Groups["repo"].Value}";

        // the task's access, or Request access for it (cause git): standing access goes on at once; anything else is an ask, and git is told
        var has = Granted(task, kind, resource, level);
        if (has is null)
        {
            var outcome = await access.Request(new RequestAccess(task.ThreadId, task.AgentId, $"https://{host}/{resource}", level, "", "git"), ct);
            if (!outcome.Granted || outcome.ConnectionId is null || outcome.Resource is null)
            { await Say(ctx, 403, outcome.Text.StartsWith("CoWork") ? outcome.Text : "CoWork: " + outcome.Text); return; }
            has = (outcome.ConnectionId.Value, outcome.Resource);
        }

        // a push: only the thread's own branch, nothing deleted, no tags
        Stream body = ctx.Request.Body; byte[]? head = null; List<RefUpdate> updates = new(); var sideband = false; var gunzipped = false;
        if (write && HttpMethods.IsPost(ctx.Request.Method))
        {
            if (ctx.Request.Headers.ContentEncoding.ToString().Contains("gzip", StringComparison.OrdinalIgnoreCase)) { body = new GZipStream(body, CompressionMode.Decompress); gunzipped = true; }
            (head, updates, sideband) = await ReadCommands(body, ct);
            var branch = Branch(task.ThreadId);
            var verdicts = updates.Select(u => (Update: u, Why: Why(u, branch))).ToList();
            if (verdicts.Any(v => v.Why is not null))
            {
                await body.CopyToAsync(Stream.Null, ct);
                log.LogInformation("git proxy: thread {Thread} tried to push {Refs}; refused", task.ThreadId, string.Join(", ", updates.Select(u => u.Ref)));
                await Refuse(ctx, verdicts, sideband);
                return;
            }
        }

        ShortLivedCredential credential;
        try { credential = await broker.For(has.Value.Connection, has.Value.Resource, write ? AccessLevel.Write : AccessLevel.Read, ct); }
        catch (ConnectionException e) { await Say(ctx, 502, $"CoWork couldn't get a credential for {has.Value.Resource}: {e.Message}"); return; }

        var url = kind.GitUpstream(has.Value.Resource).ToString().TrimEnd('/') + (what == "info/refs" ? "/info/refs" + ctx.Request.QueryString : "/" + what);
        using var req = new HttpRequestMessage(new HttpMethod(ctx.Request.Method), url);
        if (HttpMethods.IsPost(ctx.Request.Method))
        {
            req.Content = new StreamContent(head is null ? body : new PrefixedStream(head, body));
            if (ctx.Request.ContentType is { } type) req.Content.Headers.TryAddWithoutValidation("Content-Type", type);
            if (!gunzipped && ctx.Request.Headers.ContentEncoding.ToString() is { Length: > 0 } enc) req.Content.Headers.TryAddWithoutValidation("Content-Encoding", enc);
            if (!gunzipped && ctx.Request.ContentLength is { } length) req.Content.Headers.ContentLength = length;
        }
        foreach (var h in new[] { "Accept", "Git-Protocol", "User-Agent" })
            if (ctx.Request.Headers[h].ToString() is { Length: > 0 } v) req.Headers.TryAddWithoutValidation(h, v);
        if (!write && ctx.Request.Headers.AcceptEncoding.ToString() is { Length: > 0 } accept) req.Headers.TryAddWithoutValidation("Accept-Encoding", accept);
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{credential.Username}:{credential.Password}")));

        HttpResponseMessage res;
        try { res = await Upstream.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (HttpRequestException e) { await Say(ctx, 502, $"CoWork couldn't reach {host} ({e.Message})."); return; }
        using (res)
        {
            if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            {
                log.LogWarning("git proxy: {Host} said {Status} to CoWork's credential for {Resource}", host, (int)res.StatusCode, has.Value.Resource);
                await Say(ctx, 403, $"CoWork: {kind.Name} said {(int)res.StatusCode} to CoWork's credential for {has.Value.Resource}. An admin checks the connection in Connections.");
                return;
            }
            ctx.Response.StatusCode = (int)res.StatusCode;
            foreach (var h in res.Headers.Concat(res.Content.Headers))
                if (h.Key is not ("Transfer-Encoding" or "Connection" or "Keep-Alive")) ctx.Response.Headers[h.Key] = h.Value.ToArray();
            if (!(write && HttpMethods.IsPost(ctx.Request.Method)))
            {
                await using var from = await res.Content.ReadAsStreamAsync(ct);
                await from.CopyToAsync(ctx.Response.Body, ct);
                return;
            }
            // a push's answer is small: read it whole, to record what it updated
            var answer = await res.Content.ReadAsByteArrayAsync(ct);
            await ctx.Response.Body.WriteAsync(answer, ct);
            if (res.IsSuccessStatusCode) RecordPushes(task, has.Value.Connection, has.Value.Resource, updates, Accepted(answer, sideband));
        }
    }

    /// <summary>The task's granted access to the resource through a live connection of this kind, at the level or above.</summary>
    (long Connection, string Resource)? Granted(ThreadTokenRow task, IConnectionKind kind, string resource, string level)
    {
        using var c = db.Open();
        var row = c.QueryFirstOrDefault<(long Connection, string Resource)?>(@"SELECT a.connection_id, a.resource FROM task_access a JOIN connections k ON k.id=a.connection_id
            WHERE a.thread_id=@t AND a.agent_id=@a AND a.state='granted' AND a.task_over=0 AND a.connection_gone=0 AND k.removed_at IS NULL AND k.kind=@kind
              AND a.resource=@resource COLLATE NOCASE AND (a.level='write' OR @level='read') LIMIT 1",
            new { t = task.ThreadId, a = task.AgentId, kind = kind.Id, resource, level });
        return row;
    }

    string Branch(long thread)
    {
        using var c = db.Open();
        return Projects.Branch(c.ExecuteScalar<string?>("SELECT slug FROM threads WHERE root_id=@thread", new { thread }) ?? $"thread-{thread}");
    }

    /// <summary>Why a push may not make this update, or null if it may.</summary>
    public static string? Why(RefUpdate u, string branch) =>
        u.Ref.StartsWith("refs/tags/") ? "CoWork doesn't push tags"
        : u.New == ZeroId ? "CoWork doesn't delete branches"
        : u.Ref != "refs/heads/" + branch ? $"CoWork pushes only to {branch}, this thread's branch"
        : null;

    /// <summary>The commands at the start of a push's request (pkt-lines up to the flush), and the bytes read, to send on as they were.</summary>
    public static async Task<(byte[] Head, List<RefUpdate> Updates, bool Sideband)> ReadCommands(Stream body, CancellationToken ct)
    {
        var raw = new MemoryStream(); var updates = new List<RefUpdate>(); var sideband = false;
        var size = new byte[4];
        while (true)
        {
            await body.ReadExactlyAsync(size, ct);
            raw.Write(size);
            var len = Convert.ToInt32(Encoding.ASCII.GetString(size), 16);
            if (len == 0) break;
            if (len < 4) throw new InvalidDataException("not a git push");
            var payload = new byte[len - 4];
            await body.ReadExactlyAsync(payload, ct);
            raw.Write(payload);
            var line = Encoding.UTF8.GetString(payload).TrimEnd('\n');
            var nul = line.IndexOf('\0');
            if (nul >= 0) { var caps = line[(nul + 1)..].Split(' '); sideband = caps.Contains("side-band-64k") || caps.Contains("side-band"); line = line[..nul]; }
            var parts = line.Split(' ');
            if (parts.Length == 3 && parts[0].Length >= 40 && parts[1].Length >= 40) updates.Add(new RefUpdate(parts[0], parts[1], parts[2]));
        }
        return (raw.ToArray(), updates, sideband);
    }

    /// <summary>The refs a push's answer says were updated: its report-status "ok" lines, inside side band 1 when the client asked for side bands.</summary>
    public static HashSet<string> Accepted(byte[] answer, bool sideband)
    {
        var report = sideband ? Band(answer, 1) : answer;
        var ok = new HashSet<string>();
        foreach (var line in PktLines(report))
            if (line.StartsWith("ok ")) ok.Add(line[3..].TrimEnd('\n'));
        return ok;
    }

    static byte[] Band(byte[] answer, byte band)
    {
        var data = new MemoryStream();
        var i = 0;
        while (i + 4 <= answer.Length && int.TryParse(Encoding.ASCII.GetString(answer, i, 4), System.Globalization.NumberStyles.HexNumber, null, out var len))
        {
            if (len == 0) { i += 4; continue; }
            if (len > 4 && i + len <= answer.Length && answer[i + 4] == band) data.Write(answer, i + 5, len - 5);
            i += Math.Max(len, 4);
        }
        return data.ToArray();
    }

    static IEnumerable<string> PktLines(byte[] data)
    {
        var i = 0;
        while (i + 4 <= data.Length && int.TryParse(Encoding.ASCII.GetString(data, i, 4), System.Globalization.NumberStyles.HexNumber, null, out var len))
        {
            if (len == 0) { i += 4; continue; }
            if (len < 4 || i + len > data.Length) yield break;
            yield return Encoding.UTF8.GetString(data, i + 4, len - 4);
            i += len;
        }
    }

    static void Pkt(Stream s, byte[] payload) { s.Write(Encoding.ASCII.GetBytes((payload.Length + 4).ToString("x4"))); s.Write(payload); }

    /// <summary>A push answered as git expects (report-status): each update refused, with its reason, so git shows "[remote rejected]".</summary>
    static async Task Refuse(HttpContext ctx, List<(RefUpdate Update, string? Why)> verdicts, bool sideband)
    {
        var report = new MemoryStream();
        Pkt(report, Encoding.UTF8.GetBytes("unpack ok\n"));
        foreach (var (u, why) in verdicts) Pkt(report, Encoding.UTF8.GetBytes($"ng {u.Ref} {why ?? "another update in this push was refused"}\n"));
        report.Write("0000"u8);
        var body = new MemoryStream();
        if (sideband)
        {
            foreach (var chunk in report.ToArray().Chunk(65515)) Pkt(body, [1, .. chunk]);
            body.Write("0000"u8);
        }
        else report.WriteTo(body);
        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = "application/x-git-receive-pack-result";
        ctx.Response.Headers.CacheControl = "no-cache";
        await ctx.Response.Body.WriteAsync(body.ToArray());
    }

    void RecordPushes(ThreadTokenRow task, long connection, string resource, List<RefUpdate> updates, HashSet<string> accepted)
    {
        var pushed = updates.Where(u => accepted.Contains(u.Ref) && u.New != ZeroId).ToList();
        if (pushed.Count == 0) return;
        try
        {
            store.Append(ctx =>
            {
                var t = task.ThreadId; var a = task.AgentId;
                var turn = ctx.Query<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t, a }).FirstOrDefault();
                var behalf = turn.Behalf ?? ctx.Scalar<long?>("SELECT started_by FROM threads WHERE root_id=@t", new { t });
                return pushed.Select(u => new NewEvent($"access-{t}-{a}", "BranchPushed", new
                {
                    threadId = t, agentId = a, connectionId = connection, resource, branch = u.Ref["refs/heads/".Length..], commit = u.New, askedBy = behalf,
                }, a, behalf, turn.Turn)).ToArray();
            });
        }
        catch (Exception e) { log.LogWarning(e, "couldn't record a push for thread {Thread}", task.ThreadId); }
    }

    static async Task Say(HttpContext ctx, int status, string text)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "text/plain; charset=utf-8";          // git shows a text/plain answer to a refused request as "remote: …"
        await ctx.Response.WriteAsync(text + "\n");
    }

    /// <summary>The bytes already read, then the rest of the stream.</summary>
    sealed class PrefixedStream(byte[] head, Stream rest) : Stream
    {
        int _at;
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_at < head.Length) { var n = Math.Min(buffer.Length, head.Length - _at); head.AsMemory(_at, n).CopyTo(buffer); _at += n; return n; }
            return await rest.ReadAsync(buffer, ct);
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
