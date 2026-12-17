using System.Collections.Concurrent;
using Dapper;
using Microsoft.Data.Sqlite;
using YDotNet.Document;
using YDotNet.Document.Transactions;

namespace CoWork.Server;

/// <summary>An edit refused: nothing was relayed or recorded. <see cref="Status"/> is as for a canvas command (404: no such canvas, 400: anything else).</summary>
public sealed class EditRefusedException(int status, string why) : Exception(why)
{
    public int Status { get; } = status;
}

/// <summary>
/// Shared state (writing together): the canvases of a shared kind (<see cref="CanvasKindDeclaration.Shared"/>, the Document kind) are Yjs
/// documents everyone writes in at once. Edit document takes one author's change (a Yjs update), whatever the state, since a CRDT merges it with
/// everyone else's: it refuses only a canvas that's closed, read only (its package removed) or not shared, and a change too big. Whoever sends it
/// has been checked (the app hub: the person sees the thread; later the tools, for an agent).
/// <list type="bullet">
/// <item>It is merged at once into the canvas's live document, kept in memory while anyone edits it, and relayed at once to everyone who sees the
/// thread but the connection it came from (<c>canvas-update</c> on the app hub).</item>
/// <item>It is recorded in batches: one DocumentEdited per author (and whoever an agent acts for), in canvas-{id}, with that author's updates
/// since their last, once they've been quiet for <see cref="QuietFor"/>, at most every <see cref="RecordAtLeastEvery"/> while they keep typing
/// (Hocuspocus's defaults), when they leave and when the server stops. Typing every key would be an event per key. A browser sends its whole
/// document again after a reconnect, so a server that stops without recording loses nothing a browser still has; an edit no browser holds (an
/// agent's) is recorded at once.</item>
/// <item>Its document's state is the Shared documents view, inline from DocumentEdited, kept as a snapshot and a tail (as y-leveldb and Automerge
/// do): each DocumentEdited appends its updates to the tail (<c>document_updates</c>), which is folded into the snapshot (<c>canvas_documents</c>)
/// only once it holds more than <see cref="FoldAfter"/> updates or more bytes than the snapshot, so recording a batch costs the batch's size, not the
/// document's. <see cref="State"/> merges the two: what a document opens from and what an agent reads.</item>
/// </list>
/// </summary>
public sealed class SharedDocuments(IEventStore store, Db db, CanvasRegistry registry, Realtime rt, TimeProvider time, ILogger<SharedDocuments> log)
{
    public const int MaxUpdateBytes = 256 * 1024;
    public const int MaxStateBytes = 4 * 1024 * 1024;
    /// <summary>An author's batch is recorded once they've been quiet this long...</summary>
    public static TimeSpan QuietFor = TimeSpan.FromSeconds(2);
    /// <summary>...or once it has waited this long while they keep typing.</summary>
    public static TimeSpan RecordAtLeastEvery = TimeSpan.FromSeconds(10);
    /// <summary>A tail with more updates than this is folded into the snapshot, whatever its size. A keystroke's update takes about 5 µs to apply,
    /// so opening a document with a full tail costs a few milliseconds more than its snapshot alone (a 1 MB one takes about 16 ms), while a large
    /// document is rewritten only once per this many updates (about two minutes of three people typing).</summary>
    public const int FoldAfter = 2000;
    /// <summary>A live document nobody has edited for this long, with nothing waiting to be recorded, leaves memory.</summary>
    public static TimeSpan KeepIdle = TimeSpan.FromMinutes(10);

    sealed class Batch
    {
        public required CanvasActor By;
        /// <summary>A whiteboard step these updates are (an agent's Draw, or someone taking one back): recorded with them, alone.</summary>
        public System.Text.Json.Nodes.JsonObject? Step;
        public readonly List<byte[]> Updates = [];
        /// <summary>The Yjs clients whose writing these updates carried first: theirs, for who wrote what.</summary>
        public readonly HashSet<ulong> Clients = [];
        /// <summary>When its first update came, and its last.</summary>
        public DateTimeOffset Since, Last;
    }

