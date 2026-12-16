using System.Text;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>What a person typed into the search box: the words, and the filters taken out of it.</summary>
public sealed record SearchQuery(IReadOnlyList<string> Terms, IReadOnlyList<string> In, IReadOnlyList<string> From, bool ThreadsOnly)
{
    public bool IsEmpty => Terms.Count == 0 && In.Count == 0 && From.Count == 0 && !ThreadsOnly;

    /// <summary>`refund rounding in:#checkout-app from:@reviewer is:thread "half even"`. Unknown `x:y` words are searched for as words.</summary>
    public static SearchQuery Parse(string? q)
    {
        var terms = new List<string>(); var ins = new List<string>(); var froms = new List<string>(); var threads = false;
        foreach (var raw in Tokens(q ?? ""))
        {
            var t = raw;
            if (t.StartsWith("in:", StringComparison.OrdinalIgnoreCase) && t.Length > 3) { ins.Add(t[3..].TrimStart('#')); continue; }
            if (t.StartsWith("from:", StringComparison.OrdinalIgnoreCase) && t.Length > 5) { froms.Add(t[5..].TrimStart('@')); continue; }
            if (t.Equals("is:thread", StringComparison.OrdinalIgnoreCase)) { threads = true; continue; }
            if (t.Any(char.IsLetterOrDigit)) terms.Add(t);
        }
        return new SearchQuery(terms, ins.Where(s => s.Length > 0).ToList(), froms.Where(s => s.Length > 0).ToList(), threads);
    }

    /// <summary>Words split on spaces; "a quoted phrase" stays together.</summary>
    private static IEnumerable<string> Tokens(string q)
    {
        var sb = new StringBuilder(); var quoted = false;
        foreach (var ch in q)
        {
            if (ch == '"') { quoted = !quoted; if (!quoted && sb.Length > 0) { yield return sb.ToString(); sb.Clear(); } continue; }
            if (char.IsWhiteSpace(ch) && !quoted) { if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); } continue; }
            sb.Append(ch);
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    /// <summary>The FTS5 match: every word must be there (AND), each one quoted so nothing typed is FTS syntax; the last word is a prefix,
    /// so results arrive while the word is still being typed. The tokenizer stems both sides, so "rounds" matches "rounding".</summary>
    public string? Match()
    {
        if (Terms.Count == 0) return null;
        return string.Join(' ', Terms.Select((t, i) => "\"" + t.Replace("\"", "\"\"") + "\"" + (i == Terms.Count - 1 ? "*" : "")));
    }
}

/// <summary>
/// The search query over <see cref="SearchProjection"/>'s index. Visibility is part of the SQL (public channels, or private ones the caller is in),
/// so the counts and the pages are of what the caller may see. Threads are grouped from their matching messages.
/// </summary>
public static class Search
{
    public const char HitStart = '\u0002', HitEnd = '\u0003';         // snippet() marks matches with these; the browser turns them into <mark>

    sealed class Hit
    {
        public long DocId { get; set; } public string Kind { get; set; } = ""; public long PostId { get; set; } public long ChannelId { get; set; } public long? ThreadId { get; set; }
        public long? AuthorId { get; set; } public long OccurredAt { get; set; } public string Snippet { get; set; } = ""; public double Rank { get; set; } public bool Archived { get; set; }
    }

