using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>A search's words as a vector, and from which model, so it's compared only with vectors that model made.</summary>
public sealed record QueryVector(string Model, float[] Vector, float Related);

/// <summary>
/// The vectors setting (Library, slice 7): <c>COWORK_LIBRARY__VECTORS</c> (on unless "off"), <c>COWORK_LIBRARY__MODELS</c> (the folder the
/// model's files are in or are fetched to, <c>{data}/models</c> unless given) and <c>COWORK_LIBRARY__MODELURL</c> (where to fetch them from
/// instead of the model's own source: a mirror). Off, or with no model, search is by words alone, as before.
/// </summary>
public sealed record VectorOptions(bool On, string Models, string? Source)
{
    public static VectorOptions From(IConfiguration cfg, string dataDir)
    {
        var s = cfg.GetSection("COWORK_LIBRARY");
        var on = !string.Equals(s["VECTORS"]?.Trim(), "off", StringComparison.OrdinalIgnoreCase);
        return new VectorOptions(on, string.IsNullOrWhiteSpace(s["MODELS"]) ? Path.Combine(dataDir, "models") : s["MODELS"]!, string.IsNullOrWhiteSpace(s["MODELURL"]) ? null : s["MODELURL"]);
    }
}

/// <summary>
/// The embedding model, once it's loaded (<see cref="VectorFiller"/> loads it at start): null until then, and always when vectors are off. A
/// search asks it for its words' vector, and goes by words alone without one.
/// </summary>
public sealed class Vectors
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ILogger? _log;
    private IEmbedder? _embedder;

    public Vectors(ILogger<Vectors> log) => _log = log;
    /// <summary>With a model already there (tests give a fake).</summary>
    public Vectors(IEmbedder embedder) => Use(embedder);

    public IEmbedder? Embedder => _embedder;
    /// <summary>Done once the model is loaded.</summary>
    public Task Ready => _ready.Task;

    public void Use(IEmbedder embedder) { _embedder = embedder; _ready.TrySetResult(); }

    /// <summary>The vector of a search's words, or null: no model, no words, or the model failed (the search goes on by words).</summary>
    public QueryVector? Query(IEnumerable<string> terms)
    {
        var text = string.Join(' ', terms).Trim();
        if (_embedder is not { } e || text.Length == 0) return null;
        try { return new QueryVector(e.Model, e.Embed(text), e.Related); }
        catch (Exception ex) { _log?.LogWarning(ex, "Couldn't make a vector of a search's words; searching by words alone"); return null; }
    }

    /// <summary>
    /// The nearest of <paramref name="candidates"/> (an id and its stored vector) to the query, most similar first: only those at or above the
    /// model's <see cref="IEmbedder.Related"/>, at most <paramref name="limit"/>. Exact: every candidate is compared.
    /// </summary>
    public static List<long> Nearest(IEnumerable<(long Id, byte[] Vector)> candidates, QueryVector q, int limit = 100) =>
        Top(candidates.Select(x => (x.Id, Score: VectorMath.Dot(VectorMath.FromBlob(x.Vector), q.Vector))), q, limit);

    /// <summary>
    /// <see cref="Nearest(IEnumerable{ValueTuple{long, byte[]}}, QueryVector, int)"/> over a query's rows (an id, then a vector), read one at a
    /// time into one buffer: nothing is kept or allocated per candidate, so thousands of cards are compared in milliseconds.
    /// </summary>
    public static List<long> Nearest(SqliteConnection c, string sql, object args, QueryVector q, int limit = 100)
    {
        var buffer = new byte[q.Vector.Length * sizeof(float)];
        var scored = new List<(long Id, float Score)>();
        using var rows = (System.Data.Common.DbDataReader)c.ExecuteReader(sql, args);
        while (rows.Read())
        {
            if (rows.GetBytes(1, 0, null, 0, 0) != buffer.Length) continue;          // another length is another model's: never compared
            rows.GetBytes(1, 0, buffer, 0, buffer.Length);
            scored.Add((rows.GetInt64(0), VectorMath.Dot(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(buffer), q.Vector)));
        }
        return Top(scored, q, limit);
    }

    static List<long> Top(IEnumerable<(long Id, float Score)> scored, QueryVector q, int limit) =>
        scored.Where(x => x.Score >= q.Related).OrderByDescending(x => x.Score).ThenByDescending(x => x.Id).Take(limit).Select(x => x.Id).ToList();
}

