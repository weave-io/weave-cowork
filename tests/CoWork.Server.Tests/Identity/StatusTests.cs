using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Identity;

/// <summary>Status (everyday conversation, slice 12): a person says something about themselves, until a time or until they clear it; everyone
/// sees it while it lasts.</summary>
public class StatusTests
{
    static async Task<JsonElement> MemberAsSeenBy(Person viewer, long id) =>
        (await viewer.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("members").EnumerateArray().Single(m => m.GetProperty("id").GetInt64() == id);

    [Fact]
    public async Task Set_IsSeenByEveryoneOnThePerson()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");

        (await rosa.Http.PutAsJsonAsync("/api/me/status", new { emoji = "🌴", text = "On leave until Mon 22 Dec", until = Db.Now() + 86400_000 })).EnsureSuccessStatusCode();

        var status = (await MemberAsSeenBy(alex, rosa.Id)).GetProperty("personStatus");
        Assert.Equal(("🌴", "On leave until Mon 22 Dec"), (status.GetProperty("emoji").GetString(), status.GetProperty("text").GetString()));
    }

    [Fact]
    public async Task Set_IsRecordedInThePersonsOwnStream()
    {
        using var app = new TestApp();
        var alex = await app.Setup();

        (await alex.Http.PutAsJsonAsync("/api/me/status", new { emoji = "🎧", text = "Focusing" })).EnsureSuccessStatusCode();

        Assert.Equal($"person-{alex.Id}", app.Events("StatusSet").Single().StreamId);
    }

    [Fact]
    public async Task Status_OnceItsTimeHasPassed_IsntShown()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        (await rosa.Http.PutAsJsonAsync("/api/me/status", new { emoji = "🗓️", text = "In meetings", until = Db.Now() + 60_000 })).EnsureSuccessStatusCode();
        using (var c = app.Sql()) c.Execute("UPDATE people SET status_until=@past WHERE member_id=@id", new { past = Db.Now() - 1, id = rosa.Id });

        var member = await MemberAsSeenBy(alex, rosa.Id);

        Assert.Equal(JsonValueKind.Null, member.GetProperty("personStatus").ValueKind);
    }

    [Fact]
    public async Task Clear_TakesItAway()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        (await rosa.Http.PutAsJsonAsync("/api/me/status", new { emoji = "🎧", text = "Focusing" })).EnsureSuccessStatusCode();

        (await rosa.Http.DeleteAsync("/api/me/status")).EnsureSuccessStatusCode();

        Assert.Equal(JsonValueKind.Null, (await MemberAsSeenBy(alex, rosa.Id)).GetProperty("personStatus").ValueKind);
    }

    [Fact]
    public async Task Set_WithNoWords_IsABadRequest()
    {
        using var app = new TestApp();
        var alex = await app.Setup();

        var r = await alex.Http.PutAsJsonAsync("/api/me/status", new { emoji = "🎧", text = " " });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
