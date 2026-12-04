using Microsoft.Data.Sqlite;

namespace CoWork.Server.Tests.EventStore;

/// <summary>
/// A copy of a database made by the `main` build of round 1 (commit 291ef6b; tests/fixtures/make-legacy-db.mjs), before the tables were
/// written down as events: two people and one removed, three agents and a removed one, public, private and voice channels, a thread with a
/// tool call and an approval, an agent that mentions another, queued messages, and (in legacy-main-round1.expected.json) the answers the old
/// server gave over its API. Its people had passwords, which no longer sign anyone in. Deleted on dispose.
/// </summary>
public sealed class LegacyDatabase : IDisposable
{
    public string Path { get; }

    LegacyDatabase(Action<SqliteConnection>? change)
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cowork-legacy-{Guid.NewGuid():N}.db");
        File.Copy(Fixture("legacy-main-round1.db"), Path);
        if (change is null) return;
        using var c = Connect(); change(c);
    }

    /// <summary>The fixture as the round 1 build left it.</summary>
    public static LegacyDatabase ALegacyDatabase() => new(null);

    /// <summary>The fixture, changed by <paramref name="change"/> before any server opens it.</summary>
    public static LegacyDatabase ALegacyDatabaseWhere(Action<SqliteConnection> change) => new(change);

    public static string Fixture(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    /// <summary>A connection to the file without a server (and without pooling, so the file can be deleted).</summary>
    public SqliteConnection Connect() { var c = new SqliteConnection($"Data Source={Path};Pooling=False"); c.Open(); return c; }

    /// <summary>A person from the fixture signs in with single sign-on: the test gives them the provider's identity for their handle first.</summary>
    public static async Task<Person> SignIn(TestApp app, string user)
    {
        app.LinkSso(user);
        return await app.SignIn(user);
    }

    public void Dispose()
    {
        foreach (var f in new[] { Path, Path + "-wal", Path + "-shm" }) try { File.Delete(f); } catch { }
        try { Directory.Delete(System.IO.Path.ChangeExtension(Path, null) + "-keys", recursive: true); } catch { }      // the key ring the server made beside it
    }
}
