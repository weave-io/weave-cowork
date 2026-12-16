using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.Artifacts.PlanThread;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Canvas history: a canvas's versions as people pick them. Its changes are grouped into a version until nobody has changed it for five
/// minutes, or for at most thirty minutes of steady work; each version is named by its time and who changed it, and shows the canvas at its last
/// change. Researcher opens the plan "Q1 launch" in Rosa's thread; Rosa and Sam tick its steps at the minutes each test says.</summary>
public class CanvasHistoryTests
{
    /// <summary>A change of the plan by <paramref name="who"/>, <paramref name="minutes"/> after it was opened (the plan's own stream, at that time).</summary>
    static void Changes(ResearcherThread t, Person who, double minutes, int step = 1)
    {
        var opened = t.W.App.Sql().ExecuteScalar<long>("SELECT created_at FROM canvases WHERE id=@Q1Launch", new { Q1Launch });
        var patch = JsonSerializer.SerializeToNode(new[] { new { op = "replace", path = $"/steps/{step}/done", value = true } });
        t.W.App.Services.GetRequiredService<IEventStore>().Append([new NewEvent(Canvases.Stream(Q1Launch), "CanvasStateChanged",
            new { canvasId = Q1Launch, threadId = t.Thread, channelId = t.W.Channel, patch }, who.Id, OccurredAt: opened + (long)TimeSpan.FromMinutes(minutes).TotalMilliseconds)]);
    }

    static async Task<List<JsonElement>> History(Person who) => (await Canvas(who)).GetProperty("history").EnumerateArray().ToList();
    static (int From, int To) Span(JsonElement v) => (v.GetProperty("from").GetInt32(), v.GetProperty("to").GetInt32());

    [Fact]
    public async Task History_OfChangesMinutesApart_IsOneVersionEndingAtTheLastChange()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        Changes(t, t.W.Rosa, 1); Changes(t, t.W.Rosa, 3); Changes(t, t.W.Rosa, 7);

        var history = await History(t.W.Rosa);

        Assert.Equal([(1, 4)], history.Select(Span));
    }

    [Fact]
    public async Task History_AfterFiveQuietMinutes_StartsAnotherVersion()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        Changes(t, t.W.Rosa, 1); Changes(t, t.W.Rosa, 7);

        var history = await History(t.W.Rosa);

        Assert.Equal([(3, 3), (1, 2)], history.Select(Span));
    }

    [Fact]
    public async Task History_OfSteadyChangesForMoreThanHalfAnHour_StartsAnotherVersionAfterThirtyMinutes()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        Changes(t, t.W.Rosa, 4); Changes(t, t.W.Rosa, 8); Changes(t, t.W.Rosa, 12); Changes(t, t.W.Rosa, 16); Changes(t, t.W.Rosa, 20);
        Changes(t, t.W.Rosa, 24); Changes(t, t.W.Rosa, 28); Changes(t, t.W.Rosa, 32);

        var history = await History(t.W.Rosa);

        Assert.Equal([(9, 9), (1, 8)], history.Select(Span));
    }

    [Fact]
    public async Task AVersion_SaysWhoChangedIt_InTheOrderTheyFirstDid()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        Changes(t, t.W.Sam, 1); Changes(t, t.W.Rosa, 2, step: 2); Changes(t, t.W.Sam, 3);

        var history = await History(t.W.Rosa);

        Assert.Equal([t.W.ResearcherId, t.W.Sam.Id, t.W.Rosa.Id], history.Single().GetProperty("by").EnumerateArray().Select(x => x.GetInt64()));
    }

    [Fact]
    public async Task AVersion_SaysWhenItStartedAndEnded()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        Changes(t, t.W.Rosa, 10); Changes(t, t.W.Rosa, 12);
        var opened = t.W.App.Sql().ExecuteScalar<long>("SELECT created_at FROM canvases WHERE id=@Q1Launch", new { Q1Launch });

        var latest = (await History(t.W.Rosa))[0];

        Assert.Equal((opened + 600_000, opened + 720_000), (latest.GetProperty("start").GetInt64(), latest.GetProperty("end").GetInt64()));
    }

    [Fact]
    public async Task RebuildProjections_GivesTheSameHistory()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        Changes(t, t.W.Rosa, 1); Changes(t, t.W.Sam, 9);
        var before = (await History(t.W.Rosa)).Select(v => v.GetRawText()).ToList();

        t.W.App.Services.GetRequiredService<IEventStore>().RebuildProjections();

        Assert.Equal(before, (await History(t.W.Rosa)).Select(v => v.GetRawText()));
    }

    [Fact]
    public async Task Reply_QuotingAVersionOfThePlan_SaysWhenThatVersionWasMade()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        await t.Box.End();
        await Wait.Until(() => t.W.App.Events("TurnEnded").Count == 1, "the turn");
        Changes(t, t.W.Rosa, 20);
        var opened = t.W.App.Sql().ExecuteScalar<long>("SELECT created_at FROM canvases WHERE id=@Q1Launch", new { Q1Launch });

        var reply = await t.W.Rosa.Http.PostAsJsonAsync($"/api/channels/{t.W.Channel}/posts", new { body = "the rounding step is done", threadId = t.Thread, quote = new { canvasId = Q1Launch, version = 2 } });

        var quote = (await reply.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("meta").GetProperty("quote");
        Assert.Equal(opened + 1_200_000, quote.GetProperty("at").GetInt64());
    }
}

