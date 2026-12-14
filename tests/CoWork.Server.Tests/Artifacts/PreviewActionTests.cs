using Dapper;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Preview's actions (read, click, screenshot): the agent's cowork_canvas_act goes to its own runner (the Workspace view's PreviewAct),
/// which drives a headless browser where the dev server is. What the page says, and the picture, go back to the agent only; what's recorded is
/// a line about it. reviewer, Alex's personal agent, previews the shop (canvas 1).</summary>
public class PreviewActionTests
{
    static async Task<PreviewThread> AnOpenPreview()
    {
        var t = await PreviewThread.ReviewerServesTheShop();
        var (text, error) = await t.OpenPreview(new { port = t.Dev.Port, path = "/checkout" });
        Assert.False(error, text);
        return t;
    }

    static Task<(string Text, bool Error)> Act(PreviewThread t, string action, object? input = null) =>
        McpCall.Tool(t.W.App, t.Reviewer.Token, "cowork_canvas_act", new { canvasId = 1, action, input = input ?? new { } }, t.Thread);

    [Fact]
    public async Task Read_GoesToTheAgentsOwnRunner_ForThePreviewsPortAndPath()
    {
        await using var t = await AnOpenPreview();

        await Act(t, "read");

        var asked = await t.Reviewer.Workspace.PreviewActs.Reader.ReadAsync();
        Assert.Equal(("read", t.Dev.Port, "/checkout", t.Thread), (asked.Action, asked.Port, asked.Path, asked.ThreadId));
    }

    [Fact]
    public async Task Read_GivesTheAgentWhatThePageSays_AsTheCanvasesContent()
    {
        await using var t = await AnOpenPreview();

        var (text, error) = await Act(t, "read");

        Assert.False(error, text);
        Assert.Contains($"<canvas-content canvas=\"1\" kind=\"preview\">\npage: localhost:{t.Dev.Port}/checkout \"Lumen shop\"\ntext:\nCheckout\nTotal $71.40\nlinks and buttons:\n- button \"Pay $71.40\" (#pay)\n</canvas-content>", text);
    }

    [Fact]
    public async Task Click_RecordsALineAboutIt_NotWhatThePageSays()
    {
        await using var t = await AnOpenPreview();

        await Act(t, "click", new { target = "Pay $71.40" });

        var recorded = t.W.App.Sql().ExecuteScalar<string>("SELECT json_extract(data,'$.text') FROM events WHERE type='CanvasActed'");
        Assert.Equal($"Clicked \"Pay $71.40\" on localhost:{t.Dev.Port}/checkout; the page is localhost:{t.Dev.Port}/checkout, \"Lumen shop\" now.", recorded);
    }

    [Fact]
    public async Task Click_WithoutATarget_IsRefusedByItsSchema()
    {
        await using var t = await AnOpenPreview();

        var (text, error) = await Act(t, "click");

        Assert.True(error);
        Assert.StartsWith("That isn't what click takes:", text);
    }

    [Fact]
    public async Task Screenshot_ComesBackToTheAgentAsAnImage()
    {
        await using var t = await AnOpenPreview();

        var (_, body) = await McpCall.Send(t.W.App, t.Reviewer.Token, "tools/call", new { name = "cowork_canvas_act", arguments = new { canvasId = 1, action = "screenshot", input = new { } } }, t.Thread);

        var image = body!["result"]!["content"]![1]!;
        Assert.Equal(("image", "image/png", FakeWorkspace.OnePixelPng), ((string?)image["type"], (string?)image["mimeType"], (string?)image["data"]));
    }

    [Fact]
    public async Task AnOlderRunner_SaysToUpdateCoworkRunner()
    {
        await using var t = await AnOpenPreview();
        t.Reviewer.Workspace.PreviewAct = null;

        var (text, error) = await Act(t, "read");

        Assert.True(error);
        Assert.EndsWith("This agent's runner can't act on a preview: it's older than this server. Update cowork-runner on its machine.", text);
    }

    [Fact]
    public async Task CanvasKinds_ListsPreviewsActions()
    {
        await using var t = await AnOpenPreview();

        var (text, _) = await McpCall.Tool(t.W.App, t.Reviewer.Token, "cowork_canvas_kinds", new { }, t.Thread);

        Assert.Contains("action read: Read the page", text);
        Assert.Contains("action click: Click a link or button", text);
        Assert.Contains("action screenshot: Take a picture", text);
    }
}
