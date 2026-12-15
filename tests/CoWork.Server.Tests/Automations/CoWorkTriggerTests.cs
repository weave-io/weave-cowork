using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Automations;

/// <summary>The rest of CoWork's own triggers: a reaction on a post, a thread resolved, an ask that waits longer than a time, someone joining
/// the project. Each anywhere in the project or in one channel; "whoever caused it" is who reacted, resolved, is waited for, or joined.</summary>
public class CoWorkTriggerTests
{
    static object Automation(AutomationsWorld w, object trigger, object[]? steps = null, string name = "Look at it", string who = "caused") => new
    {
        name, trigger,
        steps = steps ?? new object[] { new { kind = "giveWork", agentId = w.Fixer.AgentId, instruction = "Look at {post.link}." } },
        whoAnswers = new { kind = who, personId = w.Rosa.Id },
    };

    static Task React(Person p, long post, string emoji) => p.Http.PutAsync($"/api/posts/{post}/reactions/{Uri.EscapeDataString(emoji)}", null);

    [Fact]
    public async Task AReactionWithItsEmoji_GivesTheReactedPostToFixer_ForWhoReacted()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var bug = await w.RosaTurnsOnTriage(Automation(w, new { kind = "reaction", emoji = "🐛" }));
        var post = (await w.Sam.Post(w.CheckoutAppChannel, "Refunds come out a cent short")).GetProperty("id").GetInt64();

        await React(w.Sam, post, "🐛");

