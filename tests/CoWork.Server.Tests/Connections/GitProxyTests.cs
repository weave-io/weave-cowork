using System.Net;
using System.Text;
using CoWork.Server.Tests.Sandboxing;
using Dapper;

namespace CoWork.Server.Tests.Connections;

/// <summary>
/// The git proxy: a sandbox's plain git goes through CoWork, which checks the task's access, lets a push update only the thread's own branch,
/// and adds a short-lived credential for that one repository. The sandbox holds none: its thread token (which the pool host adds) says which
/// task is asking.
/// </summary>
public class GitProxyTests
{
    const string Main = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", Fix = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    static Task<HttpResponseMessage> Fetch(AccessWorld w, ResearcherThread t, string repository = "lumen-labs/checkout-app") =>
        w.App.ClientWith(t.Token).GetAsync($"/git/github.com/{repository}/info/refs?service=git-upload-pack");

    /// <summary>A push's request as git sends it: the commands (pkt-lines), a flush, then the pack.</summary>
    static Task<HttpResponseMessage> Push(AccessWorld w, ResearcherThread t, params (string Old, string New, string Ref)[] updates)
    {
        var body = new MemoryStream();
        foreach (var (u, i) in updates.Select((u, i) => (u, i)))
        {
            var line = Encoding.UTF8.GetBytes($"{u.Old} {u.New} {u.Ref}{(i == 0 ? "\0report-status side-band-64k" : "")}\n");
            body.Write(Encoding.ASCII.GetBytes((line.Length + 4).ToString("x4"))); body.Write(line);
        }
        body.Write("0000PACK-pretend"u8);
        var content = new ByteArrayContent(body.ToArray());
        content.Headers.TryAddWithoutValidation("Content-Type", "application/x-git-receive-pack-request");
        return w.App.ClientWith(t.Token).PostAsync("/git/github.com/lumen-labs/checkout-app/git-receive-pack", content);
    }

    static string Branch(ResearcherThread t) => $"refs/heads/cowork/fix-the-refund-rounding-{t.Thread}";

    [Fact]
    public async Task Fetch_TheProjectsOwnRepository_ReachesGitHubWithATokenItMintedForThatRepository()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        (await Fetch(w, t)).EnsureSuccessStatusCode();

        var token = w.GitHub.Minted.Last().Token;
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"x-access-token:{token}")), Assert.Single(w.GitHub.Git).Authorization);
    }

    [Fact]
    public async Task Fetch_TheProjectsOwnRepository_MintsATokenNarrowedToItAndToReading()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        (await Fetch(w, t)).EnsureSuccessStatusCode();

        var minted = w.GitHub.Minted.Last();
        Assert.Equal(("checkout-app", "read"), (Assert.Single(minted.Repositories!), (string?)minted.Permissions["contents"]));
    }

    [Fact]
    public async Task Fetch_WithoutAThreadToken_IsRefusedWithoutAskingForAPassword()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();

        var r = await w.App.CreateClient().GetAsync("/git/github.com/lumen-labs/checkout-app/info/refs?service=git-upload-pack");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Fetch_ARepositoryTheTaskHasNoAccessTo_SaysWhomCoWorkAsked()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        var r = await Fetch(w, t, "lumen-labs/payments-api");

        Assert.Equal((HttpStatusCode.Forbidden, "CoWork asked Rosa for read access to lumen-labs/payments-api; try again once they allow it.\n"), (r.StatusCode, await r.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Fetch_ARepositoryTheTaskHasNoAccessTo_OpensAnAskForIt()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        await Fetch(w, t, "lumen-labs/payments-api");

        Assert.Equal("researcher wants to read lumen-labs/payments-api", w.App.Sql().ExecuteScalar<string>("SELECT body FROM posts WHERE kind='ask'"));
    }

    [Fact]
    public async Task Fetch_ARepositoryTheTaskHasNoAccessTo_SendsNothingToGitHub()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        await Fetch(w, t, "lumen-labs/payments-api");

        Assert.Empty(w.GitHub.Git);
    }

    [Fact]
    public async Task Push_ToTheThreadsBranch_GoesToGitHubWithAWriteToken()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        (await Push(w, t, (Main, Fix, Branch(t)))).EnsureSuccessStatusCode();

        Assert.Equal("write", (string?)w.GitHub.Minted.Last().Permissions["contents"]);
    }

    [Fact]
    public async Task Push_ToTheThreadsBranch_SendsGitHubThePushAsGitSentIt()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        (await Push(w, t, (Main, Fix, Branch(t)))).EnsureSuccessStatusCode();

        Assert.EndsWith("0000PACK-pretend", Encoding.UTF8.GetString(Assert.Single(w.GitHub.Git).Body));
    }

    [Fact]
    public async Task Push_ToTheThreadsBranch_RecordsTheBranchForWhoeverAsked()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        (await Push(w, t, (Main, Fix, Branch(t)))).EnsureSuccessStatusCode();

        var pushed = Assert.Single(w.App.Events("BranchPushed"));
        Assert.Equal(($"cowork/fix-the-refund-rounding-{t.Thread}", Fix, w.W.Rosa.Id), (pushed.Str("branch"), pushed.Str("commit"), pushed.OnBehalfOf));
    }

    [Fact]
    public async Task Push_ToAnotherBranch_IsRejectedSayingWhichBranchItMayPush()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        var r = await Push(w, t, (Main, Fix, "refs/heads/main"));

        Assert.Contains($"ng refs/heads/main CoWork pushes only to cowork/fix-the-refund-rounding-{t.Thread}, this thread's branch", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Push_ToAnotherBranch_SendsNothingToGitHub()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        await Push(w, t, (Main, Fix, "refs/heads/main"));

        Assert.Empty(w.GitHub.Git);
    }

    [Fact]
    public async Task Push_ThatDeletesTheThreadsBranch_IsRejected()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        var r = await Push(w, t, (Fix, GitProxy.ZeroId, Branch(t)));

        Assert.Contains($"ng {Branch(t)} CoWork doesn't delete branches", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Push_OfATag_IsRejected()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);

        var r = await Push(w, t, (GitProxy.ZeroId, Fix, "refs/tags/v1"));

        Assert.Contains("ng refs/tags/v1 CoWork doesn't push tags", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Sandbox_WithTheCompanysGitHubConnected_IsToldToSendGitToGitHubThroughCoWork()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();

        var (_, create) = await w.W.Ask(w.W.Rosa, "@researcher fix the refund rounding");

        Assert.Equal(new[] { "github.com" }, create.Spec.GitHosts);
    }
}
