using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using static CoWork.Server.Tests.Artifacts.ArtifactWorld;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A personal agent shows a file from its worktree through its runner; what can't be shown tells the agent why.</summary>
public class PersonalAgentShowTests
{
    [Fact]
    public async Task Show_WhenTheRunnerCanNotReadTheFile_TellsTheAgentWhy()
    {
        await using var t = await ReviewerThread.AlexAsksForATable();
        var (call, collect) = await t.Show(new { path = "data/providers.csv", open = "card" });

        (await UploadError(t.W.App, t.Reviewer.Token, t.Thread, collect.RequestId, "There's no file at data/providers.csv in your workspace. Write it first, then call cowork_show.")).EnsureSuccessStatusCode();

        Assert.Equal(("There's no file at data/providers.csv in your workspace. Write it first, then call cowork_show.", true), await call);
    }

    [Fact]
    public async Task Show_ByAPersonalAgent_ShowsTheFileFromItsWorktree()
    {
        await using var t = await ReviewerThread.AlexAsksForATable();

        var (text, error) = await t.ShowTheProvidersCsv();

        Assert.False(error, text);
        Assert.Contains("\"providers.csv\"", text);
    }

    [Fact]
    public async Task Show_ACsvToOpenAsACard_PostsACsvCardOnly()
    {
        await using var t = await ReviewerThread.AlexAsksForATable();

        await t.ShowTheProvidersCsv();

        var meta = JsonDocument.Parse(t.W.App.Sql().ExecuteScalar<string>("SELECT meta FROM posts WHERE kind='artifact'")!).RootElement;
        Assert.Equal(("card", "csv"), (meta.GetProperty("open").GetString(), meta.GetProperty("latest").GetProperty("kind").GetString()));
    }

    [Fact]
    public async Task Show_ByAPersonalAgent_IsPublishedAsTheAgentsForWhoStartedTheThread()
    {
        await using var t = await ReviewerThread.AlexAsksForATable();

        await t.ShowTheProvidersCsv();

        Assert.Equal((t.Reviewer.AgentId, t.W.Alex.Id), t.W.App.Sql().QueryFirst<(long, long)>("SELECT actor_id, on_behalf_of FROM events WHERE type='ArtifactPublished'"));
    }

    [Fact]
    public async Task Show_WhenTheManifestNamesAnUnsafePath_TellsTheAgent()
    {
        await using var t = await ReviewerThread.AlexAsksForATable();
        var (call, collect) = await t.Show(new { path = "x/index.html" });

        await t.Upload(collect, "x/index.html", "index.html", ("index.html", Utf8("hi")), ("../secret", Utf8("no")));

        Assert.Equal(("The runner's manifest names an unsafe path.", true), await call);
    }

    [Fact]
    public async Task Show_WhenTheFilesAreOverTheSizeLimit_TellsTheAgent()
    {
        await using var t = await ReviewerThread.AlexAsksForATable();
        var (call, collect) = await t.Show(new { path = "big/index.html" });

        await t.Upload(collect, "big/index.html", "index.html", ("index.html", Utf8("hi")), ("video.bin", new byte[ArtifactLimits.MaxBytes]));

        Assert.StartsWith("big/index.html and the files beside it are more than 25 MB", (await call).Text);
    }
}
