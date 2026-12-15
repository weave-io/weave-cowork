using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Conversation;

/// <summary>Custom emoji (everyday conversation, slice 12): an admin adds a small image with a name, and anyone reacts with it as ":name:".</summary>
public class CustomEmojiTests
{
    static readonly byte[] APixel = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    static Task<HttpResponseMessage> Add(Person who, string name, string type = "image/png")
    {
        var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(APixel); part.Headers.ContentType = new MediaTypeHeaderValue(type);
        form.Add(new StringContent(name), "name"); form.Add(part, "file", name + ".png");
        return who.Http.PostAsync("/api/emoji", form);
    }

    [Fact]
    public async Task Add_ByAnAdmin_IsInEveryonesList()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");

        (await Add(alex, "shipit")).EnsureSuccessStatusCode();

        var names = (await rosa.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("customEmoji").EnumerateArray().Select(n => n.GetString());
        Assert.Equal(new[] { "shipit" }, names);
    }

    [Fact]
    public async Task Add_BySomeoneWhoIsntAnAdmin_IsForbidden()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");

        var r = await Add(rosa, "shipit");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Add_OfSomethingThatIsntAnImage_IsABadRequest()
    {
        using var app = new TestApp();
        var alex = await app.Setup();

        var r = await Add(alex, "notes", "text/html");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task React_WithACustomEmoji_IsAReaction()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        var ch = await alex.Channel("checkout-app");
        (await Add(alex, "shipit")).EnsureSuccessStatusCode();
        var post = (await alex.Post(ch, "Release candidate is up")).GetProperty("id").GetInt64();

        (await rosa.Http.PutAsync($"/api/posts/{post}/reactions/{Uri.EscapeDataString(":shipit:")}", null)).EnsureSuccessStatusCode();

        Assert.Equal(":shipit:", app.Events("ReactionAdded").Single().Data.GetProperty("emoji").GetString());
    }

    [Fact]
    public async Task React_WithACustomEmojiNobodyAdded_IsABadRequest()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var ch = await alex.Channel("checkout-app");
        var post = (await alex.Post(ch, "Release candidate is up")).GetProperty("id").GetInt64();

        var r = await alex.Http.PutAsync($"/api/posts/{post}/reactions/{Uri.EscapeDataString(":nope:")}", null);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Image_IsServedAsTheImageItIs()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        (await Add(alex, "shipit")).EnsureSuccessStatusCode();

        var r = await alex.Http.GetAsync("/api/emoji/shipit");

        Assert.Equal(("image/png", APixel.Length), (r.Content.Headers.ContentType?.MediaType, (await r.Content.ReadAsByteArrayAsync()).Length));
    }

    [Fact]
    public async Task Remove_ByAnAdmin_TakesItOutOfTheList()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        (await Add(alex, "shipit")).EnsureSuccessStatusCode();

        (await alex.Http.DeleteAsync("/api/emoji/shipit")).EnsureSuccessStatusCode();

        Assert.Empty((await alex.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("customEmoji").EnumerateArray());
    }
}
