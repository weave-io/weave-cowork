using System.Text.Json.Nodes;
using CoWork.Contracts;
using CoWork.Runner.Acp;

namespace CoWork.Runner.Tests.Runners;

/// <summary>What the adapter makes of a harness's session updates that aren't tool calls.</summary>
public class StreamEventMappingTests
{
    static JsonNode Update(string json) => JsonNode.Parse(json)!;

    [Fact]
    public void Map_AMessageChunk_BecomesATextEventInItsThread()
    {
        var chunk = Update("""{"sessionUpdate":"agent_message_chunk","content":{"type":"text","text":"Hi"}}""");

        var e = AcpAdapter.Map(7, chunk).Single();

        Assert.Equal((7L, StreamKinds.Text, "Hi"), (e.ThreadId, e.Kind, e.Text));
    }

    [Fact]
    public void Map_AThoughtChunk_IsIgnored()
    {
        var thought = Update("""{"sessionUpdate":"agent_thought_chunk","content":{"type":"text","text":"hmm"}}""");

        var events = AcpAdapter.Map(1, thought);

        Assert.Empty(events);
    }
}
