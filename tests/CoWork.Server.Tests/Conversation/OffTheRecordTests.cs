using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Off the record (Conversation; memory, slice 3): whoever started a thread, or a lead, turns memory off for it (ThreadOffTheRecord in
/// thread-{root}) and back on (ThreadOnTheRecord). While it's off, agents keep nothing new from the thread, but still start with what they knew.
/// </summary>
public class OffTheRecordTests
{
    static Task<HttpResponseMessage> OffTheRecord(Person who, long thread, bool off = true) =>
        who.Http.PutAsJsonAsync($"/api/threads/{thread}/off-the-record", new { off });

    [Fact]
    public async Task OffTheRecord_ByWhoeverStartedTheThread_IsRecordedInTheThread()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher export the salary bands as CSV for finance");

        (await OffTheRecord(t.W.Sam, t.Thread)).EnsureSuccessStatusCode();

        var e = t.W.App.Events("ThreadOffTheRecord").Single();
        Assert.Equal(($"thread-{t.Thread}", (long?)t.W.Sam.Id), (e.StreamId, e.ActorId));
    }

    [Fact]
    public async Task OffTheRecord_BySomeoneWhoDidntStartItAndIsNoLead_IsForbidden()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher export the salary bands as CSV for finance");

        var res = await OffTheRecord(t.W.Rosa, t.Thread);

        Assert.Equal((HttpStatusCode.Forbidden, 0), (res.StatusCode, t.W.App.Events("ThreadOffTheRecord").Count));
    }

    [Fact]
    public async Task OffTheRecord_ByALeadOfTheProject_IsRecorded()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher export the salary bands as CSV for finance");
        (await t.W.Alex.Http.PutAsJsonAsync($"/api/projects/{t.W.ProjectId}/members/{t.W.Rosa.Id}", new { role = "lead" })).EnsureSuccessStatusCode();

        (await OffTheRecord(t.W.Rosa, t.Thread)).EnsureSuccessStatusCode();

        Assert.Single(t.W.App.Events("ThreadOffTheRecord"));
    }

    [Fact]
    public async Task OffTheRecord_IsInTheThreadForEveryoneWhoSeesIt()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher export the salary bands as CSV for finance");
        await OffTheRecord(t.W.Sam, t.Thread);

        var thread = await t.W.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{t.Thread}");

        Assert.Equal(t.W.Sam.Id, thread.GetProperty("thread").GetProperty("offTheRecord").GetProperty("by").GetInt64());
    }

    [Fact]
    public async Task BackOnTheRecord_LeavesNoMarkOnTheThread()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher export the salary bands as CSV for finance");
        await OffTheRecord(t.W.Sam, t.Thread);

        (await OffTheRecord(t.W.Sam, t.Thread, off: false)).EnsureSuccessStatusCode();

        var thread = await t.W.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{t.Thread}");
        Assert.False(thread.GetProperty("thread").TryGetProperty("offTheRecord", out _));
    }

    [Fact]
    public async Task Remember_OffTheRecord_IsRefusedAndSaysWhy()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher export the salary bands as CSV for finance");
        await OffTheRecord(t.W.Sam, t.Thread);

        var refused = await t.Remember("Finance wants the salary bands export as CSV with a header row.", how: "Sam asked for it in this thread.");

        Assert.Equal((true, true, 0), (refused.Error, refused.Text.Contains("off the record"), t.W.App.Events("MemorySaved").Count));
    }

    [Fact]
    public async Task Remember_OffTheRecord_KeepsNothingForThePersonEither()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher from now on, CSVs with a header row");
        await OffTheRecord(t.W.Sam, t.Thread);

        await t.RememberWhatTheySaid("CSVs for Sam have a header row.");

        Assert.Empty(t.W.App.Events("MemorySaved"));
    }

    [Fact]
    public async Task Remember_BackOnTheRecord_KeepsItAgain()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await OffTheRecord(t.W.Sam, t.Thread);
        await OffTheRecord(t.W.Sam, t.Thread, off: false);

        await t.Remember(MemoryWorld.MigrationTrap);

        Assert.Single(t.W.App.Events("MemorySaved"));
    }

    [Fact]
    public async Task ALaterTurnOffTheRecord_StillStartsWithWhatItKnew()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Alex.Tell("project", w.ProjectId, "Refund tests use amounts of 0.50 or more.");
        await using var t = await ResearcherThread.StartedBy(x => x.Sam, "@researcher export the salary bands as CSV for finance", w);
        await OffTheRecord(w.Sam, t.Thread);
        await t.Box.End();

        await w.Sam.Post(w.Channel, "@researcher and add the bonus column", t.Thread);

        Assert.Contains("0.50 or more", (await t.Box.NextDelivery()).Memory);
    }
}
