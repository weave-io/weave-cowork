using System.Text;
using System.Text.Json.Nodes;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A canvas package's canvas.json, read into a frame kind's declaration: Plan, which ships with CoWork, and the reasons a package is
/// refused, all of them at once.</summary>
public class CanvasManifestTests
{
    static readonly Dictionary<string, byte[]> AFrameAndItsSchema = new()
    {
        ["index.html"] = Encoding.UTF8.GetBytes("<!doctype html><title>Board</title>"),
        ["state.schema.json"] = Encoding.UTF8.GetBytes("""{"type":"object","properties":{"cards":{"type":"array"}},"required":["cards"]}"""),
    };

    static JsonNode ABoard(string change = "") => JsonNode.Parse($$$"""
        {"id":"board","version":"0.3.0","title":"Board","description":"Cards in columns.",
         "input":{"type":"object","properties":{"name":{"type":"string"}},"required":["name"]},"key":"/name",
         "state":{"$ref":"./state.schema.json","maxBytes":4096,"initial":{"cards":[]}},"view":{"frame":"./index.html"}{{{change}}}}
        """)!;

    static CanvasPackage Shipped(string id) => CanvasPackages.ShippedWithCoWork().All.Single(p => p.Ref.Id == id);

    [Fact]
    public void ShippedWithCoWork_IsDiagramAndPlan()
    {
        Assert.Equal(["diagram", "plan"], CanvasPackages.ShippedWithCoWork().All.Select(p => p.Ref.Id));
    }

    [Fact]
    public void ShippedWithCoWork_PlanIsVersionOneAndShipsWithCoWork()
    {
        var plan = Shipped("plan");

        Assert.Equal(("1.0.0", true), (plan.Ref.Version, plan.Ref.ShipsWithCoWork));
    }

    [Fact]
    public void ShippedWithCoWork_DiagramIsTheViewerForMmdFiles()
    {
        var viewer = Assert.Single(Shipped("diagram").Kind.Viewers);

        Assert.Equal(("diagram", ".mmd"), (viewer.Id, Assert.Single(viewer.Extensions)));
    }

    [Fact]
    public void ShippedWithCoWork_DiagramReadsArtifacts()
    {
        Assert.Equal(["artifacts"], Shipped("diagram").Ref.Reading);
    }

    [Fact]
    public void Read_FileTypesWithoutReadingArtifacts_IsRefused()
    {
        var e = Assert.Throws<CanvasManifestException>(() => CanvasManifest.Read(ABoard(""","fileTypes":[".kanban"]"""), AFrameAndItsSchema, shipsWithCoWork: false));

        Assert.Equal(["a package with \"fileTypes\" is handed the artifacts it shows: say \"reads\": [\"artifacts\"]"], e.Problems);
    }

    [Fact]
    public void Read_FileTypesCoWorkShowsItself_AreRefused()
    {
        var e = Assert.Throws<CanvasManifestException>(() => CanvasManifest.Read(ABoard(""","fileTypes":[".md"],"reads":["artifacts"]"""), AFrameAndItsSchema, shipsWithCoWork: false));

        Assert.Equal(["\"fileTypes\": CoWork shows .md files itself"], e.Problems);
    }

    [Fact]
    public void Read_FileTypes_MakeItTheViewerForThoseExtensions()
    {
        var board = CanvasManifest.Read(ABoard(""","fileTypes":[".KANBAN"],"reads":["artifacts"]"""), AFrameAndItsSchema, shipsWithCoWork: false);

        Assert.Equal([".kanban"], Assert.Single(board.Kind.Viewers).Extensions);
    }

    [Fact]
    public void ShippedWithCoWork_PlanIsAFrameKindKeyedByItsName()
    {
        var plan = Shipped("plan").Kind;

        Assert.Equal(("Plan", "frame", "/name", "index.html"), (plan.Label, plan.Drawn, plan.Key, plan.Frame));
    }

    [Fact]
    public void ShippedWithCoWork_PlanStartsWithNoSteps()
    {
        Assert.Equal("""{"steps":[]}""", Shipped("plan").Kind.InitialState!.ToJsonString());
    }

    [Fact]
    public void Read_AStateSchemaInAFile_IsTheFilesSchema()
    {
        var board = CanvasManifest.Read(ABoard(), AFrameAndItsSchema, shipsWithCoWork: false).Kind;

        Assert.Equal(["cards"], board.StateSchema!["required"]!.AsArray().Select(x => (string)x!));
    }

