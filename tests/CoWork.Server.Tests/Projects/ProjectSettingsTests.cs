using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Projects;

/// <summary>A project's settings: leads and admins edit them, a contributor doesn't; the last lead stays; the page shows the repository, the
/// people with their roles, and the rules. Alex is admin and lead; Rosa is a contributor.</summary>
public class ProjectSettingsTests
{
    static Task<ProjectWorld> CheckoutApp() => ProjectWorld.CheckoutApp(standup: true);

    [Fact]
    public async Task EditProject_ByAContributor_IsForbidden()
    {
        await using var w = await CheckoutApp();

        var r = await w.Rosa.Http.PatchAsJsonAsync($"/api/projects/{w.Project}", new { about = "mine now" });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task AddPerson_ByAContributor_IsForbidden()
    {
        await using var w = await CheckoutApp();

        var r = await w.Rosa.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{w.Jo.Id}", new { role = "member" });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task AddFolder_ByAContributor_IsForbidden()
    {
        await using var w = await CheckoutApp();

        var r = await w.Rosa.Http.PostAsJsonAsync($"/api/projects/{w.Project}/workspaces", new { kind = "folder", path = "/x", host = "h" });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task RemovePerson_WhoIsTheLastLead_IsRefused()
    {
        await using var w = await CheckoutApp();

        var r = await w.Alex.Http.DeleteAsync($"/api/projects/{w.Project}/members/{w.Alex.Id}");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Settings_ListTheProjectsRepository()
    {
        await using var w = await CheckoutApp();

        var settings = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.Project}");

        Assert.Equal("repository", settings.GetProperty("workspaces")[0].GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Settings_ListPeopleWithTheirRoles()
    {
        await using var w = await CheckoutApp();

        var settings = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.Project}");

        Assert.Equal("lead", settings.GetProperty("people")[0].GetProperty("role").GetString());
    }

    [Fact]
    public async Task Settings_ListTheRules()
    {
        await using var w = await CheckoutApp();

        var settings = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.Project}");

        Assert.Contains(settings.GetProperty("rules").EnumerateArray(), r => r.GetString()!.Contains("A hook refuses pushes to `main`"));
    }
}
