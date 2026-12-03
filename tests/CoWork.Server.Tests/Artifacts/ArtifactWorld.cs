using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CoWork.Contracts;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>What the artifact tests share: the page researcher shows (reports/tax-apis/index.html with style.css and img/chart.png beside it),
/// what a runner uploads for a cowork_show call, and a thread in which researcher has shown it.</summary>
static class ArtifactWorld
{
    public const string PagePath = "reports/tax-apis/index.html";
    public static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);
    public static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
    public static string Page(string extra = "") =>
        $"<!doctype html><html><head><title>Tax APIs compared</title><link rel=stylesheet href=style.css></head><body><h1>Tax APIs</h1>{extra}<img src=img/chart.png></body></html>";

    /// <summary>What a runner sends for a cowork_show call: the manifest and the files as file0, file1 ….</summary>
    public static Task<HttpResponseMessage> Upload(TestApp app, string token, long thread, string requestId, string path, string entry, params (string Path, byte[] Bytes)[] files)
    {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(JsonSerializer.Serialize(new { path, entry, files = files.Select(f => new { path = f.Path, size = f.Bytes.LongLength }) })), "manifest");
        for (var i = 0; i < files.Length; i++) form.Add(new ByteArrayContent(files[i].Bytes), "file" + i, "file" + i);
        return Send(app, token, thread, requestId, form);
    }

    /// <summary>What a runner sends when it can't collect the file.</summary>
    public static Task<HttpResponseMessage> UploadError(TestApp app, string token, long thread, string requestId, string error) =>
        Send(app, token, thread, requestId, new MultipartFormDataContent { { new StringContent(JsonSerializer.Serialize(new { error })), "manifest" } });

    static async Task<HttpResponseMessage> Send(TestApp app, string token, long thread, string requestId, MultipartFormDataContent form)
    {
        var http = app.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/runner/artifacts/{requestId}") { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Cowork-Thread", thread.ToString());
        return await http.SendAsync(req);
    }

    /// <summary>The next file the server asks a runner to collect.</summary>
    public static async Task<CollectArtifact> NextCollect(System.Threading.Channels.Channel<CollectArtifact> collects)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return await collects.Reader.ReadAsync(cts.Token);
    }

    /// <summary>researcher shows the page from its sandbox: the tool asks the sandbox's runner, which uploads the page and its folder.
    /// Returns what the tool tells the agent.</summary>
    public static async Task<(string Text, bool Error)> ShowPage(ResearcherThread t, string extra = "")
    {
        var call = McpCall.Tool(t.W.App, t.Token, "cowork_show", new { path = PagePath });
        var ask = await NextCollect(t.Box.Collects);
        var up = await Upload(t.W.App, t.Token, t.Thread, ask.RequestId, PagePath, "index.html",
            ("index.html", Utf8(Page(extra))), ("style.css", Utf8("h1{color:teal}")), ("img/chart.png", Png));
        up.EnsureSuccessStatusCode();
        return await call;
    }

    /// <summary>Rosa asks researcher for a report; it says "Here is the report." and shows the page (artifact 1, version 1).</summary>
    public static async Task<(ResearcherThread T, (string Text, bool Error) Shown)> APageShownInRosasThread()
    {
        var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher a report I can share with finance");
        await t.Box.Say("Here is the report.");
        return (t, await ShowPage(t));
    }

    /// <summary>researcher has shown the page twice from the same path: version 1, then version 2 with the cost of 50,000 refunds a month.</summary>
    public static async Task<ResearcherThread> APageShownTwice()
    {
        var (t, _) = await APageShownInRosasThread();
        await ShowPage(t, "<p>50,000 refunds a month: €40</p>");
        return t;
    }

    /// <summary>The address of a version of artifact 1, as Rosa gets it.</summary>
    public static async Task<string> AddressOf(ResearcherThread t, int version)
    {
        var a = await t.W.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/artifacts/1");
        return a.GetProperty("versions").EnumerateArray().Single(v => v.GetProperty("version").GetInt32() == version).GetProperty("url").GetString()!;
    }
}
