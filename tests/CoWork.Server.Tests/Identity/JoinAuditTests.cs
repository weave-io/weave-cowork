using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Identity;

/// <summary>One sign-up is one audit sentence: who joined and whose invite link they used.</summary>
public class JoinAuditTests
{
    static async Task<string[]> AuditSentences(Person admin) =>
        (await admin.Http.GetFromJsonAsync<JsonElement>("/api/audit")).GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("sentence").GetString()!).ToArray();

    [Fact]
    public async Task Audit_OfAPersonJoining_TellsWhoseInviteLinkTheyUsed()
    {
        using var app = new TestApp();
        var alex = await app.Setup();

        await app.Join(alex, "rosa", "Rosa");
        await app.SettleViews();

        Assert.Contains("Rosa joined with an invite link from Alex.", await AuditSentences(alex));
    }

    [Fact]
    public async Task Audit_OfAPersonJoining_DoesNotAlsoTellTheInviteWasUsed()
    {
        using var app = new TestApp();
        var alex = await app.Setup();

        await app.Join(alex, "rosa", "Rosa");
        await app.SettleViews();

        Assert.DoesNotContain(await AuditSentences(alex), s => s.Contains("used an invite link"));
    }
}
