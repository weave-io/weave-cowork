using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Projects;

/// <summary>The audit says in sentences how a project was set up and what its agents were allowed.</summary>
public class ProjectAuditTests
{
    [Theory]
    [InlineData("Alex created the project Checkout app.")]
    [InlineData("Alex added Rosa to Checkout app as a member.")]
    [InlineData("Alex added the repository `/srv/git/checkout-app.git` (branch main) to Checkout app as app.")]
    [InlineData("Alex created the channel #checkout-app in Checkout app.")]
    [InlineData("Alex added reviewer (Alex's agent) to Checkout app. It takes work from Alex only.")]
    [InlineData("Alex set reviewer (Alex's agent) to take work from the members of Checkout app in Checkout app.")]
    public async Task Audit_OfAProjectSetUpAndItsAgentWidened_Says(string sentence)
    {
        await using var w = await ProjectWorld.CheckoutApp(standup: true, reviewerTakesWorkFrom: "owner");
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/agents/{w.Reviewer.AgentId}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();

        await w.App.Services.GetRequiredService<ProjectionRunner>().CatchUpAsync();

        var audit = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/audit?limit=200");
        Assert.Contains(sentence, audit.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("sentence").GetString()));
    }
}
