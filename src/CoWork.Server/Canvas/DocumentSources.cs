using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>A document's source outside CoWork, as Documents behind their source has it (<c>document_sources</c>): where it is (a repository's
/// file on a branch), the text and revision it was last read or written at, a newer revision seen outside and its text (until someone brings it
/// in), where a commit last went, and a commit someone asked a lead for.</summary>
public sealed class DocumentSourceRow
{
    public long CanvasId { get; set; } public string Kind { get; set; } = ""; public long ConnectionId { get; set; }
    public string Resource { get; set; } = ""; public string? Ref { get; set; } public string Path { get; set; } = "";
    public string BaseText { get; set; } = ""; public string BaseRev { get; set; } = "";
    public string? OutsideRev { get; set; } public string? OutsideText { get; set; } public long? OutsideAt { get; set; }
    public string? WriteRef { get; set; } public string? PullRequest { get; set; } public long? WrittenAt { get; set; } public string? WrittenCommit { get; set; }
    public long? RequestedBy { get; set; } public long? RequestedAt { get; set; }
    public string? Title { get; set; } public string? Url { get; set; } public string? Fields { get; set; } public bool ReadOnly { get; set; }
}

/// <summary>What Commit to branch came to: committed to the branch, committed to the thread's branch with a pull request into the branch (a
/// default or protected one: decision 12), or asked a lead (no standing write access).</summary>
public sealed record WrittenBack(string Outcome, string? Branch, string? Commit, string? PullRequest, int? Number);

/// <summary>
/// Documents from outside CoWork (writing together, slice 2: a repository's file on a branch). A document opens from what its source holds
/// (read through the company's connection, with the project's standing access), and its source is watched while it's open: Check sources asks
/// the host for the file's revision every 30 s and Note outside change records a newer one once (SourceChanged), with its text. Saving waits
/// until someone has brought that change in (SourceBroughtIn: each change outside made again where its lines are now). Commit to branch
/// (decision 12, decided 15 December 2026): straight to the branch the file came from, as CoWork, naming everyone who edited it
/// (Co-authored-by); to the thread's own branch, cowork/&lt;thread&gt;, with a pull request into it, when that branch is the repository's default
/// branch or one its host protects; and, for a project without standing write access to the repository, a request to a lead, whose commit
/// it then is.
/// </summary>
public sealed class DocumentSources(Db db, IEventStore store, ConnectionKinds kinds, TaskAccess access, SharedDocuments docs, ILogger<DocumentSources> log)
{
    public static TimeSpan CheckEvery = TimeSpan.FromSeconds(30);