/// <summary>Where vectors are missing, and keeping them: the Catalogue's cards (Library) and search's documents (Conversation).</summary>
public interface IVectorKeeper
{
    string What { get; }
    /// <summary>Items with no vector from <paramref name="model"/>, and the text to make it from.</summary>
    List<(long Id, string Text)> Missing(SqliteConnection c, string model, int limit);
    /// <summary>The item's text now, or null when it's gone.</summary>
    string? TextOf(SqliteConnection c, long id);
    void Keep(SqliteConnection c, long id, string model, byte[] vector);
}

/// <summary>A card's vector: from its source's title, its topics and its facts, as the catalogue's full text has them.</summary>
public sealed class CardVectors : IVectorKeeper
{
    const string Text = "f.title || char(10) || f.topics || char(10) || f.facts";
    public string What => "cards";
    public List<(long Id, string Text)> Missing(SqliteConnection c, string model, int limit) =>
        c.Query<(long, string)>($@"SELECT k.n, {Text} FROM catalogue_cards k JOIN catalogue_fts f ON f.rowid = k.n
            LEFT JOIN catalogue_vectors v ON v.card_n = k.n AND v.model = @model WHERE v.card_n IS NULL ORDER BY k.n LIMIT @limit", new { model, limit }).ToList();
    public string? TextOf(SqliteConnection c, long id) =>
        c.ExecuteScalar<string?>($"SELECT {Text} FROM catalogue_cards k JOIN catalogue_fts f ON f.rowid = k.n WHERE k.n=@id", new { id });
    public void Keep(SqliteConnection c, long id, string model, byte[] vector) =>
        c.Execute("INSERT OR REPLACE INTO catalogue_vectors(card_n, model, vector) VALUES (@id,@model,@vector)", new { id, model, vector });
}

/// <summary>A document's vector (search's <c>document</c> kind): its title and the start of its latest named version (the model reads 512 tokens).</summary>
public sealed class DocumentVectors : IVectorKeeper
{
    const string Text = "f.title || char(10) || substr(f.body, 1, 4000)";
    public string What => "documents";
    public List<(long Id, string Text)> Missing(SqliteConnection c, string model, int limit) =>
        c.Query<(long, string)>($@"SELECT d.id, {Text} FROM search_docs d JOIN search_fts f ON f.rowid = d.id
            LEFT JOIN search_vectors v ON v.doc_id = d.id AND v.model = @model WHERE d.kind = 'document' AND d.gone = 0 AND v.doc_id IS NULL ORDER BY d.id LIMIT @limit",
            new { model, limit }).ToList();
    public string? TextOf(SqliteConnection c, long id) =>
        c.ExecuteScalar<string?>($"SELECT {Text} FROM search_docs d JOIN search_fts f ON f.rowid = d.id WHERE d.id=@id AND d.kind = 'document' AND d.gone = 0", new { id });
    public void Keep(SqliteConnection c, long id, string model, byte[] vector) =>
        c.Execute("INSERT OR REPLACE INTO search_vectors(doc_id, model, vector) VALUES (@id,@model,@vector)", new { id, model, vector });
}

/// <summary>
/// The vectoriser: loads the embedding model at start (fetching its files once when they aren't in the models folder; with vectors off, or a
/// file that doesn't match its SHA-256, it never loads and search stays by words), then makes the vectors the views are missing, after their
/// projections and outside their transactions, so a rebuild of thousands of cards never holds the database while a model runs. A vector is kept
/// only if its item still says what it was made from; one that changed meanwhile is made again on the next pass.
/// </summary>
public sealed class VectorFiller : BackgroundService
{
    private const int Batch = 32;
    private readonly Db _db;
    private readonly Vectors _vectors;
    private readonly VectorOptions _options;
    private readonly IHttpClientFactory _http;
    private readonly ILogger<VectorFiller> _log;
    private readonly IReadOnlyList<IVectorKeeper> _keepers = [new CardVectors(), new DocumentVectors()];
    private readonly SemaphoreSlim _wake = new(0), _one = new(1, 1);
    private readonly HashSet<(string, long, string)> _failed = [];

