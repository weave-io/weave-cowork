namespace CoWork.Server.Tests;

/// <summary>Alex (admin) and Rosa in #checkout-app (no project); reviewer, Alex's personal agent, is in the channel and its runner
/// is connected from "testbox" unless asked otherwise.</summary>
public sealed record PersonalAgentWorld(TestApp App, Person Alex, Person Rosa, long Channel, FakeRunner Reviewer) : IAsyncDisposable
{
    public static async Task<PersonalAgentWorld> ReviewerInCheckoutApp(bool connected = true)
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        var ch = await alex.Channel("checkout-app");
        var reviewer = await FakeRunner.Enrol(app, alex, "reviewer");
        (await alex.Http.PutAsync($"/api/channels/{ch}/members/{reviewer.AgentId}", null)).EnsureSuccessStatusCode();
        if (connected) await reviewer.Connect();
        return new PersonalAgentWorld(app, alex, rosa, ch, reviewer);
    }

    public async ValueTask DisposeAsync() { await Reviewer.DisposeAsync(); App.Dispose(); }
}
