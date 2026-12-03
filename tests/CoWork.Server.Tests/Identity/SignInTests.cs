using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Identity;

/// <summary>Signing in: every API needs a sign-in, and a person signs in only through the server's sign-in provider, never with a password.
/// Who someone is is the provider's issuer and subject, never the email.</summary>
public class SignInTests
{
    static readonly FakeIssuer.Identity SamWithoutAUsername = new("00u9sam", "sam.patel@elsewhere.test", "Sam Patel", null);

    static async Task<JsonElement> Pending(Person p) => (await p.Http.GetFromJsonAsync<JsonElement>("/api/auth/pending")).GetProperty("pending");
    static async Task<HttpStatusCode> Bootstrap(Person p) => (await p.Http.GetAsync("/api/bootstrap")).StatusCode;

    /// <summary>Lumen Labs, set up by Alex, with Rosa in it.</summary>
    static async Task<(TestApp App, Person Alex, Person Rosa)> LumenLabsWithAlexAndRosa()
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        return (app, alex, rosa);
    }

    /// <summary>Lumen Labs, set up by Alex; Sam, whom the sign-in provider knows (without a username) but who has no invite, has signed in.</summary>
    static async Task<(TestApp App, Person Sam, string Next)> SamSignedInWithoutAnInvite()
    {
        var app = new TestApp();
        await app.Setup();
        var sam = new Person(app, "sam");
        var next = await app.Sso(sam, SamWithoutAUsername);
        return (app, sam, next);
    }

    /// <summary>Lumen Labs, set up by Alex; the sign-in provider said no to Sam.</summary>
    static async Task<(TestApp App, Person Sam, string Next)> SamRefusedByTheSignInProvider()
    {
        var app = new TestApp();
        await app.Setup();
        var sam = new Person(app, "sam");
        var next = await app.Sso(sam, FakeIssuer.For("sam"), refuse: true);
        return (app, sam, next);
    }

    [Fact]
    public async Task Api_WithoutASignIn_IsRefused()
    {
        using var app = new TestApp();

        var r = await app.CreateClient().GetAsync("/api/bootstrap");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task SignOut_EndsTheSignIn()
    {
        var (app, _, rosa) = await LumenLabsWithAlexAndRosa();
        using var _app = app;

        (await rosa.Http.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, await Bootstrap(rosa));
    }

    [Fact]
    public async Task SignIn_AfterSigningOut_IsTheSameMember()
    {
        var (app, _, rosa) = await LumenLabsWithAlexAndRosa();
        using var _app = app;
        var id = rosa.Id;
        (await rosa.Http.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();

        var back = await app.SignIn("rosa");

        Assert.Equal(id, (await back.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("meId").GetInt64());
    }

    [Fact]
    public async Task SignIn_AfterSigningOut_AddsNoPerson()
    {
        var (app, _, rosa) = await LumenLabsWithAlexAndRosa();
        using var _app = app;
        (await rosa.Http.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();

        await app.SignIn("rosa");

        Assert.Equal(2, app.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM people"));
    }

    [Fact]
    public async Task SingleSignOn_ForSomeoneWithoutAnInvite_SendsTheBrowserHomeToBeTold()
    {
        var (app, _, next) = await SamSignedInWithoutAnInvite();
        using var _app = app;

        Assert.Equal("/", next);
    }

    [Fact]
    public async Task SingleSignOn_ForSomeoneWithoutAnInvite_DoesNotSignIn()
    {
        var (app, sam, _) = await SamSignedInWithoutAnInvite();
        using var _app = app;

        Assert.Equal(HttpStatusCode.Unauthorized, await Bootstrap(sam));
    }

    [Fact]
    public async Task PendingSignIn_ForSomeoneWithoutAnInvite_SaysTheyWantToSignInAndTheirEmail()
    {
        var (app, sam, _) = await SamSignedInWithoutAnInvite();
        using var _app = app;

        var pending = await Pending(sam);

        Assert.Equal(("signin", "sam.patel@elsewhere.test"), (pending.GetProperty("intent").GetString(), pending.GetProperty("email").GetString()));
    }

    [Fact]
    public async Task PendingSignIn_WithoutAUsernameFromTheSignInProvider_SuggestsTheEmailsLocalPartAsTheHandle()
    {
        var (app, sam, _) = await SamSignedInWithoutAnInvite();
        using var _app = app;

        var pending = await Pending(sam);

        Assert.Equal("sam-patel", pending.GetProperty("handle").GetString());
    }

    /// <summary>"Use another account" forgets who they were.</summary>
    [Fact]
    public async Task ForgetPendingSignIn_LeavesNoPendingSignIn()
    {
        var (app, sam, _) = await SamSignedInWithoutAnInvite();
        using var _app = app;

        (await sam.Http.DeleteAsync("/api/auth/pending")).EnsureSuccessStatusCode();

        Assert.Equal(JsonValueKind.Null, (await Pending(sam)).ValueKind);
    }

    [Fact]
    public async Task SingleSignOn_ForSomeoneWithoutAnInvite_AddsNoPerson()
    {
        var (app, sam, _) = await SamSignedInWithoutAnInvite();
        using var _app = app;

        (await sam.Http.DeleteAsync("/api/auth/pending")).EnsureSuccessStatusCode();

        Assert.Equal(1, app.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM people"));
    }

    /// <summary>The same email under another subject is somebody else.</summary>
    [Fact]
    public async Task SingleSignOn_WithAMembersEmailUnderAnotherSubject_DoesNotSignIn()
    {
        var (app, _, _) = await LumenLabsWithAlexAndRosa();
        using var _app = app;
        var impostor = new Person(app, "impostor");

        await app.Sso(impostor, new FakeIssuer.Identity("someone-else", FakeIssuer.For("rosa").Email, "Rosa", "rosa"));

        Assert.Equal(HttpStatusCode.Unauthorized, await Bootstrap(impostor));
    }

    /// <summary>The same subject from another issuer is somebody else too.</summary>
    [Fact]
    public async Task SingleSignOn_WithAMembersSubjectFromAnotherIssuer_DoesNotSignIn()
    {
        var (app, _, _) = await LumenLabsWithAlexAndRosa();
        using var _app = app;
        using (var c = app.Sql()) c.Execute("UPDATE logins SET issuer='https://another-provider.test' WHERE subject=@s", new { s = FakeIssuer.For("rosa").Subject });
        var rosa = new Person(app, "rosa");

        await app.Sso(rosa, FakeIssuer.For("rosa"));

        Assert.Equal(HttpStatusCode.Unauthorized, await Bootstrap(rosa));
    }

    [Fact]
    public async Task SingleSignOn_RefusedByTheSignInProvider_SendsTheBrowserHomeSayingItFailed()
    {
        var (app, _, next) = await SamRefusedByTheSignInProvider();
        using var _app = app;

        Assert.Equal("/?sso=failed", next);
    }

    [Fact]
    public async Task SingleSignOn_RefusedByTheSignInProvider_LeavesNoPendingSignIn()
    {
        var (app, sam, _) = await SamRefusedByTheSignInProvider();
        using var _app = app;

        Assert.Equal(JsonValueKind.Null, (await Pending(sam)).ValueKind);
    }

    [Fact]
    public async Task SingleSignOn_RefusedByTheSignInProvider_DoesNotSignIn()
    {
        var (app, sam, _) = await SamRefusedByTheSignInProvider();
        using var _app = app;

        Assert.Equal(HttpStatusCode.Unauthorized, await Bootstrap(sam));
    }

    [Fact]
    public async Task SignIn_WithAPassword_IsNotOffered()
    {
        using var app = new TestApp();
        await app.Setup();

        var r = await app.CreateClient().PostAsJsonAsync("/api/auth/login", new { username = "alex", password = "correct horse" });

        Assert.NotEqual(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Setup_KeepsNoPasswords()
    {
        using var app = new TestApp();

        await app.Setup();

        using var c = app.Sql();
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sqlite_master WHERE name='credentials'"));
    }
}
