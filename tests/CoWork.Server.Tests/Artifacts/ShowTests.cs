using System.Text.Json;
using Dapper;
using static CoWork.Server.Tests.Artifacts.ArtifactWorld;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>cowork_show: an agent shows a file from its workspace. The server asks the agent's runner for it, the runner uploads it (a page with
/// the files beside it), the artifact is published and the thread gets a card.</summary>
public class ShowTests
{
    static (string Data, long Actor, long Behalf) Published(TestApp app) =>
        app.Sql().QueryFirst<(string Data, long Actor, long Behalf)>("SELECT data, actor_id, on_behalf_of FROM events WHERE type='ArtifactPublished'");

    static (long Id, long Author, string Body, string Meta, long Thread) Card(TestApp app) =>
        app.Sql().QueryFirst<(long Id, long Author, string Body, string Meta, long Thread)>("SELECT id, author_id, body, meta, thread_id FROM posts WHERE kind='artifact'");

    [Fact]
    public async Task ShowTool_DescriptionSaysTheFileMustBeInTheWorkspace()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher a report I can share with finance");

        var tools = (await McpCall.Send(t.W.App, t.Token, "tools/list")).Body!["result"]!["tools"]!.AsArray();

        var show = tools.Single(x => (string)x!["name"]! == "cowork_show")!;
        Assert.StartsWith("Show people a file you wrote, as an artifact in this thread. It takes the file's path, not its content, and the file must be " +
            "inside your workspace (your working directory): first write it there with your file tool, for example reports/<name>/index.html, then call " +
            "this with that path. A file anywhere else, like /tmp, can't be shown.", (string)show["description"]!);
    }

    [Fact]
    public async Task Show_AsksTheAgentsRunnerToCollectTheFileForTheThread()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher a report I can share with finance");

        var call = McpCall.Tool(t.W.App, t.Token, "cowork_show", new { path = PagePath });
        var collect = await NextCollect(t.Box.Collects);
        (await UploadError(t.W.App, t.Token, t.Thread, collect.RequestId, "Not written yet.")).EnsureSuccessStatusCode();
        await call;

        Assert.Equal((PagePath, t.Thread), (collect.Path, collect.ThreadId));
    }

    [Fact]
    public async Task Show_APage_TellsTheAgentItsArtifactVersionAndFiles()
    {
        var (t, (text, error)) = await APageShownInRosasThread();
        await using var _ = t;

        Assert.False(error, text);
        Assert.StartsWith("Showing \"Tax APIs compared\" (artifact 1, version 1,", text);
        Assert.Contains("3 files", text);
    }

    [Fact]
    public async Task Show_ByATeamAgent_IsPublishedAsTheAgentsForWhoStartedTheThread()
    {
        var (t, _) = await APageShownInRosasThread();
        await using var __ = t;

        var ev = Published(t.W.App);

        Assert.Equal((t.W.ResearcherId, t.W.Rosa.Id), (ev.Actor, ev.Behalf));
    }

    [Fact]
    public async Task Show_APage_PublishesAnHtmlVersionThatOpensOnTheCanvas()
    {
        var (t, _) = await APageShownInRosasThread();
        await using var __ = t;

        var data = JsonDocument.Parse(Published(t.W.App).Data).RootElement;

        Assert.Equal(("html", 1, "canvas", "index.html"), (data.GetProperty("kind").GetString(), data.GetProperty("version").GetInt32(), data.GetProperty("open").GetString(), data.GetProperty("entry").GetString()));
    }

    [Fact]
    public async Task Show_InAProject_PublishesTheArtifactInThatProject()
    {
        var (t, _) = await APageShownInRosasThread();
        await using var __ = t;

        var data = JsonDocument.Parse(Published(t.W.App).Data).RootElement;

        Assert.Equal(t.W.ProjectId, data.GetProperty("projectId").GetInt64());
    }

    [Fact]
    public async Task Show_APage_PublishesThePageAndTheFilesBesideIt()
    {
        var (t, _) = await APageShownInRosasThread();
        await using var __ = t;

        var files = JsonDocument.Parse(Published(t.W.App).Data).RootElement.GetProperty("files").EnumerateArray();

        Assert.Equal(new[] { "index.html", "style.css", "img/chart.png" }, files.Select(f => f.GetProperty("path").GetString()));
    }

    [Fact]
    public async Task Show_StoresEachFileNamedByItsSha256()
    {
        var (t, _) = await APageShownInRosasThread();
        await using var __ = t;

        var files = JsonDocument.Parse(Published(t.W.App).Data).RootElement.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("sha256").GetString()!);

        Assert.All(files, sha => Assert.True(File.Exists(Path.Combine(t.W.App.ArtifactsDir, sha[..2], sha))));
    }

    [Fact]
    public async Task Show_NeverCarriesAFilesContentInTheEvent()
    {
        var (t, _) = await APageShownInRosasThread();
        await using var __ = t;

        Assert.DoesNotContain("Tax APIs</h1>", Published(t.W.App).Data);
    }

    [Fact]
    public async Task Show_PostsACardInTheThreadAsTheAgent()
    {
        var (t, _) = await APageShownInRosasThread();
        await using var __ = t;

        var card = Card(t.W.App);

        Assert.Equal((t.W.ResearcherId, "Tax APIs compared", t.Thread), (card.Author, card.Body, card.Thread));
    }

    [Fact]
    public async Task Show_CardNamesTheArtifactItsVersionAndTheLatest()
    {
        var (t, _) = await APageShownInRosasThread();
        await using var __ = t;

        var meta = JsonDocument.Parse(Card(t.W.App).Meta).RootElement;

        Assert.Equal((1L, 1, 1), (meta.GetProperty("artifactId").GetInt64(), meta.GetProperty("version").GetInt32(), meta.GetProperty("latest").GetProperty("version").GetInt32()));
    }

    [Fact]
    public async Task Show_CardComesAfterTheAgentsWords()
    {
        var (t, _) = await APageShownInRosasThread();
        await using var __ = t;

        var words = t.W.App.Sql().ExecuteScalar<long>("SELECT MIN(id) FROM posts WHERE thread_id=@thread AND kind='text'", new { thread = t.Thread });

        Assert.True(Card(t.W.App).Id > words);
    }

    [Fact]
    public async Task Show_WithoutAPath_AsksForOne()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher a report I can share with finance");

        var shown = await McpCall.Tool(t.W.App, t.Token, "cowork_show", new { });

        Assert.Equal(("Give the path of the file to show, in your workspace.", true), shown);
    }
}
