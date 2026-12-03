using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Agents;

/// <summary>
/// An agent's profile shows its activity: the threads it is busy in, its turns, tool calls and failures, where its runner connected from and
/// whether it is online. A thread in a channel the caller can't see is not described to them.
/// </summary>
public class AgentActivityTests
{
    static async Task<JsonElement> Activity(Person who, PersonalAgentWorld w) => await who.Http.GetFromJsonAsync<JsonElement>($"/api/agents/{w.Reviewer.AgentId}/activity");

    /// <summary>Alex asks reviewer a first question; its turn has started and not ended.</summary>
    static async Task<PersonalAgentWorld> ReviewerBusyWithAlexsQuestion()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.Alex.Post(w.Channel, "@reviewer first question");
        await w.Reviewer.NextDelivery(); await w.App.SettleViews();
        return w;
    }

    /// <summary>reviewer answers Alex after reading README.md; Rosa asks a second thing in the thread and that turn fails ("boom").</summary>
    static async Task<PersonalAgentWorld> TwoTurnsTheSecondFailed()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Alex.Post(w.Channel, "@reviewer first question")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolStart, null, "a", "README.md", "read", "running"));
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolEnd, null, "a", null, null, "completed", 3, "00"));
        await w.Reviewer.Say(root, "ok"); await w.Reviewer.End(root);
        await w.Rosa.Post(w.Channel, "@reviewer second", root); await w.Reviewer.NextDelivery();
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.Error, "boom")); await w.Reviewer.End(root);
        await w.App.SettleViews();
        return w;
    }

    /// <summary>reviewer is busy with Alex's "@reviewer secret plans" in #leads, a private channel Rosa isn't in.</summary>
    static async Task<PersonalAgentWorld> ReviewerBusyInAPrivateChannel()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var leads = await w.Alex.Channel("leads", priv: true);
        (await w.Alex.Http.PutAsync($"/api/channels/{leads}/members/{w.Reviewer.AgentId}", null)).EnsureSuccessStatusCode();
        await w.Alex.Post(leads, "@reviewer secret plans"); await w.Reviewer.NextDelivery(); await w.App.SettleViews();
        return w;
    }

    [Fact]
    public async Task Activity_DuringATurn_ListsTheThreadTheAgentIsBusyIn()
    {
        await using var w = await ReviewerBusyWithAlexsQuestion();

        var busy = (await Activity(w.Rosa, w)).GetProperty("busy");

        Assert.Equal(1, busy.GetArrayLength());
    }

    [Fact]
    public async Task Activity_DuringATurn_DescribesTheThreadByItsFirstPostAndChannel()
    {
        await using var w = await ReviewerBusyWithAlexsQuestion();

        var busy = (await Activity(w.Rosa, w)).GetProperty("busy")[0];

        Assert.Equal(("@reviewer first question", "checkout-app"), (busy.GetProperty("thread").GetString(), busy.GetProperty("channelName").GetString()));
    }

    [Fact]
    public async Task Activity_AfterItsTurnsEnded_ListsNoBusyThread()
    {
        await using var w = await TwoTurnsTheSecondFailed();

        var busy = (await Activity(w.Rosa, w)).GetProperty("busy");

        Assert.Equal(0, busy.GetArrayLength());
    }

    [Fact]
    public async Task Activity_CountsTurnsFailuresAndToolCalls()
    {
        await using var w = await TwoTurnsTheSecondFailed();

        var totals = (await Activity(w.Rosa, w)).GetProperty("totals");

        Assert.Equal((2, 1, 1), (totals.GetProperty("turns").GetInt32(), totals.GetProperty("failed").GetInt32(), totals.GetProperty("toolCalls").GetInt32()));
    }

    [Fact]
    public async Task Activity_ListsAFailedTurnWithItsReason()
    {
        await using var w = await TwoTurnsTheSecondFailed();

        var failure = (await Activity(w.Rosa, w)).GetProperty("failures")[0];

        Assert.Equal(("failed", "boom"), (failure.GetProperty("outcome").GetString(), failure.GetProperty("reason").GetString()));
    }

    [Fact]
    public async Task Activity_SaysWhichMachineItsRunnerConnectedFrom()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.App.UntilRecorded("RunnerConnected"); await w.App.SettleViews();

        var connections = (await Activity(w.Rosa, w)).GetProperty("connections");

        Assert.Equal("testbox", connections[0].GetProperty("host").GetString());
    }

    [Fact]
    public async Task Activity_OfAnAgentWhoseRunnerIsConnected_SaysItIsOnline()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.App.UntilRecorded("RunnerConnected"); await w.App.SettleViews();

        var agent = (await Activity(w.Rosa, w)).GetProperty("agent");

        Assert.True(agent.GetProperty("online").GetBoolean());
    }

    [Fact]
    public async Task Activity_ForSomeoneWhoCannotSeeTheChannel_DoesNotDescribeTheThread()
    {
        await using var w = await ReviewerBusyInAPrivateChannel();

        var busy = (await Activity(w.Rosa, w)).GetProperty("busy")[0];

        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (busy.GetProperty("thread").ValueKind, busy.GetProperty("channelName").ValueKind));
    }

    [Fact]
    public async Task Activity_ForAMemberOfThePrivateChannel_NamesTheChannel()
    {
        await using var w = await ReviewerBusyInAPrivateChannel();

        var busy = (await Activity(w.Alex, w)).GetProperty("busy")[0];

        Assert.Equal("leads", busy.GetProperty("channelName").GetString());
    }
}
