using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Projects;

/// <summary>Making a project: a client that still sends a project's repository or folder as `workspace` (its name before 3 December 2026)
/// is told the field is `folder` now, rather than getting a project with no repository or folder. Alex is admin.</summary>
public class ProjectCreationTests
{
    static object CheckoutAppSentAsWorkspace() => new
    {
        name = "Checkout app", about = "Cart, payment and order confirmation",
        workspace = new { kind = "repository", url = "/srv/git/checkout-app.git", branch = "main" },
    };

    static async Task<string?> ErrorOf(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("error", out var e) ? e.GetString() : null;

    [Fact]
    public async Task CreateProject_WithItsRepositoryAsWorkspace_SaysTheFieldIsFolderNow()
    {
        using var app = new TestApp();
        var alex = await app.Setup();

        var r = await alex.Http.PostAsJsonAsync("/api/projects", CheckoutAppSentAsWorkspace());

        Assert.Equal((HttpStatusCode.BadRequest, "`workspace` is now `folder`."), (r.StatusCode, await ErrorOf(r)));
    }
}