    /// <summary>The input a document opens with, its source read now when it lives outside CoWork: the file's text (to start from), its
    /// revision, the connection that reached it, and its format and language. Refuses (<see cref="CanvasRefusedException"/>) a source the thread's
    /// project can't read.</summary>
    public async Task<JsonObject> Prepare(long threadId, JsonObject input, CancellationToken ct = default)
    {
        if (input["source"] is JsonObject outside && (string?)outside["kind"] is "issue" or "page") return await PrepareOutside(threadId, input, outside, ct);
        if (input["source"] is not JsonObject source || (string?)source["kind"] != "repository") return input;
        var repository = ((string?)source["repository"])?.Trim().Trim('/') ?? "";
        var path = ((string?)source["path"])?.Trim().TrimStart('/') ?? "";
        if (repository.Length == 0 || path.Length == 0 || path.Contains("..")) throw new CanvasRefusedException(400, "A repository's file is named by its repository (lumen-labs/checkout-app), branch and path.");
        long? project;
        using (var c = db.Open())
            project = c.ExecuteScalar<long?>("SELECT ch.project_id FROM threads t JOIN channels ch ON ch.id=t.channel_id WHERE t.root_id=@threadId", new { threadId });
        var (found, unreachable, couldNotAsk) = await access.Find(repository, ct);
        if (found is null) throw new CanvasRefusedException(400, couldNotAsk ?? unreachable ?? $"No connection reaches {repository}.");
        if (found.Kind is not IRepositoryFiles files) throw new CanvasRefusedException(400, $"{found.Kind.Name}'s files don't open as documents.");
        using (var c = db.Open())
            if (project is null || c.ExecuteScalar<int>("SELECT COUNT(*) FROM standing_access WHERE project_id=@project AND host=@host AND resource=@res COLLATE NOCASE",
                    new { project, host = found.Kind.GitHost, res = found.Resource.Id }) == 0)
                throw new CanvasRefusedException(403, $"{found.Resource.Id} isn't one of this project's repositories: a lead adds it in the project's settings first.");
        var branch = ((string?)source["branch"])?.Trim() is { Length: > 0 } b ? b : found.Resource.DefaultBranch ?? "main";
        var setup = Setup(found.Kind);
        RepositoryFile? file;
        try { file = await files.ReadFileAsync(setup, found.Connection, found.Resource.Id, branch, path, ct); }
        catch (ConnectionException e) { throw new CanvasRefusedException(502, e.Message); }
        if (file is null) throw new CanvasRefusedException(404, $"There's no {path} on {branch} in {found.Resource.Id}.");
        if (System.Text.Encoding.UTF8.GetByteCount(file.Text) > DocumentCanvas.MaxSeedBytes) throw new CanvasRefusedException(400, $"{path} is over {DocumentCanvas.MaxSeedBytes / 1024} KB, more than a document opens.");
        var ready = (JsonObject)input.DeepClone();
        ready["source"] = new JsonObject
        {
            ["kind"] = "repository", ["repository"] = found.Resource.Id, ["branch"] = branch, ["path"] = path,
            ["revision"] = file.Revision, ["connection"] = found.Connection.Id,
        };
        var ext = System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        ready["format"] ??= ext is "md" or "markdown" ? "markdown" : "code";
        if ((string?)ready["format"] == "code") ready["language"] ??= ext.Length > 0 ? ext : null;
        ready["text"] = file.Text;
        return ready;
    }

    // ---- issues and pages: documents that live in a tool (slice 3: an issue's description, saved back; decision 8: a page, read only here) ----

    /// <summary>A document in a service, as this thread's project reaches it: its connection, kind and resource, and whether the project may
    /// write there (its standing access: a tool's resource with "Agents may write", a repository).</summary>
    public sealed record OutsideReach(ConnectionRow Connection, IConnectionKind Kind, IOutsideDocuments Documents, string Resource, bool MayRead, bool MayWrite);

    public async Task<OutsideReach> ReachOutside(long? project, string service, string kind, string id, CancellationToken ct)
    {
        if (kinds.Find(service) is not { } k || k is not IOutsideDocuments docs || docs.DocumentKinds.All(d => d.Kind != kind))
            throw new CanvasRefusedException(400, $"There are no {kind}s that open as documents through {service}.");
        var named = docs.ResourceNamed(kind, id) ?? throw new CanvasRefusedException(400, $"{id} isn't {Article(kind)} {kind} in {k.Name}, like {docs.DocumentKinds.First(d => d.Kind == kind).Example}.");
        var (found, unreachable, couldNotAsk) = await access.Find(k is IToolKind ? $"{k.Id}:{named}" : named, ct);
        if (found is null) throw new CanvasRefusedException(400, couldNotAsk ?? unreachable ?? $"No connection reaches {id}.");
        bool read, write;
        using (var c = db.Open())
        {
            if (project is null) (read, write) = (false, false);
            else if (k is IToolKind)
            {
                var standing = c.QueryFirstOrDefault<int?>("SELECT writes FROM standing_tools WHERE project_id=@project AND connection_id=@con AND resource=@res",
                    new { project, con = found.Connection.Id, res = found.Resource.Id });
                (read, write) = (standing is not null, standing == 1);
            }
            else
            {
                var standing = c.ExecuteScalar<int>("SELECT COUNT(*) FROM standing_access WHERE project_id=@project AND host=@host AND resource=@res COLLATE NOCASE",
                    new { project, host = k.GitHost, res = found.Resource.Id }) > 0;
                (read, write) = (standing, standing);
            }
        }
        return new OutsideReach(found.Connection, k, docs, found.Resource.Id, read, write && docs.DocumentKinds.First(d => d.Kind == kind).Writes);
    }

