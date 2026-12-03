using System.Net;
using System.Net.Http.Json;
using Dapper;

namespace CoWork.Server.Tests.Identity;

/// <summary>Invites: a person joins with an invite link an admin made, after signing in through the sign-in provider and choosing a handle.
/// A revoked, expired or used-up link is refused with a reason; a member who opens a link is just signed in.</summary>
public class InviteTests
{
    /// <summary>Someone new signs in through the sign-in provider from the invite and accepts it with their handle.</summary>
    static async Task<HttpResponseMessage> Accept(TestApp app, string code, string user)
    {
        var p = new Person(app, user);
        await app.Sso(p, FakeIssuer.For(user), "invite", code);
        return await p.Http.PostAsJsonAsync($"/api/invites/{code}/accept", new { handle = user, displayName = user });
    }

    static async Task<string> ARevokedInvite(TestApp app, Person admin)
    {
        var code = await app.Invite(admin);
        (await admin.Http.DeleteAsync($"/api/invites/{code}")).EnsureSuccessStatusCode();
        return code;
    }

    static async Task<string> AnExpiredInvite(TestApp app, Person admin)
    {
        var code = await app.Invite(admin);
        using var c = app.Sql();
        c.Execute("UPDATE invites SET expires_at=1 WHERE id=(SELECT invite_id FROM invite_codes WHERE code=@code)", new { code });
        return code;
    }

    static async Task<string> AnInviteForOne(TestApp app, Person admin)
    {
        var code = await app.Invite(admin);
        using var c = app.Sql();
        c.Execute("UPDATE invites SET max_uses=1 WHERE id=(SELECT invite_id FROM invite_codes WHERE code=@code)", new { code });
        return code;
    }

    /// <summary>Rosa has come back from the sign-in provider to an invite and is choosing her handle.</summary>
    static async Task<(Person Rosa, string Code, string Next)> RosaSignedInFromAnInvite(TestApp app, Person admin)
    {
        var code = await app.Invite(admin);
        var rosa = new Person(app, "rosa");
        var next = await app.Sso(rosa, FakeIssuer.For("rosa"), "invite", code);
        return (rosa, code, next);
    }

    [Fact]
    public async Task Accept_ARevokedInvite_IsRefusedAsGoneSayingItWasRevoked()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var code = await ARevokedInvite(app, alex);

        var r = await Accept(app, code, "a1");

        Assert.Equal(HttpStatusCode.Gone, r.StatusCode);
        Assert.Contains("revoked", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Accept_AnExpiredInvite_IsRefusedAsGoneSayingItExpired()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var code = await AnExpiredInvite(app, alex);

        var r = await Accept(app, code, "a2");

        Assert.Equal(HttpStatusCode.Gone, r.StatusCode);
        Assert.Contains("expired", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Accept_AnInviteForOne_LetsTheFirstPersonIn()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var code = await AnInviteForOne(app, alex);

        var r = await Accept(app, code, "a3");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Accept_AnInviteForOneAlreadyUsed_IsRefusedAsGoneSayingItIsUsedUp()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var code = await AnInviteForOne(app, alex);
        (await Accept(app, code, "a3")).EnsureSuccessStatusCode();

        var r = await Accept(app, code, "a4");

        Assert.Equal(HttpStatusCode.Gone, r.StatusCode);
        Assert.Contains("used up", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Accept_WithoutASignIn_IsRefused()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var code = await app.Invite(alex);

        var r = await app.CreateClient().PostAsJsonAsync($"/api/invites/{code}/accept", new { handle = "rosa", displayName = "Rosa" });

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task SingleSignOn_ForSomeoneNewFromAnInvite_SendsThemBackToTheInviteToChooseAHandle()
    {
        using var app = new TestApp();
        var alex = await app.Setup();

        var (_, code, next) = await RosaSignedInFromAnInvite(app, alex);

        Assert.Equal($"/invite/{code}", next);
    }

    [Fact]
    public async Task Accept_WithAHandleSomeoneHas_IsRefusedSayingSo()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var (rosa, code, _) = await RosaSignedInFromAnInvite(app, alex);

        var taken = await rosa.Http.PostAsJsonAsync($"/api/invites/{code}/accept", new { handle = "alex", displayName = "Rosa" });

        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Contains("Someone here is already @alex. Try another.", await taken.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Accept_WithAHandleThatIsNotAHandle_IsRefused()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var (rosa, code, _) = await RosaSignedInFromAnInvite(app, alex);

        var bad = await rosa.Http.PostAsJsonAsync($"/api/invites/{code}/accept", new { handle = "Rosa Ortega", displayName = "Rosa" });

        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Accept_WithAFreeHandle_SignsThePersonIn()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var (rosa, code, _) = await RosaSignedInFromAnInvite(app, alex);

        (await rosa.Http.PostAsJsonAsync($"/api/invites/{code}/accept", new { handle = "rosa", displayName = "Rosa" })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await rosa.Http.GetAsync("/api/bootstrap")).StatusCode);
    }

    /// <summary>The stored role of a person who isn't admin is "member" (a stored name; it isn't rewritten).</summary>
    [Fact]
    public async Task Accept_MakesAPersonWhoIsNotAdmin()
    {
        using var app = new TestApp();
        var alex = await app.Setup();

        var rosa = await app.Join(alex, "rosa", "Rosa");

        using var c = app.Sql();
        Assert.Equal("member", c.ExecuteScalar<string>("SELECT role FROM people WHERE member_id=@id", new { id = rosa.Id }));
    }

    [Fact]
    public async Task SingleSignOn_ForAMemberFromAnInvite_SendsThemHome()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); await app.Join(alex, "rosa", "Rosa");
        var code = await app.Invite(alex);

        var next = await app.Sso(new Person(app, "rosa"), FakeIssuer.For("rosa"), "invite", code);

        Assert.Equal("/", next);
    }

    [Fact]
    public async Task SingleSignOn_ForAMemberFromAnInvite_SignsThemIn()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); await app.Join(alex, "rosa", "Rosa");
        var code = await app.Invite(alex);
        var rosa = new Person(app, "rosa");

        await app.Sso(rosa, FakeIssuer.For("rosa"), "invite", code);

        Assert.Equal(HttpStatusCode.OK, (await rosa.Http.GetAsync("/api/bootstrap")).StatusCode);
    }

    [Fact]
    public async Task SingleSignOn_ForAMemberFromAnInvite_LeavesTheInviteUnused()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); await app.Join(alex, "rosa", "Rosa");
        var code = await app.Invite(alex);

        await app.Sso(new Person(app, "rosa"), FakeIssuer.For("rosa"), "invite", code);

        Assert.Equal(0, app.Sql().ExecuteScalar<int>("SELECT uses FROM invites i JOIN invite_codes ic ON ic.invite_id=i.id WHERE ic.code=@code", new { code }));
    }

    [Fact]
    public async Task MakeInvite_BySomeoneWhoIsNotAdmin_IsForbidden()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");

        var r = await rosa.Http.PostAsJsonAsync("/api/invites", new { });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }
}
