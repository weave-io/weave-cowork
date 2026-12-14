using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Hosting;

/// <summary>Start server: the server reports on itself. At start it records ServerVersionChanged when it runs a version the stream `hosting`
/// didn't last record, so even a server no updater reports to shows when its version changed.</summary>
public class StartServerTests
{
    static readonly BuildVersion Old = new(AnUpdater.Running, new DateTimeOffset(2026, 12, 13, 8, 55, 0, TimeSpan.Zero));
    static readonly BuildVersion New = new(AnUpdater.Next, new DateTimeOffset(2026, 12, 14, 18, 41, 0, TimeSpan.Zero));

    static TestApp AServerBuiltAs(BuildVersion v, string? existingDb = null) => new(existingDb: existingDb, services: s => s.AddSingleton(v));

    static IReadOnlyList<(string? From, string To)> VersionChanges(TestApp app)
    {
        using var c = app.Sql();
        return c.Query<(string? From, string To)>("SELECT json_extract(data,'$.from'), json_extract(data,'$.to') FROM events WHERE type='ServerVersionChanged' ORDER BY position").ToList();
    }

    [Fact]
    public void StartServer_OnANewServer_RecordsTheVersionItRuns()
    {
        using var app = AServerBuiltAs(Old);

        Assert.Equal([(null, AnUpdater.Running)], VersionChanges(app));
    }

    [Fact]
    public void StartServer_OnANewerVersion_RecordsTheChangeFromTheOldOne()
    {
        using var first = AServerBuiltAs(Old);
        first.Stop();

        using var second = AServerBuiltAs(New, existingDb: first.DbPath);

        Assert.Equal((AnUpdater.Running, AnUpdater.Next), VersionChanges(second)[^1]);
    }

    [Fact]
    public void StartServer_AgainOnTheSameVersion_RecordsNothing()
    {
        using var first = AServerBuiltAs(Old);
        first.Stop();

        using var second = AServerBuiltAs(Old, existingDb: first.DbPath);

        Assert.Single(VersionChanges(second));
    }

    [Fact]
    public void StartServer_ForABuildThatKnowsNoVersion_RecordsNothing()
    {
        using var app = AServerBuiltAs(new BuildVersion(null, null));

        Assert.Empty(VersionChanges(app));
    }
}
