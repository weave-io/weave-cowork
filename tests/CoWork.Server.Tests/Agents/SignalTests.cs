using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Agents;

/// <summary>
/// Signals (everyday conversation, slice 2): a ✅ on an agent's answer from whoever answers for it, or whoever started the thread, resolves the
/// thread; taking it away opens it again. A 🛑 from whoever answers for the agent stops its turn: its runner is told and its open asks are
/// cancelled. Anyone else's ✅ or 🛑 is only a reaction.
/// </summary>
public class SignalTests
{
    /// <summary>reviewer (Alex's personal agent) in #checkout-app; Rosa asked it something and it answered, its turn still open.</summary>
    sealed record AnAnswer(PersonalAgentWorld W, long Thread, long Answer) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => W.DisposeAsync();
    }

    static async Task<AnAnswer> ReviewerAnswersRosa()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = (await w.Rosa.Post(w.Channel, "@reviewer how do refunds round?")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Say(thread, "Refunds round each line half-up; the cart rounds the total half-even.");
        const string Answer = "SELECT id FROM posts WHERE thread_id=@thread AND author_id=@a AND kind='text'";
        await Wait.Until(() => w.App.Sql().ExecuteScalar<long?>(Answer, new { thread, a = w.Reviewer.AgentId }) is not null, "reviewer's answer");
        return new AnAnswer(w, thread, w.App.Sql().ExecuteScalar<long>(Answer, new { thread, a = w.Reviewer.AgentId }));
    }

    static Task<HttpResponseMessage> React(Person who, long post, string emoji) => who.Http.PutAsync($"/api/posts/{post}/reactions/{Uri.EscapeDataString(emoji)}", null);
    static Task<HttpResponseMessage> Unreact(Person who, long post, string emoji) => who.Http.DeleteAsync($"/api/posts/{post}/reactions/{Uri.EscapeDataString(emoji)}");
    static long? ResolvedPost(TestApp app, long thread) => app.Sql().ExecuteScalar<long?>("SELECT resolved_post FROM threads WHERE root_id=@thread", new { thread });

    [Fact]
    public async Task Check_FromWhoAnswersForTheAgent_ResolvesTheThread()
    {
        await using var a = await ReviewerAnswersRosa();

        (await React(a.W.Alex, a.Answer, "✅")).EnsureSuccessStatusCode();

        Assert.NotNull(ResolvedPost(a.W.App, a.Thread));
    }

    [Fact]
    public async Task Check_FromWhoeverStartedTheThread_ResolvesTheThread()
    {
        await using var a = await ReviewerAnswersRosa();

        (await React(a.W.Rosa, a.Answer, "✅")).EnsureSuccessStatusCode();

        Assert.NotNull(ResolvedPost(a.W.App, a.Thread));
    }

    [Fact]
    public async Task Check_FromSomeoneElse_IsOnlyAReaction()
    {
        await using var a = await ReviewerAnswersRosa();
        var sam = await a.W.App.Join(a.W.Alex, "sam", "Sam");

        (await React(sam, a.Answer, "✅")).EnsureSuccessStatusCode();

        Assert.Null(ResolvedPost(a.W.App, a.Thread));
    }

    [Fact]
    public async Task Check_ResolvesWithTheAnswerAsTheOutcomeAndSaysWhose()
    {
        await using var a = await ReviewerAnswersRosa();

        (await React(a.W.Rosa, a.Answer, "✅")).EnsureSuccessStatusCode();

        var resolved = a.W.App.Events("ThreadResolved").Single();
        Assert.Equal(("Refunds round each line half-up; the cart rounds the total half-even.", (long?)a.W.Rosa.Id, a.W.Reviewer.AgentId, a.Answer),
            (resolved.Data.GetProperty("summary").GetString(), resolved.ActorId, resolved.Data.GetProperty("agentId").GetInt64(), resolved.Data.GetProperty("signal").GetProperty("postId").GetInt64()));
    }

    [Fact]
    public async Task Check_OnAPersonsPost_IsOnlyAReaction()
    {
        await using var a = await ReviewerAnswersRosa();

        (await React(a.W.Alex, a.Thread, "✅")).EnsureSuccessStatusCode();

        Assert.Null(ResolvedPost(a.W.App, a.Thread));
    }

    [Fact]
    public async Task Check_TakenAwayByWhoeverAddedIt_OpensTheThreadAgain()
    {
        await using var a = await ReviewerAnswersRosa();
        (await React(a.W.Rosa, a.Answer, "✅")).EnsureSuccessStatusCode();

        (await Unreact(a.W.Rosa, a.Answer, "✅")).EnsureSuccessStatusCode();

        Assert.Null(ResolvedPost(a.W.App, a.Thread));
    }

    [Fact]
    public async Task Check_OnAThreadTheAgentAlreadyResolved_DoesntResolveItAgain()
    {
        await using var a = await ReviewerAnswersRosa();
        (await React(a.W.Rosa, a.Answer, "✅")).EnsureSuccessStatusCode();

        (await React(a.W.Alex, a.Answer, "✅")).EnsureSuccessStatusCode();

        Assert.Single(a.W.App.Events("ThreadResolved"));
    }

    [Fact]
    public async Task Stop_FromTheAgentsOwnerWhileItWorks_TellsItsRunnerToStopThatThread()
    {
        await using var a = await ReviewerAnswersRosa();

        (await React(a.W.Alex, a.Answer, "🛑")).EnsureSuccessStatusCode();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Assert.Equal(new StopTurn(a.Thread), await a.W.Reviewer.Stops.Reader.ReadAsync(cts.Token));
    }

    [Fact]
    public async Task Stop_IsRecordedAsTurnStopRequestedByWhoeverStoppedIt()
    {
        await using var a = await ReviewerAnswersRosa();

        (await React(a.W.Alex, a.Answer, "🛑")).EnsureSuccessStatusCode();

        var stopped = a.W.App.Events("TurnStopRequested").Single();
        Assert.Equal(($"thread-{a.Thread}", (long?)a.W.Alex.Id), (stopped.StreamId, stopped.ActorId));
    }

    [Fact]
    public async Task Stop_FromSomeoneWhoDoesntAnswerForTheAgent_IsOnlyAReaction()
    {
        await using var a = await ReviewerAnswersRosa();

        (await React(a.W.Rosa, a.Answer, "🛑")).EnsureSuccessStatusCode();

        Assert.Empty(a.W.App.Events("TurnStopRequested"));
    }

    [Fact]
    public async Task Stop_WithAnAskWaiting_CancelsTheAsk()
    {
        await using var a = await ReviewerAnswersRosa();
        await a.W.Reviewer.Conn!.InvokeAsync("RequestPermission", new PermissionRequestMsg(a.Thread, "req-7", "run bun test", [new PermissionOption("once", "Allow once", "allow_once")]));
        await Wait.Until(() => a.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE kind='ask'") == 1, "the ask");

        (await React(a.W.Alex, a.Answer, "🛑")).EnsureSuccessStatusCode();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Assert.Equal(new PermissionAnswerMsg("req-7", null), await a.W.Reviewer.Answers.Reader.ReadAsync(cts.Token));
    }

    [Fact]
    public async Task Stop_AfterTheTurnEnded_IsOnlyAReaction()
    {
        await using var a = await ReviewerAnswersRosa();
        await a.W.Reviewer.End(a.Thread);
        await Wait.Until(() => a.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns") == 0, "the turn to end");

        (await React(a.W.Alex, a.Answer, "🛑")).EnsureSuccessStatusCode();

        Assert.Empty(a.W.App.Events("TurnStopRequested"));
    }
}
