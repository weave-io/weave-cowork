using System.Text.Json.Nodes;

namespace CoWork.Server.Tests.Connections;

/// <summary>
/// The Linear package that ships with CoWork says how Linear's tool calls are read (decided 14 December 2026: tool scope is per team; 15 December
/// 2026: Linear is a connection package): which team a call names, whether it writes, where the line saying who asked goes, and what a result
/// shows of teams a task may not read. Calls and results are in the real Linear's shapes (an issue's identifier is its <c>id</c>; its team is
/// <c>team</c>, the team's name, and <c>teamId</c>).
/// </summary>
public class LinearPackageTests
{
    static readonly PackageRules Linear = new(ConnectionPackages.ReadShipped().Single(p => p.Id == "linear"));
    static readonly Resource Checkout = new("team-checkout", "Checkout", null, false, "LUM"), Payments = new("team-payments", "Payments", null, false, "PAY");
    static readonly Resource[] Reach = [Checkout, Payments];

    static ToolCall Call(string tool, object args, bool? readOnly = null) => new(tool, JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(args))!.AsObject(), readOnly);
    static bool OnlyCheckout(string team) => team == Checkout.Id;
    static JsonObject Issue(string id, string team, string teamId) => new() { ["id"] = id, ["uuid"] = "uuid-" + id.ToLowerInvariant(), ["title"] = "An issue", ["team"] = team, ["teamId"] = teamId };

    [Fact]
    public void Scope_OfACommentOnAnIssue_NamesTheTeamItsIdentifierCarries()
    {
        var scope = Linear.Scope(Call("save_comment", new { issueId = "LUM-142", body = "Fixed." }));

        Assert.Equal(["LUM"], scope.Named);
    }

    [Fact]
    public void Scope_OfACommentWithNoReadOnlyHint_Writes()
    {
        var scope = Linear.Scope(Call("save_comment", new { issueId = "LUM-142", body = "Fixed." }));

        Assert.True(scope.Writes);
    }

    [Fact]
    public void Scope_OfReadingAnIssue_ReadsItsTeam()
    {
        var scope = Linear.Scope(Call("get_issue", new { id = "lum-142" }, readOnly: true));

        Assert.Equal((false, Checkout), (scope.Writes, Linear.Resolve(Assert.Single(scope.Named), Reach)));
    }

    [Fact]
    public void Scope_OfListingIssuesInATeam_NamesTheTeamAsWritten()
    {
        var scope = Linear.Scope(Call("list_issues", new { team = "Checkout" }, readOnly: true));

        Assert.Equal(["Checkout"], scope.Named);
    }

    [Fact]
    public void Scope_OfAReadingToolThatSaysItIsNotReadOnly_Writes()
    {
        var scope = Linear.Scope(Call("get_issue", new { id = "LUM-142" }, readOnly: false));

        Assert.True(scope.Writes);
    }

    [Fact]
    public void Scope_OfAToolThatSaysNothingOfReadingOnly_Writes()
    {
        var scope = Linear.Scope(Call("archive_everything", new { }));

        Assert.True(scope.Writes);
    }

    [Fact]
    public void Scope_OfAnIssueNamedByItsInternalId_IsUnclear()
    {
        var scope = Linear.Scope(Call("save_comment", new { issueId = "8f2c0c1e-1111-4a5b-9c33-0a1b2c3d4e5f", body = "Fixed." }));

        Assert.Equal((true, 0), (scope.Unclear, scope.Named.Count));
    }

    [Fact]
    public void Scope_OfListingTeams_NamesNone()
    {
        var scope = Linear.Scope(Call("list_teams", new { }, readOnly: true));

        Assert.Equal((false, 0, false), (scope.Writes, scope.Named.Count, scope.Unclear));
    }

    [Theory]
    [InlineData("LUM")]
    [InlineData("checkout")]
    [InlineData("team-checkout")]
    public void Resolve_ATeamByItsKeyNameOrId_FindsIt(string named)
    {
        Assert.Equal(Checkout, Linear.Resolve(named, Reach));
    }

    [Fact]
    public void Resolve_ATeamTheConnectionDoesNotReach_FindsNothing()
    {
        Assert.Null(Linear.Resolve("GRO", Reach));
    }

    [Fact]
    public void Attribute_AComment_AddsWhoAskedToItsBody()
    {
        var args = Linear.Attribute(Call("save_comment", new { issueId = "LUM-142", body = "Fixed on cowork/482." }), "Asked by Rosa Delgado in #checkout-app · done by builder");

        Assert.Equal("Fixed on cowork/482.\n\nAsked by Rosa Delgado in #checkout-app · done by builder", (string?)args["body"]);
    }

    [Fact]
    public void Attribute_ANewIssueWithNoDescription_GivesItOneThatSaysWhoAsked()
    {
        var args = Linear.Attribute(Call("save_issue", new { title = "Refunds in yen", team = "Checkout" }), "Asked by Rosa Delgado in #checkout-app · done by builder");

        Assert.Equal("Asked by Rosa Delgado in #checkout-app · done by builder", (string?)args["description"]);
    }

    [Fact]
    public void Attribute_AChangeToAnIssuesStateOnly_LeavesItsDescriptionAlone()
    {
        var args = Linear.Attribute(Call("save_issue", new { id = "LUM-142", state = "Done" }), "Asked by Rosa Delgado in #checkout-app · done by builder");

        Assert.False(args.ContainsKey("description"));
    }

    [Fact]
    public void Attribute_ACommentThatAlreadySaysWhoAsked_AddsNothing()
    {
        var args = Linear.Attribute(Call("save_comment", new { issueId = "LUM-142", body = "Fixed.\n\nAsked by Rosa Delgado in #checkout-app · done by builder" }), "Asked by Rosa Delgado in #checkout-app · done by builder");

        Assert.Equal("Fixed.\n\nAsked by Rosa Delgado in #checkout-app · done by builder", (string?)args["body"]);
    }

    [Fact]
    public void Describe_ACommentOnAnIssue_SaysWhatItWouldDo()
    {
        Assert.Equal("comment on LUM-142", Linear.Describe(Call("save_comment", new { issueId = "LUM-142", body = "Fixed." })));
    }

    [Fact]
    public void Done_ACommentOnAnIssue_SaysWhatItDid()
    {
        Assert.Equal("Commented on LUM-142", Linear.Done(Call("save_comment", new { issueId = "LUM-142", body = "Fixed." })));
    }

    [Fact]
    public void Filter_AListWithAnIssueInATeamTheTaskCannotRead_LeavesItOut()
    {
        var text = new JsonObject { ["issues"] = new JsonArray(Issue("LUM-142", "Checkout", "team-checkout"), Issue("PAY-7", "Payments", "team-payments")) }.ToJsonString();

        var shown = Linear.Filter(text, Reach, OnlyCheckout);

        Assert.Equal((1, false), (shown.LeftOut, shown.Text.Contains("PAY-7")));
    }

    [Fact]
    public void Filter_AnIssueInATeamTheTaskCannotRead_IsRefusedForThatTeam()
    {
        var text = Issue("PAY-7", "Payments", "team-payments").ToJsonString();

        var shown = Linear.Filter(text, Reach, OnlyCheckout);

        Assert.Equal(["team-payments"], shown.RefusedFor);
    }

    [Fact]
    public void Filter_TextThatIsNotJsonAndNamesAnIssueInAnotherTeam_IsRefusedForThatTeam()
    {
        var shown = Linear.Filter("PAY-7 Payouts in yen are off by one", Reach, OnlyCheckout);

        Assert.Equal(["team-payments"], shown.RefusedFor);
    }

    [Fact]
    public void Filter_AListOfTeams_LeavesItAsItIs()
    {
        var text = new JsonObject { ["teams"] = new JsonArray(new JsonObject { ["id"] = "team-checkout", ["key"] = "LUM", ["name"] = "Checkout" }, new JsonObject { ["id"] = "team-payments", ["key"] = "PAY", ["name"] = "Payments" }) }.ToJsonString();

        var shown = Linear.Filter(text, Reach, OnlyCheckout);

        Assert.Equal((text, 0), (shown.Text, shown.LeftOut));
    }

    [Fact]
    public void Filter_AnIssueInAListThatNamesItsTeamOnlyByName_IsLeftOut()
    {
        var text = new JsonObject { ["issues"] = new JsonArray(new JsonObject { ["id"] = "PAY-7", ["title"] = "Payouts", ["team"] = "Payments" }) }.ToJsonString();

        var shown = Linear.Filter(text, Reach, OnlyCheckout);

        Assert.Equal(1, shown.LeftOut);
    }

    [Fact]
    public void Describe_ListingIssuesWithNoTeam_LeavesTheTeamOut()
    {
        Assert.Equal("list issues", Linear.Describe(Call("list_issues", new { query = "refunds" }, readOnly: true)));
    }

    [Fact]
    public void Describe_AToolThePackageHasNoWordsFor_SaysItsName()
    {
        Assert.Equal("use list_cycles", Linear.Describe(Call("list_cycles", new { teamId = "team-checkout" }, readOnly: true)));
    }
}
