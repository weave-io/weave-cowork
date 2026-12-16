using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;

namespace CoWork.Server.Tests.Automations;

/// <summary>Drafts: an agent drafts an automation (cowork_draft_automation) for the project of its thread; it does nothing until a lead turns
/// it on. Who answers is whoever gave the agent the work.</summary>
public class DraftTests
{
    /// <summary>Rosa asks fixer in #checkout-app for a weekly digest; fixer's turn is open.</summary>
    static async Task<(AutomationsWorld W, long Thread)> RosaAsksFixerForADigest()
    {
        var w = await AutomationsWorld.CheckoutApp();
        var thread = (await w.Rosa.Post(w.CheckoutAppChannel, "@fixer every Friday at 16:00 write up the week; I want to check it before it goes to #general")).GetProperty("id").GetInt64();
        await w.Fixer.NextDelivery();
        return (w, thread);
    }

    static object FridayDigest(string agent = "fixer") => new
    {
        name = "Friday digest",
        when = new { kind = "schedule", days = new[] { "fri" }, at = "16:00", channel = "#checkout-app" },
        steps = new object[]
        {
            new { kind = "giveWork", agent, instruction = "Write up the week in Checkout app." },
            new { kind = "approval", question = "Post fixer's digest in #general?", yes = "Post it", no = "Not this week" },
            new { kind = "post", channel = "#general", answerOf = 1 },
        },
    };

    static Task<(string Text, bool Error)> Draft(AutomationsWorld w, long thread, object args) => McpCall.Tool(w.App, w.Fixer.Token, "cowork_draft_automation", args, thread);

    /// <summary>Who answers is a person; naming an agent is refused, and the refusal doesn't write it as @handle, which an answer that copied it
    /// would turn into a mention giving that agent work.</summary>
    [Fact]
    public async Task Draft_WithAnAgentToAnswerIt_IsRefusedWithoutWritingTheAgentAsAMention()
    {
        var (w, thread) = await RosaAsksFixerForADigest();
        await using var _ = w;

        var (refused, error) = await Draft(w, thread, new { name = "Friday digest", whoAnswers = "@fixer",
            when = new { kind = "schedule", days = new[] { "fri" }, at = "16:00", channel = "#checkout-app" },
            steps = new object[] { new { kind = "giveWork", agent = "fixer", instruction = "Write up the week in Checkout app." } } });

        Assert.Equal(("There's no person with the handle fixer here.", true), (refused, error));
    }

    [Fact]
    public async Task Draft_RecordsAutomationDrafted_AsADraftThatDoesNothing()
    {
        var (w, thread) = await RosaAsksFixerForADigest();
        await using var _ = w;

        await Draft(w, thread, FridayDigest());

        Assert.Equal(("draft", w.Fixer.AgentId), w.App.Sql().QuerySingle<(string, long)>("SELECT state, drafted_by FROM automations"));
    }

    [Fact]
    public async Task Draft_WhoAnswers_IsWhoeverGaveTheAgentTheWork()
    {
        var (w, thread) = await RosaAsksFixerForADigest();
        await using var _ = w;

        await Draft(w, thread, FridayDigest());

        var def = JsonNode.Parse(w.App.Sql().ExecuteScalar<string>("SELECT definition FROM automations")!)!;
        Assert.Equal(w.Rosa.Id, (long)def["whoAnswers"]!["personId"]!);
    }

    [Fact]
    public async Task Draft_PostsItsCardInTheThread_AsTheAutomation()
    {
        var (w, thread) = await RosaAsksFixerForADigest();
        await using var _ = w;

        await Draft(w, thread, FridayDigest());

        var id = w.App.Sql().ExecuteScalar<long>("SELECT member_id FROM automations");
        Assert.Equal("draft", w.App.Sql().ExecuteScalar<string>("SELECT json_extract(meta,'$.automation.kind') FROM posts WHERE thread_id=@thread AND author_id=@id", new { thread, id }));
    }

    [Fact]
    public async Task Draft_NamingAnAgentThatIsntHere_IsRefusedWithWhy()
    {
        var (w, thread) = await RosaAsksFixerForADigest();
        await using var _ = w;

        var (text, error) = await Draft(w, thread, FridayDigest(agent: "nobody"));

        Assert.Equal((true, "There's no agent called nobody."), (error, text));
    }

    [Fact]
    public async Task ADraft_WhenItsTimeComes_StartsNoRun()
    {
        var (w, thread) = await RosaAsksFixerForADigest();
        await using var _ = w;
        await Draft(w, thread, new
        {
            name = "Every day", when = new { kind = "schedule", days = new[] { "sun", "mon", "tue", "wed", "thu", "fri", "sat" }, at = DateTime.UtcNow.AddMinutes(-1).ToString("HH:mm"), timeZone = "Etc/UTC", channel = "#checkout-app" },
            steps = new[] { new { kind = "giveWork", agent = "fixer", instruction = "Write it up." } },
        });

        await w.Work();

        Assert.Empty(w.App.Events("ScheduleDue"));
    }

    [Fact]
    public async Task TurnOn_ByALead_TurnsTheDraftOn()
    {
        var (w, thread) = await RosaAsksFixerForADigest();
        await using var _ = w;
        await Draft(w, thread, FridayDigest());
        var id = w.App.Sql().ExecuteScalar<long>("SELECT member_id FROM automations");

        (await w.Rosa.Http.PostAsync($"/api/projects/{w.Project}/automations/{id}/on", null)).EnsureSuccessStatusCode();

        Assert.Equal("on", w.App.Sql().ExecuteScalar<string>("SELECT state FROM automations"));
    }

    [Fact]
    public async Task TurnOn_ByAContributor_LeavesItADraft()
    {
        var (w, thread) = await RosaAsksFixerForADigest();
        await using var _ = w;
        await Draft(w, thread, FridayDigest());
        var id = w.App.Sql().ExecuteScalar<long>("SELECT member_id FROM automations");

        var r = await w.Sam.Http.PostAsync($"/api/projects/{w.Project}/automations/{id}/on", null);

        Assert.Equal((HttpStatusCode.Forbidden, "draft"), (r.StatusCode, w.App.Sql().ExecuteScalar<string>("SELECT state FROM automations")));
    }
}
