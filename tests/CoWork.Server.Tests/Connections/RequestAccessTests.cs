using Dapper;

namespace CoWork.Server.Tests.Connections;

/// <summary>
/// Request access: a task asks for a repository. The project's own repositories (its standing access) are granted at once; anything else the
/// company's connection reaches is an ask to whoever answers for the agent; what no connection reaches is refused, saying so.
/// </summary>
public class RequestAccessTests
{
    [Fact]
    public async Task RequestAccess_ForTheProjectsOwnRepository_IsGrantedAtOnce()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        await w.RequestAccess(t, "lumen-labs/checkout-app");

        var granted = Assert.Single(w.App.Events("AccessGranted"));
        Assert.Equal(("lumen-labs/checkout-app", "write", "standing"), (granted.Str("resource"), granted.Str("level"), granted.Str("because")));
    }

    [Fact]
    public async Task RequestAccess_ForTheProjectsOwnRepository_AsksNobody()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        await w.RequestAccess(t, "https://github.com/lumen-labs/checkout-app");

        Assert.Equal(0, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE kind='ask'"));
    }

    [Fact]
    public async Task RequestAccess_ForTheProjectsOwnRepository_TellsTheAgentHowToCloneItAndWhereToPush()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa, "@researcher fix the refund rounding");

        var (text, _) = await w.RequestAccess(t, "lumen-labs/checkout-app");

        Assert.Contains($"`git clone https://github.com/lumen-labs/checkout-app`. CoWork adds the credential on the way out; there is none to set. Push only to `cowork/fix-the-refund-rounding-{t.Thread}`.", text);
    }

    [Fact]
    public async Task RequestAccess_ForTheProjectsOwnRepository_TellsTheAgentToNameWhoAskedAsCoAuthor()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        var (text, _) = await w.RequestAccess(t, "lumen-labs/checkout-app");

        Assert.Contains("`Co-authored-by: Rosa <rosa@users.cowork.invalid>`", text);
    }

    [Fact]
    public async Task RequestAccess_ForTheProjectsOwnRepository_IsRecordedInTheTasksOwnStream()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        await w.RequestAccess(t, "lumen-labs/checkout-app");

        Assert.Equal($"access-{t.Thread}-{w.W.ResearcherId}", Assert.Single(w.App.Events("AccessRequested")).StreamId);
    }

    [Fact]
    public async Task RequestAccess_ForAnotherRepositoryTheConnectionReaches_AsksWhoeverStartedTheThread()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        await w.RequestAccess(t, "lumen-labs/payments-api");

        Assert.Equal(w.W.Rosa.Id, w.Card(w.LastAsk()).GetProperty("ownerId").GetInt64());
    }

    [Fact]
    public async Task RequestAccess_ForAnotherRepository_PutsWhatItWantsOnTheCard()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        await w.RequestAccess(t, "lumen-labs/payments-api", why: "The refund webhook lives there.");

        var ask = w.LastAsk();
        Assert.Equal(("researcher wants to push to lumen-labs/payments-api", "The refund webhook lives there.", "Lumen Labs' GitHub"),
            (w.App.Sql().ExecuteScalar<string>("SELECT body FROM posts WHERE id=@ask", new { ask }), w.Card(ask).GetProperty("why").GetString(),
             w.Card(ask).GetProperty("details").GetProperty("through").GetString()));
    }

    [Fact]
    public async Task RequestAccess_ForAnotherRepository_TellsTheAgentWhomItAsked()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        var (text, error) = await w.RequestAccess(t, "lumen-labs/payments-api");

        Assert.Equal((false, true), (error, text.StartsWith("CoWork asked Rosa for write access to lumen-labs/payments-api; try again once they allow it.")));
    }

    [Fact]
    public async Task RequestAccess_AskedAgainWhileWaiting_AsksOnce()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);
        await w.RequestAccess(t, "lumen-labs/payments-api");

        await w.RequestAccess(t, "lumen-labs/payments-api", level: "read");

        Assert.Equal(1, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE kind='ask'"));
    }

    [Fact]
    public async Task RequestAccess_ForARepositoryNoConnectionReaches_IsRefusedSayingWhatTheConnectionsReach()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        var (text, error) = await w.RequestAccess(t, "someone-else/secret-plans");

        Assert.Equal((true, "No connection reaches someone-else/secret-plans. The company's connections reach lumen-labs on GitHub; an admin can connect another in Connections."), (error, text));
    }

    [Fact]
    public async Task RequestAccess_ForARepositoryNoConnectionReaches_IsRecordedAsRefused()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        await w.RequestAccess(t, "lumen-labs/not-there");

        Assert.Equal("unreachable", Assert.Single(w.App.Events("AccessRefused")).Str("because"));
    }

    [Fact]
    public async Task FindResources_InAThread_SaysWhichRepositoriesTheTaskMayUseAndWhichItWouldAskFor()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        var (text, _) = await McpCall.Tool(w.App, t.Token, "cowork_find_resources", new { query = "-a" });

        Assert.Equal((true, true, false),
            (text.Contains("- lumen-labs/checkout-app (GitHub, private, default branch main): the project's own: use it without asking (write)"),
             text.Contains("- lumen-labs/payments-api (GitHub, private, default branch main): ask for it with cowork_request_access"),
             text.Contains("design-notes")));
    }
}
