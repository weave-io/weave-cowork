using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Conversation;

/// <summary>A post's author comes from whoever is signed in, never from what the request says.</summary>
public class PostAuthorTests
{
    [Fact]
    public async Task Post_NamingSomeoneElseAsItsAuthor_IsAuthoredByTheCaller()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        var checkoutApp = await alex.Channel("checkout-app");

        var r = await rosa.Http.PostAsJsonAsync($"/api/channels/{checkoutApp}/posts", new { body = "hello", authorId = alex.Id });

        r.EnsureSuccessStatusCode();
        Assert.Equal(rosa.Id, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("authorId").GetInt64());
    }
}
