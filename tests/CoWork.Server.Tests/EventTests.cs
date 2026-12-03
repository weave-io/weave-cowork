using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CoWork.Contracts;
using CoWork.Server;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests;

/// <summary>The event store, the thread stream and what is recorded of an agent's work (round 1 of docs/build/brief-4.md).</summary>
public class EventTests
{
    static async Task<(TestApp app, Person alex, Person rosa, long ch, FakeRunner runner)> World()
    {
        var (app, alex, rosa, ch, runner) = await PersonalAgentWorld.ReviewerInCheckoutApp();
        return (app, alex, rosa, ch, runner);
    }

    sealed class Ev
    {
        public long Position { get; set; } public string StreamId { get; set; } = ""; public int Version { get; set; } public string Type { get; set; } = "";
        public string Data { get; set; } = ""; public long? ActorId { get; set; } public long? OnBehalfOf { get; set; } public string? Correlation { get; set; } public long? Causation { get; set; }
    }
    static List<Ev> Events(TestApp app, string? where = null)
    {
        using var c = app.Sql();
        return c.Query<Ev>($"SELECT position, stream_id AS StreamId, version, type, data, actor_id AS ActorId, on_behalf_of AS OnBehalfOf, correlation, causation FROM events {where} ORDER BY position").ToList();
    }
    static JsonElement Data(Ev e) => JsonDocument.Parse(e.Data).RootElement;

    static IEventStore Store(TestApp app) => (IEventStore)app.Services.GetService(typeof(IEventStore))!;

    [Fact]
    public async Task Deleting_a_channel_is_a_recorded_fact()
    {
        var (app, alex, rosa, ch, runner) = await World();
        using var _a = app; await using var _b = runner;
        var other = await alex.Channel("old");
        (await alex.Http.DeleteAsync($"/api/channels/{other}")).EnsureSuccessStatusCode();
        var e = Events(app, "WHERE type='ChannelDeleted'").Single();
        Assert.Equal(($"channel-{other}", alex.Id), (e.StreamId, e.ActorId));
    }
}
