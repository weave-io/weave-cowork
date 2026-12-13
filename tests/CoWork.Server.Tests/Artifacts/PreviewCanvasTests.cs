using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>The built-in Preview kind: an agent opens its dev server beside the thread; each person gets a signed address on a host of its own,
/// whose requests the server relays through the agent's runner to the dev server; someone who doesn't see the thread gets nothing.</summary>
public class PreviewCanvasTests
{
    [Fact]
    public async Task Open_ADevServersPort_IsTitledWithItsAddress()
    {
        await using var p = await PreviewThread.ReviewerServesTheShop();

        var (text, error) = await p.OpenPreview();

        Assert.False(error, text);
        Assert.StartsWith($"Opened preview \"localhost:{p.Dev.Port}\" beside this thread: canvas 1, version 1.", text);
    }

    [Fact]
    public async Task Open_WithoutAPort_IsRefused()
    {
        await using var p = await PreviewThread.ReviewerServesTheShop();

        var (text, error) = await p.OpenPreview(new { path = "/checkout" });

        Assert.Equal(("Preview opens with the port your dev server listens on, on localhost: { \"port\": 5173 }.", true), (text, error));
    }

    [Fact]
    public async Task Open_TheSamePortTwice_GivesTheSameCanvas()
    {
        await using var p = await PreviewThread.ReviewerServesTheShop();
        await p.OpenPreview();

        var (text, _) = await p.OpenPreview();

        Assert.StartsWith("There's already a preview", text);
    }

    [Fact]
    public async Task Preview_GivesEachPersonAnAddressOnAHostOfItsOwn()
    {
        await using var p = await PreviewThread.ReviewerServesTheShop();
        await p.OpenPreview();

        var address = (await p.Preview(p.W.Alex)).GetProperty("address").GetString()!;

        var label = new Uri(address).Host.Split('.')[0];
        Assert.Equal((1L, p.W.Alex.Id), p.W.App.Services.GetRequiredService<ArtifactSigner>().VerifyPreview(label) is { } v ? (v.CanvasId, v.MemberId) : default);
    }

    [Fact]
    public async Task Preview_SaysWhatTheDevServerAnswers()
    {
        await using var p = await PreviewThread.ReviewerServesTheShop();
        await p.OpenPreview();

        var body = await p.Preview(p.W.Alex);

        Assert.Equal((200, "Lumen shop"), (body.GetProperty("status").GetInt32(), body.GetProperty("title").GetString()));
    }

