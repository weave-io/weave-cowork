using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;

namespace CoWork.Server.Tests.Runners;

/// <summary>A personal agent's runner enrols with the one-time code the server gives when the agent is made, and gets its runner token.</summary>
public class EnrolmentTests
{
    /// <summary>Alex makes the personal agent reviewer and gets its enrolment code.</summary>
    static async Task<string> ReviewersCode(Person alex)
    {
        var r = await alex.Http.PostAsJsonAsync("/api/agents", new { handle = "reviewer", harnessCommand = "opencode acp", agentFolder = "/tmp" });
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
    }

    static Task<HttpResponseMessage> Enrol(TestApp app, string code) => app.CreateClient().PostAsJsonAsync("/api/runner/enrol", new EnrolRequest(code, "box"));

    [Fact]
    public async Task Enrol_WithTheAgentsCode_ReturnsTheAgentsHandle()
    {
        using var app = new TestApp();
        var code = await ReviewersCode(await app.Setup());

        var enrol = (await (await Enrol(app, code)).Content.ReadFromJsonAsync<EnrolResponse>())!;

        Assert.Equal("reviewer", enrol.Handle);
    }

    [Fact]
    public async Task Enrol_WithACodeAlreadyUsed_IsRefused()
    {
        using var app = new TestApp();
        var code = await ReviewersCode(await app.Setup());
        (await Enrol(app, code)).EnsureSuccessStatusCode();

        var again = await Enrol(app, code);

        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [Fact]
    public async Task Enrol_WithTheAgentsCode_ForgetsTheCode()
    {
        using var app = new TestApp();
        var code = await ReviewersCode(await app.Setup());

        (await Enrol(app, code)).EnsureSuccessStatusCode();

        using var c = app.Sql();
        Assert.Null(c.ExecuteScalar<string?>("SELECT code_hash FROM runner_secrets"));
    }

    [Fact]
    public async Task Enrol_WithAnExpiredCode_IsRefused()
    {
        using var app = new TestApp();
        var code = await ReviewersCode(await app.Setup());
        using (var c = app.Sql()) c.Execute("UPDATE agents SET code_expires=1");

        var r = await Enrol(app, code);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
