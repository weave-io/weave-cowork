using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>A project's setup command goes with each message to a sandbox, and its output is kept.</summary>
public class SetupCommandTests
{
    const string Setup = "sh scripts/agent-setup.sh";

    static Task<HttpResponseMessage> SetSetupCommand(TeamAgentWorld w, Person who, string command) =>
        who.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/setup", new { command });

    [Fact]
    public async Task SetupCommand_ByAContributor_IsForbidden()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await SetSetupCommand(w, w.Sam, "x");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Delivery_ToASandbox_CarriesTheSetupCommand()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        (await SetSetupCommand(w, w.Alex, Setup)).EnsureSuccessStatusCode();
        var (_, _, box) = await w.ARunningSandbox(w.Rosa, "@researcher hello");
        await using var _ = box;

        var d = await box.NextDelivery();

        Assert.Equal(Setup, d.SetupCommand);
    }

    [Fact]
    public async Task SetupOutput_IsKeptThoughTheTeamAgentDoesNotRecordToolOutput()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        (await SetSetupCommand(w, w.Alex, Setup)).EnsureSuccessStatusCode();
        var (thread, _, box) = await w.ASandboxInATurn(w.Rosa, "@researcher hello");
        await using var _ = box;

        await box.Conn.InvokeAsync("Stream", new StreamEvent(thread, StreamKinds.ToolStart, null, "cowork-setup", "setup: " + Setup, "execute", "running"));
        await box.Conn.InvokeAsync("Stream", new StreamEvent(thread, StreamKinds.ToolEnd, null, "cowork-setup", "setup: " + Setup, null, "completed", 22, "abcd", "installed 3 packages\n"));
        await box.End();

        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM events WHERE type='TurnEnded'") == 1, "the turn");
        Assert.Equal("installed 3 packages\n", w.Scalar<string>("SELECT json_extract(data,'$.output') FROM events WHERE type='ToolCallFinished'"));
    }

    [Fact]
    public async Task ProjectSettings_ShowTheSetupCommand()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        (await SetSetupCommand(w, w.Alex, Setup)).EnsureSuccessStatusCode();

        var settings = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.ProjectId}");

        Assert.Equal(Setup, settings.GetProperty("locked").GetProperty("setupCommand").GetString());
    }
}