    static string Article(string word) => "aeiou".Contains(word[0]) ? "an" : "a";

    async Task<JsonObject> PrepareOutside(long threadId, JsonObject input, JsonObject source, CancellationToken ct)
    {
        var kind = (string)source["kind"]!;
        var service = ((string?)source["service"])?.Trim() ?? "";
        var id = ((string?)source["id"])?.Trim() ?? "";
        if (service.Length == 0 || id.Length == 0) throw new CanvasRefusedException(400, $"{Article(kind)} {kind} is named by its service and its id: {{\"kind\":\"{kind}\",\"service\":\"linear\",\"id\":\"LUM-142\"}}.");
        long? project;
        using (var c = db.Open())
            project = c.ExecuteScalar<long?>("SELECT ch.project_id FROM threads t JOIN channels ch ON ch.id=t.channel_id WHERE t.root_id=@threadId", new { threadId });
        var reach = await ReachOutside(project, service, kind, id, ct);
        if (!reach.MayRead) throw new CanvasRefusedException(403, $"{id} isn't in what this project reaches in {reach.Kind.Name}: a lead gives the project its {reach.Kind.ResourceNoun.One} first.");
        OutsideDocument? doc;
        try { doc = await reach.Documents.ReadDocumentAsync(Setup(reach.Kind), reach.Connection, kind, id, ct); }
        catch (ConnectionException e) { throw new CanvasRefusedException(502, e.Message); }
        if (doc is null) throw new CanvasRefusedException(404, $"There's no {kind} {id} in {reach.Kind.Name}.");
        var writes = reach.Documents.DocumentKinds.First(d => d.Kind == kind).Writes;
        var ready = (JsonObject)input.DeepClone();
        ready["source"] = new JsonObject
        {
            ["kind"] = kind, ["service"] = reach.Kind.Id, ["id"] = id, ["revision"] = doc.Revision, ["connection"] = reach.Connection.Id, ["resource"] = reach.Resource,
            ["title"] = doc.Title, ["url"] = doc.Url, ["readOnly"] = !writes, ["serviceName"] = reach.Kind.Name,
            ["fields"] = new JsonArray(doc.Fields.Select(f => (JsonNode)new JsonObject { ["label"] = f.Label, ["value"] = f.Value }).ToArray()),
        };
        ready["format"] = "markdown";
        ready["text"] = doc.Text;
        return ready;
    }

    /// <summary>The text a document from a source keeps as what the source holds: code as it is, Markdown as the document writes it (so
    /// what changed outside is compared like for like).</summary>
    public static string AsDocumentWrites(string text, string format) => format == "code" ? text : DocumentText.Markdown(DocumentText.FromMarkdown(text));

    // ---- Check sources and Note outside change ----

    /// <summary>Asks each open document's source for its revision; a newer one than the document last had, not noted yet, is recorded once with
    /// its text (SourceChanged). Returns how many it noted.</summary>
    public async Task<int> CheckAll(CancellationToken ct = default)
    {
        List<DocumentSourceRow> open;
        using (var c = db.Open())
            open = c.Query<DocumentSourceRow>(RowsSql + " JOIN canvases cv ON cv.id=s.canvas_id JOIN threads t ON t.root_id=cv.thread_id WHERE cv.status='open' AND t.archived_at IS NULL").ToList();
        var noted = 0;
        foreach (var row in open)
        {
            try { if (await Check(row, ct)) noted++; }
            catch (Exception e) when (e is ConnectionException or CanvasRefusedException) { log.LogInformation("Couldn't check document {Canvas}'s source: {Why}", row.CanvasId, e.Message); }
        }
        return noted;
    }

    public async Task<bool> CheckNow(long canvasId, CancellationToken ct = default)
    {
        DocumentSourceRow? row;
        using (var c = db.Open())
        {
            row = Row(c, canvasId);
            // an archived thread's document stays as it ended: nothing outside changes it now
            if (Canvases.Find(c, canvasId) is { } cv && SharedDocuments.InArchivedThread(c, cv.ThreadId)) return false;
        }
        return row is not null && await Check(row, ct);
    }

