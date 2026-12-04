using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// The model provider's key at rest. The gateway reads it back to forward model calls, so it can't be a hash: it is kept encrypted, with a key
/// ring kept in files under the data folder and never in the database. A copy of the database alone (a backup, a stolen file) doesn't hold the
/// key; a database from the build that kept it in plain text is encrypted when the new build starts; an older copy of the database put back over
/// a newer one (a roll-back) still reads; and a server whose key ring is gone says the key must be entered again, and doesn't fail.
/// </summary>
public class ModelProviderKeyAtRestTests
{
    const string ServersKey = "sk-server-secret-123";
    const string NewKey = "sk-server-secret-456";

    /// <summary>Alex set the model provider with the server's key, and Rosa's sandbox is in its turn with its thread token.</summary>
    sealed record AKeyedServer(TeamAgentWorld World, FakeUpstream Provider, FakeSandbox Box, string ThreadToken) : IAsyncDisposable
    {
        public TestApp App => World.App;
        public async ValueTask DisposeAsync() { await Box.DisposeAsync(); await World.DisposeAsync(); await Provider.DisposeAsync(); }
    }

    static async Task<AKeyedServer> AServerWithTheProvidersKey()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var up = await w.AModelProvider(ServersKey);
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher what does roundTax do?");
        return new AKeyedServer(w, up, box, spec.ThreadToken);
    }

    /// <summary>The server's process stops; its database and its data folder stay.</summary>
    static async Task Stopped(AKeyedServer k)
    {
        await k.Box.DisposeAsync();
        await k.World.Pool.DisposeAsync();
        k.App.Stop();
    }

    /// <summary>A new process starts on the same database and data folder (a restart, or the next build after an update).</summary>
    static TestApp StartedAgain(AKeyedServer k) => new(existingDb: k.App.DbPath);

    /// <summary>The database as the build before encryption left it: the key in plain text, in the table as it was then.</summary>
    static void AsTheBuildBeforeEncryptionLeftIt(string db)
    {
        using var c = new SqliteConnection($"Data Source={db};Pooling=False");
        c.Open();
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM pragma_table_info('server_secrets') WHERE name='protected'") > 0)
            c.Execute("ALTER TABLE server_secrets DROP COLUMN protected; DELETE FROM schema_migrations WHERE name LIKE '%.019_protected_secrets.sql'");
        c.Execute("UPDATE server_secrets SET value=@k WHERE key='model_api_key'", new { k = ServersKey });
    }

    /// <summary>Every byte the database keeps on disk: its file and the write-ahead log beside it.</summary>
    static byte[] TheDatabaseFiles(string db) => [.. new[] { db, db + "-wal" }.Where(File.Exists).SelectMany(ReadShared)];
    static byte[] ReadShared(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        f.CopyTo(ms);
        return ms.ToArray();
    }
    static bool Hold(byte[] bytes, string text) => bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0;

    /// <summary>A copy of the database made while the server runs, as auto-update makes one before each update; deleted on dispose.</summary>
    sealed record ADatabaseCopy(string Path) : IDisposable
    {
        public static ADatabaseCopy Of(TestApp app)
        {
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cowork-test-{Guid.NewGuid():N}-backup.db");
            using (var src = app.Sql())
            using (var dst = new SqliteConnection($"Data Source={path};Pooling=False"))
            { dst.Open(); src.BackupDatabase(dst); }
            return new ADatabaseCopy(path);
        }
        public void Dispose() { foreach (var f in new[] { Path, Path + "-wal", Path + "-shm" }) try { File.Delete(f); } catch { } }
    }

    /// <summary>A newer key in the key ring becomes the one new secrets are encrypted with, as it does every 90 days.</summary>
    static void TheKeyRingMovesOn(TestApp app) =>
        app.Services.GetRequiredService<IKeyManager>().CreateNewKey(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(90));

    static async Task<TestApp> StartedAgainWithoutItsKeyRing(AKeyedServer k)
    {
        await Stopped(k);
        if (Directory.Exists(k.App.KeyRingDir)) Directory.Delete(k.App.KeyRingDir, recursive: true);
        return StartedAgain(k);
    }

    // ---- the key on disk ----

    [Fact]
    public async Task ModelSettings_KeepTheProvidersKeyEncrypted()
    {
        await using var k = await AServerWithTheProvidersKey();

        var stored = k.World.Scalar<string>("SELECT value FROM server_secrets WHERE key='model_api_key'");

        Assert.DoesNotContain(ServersKey, stored);
    }

    [Fact]
    public async Task Database_OfAServerWithTheProvidersKey_HoldsNoPlainTextCopyOfIt()
    {
        await using var k = await AServerWithTheProvidersKey();
        await Stopped(k);

        var files = TheDatabaseFiles(k.App.DbPath);

        Assert.False(Hold(files, ServersKey));
    }

    [Fact]
    public async Task Restart_OnTheSameDataFolder_ForwardsTheProvidersKey()
    {
        await using var k = await AServerWithTheProvidersKey();
        await Stopped(k);
        using var again = StartedAgain(k);

        (await again.ClientWith(k.ThreadToken).CallModel()).EnsureSuccessStatusCode();

        Assert.Equal("Bearer " + ServersKey, Assert.Single(k.Provider.Seen).Authorization);
    }

    // ---- the upgrade from the build that kept the key in plain text ----

    /// <summary>What the upgrade below has to undo: the old build's database holds the key where anyone with the file can read it.</summary>
    [Fact]
    public async Task Database_AsTheBuildBeforeEncryptionLeftIt_HoldsThePlainTextKey()
    {
        await using var k = await AServerWithTheProvidersKey();
        await Stopped(k);

        AsTheBuildBeforeEncryptionLeftIt(k.App.DbPath);

        Assert.True(Hold(TheDatabaseFiles(k.App.DbPath), ServersKey));
    }

    [Fact]
    public async Task Upgrade_OfADatabaseWithThePlainTextKey_LeavesNoPlainTextCopyOfIt()
    {
        await using var k = await AServerWithTheProvidersKey();
        await Stopped(k);
        AsTheBuildBeforeEncryptionLeftIt(k.App.DbPath);

        using (var upgraded = StartedAgain(k)) upgraded.Stop();

        Assert.False(Hold(TheDatabaseFiles(k.App.DbPath), ServersKey));
    }

    [Fact]
    public async Task Upgrade_OfADatabaseWithThePlainTextKey_StillForwardsTheKey()
    {
        await using var k = await AServerWithTheProvidersKey();
        await Stopped(k);
        AsTheBuildBeforeEncryptionLeftIt(k.App.DbPath);
        using var upgraded = StartedAgain(k);

        (await upgraded.ClientWith(k.ThreadToken).CallModel()).EnsureSuccessStatusCode();

        Assert.Equal("Bearer " + ServersKey, Assert.Single(k.Provider.Seen).Authorization);
    }

    // ---- a roll-back: an older copy of the database put back, with the key ring as it is now ----

    [Fact]
    public async Task RollBack_ToACopyFromBeforeTheKeyRingMovedOn_ForwardsThatCopysKey()
    {
        await using var k = await AServerWithTheProvidersKey();
        using var before = ADatabaseCopy.Of(k.App);
        TheKeyRingMovesOn(k.App);
        (await k.World.Alex.Http.PutAsJsonAsync("/api/settings/models", new { kind = "openai-compatible", baseUrl = k.Provider.BaseUrl, apiKey = NewKey })).EnsureSuccessStatusCode();
        await Stopped(k);
        using var rolledBack = new TestApp(existingDb: before.Path, keyRing: k.App.KeyRingDir);

        (await rolledBack.ClientWith(k.ThreadToken).CallModel()).EnsureSuccessStatusCode();

        Assert.Equal("Bearer " + ServersKey, Assert.Single(k.Provider.Seen).Authorization);
    }

    // ---- a lost key ring ----

    [Fact]
    public async Task Gateway_AfterTheKeyRingIsLost_AsksAnAdminToEnterTheKeyAgain()
    {
        await using var k = await AServerWithTheProvidersKey();
        using var again = await StartedAgainWithoutItsKeyRing(k);

        var res = await again.ClientWith(k.ThreadToken).CallModel();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Contains("enters the key again in Server settings → Models", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Gateway_AfterTheKeyRingIsLost_SendsNothingToTheProvider()
    {
        await using var k = await AServerWithTheProvidersKey();
        using var again = await StartedAgainWithoutItsKeyRing(k);

        await again.ClientWith(k.ThreadToken).CallModel();

        Assert.Empty(k.Provider.Seen);
    }

    [Fact]
    public async Task ServerSettings_AfterTheKeyRingIsLost_SayTheKeyMustBeEnteredAgain()
    {
        await using var k = await AServerWithTheProvidersKey();
        using var again = await StartedAgainWithoutItsKeyRing(k);
        var alex = await again.SignIn("alex");

        var models = (await alex.Http.GetFromJsonAsync<JsonElement>("/api/settings/server")).GetProperty("models");

        Assert.True(models.GetProperty("keyUnreadable").GetBoolean());
    }

    [Fact]
    public async Task ModelSettings_AfterTheKeyRingIsLost_TakeTheKeyAgain()
    {
        await using var k = await AServerWithTheProvidersKey();
        using var again = await StartedAgainWithoutItsKeyRing(k);
        var alex = await again.SignIn("alex");
        (await alex.Http.PutAsJsonAsync("/api/settings/models", new { kind = "openai-compatible", baseUrl = k.Provider.BaseUrl, apiKey = NewKey })).EnsureSuccessStatusCode();

        (await again.ClientWith(k.ThreadToken).CallModel()).EnsureSuccessStatusCode();

        Assert.Equal("Bearer " + NewKey, Assert.Single(k.Provider.Seen).Authorization);
    }
}
