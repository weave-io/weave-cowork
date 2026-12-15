using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Agents;

/// <summary>Agents decides whether an agent takes work from its own view of who it takes work from, kept from Projects' and Runners' events:
/// people joining and leaving a project, and a runner being disconnected, change what a mention does next.</summary>
public class WhoAgentsTakeWorkFromTests
{
    /// <summary>Checkout app (see <see cref="ProjectWorld"/>) with reviewer taking work from the project's members; Jo isn't in it.</summary>
    static Task<ProjectWorld> ReviewerTakingWorkFromMembers() => ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");

    static async Task<string?> FirstPrivateLine(Person who, long channel) =>
        (await who.Http.GetFromJsonAsync<JsonElement>($"/api/channels/{channel}/private-lines")).EnumerateArray().Select(l => l.GetProperty("says").GetString()).FirstOrDefault();

    static Task AddToTheProject(ProjectWorld w, Person who) =>
        w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{who.Id}", new { role = "member" }).ContinueWith(r => r.Result.EnsureSuccessStatusCode());

    static Task RemoveFromTheProject(ProjectWorld w, Person who) =>
        w.Alex.Http.DeleteAsync($"/api/projects/{w.Project}/members/{who.Id}").ContinueWith(r => r.Result.EnsureSuccessStatusCode());

    /// <summary>Rosa is added to #checkout-app by hand, so she stays in it when she leaves the project.</summary>
    static Task RosaIsInTheChannelByHand(ProjectWorld w) =>
        w.Alex.Http.PutAsync($"/api/channels/{w.Channel}/members/{w.Rosa.Id}", null).ContinueWith(r => r.Result.EnsureSuccessStatusCode());

    [Fact]
    public async Task Mention_ByAPersonAddedToTheProject_IsDelivered()
    {
        await using var w = await ReviewerTakingWorkFromMembers();
        await AddToTheProject(w, w.Jo);

        var post = (await w.Jo.Post(w.Channel, "@reviewer please check the totals")).GetProperty("id").GetInt64();

        Assert.Equal(post, (await w.Reviewer.NextDelivery()).ThreadId);
    }

    [Fact]
    public async Task Mention_ByAPersonRemovedFromTheProject_IsRefusedForTheMembersGrant()
    {
        await using var w = await ReviewerTakingWorkFromMembers();
        await RosaIsInTheChannelByHand(w);
        await RemoveFromTheProject(w, w.Rosa);

        await w.Rosa.Post(w.Channel, "@reviewer please check the totals");

        Assert.Equal("reviewer didn't take this: it only takes work from Checkout app's members.", await FirstPrivateLine(w.Rosa, w.Channel));
    }

    [Fact]
    public async Task Mention_AfterTheAgentsRunnerWasDisconnected_IsUnreachableForWantOfARunner()
    {
        await using var w = await ReviewerTakingWorkFromMembers();
        (await w.Alex.Http.PostAsync($"/api/agents/{w.Reviewer.AgentId}/disconnect", null)).EnsureSuccessStatusCode();

        await w.Rosa.Post(w.Channel, "@reviewer please check the totals");

        Assert.Equal("runner", w.App.Sql().ExecuteScalar<string>("SELECT json_extract(data,'$.reason') FROM events WHERE type='MentionUnreachable'"));
    }

    [Fact]
    public async Task RebuildProjections_KeepsWhoEachAgentTakesWorkFrom()
    {
        await using var w = await ReviewerTakingWorkFromMembers();
        await RemoveFromTheProject(w, w.Sam);
        var before = Rows(w.App);

        w.App.Services.GetRequiredService<IEventStore>().RebuildProjections();

        Assert.Equal(before, Rows(w.App));
    }

    static string Rows(TestApp app)
    {
        using var c = app.Sql();
        return string.Join("\n", c.Query<string>("SELECT 'grant ' || project_id || ' ' || agent_id || ' ' || takes_work_from FROM work_grants ORDER BY 1")
            .Concat(c.Query<string>("SELECT 'person ' || project_id || ' ' || person_id FROM work_grant_people ORDER BY 1"))
            .Concat(c.Query<string>("SELECT 'runner ' || agent_id FROM work_runners ORDER BY 1")));
    }
}
