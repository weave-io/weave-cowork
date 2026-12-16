using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Agents;

/// <summary>
/// What an agent reads from a thread (privacy, 16 December 2026): anyone who can talk to an agent can ask it what it has read, and everyone who
/// sees the thread reads what it writes, so in a thread it reads only channels that all of them may see. In a direct message, what that person
/// may see, combined with its own.
/// cowork_read_channel, cowork_search and the canvas and document reads keep to it, and a refusal never says whether the channel exists.
/// </summary>
public class ReadsWhatEveryoneWhoCanTalkSeesTests
{
    /// <summary>The researcher in Checkout app (Rosa and Sam). Rosa made the private #payments-incident (Sam isn't in it), added the researcher
    /// and said what went wrong there; she told the researcher something of her own in their direct message; then Sam asked the researcher in
    /// #checkout-app.</summary>
    sealed record SamsThread(ResearcherThread T, ResearcherThread RosasDirectMessage) : IAsyncDisposable
    {
        public Task<(string Text, bool Error)> Tool(string name, object args) => McpCall.Tool(T.W.App, T.Token, name, args);
        public Task<(string Text, bool Error)> InRosasDirectMessage(string name, object args) => McpCall.Tool(T.W.App, RosasDirectMessage.Token, name, args);

        public static async Task<SamsThread> AfterRosasIncidentAndHerDirectMessage()
        {
            var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 3);
            var incident = (await (await w.Rosa.Http.PostAsJsonAsync("/api/channels", new { name = "payments-incident", isPrivate = true, projectId = w.ProjectId }))
                .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
            (await w.Rosa.Http.PutAsync($"/api/channels/{incident}/members/{w.ResearcherId}", null)).EnsureSuccessStatusCode();
            await w.Rosa.Post(incident, "Northwind is charged twice on every card retry.");
            var dm = await w.DirectMessage(w.Rosa, "My salary review with Alex is on Friday.");
            var sams = await ResearcherThread.StartedBy(x => x.Sam, "@researcher what's going on in #payments-incident?", w);
            return new(sams, dm);
        }

        public async ValueTask DisposeAsync() { await RosasDirectMessage.Box.DisposeAsync(); await T.DisposeAsync(); }
    }

    // ---- cowork_read_channel ----

    [Fact]
    public async Task ReadChannel_OfAPrivateChannelNotEveryoneWhoCanTalkToItSees_IsRefused()
    {
        await using var s = await SamsThread.AfterRosasIncidentAndHerDirectMessage();

        var refused = await s.Tool("cowork_read_channel", new { channel = "#payments-incident" });

        Assert.Equal(("#payments-incident isn't available here: researcher reads only channels everyone who can talk to it or read it in this thread may see.", true), refused);
    }

    [Fact]
    public async Task ReadChannel_OfAChannelThatDoesNotExist_IsRefusedInTheSameWords()
    {
        await using var s = await SamsThread.AfterRosasIncidentAndHerDirectMessage();

        var refused = await s.Tool("cowork_read_channel", new { channel = "#payments-incidents" });

        Assert.Equal(("#payments-incidents isn't available here: researcher reads only channels everyone who can talk to it or read it in this thread may see.", true), refused);
    }

    [Fact]
    public async Task ReadChannel_OfThatPrivateChannel_InADirectMessageWithSomeoneInIt_ReadsIt()
    {
        await using var s = await SamsThread.AfterRosasIncidentAndHerDirectMessage();

        var (read, error) = await s.InRosasDirectMessage("cowork_read_channel", new { channel = "#payments-incident" });

        Assert.Equal((false, true), (error, read.Contains("Rosa: Northwind is charged twice on every card retry.")));
    }

    [Fact]
    public async Task ReadChannel_OfSomeoneElsesDirectMessageWithTheAgent_IsRefused()
    {
        await using var s = await SamsThread.AfterRosasIncidentAndHerDirectMessage();

        var refused = await s.Tool("cowork_read_channel", new { threadId = s.RosasDirectMessage.Thread });

        Assert.Equal(($"Thread {s.RosasDirectMessage.Thread} isn't available here: researcher reads only channels everyone who can talk to it or read it in this thread may see.", true), refused);
    }

    [Fact]
    public async Task ReadChannel_OfAThreadThatDoesNotExist_IsRefusedInTheSameWords()
    {
        await using var s = await SamsThread.AfterRosasIncidentAndHerDirectMessage();

        var refused = await s.Tool("cowork_read_channel", new { threadId = 9999 });

        Assert.Equal(("Thread 9999 isn't available here: researcher reads only channels everyone who can talk to it or read it in this thread may see.", true), refused);
    }

