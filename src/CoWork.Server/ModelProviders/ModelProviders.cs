using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>A model provider as Server settings → Models and the gateway read it (<c>model_providers</c>).</summary>
public sealed class ModelProviderRow
{
    public long Id { get; set; }
    public string Kind { get; set; } = "";
    public string? Name { get; set; }
    public string BaseUrl { get; set; } = "";
    public long? CheckedAt { get; set; }
    public bool? Works { get; set; }
    public string? CheckError { get; set; }
    public string? Models { get; set; }
    /// <summary>For a kind that reads a sign-in on the server's machine: whose account it was, and its plan, when it was last checked.</summary>
    public string? Account { get; set; }
    public string? Plan { get; set; }
    public bool Removed { get; set; }

    public IReadOnlyList<string> ModelList => Models is null ? [] : JsonSerializer.Deserialize<string[]>(Models) ?? [];

    /// <summary>Its name, or for the provider set before there were several, one made from its kind and address ("openrouter.ai").</summary>
    public string DisplayName => !string.IsNullOrWhiteSpace(Name) ? Name
        : Kind == Gateway.Copilot ? "Your Copilot plan, on this machine"
        : Uri.TryCreate(BaseUrl, UriKind.Absolute, out var u) ? u.Host : Kind;
}

/// <summary>
/// Model providers, as commands and the views they read (Sandboxing, the gateway's part): add, edit, check and remove a provider, and which
/// provider and model a team agent's calls go to. A provider's key goes to <see cref="ServerSecrets"/>, encrypted, in the same transaction as its
/// event, and never into an event or back to a browser. Nothing is saved until a check passes.
/// </summary>
public sealed class ModelProviders(Db db, IEventStore store, ServerSecrets secrets, ModelProviderKinds kinds)
{
    public ModelProviderKinds Kinds => kinds;

    public static ModelProviderRow? Find(SqliteConnection c, long id) =>
        c.QueryFirstOrDefault<ModelProviderRow>("SELECT * FROM model_providers WHERE id=@id AND removed=0", new { id });

    public static IReadOnlyList<ModelProviderRow> All(SqliteConnection c) =>
        c.Query<ModelProviderRow>("SELECT * FROM model_providers WHERE removed=0 ORDER BY id").ToList();

    /// <summary>Which provider a team agent's calls go to, and the model it asks for (Agents' models, the gateway's own view).</summary>
    public static (ModelProviderRow? Provider, string? Model) ForAgent(SqliteConnection c, long agentId)
    {
        var row = c.QueryFirstOrDefault<(long? ProviderId, string? Model)>("SELECT provider_id, model FROM agent_models WHERE agent_id=@agentId", new { agentId });
        return (row.ProviderId is { } p ? Find(c, p) : null, row.Model);
    }

    /// <summary>How many team agents (not removed) use the provider.</summary>
    public static int UsedBy(SqliteConnection c, long id) =>
        c.ExecuteScalar<int>("SELECT COUNT(*) FROM agent_models am JOIN members m ON m.id=am.agent_id WHERE am.provider_id=@id AND m.removed=0", new { id });

    /// <summary>The provider's key as the server can read it (none for a kind without one).</summary>
    public SecretRead Key(SqliteConnection c, long id) => secrets.Read(c, ServerSecrets.ProviderKey(id));

    /// <summary>The last four characters of its key, so an admin can tell keys apart; never more.</summary>
    public string? KeyEnding(SqliteConnection c, long id) => Key(c, id).Value is { Length: >= 8 } k ? k[^4..] : null;

    /// <summary>What an admin entered for a provider, before it's saved.</summary>
    public sealed record Entry(string? Kind, string? Name, string? BaseUrl, string? ApiKey);

    /// <summary>A command's outcome: the provider's id and its check, or why it was refused (and the status to answer with).</summary>
    public sealed record Outcome(long? Id, ProviderCheck? Check, string? Refused = null, int Status = 200);

