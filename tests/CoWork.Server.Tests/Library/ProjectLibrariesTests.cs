using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Library;

/// <summary>Project libraries, the view of each project's library (docs/build/library.md, slice 2): on or off, who holds the librarian role,
/// and whether the role is vacant because its holder left; anyone in the project reads it, only its leads may change it.</summary>
public class ProjectLibrariesTests
{
    static async Task<(LibraryWorld W, long Librarian)> GrowthsLibraryOn()
    {
        var w = await LibraryWorld.RosaLeadsGrowth();
        var librarian = await w.TheLibrarian();
        (await w.TurnOn(w.Rosa)).EnsureSuccessStatusCode();
        return (w, librarian);
    }

    static (string? Handle, string? Why) Vacant(JsonElement library) =>
        (library.GetProperty("vacant").GetProperty("handle").GetString(), library.GetProperty("vacant").GetProperty("why").GetString());

    [Fact]
    public async Task ALibraryNobodyTurnedOn_IsOffWithNobodyHoldingTheRole()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();

        var library = await w.Library(w.Sam);

        Assert.Equal((false, JsonValueKind.Null), (library.GetProperty("on").GetBoolean(), library.GetProperty("holder").ValueKind));
    }

    [Fact]
    public async Task TheHolderTakenOutOfTheProject_LeavesTheRoleVacant()
    {
        var (w, librarian) = await GrowthsLibraryOn();
        using var _ = w;

        (await w.Rosa.Http.DeleteAsync($"/api/projects/{w.Growth}/agents/{librarian}")).EnsureSuccessStatusCode();

        var library = await w.Library(w.Rosa);
        Assert.Equal(JsonValueKind.Null, library.GetProperty("holder").ValueKind);
        Assert.Equal(("librarian", "left the project"), Vacant(library));
    }

    [Fact]
    public async Task TheHolderRemoved_LeavesTheRoleVacant()
    {
        var (w, librarian) = await GrowthsLibraryOn();
        using var _ = w;

        (await w.Alex.Http.DeleteAsync($"/api/agents/{librarian}")).EnsureSuccessStatusCode();

        Assert.Equal(("librarian", "removed"), Vacant(await w.Library(w.Rosa)));
    }

    [Fact]
    public async Task AVacantRole_GivenAgain_IsNoLongerVacant()
    {
        var (w, librarian) = await GrowthsLibraryOn();
        using var _ = w;
        var archivist = await w.TeamAgent("archivist");
        (await w.Rosa.Http.DeleteAsync($"/api/projects/{w.Growth}/agents/{librarian}")).EnsureSuccessStatusCode();

        (await w.Change(w.Rosa, new { holderId = archivist })).EnsureSuccessStatusCode();

        Assert.Equal(JsonValueKind.Null, (await w.Library(w.Rosa)).GetProperty("vacant").ValueKind);
    }

    [Fact]
    public async Task TheLibrary_ForAContributor_SaysTheyCantChangeIt()
    {
        var (w, _) = await GrowthsLibraryOn();
        using var __ = w;

        Assert.False((await w.Library(w.Sam)).GetProperty("canChange").GetBoolean());
    }

    [Fact]
    public async Task TheLibrary_SaysWhoAnswersForTheLibrarian_TheProjectsLeads()
    {
        var (w, _) = await GrowthsLibraryOn();
        using var __ = w;

        Assert.Equal(["Rosa"], (await w.Library(w.Sam)).GetProperty("leads").EnumerateArray().Select(l => l.GetString()));
    }

    [Fact]
    public async Task TheLibrary_OffersTheTeamAgentsEnabledInTheProject()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();
        await w.TeamAgent("archivist");
        await w.TeamAgent("outsider", enabledInGrowth: false);
        await w.PersonalAgent("scribe");

        var candidates = (await w.Library(w.Rosa)).GetProperty("candidates").EnumerateArray().Select(c => c.GetProperty("handle").GetString());

        Assert.Equal(["archivist"], candidates);
    }

    [Fact]
    public async Task TheLibrary_ForSomeoneOutsideTheProject_IsNotFound()
    {
        using var w = await LibraryWorld.RosaLeadsGrowth();

        var r = await w.Jo.Http.GetAsync($"/api/projects/{w.Growth}/library");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task TheView_RebuiltFromTheLog_IsTheSame()
    {
        var (w, librarian) = await GrowthsLibraryOn();
        using var _ = w;
        (await w.Rosa.Http.DeleteAsync($"/api/projects/{w.Growth}/agents/{librarian}")).EnsureSuccessStatusCode();
        var before = (await w.Library(w.Rosa)).GetRawText();

        w.App.Services.GetRequiredService<IEventStore>().RebuildProjections();

        Assert.Equal(before, (await w.Library(w.Rosa)).GetRawText());
    }
}