    async Task<bool> Check(DocumentSourceRow row, CancellationToken ct)
    {
        // what the source holds now: a repository's file on its branch, or an issue or a page in its service (ref is its kind, path its id)
        (string Revision, string Text, JsonArray? Fields)? held;
        if (row.Kind == "repository")
        {
            var (_, setup, connection, files) = Reach(row);
            var read = await files.ReadFileAsync(setup, connection, row.Resource, row.Ref ?? "main", row.Path, ct);
            held = read is null ? null : (read.Revision, read.Text, null);
        }
        else
        {
            var (_, setup, connection, outside) = Outside(row);
            var read = await outside.ReadDocumentAsync(setup, connection, row.Ref ?? "issue", row.Path, ct);
            held = read is null ? null : (read.Revision, read.Text, Fields(read.Fields));
        }
        if (held is not { } file || file.Revision == row.BaseRev || file.Revision == row.OutsideRev) return false;
        string format; long thread, channel;
        using (var c = db.Open())
        {
            var cv = Canvases.Find(c, row.CanvasId)!;
            (format, thread, channel) = (DocumentCanvas.Format(JsonNode.Parse(cv.Input)), cv.ThreadId, cv.ChannelId);
        }
        var text = AsDocumentWrites(file.Text, format);
        store.Append(ctx =>
        {
            var now = ctx.Query<(string BaseRev, string? OutsideRev)>("SELECT base_rev, outside_rev FROM document_sources WHERE canvas_id=@id", new { id = row.CanvasId }).FirstOrDefault();
            if (file.Revision == now.BaseRev || file.Revision == now.OutsideRev) return [];
            return [new NewEvent(Canvases.Stream(row.CanvasId), "SourceChanged", new { canvasId = row.CanvasId, threadId = thread, channelId = channel, revision = file.Revision, text, fields = file.Fields }, null)];
        });
        // a page read only here follows its service: the change is made in it at once, as no one's
        if (row.ReadOnly) await BringIn(row.CanvasId, 0);
        return true;
    }

    // ---- Bring in ----

    /// <summary>Makes the change seen outside again in the document as it is now, by <paramref name="person"/>: each change where its lines are
    /// now; one whose lines were changed here too doesn't land. Returns how many landed and how many didn't.</summary>
    public async Task<(int Landed, int Missed)> BringIn(long canvasId, long person)
    {
        DocumentSourceRow row; string format; CanvasRow cv;
        using (var c = db.Open())
        {
            cv = Canvases.Find(c, canvasId) ?? throw new CanvasRefusedException(404, "No such document.");
            row = Row(c, canvasId) ?? throw new CanvasRefusedException(400, $"\"{cv.Title}\" lives in CoWork: nothing changes it outside.");
            if (SharedDocuments.ArchivedRefusal(c, cv) is { } archived) throw new CanvasRefusedException(409, archived);
            format = DocumentCanvas.Format(JsonNode.Parse(cv.Input));
        }
        if (row.OutsideRev is null || row.OutsideText is null) throw new CanvasRefusedException(409, "Nothing changed outside since it was last read.");
        var landed = 0; var missed = 0;
        foreach (var change in DocumentMerge.Changes(row.BaseText, row.OutsideText))
        {
            try
            {
                var made = DocumentChanges.Apply(docs.Open(canvasId).State, format, change);
                await docs.Edit(canvasId, new CanvasActor(person), made.Update, fromConnection: null, system: row.ReadOnly);
                landed++;
            }
            catch (CanvasRefusedException) { missed++; }
        }
        store.Append(_ => [new NewEvent(Canvases.Stream(canvasId), "SourceBroughtIn",
            new { canvasId, threadId = cv.ThreadId, channelId = cv.ChannelId, revision = row.OutsideRev, text = row.OutsideText, landed, missed }, person)]);
        return (landed, missed);
    }

    // ---- Commit to branch (decision 12) ----