    /// <summary>reviewer, Alex's personal agent, takes work only from Alex in Checkout app (Rosa and Sam see #checkout-app too). Alex has a
    /// private #leads with reviewer in it and asks reviewer in #checkout-app: only Alex can talk to it there, but everyone in #checkout-app reads
    /// what it writes.</summary>
    static async Task<(ProjectWorld W, long Thread)> AlexsOwnerOnlyAgentInCheckoutAppAndHisPrivateLeads()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");
        var leads = await w.Alex.Channel("leads", priv: true);
        (await w.Alex.Http.PutAsync($"/api/channels/{leads}/members/{w.Reviewer.AgentId}", null)).EnsureSuccessStatusCode();
        await w.Alex.Post(leads, "The Q4 budget for refunds is 40k.");
        var thread = (await w.Alex.Post(w.Channel, "@reviewer what's in #leads?")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        return (w, thread);
    }

    [Fact]
    public async Task ReadChannel_OfItsOwnersPrivateChannel_InAThreadOthersSee_IsRefused()
    {
        var (w, thread) = await AlexsOwnerOnlyAgentInCheckoutAppAndHisPrivateLeads();
        await using var _ = w;

        var refused = await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_read_channel", new { channel = "#leads" }, thread);

        Assert.Equal(("#leads isn't available here: reviewer reads only channels everyone who can talk to it or read it in this thread may see.", true), refused);
    }

    [Fact]
    public async Task Search_ForWhatItsOwnersPrivateChannelSays_InAThreadOthersSee_FindsNothing()
    {
        var (w, thread) = await AlexsOwnerOnlyAgentInCheckoutAppAndHisPrivateLeads();
        await using var _ = w;

        var (found, _) = await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_search", new { query = "Q4 budget" }, thread);

        Assert.Equal("Nothing found for \"Q4 budget\" in what reviewer may see.", found);
    }

    // ---- cowork_search ----

    [Fact]
    public async Task Search_ForWordsFromAPrivateChannelNotEveryoneWhoCanTalkToItSees_FindsNothing()
    {
        await using var s = await SamsThread.AfterRosasIncidentAndHerDirectMessage();

        var (found, _) = await s.Tool("cowork_search", new { query = "Northwind" });

        Assert.Equal("Nothing found for \"Northwind\" in what researcher may see.", found);
    }

    [Fact]
    public async Task Search_ForWordsFromSomeoneElsesDirectMessageWithTheAgent_FindsNothing()
    {
        await using var s = await SamsThread.AfterRosasIncidentAndHerDirectMessage();

        var (found, _) = await s.Tool("cowork_search", new { query = "salary review" });

        Assert.Equal("Nothing found for \"salary review\" in what researcher may see.", found);
    }

    [Fact]
    public async Task Search_InADirectMessage_FindsWhatThatPersonAndTheAgentBothSee()
    {
        await using var s = await SamsThread.AfterRosasIncidentAndHerDirectMessage();

        var (found, _) = await s.InRosasDirectMessage("cowork_search", new { query = "Northwind" });

        Assert.Contains("Northwind is charged twice", found);
    }

    // ---- canvases and documents ----

    [Fact]
    public async Task CanvasRead_OfACanvasInSomeoneElsesDirectMessage_IsRefusedAsIfItWerentThere()
    {
        await using var s = await SamsThread.AfterRosasIncidentAndHerDirectMessage();
        var plan = s.T.W.App.Services.GetRequiredService<Canvases>().Open(s.RosasDirectMessage.Thread, new CanvasActor(s.T.W.Rosa.Id), "plan",
            JsonSerializer.SerializeToNode(new { name = "Friday" })!, "Friday",
            JsonSerializer.SerializeToNode(new { steps = new[] { new { text = "Ask for a raise", owner = "rosa", done = false } } })).CanvasId;

        var refused = await s.Tool("cowork_canvas_read", new { canvasId = plan });

        Assert.Equal(($"There's no canvas {plan} in a channel researcher takes part in.", true), refused);
    }

    [Fact]
    public async Task DocRead_OfADocumentInSomeoneElsesDirectMessage_IsRefusedAsIfItWerentThere()
    {
        await using var s = await SamsThread.AfterRosasIncidentAndHerDirectMessage();
        var doc = s.T.W.App.Services.GetRequiredService<Canvases>().Open(s.RosasDirectMessage.Thread, new CanvasActor(s.T.W.Rosa.Id), DocumentCanvas.Id,
            JsonSerializer.SerializeToNode(new { format = "markdown", source = new { kind = "cowork" }, text = "# Friday\n\nAsk for a raise.\n" }), "Friday").CanvasId;

        var (text, error) = await s.Tool(DocumentTools.ReadTool, new { canvasId = doc });

        Assert.Equal((true, false), (error, text.Contains("raise")));
    }
}