    sealed class Live(Doc doc, long threadId, long channelId, long bytes)
    {
        public readonly Doc Doc = doc;
        public readonly long ThreadId = threadId, ChannelId = channelId;
        /// <summary>At least the size of its state: the snapshot it loaded and every update since (counted again when it would pass the most).</summary>
        public long Bytes = bytes;
        public DateTimeOffset Touched;
        public readonly Dictionary<(long Member, long? Behalf), Batch> Pending = [];
        public readonly object Recording = new();
        /// <summary>Who wrote what: the member each Yjs client in it is (recorded, and waiting to be).</summary>
        public readonly Dictionary<ulong, long> Authors = [];
    }

    readonly ConcurrentDictionary<long, Live> _live = new();
    readonly object _loading = new();

    /// <summary>The DocumentEdited event for one author's updates (Open canvas records a document's first state with it, too): the Yjs clients
    /// whose writing they carried first are the author's, or <paramref name="writtenBy"/>'s when someone else wrote the text (an artifact's).</summary>
    /// A whiteboard's step (an agent's Draw, or one taken back) is in <paramref name="step"/>: its id, what it did and each part's fields before
    /// and after.</summary>
    public static NewEvent Edited(long canvasId, long threadId, long channelId, IReadOnlyList<byte[]> updates, CanvasActor by, IEnumerable<ulong> clients, long? writtenBy = null,
        System.Text.Json.Nodes.JsonObject? step = null) =>
        new(Canvases.Stream(canvasId), "DocumentEdited", step is null
                ? new { canvasId, threadId, channelId, updates = updates.Select(Convert.ToBase64String).ToArray(), clients = clients.Order().ToArray(), writtenBy }
                : new { canvasId, threadId, channelId, updates = updates.Select(Convert.ToBase64String).ToArray(), clients = clients.Order().ToArray(), writtenBy, step },
            by.MemberId, by.OnBehalfOf, by.Correlation);

    /// <summary>A document's whole state now (everything recorded and everything still waiting to be), its canvas's version, and who wrote what
    /// (the member each Yjs client in it is).</summary>
    public (byte[] State, int Version, IReadOnlyDictionary<ulong, long> Authors) Open(long canvasId)
    {
        var live = Load(canvasId, forWriting: false);
        int version;
        using (var c = db.Open()) version = c.ExecuteScalar<int>("SELECT version FROM canvases WHERE id=@canvasId", new { canvasId });
        lock (live) return (Encode(live.Doc), version, new Dictionary<ulong, long>(live.Authors));
    }

    /// <summary>Edit document: merges one author's update, relays it at once to everyone else who sees the thread (all but
    /// <paramref name="fromConnection"/>), and keeps it for the author's next DocumentEdited. A whiteboard's step (<paramref name="step"/>) is
    /// recorded at once in a DocumentEdited of its own.</summary>
    public async Task Edit(long canvasId, CanvasActor by, byte[] update, string? fromConnection, bool system = false, System.Text.Json.Nodes.JsonObject? step = null)
    {
        // what the author wrote before the step is recorded first, so the step's event holds the step alone
        if (step is not null && _live.TryGetValue(canvasId, out var had)) Record(canvasId, had, b => b.By.MemberId == by.MemberId && b.By.OnBehalfOf == by.OnBehalfOf);
        if (update.Length == 0) throw new EditRefusedException(400, "That edit is empty.");
        if (update.Length > MaxUpdateBytes) throw new EditRefusedException(400, $"One edit is at most {MaxUpdateBytes / 1024} KB; that one is {update.Length / 1024} KB.");
        var live = Load(canvasId, forWriting: true, system);
        IReadOnlyList<ulong> clients;
        Monitor.Enter(live);
        while (!_live.TryGetValue(canvasId, out var current) || current != live)
        {
            // it left memory between loading and now (idle for KeepIdle): load it again
            Monitor.Exit(live);
            live = Load(canvasId, forWriting: true, system);
            Monitor.Enter(live);
        }
        try
        {
            if (live.Bytes + update.Length > MaxStateBytes)
            {
                live.Bytes = Encode(live.Doc).Length;
                if (live.Bytes + update.Length > MaxStateBytes) throw new EditRefusedException(400, $"A document holds at most {MaxStateBytes / 1024 / 1024} MB.");
            }
            var before = YjsStateVector.Of(live.Doc);
            using (var tx = live.Doc.WriteTransaction())
                if (tx.ApplyV1(update) != TransactionUpdateResult.Ok) throw new EditRefusedException(400, "That isn't an edit of this document (a Yjs update).");
            // the clients whose writing this edit brought first are this author's (a client written in before stays whoever's it was)
            clients = YjsStateVector.Advanced(before, YjsStateVector.Of(live.Doc)).Where(cl => live.Authors.TryAdd(cl, by.MemberId)).ToList();
            live.Bytes += update.Length;
            var now = time.GetUtcNow();
            live.Touched = now;
            var key = (by.MemberId, by.OnBehalfOf);
            if (!live.Pending.TryGetValue(key, out var batch)) live.Pending[key] = batch = new Batch { By = by, Since = now };
            batch.Updates.Add(update);
            batch.Step ??= step;
            batch.Clients.UnionWith(clients);
            batch.Last = now;
        }
        finally { Monitor.Exit(live); }
        // no browser holds it (an agent's): nothing would send it again if the server stopped before its batch was due
        if (fromConnection is null) Record(canvasId, live, b => b.By.MemberId == by.MemberId && b.By.OnBehalfOf == by.OnBehalfOf);
        var payload = new { canvasId, threadId = live.ThreadId, update = Convert.ToBase64String(update), by = by.MemberId, clients, step = (string?)step?["id"] };
        await (fromConnection is null ? rt.ToChannel(live.ChannelId, "canvas-update", payload) : rt.ToChannelExcept(live.ChannelId, fromConnection, "canvas-update", payload));
    }

