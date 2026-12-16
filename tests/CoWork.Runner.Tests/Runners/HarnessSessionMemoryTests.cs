using CoWork.Contracts;
using CoWork.Runner.Acp;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Runners;

/// <summary>What a harness session starts with from CoWork's memory (Agents' memory, slice 1): it goes in the first prompt, after the
/// instructions, and only there; never into a file in the workspace.</summary>
public class HarnessSessionMemoryTests
{
    const string Memory = "<cowork-memory>\nCheckout app's memory:\n- [mem-1] (learned, 16 Dec 2026) Migrations are numbered by hand.\n</cowork-memory>";

    static DeliverMessage AMessage(long thread, string text, string? memory = Memory) =>
        new(1, thread, 1, "fixer", "Be brief.", FakeHarness.Command(), Path.GetTempPath(), text, Memory: memory);

    [Fact]
    public async Task Deliver_TheFirstMessageInAThread_StartsTheHarnessSessionWithItsMemory()
    {
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink);

        await sink.Turn(adapter, AMessage(1, "ECHO one"));

        Assert.Contains("Migrations are numbered by hand.", sink.Said(1, 0));
    }

    [Fact]
    public async Task Deliver_ALaterMessageInTheSameThread_LeavesTheMemoryOut()
    {
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink);
        await sink.Turn(adapter, AMessage(1, "ECHO one"));

        await sink.Turn(adapter, AMessage(1, "ECHO two"));

        Assert.DoesNotContain("Migrations are numbered by hand.", sink.Said(1, 1));
    }

    [Fact]
    public void FirstPrompt_PutsTheInstructionsThenTheMemoryThenTheMessage()
    {
        var prompt = AcpAdapter.FirstPrompt(AMessage(1, "Add a migration."));

        Assert.Equal($"Be brief.\n\n{Memory}\n\nAdd a migration.", prompt);
    }

    [Fact]
    public void FirstPrompt_FromAServerThatSendsNoMemory_IsTheInstructionsAndTheMessage()
    {
        var prompt = AcpAdapter.FirstPrompt(AMessage(1, "Add a migration.", memory: null));

        Assert.Equal("Be brief.\n\nAdd a migration.", prompt);
    }
}
