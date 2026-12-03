using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Microsoft.Extensions.DependencyInjection;
using CoWork.Server;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests;

/// <summary>The first new views (round 3 of docs/build/brief-4.md): audit, unread counts, the mentions inbox, agent activity; their checkpoints and rebuilds.</summary>
public class RoundThreeTests
{
    static async Task<(TestApp app, Person alex, Person rosa, long ch, FakeRunner runner)> World()
    {
        var (app, alex, rosa, ch, runner) = await PersonalAgentWorld.ReviewerInCheckoutApp();
        return (app, alex, rosa, ch, runner);
    }

    static ProjectionRunner Views(TestApp app) => app.Services.GetRequiredService<ProjectionRunner>();
    static IEventStore Store(TestApp app) => app.Services.GetRequiredService<IEventStore>();
    static Task Settle(TestApp app) => Views(app).CatchUpAsync();
    static string[] Tables(params IAsyncProjection[] ps) => ps.SelectMany(p => p.Tables).ToArray();

    /// <summary>Alex asks reviewer something; reviewer greets Rosa; Rosa asks for `git log -3`; Alex allows it once; it runs.</summary>
    static async Task<long> TheStory(TestApp app, Person alex, Person rosa, long ch, FakeRunner runner)
    {
        var root = (await alex.Post(ch, "@reviewer what does this repository do?")).GetProperty("id").GetInt64();
        await runner.NextDelivery();
        await runner.Say(root, "It's a checkout app. @rosa I can look at the history too.");
        await runner.End(root);
        await rosa.Post(ch, "@reviewer can you run git log -3?", root);
        await runner.NextDelivery();
        await runner.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolStart, null, "t1", "bash", "execute", "running"));
        await runner.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolUpdate, null, "t1", "git log -3"));
        await runner.Conn!.InvokeAsync("RequestPermission", new PermissionRequestMsg(root, "req1", "git log -3", new[] { new PermissionOption("once", "Allow once", "allow_once") }));
        using (var c = app.Sql())
        {
            var postId = c.ExecuteScalar<long>("SELECT json_extract(data,'$.postId') FROM events WHERE type='PermissionRequested'");
            (await alex.Http.PostAsJsonAsync($"/api/posts/{postId}/answer", new { optionId = "once" })).EnsureSuccessStatusCode();
        }
        await runner.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolEnd, null, "t1", null, null, "completed", 12, "00"));
        await runner.Say(root, "The last three commits are about the cart.");
        await runner.End(root);
        await Settle(app);
        return root;
    }

    static async Task<JsonElement> Audit(Person p, string query = "") => await p.Http.GetFromJsonAsync<JsonElement>("/api/audit" + query);
    static string[] Sentences(JsonElement audit) => audit.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("sentence").GetString()!).ToArray();

    [Fact]
    public async Task The_audit_tells_who_asked_who_allowed_and_where_it_ran_from_the_causation_chain()
    {
        var (app, alex, rosa, ch, runner) = await World();
        using var _a = app; await using var _b = runner;
        await TheStory(app, alex, rosa, ch, runner);
        var all = Sentences(await Audit(alex));
        Assert.Contains("Rosa replied in a thread in #checkout-app, mentioning reviewer.", all);
        Assert.Contains("Alex posted in #checkout-app, mentioning reviewer.", all);
        Assert.Contains("Rosa joined with an invite link from Alex.", all);                      // one sign-up is one sentence
        Assert.DoesNotContain(all, s => s.Contains("used an invite link"));
        Assert.DoesNotContain(all, s => s.Contains("what does this repository do"));           // what people say is not in the audit

    }

    [Fact]
    public async Task Unread_counts_follow_what_others_wrote_and_what_a_person_has_read_and_a_mention_lands_in_the_inbox()
    {
        var (app, alex, rosa, ch, runner) = await World();
        using var _a = app; await using var _b = runner;
        await alex.Post(ch, "Morning everyone");
        await TheStory(app, alex, rosa, ch, runner);                       // reviewer says "@rosa" in its first answer
        async Task<JsonElement> Unread(Person p) => await p.Http.GetFromJsonAsync<JsonElement>("/api/unread");
        var before = await Unread(rosa);
        // Alex: "Morning", the mention post (and Rosa's own are hers); reviewer's two answers (the first one is segment 0 of two posts)
        Assert.True(before.GetProperty("channels").GetProperty(ch.ToString()).GetInt64() >= 3);
        Assert.Equal(1, before.GetProperty("mentions").GetInt64());
        var inbox = await rosa.Http.GetFromJsonAsync<JsonElement>("/api/mentions");
        Assert.Single(inbox.EnumerateArray());
        Assert.Contains("@rosa I can look at the history too.", inbox[0].GetProperty("excerpt").GetString());
        Assert.Equal("checkout-app", inbox[0].GetProperty("channelName").GetString());
        Assert.True(inbox[0].GetProperty("unread").GetBoolean());
        Assert.Empty((await alex.Http.GetFromJsonAsync<JsonElement>("/api/mentions")).EnumerateArray());      // nobody mentioned Alex

        // reading writes ChannelRead on her own stream, once; nothing new, nothing written
        (await rosa.Http.PostAsync($"/api/channels/{ch}/read", null)).EnsureSuccessStatusCode();
        (await rosa.Http.PostAsync($"/api/channels/{ch}/read", null)).EnsureSuccessStatusCode();
        using (var c = app.Sql())
        {
            var reads = c.Query<(string Stream, long? Actor)>("SELECT stream_id, actor_id FROM events WHERE type='ChannelRead'").ToList();
            Assert.Equal((new[] { ($"person-{rosa.Id}", (long?)rosa.Id) }), reads.ToArray());
        }
        var after = await Unread(rosa);
        Assert.False(after.GetProperty("channels").TryGetProperty(ch.ToString(), out _));
        Assert.Equal(0, after.GetProperty("mentions").GetInt64());
        Assert.False((await rosa.Http.GetFromJsonAsync<JsonElement>("/api/mentions"))[0].GetProperty("unread").GetBoolean());

        // a new message by Alex that mentions her: one unread, one mention; her own messages never count for her
        await alex.Post(ch, "@rosa lunch?");
        await rosa.Post(ch, "yes");
        await Settle(app);
        var again = await Unread(rosa);
        Assert.Equal(1, again.GetProperty("channels").GetProperty(ch.ToString()).GetInt64());
        Assert.Equal(1, again.GetProperty("mentions").GetInt64());
        Assert.Equal(2, (await rosa.Http.GetFromJsonAsync<JsonElement>("/api/mentions")).GetArrayLength());
        // Alex sees Rosa's "yes" and reviewer's answers as unread, not his own words
        Assert.True((await Unread(alex)).GetProperty("channels").GetProperty(ch.ToString()).GetInt64() >= 1);

        // someone who joins later, and someone who isn't in a private channel, have nothing from before
        var sam = await app.Join(alex, "sam", "Sam");       // asking for the counts is enough: they are brought up to date first
        Assert.Empty((await Unread(sam)).GetProperty("channels").EnumerateObject());
        var secret = await alex.Channel("leads", priv: true);
        await alex.Post(secret, "private words"); await rosa.Http.PostAsync($"/api/channels/{ch}/read", null);
        await Settle(app);
        Assert.False((await Unread(rosa)).GetProperty("channels").TryGetProperty(secret.ToString(), out _));
        (await alex.Http.PutAsync($"/api/channels/{secret}/members/{rosa.Id}", null)).EnsureSuccessStatusCode();
        await Settle(app);
        Assert.False((await Unread(rosa)).GetProperty("channels").TryGetProperty(secret.ToString(), out _));           // added later: earlier words weren't written for her
        await alex.Post(secret, "welcome Rosa"); await Settle(app);
        Assert.Equal(1, (await Unread(rosa)).GetProperty("channels").GetProperty(secret.ToString()).GetInt64());
        // a deleted message stops counting
        var gone = (await alex.Post(ch, "oops")).GetProperty("id").GetInt64(); await Settle(app);
        var n = (await Unread(rosa)).GetProperty("channels").GetProperty(ch.ToString()).GetInt64();
        (await alex.Http.DeleteAsync($"/api/posts/{gone}")).EnsureSuccessStatusCode(); await Settle(app);
        Assert.Equal(n - 1, (await Unread(rosa)).GetProperty("channels").TryGetProperty(ch.ToString(), out var v) ? v.GetInt64() : 0);
    }

    [Fact]
    public async Task A_message_redacted_or_a_channel_deleted_leaves_the_inbox_and_the_audit_without_the_words()
    {
        var (app, alex, rosa, ch, runner) = await World();
        using var _a = app; await using var _b = runner;
        var mention = (await alex.Post(ch, "@rosa the password is hunter2")).GetProperty("id").GetInt64(); await Settle(app);
        Assert.Contains("hunter2", (await rosa.Http.GetFromJsonAsync<JsonElement>("/api/mentions"))[0].GetProperty("excerpt").GetString());
        (await alex.Http.PostAsync($"/api/posts/{mention}/redact", null)).EnsureSuccessStatusCode(); await Settle(app);
        Assert.Equal("[redacted]", (await rosa.Http.GetFromJsonAsync<JsonElement>("/api/mentions"))[0].GetProperty("excerpt").GetString());
        Assert.Contains("Alex redacted a message in #checkout-app.", Sentences(await Audit(alex)));
        (await alex.Http.DeleteAsync($"/api/channels/{ch}")).EnsureSuccessStatusCode(); await Settle(app);
        Assert.Empty((await rosa.Http.GetFromJsonAsync<JsonElement>("/api/mentions")).EnumerateArray());
        Assert.Contains("Alex deleted #checkout-app.", Sentences(await Audit(alex)));              // the audit keeps the fact, and the name
    }

}
