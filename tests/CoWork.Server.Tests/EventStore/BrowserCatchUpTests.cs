using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.EventStore;

/// <summary>
/// Browsers and the log: live messages carry the position of their event, bootstrap says where the log is, and a browser that reconnects
/// catches up from the position it had seen, with exactly what it missed in the channels it may see.
/// </summary>
public class BrowserCatchUpTests
{
    static IEventStore StoreOf(TestApp app) => app.Services.GetRequiredService<IEventStore>();

    sealed record ABrowserThatWasAway(PersonalAgentWorld World, long Seen) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => World.DisposeAsync();
    }

    /// <summary>Rosa's browser has seen everything up to Alex's mention of reviewer; while it was away reviewer started answering ("Hello"),
    /// called a tool and asked to run something, and Alex posted in #leads, a private channel Rosa isn't in.</summary>
    static async Task<ABrowserThatWasAway> RosasBrowserAwayWhileReviewerAnswered()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var leads = await w.Alex.Channel("leads", priv: true);
        var root = (await w.Alex.Post(w.Channel, "@reviewer hi")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        var seen = StoreOf(w.App).Head();
        await w.Reviewer.Say(root, "Hello");
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolStart, null, "t1", "read", "read", "running"));
        await w.Reviewer.Conn!.InvokeAsync("RequestPermission", new PermissionRequestMsg(root, "r1", "run ls", new[] { new PermissionOption("allow", "Allow once", "allow_once") }));
        await w.Alex.Post(leads, "secret plans");
        return new ABrowserThatWasAway(w, seen);
    }

    static async Task<JsonElement> CatchUp(Person who, long from)
    {
        var hub = who.Hub(); await hub.StartAsync();
        try { return await hub.InvokeAsync<JsonElement>("CatchUp", from); }
        finally { await hub.DisposeAsync(); }
    }

    static List<JsonElement> Messages(JsonElement caughtUp, string name) =>
        caughtUp.GetProperty("messages").EnumerateArray().Where(m => m.GetProperty("name").GetString() == name).ToList();

    [Fact]
    public async Task LiveMessage_ForANewPost_CarriesThePositionOfItsEventAndThePost()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var hub = w.Rosa.Hub(); var got = new List<(string Name, JsonElement Payload)>();
        void Hear(string name) => hub.On<JsonElement>(name, p => { lock (got) got.Add((name, p.Clone())); });
        Hear("post-created"); Hear("post-updated"); Hear("thread-updated");
        await hub.StartAsync();

        await w.Alex.Post(w.Channel, "@reviewer hi");

        await Wait.For(() => { lock (got) return got.Any(g => g.Name == "thread-updated") ? got : null; });
        await hub.DisposeAsync();
        var (first, payload) = got[0];
        Assert.Equal("post-created", first);
        // the post's position is the last event that changed it: here reviewer's 👀, recorded in the same append, so at least the post's own event
        Assert.True(payload.GetProperty("at").GetInt64() > 0 && payload.GetProperty("position").GetInt64() >= payload.GetProperty("at").GetInt64());
    }

    [Fact]
    public async Task Bootstrap_SaysTheHeadOfTheLogSoABrowserKnowsWhereToCatchUpFrom()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.Alex.Post(w.Channel, "@reviewer hi");

        var boot = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap");

        Assert.Equal(StoreOf(w.App).Head(), boot.GetProperty("position").GetInt64());
    }

    [Fact]
    public async Task CatchUp_FromWhereTheBrowserLeftOff_IsNotTruncated()
    {
        await using var b = await RosasBrowserAwayWhileReviewerAnswered();

        var r = await CatchUp(b.World.Rosa, b.Seen);

        Assert.False(r.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task CatchUp_FromWhereTheBrowserLeftOff_SendsThePostsItMissedInOrder()
    {
        await using var b = await RosasBrowserAwayWhileReviewerAnswered();

        var r = await CatchUp(b.World.Rosa, b.Seen);

        Assert.Equal(new[] { "text", "tool", "ask" }, Messages(r, "post-upsert").Select(m => m.GetProperty("payload").GetProperty("kind").GetString()));
    }

    [Fact]
    public async Task CatchUp_FromWhereTheBrowserLeftOff_SendsTheAnswerAsItIsNow()
    {
        await using var b = await RosasBrowserAwayWhileReviewerAnswered();

        var r = await CatchUp(b.World.Rosa, b.Seen);

        Assert.Equal("Hello", Messages(r, "post-upsert")[0].GetProperty("payload").GetProperty("body").GetString());
    }

    [Fact]
    public async Task CatchUp_FromWhereTheBrowserLeftOff_SendsOneThreadUpdate()
    {
        await using var b = await RosasBrowserAwayWhileReviewerAnswered();

        var r = await CatchUp(b.World.Rosa, b.Seen);

        Assert.Single(Messages(r, "thread-updated"));
    }

    [Fact]
    public async Task CatchUp_FromWhereTheBrowserLeftOff_LeavesOutChannelsThePersonMayNotSee()
    {
        await using var b = await RosasBrowserAwayWhileReviewerAnswered();

        var r = await CatchUp(b.World.Rosa, b.Seen);

        Assert.DoesNotContain("secret plans", r.GetRawText());
    }

    [Fact]
    public async Task CatchUp_ByAMemberOfAPrivateChannel_SendsItsPosts()
    {
        await using var b = await RosasBrowserAwayWhileReviewerAnswered();

        var r = await CatchUp(b.World.Alex, b.Seen);

        Assert.Contains("secret plans", r.GetRawText());
    }

    [Fact]
    public async Task CatchUp_FromWhereTheBrowserLeftOff_SaysTheHeadOfTheLog()
    {
        await using var b = await RosasBrowserAwayWhileReviewerAnswered();

        var r = await CatchUp(b.World.Rosa, b.Seen);

        Assert.Equal(StoreOf(b.World.App).Head(), r.GetProperty("head").GetInt64());
    }

    [Fact]
    public async Task CatchUp_FromTheHead_SendsNothing()
    {
        await using var b = await RosasBrowserAwayWhileReviewerAnswered();
        var head = (await CatchUp(b.World.Rosa, b.Seen)).GetProperty("head").GetInt64();

        var again = await CatchUp(b.World.Rosa, head);

        Assert.Empty(again.GetProperty("messages").EnumerateArray());
    }

    /// <summary>A browser ahead of the server (the database was reset) is told to start afresh.</summary>
    [Fact]
    public async Task CatchUp_FromAheadOfTheServer_IsTruncated()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var r = await CatchUp(w.Rosa, 99999999L);

        Assert.True(r.GetProperty("truncated").GetBoolean());
    }
}
