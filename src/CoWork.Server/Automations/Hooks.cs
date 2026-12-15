using System.Text.Json;
using Dapper;

namespace CoWork.Server;

/// <summary>
/// Incoming webhooks (Automations): Receive webhook, an outside system's message, comes in as a command. POST /hooks/{id} with Standard
/// Webhooks' headers: the signature is checked against the automation's secret (and the one it replaced, for 24 hours), the timestamp against
/// the clock (5 minutes), and the webhook-id against what came before (the same id again is the same delivery: the first answer). Recorded as
/// WebhookReceived with the payload (its fields kept as they came, whether the automation uses them or not) and whether it meets the
/// automation's conditions, or WebhookRefused with why and no payload.
/// </summary>
public sealed class Hooks(Db db, IEventStore store, ServerSecrets secrets, TimeProvider time)
{
    public const string Route = "/hooks/{hookId}";
    public const int MaxBody = 256 * 1024;

    public sealed record Answer(int Status, string Message);

    public Answer Receive(string hookId, string? id, string? timestamp, string? signature, string body)
    {
        AutomationRow? a; string?[] keys;
        using (var c = db.Open())
        {
            a = c.QueryFirstOrDefault<AutomationRow>(Automations.Select + " WHERE hook_id=@hookId", new { hookId });
            if (a is null) return new(404, "No such webhook.");
            var oldUntil = c.ExecuteScalar<long?>("SELECT old_secret_until FROM automations WHERE member_id=@id", new { id = a.Id });
            keys = [secrets.Read(c, Automations.HookSecret(a.Id)).Value, oldUntil > time.GetUtcNow().ToUnixTimeMilliseconds() ? secrets.Read(c, Automations.OldHookSecret(a.Id)).Value : null];
            if (id is not null && c.ExecuteScalar<int>("SELECT COUNT(*) FROM automation_deliveries WHERE automation_id=@a AND webhook_id=@id AND state='received'", new { a = a.Id, id }) > 0)
                return new(200, "Received already.");
        }
        var refusal = StandardWebhooks.Refusal(keys.OfType<string>(), id, timestamp, signature, body, time.GetUtcNow().ToUnixTimeSeconds());
        JsonElement payload = default;
        if (refusal is null)
        {
            try { payload = JsonDocument.Parse(body).RootElement.Clone(); if (payload.ValueKind != JsonValueKind.Object) refusal = "its body isn't a JSON object"; }
            catch (JsonException) { refusal = "its body isn't JSON"; }
        }
        if (refusal is null && a.State != "on") refusal = "the automation is off";
        var stream = Automations.Stream(a.Id);
        var webhookId = id is { Length: > 0 and <= 200 } ? id : null;
        if (refusal is not null)
        {
            store.Append([new NewEvent(stream, "WebhookRefused", new { automationId = a.Id, webhookId, reason = refusal })]);
            return new(refusal.StartsWith("the automation") ? 409 : refusal.StartsWith("its body") ? 400 : 401, $"Refused: {refusal}.");
        }
        var matched = a.Parsed.Trigger.Accepts(payload);
        store.Append(d => d.Scalar<int>("SELECT COUNT(*) FROM automation_deliveries WHERE automation_id=@a AND webhook_id=@webhookId AND state='received'", new { a = a.Id, webhookId }) > 0 ? []
            : [new NewEvent(stream, "WebhookReceived", new { automationId = a.Id, webhookId, payload, matched })]);
        return new(200, matched ? "Received." : "Received; it doesn't meet the automation's conditions.");
    }
}
