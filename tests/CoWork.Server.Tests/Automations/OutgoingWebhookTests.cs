using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Automations;

/// <summary>Outgoing webhooks: only to the hosts an admin allows, signed (Standard Webhooks) with the same webhook-id on every try; 3 tries over
/// 30 minutes, then the step and the run fail; Try again (leads) sends it once more.</summary>
public class OutgoingWebhookTests
{
    static async Task<(AutomationsWorld W, long Id, string? Signing, FakeStatusPage Page, MovableClock Clock)> BeaconAlertDelivered(params HttpStatusCode[] answers)
    {
        var page = new FakeStatusPage(); foreach (var a in answers) page.Answers.Enqueue(a);
        var clock = new MovableClock();
        var w = await AutomationsWorld.CheckoutApp(clock: clock, outgoing: page);
        var (id, hook, secret, signing) = await w.BeaconAlerts();
        await w.Deliver(hook, secret, AutomationsWorld.Alert(), at: clock.GetUtcNow());
        var prompt = await w.Fixer.NextDelivery();
        await w.Fixer.Say(prompt.ThreadId, "It was the half-finished deploy of 7b41e0d.");
        await w.Fixer.End(prompt.ThreadId);
        await Wait.Until(() => page.Requests.Count >= 1, "the status page to be called");
        return (w, id, signing, page, clock);
    }

    [Fact]
    public async Task Step_PostsToTheAllowedHost_WithThePayloadsValueInItsAddress()
    {
        var (w, _, _, page, _) = await BeaconAlertDelivered();
        await using var _ = w;

        Assert.Equal("https://status.lumen.test/alerts/al_7731/ack", page.Requests.Single().Uri.ToString());
    }

    [Fact]
    public async Task Step_IsSignedWithTheAutomationsSigningSecret()
    {
        var (w, _, signing, page, _) = await BeaconAlertDelivered();
        await using var _ = w;

        var sent = page.Requests.Single();
        Assert.Null(StandardWebhooks.Refusal([signing!], sent.Headers["webhook-id"], sent.Headers["webhook-timestamp"], sent.Headers["webhook-signature"], sent.Body, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
    }

    [Fact]
    public async Task Step_Answered503_TriesAgainTenMinutesLater_WithTheSameWebhookId()
    {
        var (w, id, _, page, clock) = await BeaconAlertDelivered(HttpStatusCode.ServiceUnavailable);
        await using var _ = w;
        clock.Pass(TimeSpan.FromMinutes(11));

        await w.Work();

        Assert.Equal((2, 1), (page.Requests.Count, page.Requests.Select(r => r.Headers["webhook-id"]).Distinct().Count()));
    }

    [Fact]
    public async Task Step_Answered503ThreeTimes_FailsTheRunWithWhy()
    {
        var (w, id, _, _, clock) = await BeaconAlertDelivered(HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable);
        await using var _ = w;
        clock.Pass(TimeSpan.FromMinutes(11)); await w.Work();
        clock.Pass(TimeSpan.FromMinutes(21)); await w.Work();

        var failed = (await w.RunsOf(id)).Single(e => e.Type == "RunFailed");
        Assert.Equal("status.lumen.test answered 503, 3 tries", failed.Str("reason"));
    }

    [Fact]
    public async Task TryAgain_ByALead_SendsItOnceMore_WithTheSameWebhookId()
    {
        var (w, id, _, page, clock) = await BeaconAlertDelivered(HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable);
        await using var _ = w;
        clock.Pass(TimeSpan.FromMinutes(11)); await w.Work();
        clock.Pass(TimeSpan.FromMinutes(21)); await w.Work();
        await w.RunsOf(id);

        (await w.Rosa.Http.PostAsync($"/api/projects/{w.Project}/automations/{id}/runs/1/steps/3/again", null)).EnsureSuccessStatusCode();

        await Wait.Until(() => w.App.Sql().ExecuteScalar<string>("SELECT state FROM automation_runs WHERE automation_id=@id AND n=1", new { id }) == "finished", "the run to finish");
        Assert.Equal((4, 1), (page.Requests.Count, page.Requests.Select(r => r.Headers["webhook-id"]).Distinct().Count()));
    }

    [Fact]
    public async Task TryAgain_ByAContributor_IsRefused()
    {
        var (w, id, _, _, clock) = await BeaconAlertDelivered(HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable);
        await using var _ = w;
        clock.Pass(TimeSpan.FromMinutes(11)); await w.Work();
        clock.Pass(TimeSpan.FromMinutes(21)); await w.Work();
        await w.RunsOf(id);

        var r = await w.Sam.Http.PostAsync($"/api/projects/{w.Project}/automations/{id}/runs/1/steps/3/again", null);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Save_AWebhookToAHostNotAllowed_IsRefusedWithWhy()
    {
        await using var w = await AutomationsWorld.CheckoutApp();

        var r = await w.Save(w.Rosa, new
        {
            name = "Tell the intranet", trigger = new { kind = "post", channelId = w.Deploys, author = new { kind = "anyone" } },
            steps = new[] { new { kind = "webhook", url = "http://10.0.0.5/admin" } }, whoAnswers = new { kind = "person", personId = w.Rosa.Id },
        });

        Assert.Equal("10.0.0.5 isn't on the hosts outgoing webhooks may call. An admin adds it in Automations › Allowed hosts.", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task AllowedHosts_SetBySomeoneWhoIsntAnAdmin_IsRefused()
    {
        await using var w = await AutomationsWorld.CheckoutApp();

        var r = await w.Rosa.Http.PutAsJsonAsync("/api/automations/allowed-hosts", new { hosts = new[] { "10.0.0.5" } });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }
}
