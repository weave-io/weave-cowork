using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.EventStore;

/// <summary>A view that is behind the log catches up in the background, without anyone asking, and the browsers are told their views changed.</summary>
public class BackgroundCatchUpTests
{
    [Fact]
    public async Task Post_TellsABrowserItsViewsChanged()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var changed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var hub = w.Rosa.Hub(); hub.On<JsonElement>("views-changed", _ => changed.TrySetResult(true));
        await hub.StartAsync();

        await w.Alex.Post(w.Channel, "hello Rosa");

        Assert.True(await changed.Task.WaitAsync(TimeSpan.FromSeconds(15)), "the browser hears that its views changed");
        await hub.DisposeAsync();
    }

    [Fact]
    public async Task UnreadView_BehindTheLog_CatchesUpInTheBackground()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        async Task<JsonElement> Unread() => (await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/unread")).GetProperty("channels");

        await w.Alex.Post(w.Channel, "hello Rosa");

        await Wait.Until(async () => (await Unread()).TryGetProperty(w.Channel.ToString(), out _), "Rosa's unread count for #checkout-app");
        Assert.Equal(1, (await Unread()).GetProperty(w.Channel.ToString()).GetInt64());
    }
}
