using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Agents.Memory;

/// <summary>
/// What a harness session starts with of people's own memory (Agents; memory, slice 2). Anyone who can talk to an agent can ask it what it was
/// told, so a person's memory goes in whole only where they alone can talk to the agent (their direct message with it); in a shared thread only
/// the memories they marked fine in shared threads, only in work they gave, and only where everyone there may see where each was learned.
/// Nobody else's, ever. The demos: reviewer keeps Rosa's three-findings rule and Sam's reviews are unchanged; what Rosa tells the researcher in
/// her direct message, nobody else can see or make it repeat.
/// </summary>
public class StartsWithYourMemoryTests
{
    const string ThreeFindings = "Three findings at most in a review, most severe first.";
    const string Dyslexic = "Rosa is dyslexic: write for her in short sentences and lists.";

    /// <summary>Rosa told the researcher, in a thread in #checkout-app, to list three findings at most; the save went to her own memory.</summary>
    static async Task<TeamAgentWorld> RosasThreeFindingsRule(bool fineInSharedThreads)
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 4);
        var t = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher review #240. From now on: three findings at most.", w);
        await t.RememberWhatTheySaid(ThreeFindings);
        if (fineInSharedThreads) await w.Rosa.MarkFineInSharedThreads(w.App.LastMemoryId());
        await t.Box.End();
        return w;
    }

    /// <summary>Rosa told the researcher, in her direct message with it, that she's dyslexic.</summary>
    static async Task<TeamAgentWorld> RosaToldItInHerDirectMessage()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 4);
        var dm = await w.DirectMessage(w.Rosa, "From now on: I'm dyslexic, so short sentences and lists for me.");
        await dm.RememberWhatTheySaid(Dyslexic);
        await dm.Box.End();
        return w;
    }

    [Fact]
    public async Task SharedThread_RosaGaveTheWork_StartsWithTheMemoryShe_MarkedFineInSharedThreads()
    {
        await using var w = await RosasThreeFindingsRule(fineInSharedThreads: true);

        await using var next = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher review #241", w);

        Assert.Contains(ThreeFindings, next.First!.Memory);
    }

    [Fact]
    public async Task SharedThread_RosaGaveTheWork_DoesntStartWithAMemoryOfHersSheDidntMark()
    {
        await using var w = await RosasThreeFindingsRule(fineInSharedThreads: false);

        await using var next = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher review #241", w);

        Assert.DoesNotContain(ThreeFindings, next.First!.Memory ?? "");
    }

    [Fact]
    public async Task SharedThread_SamGaveTheWork_NeverStartsWithRosasMemory()
    {
        await using var w = await RosasThreeFindingsRule(fineInSharedThreads: true);

        await using var sams = await ResearcherThread.StartedBy(x => x.Sam, "@researcher review #242", w);

        Assert.DoesNotContain(ThreeFindings, sams.First!.Memory ?? "");
    }

    [Fact]
    public async Task HerDirectMessage_StartsWithAllOfHerMemory()
    {
        await using var w = await RosaToldItInHerDirectMessage();

        await using var next = await w.DirectMessage(w.Rosa, "Summarise yesterday's refunds.");

        Assert.Contains(Dyslexic, next.First!.Memory);
    }

    [Fact]
    public async Task SharedThread_RosaGaveTheWork_DoesntStartWithWhatSheToldItInHerDirectMessage()
    {
        await using var w = await RosaToldItInHerDirectMessage();

        await using var shared = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher summarise yesterday's refunds", w);

        Assert.DoesNotContain(Dyslexic, shared.First!.Memory ?? "");
    }

    [Fact]
    public async Task SamsDirectMessage_NeverStartsWithWhatRosaToldItInHers()
    {
        await using var w = await RosaToldItInHerDirectMessage();

        await using var sams = await w.DirectMessage(w.Sam, "How should you write for the people here?");

        Assert.DoesNotContain(Dyslexic, sams.First!.Memory ?? "");
    }

    [Fact]
    public async Task AMarkedMemory_LearnedWhereNotEveryoneInTheThreadMaySee_IsntStartedWith()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 4);
        var incident = await w.Rosa.Channel("payments-incident", priv: true);
        var about = (await w.Rosa.Post(incident, "Northwind's refunds are paused until 5 January.")).GetProperty("id").GetInt64();
        var side = await w.SideConversation(w.Rosa, about, "From now on: tell me before you touch Northwind's refunds.");
        await side.RememberWhatTheySaid("Tell Rosa before touching Northwind's refunds: they're paused until 5 January.");
        await w.Rosa.MarkFineInSharedThreads(w.App.LastMemoryId());
        await side.Box.End();

        await using var shared = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher retry the failed refunds", w);

        Assert.DoesNotContain("Northwind", shared.First!.Memory ?? "");
    }

    [Fact]
    public async Task SharedThread_RecordsNothingOfRosasMemoryInTheThreadsStream()
    {
        await using var w = await RosasThreeFindingsRule(fineInSharedThreads: true);

        await using var next = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher review #241", w);

        Assert.Empty(w.App.Events("MemoryLoaded").Where(e => e.StreamId == $"thread-{next.Thread}"));
    }

    [Fact]
    public async Task WhatItStartedWith_ForSam_NeitherShowsNorCountsRosasMemory()
    {
        await using var w = await RosasThreeFindingsRule(fineInSharedThreads: true);
        await using var next = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher review #241", w);

        var panel = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{next.Thread}/memory");

        var agent = panel.GetProperty("agents")[0];
        Assert.Equal((0, 0, 0, 0), (agent.GetProperty("memories").GetArrayLength(), agent.GetProperty("tokens").GetInt32(), agent.GetProperty("leftOut").GetInt32(),
            agent.GetProperty("yours").GetProperty("memories").GetArrayLength()));
    }

    [Fact]
    public async Task WhatItStartedWith_ForRosa_ShowsHersAsHers()
    {
        await using var w = await RosasThreeFindingsRule(fineInSharedThreads: true);
        await using var next = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher review #241", w);

        var panel = await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{next.Thread}/memory");

        var yours = panel.GetProperty("agents")[0].GetProperty("yours").GetProperty("memories").EnumerateArray().Select(m => m.GetProperty("text").GetString());
        Assert.Equal([ThreeFindings], yours);
    }
}