    public async Task<WrittenBack> Commit(long canvasId, long person, CancellationToken ct = default)
    {
        DocumentSourceRow row; CanvasRow cv; string format; long? project; bool standing, lead; List<(long Id, string Name, string Handle)> editors;
        docs.FlushDocument(canvasId);            // everyone's edits so far are recorded: their writers are the commit's co-authors
        using (var c = db.Open())
        {
            cv = Canvases.Find(c, canvasId) ?? throw new CanvasRefusedException(404, "No such document.");
            row = Row(c, canvasId) ?? throw new CanvasRefusedException(400, $"\"{cv.Title}\" lives in CoWork: name a version instead.");
            if (cv.Status != "open") throw new CanvasRefusedException(400, $"\"{cv.Title}\" is closed.");
            if (SharedDocuments.ArchivedRefusal(c, cv) is { } archived) throw new CanvasRefusedException(409, archived);
            format = DocumentCanvas.Format(JsonNode.Parse(cv.Input));
            project = cv.ProjectId;
            var host = kinds.Find(ConnectionKinds.Get(c, row.ConnectionId)?.Kind)?.GitHost;
            standing = project is not null && c.ExecuteScalar<int>("SELECT COUNT(*) FROM standing_access WHERE project_id=@project AND host=@host AND resource=@res COLLATE NOCASE",
                new { project, host, res = row.Resource }) > 0;
            lead = project is not null && Access.IsLead(c, project.Value, person) || Access.IsAdmin(c, person);
            editors = c.Query<(long, string, string)>("SELECT m.id, m.display_name, m.handle FROM document_editors e JOIN members m ON m.id=e.member_id WHERE e.canvas_id=@canvasId ORDER BY e.first_at",
                new { canvasId }).ToList();
        }
        if (row.Kind != "repository") return await SaveOutside(row, cv, format, project, person, lead, editors, ct);
        if (row.OutsideRev is not null)
            throw new CanvasRefusedException(409, $"{System.IO.Path.GetFileName(row.Path)} changed on {row.Ref} since it was read: bring that change in first.");
        // without standing write access, Commit to branch is a request to a lead; a lead's own commit is the answer
        if (!standing && !lead)
        {
            store.Append(_ => [new NewEvent(Canvases.Stream(canvasId), "CommitRequested", new { canvasId, threadId = cv.ThreadId, channelId = cv.ChannelId }, person)]);
            return new WrittenBack("requested", null, null, null, null);
        }
        var (kind, setup, connection, files) = Reach(row);
        var text = DocumentAgents.Text(docs.Open(canvasId).State, format);
        var branch = row.Ref ?? "main";
        var names = editors.Select(e => e.Name).DefaultIfEmpty("someone").ToList();
        var message = $"Update {row.Path} from CoWork\n\nWritten together in CoWork by {Projects.List(names)}.\n\n" +
            string.Join("\n", editors.Select(e => $"Co-authored-by: {e.Name} <{e.Handle}@users.cowork.invalid>"));
        try
        {
            var (found, _, couldNotAsk) = await access.Find(row.Resource, ct);
            var head = await files.BranchAsync(setup, connection, row.Resource, branch, ct) ?? throw new ConnectionException($"There's no branch {branch} in {row.Resource} any more.");
            var guarded = head.Protected || string.Equals(found?.Resource.DefaultBranch, branch, StringComparison.Ordinal);
            if (!guarded)
            {
                FileCommitted done;
                try { done = await files.CommitFileAsync(setup, connection, row.Resource, branch, row.Path, text, row.BaseRev, message, ct); }
                catch (BranchMovedException)
                {
                    await CheckNow(canvasId, ct);
                    throw new CanvasRefusedException(409, $"{System.IO.Path.GetFileName(row.Path)} changed on {branch} meanwhile: bring that change in, then commit.");
                }
                Written(cv, person, branch, null, done, null, text, editors);
                return new WrittenBack("committed", branch, done.Commit, null, null);
            }
            // the default branch, or a protected one: the thread's own branch, and a pull request into it
            var own = $"cowork/{cv.ThreadId}";
            await files.CreateBranchAsync(setup, connection, row.Resource, own, head.Commit, ct);
            var there = await files.ReadFileAsync(setup, connection, row.Resource, own, row.Path, ct);
            var committed = await files.CommitFileAsync(setup, connection, row.Resource, own, row.Path, text, there?.Revision, message, ct);
            var pr = await files.OpenPullRequestAsync(setup, connection, row.Resource, own, branch, $"Update {row.Path} from CoWork",
                $"Written together in CoWork by {Projects.List(names)}, in a document on {branch}, which only takes reviewed changes.", ct);
            Written(cv, person, own, branch, committed, pr, text, editors);
            return new WrittenBack("pull-request", own, committed.Commit, pr.Url, pr.Number);
        }
        catch (Exception e) when (e is ConnectionException or BranchMovedException)
        {
            store.Append(_ => [new NewEvent(Canvases.Stream(canvasId), "WriteBackFailed", new { canvasId, threadId = cv.ThreadId, channelId = cv.ChannelId, why = e.Message }, person)]);
            throw new CanvasRefusedException(502, $"{kind.Name} didn't take the commit: {e.Message}");
        }
    }

