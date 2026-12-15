using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Automations;

/// <summary>Start runs and Run steps: a post that matches an automation that is on starts a run, and its "Give work" step posts the instruction
/// in the post's thread as the automation and gives the work to the agent, for who answers.</summary>
public class TriageRunTests
{
    [Fact]
    public async Task FailedDeployByCi_StartsARun_ForRosa()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var triage = await w.RosaTurnsOnTriage();

        var post = await w.CiPosts();

        var started = (await w.RunsOf(triage)).First(e => e.Type == "RunStarted");
        Assert.Equal(($"run-{triage}-1", post, w.Rosa.Id), (started.StreamId, started.Long("postId"), started.Long("forId")));
    }

    [Fact]
    public async Task Run_RecordsItsStepAndItsEnd()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var triage = await w.RosaTurnsOnTriage();

        await w.CiPosts();

        Assert.Equal(["RunStarted", "StepSent", "StepDone", "RunFinished"], (await w.RunsOf(triage)).Select(e => e.Type));
    }

    [Fact]
    public async Task GiveWorkStep_PostsTheInstructionInTheTriggerPostsThread_AsTheAutomation()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var triage = await w.RosaTurnsOnTriage();

        var post = await w.CiPosts();

        var sent = (await w.RunsOf(triage)).Single(e => e.Type == "StepSent");
        var instruction = w.App.Sql().QuerySingle<(long AuthorId, long ThreadId)>("SELECT author_id, thread_id FROM posts WHERE id=@id", new { id = sent.Long("postId") });
        Assert.Equal((triage, post), instruction);
    }

    [Fact]
    public async Task GiveWorkStep_TheInstructionNamesThePost_WithoutPastingIt()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var triage = await w.RosaTurnsOnTriage();

        await w.CiPosts();

        var sent = (await w.RunsOf(triage)).Single(e => e.Type == "StepSent");
        Assert.Equal("A deploy failed: the post this thread hangs off. Find the cause from its job log and propose the smallest fix. Ask before you push anything.",
            w.App.Sql().ExecuteScalar<string>("SELECT body FROM posts WHERE id=@id", new { id = sent.Long("postId") }));
    }

    [Fact]
    public async Task GiveWorkStep_GivesFixerTheWork_ForRosa_CausedByTheRun()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var triage = await w.RosaTurnsOnTriage();

        await w.CiPosts();

        await w.RunsOf(triage);
        var accepted = w.App.Events("TaskAccepted").Single();
        Assert.Equal((w.Fixer.AgentId, w.Rosa.Id, $"run-{triage}-1"), (accepted.ActorId, accepted.OnBehalfOf, accepted.Str("run")));
    }

    [Fact]
    public async Task GiveWorkStep_OpensTheThreadForRosa_SoTheAgentsAsksGoToHer()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var triage = await w.RosaTurnsOnTriage();

        var post = await w.CiPosts();

        await w.RunsOf(triage);
        Assert.Equal(w.Rosa.Id, w.App.Sql().ExecuteScalar<long>("SELECT started_by FROM threads WHERE root_id=@post", new { post }));
    }

    [Fact]
    public async Task FixersFirstPrompt_IsTheInstruction_FromTheAutomation_ForRosa()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        await w.RosaTurnsOnTriage();

        await w.CiPosts();

        var prompt = (await w.Fixer.NextDelivery()).Text;
        Assert.StartsWith("<cowork-message from=\"automation\" name=\"Triage failed deploys\" run=\"1\" for=\"@rosa\" channel=\"#deploys\"", prompt);
    }

    [Fact]
    public async Task FixersFirstPrompt_DoesntPasteTheTriggerPost()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        await w.RosaTurnsOnTriage();

        await w.CiPosts("Deploy of checkout-app 7b41e0d failed at migrate (exit 1)");

        Assert.DoesNotContain("migrate (exit 1)", (await w.Fixer.NextDelivery()).Text);
    }

    [Fact]
    public async Task APostThatDoesntMatch_StartsNoRun()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var triage = await w.RosaTurnsOnTriage();

        await w.CiPosts("Deployed checkout-app 7b41e0d to staging");
        await w.CiPosts("Deploy of checkout-app 7b41e0d failed at migrate");          // the one that matches, so the first is known to be passed over

        Assert.Single(await w.RunsOf(triage), e => e.Type == "RunStarted");
    }

    [Fact]
    public async Task AnAutomationThatIsOff_StartsNoRun()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var triage = await w.RosaTurnsOnTriage();
        (await w.Rosa.Http.PostAsync($"/api/projects/{w.Project}/automations/{triage}/off", null)).EnsureSuccessStatusCode();

        await w.CiPosts();

        Assert.Equal(0, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM automation_todo") + w.RunCount(triage));
    }

    [Fact]
    public async Task TheAutomationsOwnInstruction_IsSkipped_NeverStarted()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        // anything anyone says in #deploys, replies too: its own instruction ("A deploy failed …") would match it
        var triage = await w.RosaTurnsOnTriage(new
        {
            name = "Everything in deploys",
            trigger = new { kind = "post", channelId = w.Deploys, author = new { kind = "anyone" }, contains = "failed", notAReply = false },
            steps = new[] { new { kind = "giveWork", agentId = w.Fixer.AgentId, instruction = "A deploy failed: {post.link}." } },
            whoAnswers = new { kind = "person", personId = w.Rosa.Id },
        });

        await w.CiPosts();

        var runs = await w.RunStates(triage, 2);
        Assert.Equal(new Dictionary<long, string> { [1] = "finished", [2] = "skipped" }, runs);
    }

    [Fact]
    public async Task AStepTheAgentRefuses_FailsTheRunWithWhy()
    {
        await using var w = await AutomationsWorld.CheckoutApp(fixerTakesWorkFrom: "owner");
        var triage = await w.RosaTurnsOnTriage();

        await w.CiPosts();

        var failed = (await w.RunsOf(triage)).Single(e => e.Type == "RunFailed");
        Assert.Equal((1L, "owner"), (failed.Long("k"), failed.Str("reason")));
    }

    [Fact]
    public async Task WhoAnswers_WhenTheNamedPersonLeftTheProject_IsALead()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var triage = await w.RosaTurnsOnTriage(w.TriageFailedDeploys(whoAnswers: new { kind = "person", personId = w.Sam.Id }));
        (await w.Alex.Http.DeleteAsync($"/api/projects/{w.Project}/members/{w.Sam.Id}")).EnsureSuccessStatusCode();

        await w.CiPosts();

        var started = (await w.RunsOf(triage)).First(e => e.Type == "RunStarted");
        Assert.Equal((w.Rosa.Id, "leads"), (started.Long("forId"), started.Str("answers")));
    }

    [Fact]
    public async Task TheThreadsRoot_SaysWhichAutomationStartedIt_AndWhoAnswers()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var triage = await w.RosaTurnsOnTriage();
        var post = await w.CiPosts();
        await w.RunsOf(triage);

        var thread = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{post}");

        var by = thread.GetProperty("root").GetProperty("threadAutomation");
        Assert.Equal(("Triage failed deploys", 1L, "Rosa"), (by.GetProperty("name").GetString(), by.GetProperty("n").GetInt64(), by.GetProperty("forName").GetString()));
    }
}
