using System.Net.Http.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Projects;

/// <summary>A thread's status on its post and in the thread: starting (its sandbox is being made), working, waiting (for whoever answers an
/// ask), done.</summary>
public class ThreadStatusTests
{
    static Task<ResearcherThread> RosaAsksTheResearcherToRunTheTests() =>
        ResearcherThread.StartedBy(x => x.Rosa, "@researcher run the tests");

    /// <summary>The researcher's harness asks permission to run bun test; the ask waits for Rosa, who started the thread.</summary>
    static async Task<long> AnAskWaitingForRosa(ResearcherThread t)
    {
        await t.Box.Conn.InvokeAsync("RequestPermission", new PermissionRequestMsg(t.Thread, "r1", "run bun test", new[] { new PermissionOption("allow", "Allow once", "allow_once") }));
        return t.W.App.Sql().ExecuteScalar<long>("SELECT id FROM posts WHERE kind='ask'");
    }

    [Fact]
    public async Task Status_WhileTheSandboxStarts_IsStarting()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (thread, _) = await w.Ask(w.Rosa, "@researcher run the tests");

        Assert.Equal("starting", await ThreadStatusReader.StateOf(w.Rosa, thread));
    }

    [Fact]
    public async Task Status_OnceTheTeamAgentHasTheMessage_IsWorking()
    {
        await using var t = await RosaAsksTheResearcherToRunTheTests();

        Assert.Equal("working", await ThreadStatusReader.StateOf(t.W.Rosa, t.Thread));
    }

    [Fact]
    public async Task Status_WhileAnAskWaits_IsWaitingForWhoAnswersIt()
    {
        await using var t = await RosaAsksTheResearcherToRunTheTests();

        await AnAskWaitingForRosa(t);

        var status = (await ThreadStatusReader.Of(t.W.Sam, t.Thread))!.Value;
        Assert.Equal(("waiting", "Rosa"), (status.GetProperty("state").GetString(), status.GetProperty("waitingFor").GetString()));
    }

    [Fact]
    public async Task Status_OnceTheAskIsAnswered_IsWorkingAgain()
    {
        await using var t = await RosaAsksTheResearcherToRunTheTests();
        var ask = await AnAskWaitingForRosa(t);

        (await t.W.Rosa.Http.PostAsJsonAsync($"/api/posts/{ask}/answer", new { optionId = "allow" })).EnsureSuccessStatusCode();

        Assert.Equal("working", await ThreadStatusReader.StateOf(t.W.Rosa, t.Thread));
    }

    [Fact]
    public async Task Status_OnceResolvedAndTheTurnEnds_IsDone()
    {
        await using var t = await RosaAsksTheResearcherToRunTheTests();

        await McpCall.Tool(t.W.App, t.Token, "cowork_resolve_thread", new { summary = "The tests pass." });
        await t.Box.End();

        await Wait.Until(async () => await ThreadStatusReader.StateOf(t.W.Rosa, t.Thread) == "done", "done");
        Assert.Equal("done", await ThreadStatusReader.StateOf(t.W.Rosa, t.Thread));
    }

    [Fact]
    public async Task Status_WhileAPersonalAgentWorks_IsWorking()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var reviewer = await FakeRunner.Enrol(w.App, w.Alex, "reviewer");
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Channel}/members/{reviewer.AgentId}", null)).EnsureSuccessStatusCode();
        await reviewer.Connect();
        var thread = (await w.Alex.Post(w.Channel, "@reviewer read the channel and resolve this")).GetProperty("id").GetInt64();

        await reviewer.NextDelivery();

        Assert.Equal("working", await ThreadStatusReader.StateOf(w.Rosa, thread));
    }
}
