using System.Net.Http.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests;

/// <summary>The story several views' tests start from, told on <see cref="PersonalAgentWorld"/>, and waiting for the views to catch up.</summary>
public static class ReviewerStory
{
    /// <summary>Alex asks reviewer what the repository does; reviewer answers and mentions Rosa; Rosa replies asking it to run `git log -3`;
    /// reviewer asks to; Alex allows it once; it runs and reviewer answers. The views have caught up. Returns the thread.</summary>
    public static async Task<long> TheReviewerStory(this PersonalAgentWorld w)
    {
        var root = (await w.Alex.Post(w.Channel, "@reviewer what does this repository do?")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Say(root, "It's a checkout app. @rosa I can look at the history too.");
        await w.Reviewer.End(root);
        await w.Rosa.Post(w.Channel, "@reviewer can you run git log -3?", root);
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolStart, null, "t1", "bash", "execute", "running"));
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolUpdate, null, "t1", "git log -3"));
        await w.Reviewer.Conn!.InvokeAsync("RequestPermission", new PermissionRequestMsg(root, "req1", "git log -3", new[] { new PermissionOption("once", "Allow once", "allow_once") }));
        long ask;
        using (var c = w.App.Sql()) ask = c.ExecuteScalar<long>("SELECT json_extract(data,'$.postId') FROM events WHERE type='PermissionRequested'");
        (await w.Alex.Http.PostAsJsonAsync($"/api/posts/{ask}/answer", new { optionId = "once" })).EnsureSuccessStatusCode();
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolEnd, null, "t1", null, null, "completed", 12, "00"));
        await w.Reviewer.Say(root, "The last three commits are about the cart.");
        await w.Reviewer.End(root);
        await w.App.SettleViews();
        return root;
    }

    /// <summary>The async projections (audit, unread, agent activity, search) catch up with the log.</summary>
    public static Task SettleViews(this TestApp app) => app.Services.GetRequiredService<ProjectionRunner>().CatchUpAsync();
}