    /// <summary>Save to Linear (an issue's description): what the document holds, saved over the issue's text as CoWork, once nobody's change
    /// there is left to bring in; then a note on the issue (a comment) naming who edited it in CoWork (decided by recommendation, 15 December
    /// 2026: the description stays the text itself).</summary>
    async Task<WrittenBack> SaveOutside(DocumentSourceRow row, CanvasRow cv, string format, long? project, long person, bool lead, List<(long Id, string Name, string Handle)> editors, CancellationToken ct)
    {
        var (kind, setup, connection, outside) = Outside(row);
        var name = $"{kind.Name} {(row.Ref ?? "document")}";
        if (row.ReadOnly) throw new CanvasRefusedException(400, $"{Article(name)} {name} is read only here.");
        if (row.OutsideRev is not null) throw new CanvasRefusedException(409, $"{row.Path} changed in {kind.Name} since it was read: bring that change in first.");
        var reach = await ReachOutside(project, kind.Id, row.Ref ?? "issue", row.Path, ct);
        if (!reach.MayWrite && !lead)
        {
            store.Append(_ => [new NewEvent(Canvases.Stream(cv.Id), "CommitRequested", new { canvasId = cv.Id, threadId = cv.ThreadId, channelId = cv.ChannelId }, person)]);
            return new WrittenBack("requested", null, null, null, null);
        }
        try
        {
            var now = await outside.ReadDocumentAsync(setup, connection, row.Ref ?? "issue", row.Path, ct) ?? throw new ConnectionException($"{row.Path} isn't in {kind.Name} any more.");
            if (now.Revision != row.BaseRev)
            {
                await CheckNow(cv.Id, ct);
                throw new CanvasRefusedException(409, $"{row.Path} changed in {kind.Name} meanwhile: bring that change in, then save.");
            }
            var text = DocumentAgents.Text(docs.Open(cv.Id).State, format);
            var revision = await outside.SaveDocumentAsync(setup, connection, row.Ref ?? "issue", row.Path, text, ct);
            var names = editors.Select(e => e.Name).DefaultIfEmpty("someone").ToList();
            try { await outside.NoteAsync(setup, connection, row.Ref ?? "issue", row.Path, $"Edited in CoWork by {Projects.List(names)}.", ct); }
            catch (ConnectionException e) { log.LogInformation("Couldn't leave a note on {Id}: {Why}", row.Path, e.Message); }
            store.Append(_ => [new NewEvent(Canvases.Stream(cv.Id), "DocumentWrittenBack", new
            {
                canvasId = cv.Id, threadId = cv.ThreadId, channelId = cv.ChannelId, branch = (string?)null, into = (string?)null, commit = (string?)null, revision,
                pullRequest = (string?)null, number = (int?)null, text, editors = editors.Select(e => e.Id).ToArray(),
            }, person)]);
            return new WrittenBack("saved", null, null, null, null);
        }
        catch (ConnectionException e)
        {
            store.Append(_ => [new NewEvent(Canvases.Stream(cv.Id), "WriteBackFailed", new { canvasId = cv.Id, threadId = cv.ThreadId, channelId = cv.ChannelId, why = e.Message }, person)]);
            throw new CanvasRefusedException(502, $"{kind.Name} didn't take it: {e.Message}");
        }
    }

