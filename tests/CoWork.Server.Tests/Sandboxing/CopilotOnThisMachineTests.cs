using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// "Your Copilot plan, on this machine" (decided 17 December 2026, 1A 2A): a model provider kind with no key, which reads the GitHub Copilot
/// sign-in OpenCode keeps on the server's machine. The add screens say whose plan it is before adding it (the GitHub login, and the plan when
/// GitHub says), never the token; it's offered to admins however many people the server has; a check records whose account it was, so Models
/// and People say whose plan the team agents spend. GitHub and Copilot are a stand-in (<see cref="FakeCopilot"/>).
/// </summary>
public class CopilotOnThisMachineTests
{
    const string Kind = "github-copilot";

    /// <summary>Alex's server, with Rosa invited, on a machine the stand-in may sign in.</summary>
    static async Task<(TestApp App, Person Alex, Person Rosa)> AServerOn(FakeCopilot copilot)
    {
        var app = new TestApp(settings: copilot.Settings);
        var alex = await app.Setup();
        var rosa = await app.Join(alex, "rosa", "Rosa");
        return (app, alex, rosa);
    }

    static async Task<JsonElement> SignIn(Person who) =>
        await who.Http.GetFromJsonAsync<JsonElement>($"/api/settings/models/kinds/{Kind}/sign-in");

    // ---- whose sign-in it is ----

    [Fact]
    public async Task SignIn_OfAMachineSignedInToCopilot_SaysWhoseLoginAndPlanItIs()
    {
        await using var copilot = (await FakeCopilot.Start()).SignIn();
        var (app, alex, _) = await AServerOn(copilot);
        using var _ = app;

        var said = await SignIn(alex);

        Assert.Equal((true, "alex-lumen", "Copilot Business"),
            (said.GetProperty("signedIn").GetBoolean(), said.GetProperty("login").GetString(), said.GetProperty("plan").GetString()));
    }

    [Fact]
    public async Task SignIn_WhenGitHubGivesNoLoginWithThePlan_AsksGitHubWhoItIsAndLeavesThePlanOut()
    {
        await using var copilot = (await FakeCopilot.Start()).SignIn();
        copilot.CopilotLogin = null; copilot.CopilotPlan = null;
        var (app, alex, _) = await AServerOn(copilot);
        using var _ = app;

        var said = await SignIn(alex);

        Assert.Equal(("alex-lumen", JsonValueKind.Null), (said.GetProperty("login").GetString(), said.GetProperty("plan").ValueKind));
    }

    [Fact]
    public async Task SignIn_OfAMachineThatIsNotSignedIn_SaysSo()
    {
        await using var copilot = await FakeCopilot.Start();
        var (app, alex, _) = await AServerOn(copilot);
        using var _ = app;

        var said = await SignIn(alex);

        Assert.False(said.GetProperty("signedIn").GetBoolean());
    }

    [Fact]
    public async Task SignIn_NeverSendsTheTokenToTheBrowser()
    {
        await using var copilot = (await FakeCopilot.Start()).SignIn();
        var (app, alex, _) = await AServerOn(copilot);
        using var _ = app;

        var body = await alex.Http.GetStringAsync($"/api/settings/models/kinds/{Kind}/sign-in");

        Assert.DoesNotContain(FakeCopilot.Token, body);
    }

