using System.Net;

namespace CoWork.Server.Tests.Identity;

/// <summary>An admin removes a person: their sign-in ends at once, and signing in again through the sign-in provider doesn't let them back in.</summary>
public class PersonRemovalTests
{
    /// <summary>Lumen Labs, set up by Alex; Rosa joined and Alex has removed her.</summary>
    static async Task<(TestApp App, Person Rosa)> RosaRemoved()
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        (await alex.Http.DeleteAsync($"/api/people/{rosa.Id}")).EnsureSuccessStatusCode();
        return (app, rosa);
    }

    [Fact]
    public async Task RemovePerson_EndsTheirSignIn()
    {
        var (app, rosa) = await RosaRemoved();
        using var _app = app;

        var r = await rosa.Http.GetAsync("/api/bootstrap");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task SingleSignOn_ForARemovedPerson_SendsTheBrowserHome()
    {
        var (app, _) = await RosaRemoved();
        using var _app = app;

        var next = await app.Sso(new Person(app, "rosa"), FakeIssuer.For("rosa"));

        Assert.Equal("/", next);
    }

    [Fact]
    public async Task SingleSignOn_ForARemovedPerson_DoesNotSignThemIn()
    {
        var (app, _) = await RosaRemoved();
        using var _app = app;
        var again = new Person(app, "rosa");

        await app.Sso(again, FakeIssuer.For("rosa"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await again.Http.GetAsync("/api/bootstrap")).StatusCode);
    }
}