    /// <summary>Checks what an admin entered, saving nothing ("Check again" in the dialog).</summary>
    public async Task<Outcome> Try(Entry entry, long? existing, CancellationToken ct)
    {
        if (kinds.Get(entry.Kind) is not { } kind) return new(null, null, "Pick a kind of model provider.", 400);
        string? key = string.IsNullOrWhiteSpace(entry.ApiKey) ? null : entry.ApiKey.Trim();
        if (key is null && existing is { } id)
            using (var c = db.Open())
            {
                var stored = Key(c, id);
                if (stored.Unreadable) return new(null, null, "Its key can't be read on this server any more: enter it again.", 400);
                key = stored.Value;
            }
        if (kind.KeyRequired && key is null) return new(null, null, "Add its API key.", 400);
        ProviderAccess access;
        try { access = await kind.Access(entry.BaseUrl, key, ct); }
        catch (ModelProviderException e) { return new(null, null, e.Message, 400); }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(CheckTimeout);
        try { return new(existing, await Whose(kind, await kind.Check(access, limit.Token), limit.Token)); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { return new(existing, ProviderCheck.Failed($"{access.BaseUrl} didn't answer within {CheckTimeout.TotalSeconds:0} seconds.")); }
    }

    /// <summary>A check of a kind that reads a sign-in on the server's machine says whose account it is, so the list and People can say whose plan
    /// the team agents spend.</summary>
    static async Task<ProviderCheck> Whose(IModelProviderKind kind, ProviderCheck check, CancellationToken ct) =>
        await kind.SignIn(ct) is { SignedIn: true } s ? check with { Account = s.Login, Plan = s.Plan } : check;

    /// <summary>How long a check may take before it counts as not working.</summary>
    public static TimeSpan CheckTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Add model provider: checked first; saved (ModelProviderAdded and ModelProviderChecked, its key in the server's secrets) only
    /// when the check passes.</summary>
    public async Task<Outcome> Add(Entry entry, long by, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(entry.Name)) return new(null, null, "Give it a name.", 400);
        var tried = await Try(entry, null, ct);
        if (tried.Refused is not null) return tried;
        if (!tried.Check!.Works) return tried with { Status = 422 };
        var kind = kinds.Get(entry.Kind)!;
        var name = entry.Name.Trim();
        var baseUrl = kind.NeedsAddress ? entry.BaseUrl!.Trim().TrimEnd('/') : "";
        var plain = kind.NeedsKey && !string.IsNullOrWhiteSpace(entry.ApiKey) ? entry.ApiKey.Trim() : null;
        long id = 0; string? refused = null;
        store.Append(d =>
        {
            refused = null;
            if (d.Scalar<int>("SELECT COUNT(*) FROM model_providers WHERE removed=0 AND lower(COALESCE(name,''))=lower(@name)", new { name }) > 0)
            { refused = "There's already a model provider with that name."; return Array.Empty<NewEvent>(); }
            id = d.NextId("model_providers");
            if (id == ModelProviderProjection.FirstProvider) id = d.NextId("model_providers");   // 1 is the setting from before there were several
            var keyName = ServerSecrets.ProviderKey(id);
            if (plain is not null) ServerSecrets.Write(d, keyName, secrets.Protect(keyName, plain));
            var stream = $"model-provider-{id}";
            return new[]
            {
                new NewEvent(stream, "ModelProviderAdded", new { providerId = id, kind = kind.Id, name, baseUrl, key = plain is null ? null : keyName }, by),
                Checked(id, tried.Check, by, causedBy: 0),
            };
        });
        return refused is not null ? new(null, null, refused, 409) : new(id, tried.Check);
    }

    /// <summary>Edit model provider: a new name, address or key, checked first like an add.</summary>
    public async Task<Outcome> Edit(long id, Entry entry, long by, CancellationToken ct)
    {
        ModelProviderRow? row;
        using (var c = db.Open()) row = Find(c, id);
        if (row is null) return new(null, null, "No such model provider.", 404);
        if (string.IsNullOrWhiteSpace(entry.Name)) return new(null, null, "Give it a name.", 400);
        var tried = await Try(entry with { Kind = row.Kind }, id, ct);
        if (tried.Refused is not null) return tried;
        if (!tried.Check!.Works) return tried with { Status = 422 };
        var kind = kinds.Get(row.Kind)!;
        var name = entry.Name.Trim();
        var baseUrl = kind.NeedsAddress ? entry.BaseUrl!.Trim().TrimEnd('/') : "";
        var plain = kind.NeedsKey && !string.IsNullOrWhiteSpace(entry.ApiKey) ? entry.ApiKey.Trim() : null;
        var keyName = ServerSecrets.ProviderKey(id);
        var protectedKey = plain is null ? null : secrets.Protect(keyName, plain);
        string? refused = null;
        store.Append(d =>
        {
            refused = null;
            if (d.Scalar<int>("SELECT COUNT(*) FROM model_providers WHERE removed=0 AND id<>@id AND lower(COALESCE(name,''))=lower(@name)", new { id, name }) > 0)
            { refused = "There's already a model provider with that name."; return Array.Empty<NewEvent>(); }
            if (protectedKey is not null) ServerSecrets.Write(d, keyName, protectedKey);
            return new[]
            {
                new NewEvent($"model-provider-{id}", "ModelProviderEdited", new { providerId = id, name, baseUrl, keyReplaced = protectedKey is not null }, by),
                Checked(id, tried.Check, by, causedBy: 0),
            };
        });
        return refused is not null ? new(null, null, refused, 409) : new(id, tried.Check);
    }

    /// <summary>Check model provider ("Check again" in the list): records whether it works, and its models.</summary>
    public async Task<Outcome> CheckAgain(long id, long? by, CancellationToken ct)
    {
        ModelProviderRow? row;
        using (var c = db.Open()) row = Find(c, id);
        if (row is null) return new(null, null, "No such model provider.", 404);
        var tried = await Try(new Entry(row.Kind, row.Name, row.BaseUrl, null), id, ct);
        var check = tried.Check ?? ProviderCheck.Failed(tried.Refused!);
        store.Append(new[] { Checked(id, check, by) });
        return new(id, check);
    }

    /// <summary>Remove model provider: refused while a team agent uses it. Its key goes with it.</summary>
    public Outcome Remove(long id, long by)
    {
        string? refused = null; var status = 200;
        store.Append(d =>
        {
            refused = null;
            if (d.Scalar<int>("SELECT COUNT(*) FROM model_providers WHERE id=@id AND removed=0", new { id }) == 0) { refused = "No such model provider."; status = 404; return Array.Empty<NewEvent>(); }
            var used = d.Scalar<int>("SELECT COUNT(*) FROM agent_models am JOIN members m ON m.id=am.agent_id WHERE am.provider_id=@id AND m.removed=0", new { id });
            if (used > 0)
            {
                refused = used == 1 ? "A team agent uses it: give that agent another model provider first." : $"{used} team agents use it: give them another model provider first.";
                status = 409; return Array.Empty<NewEvent>();
            }
            ServerSecrets.Remove(d, ServerSecrets.ProviderKey(id));
            return new[] { new NewEvent($"model-provider-{id}", "ModelProviderRemoved", new { providerId = id }, by) };
        });
        return new(refused is null ? id : null, null, refused, status);
    }

    static NewEvent Checked(long id, ProviderCheck check, long? by, int? causedBy = null) =>
        new($"model-provider-{id}", "ModelProviderChecked", new { providerId = id, works = check.Works, error = check.Error, models = check.Models, model = check.Model, account = check.Account, plan = check.Plan }, by, CausedByIndex: causedBy);
}