    /// <param name="visibility">Which channels' documents count, as a condition on a channel row <c>ch</c>: by default what a person sees
    /// (<see cref="Access.SeesChannel"/>); for an agent, what it may read from its thread (<see cref="AgentReads.Sql"/>, cowork_search).</param>
    /// <param name="vector">The words' vector (Library, slice 7): documents close to it in meaning are found too, though they share none of its
    /// words, fused with those that match by words, under the same <paramref name="visibility"/>. Null: by words alone.</param>
    public static object Run(SqliteConnection c, long me, SearchQuery q, int limit, int offset, string? visibility = null, QueryVector? vector = null)
    {
        if (q.IsEmpty) return new { empty = true, outcomes = new { total = 0, items = Array.Empty<object>() }, documents = new { total = 0, items = Array.Empty<object>() }, threads = new { total = 0, items = Array.Empty<object>() }, messages = new { total = 0, items = Array.Empty<object>() } };
        var match = q.Match();
        // the documents that match AND that the caller may see, with a rank (bm25: lower is better; no words: newest first) and a snippet
        var hits = match is null
            ? @"SELECT d.id AS doc_id, d.kind, d.ref_id AS post_id, d.channel_id, d.thread_id, d.author_id, d.occurred_at, d.archived,
                   substr(f.body, 1, 240) || CASE WHEN length(f.body) > 240 THEN '…' ELSE '' END AS snippet, -d.position AS rank
               FROM search_docs d JOIN search_fts f ON f.rowid = d.id"
            : $@"SELECT d.id AS doc_id, d.kind, d.ref_id AS post_id, d.channel_id, d.thread_id, d.author_id, d.occurred_at, d.archived,
                   snippet(search_fts, -1, char(2), char(3), '…', 32) AS snippet, bm25(search_fts, 4.0, 1.0) AS rank
               FROM search_fts JOIN search_docs d ON d.id = search_fts.rowid";
        var visible = @"d.gone = 0
              AND d.channel_id IN (SELECT ch.id FROM channels ch WHERE " + (visibility ?? Access.SeesChannel) + ")"     // who sees a channel: one rule (Access), projects included
            + (q.In.Count > 0 ? " AND d.channel_id IN (SELECT id FROM channels WHERE name IN @ins)" : "")
            + (q.From.Count > 0 ? " AND d.author_id IN (SELECT id FROM members WHERE handle IN @froms)" : "");
        var where = (match is null ? " WHERE " : " WHERE search_fts MATCH @match AND ") + visible;
        var sql = hits + where + " AND d.kind='message'";
        // documents with a title (an outcome, a document, an artifact): the title is weighted 4x
        const string Plain = @"SELECT d.id AS doc_id, d.kind, d.ref_id, d.channel_id, d.thread_id, d.author_id, d.occurred_at, d.archived, f.title AS title, substr(f.body, 1, 240) AS snippet, -d.position AS rank
               FROM search_docs d JOIN search_fts f ON f.rowid = d.id";
        string Titled(string kinds) => (match is null
            ? @"SELECT d.id AS doc_id, d.kind, d.ref_id, d.channel_id, d.thread_id, d.author_id, d.occurred_at, d.archived, f.title AS title, substr(f.body, 1, 240) AS snippet, -d.position AS rank
               FROM search_docs d JOIN search_fts f ON f.rowid = d.id"
            : @"SELECT d.id AS doc_id, d.kind, d.ref_id, d.channel_id, d.thread_id, d.author_id, d.occurred_at, d.archived, highlight(search_fts, 0, char(2), char(3)) AS title,
                   snippet(search_fts, 1, char(2), char(3), '…', 32) AS snippet, bm25(search_fts, 4.0, 1.0) AS rank
               FROM search_fts JOIN search_docs d ON d.id = search_fts.rowid") + where + $" AND d.kind IN ({kinds})";
        // outcomes: a resolved thread's title and summary, first
        var outcomeSql = Titled("'outcome'");
        // then documents: a document canvas, by its latest named version, and an artifact, by its latest version that isn't redacted
        var documentSql = Titled("'document','artifact'");
        var args = new DynamicParameters(new { me, m = me, match, ins = q.In, froms = q.From, limit, offset });

        // threads: grouped from their matching messages (the opening post or any reply), best match first; a thread whose opening post is gone isn't listed
        var threadSql = $@"WITH h AS MATERIALIZED ({sql}), g AS (SELECT thread_id, MIN(rank) AS rank, COUNT(*) AS matches, post_id AS best_post, snippet AS best_snippet, author_id AS best_author,
                MAX(archived) AS archived
                FROM h WHERE thread_id IS NOT NULL GROUP BY thread_id)
            SELECT g.thread_id AS root_id, g.rank, g.matches, g.best_post, g.best_snippet, g.best_author, g.archived, p.channel_id, p.author_id, p.body, p.created_at,
                (SELECT COUNT(*) FROM posts r WHERE r.thread_id = p.id AND r.kind = 'text' AND r.deleted = 0) AS reply_count
            FROM g JOIN posts p ON p.id = g.thread_id AND p.deleted = 0";
        var outcomeTotal = q.ThreadsOnly ? 0 : c.ExecuteScalar<int>($"SELECT COUNT(*) FROM ({outcomeSql})", args);
        var outcomes = q.ThreadsOnly ? new List<TitledHit>() : c.Query<TitledHit>(outcomeSql + " ORDER BY rank, ref_id DESC LIMIT @limit", args).ToList();
        int documentTotal; List<TitledHit> documents;
        if (q.ThreadsOnly) (documentTotal, documents) = (0, []);
        else if (match is null || vector is null)
        {
            documentTotal = c.ExecuteScalar<int>($"SELECT COUNT(*) FROM ({documentSql})", args);
            documents = c.Query<TitledHit>(documentSql + " ORDER BY rank, ref_id DESC LIMIT @limit", args).ToList();
        }
        else
        {
            // by words and by meaning: a document's vector is compared only where its words would be searched, so a vector never finds one the caller can't see
            var words = c.Query<long>($"SELECT doc_id FROM ({documentSql}) ORDER BY rank, ref_id DESC", args).ToList();
            args.Add("model", vector.Model);
            var near = Vectors.Nearest(c, "SELECT d.id, v.vector FROM search_vectors v JOIN search_docs d ON d.id = v.doc_id WHERE v.model=@model AND d.kind='document' AND " + visible, args, vector);
            var fused = VectorMath.Fuse(words, near);
            documentTotal = fused.Count;
            var page = fused.Take(limit).ToList();
            args.Add("page", page);
            // a document found by its words shows them marked; one found only by its meaning, its title and its first words
            var shown = c.Query<TitledHit>(documentSql + " AND d.id IN @page", args).ToDictionary(h => h.DocId);
            foreach (var h in c.Query<TitledHit>(Plain + " WHERE d.id IN @page", args)) shown.TryAdd(h.DocId, h);
            documents = page.Where(shown.ContainsKey).Select(id => shown[id]).ToList();
        }
        var threadTotal = c.ExecuteScalar<int>($"SELECT COUNT(*) FROM ({threadSql})", args);
        var threads = c.Query<ThreadHit>(threadSql + " ORDER BY g.rank, g.thread_id DESC LIMIT @limit", args).ToList();

