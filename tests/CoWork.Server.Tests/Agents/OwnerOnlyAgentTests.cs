using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Agents;

/// <summary>A personal agent in a project that takes work from its owner only: anyone else who mentions it gets a short reply from it and the
/// refusal is on the record; its owner is heard.</summary>
public class OwnerOnlyAgentTests
{
    /// <summary>Checkout app with reviewer, Alex's personal agent, taking work from Alex only.</summary>
    static Task<ProjectWorld> ReviewerTakingWorkFromAlexOnly() => ProjectWorld.CheckoutApp(standup: true, reviewerTakesWorkFrom: "owner");

    static Task<JsonElement> Thread(ProjectWorld w, long thread) => w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}");

    static async Task<long> RosaAsksForAFix(ProjectWorld w) => (await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding")).GetProperty("id").GetInt64();

    /// <summary>Rosa's mention is refused, then Alex asks the same in her thread and reviewer's turn ends.</summary>
    static async Task<long> AlexIsHeardInRosasThread(ProjectWorld w)
    {
        var thread = await RosaAsksForAFix(w);
        await w.Alex.Post(w.Channel, "@reviewer please fix the rounding", thread);
        await w.Reviewer.NextDelivery();
        await w.Reviewer.End(thread);
        return thread;
    }

    static int Count(ProjectWorld w, string type) => w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type=@type", new { type });

    [Fact]
    public async Task Mention_ByAContributor_IsAnsweredByTheAgentWithANoticeOfWhoItTakesWorkFrom()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        var thread = await RosaAsksForAFix(w);

        var reply = (await Thread(w, thread)).GetProperty("replies")[0];
        Assert.Equal(("notice", "reviewer only takes work from Alex.", w.Reviewer.AgentId),
            (reply.GetProperty("kind").GetString(), reply.GetProperty("body").GetString(), reply.GetProperty("authorId").GetInt64()));
    }

    [Fact]
    public async Task Mention_ByAContributor_DoesNotBringTheAgentIntoTheThread()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        var thread = await RosaAsksForAFix(w);

        Assert.Empty((await Thread(w, thread)).GetProperty("agents").EnumerateArray());
    }

    [Fact]
    public async Task Mention_ByTheOwnerInAThreadItRefused_IsDelivered()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        var thread = await RosaAsksForAFix(w);

        await w.Alex.Post(w.Channel, "@reviewer please fix the rounding", thread);

        Assert.Equal(thread, (await w.Reviewer.NextDelivery()).ThreadId);
    }

    [Fact]
    public async Task Mention_ByAContributorAgainAfterTheOwnerWasHeard_IsRefusedAgain()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        var thread = await AlexIsHeardInRosasThread(w);

        await w.Rosa.Post(w.Channel, "thanks, and @reviewer the tests too", thread);

        Assert.Equal(2, Count(w, "WorkRefused"));
    }

    [Fact]
    public async Task Reply_WithoutAMentionByAContributor_IsNotPassedOn()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        var thread = await AlexIsHeardInRosasThread(w);

        await w.Rosa.Post(w.Channel, "(no mention: not passed on)", thread);

        Assert.Equal(1, Count(w, "MessageDelivered"));
    }

    [Fact]
    public async Task WorkRefused_IsRecordedAsTheAgentsForWhoAskedWithTheGrant()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        await RosaAsksForAFix(w);

        var refused = w.App.Sql().Query<(long? Actor, long? Behalf, string Grant)>("SELECT actor_id, on_behalf_of, json_extract(data,'$.grant') FROM events WHERE type='WorkRefused'").First();
        Assert.Equal((w.Reviewer.AgentId, w.Rosa.Id, "owner"), (refused.Actor!.Value, refused.Behalf!.Value, refused.Grant));
    }

    [Fact]
    public async Task Mention_ByAContributorOnceTheGrantIsWidenedToMembers_IsDelivered()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        await RosaAsksForAFix(w);
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/agents/{w.Reviewer.AgentId}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();

        var thread = (await w.Rosa.Post(w.Channel, "@reviewer now?")).GetProperty("id").GetInt64();

        Assert.Equal(thread, (await w.Reviewer.NextDelivery()).ThreadId);
    }

    [Fact]
    public async Task Audit_ForWorkRefused_SaysWhyTheAgentDidNotTakeIt()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        await RosaAsksForAFix(w);

        await w.App.Services.GetRequiredService<ProjectionRunner>().CatchUpAsync();

        var audit = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/audit?limit=200");
        Assert.Contains("Rosa asked reviewer (Alex's agent) for work in #checkout-app. It didn't take it: it takes work from Alex only.",
            audit.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("sentence").GetString()));
    }
}