        await w.RunsOf(bug);
        var accepted = w.App.Events("TaskAccepted").Single();
        Assert.Equal((post, w.Sam.Id), (accepted.Long("threadId"), accepted.OnBehalfOf));
    }

    [Fact]
    public async Task AReactionWithAnotherEmoji_StartsNothing()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var bug = await w.RosaTurnsOnTriage(Automation(w, new { kind = "reaction", emoji = "🐛" }));
        var post = (await w.Sam.Post(w.CheckoutAppChannel, "Refunds come out a cent short")).GetProperty("id").GetInt64();

        await React(w.Sam, post, "👍");

        await w.Work();
        Assert.Equal(0, w.RunCount(bug));
    }

    [Fact]
    public async Task Save_AReactionOnASignal_IsRefused()
    {
        await using var w = await AutomationsWorld.CheckoutApp();

        var r = await w.Save(w.Rosa, Automation(w, new { kind = "reaction", emoji = "✅" }));

        Assert.Equal("👀, ✅ and 🛑 are signals agents act on. Pick another emoji.", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    /// <summary>Rosa asks fixer in #checkout-app; fixer resolves the thread. Returns the thread.</summary>
    static async Task<long> FixerResolvesAThread(AutomationsWorld w)
    {
        var thread = (await w.Rosa.Post(w.CheckoutAppChannel, "@fixer check the refund totals")).GetProperty("id").GetInt64();
        await w.Fixer.NextDelivery();
        await McpCall.Tool(w.App, w.Fixer.Token, "cowork_resolve_thread", new { summary = "Totals round once now." }, thread);
        await w.Fixer.End(thread);
        return thread;
    }

    [Fact]
    public async Task AThreadResolved_StartsARunOnItsRoot()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var notes = await w.RosaTurnsOnTriage(Automation(w, new { kind = "resolved" },
            [new { kind = "post", channelId = w.Deploys, text = "Resolved: {post.link}" }], name: "Resolved threads"));

        var thread = await FixerResolvesAThread(w);

        var started = (await w.RunsOf(notes)).First(e => e.Type == "RunStarted");
        Assert.Equal(thread, started.Long("postId"));
    }

    [Fact]
    public async Task AThreadOneOfItsOwnRunsWorkedIn_IsSkippedWhenResolved()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var again = await w.RosaTurnsOnTriage(Automation(w, new { kind = "resolved" }));
        var thread = await FixerResolvesAThread(w);
        await w.RunsOf(again);
        await w.Fixer.NextDelivery();

        await McpCall.Tool(w.App, w.Fixer.Token, "cowork_resolve_thread", new { summary = "Looked again." }, thread);

        Assert.Equal(new Dictionary<long, string> { [1] = "finished", [2] = "skipped" }, await w.RunStates(again, 2));
    }

    /// <summary>scout: a second agent, enrolled and connected, enabled in Checkout app when <paramref name="enabled"/>.</summary>
    static async Task<FakeRunner> Scout(AutomationsWorld w, bool enabled = true)
    {
        var scout = await FakeRunner.Enrol(w.App, w.Alex, "scout");
        await scout.Connect();
        if (enabled) (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/agents/{scout.AgentId}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();
        return scout;
    }

    [Fact]
    public async Task AThreadResolvedByTheAgentItNames_StartsARun()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var notes = await w.RosaTurnsOnTriage(Automation(w, new { kind = "resolved", resolvedBy = w.Fixer.AgentId }, [new { kind = "post", channelId = w.Deploys, text = "Fixed" }], name: "Fixes"));

        await FixerResolvesAThread(w);

        Assert.Contains(await w.RunsOf(notes), e => e.Type == "RunStarted");
    }

    [Fact]
    public async Task AThreadResolvedByAnotherAgent_StartsNothing()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        await using var scout = await Scout(w);
        var notes = await w.RosaTurnsOnTriage(Automation(w, new { kind = "resolved", resolvedBy = scout.AgentId }, [new { kind = "post", channelId = w.Deploys, text = "Scouted" }], name: "Scouted"));

        await FixerResolvesAThread(w);

        await w.Work();
        Assert.Equal(0, w.RunCount(notes));
    }

    [Fact]
    public async Task Save_AThreadResolvedByAnAgentNotInTheProject_IsRefused()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        await using var scout = await Scout(w, enabled: false);

        var r = await w.Save(w.Rosa, Automation(w, new { kind = "resolved", resolvedBy = scout.AgentId }, [new { kind = "post", channelId = w.Deploys, text = "Scouted" }]));

        Assert.Equal("Pick an agent enabled in this project, or any agent.", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task AReactionOnAPostItsOwnRunMade_IsSkipped()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var flag = await w.RosaTurnsOnTriage(Automation(w, new { kind = "reaction", emoji = "🐛" }, [new { kind = "post", channelId = w.CheckoutAppChannel, text = "Someone flagged a bug." }], name: "Flag"));
        var post = (await w.Sam.Post(w.CheckoutAppChannel, "Refunds come out a cent short")).GetProperty("id").GetInt64();
        await React(w.Sam, post, "🐛");
        await w.RunsOf(flag);
        var flagged = w.App.Sql().ExecuteScalar<long>("SELECT id FROM posts WHERE author_id=@flag", new { flag });

        await React(w.Sam, flagged, "🐛");

        Assert.Equal(new Dictionary<long, string> { [1] = "finished", [2] = "skipped" }, await w.RunStates(flag, 2));
    }

    [Fact]
    public async Task AnApprovalThatWaitsLongerThanItsTime_StartsARun_ForWhoItWaitsFor()
    {
        var clock = new MovableClock();
        await using var w = await AutomationsWorld.CheckoutApp(clock: clock);
        var digest = await w.RosaTurnsOnTriage(w.Digest(clock.GetUtcNow().AddMinutes(2).ToString("HH:mm")));
        var nudge = await w.RosaTurnsOnTriage(Automation(w, new { kind = "waiting", waitMinutes = 60 },
            [new { kind = "post", channelId = w.Deploys, text = "Still waiting: {post.link}" }], name: "Nudge"));
        clock.Pass(TimeSpan.FromMinutes(3)); await w.Work();
        var prompt = await w.Fixer.NextDelivery();
        await w.Fixer.Say(prompt.ThreadId, "Shipped: saved cards."); await w.Fixer.End(prompt.ThreadId);
        await Wait.For(() => w.App.Events("ApprovalAsked").FirstOrDefault(), "the approval");
        clock.Pass(TimeSpan.FromMinutes(61));

        await w.Work();

        var started = (await w.RunsOf(nudge)).First(e => e.Type == "RunStarted");
        Assert.Equal(w.Rosa.Id, started.Long("forId"));
    }

    [Fact]
    public async Task AnApprovalAnsweredInTime_StartsNothing()
    {
        var clock = new MovableClock();
        await using var w = await AutomationsWorld.CheckoutApp(clock: clock);
        await w.RosaTurnsOnTriage(w.Digest(clock.GetUtcNow().AddMinutes(2).ToString("HH:mm")));
        var nudge = await w.RosaTurnsOnTriage(Automation(w, new { kind = "waiting", waitMinutes = 60 }, [new { kind = "post", channelId = w.Deploys, text = "Still waiting" }], name: "Nudge"));
        clock.Pass(TimeSpan.FromMinutes(3)); await w.Work();
        var prompt = await w.Fixer.NextDelivery();
        await w.Fixer.Say(prompt.ThreadId, "Shipped."); await w.Fixer.End(prompt.ThreadId);
        var card = (await Wait.For(() => w.App.Events("ApprovalAsked").FirstOrDefault(), "the approval")).Long("postId");
        (await w.Rosa.Http.PostAsJsonAsync($"/api/approvals/{card}/answer", new { answer = "no" })).EnsureSuccessStatusCode();
        clock.Pass(TimeSpan.FromMinutes(61));

        await w.Work();

        Assert.Equal(0, w.RunCount(nudge));
    }

    [Fact]
    public async Task SomeoneJoiningTheProject_OpensAThreadSayingSo_AndFixerWelcomesThem()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var welcome = await w.RosaTurnsOnTriage(Automation(w, new { kind = "joined", channelId = w.CheckoutAppChannel },
            [new { kind = "giveWork", agentId = w.Fixer.AgentId, instruction = "Welcome {person.name} to the project." }], name: "Welcome"));

        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{w.Jo.Id}", new { role = "member" })).EnsureSuccessStatusCode();

        var started = (await w.RunsOf(welcome)).First(e => e.Type == "RunStarted");
        Assert.Equal(("Jo joined Checkout app", w.Jo.Id), (w.App.Sql().ExecuteScalar<string>("SELECT body FROM posts WHERE id=@t", new { t = started.Long("threadId") }), started.Long("forId")));
    }

    /// <summary>Live check, 15 December 2026: fixer was told "Welcome «Sam»", the marking for a webhook sender's content; a member's own name isn't that.</summary>
    [Fact]
    public async Task SomeoneJoiningTheProject_NamesThemInTheInstruction_Unmarked()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        await w.RosaTurnsOnTriage(Automation(w, new { kind = "joined", channelId = w.CheckoutAppChannel },
            [new { kind = "giveWork", agentId = w.Fixer.AgentId, instruction = "Welcome {person.name} to the project." }], name: "Welcome"));

        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{w.Jo.Id}", new { role = "member" })).EnsureSuccessStatusCode();

        Assert.Contains(">Welcome Jo to the project.</cowork-message>", (await w.Fixer.NextDelivery()).Text);
    }

    [Fact]
    public async Task TryIt_OnJoinings_LeavesOutNewRoles()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{w.Jo.Id}", new { role = "member" })).EnsureSuccessStatusCode();
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{w.Jo.Id}", new { role = "lead" })).EnsureSuccessStatusCode();

        var r = await (await w.Rosa.Http.PostAsJsonAsync($"/api/projects/{w.Project}/automations/replay", Automation(w, new { kind = "joined", channelId = w.CheckoutAppChannel }))).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Single(r.GetProperty("items").EnumerateArray(), i => i.GetProperty("what").GetString() == "Jo joined");
    }

    [Fact]
    public async Task SomeoneGettingANewRole_IsntJoining()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var welcome = await w.RosaTurnsOnTriage(Automation(w, new { kind = "joined", channelId = w.CheckoutAppChannel }, name: "Welcome"));

        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{w.Sam.Id}", new { role = "lead" })).EnsureSuccessStatusCode();

        await w.Work();
        Assert.Equal(0, w.RunCount(welcome));
    }

    [Fact]
    public async Task ATriggerAnywhereInTheProject_FailsTheStep_WhenTheAgentCantSeeTheChannel()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var bug = await w.RosaTurnsOnTriage(Automation(w, new { kind = "reaction", emoji = "🐛" }));
        var incidents = await w.Rosa.Channel("incidents", priv: true);
        (await w.Rosa.Http.PutAsJsonAsync($"/api/channels/{incidents}/project", new { projectId = w.Project })).EnsureSuccessStatusCode();
        var post = (await w.Rosa.Post(incidents, "Checkout is down")).GetProperty("id").GetInt64();

        await React(w.Rosa, post, "🐛");

        var failed = (await w.RunsOf(bug)).Single(e => e.Type == "RunFailed");
        Assert.Equal("fixer can't see #incidents", failed.Str("reason"));
    }

    [Fact]
    public async Task TryIt_OnReactions_ShowsTheRunsTheyWouldHaveStarted()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var post = (await w.Sam.Post(w.CheckoutAppChannel, "Refunds come out a cent short")).GetProperty("id").GetInt64();
        await React(w.Sam, post, "🐛");
        await React(w.Sam, post, "👍");

        var r = await (await w.Rosa.Http.PostAsJsonAsync($"/api/projects/{w.Project}/automations/replay", Automation(w, new { kind = "reaction", emoji = "🐛" }))).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal((1, 1), (r.GetProperty("runs").GetInt32(), r.GetProperty("didntMatch").GetInt32()));
    }
}