    [Fact]
    public async Task Visit_APreviewsAddress_RelaysTheDevServersPage()
    {
        await using var p = await PreviewThread.ReviewerServesTheShop();
        await p.OpenPreview();
        var address = (await p.Preview(p.W.Alex)).GetProperty("address").GetString()!;

        var res = await p.Visit(address);

        Assert.Equal("<!doctype html><title>Lumen shop</title><h1>Checkout</h1>", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Visit_TheDevServerIsAskedForLocalhostWithoutCoWorksCookie()
    {
        await using var p = await PreviewThread.ReviewerServesTheShop();
        await p.OpenPreview();

        await p.Visit(p.AddressFor(p.W.Alex) + "checkout", cookie: "cowork=secret; theme=dark");

        var request = p.Dev.Requests.Last();
        Assert.Contains($"Host: localhost:{p.Dev.Port}", request);
        Assert.Contains("Cookie: theme=dark", request);
        Assert.DoesNotContain("secret", request);
    }

    [Fact]
    public async Task Visit_BySomeoneWhoDoesntSeeTheThread_GetsNothing()
    {
        await using var p = await PreviewThread.ReviewerServesTheShop();
        await p.OpenPreview();
        var outsider = await p.W.App.Join(p.W.Alex, "nadia", "Nadia");

        var res = await p.Visit(p.AddressFor(outsider));

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Visit_WithATamperedAddress_GetsNothing()
    {
        await using var p = await PreviewThread.ReviewerServesTheShop();
        await p.OpenPreview();
        var label = new Uri(p.AddressFor(p.W.Alex)).Host.Split('.')[0];

        var res = await p.Visit($"http://{label.Replace("p1-", "p2-")}.localhost/");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Preview_OnAServerReachedByNameWithoutAPreviewOrigin_SaysItNeedsOne()
    {
        await using var p = await PreviewThread.ReviewerServesTheShop();
        await p.OpenPreview();
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/canvases/1/preview");
        req.Headers.Host = "cowork.example";

        var body = await (await p.W.Alex.Http.SendAsync(req)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal((PreviewOptions.NeedsOrigin, JsonValueKind.Null), (body.GetProperty("problem").GetString(), body.GetProperty("address").ValueKind));
    }

    [Fact]
    public async Task Preview_WhenTheRunnerRefusesThePort_SaysWhy()
    {
        await using var p = await PreviewThread.ReviewerServesTheShop();
        p.Reviewer.Workspace.Tunnel = _ => Task.FromResult(new PreviewTunnelOpened(false, "localhost:5432 is served by a program that wasn't started in the thread's workspace, so Preview won't show it."));
        await p.OpenPreview(new { port = 5432 });

        var body = await p.Preview(p.W.Alex);

        Assert.Equal("localhost:5432 is served by a program that wasn't started in the thread's workspace, so Preview won't show it.", body.GetProperty("problem").GetString());
    }

    [Fact]
    public async Task Preview_WhenTheRunnerIsAway_SaysItsWaitingForIt()
    {
        await using var p = await PreviewThread.ReviewerServesTheShop();
        await p.OpenPreview();

        await p.Reviewer.Conn!.StopAsync();
        await Wait.Until(() => !p.W.App.Services.GetRequiredService<RunnerRegistry>().IsOnline(p.Reviewer.AgentId), "the runner to go");
        var body = await p.Preview(p.W.Alex);

        Assert.Equal("reviewer's runner", body.GetProperty("waitingFor").GetString());
    }

    [Fact]
    public async Task Read_TellsTheAgentWhatItsDevServerAnswers()
    {
        await using var p = await PreviewThread.ReviewerServesTheShop();
        await p.OpenPreview();

        var (text, _) = await McpCall.Tool(p.W.App, p.Reviewer.Token, "cowork_canvas_read", new { canvasId = 1 }, p.Thread);

        Assert.Contains($"localhost:{p.Dev.Port} answers 200 OK, page title \"Lumen shop\".", text);
    }

    [Fact]
    public async Task Tunnel_ThatTheServerDidntAskFor_IsNotFound()
    {
        await using var p = await PreviewThread.ReviewerServesTheShop();
        var http = p.W.App.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", p.Reviewer.Token);
        http.DefaultRequestHeaders.Add("X-Cowork-Thread", p.Thread.ToString());

        var res = await http.GetAsync(WorkspaceView.TunnelRoute + "made-up");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }
}

/// <summary>A preview's host name: one signed label, for one canvas and one person, until it runs out.</summary>
public class PreviewAddressTests
{
    static ArtifactSigner ASigner() => new(new ArtifactStore(new ArtifactOptions(Path.Combine(Path.GetTempPath(), $"cowork-preview-{Guid.NewGuid():N}"), null, null)));

    [Fact]
    public void PreviewLabel_IsOneLowerCaseDnsLabel()
    {
        var label = ASigner().PreviewLabel(123456, 654321);

        Assert.Matches("^[a-z0-9-]{1,63}$", label);
    }

    [Fact]
    public void VerifyPreview_AfterItRanOut_IsNull()
    {
        var signer = ASigner();
        var label = signer.PreviewLabel(12, 3, DateTimeOffset.UtcNow.AddHours(-1));

        Assert.Null(signer.VerifyPreview(label));
    }

    [Fact]
    public void VerifyPreview_ForAnotherPerson_IsNull()
    {
        var signer = ASigner();
        var label = signer.PreviewLabel(12, 3);

        Assert.Null(signer.VerifyPreview(label.Replace("-3-", "-4-")));
    }

    [Fact]
    public void LabelOf_AHostUnderTheWildcardOrigin_IsItsFirstLabel()
    {
        var o = new PreviewOptions("https", ".cowork-preview.example", null);
        var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        ctx.Request.Host = new("p12-3-abc-def.cowork-preview.example");

        Assert.Equal("p12-3-abc-def", o.LabelOf(ctx.Request));
    }

    [Fact]
    public void Reachable_WithoutAPreviewOrigin_IsOnlyOnThisMachine()
    {
        var o = new PreviewOptions(null, null, null);
        var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext();

        var reachable = new[] { "localhost", "127.0.0.1", "cowork.example" }.Select(h => { ctx.Request.Host = new(h, 5880); return o.Reachable(ctx.Request); });

        Assert.Equal([true, true, false], reachable);
    }

    [Fact]
    public void LabelOf_TheAppsOwnHost_IsNull()
    {
        var o = new PreviewOptions("https", ".cowork-preview.example", null);
        var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        ctx.Request.Host = new("cowork.example");

        Assert.Null(o.LabelOf(ctx.Request));
    }
}
