using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests;

/// <summary>Alex (admin, lead), Rosa and Sam in the project "Checkout app" with #checkout-app; Jo outside it; reviewer, Alex's personal agent,
/// connected from "testbox".</summary>
public sealed record ProjectWorld(TestApp App, Person Alex, Person Rosa, Person Sam, Person Jo, long Project, long Channel, FakeRunner Reviewer) : IAsyncDisposable
{
    /// <param name="workspace">The project's workspace; a repository at /srv/git/checkout-app.git on main unless given.</param>
    /// <param name="standup">The project also has the voice channel #checkout-standup.</param>
    /// <param name="reviewerTakesWorkFrom">Enable reviewer in the project, taking work from "members" or "owner"; null leaves it out of the project.</param>
    public static async Task<ProjectWorld> CheckoutApp(object? workspace = null, bool standup = false, string? reviewerTakesWorkFrom = null)
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa"); var sam = await app.Join(alex, "sam", "Sam"); var jo = await app.Join(alex, "jo", "Jo");
        var reviewer = await FakeRunner.Enrol(app, alex, "reviewer");
        await reviewer.Connect();
        var channels = standup
            ? new[] { new { name = "checkout-app", kind = "text" }, new { name = "checkout-standup", kind = "voice" } }
            : new[] { new { name = "checkout-app", kind = "text" } };
        var r = await alex.Http.PostAsJsonAsync("/api/projects", new
        {
            name = "Checkout app", about = "Cart, payment and order confirmation", memberIds = new[] { rosa.Id, sam.Id },
            workspace = workspace ?? new { kind = "repository", url = "/srv/git/checkout-app.git", branch = "main" },
            channels,
        });
        r.EnsureSuccessStatusCode();
        var project = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        if (reviewerTakesWorkFrom is not null)
            (await alex.Http.PutAsJsonAsync($"/api/projects/{project}/agents/{reviewer.AgentId}", new { takesWorkFrom = reviewerTakesWorkFrom })).EnsureSuccessStatusCode();
        var ch = app.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='checkout-app'");
        return new ProjectWorld(app, alex, rosa, sam, jo, project, ch, reviewer);
    }

    public async ValueTask DisposeAsync() { await Reviewer.DisposeAsync(); App.Dispose(); }
}
