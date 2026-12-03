using CoWork.Contracts;
using CoWork.Runner.Acp;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Runners;

/// <summary>In a sandbox, the project's setup command runs once per thread, before the first prompt, and its output is a tool row.</summary>
public class SetupCommandTests : IDisposable
{
    const string TheSetupCommand = "echo installing; echo ok > .setup-done; echo installed 3 packages";
    readonly string _dir = Path.Combine(Path.GetTempPath(), $"cowork-eg-{Guid.NewGuid():N}");
    public SetupCommandTests() { Directory.CreateDirectory(_dir); }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    string TheSandboxsWorkspace => Path.Combine(_dir, "work", "repo");
    /// <summary>Where the sandbox remembers that the setup ran: in its home, on the thread's volume.</summary>
    string TheSetupMarker => Path.Combine(_dir, "work", "home", ".cowork", "setup.json");

    static DeliverMessage AMessageInTheSandbox(long delivery, string text) =>
        new(delivery, 42, 7, "researcher", "", FakeHarness.Command(), "", text, false, 9,
            new ThreadWorkspace(3, "app", "repository", "/srv/git/checkout-app.git", "main", null, "cowork/x-42"), TheSetupCommand);

    /// <summary>Two messages in a sandbox's thread, one turn after the other.</summary>
    async Task<RecordingSink> TwoTurnsInASandbox()
    {
        Directory.CreateDirectory(TheSandboxsWorkspace);
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink, new SessionStore(Path.Combine(_dir, "sessions.json")), Path.Combine(_dir, "runner"), sandboxWorkspace: TheSandboxsWorkspace) { SetupMarker = TheSetupMarker };
        await sink.Turn(adapter, AMessageInTheSandbox(1, "ECHO one"));
        await sink.Turn(adapter, AMessageInTheSandbox(2, "ECHO two"));
        return sink;
    }

    static StreamEvent TheSetupRowsEnd(RecordingSink sink) => sink.Events.Single(e => e.ToolId == AcpAdapter.SetupToolId && e.Kind == StreamKinds.ToolEnd);

    [Fact]
    public async Task Deliver_TwoMessagesInASandboxsThread_RunsTheSetupOnce()
    {
        var sink = await TwoTurnsInASandbox();

        var setup = sink.Events.Where(e => e.ToolId == AcpAdapter.SetupToolId).Select(e => e.Kind);
        Assert.Equal(new[] { StreamKinds.ToolStart, StreamKinds.ToolEnd }, setup);           // once, though two messages came
    }

    [Fact]
    public async Task Deliver_InASandboxsThread_ShowsTheSetupAsACompletedToolRowNamedByTheCommand()
    {
        var sink = await TwoTurnsInASandbox();

        var end = TheSetupRowsEnd(sink);
        Assert.Equal(("setup: " + TheSetupCommand, "completed"), (end.Title, end.Status));
    }

    [Fact]
    public async Task Deliver_InASandboxsThread_PutsTheSetupsOutputOnItsRow()
    {
        var sink = await TwoTurnsInASandbox();

        Assert.Equal("installing\ninstalled 3 packages\n", TheSetupRowsEnd(sink).Output);
    }

    [Fact]
    public async Task Deliver_InASandboxsThread_LeavesWhatTheSetupMadeInTheWorkspace()
    {
        await TwoTurnsInASandbox();

        Assert.True(File.Exists(Path.Combine(TheSandboxsWorkspace, ".setup-done")));
    }

    [Fact]
    public async Task Deliver_InASandboxsThread_MarksThatTheSetupRan()
    {
        await TwoTurnsInASandbox();

        Assert.True(File.Exists(TheSetupMarker));
    }

    [Fact]
    public async Task Deliver_InASandboxsThread_RunsTheSetupBeforeTheFirstPrompt()
    {
        var sink = await TwoTurnsInASandbox();

        var order = sink.Events.ToList();
        Assert.True(order.FindIndex(e => e.ToolId == AcpAdapter.SetupToolId && e.Kind == StreamKinds.ToolEnd) < order.FindIndex(e => e.Kind == StreamKinds.Text), "setup ran before the first prompt");
    }
}