    /// <summary>Records every batch whose author has been quiet for <see cref="QuietFor"/>, or that has waited <see cref="RecordAtLeastEvery"/>, and lets go of documents idle for <see cref="KeepIdle"/>. Returns how many
    /// DocumentEdited it recorded.</summary>
    public int FlushDue()
    {
        var now = time.GetUtcNow();
        var n = 0;
        foreach (var (id, live) in _live)
        {
            n += Record(id, live, b => now - b.Last >= QuietFor || now - b.Since >= RecordAtLeastEvery);
            lock (live) if (live.Pending.Count == 0 && now - live.Touched >= KeepIdle && _live.TryRemove(new(id, live))) live.Doc.Dispose();
        }
        return n;
    }

    /// <summary>Records every batch waiting (the server stops).</summary>
    public int FlushAll() => _live.Sum(kv => Record(kv.Key, kv.Value, _ => true));

    /// <summary>Records every batch waiting in one document (it's being committed or named: everyone's edits so far count).</summary>
    public int FlushDocument(long canvasId) => _live.TryGetValue(canvasId, out var live) ? Record(canvasId, live, _ => true) : 0;

    /// <summary>Records a member's batches, in every document (they left: their connection closed).</summary>
    public int FlushFor(long memberId) => _live.Sum(kv => Record(kv.Key, kv.Value, b => b.By.MemberId == memberId));

    int Record(long canvasId, Live live, Func<Batch, bool> due)
    {
        // one recording of a document at a time, taking its batches and appending them as one step: a flush (a commit's) that starts while
        // another (someone leaving) is under way waits for it, so what that one took is recorded when the flush returns
        lock (live.Recording) return RecordNow(canvasId, live, due);
    }

    int RecordNow(long canvasId, Live live, Func<Batch, bool> due)
    {
        List<Batch> ready;
        lock (live)
        {
            ready = live.Pending.Values.Where(due).ToList();
            foreach (var b in ready) live.Pending.Remove((b.By.MemberId, b.By.OnBehalfOf));
        }
        foreach (var b in ready)
        {
            try
            {
                store.Append(ctx =>
                {
                    // gone with its channel: there's nothing to record it in
                    if (ctx.Query<long>("SELECT id FROM canvases WHERE id=@canvasId", new { canvasId }).Count == 0) return [];
                    return [Edited(canvasId, live.ThreadId, live.ChannelId, b.Updates, b.By, b.Clients, step: b.Step)];
                });
            }
            catch (Exception e) { log.LogError(e, "Couldn't record {Count} edits by member {Member} in document {Canvas}", b.Updates.Count, b.By.MemberId, canvasId); }
        }
        return ready.Count;
    }

