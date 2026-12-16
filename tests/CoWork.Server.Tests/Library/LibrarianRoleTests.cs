using System.Net;
using Dapper;

namespace CoWork.Server.Tests.Library;

/// <summary>The librarian role (docs/build/library.md, slice 2): a lead turns a project's library on, which gives the role to the built-in
/// librarian unless the lead gives it to another team agent enabled in the project. One holder per project; nobody but a lead changes it.</summary>
public class LibrarianRoleTests
{
    [Fact]
    public async Task TurnLibraryOn_ByALead_GivesTheRoleToTheBuiltInLibrarian()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        var librarian = await w.TheLibrarian();

        (await w.TurnOn(w.Rosa)).EnsureSuccessStatusCode();

        var given = w.App.Events("LibrarianRoleGiven").Single();
        Assert.Equal(($"library-{w.Growth}", librarian, w.Rosa.Id), (given.StreamId, given.Long("agentId"), given.ActorId));
    }

    [Fact]
    public async Task TurnLibraryOn_ByALead_EnablesTheBuiltInLibrarianInTheProject()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        var librarian = await w.TheLibrarian();

        (await w.TurnOn(w.Rosa)).EnsureSuccessStatusCode();

        Assert.Equal("members", w.App.Sql().ExecuteScalar<string>("SELECT takes_work_from FROM project_agents WHERE project_id=@Growth AND agent_id=@librarian", new { w.Growth, librarian }));
    }

    [Fact]
    public async Task TurnLibraryOn_ByALead_SaysItIsOnAndWhoTurnedItOn()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        await w.TheLibrarian();

        (await w.TurnOn(w.Rosa)).EnsureSuccessStatusCode();

        var library = await w.Library(w.Sam);
        Assert.Equal((true, "librarian", "Rosa"), (library.GetProperty("on").GetBoolean(), library.GetProperty("holder").GetProperty("handle").GetString(), library.GetProperty("changedBy").GetString()));
    }

    [Fact]
    public async Task TurnLibraryOn_ByAContributor_IsRefused()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        await w.TheLibrarian();

        var r = await w.TurnOn(w.Sam);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Empty(w.App.Events("LibraryTurnedOn"));
    }

    [Fact]
    public async Task TurnLibraryOn_ByAnAdminWhoIsntALead_IsRefused()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        await w.TheLibrarian();

        var r = await w.TurnOn(w.Alex);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task TurnLibraryOn_WithNoLibrarianSetUp_IsRefusedSayingAnAdminSetsItUpFirst()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();

        var r = await w.TurnOn(w.Rosa);

        Assert.Equal((HttpStatusCode.Conflict, "An admin sets up the librarian first. Or give the role to another team agent enabled in Growth."), (r.StatusCode, await LibraryWorld.Error(r)));
    }

    [Fact]
    public async Task TurnLibraryOn_WithAnotherTeamAgentPicked_GivesItTheRole()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        var archivist = await w.TeamAgent("archivist");

        (await w.Change(w.Rosa, new { on = true, holderId = archivist })).EnsureSuccessStatusCode();

        Assert.Equal(archivist, w.App.Events("LibrarianRoleGiven").Single().Long("agentId"));
    }

    [Fact]
    public async Task GiveLibrarianRole_ToAPersonalAgent_IsRefused()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        var scribe = await w.PersonalAgent("scribe");

        var r = await w.Change(w.Rosa, new { holderId = scribe });

        Assert.Equal((HttpStatusCode.Conflict, "@scribe is a personal agent: the librarian role goes to a team agent."), (r.StatusCode, await LibraryWorld.Error(r)));
    }

    [Fact]
    public async Task GiveLibrarianRole_ToATeamAgentNotEnabledInTheProject_IsRefused()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        var archivist = await w.TeamAgent("archivist", enabledInGrowth: false);

        var r = await w.Change(w.Rosa, new { holderId = archivist });

        Assert.Equal((HttpStatusCode.Conflict, "@archivist isn't enabled in Growth. Add it to the project first."), (r.StatusCode, await LibraryWorld.Error(r)));
    }

    [Fact]
    public async Task GiveLibrarianRole_ToAnotherTeamAgent_TakesItFromTheBuiltInLibrarian()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        await w.TheLibrarian();
        var archivist = await w.TeamAgent("archivist");
        (await w.TurnOn(w.Rosa)).EnsureSuccessStatusCode();

        (await w.Change(w.Rosa, new { holderId = archivist })).EnsureSuccessStatusCode();

        Assert.Equal("archivist", (await w.Library(w.Rosa)).GetProperty("holder").GetProperty("handle").GetString());
    }

    [Fact]
    public async Task GiveLibrarianRole_ToTheAgentThatHoldsIt_RecordsNothing()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        var librarian = await w.TheLibrarian();
        (await w.TurnOn(w.Rosa)).EnsureSuccessStatusCode();

        (await w.Change(w.Rosa, new { holderId = librarian })).EnsureSuccessStatusCode();

        Assert.Single(w.App.Events("LibrarianRoleGiven"));
    }

    [Fact]
    public async Task TurnLibraryOff_ByALead_KeepsTheHolderForWhenItIsTurnedOnAgain()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        await w.TheLibrarian();
        (await w.TurnOn(w.Rosa)).EnsureSuccessStatusCode();

        (await w.Change(w.Rosa, new { on = false })).EnsureSuccessStatusCode();

        var library = await w.Library(w.Rosa);
        Assert.Equal((false, "librarian"), (library.GetProperty("on").GetBoolean(), library.GetProperty("holder").GetProperty("handle").GetString()));
    }

    [Fact]
    public async Task TurnLibraryOn_AgainAfterItWasOff_LeavesTheRoleWithItsHolder()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        await w.TheLibrarian();
        var archivist = await w.TeamAgent("archivist");
        (await w.Change(w.Rosa, new { on = true, holderId = archivist })).EnsureSuccessStatusCode();
        (await w.Change(w.Rosa, new { on = false })).EnsureSuccessStatusCode();

        (await w.TurnOn(w.Rosa)).EnsureSuccessStatusCode();

        Assert.Equal(archivist, w.App.Events("LibrarianRoleGiven").Single().Long("agentId"));
    }
}
