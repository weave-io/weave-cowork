using System.Net.Http.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.Artifacts.ArtifactWorld;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Artifacts are on the record: every version shown and who showed it is in the audit, and the tables rebuild from the events.</summary>
public class ArtifactRecordTests
{
    static async Task<List<string>> ShowedInTheAudit(ResearcherThread t)
    {
        await t.W.App.Services.GetRequiredService<ProjectionRunner>().CatchUpAsync();
        return t.W.App.Sql().Query<string>("SELECT sentence FROM audit_entries WHERE sentence LIKE '%showed%' ORDER BY id").ToList();
    }

    /// <summary>researcher shows the page and its turn ends; Rosa replies quoting version 1, and researcher, in its next turn, shows version 2.</summary>
    static async Task<ResearcherThread> AQuoteOfVersion1AnsweredWithVersion2()
    {
        var (t, _) = await APageShownInRosasThread();
        await t.Box.End();
        await Wait.Until(() => t.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='TurnEnded'") == 1, "the turn");
        (await t.W.Rosa.Http.PostAsJsonAsync($"/api/channels/{t.W.Channel}/posts",
            new { body = "@researcher add the cost for 50,000 refunds a month", threadId = t.Thread, quote = new { artifactId = 1, version = 1 } })).EnsureSuccessStatusCode();
        await t.Box.NextDelivery();
        await ShowPage(t, "<p>50,000 refunds a month: €40</p>");
        return t;
    }

    [Fact]
    public async Task Audit_OfAnArtifactShownTwice_HasEachVersion()
    {
        await using var t = await APageShownTwice();

        var showed = await ShowedInTheAudit(t);

        Assert.Equal(2, showed.Count);
    }

    [Fact]
    public async Task Audit_OfAVersionShown_SaysWhichAgentShowedWhatWhereAndForWhom()
    {
        var (t, _) = await APageShownInRosasThread();
        await using var __ = t;

        var showed = Assert.Single(await ShowedInTheAudit(t));

        Assert.StartsWith("researcher (Alex's agent) showed “Tax APIs compared” v1 (html,", showed);
        Assert.EndsWith("in #checkout-app, for Rosa.", showed);
    }

    [Fact]
    public async Task RebuildProjections_AfterArtifactsWereShownAndQuoted_GivesTheSameRows()
    {
        await using var t = await AQuoteOfVersion1AnsweredWithVersion2();
        var before = ServerSnapshot.Tables(t.W.App.DbPath);

        t.W.App.Services.GetRequiredService<IEventStore>().RebuildProjections();

        Assert.Equal(before, ServerSnapshot.Tables(t.W.App.DbPath));
    }
}
