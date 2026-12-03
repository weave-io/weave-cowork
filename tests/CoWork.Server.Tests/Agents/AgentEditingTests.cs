using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Agents;

/// <summary>Editing an agent: its owner or an admin may change it, nobody else may read or change it, and its instructions go only to them.</summary>
public class AgentEditingTests
{
    const string QuotedHarnessCommand = "/usr/bin/opencode acp --flag \"two words\"";

    sealed record AgentEdit(string displayName, string about, string instructions, string harnessCommand, string agentFolder);

    static readonly AgentEdit NewSettings = new("Reviewer", "new about", "new instructions", QuotedHarnessCommand, "/w2");

    sealed record World(TestApp App, Person Alex, Person Rosa, Person Sam, JsonElement Made) : IDisposable
    {
        public long Reviewer => Made.GetProperty("agentId").GetInt64();
        public void Dispose() => App.Dispose();
    }

    /// <summary>Lumen Labs with Alex (admin), Rosa and Sam; Rosa has made reviewer, her personal agent, with instructions only she and admins see.</summary>
    static async Task<World> RosasReviewer()
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa"); var sam = await app.Join(alex, "sam", "Sam");
        var made = await (await rosa.Http.PostAsJsonAsync("/api/agents", new { handle = "reviewer", about = "a", instructions = "secret plan", harnessCommand = "opencode acp", agentFolder = "/w" })).Content.ReadFromJsonAsync<JsonElement>();
        return new World(app, alex, rosa, sam, made);
    }

    static async Task<string?> ErrorOf(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("error", out var e) ? e.GetString() : null;

    static Task<HttpResponseMessage> Edit(Person who, long agent, AgentEdit edit) => who.Http.PutAsJsonAsync($"/api/agents/{agent}", edit);

    [Fact]
    public async Task MakeAgent_ByAPerson_SaysItsHandle()
    {
        using var w = await RosasReviewer();

        Assert.Equal("reviewer", w.Made.GetProperty("handle").GetString());
    }

    [Fact]
    public async Task EditAgent_BySomeoneWhoIsNeitherItsOwnerNorAdmin_IsForbidden()
    {
        using var w = await RosasReviewer();

        var r = await Edit(w.Sam, w.Reviewer, NewSettings);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task ReadAgent_BySomeoneWhoIsNeitherItsOwnerNorAdmin_IsForbidden()
    {
        using var w = await RosasReviewer();

        var r = await w.Sam.Http.GetAsync($"/api/agents/{w.Reviewer}");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task EditAgent_WithABlankAgentFolder_IsRefused()
    {
        using var w = await RosasReviewer();

        var r = await Edit(w.Rosa, w.Reviewer, NewSettings with { agentFolder = " " });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    /// <summary>`workspace` was the agent folder's name in the API before 3 December 2026; a client still sending it is told its new name.</summary>
    [Fact]
    public async Task MakeAgent_WithItsAgentFolderAsWorkspace_SaysTheFieldIsAgentFolderNow()
    {
        using var w = await RosasReviewer();

        var r = await w.Rosa.Http.PostAsJsonAsync("/api/agents", new { handle = "tester", instructions = "Run the tests.", harnessCommand = "opencode acp", workspace = "/w" });

        Assert.Equal((HttpStatusCode.BadRequest, "`workspace` is now `agentFolder`."), (r.StatusCode, await ErrorOf(r)));
    }

    [Fact]
    public async Task EditAgent_WithItsAgentFolderAsWorkspace_SaysTheFieldIsAgentFolderNow()
    {
        using var w = await RosasReviewer();

        var r = await w.Rosa.Http.PutAsJsonAsync($"/api/agents/{w.Reviewer}", new { displayName = "Reviewer", about = "a", instructions = "secret plan", harnessCommand = "opencode acp", workspace = "/w2" });

        Assert.Equal((HttpStatusCode.BadRequest, "`workspace` is now `agentFolder`."), (r.StatusCode, await ErrorOf(r)));
    }

    [Fact]
    public async Task EditAgent_ByItsOwner_IsAccepted()
    {
        using var w = await RosasReviewer();

        var r = await Edit(w.Rosa, w.Reviewer, NewSettings);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task EditAgent_ByAnAdmin_IsAccepted()
    {
        using var w = await RosasReviewer();

        var r = await Edit(w.Alex, w.Reviewer, NewSettings with { about = "by admin" });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task EditAgent_ByAnAdminAfterItsOwner_ChangesItsAboutInstructionsAgentFolderAndDisplayName()
    {
        using var w = await RosasReviewer();
        (await Edit(w.Rosa, w.Reviewer, NewSettings)).EnsureSuccessStatusCode();

        (await Edit(w.Alex, w.Reviewer, NewSettings with { about = "by admin" })).EnsureSuccessStatusCode();

        var now = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/agents/{w.Reviewer}");
        Assert.Equal(("by admin", "new instructions", "/w2", "Reviewer"), (now.GetProperty("about").GetString(), now.GetProperty("instructions").GetString(), now.GetProperty("agentFolder").GetString(), now.GetProperty("displayName").GetString()));
    }

    [Fact]
    public async Task EditAgent_WithAQuotedArgumentInItsHarnessCommand_ReadsTheCommandBackAsWritten()
    {
        using var w = await RosasReviewer();

        (await Edit(w.Rosa, w.Reviewer, NewSettings)).EnsureSuccessStatusCode();

        var now = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/agents/{w.Reviewer}");
        Assert.Equal(QuotedHarnessCommand, now.GetProperty("harnessCommand").GetString());
    }

    [Fact]
    public async Task EditAgent_WithAQuotedArgumentInItsHarnessCommand_StoresTheCommandAsSeparateArguments()
    {
        using var w = await RosasReviewer();

        (await Edit(w.Rosa, w.Reviewer, NewSettings)).EnsureSuccessStatusCode();

        using var c = w.App.Sql();
        Assert.Equal("[\"/usr/bin/opencode\",\"acp\",\"--flag\",\"two words\"]", c.ExecuteScalar<string>("SELECT harness_command FROM agents WHERE member_id=@id", new { id = w.Reviewer }));
    }

    /// <summary>Instructions only go to the owner and admins, from the agent itself; bootstrap, which every member gets, never carries them.</summary>
    [Fact]
    public async Task Bootstrap_AfterAnAgentIsEdited_DoesNotCarryItsInstructions()
    {
        using var w = await RosasReviewer();
        (await Edit(w.Rosa, w.Reviewer, NewSettings)).EnsureSuccessStatusCode();

        var boot = await w.Rosa.Http.GetStringAsync("/api/bootstrap");

        Assert.DoesNotContain("new instructions", boot);
    }
}