    Live Load(long canvasId, bool forWriting, bool system = false)
    {
        if (!forWriting && _live.TryGetValue(canvasId, out var have)) return have;
        using var c = db.Open();
        var row = Canvases.Find(c, canvasId) ?? throw new EditRefusedException(404, $"There's no canvas {canvasId}.");
        var k = registry.Find(row.Kind);
        if (k?.Declaration.Shared != true) throw new EditRefusedException(400, $"\"{row.Title}\" isn't a document: its state isn't shared.");
        if (forWriting && row.Status != "open") throw new EditRefusedException(400, $"\"{row.Title}\" is closed, so it can't change.");
        if (forWriting && k.Declaration.Package is { Removed: true }) throw new EditRefusedException(400, $"{k.Declaration.Label} was removed from this server, so \"{row.Title}\" is read-only now.");
        // a page read only here (decision 8) follows its service: only CoWork itself changes it, as the page changes there
        if (forWriting && !system && k is DocumentCanvas && DocumentCanvas.IsReadOnly(System.Text.Json.Nodes.JsonNode.Parse(row.Input)))
            throw new EditRefusedException(400, $"\"{row.Title}\" is read only here: it's written in its own service.");
        // a shared canvas in an archived thread is read only, whatever its kind (and whoever writes: CoWork too, for a page that follows its service)
        if (forWriting && Canvases.ArchivedRefusal(c, row) is { } archived) throw new EditRefusedException(409, archived);
        if (_live.TryGetValue(canvasId, out have)) return have;
        lock (_loading)
        {
            if (_live.TryGetValue(canvasId, out have)) return have;
            var (snapshot, tail) = Db.Snapshot(c, () => Stored(c, canvasId, null));
            var doc = new Doc();
            using (var tx = doc.WriteTransaction())
            {
                if (snapshot.Length > 0) tx.ApplyV1(snapshot);
                foreach (var u in tail) tx.ApplyV1(u);
            }
            var live = new Live(doc, row.ThreadId, row.ChannelId, snapshot.Length + tail.Sum(u => (long)u.Length)) { Touched = time.GetUtcNow() };
            foreach (var (client, member) in c.Query<(long Client, long Member)>("SELECT client_id, member_id FROM document_authors WHERE canvas_id=@canvasId", new { canvasId }))
                live.Authors[(ulong)client] = member;
            _live[canvasId] = live;
            return live;
        }
    }

    static byte[] Encode(Doc doc)
    {
        using var tx = doc.ReadTransaction();
        return tx.StateDiffV1(null!);
    }

    // ---- the Shared documents view: a snapshot and a tail ----

    /// <summary>A document's recorded state (the Shared documents view): its snapshot with its tail merged in, one Yjs update (v1) holding the
    /// whole document. Every reader of what's stored reads it here; one that writes the document reads <see cref="Open"/>, which has what's waiting
    /// to be recorded too. Inside <paramref name="tx"/> it reads that transaction's view.</summary>
    public static byte[] State(SqliteConnection c, long canvasId, SqliteTransaction? tx = null)
    {
        var (snapshot, tail) = Db.Snapshot(c, () => Stored(c, canvasId, tx));
        return tail.Count == 0 ? snapshot : Merge(snapshot, tail);
    }

    /// <summary>A document's state at <paramref name="version"/> of its stream (canvas-{id}): every DocumentEdited up to it merged, and none after.
    /// From the snapshot and the tail when the snapshot holds nothing later (<c>folded_through</c> is at most that version); otherwise replayed
    /// from the events. A version past the last is the state recorded now; what's still waiting to be recorded isn't in it.</summary>
    public byte[] StateAt(long canvasId, int version)
    {
        using (var c = db.Open())
        {
            var stored = Db.Snapshot(c, () =>
            {
                var folded = c.ExecuteScalar<int?>("SELECT folded_through FROM canvas_documents WHERE canvas_id=@canvasId", new { canvasId });
                if (folded is null || folded > version) return ((byte[], List<byte[]>)?)null;
                return (c.ExecuteScalar<byte[]>("SELECT state FROM canvas_documents WHERE canvas_id=@canvasId", new { canvasId })!,
                        c.Query<byte[]>("SELECT data FROM document_updates WHERE canvas_id=@canvasId AND version<=@version ORDER BY version, n", new { canvasId, version }).ToList());
            });
            if (stored is var (snapshot, tail)) return tail.Count == 0 ? snapshot : Merge(snapshot, tail);
        }
        return Merge(null, store.ReadStream(Canvases.Stream(canvasId))
            .Where(e => e.Type == "DocumentEdited" && e.Version <= version)
            .SelectMany(e => e.Data.GetProperty("updates").EnumerateArray().Select(u => Convert.FromBase64String(u.GetString()!))));
    }