/// <summary>A document's versions: its edits (DocumentEdited, a batch per author every few seconds) are its changes, so a version is everything
/// written until it went quiet; picking one gives its text then, rebuilt from the edits recorded up to it. A named version is a name on one of
/// the document's versions, the stream version it was named at, as for every canvas.</summary>
public class DocumentHistoryTests
{
    static async Task Recorded(SplitPaymentsSpec w, Editor editor, string typed, int edits)
    {
        await w.RosasBrowser.Edit(w.Document, editor.Type(typed));
        w.Clock.Pass(SharedDocuments.BatchEvery);
        w.Docs.FlushDue();
        await Wait.Until(() => w.Edits.Count == edits, $"{edits} DocumentEdited");
    }

    static async Task<JsonElement> Document(SplitPaymentsSpec w, int? version = null) =>
        (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{w.Document}{(version is null ? "" : $"?version={version}")}")).GetProperty("document");

    [Fact]
    public async Task DocumentEdited_IsAChangeInTheDocumentsHistory()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();
        await Recorded(w, rosas, "export function split() {}", edits: 1);

        var history = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{w.Document}")).GetProperty("history").EnumerateArray().ToList();

        Assert.Equal(w.Edits[^1].Version, history.Single().GetProperty("to").GetInt32());
    }

    [Fact]
    public async Task Open_AnEarlierVersion_GivesTheTextRecordedUpToIt()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();
        await Recorded(w, rosas, "export function split() {}", edits: 1);
        await Recorded(w, rosas, "\n// the first card takes the cent", edits: 2);

        var then = await Document(w, w.Edits[0].Version);

        Assert.Equal("export function split() {}", then.GetProperty("text").GetString());
    }

    [Fact]
    public async Task Open_TheLatestVersion_GivesNoTextOfItsOwn()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();
        await Recorded(w, rosas, "export function split() {}", edits: 1);

        var now = await Document(w);

        Assert.Equal(JsonValueKind.Null, now.GetProperty("text").ValueKind);
    }

    [Fact]
    public async Task NameVersion_NamesTheStreamVersionItWasNamedAt()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();
        await Recorded(w, rosas, "export function split() {}", edits: 1);

        var named = await (await w.Rosa.Http.PostAsJsonAsync($"/api/canvases/{w.Document}/versions", new { name = "Ready for review" })).Content.ReadFromJsonAsync<JsonElement>();

        var stream = w.App.Events("DocumentVersionNamed").Single().Version;
        Assert.Equal((stream, stream), (named.GetProperty("version").GetInt32(), (await Document(w)).GetProperty("versions")[0].GetProperty("version").GetInt32()));
    }

    [Fact]
    public async Task Open_ANamedVersion_GivesItsTextAsItWasNamed()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();
        await w.RosasBrowser.Edit(w.Document, rosas.Type("export function split() {}"));
        var named = await (await w.Rosa.Http.PostAsJsonAsync($"/api/canvases/{w.Document}/versions", new { name = "Ready for review" })).Content.ReadFromJsonAsync<JsonElement>();
        await Recorded(w, rosas, "\n// later", edits: 2);

        var then = await Document(w, named.GetProperty("version").GetInt32());

        Assert.Equal("export function split() {}", then.GetProperty("text").GetString());
    }

    [Fact]
    public async Task NameVersion_RecordsTheEditsItHoldsBeforeIt()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();
        await w.RosasBrowser.Edit(w.Document, rosas.Type("export function split() {}"));

        (await w.Rosa.Http.PostAsJsonAsync($"/api/canvases/{w.Document}/versions", new { name = "Ready for review" })).EnsureSuccessStatusCode();

        Assert.True(w.Edits.Single().Version < w.App.Events("DocumentVersionNamed").Single().Version, "Rosa's edit is recorded before the version that holds it");
    }

    [Fact]
    public async Task NameVersion_IsNotAChange()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();
        await Recorded(w, rosas, "export function split() {}", edits: 1);

        (await w.Rosa.Http.PostAsJsonAsync($"/api/canvases/{w.Document}/versions", new { name = "Ready for review" })).EnsureSuccessStatusCode();

        var history = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{w.Document}")).GetProperty("history").EnumerateArray().ToList();
        Assert.Equal(w.Edits[^1].Version, history.Single().GetProperty("to").GetInt32());
    }

    [Fact]
    public async Task Reply_QuotingANamedVersion_SaysWhichNamedVersionItIs()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();
        await Recorded(w, rosas, "export function split() {}", edits: 1);
        var named = await (await w.Rosa.Http.PostAsJsonAsync($"/api/canvases/{w.Document}/versions", new { name = "Ready for review" })).Content.ReadFromJsonAsync<JsonElement>();

        var reply = await w.Rosa.Http.PostAsJsonAsync($"/api/channels/{w.Channel}/posts",
            new { body = "looks right to me", threadId = w.Thread, quote = new { canvasId = w.Document, version = named.GetProperty("version").GetInt32() } });

        Assert.Equal("v1 · Ready for review", (await reply.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("meta").GetProperty("quote").GetProperty("named").GetString());
    }
}
