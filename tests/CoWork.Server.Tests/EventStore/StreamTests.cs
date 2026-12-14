using Dapper;
using static CoWork.Server.Tests.EventStore.BusyServer;

namespace CoWork.Server.Tests.EventStore;

/// <summary>
/// Which facts each stream holds on a server that has had a bit of everything happen to it: the server's, a pool's, a thread's, a channel's,
/// an agent's and a project's; and what a new server's log starts with.
/// </summary>
public class StreamTests
{
    static HashSet<string> TypesIn(TestApp app, string streamLike)
    {
        using var c = app.Sql();
        return c.Query<string>("SELECT DISTINCT type FROM events WHERE stream_id LIKE @streamLike", new { streamLike }).ToHashSet();
    }

    [Fact]
    public async Task ServerStream_OfABusyServer_HoldsTheServersFacts()
    {
        await using var w = await ABusyServer();

        var types = TypesIn(w.App, "server");

        Assert.Equal(new[] { "InviteCreated", "InviteRevoked", "InviteUsed", "ModelProviderSet", "PersonJoined", "PersonRemoved", "RoleChanged", "SandboxIdleSet", "ServerIdAssigned", "ServerSetUp" }.ToHashSet(), types);
    }

    [Fact]
    public async Task PoolStream_OfABusyServer_HoldsThePoolsFacts()
    {
        await using var w = await ABusyServer();

        var types = TypesIn(w.App, "pool-%");

        Assert.Equal(new[] { "PoolConnected", "PoolCreated", "PoolDisconnected", "PoolEnrolled" }.ToHashSet(), types);
    }

    [Fact]
    public async Task ThreadStream_OfABusyServer_HoldsItsSandboxsFactsAndModelUsage()
    {
        await using var w = await ABusyServer();

        var types = TypesIn(w.App, "thread-%");

        Assert.Superset(new[] { "SandboxRequested", "SandboxPlaced", "SandboxStarted", "SandboxConnected", "SandboxSuspending", "SandboxSuspended", "SandboxFailed", "ModelUsageRecorded" }.ToHashSet(), types);
    }

    [Fact]
    public async Task ThreadStream_OfABusyServer_HoldsWorkRefused()
    {
        await using var w = await ABusyServer();

        var types = TypesIn(w.App, "thread-%");

        Assert.Contains("WorkRefused", types);
    }

    [Fact]
    public async Task ChannelStream_OfABusyServer_HoldsTheChannelsFacts()
    {
        await using var w = await ABusyServer();

        var types = TypesIn(w.App, "channel-%");

        Assert.Superset(new[] { "ChannelRenamed", "TopicChanged", "ChannelMadePublic", "MemberAdded", "MemberRemoved", "ChannelDeleted", "MessageRedacted", "MessageDeleted", "ChannelMovedToProject" }.ToHashSet(), types);
    }

    [Fact]
    public async Task AgentStream_OfABusyServer_HoldsTheAgentsFacts()
    {
        await using var w = await ABusyServer();

        var types = TypesIn(w.App, "agent-%");

        Assert.Equal(new[] { "AgentCreated", "AgentEdited", "AgentRemoved", "EnrolmentCodeIssued", "RunnerConnected", "RunnerDisconnected", "RunnerEnrolled" }.ToHashSet(), types);
    }

    [Fact]
    public async Task ProjectStream_OfABusyServer_HoldsTheProjectsFacts()
    {
        await using var w = await ABusyServer();

        var types = TypesIn(w.App, "project-%");

        Assert.Equal(new[] { "AgentAddedToProject", "AgentGrantsChanged", "ProjectCreated", "ProjectMemberAdded", "ProjectUpdated", "WorkspaceAdded" }.ToHashSet(), types);
    }

    [Fact]
    public async Task Log_OfANewServer_StartsWithItsSetUp()
    {
        using var app = new TestApp(); await app.Setup();
        using var c = app.Sql();

        var first = c.Query<string>("SELECT type FROM events WHERE stream_id<>'hosting' ORDER BY position LIMIT 3");      // not the server's own start (Hosting)

        Assert.Equal(new[] { "ServerSetUp", "PersonJoined", "ChannelCreated" }, first);
    }

    [Fact]
    public async Task Log_OfANewServer_SaysThePersonWhoSetItUpDidTheFirstThings()
    {
        using var app = new TestApp(); var alex = await app.Setup();
        using var c = app.Sql();

        var actors = c.Query<long?>("SELECT actor_id FROM events WHERE stream_id<>'hosting' ORDER BY position LIMIT 3").ToList();

        Assert.All(actors, a => Assert.Equal(alex.Id, a));
    }
}
