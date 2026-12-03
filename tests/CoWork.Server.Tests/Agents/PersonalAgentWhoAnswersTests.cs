using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Agents;

/// <summary>Who answers a personal agent's ask: its owner, and nobody else (rule 5). The owner's answer goes back to the agent's runner, once.</summary>
public class PersonalAgentWhoAnswersTests
{
    /// <summary>Alex asks reviewer to do something and its harness asks permission to run ls. Returns the ask as the thread shows it.</summary>
    static async Task<JsonElement> AnAskWaitingForAlex(PersonalAgentWorld w)
    {
        var thread = (await w.Alex.Post(w.Channel, "@reviewer do it")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Conn!.InvokeAsync("RequestPermission", new PermissionRequestMsg(thread, "req1", "Run ls", new[] { new PermissionOption("allow", "Allow once", "allow_once") }));
        var t = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}");
        return t.GetProperty("replies").EnumerateArray().Single(x => x.GetProperty("kind").GetString() == "ask");
    }

    static Task<HttpResponseMessage> Answer(Person who, JsonElement ask) =>
        who.Http.PostAsJsonAsync($"/api/posts/{ask.GetProperty("id").GetInt64()}/answer", new { optionId = "allow" });

    [Fact]
    public async Task Ask_FromAPersonalAgent_IsForItsOwner()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var ask = await AnAskWaitingForAlex(w);

        Assert.Equal(w.Alex.Id, ask.GetProperty("meta").GetProperty("ownerId").GetInt64());
    }

    /// <summary>The web app reads an option's id, name and kind.</summary>
    [Fact]
    public async Task Ask_FromAPersonalAgent_OffersTheHarnessOptionsByIdNameAndKind()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var ask = await AnAskWaitingForAlex(w);

        var opt = ask.GetProperty("meta").GetProperty("options")[0];
        Assert.Equal(("allow", "Allow once", "allow_once"), (opt.GetProperty("id").GetString(), opt.GetProperty("name").GetString(), opt.GetProperty("kind").GetString()));
    }

    [Fact]
    public async Task Answer_BySomeoneOtherThanTheOwner_IsForbidden()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var ask = await AnAskWaitingForAlex(w);

        var r = await Answer(w.Rosa, ask);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Answer_BySomeoneOtherThanTheOwner_IsNotRecorded()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var ask = await AnAskWaitingForAlex(w);

        await Answer(w.Rosa, ask);

        Assert.Equal(0, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type IN ('PermissionGranted','PermissionDenied')"));
    }

    [Fact]
    public async Task Answer_BySomeoneOtherThanTheOwner_DoesNotReachTheRunner()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var ask = await AnAskWaitingForAlex(w);

        await Answer(w.Rosa, ask);

        Assert.False(w.Reviewer.Answers.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Answer_ByTheOwner_ReachesTheRunner()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var ask = await AnAskWaitingForAlex(w);

        (await Answer(w.Alex, ask)).EnsureSuccessStatusCode();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var answer = await w.Reviewer.Answers.Reader.ReadAsync(cts.Token);
        Assert.Equal(("req1", "allow"), (answer.RequestId, answer.OptionId));
    }

    [Fact]
    public async Task Answer_ASecondTime_IsRefused()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var ask = await AnAskWaitingForAlex(w);
        (await Answer(w.Alex, ask)).EnsureSuccessStatusCode();

        var again = await Answer(w.Alex, ask);

        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }
}
