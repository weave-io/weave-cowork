using System.Net;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// A thread token opens one door, for one thread: the runner inside that thread's sandbox hears and speaks only for it, the token isn't a
/// person or a pool, the server keeps only its hash, and suspending the sandbox or removing the team agent revokes it.
/// </summary>
public class ThreadTokenTests
{
    [Fact]
    public async Task Mention_OfATeamAgent_GivesTheSandboxAThreadTokenOf64Characters()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (_, create) = await w.Ask(w.Rosa, "@researcher what does src/tax.ts do?");

        Assert.Equal(64, create.Spec.ThreadToken.Length);
    }

    [Fact]
    public async Task Mention_OfATeamAgent_StoresTheThreadTokensHashForThatThreadAgentAndProject()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (thread, create) = await w.Ask(w.Rosa, "@researcher what does src/tax.ts do?");

        Assert.Equal(1, w.Count("SELECT COUNT(*) FROM thread_tokens WHERE token_hash=@h AND thread_id=@thread AND agent_id=@a AND project_id=@p AND revoked_at IS NULL",
            new { h = Tokens.Hash(create.Spec.ThreadToken), thread, a = w.ResearcherId, p = w.ProjectId }));
    }

    [Fact]
    public async Task Mention_OfATeamAgent_KeepsTheThreadTokenOutOfTheEventLog()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (_, create) = await w.Ask(w.Rosa, "@researcher what does src/tax.ts do?");

        Assert.DoesNotContain(create.Spec.ThreadToken, string.Concat(w.App.Sql().Query<string>("SELECT data FROM events")));
    }

    [Fact]
    public async Task Mention_InTwoThreads_GivesEachSandboxItsOwnThreadToken()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (_, createA) = await w.Ask(w.Rosa, "@researcher look at the cart");
        var (_, createB) = await w.Ask(w.Sam, "@researcher look at refunds");

        Assert.NotEqual(createA.Spec.ThreadToken, createB.Spec.ThreadToken);
    }

    [Fact]
    public async Task Delivery_ForAnotherThread_GoesOnlyToThatThreadsSandbox()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, boxA) = await w.ASandboxInATurn(w.Rosa, "@researcher look at the cart");
        await using var a = boxA;
        var (b, createB) = await w.Ask(w.Sam, "@researcher look at refunds");

        await using var boxB = await w.Start(createB.Spec);

        Assert.Equal(b, (await boxB.NextDelivery()).ThreadId);          // Sam's message waited for Sam's sandbox
        Assert.False(boxA.Delivered.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Stream_ForAnotherThread_IsRefused()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, boxA) = await w.ASandboxInATurn(w.Rosa, "@researcher look at the cart");
        await using var a = boxA;
        var (b, _) = await w.Ask(w.Sam, "@researcher look at refunds");

        await Assert.ThrowsAsync<HubException>(() => boxA.Conn.InvokeAsync("Stream", new StreamEvent(b, StreamKinds.Text, "I'm in Sam's thread")));
    }

    [Fact]
    public async Task RequestPermission_ForAnotherThread_IsRefused()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, boxA) = await w.ASandboxInATurn(w.Rosa, "@researcher look at the cart");
        await using var a = boxA;
        var (b, _) = await w.Ask(w.Sam, "@researcher look at refunds");

        await Assert.ThrowsAsync<HubException>(() => boxA.Conn.InvokeAsync("RequestPermission", new PermissionRequestMsg(b, "r1", "run rm -rf", Array.Empty<PermissionOption>())));
    }

    [Fact]
    public async Task SpeakingForAnotherThread_AddsNothingToThatThread()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, boxA) = await w.ASandboxInATurn(w.Rosa, "@researcher look at the cart");
        await using var a = boxA;
        var (b, _) = await w.Ask(w.Sam, "@researcher look at refunds");
        var before = w.Count("SELECT COUNT(*) FROM events WHERE stream_id=@s", new { s = $"thread-{b}" });

        await Record.ExceptionAsync(() => boxA.Conn.InvokeAsync("Stream", new StreamEvent(b, StreamKinds.Text, "I'm in Sam's thread")));
        await Record.ExceptionAsync(() => boxA.Conn.InvokeAsync("RequestPermission", new PermissionRequestMsg(b, "r1", "run rm -rf", Array.Empty<PermissionOption>())));

        Assert.Equal(before, w.Count("SELECT COUNT(*) FROM events WHERE stream_id=@s", new { s = $"thread-{b}" }));
    }

    [Fact]
    public async Task ThreadToken_OnThePeopleApi_IsUnauthorized()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, create) = await w.Ask(w.Rosa, "@researcher look at the cart");

        var res = await w.App.ClientWith(create.Spec.ThreadToken).GetAsync("/api/bootstrap");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task ThreadToken_OnThePoolHub_IsUnauthorized()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, create) = await w.Ask(w.Rosa, "@researcher look at the cart");

        var res = await w.App.ClientWith(create.Spec.ThreadToken).PostAsync("/hubs/pool/negotiate?negotiateVersion=1", null);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Suspend_RevokesTheThreadToken()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher read src/tax.ts");
        await using (box) await box.End();

        await w.Suspended(spec);

        Assert.Equal(0, w.Count("SELECT COUNT(*) FROM thread_tokens WHERE revoked_at IS NULL"));
    }

    [Fact]
    public async Task Suspend_LeavesTheGatewayClosedToTheOldThreadToken()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher look at the cart");
        await using var _ = box;

        await w.AskToSuspend(spec);

        Assert.Equal(HttpStatusCode.Unauthorized, (await w.App.ClientWith(spec.ThreadToken).GetAsync("/gateway/v1/models")).StatusCode);
    }

    [Fact]
    public async Task Suspend_LeavesTheRunnerHubClosedToTheOldThreadToken()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher look at the cart");
        await using var _ = box;

        await w.AskToSuspend(spec);

        await Assert.ThrowsAnyAsync<Exception>(() => FakeSandbox.Connect(w.App, spec));
    }

    [Fact]
    public async Task FailedReport_RevokesTheThreadToken()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, create) = await w.Ask(w.Rosa, "@researcher hello");

        await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Failed, "podman run failed: no such image");

        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM posts WHERE kind='notice'") == 1, "the notice");
        Assert.Equal(0, w.Count("SELECT COUNT(*) FROM thread_tokens WHERE revoked_at IS NULL"));
    }

    [Fact]
    public async Task Resume_GivesTheSandboxANewThreadToken()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher read src/tax.ts");
        await using (box) await box.End();
        await w.Suspended(spec);

        await w.Rosa.Post(w.Channel, "@researcher what was the function called?", thread);

        Assert.NotEqual(spec.ThreadToken, (await w.Pool.Next<ResumeSandbox>()).Spec.ThreadToken);
    }

    [Fact]
    public async Task Resume_LeavesTheOldThreadTokenRevoked()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher read src/tax.ts");
        await using (box) await box.End();
        await w.Suspended(spec);

        await w.Rosa.Post(w.Channel, "@researcher what was the function called?", thread);
        await w.Pool.Next<ResumeSandbox>();

        await Assert.ThrowsAnyAsync<Exception>(() => FakeSandbox.Connect(w.App, spec));
    }

    [Fact]
    public async Task DeleteTeamAgent_ClosesItsSandboxRunnersConnections()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await w.ASandboxInATurn(w.Rosa, "@researcher look at the cart");
        await using var _ = box;

        await (await w.Alex.Http.DeleteAsync($"/api/agents/{w.ResearcherId}")).Content.ReadAsStringAsync();

        await box.Closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task DeleteTeamAgent_RevokesEveryThreadTokenItHas()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, boxA) = await w.ASandboxInATurn(w.Rosa, "@researcher look at the cart");
        await using var a = boxA;
        var (_, _, boxB) = await w.ASandboxInATurn(w.Sam, "@researcher look at refunds");
        await using var b = boxB;

        await (await w.Alex.Http.DeleteAsync($"/api/agents/{w.ResearcherId}")).Content.ReadAsStringAsync();

        await Task.WhenAll(boxA.Closed.Task, boxB.Closed.Task).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, w.Count("SELECT COUNT(*) FROM thread_tokens WHERE revoked_at IS NULL"));
    }
}
