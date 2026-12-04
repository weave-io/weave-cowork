using Dapper;
using static CoWork.Server.Tests.EventStore.BusyServer;

namespace CoWork.Server.Tests.EventStore;

/// <summary>
/// The log is safe to export: no token, enrolment code or invite code is in it, nor the model provider's key, nor who anyone is at the
/// sign-in provider. Those stay in tables of their own, as hashes where they can be.
/// </summary>
public class EventLogSecretsTests
{
    /// <summary>Every secret the server keeps beside the log: sign-in subjects and emails, runner token and code hashes, invite codes,
    /// thread token hashes, pool token hashes and the server's own secrets as stored (encrypted), and the model provider's key as Alex typed it.</summary>
    static List<string> TheSecretsTheServerKeeps(TestApp app)
    {
        using var c = app.Sql();
        return [ModelProviderKey, .. c.Query<string>(@"SELECT subject FROM logins UNION ALL SELECT email FROM logins UNION ALL SELECT token_hash FROM runner_secrets WHERE token_hash IS NOT NULL UNION ALL SELECT code_hash FROM runner_secrets WHERE code_hash IS NOT NULL
            UNION ALL SELECT code FROM invite_codes UNION ALL SELECT token_hash FROM thread_tokens UNION ALL SELECT token_hash FROM pool_secrets WHERE token_hash IS NOT NULL UNION ALL SELECT value FROM server_secrets")];
    }

    static string TheLog(TestApp app)
    {
        using var c = app.Sql();
        return string.Concat(c.Query<string>("SELECT data FROM events"));
    }

    /// <summary>The check below looks for every kind of secret: if this fails, it proves less.</summary>
    [Fact]
    public async Task TheSecretsTheServerKeeps_OnABusyServer_IncludeEveryKindAndTheModelProvidersKey()
    {
        await using var w = await ABusyServer();

        var secrets = TheSecretsTheServerKeeps(w.App);

        Assert.True(secrets.Count >= 9);
        Assert.Contains(ModelProviderKey, secrets);
    }

    [Fact]
    public async Task Log_OfABusyServer_HoldsNoSecretTheServerKeeps()
    {
        await using var w = await ABusyServer();
        var secrets = TheSecretsTheServerKeeps(w.App);

        var log = TheLog(w.App);

        Assert.All(secrets, s => Assert.DoesNotContain(s, log));
    }

    [Fact]
    public async Task Log_OfABusyServer_HoldsNoRunnersToken()
    {
        await using var w = await ABusyServer();

        var log = TheLog(w.App);

        Assert.DoesNotContain(w.Reviewer.Token, log);
    }
}
