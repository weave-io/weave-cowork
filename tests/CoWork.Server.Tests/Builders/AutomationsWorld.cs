using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests;

/// <summary>Lumen Labs' Checkout app with automations: Alex (admin, lead) and Rosa (lead), Sam (contributor), Jo outside the project; #deploys
/// and #checkout-app in the project; fixer, Alex's personal agent, enabled in the project taking work from its people; and the service
/// checkout-app CI, which posts in #deploys with its own token.</summary>
public sealed record AutomationsWorld(TestApp App, FakeCiIssuer Ci, Person Alex, Person Rosa, Person Sam, Person Jo, long Project, long Deploys, long CheckoutAppChannel,
    long CheckoutAppCi, FakeRunner Fixer) : IAsyncDisposable
{
    /// <param name="fixerTakesWorkFrom">fixer's grant in the project: "members", or "owner" (Alex only).</param>
    /// <param name="clock">The automations' clock, when a test moves time on.</param>
    /// <param name="outgoing">Where outgoing webhooks go (a stand-in for the status page).</param>
    public static async Task<AutomationsWorld> CheckoutApp(string fixerTakesWorkFrom = "members", MovableClock? clock = null, HttpMessageHandler? outgoing = null)
    {
        var ci = new FakeCiIssuer();
        var app = new TestApp(services: s =>
        {
            s.AddHttpClient(ServiceTokens.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => ci);
            if (clock is not null) s.AddSingleton<TimeProvider>(clock);
            if (outgoing is not null) s.AddHttpClient(AutomationRuns.OutgoingClient).ConfigurePrimaryHttpMessageHandler(() => outgoing);
        });
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa"); var sam = await app.Join(alex, "sam", "Sam"); var jo = await app.Join(alex, "jo", "Jo");
        var fixer = await FakeRunner.Enrol(app, alex, "fixer");
        await fixer.Connect();
        var r = await alex.Http.PostAsJsonAsync("/api/projects", new
        {
            name = "Checkout app", about = "Cart, payment and order confirmation", memberIds = new[] { rosa.Id, sam.Id },
            folder = new { kind = "repository", url = "/srv/git/checkout-app.git", branch = "main" },
            channels = new[] { new { name = "deploys", kind = "text" }, new { name = "checkout-app", kind = "text" } },
        });
        r.EnsureSuccessStatusCode();
        var project = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await alex.Http.PutAsJsonAsync($"/api/projects/{project}/members/{rosa.Id}", new { role = "lead" })).EnsureSuccessStatusCode();
        (await alex.Http.PutAsJsonAsync($"/api/projects/{project}/agents/{fixer.AgentId}", new { takesWorkFrom = fixerTakesWorkFrom })).EnsureSuccessStatusCode();
        var deploys = app.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='deploys'");
        var checkoutApp = app.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='checkout-app'");
        var s = await alex.Http.PostAsJsonAsync("/api/services", ServicesWorld.CheckoutAppCiAsEntered("any", ci.Issuer, deploys));
        s.EnsureSuccessStatusCode();
        var service = (await s.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        return new AutomationsWorld(app, ci, alex, rosa, sam, jo, project, deploys, checkoutApp, service, fixer);
    }

    /// <summary>What Rosa enters in the builder for Triage failed deploys: when checkout-app CI posts in #deploys and it says "failed", and it
    /// isn't a reply, give the work to fixer; fixer's asks go to Rosa.</summary>
    /// <param name="groupBy">Posts about the same "commit" (or by the same "author") within <paramref name="window"/> minutes go to the same thread.</param>
    public object TriageFailedDeploys(string name = "Triage failed deploys", long? agent = null, long? channel = null, object? whoAnswers = null, object? author = null,
        string? groupBy = null, int window = 30, int? runsAnHour = null) => new
    {
        name, runsAnHour,
        trigger = new { kind = "post", channelId = channel ?? Deploys, author = author ?? new { kind = "service", id = CheckoutAppCi }, contains = "failed", notAReply = true, groupBy, windowMinutes = window },
        steps = new[] { new { kind = "giveWork", agentId = agent ?? Fixer.AgentId, instruction = "A deploy failed: {post.link}. Find the cause from its job log and propose the smallest fix. Ask before you push anything." } },
        whoAnswers = whoAnswers ?? new { kind = "person", personId = Rosa.Id },
    };

    public Task<HttpResponseMessage> Save(Person by, object body) => by.Http.PostAsJsonAsync($"/api/projects/{Project}/automations", body);

    /// <summary>Rosa saves Triage failed deploys and turns it on; returns its id.</summary>
    public async Task<long> RosaTurnsOnTriage(object? body = null)
    {
        var r = await Save(Rosa, body ?? TriageFailedDeploys());
        r.EnsureSuccessStatusCode();
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await Rosa.Http.PostAsync($"/api/projects/{Project}/automations/{id}/on", null)).EnsureSuccessStatusCode();
        return id;
    }

    /// <summary>checkout-app CI posts in #deploys with its own token, as a deploy job on main does; returns the post's id.</summary>
    public async Task<long> CiPosts(string body = "Deploy of checkout-app 7b41e0d to production failed at migrate (exit 1)")
    {
        var http = App.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Ci.TokenFor(ServicesWorld.DeployOnMain(), ServicesWorld.Audience));
        var r = await http.PostAsJsonAsync("/api/services/posts", new { channel = "deploys", body });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("postId").GetInt64();
    }

    /// <summary>Waits until the automation's runs have all ended (finished or failed), and returns their streams' events, in order.</summary>
    public async Task<List<StoredEvent>> RunsOf(long automation, int runs = 1)
    {
        await Wait.Until(() => App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM automation_runs WHERE automation_id=@automation AND state<>'running'", new { automation }) >= runs,
            $"{runs} run(s) of automation {automation} to end");
        return App.Services.GetRequiredService<IEventStore>().ReadAll(0, int.MaxValue).Where(e => e.StreamId.StartsWith($"run-{automation}-")).ToList();
    }

    /// <summary>Waits until the to-do is worked through (every item a run), and returns each run's state by number.</summary>
    public async Task<Dictionary<long, string>> RunStates(long automation, int runs)
    {
        await Wait.Until(() => App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM automation_runs WHERE automation_id=@automation AND state<>'running'", new { automation }) >= runs
            && App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM automation_todo") == 0, $"{runs} run(s) of automation {automation}");
        return App.Sql().Query<(long N, string State)>("SELECT n, state FROM automation_runs WHERE automation_id=@automation ORDER BY n", new { automation }).ToDictionary(r => r.N, r => r.State);
    }

    /// <summary>The digest Rosa wants: every day at <paramref name="at"/> (UTC), give fixer the week to write up, ask Rosa to approve, then post
    /// fixer's answer in #general. Its runs start a thread in #checkout-app.</summary>
    public object Digest(string at, object[]? steps = null, string name = "Friday digest") => new
    {
        name,
        trigger = new { kind = "schedule", channelId = CheckoutAppChannel, days = new[] { 0, 1, 2, 3, 4, 5, 6 }, at, timeZone = "Etc/UTC" },
        steps = steps ?? new object[]
        {
            new { kind = "giveWork", agentId = Fixer.AgentId, instruction = "Write up the week in Checkout app. Answer in the thread." },
            new { kind = "approval", question = "Post fixer's digest in #general?", yes = "Post it", no = "Not this week" },
            new { kind = "post", channelId = General, answerOf = 1 },
        },
        whoAnswers = new { kind = "person", personId = Rosa.Id },
    };

    public long General => App.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='general'");

    /// <summary>The automations' clock goes round once (as its background loop does every few seconds): schedules tick, runs start and step.</summary>
    public Task Work() => App.Services.GetRequiredService<AutomationRuns>().Work();

    /// <summary>Rosa's Beacon alerts: when Beacon sends a critical alert to its webhook, post it in #checkout-app as the automation, give it to
    /// fixer, then acknowledge it at status.lumen.test (which Alex allowed). Alerts with the same name within 30 minutes are the same work.
    /// Returns its id, its webhook's address (hook id) and the secrets its save made.</summary>
    public async Task<(long Id, string HookId, string Secret, string? Signing)> BeaconAlerts(bool ack = true, bool whenResolved = false)
    {
        (await Alex.Http.PutAsJsonAsync("/api/automations/allowed-hosts", new { hosts = new[] { "status.lumen.test" } })).EnsureSuccessStatusCode();
        var steps = new List<object>
        {
            new { kind = "post", channelId = CheckoutAppChannel, text = "Critical · {alert.name} {value} ({condition})" },
            new { kind = "giveWork", agentId = Fixer.AgentId, instruction = "Beacon raised a critical alert: {alert.name}. Find what changed just before it started." },
        };
        if (ack) steps.Add(new { kind = "webhook", url = "https://status.lumen.test/alerts/{alert.id}/ack", whenResolved });
        var r = await Save(Rosa, new
        {
            name = "Beacon alerts",
            trigger = new { kind = "webhook", channelId = CheckoutAppChannel, where = new[] { new { field = "severity", equalTo = "critical" } }, groupBy = "field", groupField = "alert.name" },
            steps, whoAnswers = new { kind = "person", personId = Rosa.Id },
        });
        r.EnsureSuccessStatusCode();
        var saved = await r.Content.ReadFromJsonAsync<JsonElement>();
        var id = saved.GetProperty("id").GetInt64();
        (await Rosa.Http.PostAsync($"/api/projects/{Project}/automations/{id}/on", null)).EnsureSuccessStatusCode();
        var secrets = saved.GetProperty("secrets");
        return (id, App.Sql().ExecuteScalar<string>("SELECT hook_id FROM automations WHERE member_id=@id", new { id })!, secrets.GetProperty("incoming").GetString()!,
            secrets.TryGetProperty("outgoing", out var o) ? o.GetString() : null);
    }

    /// <summary>A critical alert as Beacon sends it.</summary>
    public static string Alert(string name = "checkout-p95", string severity = "critical", string id = "al_7731") =>
        JsonSerializer.Serialize(new { severity, alert = new { name, id, started = "2026-12-15T10:58:00Z" }, value = "2.4 s", condition = "p95 > 1.5 s for 5 min", region = "eu-west", runbook = "https://wiki.lumen.test/p95" });

    /// <summary>Beacon delivers <paramref name="body"/> to the webhook, signed with <paramref name="secret"/> (Standard Webhooks).</summary>
    public Task<HttpResponseMessage> Deliver(string hookId, string secret, string body, string webhookId = "msg_beacon_1", DateTimeOffset? at = null)
    {
        var ts = (at ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        var req = new HttpRequestMessage(HttpMethod.Post, $"/hooks/{hookId}") { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        req.Headers.Add("webhook-id", webhookId);
        req.Headers.Add("webhook-timestamp", ts.ToString());
        req.Headers.Add("webhook-signature", StandardWebhooks.Sign(secret, webhookId, ts, body));
        return App.CreateClient().SendAsync(req);
    }

    /// <summary>Rosa's Bug reports: the form Report a checkout bug in #checkout-app; fixer gets what's filled in, and whoever filled it in answers
    /// fixer's asks (Rosa when it wasn't a person).</summary>
    public object BugReports(string who = "caused") => new
    {
        name = "Bug reports",
        trigger = new
        {
            kind = "form", channelId = CheckoutAppChannel,
            form = new { title = "Report a checkout bug", questions = new object[] { new { label = "What happened", required = true }, new { label = "Where", required = false }, new { label = "How bad", @long = true, required = true } } },
        },
        steps = new[] { new { kind = "giveWork", agentId = Fixer.AgentId, instruction = "A bug report came in through the form: {post.link}. Reproduce it, find the cause, and propose a fix." } },
        whoAnswers = new { kind = who, personId = Rosa.Id },
    };

    public Task<HttpResponseMessage> Fill(Person p, long form, params string[] answers) => p.Http.PostAsJsonAsync($"/api/automations/{form}/form", new { answers });

    public int RunCount(long automation) => App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM automation_runs WHERE automation_id=@automation", new { automation });

    public async ValueTask DisposeAsync() { await Fixer.DisposeAsync(); App.Dispose(); }
}
