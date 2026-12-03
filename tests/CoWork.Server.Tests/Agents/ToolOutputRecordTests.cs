using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Agents;

/// <summary>
/// A tool call's output is recorded as its size and hash, unless the agent is set to record tool output, and then in full up to 64 kB, cut on a
/// character boundary. The posts the app reads never carry it.
/// </summary>
public class ToolOutputRecordTests
{
    sealed record AThread(PersonalAgentWorld World, long Root) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => World.DisposeAsync();
    }

    /// <summary>Alex says hi to reviewer; its runner has been sent it.</summary>
    static async Task<AThread> AThreadWithReviewer()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Alex.Post(w.Channel, "@reviewer hi")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        return new AThread(w, root);
    }

    static Task<HttpResponseMessage> AlexSetsReviewerToRecordToolOutput(PersonalAgentWorld w) =>
        w.Alex.Http.PutAsJsonAsync($"/api/agents/{w.Reviewer.AgentId}", new { displayName = "reviewer", about = "", instructions = "", harnessCommand = "opencode acp", agentFolder = "/tmp", recordToolOutput = true });

    static async Task<AThread> AThreadWithReviewerRecordingToolOutput()
    {
        var t = await AThreadWithReviewer();
        (await AlexSetsReviewerToRecordToolOutput(t.World)).EnsureSuccessStatusCode();
        return t;
    }

    static string Sha256(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    /// <summary>The runner runs a tool that outputs <paramref name="output"/>, and sends its size, its hash and the text itself.</summary>
    static async Task<JsonElement> ToolOutputs(AThread t, string output)
    {
        await t.World.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(t.Root, StreamKinds.ToolStart, null, "t1", "read", "read", "running"));
        await t.World.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(t.Root, StreamKinds.ToolEnd, null, "t1", null, null, "completed", Encoding.UTF8.GetByteCount(output), Sha256(output), output));
        return t.World.App.Events("ToolCallFinished").Single().Data;
    }

    static async Task<JsonElement> Agent(PersonalAgentWorld w) => await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/agents/{w.Reviewer.AgentId}");

    [Fact]
    public async Task ToolCallFinished_WhenTheAgentDoesNotRecordToolOutput_RecordsTheOutputsSize()
    {
        await using var t = await AThreadWithReviewer();

        var finished = await ToolOutputs(t, "secret contents");

        Assert.Equal(15, finished.GetProperty("outputBytes").GetInt64());
    }

    [Fact]
    public async Task ToolCallFinished_WhenTheAgentDoesNotRecordToolOutput_RecordsTheOutputsHash()
    {
        await using var t = await AThreadWithReviewer();

        var finished = await ToolOutputs(t, "secret contents");

        Assert.Equal(Sha256("secret contents"), finished.GetProperty("outputSha256").GetString());
    }

    /// <summary>The switch is off: even if a runner sends the text, the server doesn't keep it.</summary>
    [Fact]
    public async Task ToolCallFinished_WhenTheAgentDoesNotRecordToolOutput_DropsTheTextTheRunnerSent()
    {
        await using var t = await AThreadWithReviewer();

        var finished = await ToolOutputs(t, "secret contents");

        Assert.Equal(JsonValueKind.Null, finished.GetProperty("output").ValueKind);
    }

    [Fact]
    public async Task Agent_ByDefault_DoesNotRecordToolOutput()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var agent = await Agent(w);

        Assert.False(agent.GetProperty("recordToolOutput").GetBoolean());
    }

    [Fact]
    public async Task Agent_SetToRecordToolOutput_SaysItDoes()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        (await AlexSetsReviewerToRecordToolOutput(w)).EnsureSuccessStatusCode();

        Assert.True((await Agent(w)).GetProperty("recordToolOutput").GetBoolean());
    }

    [Fact]
    public async Task Agent_SetToRecordToolOutputDuringATurn_SendsItsRunnerNothing()
    {
        await using var t = await AThreadWithReviewer();

        (await AlexSetsReviewerToRecordToolOutput(t.World)).EnsureSuccessStatusCode();

        Assert.False(t.World.Reviewer.Delivered.Reader.TryRead(out _));
    }

    [Fact]
    public async Task ToolCallFinished_WhenTheAgentRecordsToolOutput_KeepsTheText()
    {
        await using var t = await AThreadWithReviewerRecordingToolOutput();

        var finished = await ToolOutputs(t, "hello output");

        Assert.Equal("hello output", finished.GetProperty("output").GetString());
    }

    [Fact]
    public async Task ToolCallFinished_WithOutputOver64kB_KeepsTheFirst64kB()
    {
        await using var t = await AThreadWithReviewerRecordingToolOutput();

        var finished = await ToolOutputs(t, new string('x', 70_000));

        Assert.Equal(64 * 1024, finished.GetProperty("output").GetString()!.Length);
    }

    [Fact]
    public async Task ToolCallFinished_WithOutputOver64kB_SaysItWasCut()
    {
        await using var t = await AThreadWithReviewerRecordingToolOutput();

        var finished = await ToolOutputs(t, new string('x', 70_000));

        Assert.True(finished.GetProperty("outputTruncated").GetBoolean());
    }

    [Fact]
    public async Task ToolCallFinished_WithOutputOver64kB_RecordsTheRealSize()
    {
        await using var t = await AThreadWithReviewerRecordingToolOutput();

        var finished = await ToolOutputs(t, new string('x', 70_000));

        Assert.Equal(70_000, finished.GetProperty("outputBytes").GetInt64());
    }

    [Fact]
    public async Task ToolPost_WhenTheAgentRecordsToolOutput_NeverCarriesTheOutput()
    {
        await using var t = await AThreadWithReviewerRecordingToolOutput();

        await ToolOutputs(t, "hello output");

        using var c = t.World.App.Sql();
        Assert.DoesNotContain("hello output", c.ExecuteScalar<string>("SELECT group_concat(meta) FROM posts WHERE kind='tool'"));
    }

    [Fact]
    public void Cap_TextOfTwoByteCharactersOver64kB_IsCutOnACharacterBoundary()
    {
        var (text, cut) = Dispatcher.Cap(new string('é', 40_000));

        Assert.True(cut);
        Assert.Equal(32 * 1024, text.Length);
    }

    [Fact]
    public void Cap_ShortText_IsKeptWhole()
    {
        var capped = Dispatcher.Cap("small");

        Assert.Equal(("small", false), capped);
    }
}
