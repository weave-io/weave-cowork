using System.Text.Json;

namespace CoWork.Server;

/// <summary>
/// Services' inline projection (Identity): <c>services</c> and <c>service_channels</c> from <c>service-{id}</c> (with the service's row in
/// <c>members</c>, of kind 'service', so its posts have an author), and Recent sign-ins (<c>service_sign_ins</c>) from each post a service made
/// and each refusal. The token is in none of them: no event holds it.
/// </summary>
public sealed class ServiceProjection : IInlineProjection
{
    /// <summary>The handle of a service's row in members: one no person or agent can have (theirs are letters, digits, _ and -), so it never
    /// takes a handle from anyone and no mention can name it.</summary>
    public static string Handle(long id) => $"service:{id}";

    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "ServiceAdded":
            {
                var id = e.Long("serviceId");
                x.Execute("INSERT INTO members(id, kind, handle, display_name, created_at) VALUES (@id,'service',@h,@name,@at)",
                    new { id, h = Handle(id), name = e.Str("name"), at = e.OccurredAt });
                x.Execute(@"INSERT INTO services(member_id, name, preset, issuer, audience, claims, added_by, added_at)
                            VALUES (@id,@name,@preset,@issuer,@audience,@claims,@by,@at)",
                    new { id, name = e.Str("name"), preset = e.Str("preset"), issuer = e.Str("issuer"), audience = e.Str("audience"), claims = Claims(e), by = e.ActorId, at = e.OccurredAt });
                Channels(x, e, id);
                break;
            }
            case "ServiceChanged":
            {
                var id = e.Long("serviceId");
                x.Execute("UPDATE members SET display_name=@name WHERE id=@id", new { id, name = e.Str("name") });
                x.Execute("UPDATE services SET name=@name, preset=@preset, issuer=@issuer, audience=@audience, claims=@claims WHERE member_id=@id",
                    new { id, name = e.Str("name"), preset = e.Str("preset"), issuer = e.Str("issuer"), audience = e.Str("audience"), claims = Claims(e) });
                Channels(x, e, id);
                break;
            }
            case "ServiceRemoved":
            {
                // its posts stay, by it; it can't post again
                var id = e.Long("serviceId");
                x.Execute("UPDATE members SET removed=1 WHERE id=@id", new { id });
                x.Execute("UPDATE services SET removed=1 WHERE member_id=@id", new { id });
                x.Execute("DELETE FROM service_channels WHERE service_id=@id", new { id });
                break;
            }
            case "ServiceRefused":
                x.Execute("INSERT INTO service_sign_ins(position, service_id, at, ok, channel_id, reason, detail) VALUES (@pos,@id,@at,0,@ch,@reason,@detail)",
                    new { pos = e.Position, id = e.Long("serviceId"), at = e.OccurredAt, ch = e.LongOrNull("channelId"), reason = e.Str("reason"), detail = Raw(e, "said") });
                break;
            case "MessagePosted" when e.Data.TryGetProperty("service", out _):
                x.Execute("INSERT INTO service_sign_ins(position, service_id, at, ok, channel_id, post_id, detail) VALUES (@pos,@id,@at,1,@ch,@post,@detail)",
                    new { pos = e.Position, id = e.ActorId, at = e.OccurredAt, ch = e.Long("channelId"), post = e.Long("postId"), detail = Raw(e, "service") });
                break;
        }
    }

    static string Claims(StoredEvent e) => Raw(e, "claims") ?? "{}";
    static string? Raw(StoredEvent e, string name) => e.Data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v.GetRawText() : null;

    static void Channels(ProjectionContext x, StoredEvent e, long id)
    {
        x.Execute("DELETE FROM service_channels WHERE service_id=@id", new { id });
        if (e.Data.TryGetProperty("channelIds", out var ids) && ids.ValueKind == JsonValueKind.Array)
            foreach (var ch in ids.EnumerateArray())
                x.Execute("INSERT OR IGNORE INTO service_channels(service_id, channel_id) VALUES (@id,@ch)", new { id, ch = ch.GetInt64() });
    }
}
