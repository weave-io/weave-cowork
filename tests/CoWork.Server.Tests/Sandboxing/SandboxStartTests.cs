using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// A mention of a team agent starts a sandbox for the thread on a pool (docs/architecture/provisioning.html), and the runner inside it answers
/// for that thread. A fake pool and a fake runner stand in for podman and OpenCode (the live check uses the real ones); the tests cover what the
/// server decides and enforces.
/// </summary>
public class SandboxStartTests
{
    /// <summary>Rosa asks the researcher, its sandbox starts, the runner says where it works and answers, and the turn ends.</summary>
    static async Task<AnsweredTurn> ATurnAnsweredInASandbox(TeamAgentWorld w)
    {
        var (thread, _, box) = await w.ARunningSandbox(w.Rosa, "@researcher what does src/tax.ts do?");
        var d = await box.NextDelivery();
        await box.Conn.InvokeAsync("Stream", new StreamEvent(thread, StreamKinds.Workspace, "/work/repo", null, d.ThreadWorkspace!.Branch, null, "sandbox"));
        await box.Say("It rounds tax to cents.");
        await box.End();
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM events WHERE type='TurnEnded'") == 1, "the turn to end");
        return new AnsweredTurn(thread, CardOf(w, thread), box);
    }

    /// <summary>The thread, its sandbox card, and the runner, still connected.</summary>
    sealed record AnsweredTurn(long Thread, long CardId, FakeSandbox Box) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Box.DisposeAsync();
    }

    static long CardOf(TeamAgentWorld w, long thread) => w.Scalar<long>("SELECT id FROM posts WHERE kind='sandbox' AND thread_id=@thread", new { thread });

    [Fact]
    public async Task Mention_OfATeamAgent_AsksThePoolForASandboxFromTheTeamAgentsSandboxTemplate()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (_, create) = await w.Ask(w.Rosa, "@researcher what does src/tax.ts do?");

        Assert.Equal("cowork-sandbox-opencode:2.4.1", create.Spec.Template.Image);
        Assert.Equal(new[] { "opencode", "acp" }, create.Spec.Template.HarnessCommand);
        Assert.Equal("claude-haiku-4.5", create.Spec.Template.Model);
    }

    [Fact]
    public async Task Mention_OfATeamAgent_GivesTheSandboxTheProjectsRepositoryOnANewBranchForTheThread()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (_, create) = await w.Ask(w.Rosa, "@researcher what does src/tax.ts do?");

        Assert.Equal(("repository", "/srv/git/checkout-app.git", "main"), (create.Spec.Workspace.Kind, create.Spec.Workspace.Url, create.Spec.Workspace.BaseBranch));
        Assert.StartsWith("cowork/what-does-src-tax-ts-", create.Spec.Workspace.Branch);
    }

    [Fact]
    public async Task Mention_OfATeamAgent_GivesTheSandboxItsMemoryLimit()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (_, create) = await w.Ask(w.Rosa, "@researcher what does src/tax.ts do?");

        Assert.Equal(1500, create.Spec.Limits.MemoryMb);
    }

    [Fact]
    public async Task Mention_OfATeamAgent_SaysWhichAgentAndProjectTheSandboxIsFor()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (_, create) = await w.Ask(w.Rosa, "@researcher what does src/tax.ts do?");

        Assert.Equal((w.ResearcherId, w.ProjectId), (create.Spec.AgentId, create.Spec.ProjectId));
    }

    [Fact]
    public async Task Mention_OfATeamAgent_LetsTheSandboxReachTheServerAndTheGatewayFirst()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (_, create) = await w.Ask(w.Rosa, "@researcher what does src/tax.ts do?");

        Assert.Equal(new[] { "cowork-server", "cowork-gateway" }, create.Spec.Network.Rules[0].Hosts);
    }

    [Fact]
    public async Task Mention_OfATeamAgent_GivesTheSandboxTheProjectsNetworkListSortedWithoutDuplicates()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/network", new { hosts = new[] { "github.com", "*.npmjs.org", "GitHub.com" } })).EnsureSuccessStatusCode();

        var (_, create) = await w.Ask(w.Rosa, "@researcher what does example.com say?");

        Assert.Equal(new[] { "*.npmjs.org", "github.com" }, create.Spec.Network.Rules[1].Hosts);
    }

    [Fact]
    public async Task Mention_OfATeamAgent_RecordsTheSandboxRequestedAndPlacedAfterTheThreadStarts()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (thread, _) = await w.Ask(w.Rosa, "@researcher what does src/tax.ts do?");

        Assert.Equal(new[] { "ThreadStarted", "AgentJoinedThread", "MessageDelivered", "SandboxRequested", "SandboxPlaced" },
            w.App.Sql().Query<string>("SELECT type FROM events WHERE stream_id=@s ORDER BY position", new { s = $"thread-{thread}" }));
    }

    [Fact]
    public async Task Mention_OfATeamAgent_RequestsTheSandboxOnBehalfOfWhoeverAsked()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await w.Ask(w.Rosa, "@researcher what does src/tax.ts do?");

        Assert.Equal(w.Rosa.Id, w.Scalar<long>("SELECT on_behalf_of FROM events WHERE type='SandboxRequested'"));
    }

    [Fact]
    public async Task SandboxCard_WhenThePoolHasRoom_SaysSo()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (thread, _) = await w.Ask(w.Rosa, "@researcher what does src/tax.ts do?");

        Assert.Equal("pool-01 has room (2 of 2 sandboxes free)", TeamAgentWorld.Step(w.Card(CardOf(w, thread)), "pool"));
    }

    [Fact]
    public async Task RunnerInTheSandbox_WhenItConnects_GetsTheMessageThatWaitedForIt()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, _, box) = await w.ARunningSandbox(w.Rosa, "@researcher what does src/tax.ts do?");
        await using var _ = box;

        var d = await box.NextDelivery();

        Assert.Equal(thread, d.ThreadId);
        Assert.Contains("from=\"@rosa\"", d.Text);
    }

    [Fact]
    public async Task RunnerInTheSandbox_WhenItConnects_GetsTheThreadsWorkspaceBranch()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await w.ARunningSandbox(w.Rosa, "@researcher what does src/tax.ts do?");
        await using var _ = box;

        var d = await box.NextDelivery();

        Assert.StartsWith("cowork/", d.ThreadWorkspace!.Branch);
    }

    [Fact]
    public async Task Turn_InASandbox_IsRecordedOnThePool()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var turn = await ATurnAnsweredInASandbox(w);

        Assert.Equal("pool-01", w.Scalar<string>("SELECT json_extract(data,'$.host') FROM events WHERE type='TurnStarted'"));
    }

    [Fact]
    public async Task Turn_InASandbox_MarksTheTeamAgentSandboxedOnThePoolInTheThread()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var turn = await ATurnAnsweredInASandbox(w);
        var thread = turn.Thread;

        Assert.Equal(("sandbox", "pool-01", 1L), w.App.Sql().QueryFirst<(string, string, long)>("SELECT place, host, sandboxed FROM thread_agents WHERE thread_id=@thread", new { thread }));
    }

    [Fact]
    public async Task Turn_InASandbox_PostsTheTeamAgentsAnswerInTheThread()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var turn = await ATurnAnsweredInASandbox(w);
        var thread = turn.Thread;

        Assert.Equal("It rounds tax to cents.", w.Scalar<string>("SELECT body FROM posts WHERE thread_id=@thread AND kind='text' AND author_id=@a", new { thread, a = w.ResearcherId }));
    }

    [Fact]
    public async Task Turn_InASandbox_LeavesTheSandboxRunning()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var turn = await ATurnAnsweredInASandbox(w);

        Assert.Equal("running", w.Scalar<string>("SELECT state FROM sandboxes"));
    }

    [Fact]
    public async Task SandboxCard_AfterTheFirstTurn_MarksEveryStepDone()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var turn = await ATurnAnsweredInASandbox(w);
        var cardId = turn.CardId;

        var card = w.Card(cardId);
        Assert.Equal(new[] { "done", "done", "done", "done" },
            new[] { TeamAgentWorld.StepState(card, "pool"), TeamAgentWorld.StepState(card, "container"), TeamAgentWorld.StepState(card, "workspace"), TeamAgentWorld.StepState(card, "harness") });
    }

    [Fact]
    public async Task SandboxCard_AfterTheFirstTurn_SaysWhichSandboxTemplateAndHowMuchMemory()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var turn = await ATurnAnsweredInASandbox(w);
        var cardId = turn.CardId;

        Assert.Equal("Started a sandbox from `cowork-sandbox-opencode:2.4.1`, 1500 MB", TeamAgentWorld.Step(w.Card(cardId), "container"));
    }

    [Fact]
    public async Task ThreadHeader_WhileTheSandboxRuns_SaysTheTeamAgentRunsOnAPool()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var turn = await ATurnAnsweredInASandbox(w);
        var thread = turn.Thread;

        var agent = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}")).GetProperty("agents")[0];

        Assert.Equal("pool", agent.GetProperty("placement").GetString());
    }

    [Fact]
    public async Task ThreadHeader_WhileTheSandboxRuns_SaysItRunsOnPool01()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var turn = await ATurnAnsweredInASandbox(w);
        var thread = turn.Thread;

        var sandbox = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}")).GetProperty("agents")[0].GetProperty("sandbox");

        Assert.Equal(("running", "pool-01"), (sandbox.GetProperty("state").GetString(), sandbox.GetProperty("pool").GetString()));
    }

    [Fact]
    public async Task ThreadHeader_WhileTheSandboxRuns_SaysTheTeamAgentIsOnline()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var turn = await ATurnAnsweredInASandbox(w);
        var thread = turn.Thread;

        var agent = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}")).GetProperty("agents")[0];

        Assert.True(agent.GetProperty("online").GetBoolean());
    }

    [Fact]
    public async Task FailedReport_PostsANoticeSayingWhyTheSandboxCouldNotStart()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, create) = await w.Ask(w.Rosa, "@researcher hello");

        await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Failed, "podman run failed: no such image");

        Assert.Equal("researcher's sandbox couldn't start: podman run failed: no such image",
            await Wait.For(() => w.Scalar<string>("SELECT body FROM posts WHERE kind='notice'"), "the notice"));
    }

    [Fact]
    public async Task FailedReport_DoesNotTryAgainByItself()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, create) = await w.Ask(w.Rosa, "@researcher hello");

        await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Failed, "podman run failed: no such image");

        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM posts WHERE kind='notice'") == 1, "the notice");
        Assert.Equal(0, w.QueuedIn(thread));
        Assert.False(w.Pool.HasMore);
    }

    [Fact]
    public async Task Reply_AfterTheSandboxFailedToStart_AsksThePoolToCreateTheSameSandboxAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, create) = await w.Ask(w.Rosa, "@researcher hello");
        await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Failed, "podman run failed: no such image");
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM posts WHERE kind='notice'") == 1, "the notice");

        await w.Rosa.Post(w.Channel, "@researcher hello again", thread);

        Assert.Equal(create.Spec.SandboxId, (await w.Pool.Next<CreateSandbox>()).Spec.SandboxId);       // never started, so it's created again
    }
}
