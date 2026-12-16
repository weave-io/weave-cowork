using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Agents.Memory;

/// <summary>
/// A channel's own memory (Agents; memory, slice 3): what an agent learns in a private channel, or a group message, is kept for that channel
/// alone. Only the people who may see the channel see it, only its threads start with it, and it never moves into the project. The demo: what
/// the researcher learns in #payments-incident never reaches #checkout-app.
/// </summary>
public class ChannelMemoryTests
{
    const string Northwind = "Northwind's refunds are paused until 5 January: don't retry their failed refunds.";

    [Fact]
    public async Task Remember_InAPrivateChannel_KeepsItInThatChannelsMemory()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();

        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");

        Assert.Equal($"memory-channel-{w.PaymentsIncident()}", w.App.Events("MemorySaved").Single().StreamId);
    }

    [Fact]
    public async Task Remember_InAPrivateChannel_EvenForTheProject_StaysInTheChannel()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();

        await t.Remember(Northwind, how: "Rosa said so, about this incident.", kind: "told", forWhom: "project");

        Assert.Equal($"memory-channel-{w.PaymentsIncident()}", w.App.Events("MemorySaved").Single().StreamId);
    }

    [Fact]
    public async Task Remember_InAPrivateChannel_KeepsItsTextOutOfTheEvents()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();

        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");

        Assert.DoesNotContain("events", w.App.WhereTheDatabaseHolds("paused until 5 January"));
    }

    [Fact]
    public async Task Remember_InAPrivateChannel_ShowsTheCardInItsThread()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();

        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");

        Assert.Equal((Northwind, "kept"), w.App.Card(w.App.SavedId()));
    }

    [Fact]
    public async Task Remember_InAGroupMessage_KeepsItInTheGroupMessagesMemory()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InAGroupMessage();

        await t.Remember("RefundRetryTests is flaky on a slow runner: run it alone before changing code.", how: "It failed twice and passed alone.");

        Assert.Equal($"memory-channel-{t.ChannelOf()}", w.App.Events("MemorySaved").Single().StreamId);
    }

    [Fact]
    public async Task ChannelsMemory_ForAMemberOfTheChannel_ShowsTheLesson()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();
        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");

        Assert.Equal([Northwind], await w.Rosa.Texts("channel", w.PaymentsIncident()!.Value));
    }

    [Fact]
    public async Task ChannelsMemory_ForSomeoneNotInTheChannel_IsNotFound()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();
        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");

        var res = await w.Sam.Layer("channel", w.PaymentsIncident()!.Value);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task ChannelsMemory_ForAnAdminNotInTheChannel_IsNotFound()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();
        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");

        var res = await w.Alex.Layer("channel", w.PaymentsIncident()!.Value);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task ChannelsMemory_ForAMemberWhoLeftTheChannel_IsNotFound()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();
        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");
        await w.JoinsPaymentsIncident(w.Sam);

        await w.LeavesPaymentsIncident(w.Sam);

        Assert.Equal(HttpStatusCode.NotFound, (await w.Sam.Layer("channel", w.PaymentsIncident()!.Value)).StatusCode);
    }

    [Fact]
    public async Task ChannelsMemory_ASingleMemoryForSomeoneNotInTheChannel_IsNotFound()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();
        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");

        var res = await w.Sam.Http.PutAsJsonAsync($"/api/memory/{w.App.SavedId()}", new { text = "Retry Northwind's refunds." });

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task MemoryPage_ForAMemberOfTheChannel_HasATabForIt()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();
        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");

        Assert.Contains($"channel-{w.PaymentsIncident()}", await w.Rosa.Layers());
    }

    [Fact]
    public async Task MemoryPage_ForSomeoneNotInTheChannel_HasNoTabForIt()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();
        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");

        Assert.DoesNotContain($"channel-{w.PaymentsIncident()}", await w.Sam.Layers());
    }

    [Fact]
    public async Task MemoryPage_AChannelWithNoMemories_HasNoTab()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();

        Assert.DoesNotContain($"channel-{w.PaymentsIncident()}", await w.Rosa.Layers());
    }

    [Fact]
    public async Task AThreadInCheckoutApp_DoesNotStartWithWhatWasLearnedInAPrivateChannel()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var incident = await w.InPaymentsIncident();
        await incident.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");

        await using var checkout = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher retry the failed refunds from last night", w);

        Assert.DoesNotContain("Northwind", checkout.First!.Memory ?? "");
    }

    [Fact]
    public async Task AnotherThreadInThePrivateChannel_StartsWithWhatWasLearnedThere()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var first = await w.InPaymentsIncident();
        await first.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");

        await using var next = await w.InPaymentsIncident("@researcher which refunds are still queued?");

        Assert.Contains(Northwind, next.First!.Memory);
    }

    [Fact]
    public async Task AnotherThreadInTheGroupMessage_StartsWithWhatWasLearnedThere()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var first = await w.InAGroupMessage();
        await first.Remember("RefundRetryTests is flaky on a slow runner: run it alone before changing code.", how: "It failed twice and passed alone.");

        await using var next = await w.InAGroupMessage("@researcher and the tax tests?");

        Assert.Contains("RefundRetryTests is flaky", next.First!.Memory);
    }

    [Fact]
    public async Task Move_FromAPrivateChannelToItsProject_IsRefused()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();
        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");
        await w.JoinsPaymentsIncident(w.Alex);

        var res = await w.Alex.Move(w.App.SavedId(), "project", w.ProjectId);

        Assert.Equal((HttpStatusCode.BadRequest, 0), (res.StatusCode, (await w.Sam.Texts("project", w.ProjectId)).Count));
    }

    [Fact]
    public async Task Move_ToAProjectWhosePeopleAllSeeTheChannel_MovesIt()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();
        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");
        await w.JoinsPaymentsIncident(w.Alex);
        await w.JoinsPaymentsIncident(w.Sam);

        (await w.Alex.Move(w.App.SavedId(), "project", w.ProjectId)).EnsureSuccessStatusCode();

        Assert.Equal([Northwind], await w.Sam.Texts("project", w.ProjectId));
    }

    [Fact]
    public async Task Moves_ForAPrivateChannelsMemory_OfferTheProjectAsNotAllowed()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();
        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");

        var moves = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/memory/{w.App.SavedId()}/moves")).GetProperty("moves");

        Assert.Equal(("project", false), (moves[0].GetProperty("layer").GetString(), moves[0].GetProperty("allowed").GetBoolean()));
    }

    [Fact]
    public async Task Forget_AChannelsMemory_DeletesItsText()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();
        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");

        (await w.Rosa.Http.DeleteAsync($"/api/memory/{w.App.SavedId()}")).EnsureSuccessStatusCode();

        Assert.Empty(w.App.WhereTheDatabaseHolds("paused until 5 January"));
    }

    [Fact]
    public async Task ForgetTool_InThePrivateChannel_ForgetsItsMemory()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();
        await t.Remember(Northwind, how: "Rosa said the retries must stop; their account is on hold.");

        var (_, error) = await McpCall.Tool(w.App, t.Token, "cowork_forget", new { id = w.App.SavedId() });

        Assert.Equal((false, 0), (error, (await w.Rosa.Texts("channel", w.PaymentsIncident()!.Value)).Count));
    }
}
