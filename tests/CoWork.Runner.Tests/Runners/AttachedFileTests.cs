using CoWork.Contracts;
using CoWork.Runner.Acp;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Runners;

/// <summary>Files sent with a message (everyday conversation, slice 10): the runner fetches each into the thread's workspace, under attachments/,
/// before the prompt, so the agent finds it where the prompt says.</summary>
public class AttachedFileTests
{
    static DeliverMessage AMessageWithAFile(long thread, string folder, string name = "refunds.csv") =>
        new(1, thread, 1, "reviewer", "Be brief.", FakeHarness.Command(), folder, "ECHO check the three odd rows", Files: [new AttachedFile("file-1", name, 12)]);

    [Fact]
    public async Task Deliver_WithAFile_PutsItInTheWorkspacesAttachments()
    {
        var folder = Directory.CreateTempSubdirectory("cowork-attach-").FullName;
        var sink = new RecordingSink(); sink.Files["file-1"] = "id,amount\n1,19.99\n";
        await using var adapter = new AcpAdapter(sink);

        await sink.Turn(adapter, AMessageWithAFile(8, folder));

        Assert.Equal("id,amount\n1,19.99\n", File.ReadAllText(Path.Combine(adapter.WorkspaceOf(8)!, "attachments", "refunds.csv")));
    }

    [Fact]
    public async Task Deliver_WithAFileOfANameAlreadyThere_KeepsBothWithANumber()
    {
        var folder = Directory.CreateTempSubdirectory("cowork-attach-").FullName;
        var sink = new RecordingSink(); sink.Files["file-1"] = "second";
        await using var adapter = new AcpAdapter(sink);
        await sink.Turn(adapter, AMessageWithAFile(9, folder));

        await sink.Turn(adapter, AMessageWithAFile(9, folder));

        Assert.Equal("second", File.ReadAllText(Path.Combine(adapter.WorkspaceOf(9)!, "attachments", "refunds-2.csv")));
    }

    [Fact]
    public async Task Deliver_WithAFileTheServerDoesntHave_StillRunsTheTurn()
    {
        var folder = Directory.CreateTempSubdirectory("cowork-attach-").FullName;
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink);

        await sink.Turn(adapter, AMessageWithAFile(10, folder));

        Assert.Contains("ECHO[", sink.Said(10));
    }
}
