using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Connections;

/// <summary>
/// The tool gateway: a sandbox's harness calls Linear's tools through CoWork, which checks each call against the task's access for the team it
/// touches (the project's tools, or what was allowed for this task), asks whoever answers for the agent when it has none, adds the company's
/// token and a line saying who asked on the way out, and records every call. The sandbox holds no Linear token: its thread token, which the
/// pool host adds, says which task is calling.
/// </summary>
public class ToolGatewayTests
{
    static readonly object CommentOnLum142 = new { issueId = "LUM-142", body = "Fixed on cowork/482." };

    static async Task<(ToolsWorld W, ResearcherThread T)> RosasThread(bool writes = false)
    {
        var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        await w.CheckoutTeamInTheProject(writes);
        return (w, await w.ThreadStartedBy(x => x.Rosa));
    }

    [Fact]
    public async Task Call_ReadingAnIssueInTheProjectsTeam_ReachesLinearWithTheCompanysToken()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        await w.CallTool(t, "get_issue", new { id = "LUM-142" });

        Assert.Equal("Bearer " + w.Linear.AccessTokens.Last(), w.Linear.Calls.Single(c => c.Tool == "get_issue").Authorization);
    }

    [Fact]
    public async Task Call_ReadingAnIssueInTheProjectsTeam_AnswersWithoutAsking()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        var (text, error) = await w.CallTool(t, "get_issue", new { id = "LUM-142" });

        Assert.Equal((false, true, 0), (error, text.Contains("Refunds round the whole order"), w.App.Events("PermissionRequested").Count));
    }

    [Fact]
    public async Task Call_CommentingWithoutAgentsMayWrite_AsksWhoeverStartedTheThread()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        await w.CallTool(t, "save_comment", CommentOnLum142);

        var ask = Assert.Single(w.App.Events("PermissionRequested"));
        Assert.Equal(("researcher wants to comment on LUM-142 in Linear", w.W.Rosa.Id), (ask.Str("title"), ask.Long("ownerId")));
    }

    [Fact]
    public async Task Call_CommentingWithoutAgentsMayWrite_TellsTheAgentWhomCoWorkAsked()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        var (text, error) = await w.CallTool(t, "save_comment", CommentOnLum142);

        Assert.True(error);
        Assert.StartsWith("CoWork asked Rosa for write access to Linear · Checkout team; try again once they allow it.", text);
    }

    [Fact]
    public async Task Call_CommentingWithoutAgentsMayWrite_SendsNothingToLinear()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        await w.CallTool(t, "save_comment", CommentOnLum142);

        Assert.DoesNotContain(w.Linear.Calls, c => c.Tool == "save_comment");
    }

    [Fact]
    public async Task Call_CommentingAfterRosaAllowedItForThisTask_PostsTheCommentSayingWhoAsked()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;
        await w.CallTool(t, "save_comment", CommentOnLum142);
        (await w.Answer(w.W.Rosa, w.LastAsk(), "task")).EnsureSuccessStatusCode();
        await w.App.UntilRecorded("AccessGranted");

        await w.CallTool(t, "save_comment", CommentOnLum142);

        Assert.Equal("Fixed on cowork/482.\n\nAsked by Rosa in #checkout-app · done by researcher", Assert.Single(w.Linear.Comments["LUM-142"]));
    }

    [Fact]
    public async Task Call_CommentingWithAgentsMayWrite_GoesThroughWithoutAsking()
    {
        var (w, t) = await RosasThread(writes: true);
        await using var _ = w;

        var (_, error) = await w.CallTool(t, "save_comment", CommentOnLum142);

        Assert.Equal((false, 0, 1), (error, w.App.Events("PermissionRequested").Count, w.Linear.Comments["LUM-142"].Count));
    }

    [Fact]
    public async Task Call_ReadingAnIssueInATeamTheProjectDoesNotHave_AsksForThatTeam()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        await w.CallTool(t, "get_issue", new { id = "PAY-7" });

        var requested = Assert.Single(w.App.Events("AccessRequested"));
        Assert.Equal(("team-payments", "Payments", "read"), (requested.Str("resource"), requested.Str("name"), requested.Str("level")));
    }

    [Fact]
    public async Task Call_ToATeamNoConnectionReaches_IsRefusedWithoutAsking()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        var (text, error) = await w.CallTool(t, "get_issue", new { id = "ZZZ-1" });

        Assert.Equal((true, "Lumen Labs' Linear reaches no team ZZZ, so nothing can reach it and CoWork didn't ask for it.", 0),
            (error, text, w.App.Events("PermissionRequested").Count));
    }

    [Fact]
    public async Task Call_AWriteThatNamesNoTeam_IsRefused()
    {
        var (w, t) = await RosasThread(writes: true);
        await using var _ = w;

        var (text, error) = await w.CallTool(t, "save_comment", new { issueId = "8f2c0c1e-1111-4a5b-9c33-0a1b2c3d4e5f", body = "Fixed." });

        Assert.True(error);
        Assert.StartsWith("CoWork can't tell which Linear team this would write to, so it didn't send it.", text);
    }

    [Fact]
    public async Task Call_ListingIssuesInEveryTeam_LeavesOutTheTeamsTheTaskCannotRead()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;
        (await w.AddAccountWide(w.W.Alex)).EnsureSuccessStatusCode();

        var (text, _) = await w.CallTool(t, "list_issues", new { });

        Assert.Equal((true, false), (text.Contains("LUM-142"), text.Contains("PAY-7")));
    }

    [Fact]
    public async Task Call_ThatWentThrough_IsRecordedForTheTaskWithoutItsArguments()
    {
        var (w, t) = await RosasThread(writes: true);
        await using var _ = w;

        await w.CallTool(t, "save_comment", CommentOnLum142);

        var called = Assert.Single(w.App.Events("OutsideToolCalled"));
        Assert.Equal(($"access-{t.Thread}-{w.W.ResearcherId}", "save_comment", "write", "done", w.W.Rosa.Id, false),
            (called.StreamId, called.Str("tool"), called.Str("level"), called.Str("outcome"), called.OnBehalfOf, called.Data.GetRawText().Contains("Fixed on")));
    }

    [Fact]
    public async Task Call_ThatWentThrough_PutsARowInTheThreadSayingAsWhomAndWhoAsked()
    {
        var (w, t) = await RosasThread(writes: true);
        await using var _ = w;

        await w.CallTool(t, "save_comment", CommentOnLum142);

        var row = w.App.Sql().QueryFirst<(string Body, string Meta)>("SELECT body, meta FROM posts WHERE kind='tool' AND thread_id=@t ORDER BY id DESC LIMIT 1", new { t = t.Thread });
        Assert.Equal(("Commented on LUM-142 in Linear", "as CoWork · asked by Rosa"), (row.Body, JsonDocument.Parse(row.Meta).RootElement.GetProperty("via").GetString()));
    }

    [Fact]
    public async Task Call_WithoutAThreadToken_IsRefused()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        var res = await w.App.CreateClient().PostAsJsonAsync($"/connections/{w.ConnectionId}/mcp", new { jsonrpc = "2.0", id = 1, method = "tools/list" });

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Call_InTheTurnThatResolvedTheThread_IsRefused()
    {
        var (w, t) = await RosasThread(writes: true);
        await using var _ = w;
        await t.ResolveInItsTurn();

        var (text, error) = await w.CallTool(t, "get_issue", new { id = "LUM-142" });

        Assert.True(error);
        Assert.StartsWith("This thread is resolved", text);
    }

    [Fact]
    public async Task AllowForTheProject_ByALeadAnsweringAWrite_LetsTheProjectsAgentsWriteToTheTeam()
    {
        var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        await using var _ = w;
        await w.CheckoutTeamInTheProject();
        var t = await w.ThreadStartedBy(x => x.Alex);
        await w.CallTool(t, "save_comment", CommentOnLum142);

        (await w.Answer(w.W.Alex, w.LastAsk(), "project")).EnsureSuccessStatusCode();

        await w.App.UntilRecorded("ProjectToolWritesChanged");
        Assert.True(w.App.Events("ProjectToolWritesChanged")[0].Bool("writes"));
    }

    [Fact]
    public async Task Delivery_ToTheSandboxOfAProjectWithLinear_ListsLinearAsAToolServer()
    {
        var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        await using var _ = w;
        await w.CheckoutTeamInTheProject();
        var (_, create) = await w.W.Ask(w.W.Rosa, "@researcher fix LUM-142");
        await using var box = await w.W.Start(create.Spec);

        var delivered = await box.NextDelivery();

        Assert.Equal(("linear", $"/connections/{w.ConnectionId}/mcp"), (Assert.Single(delivered.ToolServers!).Name, delivered.ToolServers![0].Path));
    }

    [Fact]
    public async Task FindResources_WithLinearConnected_ListsItsTeamsAndWhichAreTheProjectsOwn()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        var (text, _) = await McpCall.Tool(w.App, t.Token, "cowork_find_resources", new { query = "" });

        Assert.Contains("- Linear · Checkout team (LUM): the project's own: read without asking; a write asks", text);
    }

    [Fact]
    public async Task RequestAccess_ToALinearTeamByItsKey_AsksForIt()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        await McpCall.Tool(w.App, t.Token, "cowork_request_access", new { resource = "linear:PAY", level = "read", why = "The payouts bug may be the same." });

        Assert.Equal("researcher wants to read Linear · Payments team", Assert.Single(w.App.Events("PermissionRequested")).Str("title"));
    }
}
