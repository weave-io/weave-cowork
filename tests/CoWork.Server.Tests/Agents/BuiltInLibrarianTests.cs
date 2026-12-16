using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Agents;

/// <summary>The built-in librarian (docs/build/library.md, slice 2): an ordinary team agent CoWork knows how to make. An admin sets it up from
/// Settings › Agents with CoWork's instructions; its creation says it is the built-in librarian, there is one at a time, and it is removed
/// like any team agent.</summary>
public class BuiltInLibrarianTests
{
    static async Task<JsonElement> BuiltIn(Person who) => (await who.Http.GetFromJsonAsync<JsonElement>("/api/agents/built-in")).GetProperty("librarian");

    [Fact]
    public async Task SetUpTheBuiltInLibrarian_RecordsItsCreationAsTheBuiltInLibrarian()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();

        await w.TheLibrarian();

        Assert.Equal("librarian", w.App.Events("AgentCreated").Single().Str("builtIn"));
    }

    [Fact]
    public async Task SetUpTheBuiltInLibrarian_WithItsHandleTaken_AsksForAnotherHandle()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        await w.TeamAgent("librarian");

        var r = await w.SetUpTheLibrarian();

        Assert.Equal((HttpStatusCode.Conflict, "@librarian is taken. Give the librarian another name."), (r.StatusCode, await LibraryWorld.Error(r)));
    }

    [Fact]
    public async Task SetUpTheBuiltInLibrarian_UnderAnotherHandle_IsTheBuiltInLibrarian()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        await w.TeamAgent("librarian");

        var id = await w.TheLibrarian(handle: "keeper");

        var librarian = await BuiltIn(w.Alex);
        Assert.Equal((id, "keeper"), (librarian.GetProperty("agentId").GetInt64(), librarian.GetProperty("handle").GetString()));
    }

    [Fact]
    public async Task SetUpTheBuiltInLibrarian_WhenItIsSetUpAlready_IsRefused()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        await w.TheLibrarian();

        var r = await w.SetUpTheLibrarian(handle: "librarian-2");

        Assert.Equal((HttpStatusCode.Conflict, "The built-in librarian is already set up."), (r.StatusCode, await LibraryWorld.Error(r)));
    }

    [Fact]
    public async Task SetUpTheBuiltInLibrarian_AsAPersonalAgent_IsRefused()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();

        var r = await w.Alex.Http.PostAsJsonAsync("/api/agents", new { handle = "librarian", agentFolder = "/home/alex/notes", builtIn = "librarian" });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task TheBuiltInAgents_BeforeTheLibrarianIsSetUp_OfferCoWorksInstructions()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();

        var librarian = await BuiltIn(w.Alex);

        Assert.Equal(JsonValueKind.Null, librarian.GetProperty("agentId").ValueKind);
        Assert.Contains("cowork_search", librarian.GetProperty("instructions").GetString());
    }

    [Fact]
    public async Task TheBuiltInLibrarian_Removed_CanBeSetUpAgain()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        var id = await w.TheLibrarian();

        (await w.Alex.Http.DeleteAsync($"/api/agents/{id}")).EnsureSuccessStatusCode();

        Assert.Equal(JsonValueKind.Null, (await BuiltIn(w.Alex)).GetProperty("agentId").ValueKind);
    }

    [Fact]
    public async Task TheBuiltInAgents_ForSomeoneWhoIsntAnAdmin_AreRefused()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();

        var r = await w.Rosa.Http.GetAsync("/api/agents/built-in");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }
}