    (IConnectionKind Kind, KindSetup Setup, ConnectionRow Connection, IOutsideDocuments Docs) Outside(DocumentSourceRow row)
    {
        using var c = db.Open();
        var connection = ConnectionKinds.Get(c, row.ConnectionId);
        if (connection is null || connection.RemovedAt is not null) throw new CanvasRefusedException(400, "The connection this document came through was removed: an admin connects it again.");
        var kind = kinds.Find(connection.Kind) ?? throw new CanvasRefusedException(400, "This server no longer has the connection's kind.");
        if (kind is not IOutsideDocuments docs) throw new CanvasRefusedException(400, $"{kind.Name}'s documents don't open here.");
        var setup = kinds.Setup(c, kind) ?? throw new CanvasRefusedException(400, $"{kind.Name} isn't set up on this server.");
        return (kind, setup, connection, docs);
    }

    public static JsonArray Fields(IEnumerable<OutsideField> fields) => new(fields.Select(f => (JsonNode)new JsonObject { ["label"] = f.Label, ["value"] = f.Value }).ToArray());

    void Written(CanvasRow cv, long person, string branch, string? into, FileCommitted done, PullRequestOpened? pr, string text, List<(long Id, string Name, string Handle)> editors) =>
        store.Append(_ => [new NewEvent(Canvases.Stream(cv.Id), "DocumentWrittenBack", new
        {
            canvasId = cv.Id, threadId = cv.ThreadId, channelId = cv.ChannelId, branch, into, commit = done.Commit, revision = done.Revision,
            pullRequest = pr?.Url, number = pr?.Number, text, editors = editors.Select(e => e.Id).ToArray(),
        }, person)]);

    (IConnectionKind Kind, KindSetup Setup, ConnectionRow Connection, IRepositoryFiles Files) Reach(DocumentSourceRow row)
    {
        using var c = db.Open();
        var connection = ConnectionKinds.Get(c, row.ConnectionId);
        if (connection is null || connection.RemovedAt is not null) throw new CanvasRefusedException(400, "The connection this document came through was removed: an admin connects it again.");
        var kind = kinds.Find(connection.Kind) ?? throw new CanvasRefusedException(400, "This server no longer has the connection's kind.");
        if (kind is not IRepositoryFiles files) throw new CanvasRefusedException(400, $"{kind.Name}'s files don't open as documents.");
        var setup = kinds.Setup(c, kind) ?? throw new CanvasRefusedException(400, $"{kind.Name} isn't set up on this server.");
        return (kind, setup, connection, files);
    }

    KindSetup Setup(IConnectionKind kind)
    {
        using var c = db.Open();
        return kinds.Setup(c, kind) ?? throw new CanvasRefusedException(400, $"{kind.Name} isn't set up on this server.");
    }

    const string RowsSql = @"SELECT s.canvas_id AS CanvasId, s.kind, s.connection_id AS ConnectionId, s.resource, s.ref, s.path, s.base_text AS BaseText, s.base_rev AS BaseRev,
        s.outside_rev AS OutsideRev, s.outside_text AS OutsideText, s.outside_at AS OutsideAt, s.write_ref AS WriteRef, s.pull_request AS PullRequest,
        s.written_at AS WrittenAt, s.written_commit AS WrittenCommit, s.requested_by AS RequestedBy, s.requested_at AS RequestedAt,
        s.title, s.url, s.fields, s.read_only AS ReadOnly FROM document_sources s";

    public static DocumentSourceRow? Row(SqliteConnection c, long canvasId) => c.QueryFirstOrDefault<DocumentSourceRow>(RowsSql + " WHERE s.canvas_id=@canvasId", new { canvasId });
}

/// <summary>Check sources: every <see cref="DocumentSources.CheckEvery"/>, while documents from outside are open.</summary>
public sealed class DocumentSourcesChecker(DocumentSources sources) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(DocumentSources.CheckEvery);
        try { while (await timer.WaitForNextTickAsync(ct)) await sources.CheckAll(ct); }
        catch (OperationCanceledException) { }
    }
}
