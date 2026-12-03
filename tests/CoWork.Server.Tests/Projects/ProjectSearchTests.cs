using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Projects;

/// <summary>Search finds a project's messages and its threads' outcomes for the project's people only, even in a channel that isn't private.</summary>
public class ProjectSearchTests
{
    /// <summary>Sam explains the refunds in #checkout-app.</summary>
    static async Task<ProjectWorld> SamsNoteAboutRefunds()
    {
        var w = await ProjectWorld.CheckoutApp(standup: true);
        await w.Sam.Post(w.Channel, "Partial refunds round per line, which is why we're a cent out.");
        return w;
    }

    static async Task<int> FoundForRefunds(Person who)
    {
        var r = await who.Http.GetFromJsonAsync<JsonElement>("/api/search?q=refunds");
        return r.GetProperty("messages").GetProperty("total").GetInt32() + r.GetProperty("threads").GetProperty("total").GetInt32();
    }

    static async Task<JsonElement> Outcomes(Person who, string q) =>
        (await who.Http.GetFromJsonAsync<JsonElement>($"/api/search?q={q}")).GetProperty("outcomes");

    [Fact]
    public async Task Search_ByAContributor_FindsTheProjectsMessage()
    {
        await using var w = await SamsNoteAboutRefunds();

        Assert.Equal(1, await FoundForRefunds(w.Rosa));
    }

    [Fact]
    public async Task Search_ByTheProjectsLead_FindsTheProjectsMessage()
    {
        await using var w = await SamsNoteAboutRefunds();

        Assert.Equal(1, await FoundForRefunds(w.Alex));
    }

    [Fact]
    public async Task Search_BySomeoneOutsideTheProject_FindsNothing()
    {
        await using var w = await SamsNoteAboutRefunds();

        Assert.Equal(0, await FoundForRefunds(w.Jo));
    }

    [Fact]
    public async Task Search_BySomeoneWhoJoinedTheProject_FindsTheProjectsMessage()
    {
        await using var w = await SamsNoteAboutRefunds();
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{w.Jo.Id}", new { role = "member" })).EnsureSuccessStatusCode();

        Assert.Equal(1, await FoundForRefunds(w.Jo));
    }

    [Fact]
    public async Task Search_AfterAThreadIsResolved_FindsItsOutcome()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();
        await t.Resolve();

        var o = (await Outcomes(t.W.Rosa, "finance")).GetProperty("items")[0];

        Assert.Equal((t.Thread, true, t.W.Rosa.Id), (o.GetProperty("threadId").GetInt64(), o.GetProperty("done").GetBoolean(), o.GetProperty("askedBy").GetInt64()));
    }

    [Fact]
    public async Task Search_ForAnOutcome_MarksWhatMatchedInItsTitle()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();
        await t.Resolve();

        var o = (await Outcomes(t.W.Rosa, "finance")).GetProperty("items")[0];

        Assert.Contains("\u0002finance\u0003", o.GetProperty("title").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Search_BySomeoneOutsideTheProject_FindsNoOutcome()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();
        await t.Resolve();
        var jo = await t.W.App.Join(t.W.Alex, "jo", "Jo");

        var outcomes = await Outcomes(jo, "finance");

        Assert.Equal(0, outcomes.GetProperty("total").GetInt32());
    }
}
