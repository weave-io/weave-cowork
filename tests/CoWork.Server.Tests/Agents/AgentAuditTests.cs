using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Agents;

/// <summary>
/// What the audit tells of an agent's work, from the causation chain: who asked it to run something, who answered for it and how, where it
/// ran; who messaged it and where it answered or failed; where its runner connected from.
/// </summary>
public class AgentAuditTests
{
    static async Task<string[]> AuditSentences(Person admin) =>
        (await admin.Http.GetFromJsonAsync<JsonElement>("/api/audit")).GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("sentence").GetString()!).ToArray();

    static async Task<PersonalAgentWorld> TheReviewerStoryTold()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.TheReviewerStory();
        return w;
    }

    sealed record AnAsk(PersonalAgentWorld World, long Root) : IAsyncDisposable
    {
        public long PostId { get { using var c = World.App.Sql(); return c.ExecuteScalar<long>("SELECT json_extract(data,'$.postId') FROM events WHERE type='PermissionRequested'"); } }
        public ValueTask DisposeAsync() => World.DisposeAsync();
    }

    /// <summary>Rosa asks reviewer to clean up; it asks to run `rm -rf build`; Alex (its owner) hasn't answered.</summary>
    static async Task<AnAsk> RosaAsksReviewerToRemoveTheBuild()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Rosa.Post(w.Channel, "@reviewer clean up")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolStart, null, "t9", "rm -rf build", "execute", "running"));
        await w.Reviewer.Conn!.InvokeAsync("RequestPermission", new PermissionRequestMsg(root, "r9", "rm -rf build", new[] { new PermissionOption("once", "Allow once", "allow_once") }));
        await w.App.SettleViews();
        return new AnAsk(w, root);
    }

    /// <summary>Rosa asks reviewer to look at the refunds; it runs one tool call, titled and of the kind its harness gave, to the end.</summary>
    static async Task<PersonalAgentWorld> ReviewerRunsOneToolCall(string title, string kind)
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Rosa.Post(w.Channel, "@reviewer look at the refunds")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolStart, null, "t1", title, kind, "running"));
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolEnd, null, "t1", null, null, "completed"));
        await w.Reviewer.End(root);
        await w.App.SettleViews();
        return w;
    }

    /// <summary>Claude Code titles a call with its own verb ("Read src/refunds.ts"): the audit says that verb once.</summary>
    [Theory]
    [InlineData("Read src/refunds.ts", "read", "Rosa asked reviewer (Alex's agent) to read `src/refunds.ts`. It ran on testbox.")]
    [InlineData("Write src/refunds.test.ts", "edit", "Rosa asked reviewer (Alex's agent) to write `src/refunds.test.ts`. It ran on testbox.")]
    [InlineData("Find `src` `*.ts`", "search", "Rosa asked reviewer (Alex's agent) to find `'src' '*.ts'`. It ran on testbox.")]
    [InlineData("Search \"refund policy\"", "fetch", "Rosa asked reviewer (Alex's agent) to search for `\"refund policy\"`. It ran on testbox.")]
    [InlineData("Edit", "edit", "Rosa asked reviewer (Alex's agent) to edit. It ran on testbox.")]
    public async Task Audit_OfAToolCallTitledWithItsOwnVerb_SaysTheVerbOnce(string title, string kind, string expected)
    {
        await using var w = await ReviewerRunsOneToolCall(title, kind);

        var sentences = await AuditSentences(w.Alex);

        Assert.Contains(expected, sentences);
    }

    [Fact]
    public async Task Audit_RebuiltByAnAdmin_SaysAToolCallsOwnVerbOnce()
    {
        await using var w = await ReviewerRunsOneToolCall("Read src/refunds.ts", "read");

        (await w.Alex.Http.PostAsync("/api/admin/projections/audit/rebuild", null)).EnsureSuccessStatusCode();
        await w.App.SettleViews();

        Assert.Contains("Rosa asked reviewer (Alex's agent) to read `src/refunds.ts`. It ran on testbox.", await AuditSentences(w.Alex));
    }

    /// <summary>OpenCode titles a call by what it acts on, and a command starts in lowercase: the audit puts the kind's verb in front.</summary>
    [Theory]
    [InlineData("src/refunds.ts", "read", "Rosa asked reviewer (Alex's agent) to read `src/refunds.ts`. It ran on testbox.")]
    [InlineData("grep -n refund src", "search", "Rosa asked reviewer (Alex's agent) to search for `grep -n refund src`. It ran on testbox.")]
    [InlineData("Terminal", "execute", "Rosa asked reviewer (Alex's agent) to run `Terminal`. It ran on testbox.")]
    public async Task Audit_OfAToolCallTitledByWhatItActsOn_PutsTheKindsVerbInFront(string title, string kind, string expected)
    {
        await using var w = await ReviewerRunsOneToolCall(title, kind);

        var sentences = await AuditSentences(w.Alex);

        Assert.Contains(expected, sentences);
    }

    [Fact]
    public async Task Audit_OfAnAskAllowedOnce_TellsWhoAskedWhoAllowedAndWhereItRan()
    {
        await using var w = await TheReviewerStoryTold();

        var sentences = await AuditSentences(w.Alex);

        Assert.Contains("Rosa asked reviewer (Alex's agent) to run `git log -3`. Alex allowed it once. It ran on testbox.", sentences);
    }

    [Fact]
    public async Task Audit_OfAnAskNobodyAnsweredYet_SaysWhoItIsWaitingFor()
    {
        await using var ask = await RosaAsksReviewerToRemoveTheBuild();

        var sentences = await AuditSentences(ask.World.Alex);

        Assert.Contains("Rosa asked reviewer (Alex's agent) to run `rm -rf build`. Waiting for Alex to answer.", sentences);
    }

    [Fact]
    public async Task Audit_OfAnAskTheOwnerDenied_SaysTheySaidNo()
    {
        await using var ask = await RosaAsksReviewerToRemoveTheBuild();

        (await ask.World.Alex.Http.PostAsJsonAsync($"/api/posts/{ask.PostId}/answer", new { optionId = (string?)null })).EnsureSuccessStatusCode();
        await ask.World.App.SettleViews();

        Assert.Contains("Rosa asked reviewer (Alex's agent) to run `rm -rf build`. Alex said no.", await AuditSentences(ask.World.Alex));
    }

    [Fact]
    public async Task Audit_OfATurnThatFailed_SaysWhereAndWhy()
    {
        await using var ask = await RosaAsksReviewerToRemoveTheBuild();
        (await ask.World.Alex.Http.PostAsJsonAsync($"/api/posts/{ask.PostId}/answer", new { optionId = (string?)null })).EnsureSuccessStatusCode();

        await ask.World.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(ask.Root, StreamKinds.Error, "the model ran out of credit"));
        await ask.World.Reviewer.End(ask.Root);
        await ask.World.App.SettleViews();

        Assert.Contains(await AuditSentences(ask.World.Alex), s => s.Contains("It failed on testbox: the model ran out of credit"));
    }

    [Fact]
    public async Task Audit_OfAMessageToAnAgent_TellsWhoMessagedItAndWhereItAnswered()
    {
        await using var w = await TheReviewerStoryTold();

        var sentences = await AuditSentences(w.Alex);

        Assert.Contains(sentences, s => s.StartsWith("Alex messaged reviewer (Alex's agent) in #checkout-app. It answered on testbox."));
    }

    [Fact]
    public async Task Audit_OfAReplyToAnAgentInItsThread_TellsWhoMessagedItAndWhereItAnswered()
    {
        await using var w = await TheReviewerStoryTold();

        var sentences = await AuditSentences(w.Alex);

        Assert.Contains(sentences, s => s.StartsWith("Rosa messaged reviewer (Alex's agent) in #checkout-app. It answered on testbox."));
    }

    [Fact]
    public async Task Audit_OfARunnerConnecting_SaysFromWhichMachine()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.App.UntilRecorded("RunnerConnected"); await w.App.SettleViews();

        var sentences = await AuditSentences(w.Alex);

        Assert.Contains("reviewer's runner connected from testbox.", sentences);
    }
}
