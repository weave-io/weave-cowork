using Dapper;
using Microsoft.AspNetCore.Routing;

namespace CoWork.Server;

public record ModelProviderBody(string? Kind, string? Name, string? BaseUrl, string? ApiKey);

public static partial class Api
{
    /// <summary>Server settings → Models (admins only): the model providers, adding one (checked first), checking, editing and removing one.
    /// No answer ever holds a key; a provider says only whether it has one and how its key ends.</summary>
    static void MapModelProviders(RouteGroupBuilder authed)
    {
        authed.MapGet("/settings/models/providers", (HttpContext ctx, Db db, ModelProviders providers) =>
        {
            using var c = db.Open();
            if (!Access.IsAdmin(c, Me(ctx))) return Err(403, "Only admins can do that.");
            return Results.Ok(new
            {
                providers = ModelProviders.All(c).Select(p => ProviderView(c, p, providers)).ToList(),
                kinds = providers.Kinds.All.Select(k => new { id = k.Id, label = k.Label, apis = k.Apis, needsAddress = k.NeedsAddress, needsKey = k.NeedsKey, keyRequired = k.KeyRequired }),
            });
        });

        // Check again in the dialog: what the admin entered, checked, nothing saved (an existing provider's own key when none is typed)
        authed.MapPost("/settings/models/providers/check", async (ModelProviderBody b, long? providerId, HttpContext ctx, Db db, ModelProviders providers) =>
        {
            using (var c = db.Open()) if (!Access.IsAdmin(c, Me(ctx))) return Err(403, "Only admins can do that.");
            var kind = b.Kind;
            if (providerId is { } id) using (var c = db.Open()) kind = ModelProviders.Find(c, id)?.Kind ?? kind;
            var tried = await providers.Try(new ModelProviders.Entry(kind, b.Name, b.BaseUrl, b.ApiKey), providerId, ctx.RequestAborted);
            return tried.Refused is not null ? Err(tried.Status, tried.Refused) : Results.Ok(new { check = CheckView(tried.Check!) });
        });

        authed.MapPost("/settings/models/providers", async (ModelProviderBody b, HttpContext ctx, Db db, ModelProviders providers, Realtime rt) =>
        {
            var me = Me(ctx);
            using (var c = db.Open()) if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
            var done = await providers.Add(new ModelProviders.Entry(b.Kind, b.Name, b.BaseUrl, b.ApiKey), me, ctx.RequestAborted);
            return await Answer(done, db, providers, rt);
        });

        authed.MapPut("/settings/models/providers/{id:long}", async (long id, ModelProviderBody b, HttpContext ctx, Db db, ModelProviders providers, Realtime rt) =>
        {
            var me = Me(ctx);
            using (var c = db.Open()) if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
            var done = await providers.Edit(id, new ModelProviders.Entry(null, b.Name, b.BaseUrl, b.ApiKey), me, ctx.RequestAborted);
            return await Answer(done, db, providers, rt);
        });

        authed.MapPost("/settings/models/providers/{id:long}/check", async (long id, HttpContext ctx, Db db, ModelProviders providers, Realtime rt) =>
        {
            var me = Me(ctx);
            using (var c = db.Open()) if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
            return await Answer(await providers.CheckAgain(id, me, ctx.RequestAborted), db, providers, rt);
        });

        authed.MapDelete("/settings/models/providers/{id:long}", async (long id, HttpContext ctx, Db db, ModelProviders providers, Realtime rt) =>
        {
            var me = Me(ctx);
            using (var c = db.Open()) if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
            var done = providers.Remove(id, me);
            if (done.Refused is not null) return Err(done.Status, done.Refused);
            await rt.ToAll("bootstrap-changed");
            return Results.Ok(new { ok = true });
        });
    }

    /// <summary>A command's answer: the provider as the list shows it; a failed check (422) with what the provider said, nothing saved.</summary>
    static async Task<IResult> Answer(ModelProviders.Outcome done, Db db, ModelProviders providers, Realtime rt)
    {
        if (done.Refused is not null) return Err(done.Status, done.Refused);
        if (done.Status == 422) return Results.Json(new { error = done.Check!.Error, check = CheckView(done.Check) }, statusCode: 422);
        await rt.ToAll("bootstrap-changed");
        using var c = db.Open();
        return Results.Ok(new { provider = ProviderView(c, ModelProviders.Find(c, done.Id!.Value)!, providers), check = CheckView(done.Check!) });
    }

    static object CheckView(ProviderCheck k) => new { works = k.Works, error = k.Error, models = k.Models, model = k.Model };

    /// <summary>One provider as Server settings → Models shows it: never its key, only whether it has one, whether it can be read, how it ends.</summary>
    static object ProviderView(Microsoft.Data.Sqlite.SqliteConnection c, ModelProviderRow p, ModelProviders providers)
    {
        var kind = providers.Kinds.Get(p.Kind);
        var key = providers.Key(c, p.Id);
        return new
        {
            id = p.Id, kind = p.Kind, kindLabel = kind?.Label ?? p.Kind, name = p.DisplayName, baseUrl = p.BaseUrl, apis = kind?.Apis ?? [],
            hasKey = key.Value is not null, keyUnreadable = key.Unreadable, keyEnding = providers.KeyEnding(c, p.Id),
            checkedAt = p.CheckedAt, works = p.Works, checkError = p.CheckError, models = p.ModelList, usedBy = ModelProviders.UsedBy(c, p.Id),
            copilotSignedIn = p.Kind == Gateway.Copilot ? Gateway.CopilotGitHubToken() is not null : (bool?)null,
            fromBefore = p.Name is null,         // the one provider set before there were several (ModelProviderSet)
        };
    }
}
