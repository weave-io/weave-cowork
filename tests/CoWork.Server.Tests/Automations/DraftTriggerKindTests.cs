using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;

namespace CoWork.Server.Tests.Automations;

/// <summary>Agents draft any trigger (cowork_draft_automation): a post, a schedule, a reaction, a resolved thread, an ask that waits, someone
/// joining, a form, a webhook. A drafted webhook gets its address and secret only when a lead turns it on, the secret shown once.</summary>
public class DraftTriggerKindTests
{
    /// <summary>Rosa asks fixer in #checkout-app for something that should start by itself; fixer's turn is open.</summary>
    static async Task<(AutomationsWorld W, long Thread)> RosaAsksFixer()
    {
        var w = await AutomationsWorld.CheckoutApp();
        var thread = (await w.Rosa.Post(w.CheckoutAppChannel, "@fixer set something up that does this by itself")).GetProperty("id").GetInt64();
        await w.Fixer.NextDelivery();
        return (w, thread);
    }

    static object Drafting(object when, string name = "Drafted") => new
    {
        name, when, steps = new object[] { new { kind = "giveWork", agent = "fixer", instruction = "Look into {post.link}." } },
    };

    static Task<(string Text, bool Error)> Draft(AutomationsWorld w, long thread, object args) => McpCall.Tool(w.App, w.Fixer.Token, "cowork_draft_automation", args, thread);

    static JsonNode Trigger(AutomationsWorld w) => JsonNode.Parse(w.App.Sql().ExecuteScalar<string>("SELECT definition FROM automations")!)!["trigger"]!;

    [Fact]
    public async Task Draft_AReaction_WithNoChannel_WatchesTheWholeProject()
    {
        var (w, thread) = await RosaAsksFixer();
        await using var _ = w;

        await Draft(w, thread, Drafting(new { kind = "reaction", emoji = "🐛" }));

        var t = Trigger(w);
        Assert.Equal(("reaction", "🐛", 0L), ((string)t["kind"]!, (string)t["emoji"]!, (long)t["channelId"]!));
    }

    [Fact]
    public async Task Draft_AReactionOnASignal_IsRefused()
    {
        var (w, thread) = await RosaAsksFixer();
        await using var _ = w;

        var (text, error) = await Draft(w, thread, Drafting(new { kind = "reaction", emoji = "🛑" }));

        Assert.Equal((true, "The draft wasn't saved: 👀, ✅ and 🛑 are signals agents act on. Pick another emoji."), (error, text));
    }

    [Fact]
    public async Task Draft_ATriggerItDoesntKnow_SaysWhichItDoes()
    {
        var (w, thread) = await RosaAsksFixer();
        await using var _ = w;

        var (text, error) = await Draft(w, thread, Drafting(new { kind = "emoji" }));

        Assert.Equal((true, "Say what starts it: when.kind is post, schedule, reaction, resolved, waiting, joined, form or webhook, not emoji."), (error, text));
    }

    [Fact]
    public async Task Draft_SomeoneJoiningWithNoChannel_SaysItNeedsOne()
    {
        var (w, thread) = await RosaAsksFixer();
        await using var _ = w;

        var (text, _) = await Draft(w, thread, Drafting(new { kind = "joined" }));

        Assert.Equal("A joined trigger needs a channel (when.channel, like #checkout-app).", text);
    }

    [Fact]
    public async Task Draft_AResolvedThread_NamesTheAgentThatResolvesIt()
    {
        var (w, thread) = await RosaAsksFixer();
        await using var _ = w;

        await Draft(w, thread, Drafting(new { kind = "resolved", channel = "#checkout-app", resolvedBy = "fixer" }));

        var t = Trigger(w);
        Assert.Equal(("resolved", w.Fixer.AgentId, w.CheckoutAppChannel), ((string)t["kind"]!, (long)t["resolvedBy"]!, (long)t["channelId"]!));
    }

    [Fact]
    public async Task Draft_AnAskThatWaits_KeepsHowLong()
    {
        var (w, thread) = await RosaAsksFixer();
        await using var _ = w;

        await Draft(w, thread, Drafting(new { kind = "waiting", minutes = 90 }));

        var t = Trigger(w);
        Assert.Equal(("waiting", 90), ((string)t["kind"]!, (int)t["waitMinutes"]!));
    }