        // messages: posts and thread replies (an opening post is shown as its thread)
        var msgWhere = " WHERE thread_id IS NULL OR thread_id <> post_id";
        var messageTotal = q.ThreadsOnly ? 0 : c.ExecuteScalar<int>($"WITH h AS MATERIALIZED ({sql}) SELECT COUNT(*) FROM h" + msgWhere, args);
        var messages = q.ThreadsOnly ? new List<Hit>() : c.Query<Hit>($"WITH h AS MATERIALIZED ({sql}) SELECT * FROM h" + msgWhere + " ORDER BY rank, post_id DESC LIMIT @limit OFFSET @offset", args).ToList();

        var channelNames = new Dictionary<long, string?>();
        string? Channel(long id) => channelNames.TryGetValue(id, out var n) ? n : channelNames[id] = Q.Channel(c, id)?.Name;
        var rootBodies = new Dictionary<long, string?>();
        string? Root(long id) => rootBodies.TryGetValue(id, out var b) ? b : rootBodies[id] = c.ExecuteScalar<string?>("SELECT body FROM posts WHERE id=@id AND deleted=0", new { id });

        return new
        {
            empty = false,
            query = new { terms = q.Terms, @in = q.In, from = q.From, isThread = q.ThreadsOnly },
            outcomes = new
            {
                total = outcomeTotal,
                items = outcomes.Select(o => new
                {
                    postId = o.RefId, threadId = o.ThreadId, channelId = o.ChannelId, channelName = Channel(o.ChannelId), authorId = o.AuthorId, at = o.OccurredAt,
                    title = o.Title, snippet = o.Snippet,
                    askedBy = c.ExecuteScalar<long?>("SELECT started_by FROM threads WHERE root_id=@t", new { t = o.ThreadId }),
                    done = c.ExecuteScalar<long?>("SELECT resolved_post FROM threads WHERE root_id=@t", new { t = o.ThreadId }) == o.RefId,
                    archived = o.Archived,          // a thread's end hides it from the list, never from search
                }),
            },
            documents = new
            {
                total = documentTotal,
                items = documents.Select(d =>
                {
                    // which version it was found in: a document's latest named version, an artifact's latest that isn't redacted
                    var (number, name) = d.Kind == "document"
                        ? c.Query<(int?, string?)>("SELECT number, name FROM document_versions WHERE canvas_id=@id ORDER BY number DESC LIMIT 1", new { id = d.RefId }).FirstOrDefault()
                        : (c.ExecuteScalar<int?>("SELECT MAX(version) FROM artifact_versions WHERE artifact_id=@id AND redacted=0", new { id = d.RefId }), null);
                    return new
                    {
                        kind = d.Kind, canvasId = d.Kind == "document" ? d.RefId : (long?)null, artifactId = d.Kind == "artifact" ? d.RefId : (long?)null,
                        threadId = d.ThreadId, channelId = d.ChannelId, channelName = Channel(d.ChannelId), authorId = d.AuthorId, at = d.OccurredAt,
                        title = d.Title, snippet = d.Snippet, version = number is null ? null : new { number, name }, archived = d.Archived,
                    };
                }),
            },
            threads = new
            {
                total = threadTotal,
                items = threads.Select(t => new
                {
                    rootId = t.RootId, channelId = t.ChannelId, channelName = Channel(t.ChannelId), authorId = t.AuthorId, at = t.CreatedAt,
                    // the thread's title (its name, its outcome's, or the first words of its opening post); what matched under it
                    title = ThreadList.TitleFor(c, t.RootId) ?? Excerpt(t.Body), replyCount = t.ReplyCount, matches = t.Matches,
                    agents = Q.ThreadAgentHandles(c, t.RootId),
                    match = new { postId = t.BestPost, authorId = t.BestAuthor, snippet = t.BestSnippet },
                    archived = t.Archived,
                }),
            },
            messages = new
            {
                total = messageTotal,
                items = messages.Select(m => new
                {
                    postId = m.PostId, channelId = m.ChannelId, channelName = Channel(m.ChannelId), threadId = m.ThreadId, authorId = m.AuthorId, at = m.OccurredAt,
                    snippet = m.Snippet, threadTitle = m.ThreadId is { } t ? ThreadList.TitleFor(c, t) ?? Excerpt(Root(t) ?? "", 60) : null,
                    archived = m.Archived,
                }),
            },
        };
    }

    private static string Excerpt(string text, int max = 140)
    {
        var s = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length > max ? s[..max].TrimEnd() + "…" : s;
    }

    /// <summary>A hit with a title: an outcome (its ref is the outcome's post), a document (its canvas) or an artifact.</summary>
    sealed class TitledHit
    {
        public long DocId { get; set; } public string Kind { get; set; } = ""; public long RefId { get; set; } public long ChannelId { get; set; } public long ThreadId { get; set; } public long? AuthorId { get; set; } public long OccurredAt { get; set; }
        public string Title { get; set; } = ""; public string Snippet { get; set; } = ""; public double Rank { get; set; } public bool Archived { get; set; }
    }

    sealed class ThreadHit
    {
        public long RootId { get; set; } public double Rank { get; set; } public int Matches { get; set; } public long BestPost { get; set; } public string BestSnippet { get; set; } = "";
        public long? BestAuthor { get; set; } public long ChannelId { get; set; } public long AuthorId { get; set; } public string Body { get; set; } = ""; public long CreatedAt { get; set; }
        public int ReplyCount { get; set; } public bool Archived { get; set; }
    }
}
