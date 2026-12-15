using System.Text;
using System.Text.Json.Nodes;

namespace CoWork.Server.Tests.Connections;

/// <summary>
/// A connection package's connection.json is checked when it is read (ideas/connection-packages): a kind CoWork has is one whose rules it can
/// apply, and a package that can't be used says each problem, in words its author can act on.
/// </summary>
public class ConnectionManifestTests
{
    static JsonObject ALedgerPackage() => new()
    {
        ["id"] = "ledger", ["version"] = "1.2.0", ["engines"] = new JsonObject { ["cowork-connections"] = "^1" }, ["title"] = "Ledger",
        ["connect"] = new JsonObject { ["oauth"] = new JsonObject { ["authorize"] = "https://ledger.example/oauth/authorize", ["token"] = "https://ledger.example/oauth/token", ["scopes"] = "books" } },
        ["mcp"] = new JsonArray(new JsonObject { ["name"] = "ledger", ["url"] = "https://ledger.example/mcp" }),
        ["account"] = new JsonObject { ["tool"] = "get_company", ["name"] = "/name", ["id"] = "/id" },
        ["resources"] = new JsonObject
        {
            ["book"] = new JsonObject
            {
                ["list"] = new JsonObject { ["tool"] = "list_books", ["items"] = "/books", ["id"] = "/id", ["name"] = "/name" },
                ["named"] = new JsonArray(new JsonObject { ["arguments"] = new JsonArray("book") }),
            },
        },
    };

    static ConnectionPackage Read(JsonObject manifest) =>
        ConnectionManifest.Read(new Dictionary<string, byte[]> { ["connection.json"] = Encoding.UTF8.GetBytes(manifest.ToJsonString()) }, shipsWithCoWork: false);

    static IReadOnlyList<string> Problems(JsonObject manifest) => Assert.Throws<ConnectionManifestException>(() => Read(manifest)).Problems;

    [Fact]
    public void ReadShipped_TheLinearPackage_DeclaresTeamsAsItsResource()
    {
        var linear = ConnectionPackages.ReadShipped().Single(p => p.Id == "linear");

        Assert.Equal(("team", "teams", true), (linear.Resource.One, linear.Resource.Many, linear.ShipsWithCoWork));
    }

    [Fact]
    public void Read_APackageWithTheFieldsItNeeds_NamesItsResourceAfterItsKind()
    {
        var ledger = Read(ALedgerPackage());

        Assert.Equal(("book", "books"), (ledger.Resource.One, ledger.Resource.Many));
    }

    [Fact]
    public void Read_APackageForAnotherVersionOfTheFormat_IsRefused()
    {
        var manifest = ALedgerPackage();
        manifest["engines"] = new JsonObject { ["cowork-connections"] = "^2" };

        Assert.Contains(Problems(manifest), p => p.StartsWith("\"engines\""));
    }

    [Fact]
    public void Read_APackageWithAPatternThatCatchesNothing_SaysThePatternNeedsAGroup()
    {
        var manifest = ALedgerPackage();
        manifest["resources"]!["book"]!["named"] = new JsonArray(new JsonObject { ["arguments"] = new JsonArray("invoice"), ["pattern"] = "^INV-\\d+$" });

        Assert.Contains("\"resources.book.named[0].pattern\" has a group, (…), that catches the resource's name", Problems(manifest));
    }

    [Fact]
    public void Read_APackageWithNoWayToListItsResources_SaysSo()
    {
        var manifest = ALedgerPackage();
        ((JsonObject)manifest["resources"]!["book"]!).Remove("list");

        Assert.Contains(Problems(manifest), p => p.StartsWith("\"resources.book.list\""));
    }

    [Fact]
    public void Read_APackageWithEverythingWrong_ListsEachProblem()
    {
        var problems = Problems(new JsonObject { ["id"] = "Not An Id" });

        Assert.True(problems.Count >= 6, string.Join("\n", problems));
    }

    [Fact]
    public void At_AnotherOrigin_MovesEveryAddressAndKeepsItsPath()
    {
        var ledger = Read(ALedgerPackage()).At("http://127.0.0.1:5999");

        Assert.Equal(("http://127.0.0.1:5999/oauth/authorize", "http://127.0.0.1:5999/oauth/token", "http://127.0.0.1:5999/mcp"),
            (ledger.OAuth.Authorize, ledger.OAuth.Token, ledger.Mcp[0].Url));
    }

    [Fact]
    public void ReadShipped_TheLinearPackage_DeclaresWhatItsAccountWideResourceStandsFor()
    {
        var linear = ConnectionPackages.ReadShipped().Single(p => p.Id == "linear");

        Assert.Equal("projects, documents, initiatives, people and notifications: what names no team", linear.Resource.AccountWide);
    }

    [Fact]
    public void Read_APackageWhoseAccountWideSaysNothing_SaysWhatItShouldSay()
    {
        var manifest = ALedgerPackage();
        manifest["resources"]!["accountWide"] = new JsonObject();

        Assert.Contains(Problems(manifest), p => p.StartsWith("\"resources.accountWide.says\""));
    }
}