    [Fact]
    public async Task SignIn_OfAKindCalledWithAKey_IsNotFound()
    {
        await using var copilot = (await FakeCopilot.Start()).SignIn();
        var (app, alex, _) = await AServerOn(copilot);
        using var _ = app;

        var res = await alex.Http.GetAsync("/api/settings/models/kinds/anthropic/sign-in");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task SignIn_AskedByAPersonWhoIsNotAdmin_IsForbidden()
    {
        await using var copilot = (await FakeCopilot.Start()).SignIn();
        var (app, _, rosa) = await AServerOn(copilot);
        using var _ = app;

        var res = await rosa.Http.GetAsync($"/api/settings/models/kinds/{Kind}/sign-in");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Theory]
    [InlineData("individual", "monthly_subscriber_quota", "Copilot Pro")]
    [InlineData("individual", "plus_monthly_subscriber_quota", "Copilot Pro+")]
    [InlineData("individual", "free_limited_copilot", "Copilot Free")]
    [InlineData("business", "copilot_for_business_seat_quota", "Copilot Business")]
    [InlineData("enterprise", "copilot_enterprise_seat_quota", "Copilot Enterprise")]
    [InlineData("some-new-plan", null, null)]
    public void PlanLabel_OfWhatGitHubSays_IsThePlansOwnName(string plan, string? sku, string? label) =>
        Assert.Equal(label, CopilotSignIn.PlanLabel(plan, sku));

    // ---- adding it (1A: always offered to admins, however many people) ----

    [Fact]
    public async Task AddModelProvider_OfYourCopilotPlan_OnAServerWithSeveralPeople_IsAddedWithoutAKey()
    {
        await using var copilot = (await FakeCopilot.Start()).SignIn();
        var (app, alex, _) = await AServerOn(copilot);
        using var _ = app;

        var res = await alex.AddProvider(Kind, "Alex's Copilot", null, null);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task AddModelProvider_OfYourCopilotPlan_IsListedWithWhosePlanItIs()
    {
        await using var copilot = (await FakeCopilot.Start()).SignIn();
        var (app, alex, _) = await AServerOn(copilot);
        using var _ = app;
        var id = (await (await alex.AddProvider(Kind, "Alex's Copilot", null, null)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("provider").GetProperty("id").GetInt64();

        var listed = await alex.Provider(id);

        Assert.Equal(("alex-lumen", "Copilot Business", true),
            (listed.GetProperty("account").GetString(), listed.GetProperty("plan").GetString(), listed.GetProperty("works").GetBoolean()));
    }

    [Fact]
    public async Task AddModelProvider_OfYourCopilotPlan_WhenTheMachineIsNotSignedIn_SaysHowToSignItIn()
    {
        await using var copilot = await FakeCopilot.Start();
        var (app, alex, _) = await AServerOn(copilot);
        using var _ = app;

        var res = await alex.AddProvider(Kind, "Alex's Copilot", null, null);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("opencode auth login", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task AddModelProvider_OfYourCopilotPlan_KeepsTheTokenOutOfTheEventLog()
    {
        await using var copilot = (await FakeCopilot.Start()).SignIn();
        var (app, alex, _) = await AServerOn(copilot);
        using var _ = app;

        (await alex.AddProvider(Kind, "Alex's Copilot", null, null)).EnsureSuccessStatusCode();

        Assert.Equal(0, app.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE data LIKE '%' || @t || '%'", new { t = FakeCopilot.Token }));
    }

    // ---- checking it (2A: it keeps working, checked like any provider) ----

    [Fact]
    public async Task CheckAgain_OfYourCopilotPlanAfterTheMachineSignedOut_SaysSoInTheList()
    {
        await using var copilot = (await FakeCopilot.Start()).SignIn();
        var (app, alex, _) = await AServerOn(copilot);
        using var _ = app;
        var id = (await (await alex.AddProvider(Kind, "Alex's Copilot", null, null)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("provider").GetProperty("id").GetInt64();
        copilot.SignOut();

        await alex.Http.PostAsync($"/api/settings/models/providers/{id}/check", null);

        var listed = await alex.Provider(id);
        Assert.False(listed.GetProperty("works").GetBoolean());
        Assert.Contains("opencode auth login", listed.GetProperty("checkError").GetString());
    }

    [Fact]
    public async Task CheckAgain_OfYourCopilotPlan_RecordsWhoseAccountItWasInTheCheck()
    {
        await using var copilot = (await FakeCopilot.Start()).SignIn();
        var (app, alex, _) = await AServerOn(copilot);
        using var _ = app;
        var id = (await (await alex.AddProvider(Kind, "Alex's Copilot", null, null)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("provider").GetProperty("id").GetInt64();

        await alex.Http.PostAsync($"/api/settings/models/providers/{id}/check", null);

        Assert.Equal("alex-lumen", app.Sql().ExecuteScalar<string>(
            "SELECT json_extract(data,'$.account') FROM events WHERE type='ModelProviderChecked' ORDER BY position DESC LIMIT 1"));
    }

    // ---- the gateway ----

    [Fact]
    public async Task Gateway_ForwardsATeamAgentsCall_ToCopilotWithTheMachinesSignIn()
    {
        await using var copilot = (await FakeCopilot.Start()).SignIn();
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp(existing: new TestApp(settings: copilot.Settings));
        var id = (await (await w.Alex.AddProvider(Kind, "Alex's Copilot", null, null)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("provider").GetProperty("id").GetInt64();
        await w.MovesTheResearcherTo(id, "claude-haiku-4.5");
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher what does roundTax do?");
        await using var _ = box;

        (await w.App.ClientWith(spec.ThreadToken).CallModel()).EnsureSuccessStatusCode();

        Assert.Equal(("/chat/completions", "Bearer " + FakeCopilot.Token), copilot.Seen.Last());
    }
}
