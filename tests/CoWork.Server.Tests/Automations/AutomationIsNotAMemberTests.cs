using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Automations;

/// <summary>An automation isn't a member: a member is a person or an agent, nothing else. It has a row in members only so what it posts has an
/// author, so every place that lists members, resolves one or adds one somewhere leaves it out.</summary>
public class AutomationIsNotAMemberTests
{
    static async Task<(AutomationsWorld World, long Triage)> TriageSaved()
    {
        var w = await AutomationsWorld.CheckoutApp();
        return (w, await w.RosaTurnsOnTriage());
    }

    [Fact]
    public async Task Bootstrap_Members_LeaveTheAutomationOut()
    {
        var (w, triage) = await TriageSaved();
        await using var _ = w;

        var members = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("members").EnumerateArray().Select(m => m.GetProperty("id").GetInt64());

        Assert.DoesNotContain(triage, members);
    }

    [Fact]
    public async Task Bootstrap_Automations_SayWhatItWatchesAndWhoItGivesWorkTo()
    {
        var (w, triage) = await TriageSaved();
        await using var _ = w;

        var a = (await w.Sam.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("automations").EnumerateArray().Single();

        Assert.Equal((triage, w.Deploys, w.Fixer.AgentId), (a.GetProperty("id").GetInt64(), a.GetProperty("channelId").GetInt64(), a.GetProperty("agentIds")[0].GetInt64()));
    }

    [Fact]
    public async Task Bootstrap_Automations_LeaveOutAProjectTheCallerIsntIn()
    {
        var (w, _) = await TriageSaved();
        await using var __ = w;

        var automations = (await w.Jo.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("automations");

        Assert.Equal(0, automations.GetArrayLength());
    }

    [Fact]
    public async Task AddToChannel_TheAutomation_IsNotFound()
    {
        var (w, triage) = await TriageSaved();
        await using var _ = w;

        var r = await w.Alex.Http.PutAsync($"/api/channels/{w.CheckoutAppChannel}/members/{triage}", null);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task AddToProject_TheAutomation_IsNotFound()
    {
        var (w, triage) = await TriageSaved();
        await using var _ = w;

        var r = await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{triage}", new { role = "member" });

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task EnableInProject_TheAutomation_IsNotFound()
    {
        var (w, triage) = await TriageSaved();
        await using var _ = w;

        var r = await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/agents/{triage}", new { takesWorkFrom = "members" });

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task ChannelAudience_AfterTheAutomationPosted_DoesntHaveTheAutomation()
    {
        var (w, triage) = await TriageSaved();
        await using var _ = w;
        await w.CiPosts();
        await w.RunsOf(triage);

        var deploys = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("channels").EnumerateArray().Single(c => c.GetProperty("id").GetInt64() == w.Deploys);

        Assert.DoesNotContain(triage, deploys.GetProperty("memberIds").EnumerateArray().Select(m => m.GetInt64()));
    }

    [Fact]
    public async Task ReadChannel_AnAgentReadingTheThread_IsToldTheInstructionIsAnAutomations()
    {
        var (w, triage) = await TriageSaved();
        await using var _ = w;
        var post = await w.CiPosts();
        await w.RunsOf(triage);

        var (text, _) = await McpCall.Tool(w.App, w.Fixer.Token, "cowork_read_channel", new { threadId = post }, post);

        Assert.Contains("Triage failed deploys (an automation): A deploy failed: the post this thread hangs off.", text);
    }
}
