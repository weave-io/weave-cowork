using System.Net.Http.Json;
using System.Text.Json;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Conversation;

/// <summary>The agents a thread shows: who is in it, in the order they joined (the whiteboard's Turn into gives the work to the first
/// that joined when none has posted yet, decision 6A).</summary>
public class ThreadAgentsTests
{
    /// <summary>Checkout app with reviewer (enrolled first) and triager (enrolled after it), both taking work from the project's members.</summary>
    static async Task<(ProjectWorld W, FakeRunner Triager)> CheckoutAppWithReviewerAndTriager()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var triager = await FakeRunner.Enrol(w.App, w.Alex, "triager");
        await triager.Connect();
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/agents/{triager.AgentId}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();
        return (w, triager);
    }

    static async Task<string[]> AgentsOf(Person who, long root) =>
        (await Json(await who.Http.GetAsync($"/api/threads/{root}"))).GetProperty("agents").EnumerateArray().Select(a => a.GetProperty("handle").GetString()!).ToArray();

    [Fact]
    public async Task Thread_WhereTriagerJoinedBeforeReviewer_ListsTriagerFirst()
    {
        var (w, triager) = await CheckoutAppWithReviewerAndTriager();
        await using var _ = w; await using var __ = triager;
        var root = Id(await w.Rosa.Post(w.Channel, "@triager which of these declines is ours?"));
        await triager.NextDelivery();
        await w.Rosa.Post(w.Channel, "@reviewer and could you look too?", root);
        await w.Reviewer.NextDelivery();

        var agents = await AgentsOf(w.Rosa, root);

        Assert.Equal(new[] { "triager", "reviewer" }, agents);
    }
}
