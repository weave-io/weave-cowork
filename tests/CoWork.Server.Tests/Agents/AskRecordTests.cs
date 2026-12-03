using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Agents;

/// <summary>
/// What is recorded of an ask: the request belongs to the turn of the person who started it; the answer is caused by the request, in the same
/// turn, by whoever answered; a "no" is its own event.
/// </summary>
public class AskRecordTests
{
    sealed record AnAsk(PersonalAgentWorld World, StoredEvent Requested) : IAsyncDisposable
    {
        public long PostId => Requested.Data.GetProperty("postId").GetInt64();
        public ValueTask DisposeAsync() => World.DisposeAsync();
    }

    /// <summary>Alex starts a thread with reviewer; Rosa replies asking it to run `git log -3`; reviewer asks to (Alex, its owner, answers for it).</summary>
    static async Task<AnAsk> AnAskInATurnRosaStarted()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Alex.Post(w.Channel, "@reviewer hello")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery(); await w.Reviewer.End(root);
        await w.Rosa.Post(w.Channel, "@reviewer run git log -3", root);
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Conn!.InvokeAsync("RequestPermission", new PermissionRequestMsg(root, "req1", "run git log -3", new[] { new PermissionOption("allow", "Allow once", "allow_once") }));
        return new AnAsk(w, w.App.Events("PermissionRequested").Single());
    }

    /// <summary>Alex answers the ask with <paramref name="optionId"/> (null: no).</summary>
    static async Task AlexAnswers(AnAsk ask, string? optionId) =>
        (await ask.World.Alex.Http.PostAsJsonAsync($"/api/posts/{ask.PostId}/answer", new { optionId })).EnsureSuccessStatusCode();

    [Fact]
    public async Task PermissionRequested_IsOnBehalfOfWhoStartedTheTurn()
    {
        await using var ask = await AnAskInATurnRosaStarted();

        Assert.Equal(ask.World.Rosa.Id, ask.Requested.OnBehalfOf);
    }

    [Fact]
    public async Task PermissionGranted_HasWhoAnsweredAsItsActor()
    {
        await using var ask = await AnAskInATurnRosaStarted();

        await AlexAnswers(ask, "allow");

        Assert.Equal(ask.World.Alex.Id, ask.World.App.Events("PermissionGranted").Single().ActorId);
    }

    [Fact]
    public async Task PermissionGranted_IsCausedByItsRequestInTheSameTurn()
    {
        await using var ask = await AnAskInATurnRosaStarted();

        await AlexAnswers(ask, "allow");

        var granted = ask.World.App.Events("PermissionGranted").Single();
        Assert.Equal((ask.Requested.Position, ask.Requested.Correlation), (granted.Causation, granted.Correlation));
    }

    [Fact]
    public async Task PermissionGranted_IsOnBehalfOfWhoStartedTheTurn()
    {
        await using var ask = await AnAskInATurnRosaStarted();

        await AlexAnswers(ask, "allow");

        Assert.Equal(ask.World.Rosa.Id, ask.World.App.Events("PermissionGranted").Single().OnBehalfOf);
    }

    [Fact]
    public async Task Answer_ToAnAsk_MarksItsPostAnswered()
    {
        await using var ask = await AnAskInATurnRosaStarted();

        await AlexAnswers(ask, "allow");

        using var c = ask.World.App.Sql();
        Assert.Equal("answered", JsonDocument.Parse(c.ExecuteScalar<string>("SELECT meta FROM posts WHERE id=@id", new { id = ask.PostId })!).RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Answer_No_IsRecordedAsPermissionDenied()
    {
        await using var ask = await AnAskInATurnRosaStarted();

        await AlexAnswers(ask, null);

        Assert.Single(ask.World.App.Events("PermissionDenied"));
    }
}
