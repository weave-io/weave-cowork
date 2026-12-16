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

    static ConnectionPackage ReadLedger(System.Text.Json.Nodes.JsonObject manifest) => Read(manifest);

    [Fact]
    public void Read_APackageWithItsOwnService_DeclaresItsToolsAndNoMcpServer()
    {
        var ledger = ReadLedger(LedgerPackage.Manifest());

        Assert.Equal((true, 0), (ledger.Service, ledger.Mcp.Count));
        Assert.Equal(["find_invoices", "get_invoice", "issue_credit_note", "add_note"], ledger.Tools!.Select(t => t.Name));
    }

    [Fact]
    public void Read_AToolThatAsks_AsksAndWrites()
    {
        var credit = ReadLedger(LedgerPackage.Manifest()).Tools!.Single(t => t.Name == "issue_credit_note");

        Assert.Equal((true, true, true), (credit.Asks, credit.Writes, credit.PlacedByService));
    }

    [Fact]
    public void Read_APackageWithItsOwnServiceAndAnOAuthApplication_IsRefused()
    {
        var manifest = LedgerPackage.Manifest();
        manifest["connect"] = new JsonObject { ["oauth"] = new JsonObject { ["authorize"] = "https://ledger.example/a", ["token"] = "https://ledger.example/t" } };

        Assert.Contains(Problems(manifest), p => p.Contains("its service keeps its own credential"));
    }

    [Fact]
    public void Read_AToolThatAsksButDoesNotWrite_IsRefused()
    {
        var manifest = LedgerPackage.Manifest();
        manifest["tools"]![0]!["asks"] = true;

        Assert.Contains("\"tools.find_invoices\" asks, so it writes: say \"writes\": true", Problems(manifest));
    }

    [Fact]
    public void Read_AToolWhoseInputIsInAnotherFile_SaysThatIsntSupportedYet()
    {
        var manifest = LedgerPackage.Manifest();
        manifest["tools"]![0]!["input"] = new JsonObject { ["$ref"] = "./find_invoices.schema.json" };

        Assert.Contains(Problems(manifest), p => p.StartsWith("\"tools.find_invoices\".input"));
    }

    static JsonObject TheGoogleDocsExample() => GooglePackage.Manifest("https://google.example");

    [Fact]
    public void Read_TheGoogleDocsExample_IsOverTwoServersWithALookupAndItsAccountFromTheSignIn()
    {
        var google = Read(TheGoogleDocsExample());

        Assert.Equal((2, true, "drive/get_file_metadata"), (google.Mcp.Count, google.Account!.FromIdToken, google.Resource.Named.Single(r => r.Lookup is not null).Lookup!.Tool));
    }

    [Fact]
    public void Read_APackageWithTwoServersOfTheSameName_IsRefused()
    {
        var manifest = TheGoogleDocsExample();
        manifest["mcp"]![1]!["name"] = "docs";

        Assert.Contains("each of \"mcp\" has a name of its own", Problems(manifest));
    }

    [Fact]
    public void Read_AnAccountFromTheSignInWithoutOpenId_SaysToAskForIt()
    {
        var manifest = TheGoogleDocsExample();
        manifest["connect"]!["oauth"]!["scopes"] = "https://www.googleapis.com/auth/drive";

        Assert.Contains(Problems(manifest), p => p.Contains("asks for openid"));
    }

    [Fact]
    public void Read_ALookupOnAServerThePackageDoesNotHave_IsRefused()
    {
        var manifest = TheGoogleDocsExample();
        manifest["resources"]!["sharedDrive"]!["named"]![1]!["lookup"]!["tool"] = "sheets/get_file_metadata";

        Assert.Contains(Problems(manifest), p => p.StartsWith("\"resources.sharedDrive.named[1].lookup\""));
    }
}
