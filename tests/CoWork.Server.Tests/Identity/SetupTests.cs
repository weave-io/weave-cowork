using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Identity;

/// <summary>Setting a fresh server up: the first person to open it signs in through the server's sign-in provider (OpenID Connect, never a
/// password), names the server and is its admin. Setup runs once. These go through the real OpenID Connect handler against
/// <see cref="FakeIssuer"/>: the redirect to the provider, its callback with a code, the token exchange.</summary>
public class SetupTests
{
    static readonly FakeIssuer.Identity AlexAtTheProvider = new("00u1alex", "alex.kim@lumen.test", "Alex Kim", "Alex.Kim@lumen.test");

    static Task<JsonElement> Status(TestApp app) => app.CreateClient().GetFromJsonAsync<JsonElement>("/api/setup/status");
    static async Task<JsonElement> Pending(Person p) => (await p.Http.GetFromJsonAsync<JsonElement>("/api/auth/pending")).GetProperty("pending");
    static Task<HttpResponseMessage> SetUp(Person p) => p.Http.PostAsJsonAsync("/api/setup", new { serverName = "Lumen Labs", handle = "alex", displayName = "Alex" });

    /// <summary>Alex has come back from the sign-in provider to set up a fresh server, and hasn't set it up yet.</summary>
    static async Task<Person> AlexSignedInForSetup(TestApp app)
    {
        var alex = new Person(app, "alex");
        await app.Sso(alex, AlexAtTheProvider, "setup", serverName: "Lumen Labs");
        return alex;
    }

    /// <summary>Alex has set up the server through the sign-in provider.</summary>
    static async Task<Person> AlexHasSetUp(TestApp app)
    {
        var alex = await AlexSignedInForSetup(app);
        (await SetUp(alex)).EnsureSuccessStatusCode();
        return alex;
    }

    [Fact]
    public async Task SetupStatus_OnAFreshServer_SaysItNeedsSetupWithSingleSignOnAndNoPasswordAccounts()
    {
        using var app = new TestApp();

        var status = await Status(app);

        Assert.Equal((true, true, false), (status.GetProperty("needsSetup").GetBoolean(), status.GetProperty("sso").GetBoolean(), status.GetProperty("passwordAccounts").GetBoolean()));
    }

    [Fact]
    public async Task SingleSignOn_ForSetup_SendsTheBrowserHome()
    {
        using var app = new TestApp();

        var next = await app.Sso(new Person(app, "alex"), AlexAtTheProvider, "setup", serverName: "Lumen Labs");

        Assert.Equal("/", next);
    }

    [Fact]
    public async Task SingleSignOn_ForSetup_ExchangesTheCodeAtTheSignInProvider()
    {
        using var app = new TestApp();

        await AlexSignedInForSetup(app);

        Assert.Equal(1, app.Issuer.TokenRequests);
    }

    [Fact]
    public async Task SingleSignOn_ForSetup_DoesNotSignInUntilTheServerIsSetUp()
    {
        using var app = new TestApp();
        var alex = await AlexSignedInForSetup(app);

        var bootstrap = await alex.Http.GetAsync("/api/bootstrap");

        Assert.Equal(HttpStatusCode.Unauthorized, bootstrap.StatusCode);
    }

    [Fact]
    public async Task PendingSignIn_ForSetup_SaysTheIntentTheServerNameAndWhoTheSignInProviderSignedIn()
    {
        using var app = new TestApp();
        var alex = await AlexSignedInForSetup(app);

        var pending = await Pending(alex);

        Assert.Equal(("setup", "Lumen Labs", "alex.kim@lumen.test", "Alex Kim"),
            (pending.GetProperty("intent").GetString(), pending.GetProperty("serverName").GetString(), pending.GetProperty("email").GetString(), pending.GetProperty("displayName").GetString()));
    }

    [Fact]
    public async Task PendingSignIn_ForSetup_SuggestsAHandleMadeToFitFromTheSignInProvidersUsername()
    {
        using var app = new TestApp();
        var alex = await AlexSignedInForSetup(app);

        var pending = await Pending(alex);

        Assert.Equal("alex-kim", pending.GetProperty("handle").GetString());
    }

    [Fact]
    public async Task Setup_ByTheFirstPerson_MakesThemAdmin()
    {
        using var app = new TestApp();
        var alex = await AlexHasSetUp(app);

        var boot = await alex.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap");

        Assert.True(boot.GetProperty("isAdmin").GetBoolean());
    }

    [Fact]
    public async Task Setup_ByTheFirstPerson_ForgetsThePendingSignIn()
    {
        using var app = new TestApp();
        var alex = await AlexHasSetUp(app);

        var pending = await Pending(alex);

        Assert.Equal(JsonValueKind.Null, pending.ValueKind);
    }

    [Fact]
    public async Task Setup_ByTheFirstPerson_KeepsTheirSignInAsTheSignInProvidersIssuerAndSubject()
    {
        using var app = new TestApp();
        var alex = await AlexHasSetUp(app);
        var me = (await alex.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("meId").GetInt64();

        using var c = app.Sql();
        var signIn = c.QuerySingle("SELECT issuer, subject, email, member_id FROM logins");

        Assert.Equal((FakeIssuer.Authority, "00u1alex", "alex.kim@lumen.test", me), ((string)signIn.issuer, (string)signIn.subject, (string)signIn.email, (long)signIn.member_id));
    }

    [Fact]
    public async Task SetupStatus_AfterSetup_SaysNoSetupIsNeeded()
    {
        using var app = new TestApp();
        await AlexHasSetUp(app);

        var status = await Status(app);

        Assert.False(status.GetProperty("needsSetup").GetBoolean());
    }

    [Fact]
    public async Task Setup_WithoutSomeoneTheSignInProviderSignedIn_IsRefused()
    {
        using var app = new TestApp();

        var r = await app.CreateClient().PostAsJsonAsync("/api/setup", new { serverName = "x", handle = "mallory", displayName = "M" });

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Setup_OnAServerAlreadySetUp_IsRefused()
    {
        using var app = new TestApp();
        await app.Setup();
        var mallory = new Person(app, "mallory");
        await app.Sso(mallory, FakeIssuer.For("mallory"), "setup", serverName: "x");

        var again = await mallory.Http.PostAsJsonAsync("/api/setup", new { serverName = "x", handle = "mallory", displayName = "M" });

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }
}
