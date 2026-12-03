using Dapper;

namespace CoWork.Server.Tests.Projects;

/// <summary>A project is its events: made with its people, its repository and its channels.</summary>
public class ProjectEventsTests
{
    [Fact]
    public async Task CreateProject_RecordsTheProjectItsPeopleAndItsRepository()
    {
        await using var w = await ProjectWorld.CheckoutApp(standup: true);

        using var c = w.App.Sql();
        Assert.Equal(new[] { "ProjectCreated", "ProjectMemberAdded", "ProjectMemberAdded", "ProjectMemberAdded", "WorkspaceAdded" },
            c.Query<string>("SELECT type FROM events WHERE stream_id=@s ORDER BY position", new { s = $"project-{w.Project}" }));
    }

    [Fact]
    public async Task CreateProject_RecordsItsChannelsInTheProject()
    {
        await using var w = await ProjectWorld.CheckoutApp(standup: true);

        using var c = w.App.Sql();
        Assert.Equal(w.Project, c.ExecuteScalar<long>("SELECT json_extract(data,'$.projectId') FROM events WHERE type='ChannelCreated' AND json_extract(data,'$.name')='checkout-app'"));
    }

    [Fact]
    public async Task CreateProject_MakesWhoCreatedItLead()
    {
        await using var w = await ProjectWorld.CheckoutApp(standup: true);

        using var c = w.App.Sql();
        Assert.Equal("lead", c.ExecuteScalar<string>("SELECT role FROM project_members WHERE project_id=@project AND member_id=@id", new { project = w.Project, id = w.Alex.Id }));
    }
}