    static (byte[] Snapshot, List<byte[]> Tail) Stored(SqliteConnection c, long canvasId, SqliteTransaction? tx) =>
        (c.ExecuteScalar<byte[]?>("SELECT state FROM canvas_documents WHERE canvas_id=@canvasId", new { canvasId }, tx) ?? [],
         c.Query<byte[]>("SELECT data FROM document_updates WHERE canvas_id=@canvasId ORDER BY version, n", new { canvasId }, tx).ToList());

    /// <summary>DocumentEdited, in the Shared documents view: its updates go on the document's tail, and the tail is folded into the snapshot once it
    /// holds more than <see cref="FoldAfter"/> updates or more bytes than the snapshot. Folding depends only on what's stored, so a rebuild from the
    /// events makes the same snapshots. Nothing else writes the snapshot's row, so its blob is written only when it's folded.</summary>
    public static void Recorded(ProjectionContext x, long canvasId, int version, IReadOnlyList<byte[]> updates, long at)
    {
        for (var n = 0; n < updates.Count; n++)
            x.Execute("INSERT INTO document_updates(canvas_id, version, n, data) VALUES (@canvasId,@version,@n,@data)", new { canvasId, version, n, data = updates[n] });
        var (count, bytes) = x.Query<(long, long)>("SELECT COUNT(*), COALESCE(SUM(length(data)), 0) FROM document_updates WHERE canvas_id=@canvasId", new { canvasId }).Single();
        var snapshot = x.Scalar<long?>("SELECT length(state) FROM canvas_documents WHERE canvas_id=@canvasId", new { canvasId }) ?? 0;
        if (count > FoldAfter || bytes > snapshot) Fold(x, canvasId, version, at);
    }

    static void Fold(ProjectionContext x, long canvasId, int version, long at)
    {
        var (snapshot, tail) = Stored(x.Conn, canvasId, x.Tx);
        var edits = x.Scalar<int>("SELECT COUNT(DISTINCT version) FROM document_updates WHERE canvas_id=@canvasId", new { canvasId });
        x.Execute(@"INSERT INTO canvas_documents(canvas_id, state, edits, updated_at, folded_through) VALUES (@canvasId,@state,@edits,@at,@version)
            ON CONFLICT(canvas_id) DO UPDATE SET state=excluded.state, edits=canvas_documents.edits+excluded.edits, updated_at=excluded.updated_at, folded_through=excluded.folded_through",
            new { canvasId, state = Merge(snapshot, tail), edits, at, version });
        x.Execute("DELETE FROM document_updates WHERE canvas_id=@canvasId", new { canvasId });
    }

    /// <summary>A Yjs state with updates merged into it.</summary>
    public static byte[] Merge(byte[]? state, IEnumerable<byte[]> updates)
    {
        using var doc = new Doc();
        using (var tx = doc.WriteTransaction())
        {
            if (state is { Length: > 0 }) tx.ApplyV1(state);
            foreach (var u in updates) tx.ApplyV1(u);
        }
        return Encode(doc);
    }
}

/// <summary>Records shared documents' edits in batches: every half second, what's been waiting <see cref="SharedDocuments.QuietFor"/>; all of it when
/// the server stops.</summary>
public sealed class SharedDocumentsRecorder(SharedDocuments docs) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        try { while (await timer.WaitForNextTickAsync(ct)) docs.FlushDue(); }
        catch (OperationCanceledException) { }
    }

    public override async Task StopAsync(CancellationToken ct)
    {
        await base.StopAsync(ct);
        docs.FlushAll();
    }
}
