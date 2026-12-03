using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// What the audit tells of the conversation: who posted or replied where and whom they mentioned, a redaction, a deleted channel (by its name,
/// which the audit keeps). What people say is never in it.
/// </summary>
public class ConversationAuditTests
{
    static async Task<string[]> AuditSentences(Person admin) =>
        (await admin.Http.GetFromJsonAsync<JsonElement>("/api/audit")).GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("sentence").GetString()!).ToArray();

    [Fact]
    public async Task Audit_OfAPostMentioningAnAgent_TellsWhoPostedWhereAndWhomTheyMentioned()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        await w.Alex.Post(w.Channel, "@reviewer what does this repository do?");
        await w.App.SettleViews();

        Assert.Contains("Alex posted in #checkout-app, mentioning reviewer.", await AuditSentences(w.Alex));
    }

    [Fact]
    public async Task Audit_OfAPost_LeavesOutWhatWasSaid()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        await w.Alex.Post(w.Channel, "@reviewer what does this repository do?");
        await w.App.SettleViews();

        Assert.DoesNotContain(await AuditSentences(w.Alex), s => s.Contains("what does this repository do"));
    }

    [Fact]
    public async Task Audit_OfAReplyMentioningAnAgent_TellsWhoRepliedInAThreadWhere()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Alex.Post(w.Channel, "@reviewer what does this repository do?")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery(); await w.Reviewer.End(root);

        await w.Rosa.Post(w.Channel, "@reviewer can you run git log -3?", root);
        await w.App.SettleViews();

        Assert.Contains("Rosa replied in a thread in #checkout-app, mentioning reviewer.", await AuditSentences(w.Alex));
    }

    [Fact]
    public async Task Audit_OfARedaction_TellsWhoRedactedWhere()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var post = (await w.Alex.Post(w.Channel, "@rosa the password is hunter2")).GetProperty("id").GetInt64();

        (await w.Alex.Http.PostAsync($"/api/posts/{post}/redact", null)).EnsureSuccessStatusCode();
        await w.App.SettleViews();

        Assert.Contains("Alex redacted a message in #checkout-app.", await AuditSentences(w.Alex));
    }

    [Fact]
    public async Task Audit_OfADeletedChannel_KeepsTheFactAndTheChannelsName()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.Alex.Post(w.Channel, "@rosa the password is hunter2");

        (await w.Alex.Http.DeleteAsync($"/api/channels/{w.Channel}")).EnsureSuccessStatusCode();
        await w.App.SettleViews();

        Assert.Contains("Alex deleted #checkout-app.", await AuditSentences(w.Alex));
    }
}