    [Fact]
    public void Read_ADeclaredSizeLimit_IsTheKinds()
    {
        Assert.Equal(4096, CanvasManifest.Read(ABoard(), AFrameAndItsSchema, shipsWithCoWork: false).Kind.MaxStateBytes);
    }

    [Fact]
    public void Read_AnInputSchemaCoWorkCantCheck_IsRefused()
    {
        var bad = ABoard(); bad["input"]!["properties"]!["name"] = JsonNode.Parse("""{"anyOf":[{"type":"string"}]}""");

        var e = Assert.Throws<CanvasManifestException>(() => CanvasManifest.Read(bad, AFrameAndItsSchema, shipsWithCoWork: false));

        Assert.Equal(["\"input\": /properties/name: \"anyOf\" isn't checked by CoWork"], e.Problems);
    }

    [Fact]
    public void Read_AFrameThatIsntInThePackage_IsRefused()
    {
        var e = Assert.Throws<CanvasManifestException>(() => CanvasManifest.Read(ABoard(), new Dictionary<string, byte[]> { ["state.schema.json"] = AFrameAndItsSchema["state.schema.json"] }, shipsWithCoWork: false));

        Assert.Equal(["\"view.frame\" names ./index.html, which isn't in the package"], e.Problems);
    }

    [Fact]
    public void Read_AnInitialStateThatBreaksItsSchema_IsRefused()
    {
        var bad = ABoard(); bad["state"]!["initial"] = new JsonObject();

        var e = Assert.Throws<CanvasManifestException>(() => CanvasManifest.Read(bad, AFrameAndItsSchema, shipsWithCoWork: false));

        Assert.Equal(["\"state.initial\" doesn't match the state schema: the value: needs \"cards\""], e.Problems);
    }

    [Fact]
    public void Read_AFrameKindWithActions_IsRefused()
    {
        var e = Assert.Throws<CanvasManifestException>(() => CanvasManifest.Read(ABoard(""","actions":[{"name":"merge"}]"""), AFrameAndItsSchema, shipsWithCoWork: false));

        Assert.Equal(["a frame kind has no actions: it changes its state instead. A service kind (\"view\": { \"service\": true }) has them"], e.Problems);
    }

    static JsonNode AServiceBoard(string actions) => JsonNode.Parse(ABoard().ToJsonString().Replace("\"view\":{\"frame\":\"./index.html\"}",
        "\"view\":{\"frame\":\"./index.html\",\"service\":true},\"actions\":" + actions))!;

    [Fact]
    public void Read_AServiceKind_TakesItsActions_WithTheirSchemasAndWhichAsk()
    {
        var p = CanvasManifest.Read(AServiceBoard("""[{"name":"archive","description":"Archive the board.","asks":true},{"name":"rename","description":"Rename it.","input":{"type":"object","properties":{"name":{"type":"string"}}}}]"""),
            AFrameAndItsSchema, shipsWithCoWork: false);

        Assert.Equal(("service", "board-service"), (p.Kind.Drawn, p.Kind.Service));
        Assert.Equal([("archive", true, "object"), ("rename", false, "object")], p.Kind.Actions.Select(a => (a.Name, a.Asks, (string?)a.InputSchema["type"])));
    }

    [Fact]
    public void Read_AServiceKindsActionWithoutADescription_IsRefused()
    {
        var e = Assert.Throws<CanvasManifestException>(() => CanvasManifest.Read(AServiceBoard("""[{"name":"archive"}]"""), AFrameAndItsSchema, shipsWithCoWork: false));

        Assert.Equal(["actions[0] (archive): \"description\" says what it does, for agents and for whoever answers its ask"], e.Problems);
    }

    [Fact]
    public void Read_AServiceKindWithTwoActionsOfOneName_IsRefused()
    {
        var e = Assert.Throws<CanvasManifestException>(() => CanvasManifest.Read(AServiceBoard("""[{"name":"archive","description":"a"},{"name":"archive","description":"b"}]"""),
            AFrameAndItsSchema, shipsWithCoWork: false));

        Assert.Equal(["actions[1]: there's another action called archive"], e.Problems);
    }

    [Fact]
    public void Read_NothingAtAll_SaysEverythingThatsMissing()
    {
        var e = Assert.Throws<CanvasManifestException>(() => CanvasManifest.Read(new JsonObject(), new Dictionary<string, byte[]>(), shipsWithCoWork: false));

        Assert.Equal(7, e.Problems.Count);
    }
}
