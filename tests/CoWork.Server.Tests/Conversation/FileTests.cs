using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Files with a message (everyday conversation, slice 10): a person uploads a file into a channel and sends it with a post; whoever sees the
/// channel can download it; an agent the post is given to gets it (its runner fetches it with its own token, for its thread only), and the
/// prompt says where it is in the workspace.
/// </summary>
public class FileTests
{
    static async Task<JsonElement> Upload(Person who, long channel, string name, string text, string type = "text/csv")
    {
        using var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(Encoding.UTF8.GetBytes(text)); part.Headers.ContentType = new MediaTypeHeaderValue(type);
        form.Add(part, "file", name);
        return await (await who.Http.PostAsync($"/api/channels/{channel}/files", form)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
    }
    static Task<HttpResponseMessage> PostWith(Person who, long channel, string body, params string[] files) =>
        who.Http.PostAsJsonAsync($"/api/channels/{channel}/posts", new { body, fileIds = files });

    [Fact]
    public async Task Post_WithAFile_ShowsTheFileOnThePost()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var file = (await Upload(w.Rosa, w.Channel, "refunds.csv", "id,amount\n1,19.99\n")).GetProperty("id").GetString()!;

        var post = await (await PostWith(w.Rosa, w.Channel, "yesterday's refunds", file)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("refunds.csv", post.GetProperty("meta").GetProperty("files")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Download_BySomeoneInTheChannel_GetsItsBytes()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var file = (await Upload(w.Rosa, w.Channel, "refunds.csv", "id,amount\n1,19.99\n")).GetProperty("id").GetString()!;
        (await PostWith(w.Rosa, w.Channel, "yesterday's refunds", file)).EnsureSuccessStatusCode();

        var bytes = await w.Alex.Http.GetStringAsync($"/api/files/{file}");

        Assert.Equal("id,amount\n1,19.99\n", bytes);
    }

    [Fact]
    public async Task Download_ByAnotherPersonBeforeItsSent_IsNotFound()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var file = (await Upload(w.Rosa, w.Channel, "refunds.csv", "id,amount\n")).GetProperty("id").GetString()!;

        var r = await w.Alex.Http.GetAsync($"/api/files/{file}");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Post_WithSomeoneElsesFile_IsABadRequest()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var rosas = (await Upload(w.Rosa, w.Channel, "refunds.csv", "id,amount\n")).GetProperty("id").GetString()!;

        var r = await PostWith(w.Alex, w.Channel, "look", rosas);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Download_OfAPage_IsADownloadNeverShownInTheApp()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var file = (await Upload(w.Rosa, w.Channel, "notes.html", "<script>alert(1)</script>", "text/html")).GetProperty("id").GetString()!;
        (await PostWith(w.Rosa, w.Channel, "notes", file)).EnsureSuccessStatusCode();

        var r = await w.Alex.Http.GetAsync($"/api/files/{file}");

        Assert.Equal("application/octet-stream", r.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Delivery_ToAnAgent_CarriesTheFileAndSaysWhereItIs()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var file = (await Upload(w.Rosa, w.Channel, "refunds.csv", "id,amount\n1,19.99\n")).GetProperty("id").GetString()!;

        (await PostWith(w.Rosa, w.Channel, "@reviewer check the three odd rows", file)).EnsureSuccessStatusCode();

        var d = await w.Reviewer.NextDelivery();
        Assert.Equal(("refunds.csv", true), (d.Files!.Single().Name, d.Text.Contains("attachments/refunds.csv")));
    }

    [Fact]
    public async Task RunnerFetch_OfAFileInItsThread_GetsItsBytes()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var file = (await Upload(w.Rosa, w.Channel, "refunds.csv", "id,amount\n1,19.99\n")).GetProperty("id").GetString()!;
        var post = (await (await PostWith(w.Rosa, w.Channel, "@reviewer check the three odd rows", file)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();

        var http = w.App.CreateClient(); http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", w.Reviewer.Token); http.DefaultRequestHeaders.Add("X-Cowork-Thread", post.ToString());
        var bytes = await http.GetStringAsync($"/api/runner/files/{file}");

        Assert.Equal("id,amount\n1,19.99\n", bytes);
    }

    [Fact]
    public async Task RunnerFetch_OfAFileInAnotherThread_IsNotFound()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var other = (await w.Alex.Post(w.Channel, "@reviewer hello")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        var file = (await Upload(w.Rosa, w.Channel, "refunds.csv", "id,amount\n")).GetProperty("id").GetString()!;
        (await PostWith(w.Rosa, w.Channel, "just for people", file)).EnsureSuccessStatusCode();

        var http = w.App.CreateClient(); http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", w.Reviewer.Token); http.DefaultRequestHeaders.Add("X-Cowork-Thread", other.ToString());
        var r = await http.GetAsync($"/api/runner/files/{file}");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }
}
