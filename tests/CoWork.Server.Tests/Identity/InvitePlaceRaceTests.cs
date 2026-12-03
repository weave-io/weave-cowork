using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Identity;

/// <summary>People racing for the last place on an invite can't all win: one joins, the others are told it's gone.</summary>
public class InvitePlaceRaceTests
{
    /// <summary>An invite with one place, and four people signed in with single sign-on through it, none of them joined yet.</summary>
    static async Task<(TestApp App, string Code, Person[] People)> FourPeopleAtAnInviteWithOnePlace()
    {
        var app = new TestApp();
        var alex = await app.Setup();
        var code = (await (await alex.Http.PostAsJsonAsync("/api/invites", new { maxUses = 1 })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
        var people = Enumerable.Range(0, 4).Select(i => new Person(app, $"user{i}")).ToArray();
        foreach (var p in people) await app.Sso(p, FakeIssuer.For(p.Handle), "invite", code);
        return (app, code, people);
    }

    [Fact]
    public async Task AcceptInvite_FourAtOnceForTheLastPlace_LetsOneInAndTellsTheRestItIsGone()
    {
        var (app, code, people) = await FourPeopleAtAnInviteWithOnePlace();
        using var _ = app;

        var joins = await Task.WhenAll(people.Select(p => p.Http.PostAsJsonAsync($"/api/invites/{code}/accept", new { handle = p.Handle, displayName = p.Handle })));

        Assert.Equal((1, 3), (joins.Count(r => r.StatusCode == HttpStatusCode.OK), joins.Count(r => r.StatusCode == HttpStatusCode.Gone)));
    }
}
