using Dapper;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.EventStore.BusyServer;

namespace CoWork.Server.Tests.EventStore;

/// <summary>
/// Rebuilding the inline projections (the tables the app reads) from the events: in place, or into an empty database from the events alone,
/// gives the same tables and the same answers.
/// </summary>
public class InlineProjectionRebuildTests
{
    static IEventStore StoreOf(TestApp app) => app.Services.GetRequiredService<IEventStore>();

    /// <summary>A new database, migrated, holding only <paramref name="from"/>'s events; deleted on dispose.</summary>
    sealed class AnEmptyDatabaseWithTheEventsOf : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cowork-replay-{Guid.NewGuid():N}.db");
        public Db Db { get; }

        public AnEmptyDatabaseWithTheEventsOf(TestApp from)
        {
            Db = new Db(Path); Db.Migrate();
            using var c = Db.Open();
            c.Execute("ATTACH DATABASE @p AS old", new { p = from.DbPath });
            c.Execute("INSERT INTO events SELECT * FROM old.events");
            c.Execute("DETACH DATABASE old");
        }

        public void Dispose() { foreach (var f in new[] { Path, Path + "-wal", Path + "-shm" }) try { File.Delete(f); } catch { } }
    }

    /// <summary>The busy server reaches every projection the rebuild is checked against: if one of these is missing the rebuild tests prove less.</summary>
    [Fact]
    public async Task ABusyServer_HasRowsInEveryProjectionTheRebuildIsCheckedAgainst()
    {
        await using var w = await ABusyServer();

        var tables = ServerSnapshot.Tables(w.App.DbPath);

        Assert.Contains("channels: ", tables); Assert.Contains("posts: ", tables); Assert.Contains("[redacted]", tables);
        Assert.Contains("projects: ", tables); Assert.Contains("project_agents: ", tables); Assert.Contains("workspaces: ", tables);
        Assert.Contains("work_grants: ", tables); Assert.Contains("work_grant_people: ", tables); Assert.Contains("work_runners: ", tables);
        Assert.Contains("What the repository does", tables);
        Assert.Contains("pools: ", tables); Assert.Contains("sandboxes: ", tables); Assert.Contains("model_usage: ", tables); Assert.Contains("| sandbox |", tables);
        Assert.Contains("threads_to_archive: ", tables);
    }

    [Fact]
    public async Task RebuildProjections_WritesNoEvents()
    {
        await using var w = await ABusyServer();
        var head = StoreOf(w.App).Head();

        StoreOf(w.App).RebuildProjections();

        Assert.Equal(head, StoreOf(w.App).Head());
    }

    [Fact]
    public async Task RebuildProjections_InPlace_GivesTheSameTables()
    {
        await using var w = await ABusyServer();
        var before = ServerSnapshot.Tables(w.App.DbPath);

        StoreOf(w.App).RebuildProjections();

        Assert.Equal(before, ServerSnapshot.Tables(w.App.DbPath));
    }

    [Fact]
    public async Task RebuildProjections_InPlace_GivesTheSameAnswers()
    {
        await using var w = await ABusyServer();
        var before = await ServerSnapshot.Answers(w.App, w.Alex, w.Rosa);

        StoreOf(w.App).RebuildProjections();

        Assert.Equal(before, await ServerSnapshot.Answers(w.App, w.Alex, w.Rosa));
    }

    [Fact]
    public async Task RebuildProjections_IntoAnEmptyDatabaseFromTheEventsAlone_GivesTheSameTables()
    {
        await using var w = await ABusyServer();
        var before = ServerSnapshot.Tables(w.App.DbPath);
        using var fresh = new AnEmptyDatabaseWithTheEventsOf(w.App);

        new SqliteEventStore(fresh.Db, new IInlineProjection[] { new DirectoryProjection(), new ProjectProjection(), new WhoAgentsTakeWorkFrom(), new ThreadProjection(), new ThreadsToArchive(), new TaskStates(), new SandboxProjection(), new ArtifactProjection(), new ModelProviderProjection(), new HostingProjection(), new MemoryProjection(), new LibraryProjection(), new CardSources() }).RebuildProjections();

        Assert.Equal(before, ServerSnapshot.Tables(fresh.Path));
    }
}
