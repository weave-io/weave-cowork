using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// Pause all agents: a lead stops the project's sandboxes, puts the running turn's message back in line and holds new messages; resuming the
/// agents lets them all go.
/// </summary>
public class PauseAllAgentsTests
{
    /// <summary>Rosa's sandbox is in its turn when Alex pauses the project's agents and the pool reports it suspended.</summary>
    static async Task<(long Thread, SandboxSpec Spec)> APausedProject(TeamAgentWorld w)
    {
        var (thread, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher read the cart");
        await using (box)
        {
            (await w.Alex.Http.PostAsync($"/api/projects/{w.ProjectId}/pause", null)).EnsureSuccessStatusCode();
            await w.Pool.Next<SuspendSandbox>();
            await box.Closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        await w.Pool.Report(spec.SandboxId, SandboxStates.Suspended);
        return (thread, spec);
    }

    /// <summary>Alex resumes the project's agents and the pool gets its two commands.</summary>
    static async Task<object[]> ResumeAgents(TeamAgentWorld w)
    {
        (await w.Alex.Http.PostAsync($"/api/projects/{w.ProjectId}/resume", null)).EnsureSuccessStatusCode();
        return new[] { await w.Pool.Next<object>(), await w.Pool.Next<object>() };
    }

    static string ExtractText(string wrapped) => wrapped[(wrapped.IndexOf('>') + 1)..wrapped.LastIndexOf("</cowork-message>", StringComparison.Ordinal)];

    [Fact]
    public async Task Pause_ByAContributor_IsForbidden()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Rosa.Http.PostAsync($"/api/projects/{w.ProjectId}/pause", null);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Pause_ByALead_AsksThePoolToSuspendTheProjectsSandboxes()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher read the cart");
        await using var _ = box;

        (await w.Alex.Http.PostAsync($"/api/projects/{w.ProjectId}/pause", null)).EnsureSuccessStatusCode();

        Assert.Equal(spec.SandboxId, (await w.Pool.Next<SuspendSandbox>()).SandboxId);
    }

    [Fact]
    public async Task Pause_ByALead_ClosesTheSandboxRunnersConnection()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await w.ASandboxInATurn(w.Rosa, "@researcher read the cart");
        await using var _ = box;

        (await w.Alex.Http.PostAsync($"/api/projects/{w.ProjectId}/pause", null)).EnsureSuccessStatusCode();

        await box.Closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Pause_DuringATurn_SaysWhoPausedItAndThatTheAgentPicksItUpAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await APausedProject(w);

        Assert.Equal("Paused by Alex. researcher picks this up again when the agents are resumed.", w.Scalar<string>("SELECT body FROM posts WHERE kind='notice'"));
    }

    [Fact]
    public async Task Pause_DuringATurn_PutsItsMessageBackInLine()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (thread, _) = await APausedProject(w);

        Assert.Equal(1, w.QueuedIn(thread));
    }

    [Fact]
    public async Task Mention_WhileTheAgentsArePaused_StartsNoSandbox()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await APausedProject(w);

        await w.Sam.Post(w.Channel, "@researcher and the refunds?");

        Assert.False(w.Pool.HasMore);
    }

    [Fact]
    public async Task ThreadHeader_WhileTheAgentsArePaused_SaysWhoPausedThem()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await APausedProject(w);
        var second = (await w.Sam.Post(w.Channel, "@researcher and the refunds?")).GetProperty("id").GetInt64();

        var t = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{second}");

        Assert.Equal("Alex", t.GetProperty("agents")[0].GetProperty("pausedBy").GetString());
    }

    [Fact]
    public async Task ProjectSettings_WhileTheAgentsArePaused_SayWhoPausedThem()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await APausedProject(w);

        var settings = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.ProjectId}");

        Assert.Equal("Alex", settings.GetProperty("locked").GetProperty("paused").GetProperty("by").GetString());
    }

    [Fact]
    public async Task ResumeAgents_ResumesThePausedSandbox()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, _) = await APausedProject(w);
        await w.Sam.Post(w.Channel, "@researcher and the refunds?");

        var cmds = await ResumeAgents(w);

        Assert.Contains(cmds, c => c is ResumeSandbox r && r.Spec.ThreadId == thread);
    }

    [Fact]
    public async Task ResumeAgents_StartsASandboxForTheMessageThatWaited()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await APausedProject(w);
        var second = (await w.Sam.Post(w.Channel, "@researcher and the refunds?")).GetProperty("id").GetInt64();

        var cmds = await ResumeAgents(w);

        Assert.Contains(cmds, c => c is CreateSandbox r && r.Spec.ThreadId == second);
    }

    [Fact]
    public async Task ResumeAgents_GivesThePausedTurnsMessageToTheResumedSandbox()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await APausedProject(w);
        await w.Sam.Post(w.Channel, "@researcher and the refunds?");
        var resumed = (await ResumeAgents(w)).OfType<ResumeSandbox>().Single();

        await using var again = await w.Start(resumed.Spec);

        Assert.Equal("@researcher read the cart", ExtractText((await again.NextDelivery()).Text));
    }
}
