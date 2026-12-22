using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using static CoWork.Server.Tests.Artifacts.ArtifactWorld;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A reply under the canvas quotes the artifact: the agent hears which artifact and version, and where it is, so it can show the next
/// version from the same path. A quote of an artifact from another thread is refused.</summary>
public class ArtifactQuoteTests
{
    /// <summary>researcher has shown the page and its turn has ended.</summary>
    static async Task<ResearcherThread> APageShownAndTheTurnEnded()
    {
        var (t, _) = await APageShownInRosasThread();
        await t.Box.End();
        await Wait.Until(() => t.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='TurnEnded'") == 1, "the turn");
        return t;
    }

    static Task<HttpResponseMessage> RosaQuotesVersion1(ResearcherThread t, string body, long thread) =>
        t.W.Rosa.Http.PostAsJsonAsync($"/api/channels/{t.W.Channel}/posts", new { body, threadId = thread, quote = new { artifactId = 1, version = 1 } });

    [Fact]
    public async Task Reply_QuotingAnArtifact_CarriesItsTitleAndVersion()
    {
        await using var t = await APageShownAndTheTurnEnded();

        var reply = await RosaQuotesVersion1(t, "@researcher add the cost for 50,000 refunds a month", t.Thread);

        var quote = (await reply.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("meta").GetProperty("quote");
        Assert.Equal(("Tax APIs compared", 1), (quote.GetProperty("title").GetString(), quote.GetProperty("version").GetInt32()));
    }

    [Fact]
    public async Task Reply_QuotingAnArtifact_TellsTheAgentWhichArtifactVersionAndPath()
    {
        await using var t = await APageShownAndTheTurnEnded();

        (await RosaQuotesVersion1(t, "@researcher add the cost for 50,000 refunds a month", t.Thread)).EnsureSuccessStatusCode();

        Assert.Contains("artifact=\"Tax APIs compared\" version=\"1\" path=\"reports/tax-apis/index.html\" about=\"a reply about the artifact you showed from reports/tax-apis/index.html; " +
            "if you change it, call cowork_show with that path again so people see the new version\">@researcher add the cost for 50,000 refunds a month</cowork-message>", (await t.Box.NextDelivery()).Text);
    }

    [Fact]
    public async Task Reply_QuotingAnArtifactFromAnotherThread_IsRefused()
    {
        await using var t = await APageShownAndTheTurnEnded();
        var elsewhere = (await t.W.Rosa.Post(t.W.Channel, "a note")).GetProperty("id").GetInt64();

        var r = await RosaQuotesVersion1(t, "this?", elsewhere);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
