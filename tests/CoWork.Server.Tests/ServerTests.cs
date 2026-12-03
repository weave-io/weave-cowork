using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests;

public class AuthAndMembershipTests
{
    [Fact]
    public async Task Non_member_cannot_read_post_or_subscribe_to_a_private_channel()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        var priv = await alex.Channel("leads", priv: true);
        Assert.Equal(HttpStatusCode.NotFound, (await rosa.Http.GetAsync($"/api/channels/{priv}/posts")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rosa.Http.PostAsJsonAsync($"/api/channels/{priv}/posts", new { body = "hi" })).StatusCode);

        var hub = rosa.Hub();
        var heard = new List<JsonElement>();
        hub.On<JsonElement>("post-created", p => heard.Add(p));
        await hub.StartAsync();
        await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("Subscribe", priv));
        await alex.Post(priv, "secret");
        await Task.Delay(300);                       // negative check: nothing to wait on
        Assert.Empty(heard);
        // once added, she hears it
        var got = new TaskCompletionSource<JsonElement>();
        hub.On<JsonElement>("post-created", p => got.TrySetResult(p));
        (await alex.Http.PutAsync($"/api/channels/{priv}/members/{rosa.Id}", null)).EnsureSuccessStatusCode();
        await alex.Post(priv, "now you can see this");
        var p = await got.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("now you can see this", p.GetProperty("body").GetString());
        await hub.DisposeAsync();
    }

    [Fact]
    public async Task Only_admin_or_creator_can_manage_a_channel_and_authors_come_from_the_caller()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        var ch = await alex.Channel("checkout-app");
        Assert.Equal(HttpStatusCode.Forbidden, (await rosa.Http.DeleteAsync($"/api/channels/{ch}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await rosa.Http.PatchAsJsonAsync($"/api/channels/{ch}", new { name = "x" })).StatusCode);
        var post = await rosa.Post(ch, "hello");
        Assert.Equal(rosa.Id, post.GetProperty("authorId").GetInt64());
        var own = await rosa.Channel("rosas");
        Assert.Equal(HttpStatusCode.OK, (await rosa.Http.DeleteAsync($"/api/channels/{own}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await rosa.Http.PostAsJsonAsync("/api/invites", new { })).StatusCode);
    }
}
