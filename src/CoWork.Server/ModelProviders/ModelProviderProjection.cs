using System.Text.Json;

namespace CoWork.Server;

/// <summary>
/// The model gateway's inline projections (Sandboxing): <c>model_providers</c> (Server settings → Models, and where the gateway forwards) from
/// <c>model-provider-{id}</c>, with the stored <c>ModelProviderSet</c> (the "server" stream) read as provider 1's add; and <c>agent_models</c>,
/// the gateway's own view of each team agent's provider and model, from <c>AgentCreated</c>, <c>AgentEdited</c> and <c>AgentRemoved</c>.
/// </summary>
public sealed class ModelProviderProjection : IInlineProjection
{
    /// <summary>The provider that the one setting before there were several became.</summary>
    public const long FirstProvider = 1;

    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "ModelProviderSet":
                // stored name kept (stream "server"): provider 1, added or changed; a change makes its last check stale
                x.Execute(@"INSERT INTO model_providers(id, kind, name, base_url, added_by, added_at) VALUES (@id,@kind,NULL,@url,@by,@at)
                            ON CONFLICT(id) DO UPDATE SET kind=@kind, base_url=@url, removed=0, checked_at=NULL, works=NULL, check_error=NULL, models=NULL",
                    new { id = FirstProvider, kind = e.Str("kind"), url = e.Str("baseUrl") ?? "", by = e.ActorId, at = e.OccurredAt });
                Unassigned(x, FirstProvider);
                break;
            case "ModelProviderAdded":
            {
                var id = e.Long("providerId");
                x.Execute("INSERT INTO model_providers(id, kind, name, base_url, added_by, added_at) VALUES (@id,@kind,@name,@url,@by,@at)",
                    new { id, kind = e.Str("kind"), name = e.Str("name"), url = e.Str("baseUrl") ?? "", by = e.ActorId, at = e.OccurredAt });
                Unassigned(x, id);
                break;
            }
            case "ModelProviderEdited":
                x.Execute("UPDATE model_providers SET name=@name, base_url=@url, checked_at=NULL, works=NULL, check_error=NULL WHERE id=@id",
                    new { id = e.Long("providerId"), name = e.Str("name"), url = e.Str("baseUrl") ?? "" });
                break;
            case "ModelProviderChecked":
            {
                // a failed check that couldn't list the models keeps the ones the last check listed
                var models = e.Data.TryGetProperty("models", out var m) && m.ValueKind == JsonValueKind.Array && m.GetArrayLength() > 0 ? m.GetRawText() : null;
                // and whose account a sign-in on the server's machine is (a check that couldn't ask keeps the one it knew)
                x.Execute(@"UPDATE model_providers SET checked_at=@at, works=@works, check_error=@error, models=COALESCE(@models, models),
                            account=COALESCE(@account, account), plan=COALESCE(@plan, plan) WHERE id=@id",
                    new { id = e.Long("providerId"), at = e.OccurredAt, works = e.Bool("works") ? 1 : 0, error = e.Str("error"), models, account = e.Str("account"), plan = e.Str("plan") });
                break;
            }
            case "ModelProviderRemoved":
                x.Execute("UPDATE model_providers SET removed=1 WHERE id=@id", new { id = e.Long("providerId") });
                break;

            case "AgentCreated" when e.Str("placement") == "pool":
                // an agent from before there were several names no provider: it gets the first one there is (and, with none yet, the first added)
                x.Execute("INSERT OR REPLACE INTO agent_models(agent_id, provider_id, model) VALUES (@id, COALESCE(@provider, (SELECT MIN(id) FROM model_providers WHERE removed=0)), @model)",
                    new { id = e.Long("agentId"), provider = e.LongOrNull("modelProviderId"), model = e.Str("model") });
                break;
            case "AgentEdited":
            {
                var id = e.Long("agentId");
                if (e.Str("model") is { } model) x.Execute("UPDATE agent_models SET model=@model WHERE agent_id=@id", new { model, id });
                if (e.LongOrNull("modelProviderId") is { } provider) x.Execute("UPDATE agent_models SET provider_id=@provider WHERE agent_id=@id", new { provider, id });
                break;
            }
            case "AgentRemoved":
                x.Execute("DELETE FROM agent_models WHERE agent_id=@id", new { id = e.Long("agentId") });
                break;
        }
    }

    /// <summary>Team agents that have no provider yet (made before any was added) get this one.</summary>
    static void Unassigned(ProjectionContext x, long provider) =>
        x.Execute("UPDATE agent_models SET provider_id=@provider WHERE provider_id IS NULL", new { provider });
}
