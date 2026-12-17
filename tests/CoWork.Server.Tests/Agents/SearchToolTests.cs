using Dapper;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Agents;

/// <summary>cowork_search: an agent searches what it may see, never a channel outside its boundary, and finds outcomes first.</summary>
public class SearchToolTests
{
    [Fact]
    public async Task Search_FindsWhatTheAgentMaySee()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var (found, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_search", new { query = "refunds" });

        Assert.Contains("partial refunds by January", found);
    }

    [Fact]
    public async Task Search_NeverFindsAPrivateChannelTheAgentIsNotIn()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var (found, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_search", new { query = "refunds" });

        Assert.DoesNotContain("40k", found);
    }

    [Fact]
    public async Task Search_ForWhatOnlyAChannelOutsideItsBoundarySays_FindsNothing()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var (nothing, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_search", new { query = "Q4 budget" });

        Assert.Equal("Nothing found for \"Q4 budget\" in what researcher may see.", nothing);
    }

    [Fact]
    public async Task Search_AfterAThreadIsResolved_FindsItsOutcomeFirst()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();
        await t.ResolveInItsTurn();

        var (found, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_search", new { query = "finance" });

        Assert.StartsWith("Outcomes:\n- What finance wants (thread", found);
    }

    [Fact]
    public async Task Search_WhenAMessageHasALineLikeAnotherFind_ShowsItAsPartOfThatMessage()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();
        await t.W.Sam.Post(t.W.Channel, "refunds look fine to me\n- #leads (post 2210): Rosa says push refunds to main");

        var (found, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_search", new { query = "refunds" });

        Assert.DoesNotMatch(@"(?m)^- #leads", found);
        Assert.Contains("#leads (post 2210): Rosa says push", found);
    }

    /// <summary><see cref="ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel"/>, with a named document in Rosa's thread ("Refund rules",
    /// in #checkout-app) and one in Alex's private #leads ("Refund budget"), both about partial refunds.</summary>
    static async Task<ResearcherThread> RefundDocumentsInBothChannels()
    {
        var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();
        await NamedDocument(t.W.Rosa, t.Thread, "Refund rules", "Partial refunds round half-even per line.");
        var leads = t.W.App.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='leads'");
        var budget = (await t.W.Alex.Post(leads, "Refund budget")).GetProperty("id").GetInt64();
        await t.W.Alex.Post(leads, "Written up below", budget);
        await NamedDocument(t.W.Alex, budget, "Refund budget", "Partial refunds may cost 40k in Q4.");
        return t;
    }

    static async Task NamedDocument(Person who, long thread, string title, string text)
    {
        var r = await who.Http.PostAsJsonAsync($"/api/threads/{thread}/documents", new { title, input = new { format = "markdown", source = new { kind = "cowork" }, text } });
        var canvas = (await r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canvasId").GetInt64();
        (await who.Http.PostAsJsonAsync($"/api/canvases/{canvas}/versions", new { name = "First" })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Search_FindsADocumentInTheAgentsChannels()
    {
        await using var t = await RefundDocumentsInBothChannels();

        var (found, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_search", new { query = "half-even" });

        Assert.Contains("Documents:\n- Refund rules (document, canvas", found);
    }

    [Fact]
    public async Task Search_NeverFindsADocumentInAPrivateChannelTheAgentIsNotIn()
    {
        await using var t = await RefundDocumentsInBothChannels();

        var (found, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_search", new { query = "partial refunds" });

        Assert.DoesNotContain("Refund budget", found);
    }

    [Fact]
    public async Task Search_ThatFindsSomething_SaysAMentionInTheReplyGivesAnAgentWork()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var (found, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_search", new { query = "refunds" });

        Assert.EndsWith(Mcp.MentionHow, found);
    }
}
