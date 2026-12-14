using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;

namespace CoWork.Server.Tests.Hosting;

/// <summary>A pretend updater: it reads the token the server wrote and reports as the single-host script does.</summary>
public sealed class AnUpdater(TestApp app)
{
    public const string Running = "61e3f08a7b3d5c8e9f0a1b2c3d4e5f6a7b8c9d0e", Next = "4f2c9e1a7b3d5c8e9f0a1b2c3d4e5f6a7b8c9d0e", After = "7aa31c4b2be0f17d4419a8c03e4b9a81c5d09d0b";

    public Task<HttpResponseMessage> Send(object report, string? token = null)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token ?? File.ReadAllText(app.UpdaterTokenPath).Trim());
        return client.PostAsJsonAsync(UpdaterProtocol.Route, report);
    }

    public async Task<JsonElement> Report(object report)
    {
        var r = await Send(report);
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    public Task<JsonElement> SetUp(bool automatic = true) => Report(new
    {
        report = "setup", updater = "The single-host script", machine = "lumen-host", follows = "main", everyMinutes = 5, automatic,
        turnOnCommand = "deploy/single-host/cowork-host.sh auto-update on", logsCommand = "deploy/single-host/cowork-host.sh logs update",
    });
    public Task<JsonElement> Main(int behind, int passed, string? newest = Next) => Report(new { report = "main", behind, passed, newest });
    public Task<JsonElement> Started(string to = Next) => Report(new { report = "started", from = Running, to, step = "Building the new version" });
    public Task<JsonElement> Step(string step, int? number, int? of, string to = Next) => Report(new { report = "step", from = Running, to, step, number, of });
    public Task<JsonElement> Updated(string to = Next) => Report(new { report = "updated", from = Running, to, took = 240 });
    public Task<JsonElement> Failed(string to = Next, string output = "tar (child): bzip2: Cannot exec: No such file or directory") =>
        Report(new { report = "failed", from = Running, to, step = "Building the sandbox image", output, wentBack = false, healthy = true });

    /// <summary>Hosting's events, in the order they were recorded.</summary>
    public IReadOnlyList<string> Recorded()
    {
        using var c = app.Sql();
        return c.Query<string>("SELECT type FROM events WHERE stream_id='hosting' ORDER BY position").ToList();
    }
}
