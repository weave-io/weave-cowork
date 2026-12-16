using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.EventStore;

/// <summary>
/// The async projections (the views: audit, unread, agent activity, search) keep a checkpoint that follows the log. A view that is lost
/// (a bug, a restore) comes back row for row, by catching up from a checkpoint of zero or by an admin's rebuild, and a rebuild drops rows
/// no event explains.
/// </summary>
public class AsyncProjectionRebuildTests
{
    public static TheoryData<string> EveryView => new() { "audit", "unread", "agent-activity", "search", "canvas-reads" };

    /// <summary>The reviewer story, the reviewer opening a plan and reading it, then Rosa reads #checkout-app and Alex mentions her once more:
    /// every view has rows.</summary>
    static async Task<PersonalAgentWorld> AStoryForEveryView()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.TheReviewerStory();
        var release = (await w.Alex.Post(w.Channel, "@reviewer keep a plan for the release")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_canvas_open", new { kind = "plan", input = new { name = "Release" } }, release);
        await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_canvas_read", new { canvasId = 1 }, release);
        await w.Reviewer.End(release);
        await w.Rosa.Http.PostAsync($"/api/channels/{w.Channel}/read", null);
        await w.Alex.Post(w.Channel, "@rosa one more");
        await w.App.SettleViews();
        return w;
    }

    static IAsyncProjection View(TestApp app, string name) => app.Services.GetRequiredService<ProjectionRunner>().Projections.Single(p => p.Name == name);
    static long Head(TestApp app) => app.Services.GetRequiredService<IEventStore>().Head();

    static Dictionary<string, string> Dump(TestApp app, IEnumerable<string> tables)
    {
        using var c = app.Sql();
        return tables.ToDictionary(t => t, t => string.Join("\n", c.Query($"SELECT * FROM {t} ORDER BY rowid").Select(r => JsonSerializer.Serialize((IDictionary<string, object>)r))));
    }

    /// <summary>The view is lost: its tables emptied (ids too) and its checkpoint back to zero.</summary>
    static void Lose(TestApp app, IAsyncProjection view)
    {
        using var c = app.Sql();
        foreach (var t in view.Tables) { c.Execute($"DELETE FROM {t}"); c.Execute("DELETE FROM sqlite_sequence WHERE name=@t", new { t }); }
        c.Execute("UPDATE projection_checkpoints SET position=0 WHERE name=@n", new { n = view.Name });
    }

    static async Task<string[]> AuditSentences(Person p) =>
        (await p.Http.GetFromJsonAsync<JsonElement>("/api/audit")).GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("sentence").GetString()!).ToArray();

    [Fact]
    public async Task ProjectionStatus_ListsEveryView()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var status = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/admin/projections");

        Assert.Equal(new[] { "agent-activity", "audit", "canvas-reads", "catalogue", "refusals", "search", "unread" }, status.EnumerateArray().Select(s => s.GetProperty("name").GetString()!).OrderBy(x => x));
    }

    [Fact]
    public async Task ProjectionStatus_AfterTheViewsCatchUp_PutsEachAtTheHeadOfTheLog()
    {
        await using var w = await AStoryForEveryView();

        var status = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/admin/projections");

        Assert.All(status.EnumerateArray(), s => Assert.Equal(Head(w.App), s.GetProperty("position").GetInt64()));
    }

    /// <summary>The story reaches every view: if one has no rows, the rebuild tests below prove nothing for it.</summary>
    [Theory, MemberData(nameof(EveryView))]
    public async Task View_AfterTheStory_HasRows(string name)
    {
        await using var w = await AStoryForEveryView();

        var rows = Dump(w.App, View(w.App, name).Tables);

        Assert.Contains(rows.Values, v => v.Length > 0);
    }

    [Theory, MemberData(nameof(EveryView))]
    public async Task CatchUp_OfALostViewFromACheckpointOfZero_BringsBackEveryRow(string name)
    {
        await using var w = await AStoryForEveryView();
        var before = Dump(w.App, View(w.App, name).Tables);
        Lose(w.App, View(w.App, name));

        await w.App.SettleViews();

        Assert.Equal(before, Dump(w.App, View(w.App, name).Tables));
    }

    [Theory, MemberData(nameof(EveryView))]
    public async Task Rebuild_ByAnAdmin_ReplaysTheWholeLog(string name)
    {
        await using var w = await AStoryForEveryView();

        var r = await w.Alex.Http.PostAsync($"/api/admin/projections/{name}/rebuild", null);

        r.EnsureSuccessStatusCode();
        Assert.True((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("replayed").GetInt32() >= Head(w.App) - 1);
    }

    [Theory, MemberData(nameof(EveryView))]
    public async Task Rebuild_ByAnAdmin_GivesTheSameRows(string name)
    {
        await using var w = await AStoryForEveryView();
        var before = Dump(w.App, View(w.App, name).Tables);

        (await w.Alex.Http.PostAsync($"/api/admin/projections/{name}/rebuild", null)).EnsureSuccessStatusCode();

        Assert.Equal(before, Dump(w.App, View(w.App, name).Tables));
    }

    [Theory, MemberData(nameof(EveryView))]
    public async Task Rebuild_ByAnAdmin_LeavesTheCheckpointAtTheHeadOfTheLog(string name)
    {
        await using var w = await AStoryForEveryView();

        (await w.Alex.Http.PostAsync($"/api/admin/projections/{name}/rebuild", null)).EnsureSuccessStatusCode();

        using var c = w.App.Sql();
        Assert.Equal(Head(w.App), c.ExecuteScalar<long>("SELECT position FROM projection_checkpoints WHERE name=@name", new { name }));
    }

    /// <summary>The audit answers from its view: a row put there shows (so the rebuild test below sees a row go).</summary>
    [Fact]
    public async Task Audit_WithARowInItsView_ShowsIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        using (var c = w.App.Sql()) c.Execute("INSERT INTO audit_entries(id, kind, occurred_at, sentence) VALUES (999999,'event',1,'Nobody did anything.')");

        var sentences = await AuditSentences(w.Alex);

        Assert.Contains("Nobody did anything.", sentences);
    }

    [Fact]
    public async Task Rebuild_OfAViewWithARowNoEventExplains_DropsThatRow()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        using (var c = w.App.Sql()) c.Execute("INSERT INTO audit_entries(id, kind, occurred_at, sentence) VALUES (999999,'event',1,'Nobody did anything.')");

        (await w.Alex.Http.PostAsync("/api/admin/projections/audit/rebuild", null)).EnsureSuccessStatusCode();

        Assert.DoesNotContain("Nobody did anything.", await AuditSentences(w.Alex));
    }

    [Fact]
    public async Task Rebuild_BySomeoneWhoIsNotAnAdmin_IsForbidden()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var r = await w.Rosa.Http.PostAsync("/api/admin/projections/audit/rebuild", null);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Rebuild_OfAViewThatDoesNotExist_IsNotFound()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var r = await w.Alex.Http.PostAsync("/api/admin/projections/nope/rebuild", null);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }
}
