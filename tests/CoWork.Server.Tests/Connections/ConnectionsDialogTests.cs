using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Connections;

/// <summary>The Connections dialog, for admins: the kinds of service they can connect, the company's connections and what each reaches, and the
/// projects whose repositories they serve.</summary>
public class ConnectionsDialogTests
{
    [Fact]
    public async Task Dialog_BeforeGitHubIsSetUp_OffersToSetItUpWithTheAppsIdNameAndKey()
    {
        await using var w = await ConnectionsWorld.LumenLabs();

        var github = (await w.Dialog()).GetProperty("kinds").EnumerateArray().Single(k => k.GetProperty("id").GetString() == "github");

        Assert.Equal((false, "appId appName privateKey"),
            (github.GetProperty("setUp").GetBoolean(), string.Join(' ', github.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("id").GetString()))));
    }

    [Fact]
    public async Task Dialog_ForAConnection_SaysHowManyRepositoriesItReaches()
    {
        await using var w = await ConnectionsWorld.LumenLabs();
        await w.LumenLabsOnGitHub();

        var c = Assert.Single((await w.Dialog()).GetProperty("connections").EnumerateArray());

        Assert.Equal(("GitHub", "lumen-labs", 3, "Alex"), (c.GetProperty("kindName").GetString(), c.GetProperty("account").GetString(), c.GetProperty("reaches").GetInt32(), c.GetProperty("addedBy").GetString()));
    }

    [Fact]
    public async Task Dialog_ForAProjectWithARepositoryAConnectionReaches_ListsItAsUsed()
    {
        await using var w = await ConnectionsWorld.LumenLabs();
        await w.LumenLabsOnGitHub();
        (await w.Alex.Http.PostAsJsonAsync("/api/projects", new { name = "Checkout app", about = "", memberIds = Array.Empty<long>(),
            folder = new { kind = "repository", name = "checkout-app", url = "https://github.com/lumen-labs/checkout-app.git", branch = "main" } })).EnsureSuccessStatusCode();

        var used = Assert.Single((await w.Dialog()).GetProperty("projects").EnumerateArray());

        Assert.Equal(("Checkout app", "lumen-labs/checkout-app"), (used.GetProperty("name").GetString(), Assert.Single(used.GetProperty("resources").EnumerateArray()).GetString()));
    }

    [Fact]
    public async Task Dialog_WithoutReach_SaysWhichKindOfServiceEachConnectionIsWithoutAskingWhatItReaches()
    {
        await using var w = await ConnectionsWorld.LumenLabs();
        await w.LumenLabsOnGitHub();

        var c = Assert.Single((await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/connections?reach=false")).GetProperty("connections").EnumerateArray());

        Assert.Equal(("repository-host", JsonValueKind.Null, JsonValueKind.Null), (c.GetProperty("group").GetString(), c.GetProperty("reaches").ValueKind, c.GetProperty("error").ValueKind));
    }

    [Fact]
    public async Task Dialog_ForSomeoneWhoIsNotAnAdmin_IsRefused()
    {
        await using var w = await ConnectionsWorld.LumenLabs();

        var r = await w.Rosa.Http.GetAsync("/api/connections");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }
}

/// <summary>A repository's address, taken apart into its host and its owner/name, whichever way people write it.</summary>
public class GitAddressTests
{
    [Theory]
    [InlineData("https://github.com/lumen-labs/checkout-app")]
    [InlineData("https://github.com/lumen-labs/checkout-app.git")]
    [InlineData("git@github.com:lumen-labs/checkout-app.git")]
    [InlineData("ssh://git@github.com/lumen-labs/checkout-app")]
    public void Parse_ARepositoryAddress_GivesItsHostAndPath(string url) =>
        Assert.Equal(new GitAddress("github.com", "lumen-labs/checkout-app"), GitAddress.Parse(url));

    [Theory]
    [InlineData("/srv/git/checkout-app.git")]
    [InlineData("https://github.com/lumen-labs")]
    [InlineData("https://github.com/lumen-labs/../other/repo")]
    public void Parse_SomethingThatIsNotARepositoryOnAHost_GivesNothing(string url) => Assert.Null(GitAddress.Parse(url));
}