    public VectorFiller(Db db, IEventStore store, Vectors vectors, VectorOptions options, IHttpClientFactory http, ILogger<VectorFiller> log)
    {
        _db = db; _vectors = vectors; _options = options; _http = http; _log = log;
        store.Subscribe(_ => { try { _wake.Release(); } catch (SemaphoreFullException) { } });
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        if (_vectors.Embedder is null && _options.On) await LoadAsync(ct);
        while (!ct.IsCancellationRequested)
        {
            try { await FillAsync(ct); }
            catch (Exception e) when (e is not OperationCanceledException) { _log.LogWarning(e, "Couldn't make the views' missing vectors"); }
            try { await _wake.WaitAsync(TimeSpan.FromSeconds(1), ct); } catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>The model's files from the models folder, fetched once when missing; tried again every 10 minutes while the fetch fails.</summary>
    private async Task LoadAsync(CancellationToken ct)
    {
        var model = EmbeddingModel.BgeSmall;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!ModelFiles.Present(_options.Models, model))
                {
                    _log.LogInformation("Fetching the embedding model {Model} into {Folder}, once", model.Name, ModelFiles.Folder(_options.Models, model));
                    using var http = _http.CreateClient("models");
                    http.Timeout = TimeSpan.FromMinutes(10);
                    await ModelFiles.EnsureAsync(_options.Models, model, http, _options.Source, ct);
                }
                _vectors.Use(new OnnxEmbedder(model, ModelFiles.Folder(_options.Models, model)));
                _log.LogInformation("The embedding model {Model} is loaded: cards and documents are found by meaning as well as words", model.Name);
                return;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _log.LogWarning(e, "The embedding model {Model} isn't there, so search is by words alone; trying again in 10 minutes", model.Name);
            }
            try { await Task.Delay(TimeSpan.FromMinutes(10), ct); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Makes every missing vector now, on the calling thread. Returns how many it made.</summary>
    public async Task<int> FillAsync(CancellationToken ct = default)
    {
        if (_vectors.Embedder is not { } embedder) return 0;
        await _one.WaitAsync(ct);
        try
        {
            var made = 0;
            foreach (var keeper in _keepers)
                while (!ct.IsCancellationRequested)
                {
                    List<(long Id, string Text)> missing;
                    using (var c = _db.Open()) missing = keeper.Missing(c, embedder.Model, Batch + _failed.Count).Where(m => !_failed.Contains((keeper.What, m.Id, m.Text))).Take(Batch).ToList();
                    if (missing.Count == 0) break;
                    var vectors = new List<(long Id, string Text, byte[] Vector)>();
                    foreach (var (id, text) in missing)
                        try { vectors.Add((id, text, VectorMath.ToBlob(embedder.Embed(text)))); }
                        catch (Exception e) { _failed.Add((keeper.What, id, text)); _log.LogWarning(e, "Couldn't make a vector for one of the {What}; it's found by its words", keeper.What); }
                    var kept = 0;
                    using (var c = _db.Open())
                    {
                        c.Execute("BEGIN IMMEDIATE");
                        try
                        {
                            foreach (var (id, text, vector) in vectors)
                                if (keeper.TextOf(c, id) == text) { keeper.Keep(c, id, embedder.Model, vector); kept++; }
                            c.Execute("COMMIT TRANSACTION");
                        }
                        catch { try { c.Execute("ROLLBACK TRANSACTION"); } catch { /* already */ } throw; }
                    }
                    made += kept;
                    if (kept == 0 && vectors.Count < missing.Count) continue;      // only failures this round: they're skipped from now on
                    if (missing.Count < Batch) break;
                }
            return made;
        }
        finally { _one.Release(); }
    }
}
