using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.EventStore;

/// <summary>
/// The audit view: only admins read it, and it filters by a person, an agent or a channel. What each sentence says is tested with the
/// context whose fact it tells (Agents/AgentAuditTests, Conversation/ConversationAuditTests, Identity/JoinAuditTests).
/// </summary>
public class AuditTests
{
    const string RosasAskAllowedOnce = "Rosa asked reviewer (Alex's agent) to run `git log -3`. Alex allowed it once. It ran on testbox.";

    static async Task<JsonElement> Audit(Person p, string query = "") => await p.Http.GetFromJsonAsync<JsonElement>("/api/audit" + query);
    static string[] Sentences(JsonElement audit) => audit.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("sentence").GetString()!).ToArray();

    static async Task<PersonalAgentWorld> TheReviewerStoryTold()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.TheReviewerStory();
        return w;
    }

    [Fact]
    public async Task Audit_ReadBySomeoneWhoIsNotAnAdmin_IsForbidden()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var r = await w.Rosa.Http.GetAsync("/api/audit");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Audit_ForAPerson_TellsOnlyWhatInvolvesThemOrTheAgentTheyWorkedWith()
    {
        await using var w = await TheReviewerStoryTold();

        var sentences = Sentences(await Audit(w.Alex, $"?person={w.Rosa.Id}"));

        Assert.All(sentences, s => Assert.True(s.Contains("Rosa") || s.Contains("reviewer")));
    }

    [Fact]
    public async Task Audit_ForAPerson_TellsTheAskTheyStarted()
    {
        await using var w = await TheReviewerStoryTold();

        var sentences = Sentences(await Audit(w.Alex, $"?person={w.Rosa.Id}"));

        Assert.Contains(RosasAskAllowedOnce, sentences);
    }

    [Fact]
    public async Task Audit_ForAnAgent_TellsWhatItRan()
    {
        await using var w = await TheReviewerStoryTold();

        var sentences = Sentences(await Audit(w.Alex, $"?agent={w.Reviewer.AgentId}"));

        Assert.Contains(sentences, s => s.Contains("git log -3"));
    }

    [Fact]
    public async Task Audit_ForAnAgent_LeavesOutWhatOnlyPeopleDid()
    {
        await using var w = await TheReviewerStoryTold();

        var sentences = Sentences(await Audit(w.Alex, $"?agent={w.Reviewer.AgentId}"));

        Assert.DoesNotContain(sentences, s => s.StartsWith("Rosa joined"));
    }

    [Fact]
    public async Task Audit_ForAChannel_TellsWhatHappenedInIt()
    {
        await using var w = await TheReviewerStoryTold();

        var sentences = Sentences(await Audit(w.Alex, $"?channel={w.Channel}"));

        Assert.Contains(sentences, s => s.Contains("git log -3"));
    }

    [Fact]
    public async Task Audit_ForAnotherChannel_LeavesOutWhatHappenedElsewhere()
    {
        await using var w = await TheReviewerStoryTold();
        var other = await w.Alex.Channel("random");

        var sentences = Sentences(await Audit(w.Alex, $"?channel={other}"));

        Assert.DoesNotContain(sentences, s => s.Contains("git log"));
    }

    [Fact]
    public async Task Audit_ListsThePeopleItCanBeFilteredBy()
    {
        await using var w = await TheReviewerStoryTold();

        var people = (await Audit(w.Alex)).GetProperty("people").EnumerateArray().Select(p => p.GetProperty("name").GetString()!);

        Assert.Equal(new[] { "Alex", "Rosa" }, people);
    }
}