    [Fact]
    public async Task Draft_SomeoneJoining_StartsItsThreadsInTheChannel()
    {
        var (w, thread) = await RosaAsksFixer();
        await using var _ = w;

        await Draft(w, thread, Drafting(new { kind = "joined", channel = "#checkout-app" }));

        var t = Trigger(w);
        Assert.Equal(("joined", w.CheckoutAppChannel), ((string)t["kind"]!, (long)t["channelId"]!));
    }

    [Fact]
    public async Task Draft_AForm_KeepsItsTitleAndQuestions()
    {
        var (w, thread) = await RosaAsksFixer();
        await using var _ = w;

        await Draft(w, thread, Drafting(new { kind = "form", channel = "#checkout-app", title = "Report a checkout bug",
            questions = new object[] { new { label = "What happened", @long = true }, new { label = "Order number", required = false } } }));

        var form = Trigger(w)["form"]!;
        Assert.Equal(("Report a checkout bug", "What happened", true, "Order number", false),
            ((string)form["title"]!, (string)form["questions"]![0]!["label"]!, (bool)form["questions"]![0]!["long"]!, (string)form["questions"]![1]!["label"]!, (bool)form["questions"]![1]!["required"]!));
    }

    [Fact]
    public async Task Draft_AWebhook_KeepsItsConditions_AndHasNoAddressYet()
    {
        var (w, thread) = await RosaAsksFixer();
        await using var _ = w;

        await Draft(w, thread, Drafting(new { kind = "webhook", channel = "#checkout-app", where = new[] { new { field = "severity", equalTo = "critical" } }, groupField = "alert.name" }));

        var t = Trigger(w);
        Assert.Equal(("severity", "critical", "alert.name", (string?)null),
            ((string)t["where"]![0]!["field"]!, (string)t["where"]![0]!["equalTo"]!, (string)t["groupField"]!, w.App.Sql().ExecuteScalar<string?>("SELECT hook_id FROM automations")));
    }

    /// <summary>fixer drafts Beacon alerts (a webhook); returns the automation.</summary>
    static async Task<long> FixerDraftsAWebhook(AutomationsWorld w, long thread)
    {
        await Draft(w, thread, Drafting(new { kind = "webhook", channel = "#checkout-app" }, name: "Beacon alerts"));
        return w.App.Sql().ExecuteScalar<long>("SELECT member_id FROM automations");
    }

    [Fact]
    public async Task TurnOn_ADraftedWebhook_GivesItAnAddress_AndShowsItsSecretToTheLead()
    {
        var (w, thread) = await RosaAsksFixer();
        await using var _ = w;
        var beacon = await FixerDraftsAWebhook(w, thread);

        var on = await (await w.Rosa.Http.PostAsync($"/api/projects/{w.Project}/automations/{beacon}/on", null)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal((true, true), (on.GetProperty("secrets").GetProperty("incoming").GetString()!.StartsWith("whsec_"), w.App.Sql().ExecuteScalar<string?>("SELECT hook_id FROM automations") is not null));
    }

    [Fact]
    public async Task TurnOn_ADraftedWebhookAgain_ShowsNoSecret()
    {
        var (w, thread) = await RosaAsksFixer();
        await using var _ = w;
        var beacon = await FixerDraftsAWebhook(w, thread);
        (await w.Rosa.Http.PostAsync($"/api/projects/{w.Project}/automations/{beacon}/on", null)).EnsureSuccessStatusCode();
        (await w.Rosa.Http.PostAsync($"/api/projects/{w.Project}/automations/{beacon}/off", null)).EnsureSuccessStatusCode();

        var again = await (await w.Rosa.Http.PostAsync($"/api/projects/{w.Project}/automations/{beacon}/on", null)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(JsonValueKind.Null, again.GetProperty("secrets").ValueKind);
    }

    [Fact]
    public async Task ADraftedWebhookTurnedOn_TakesASignedDelivery()
    {
        var (w, thread) = await RosaAsksFixer();
        await using var _ = w;
        var beacon = await FixerDraftsAWebhook(w, thread);
        var on = await (await w.Rosa.Http.PostAsync($"/api/projects/{w.Project}/automations/{beacon}/on", null)).Content.ReadFromJsonAsync<JsonElement>();
        var hook = w.App.Sql().ExecuteScalar<string>("SELECT hook_id FROM automations")!;

        var r = await w.Deliver(hook, on.GetProperty("secrets").GetProperty("incoming").GetString()!, AutomationsWorld.Alert());

        Assert.True(r.IsSuccessStatusCode);
    }
}
