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

    [Fact]
    public void ShippedWithCoWork_HasPlan()
    {
        var plan = Assert.Single(CanvasPackages.ShippedWithCoWork().All);

        Assert.Equal(("plan", "1.0.0", true), (plan.Ref.Id, plan.Ref.Version, plan.Ref.ShipsWithCoWork));
    }

    [Fact]
    public void ShippedWithCoWork_PlanIsAFrameKindKeyedByItsName()
    {
        var plan = CanvasPackages.ShippedWithCoWork().All[0].Kind;

        Assert.Equal(("Plan", "frame", "/name", "index.html"), (plan.Label, plan.Drawn, plan.Key, plan.Frame));
    }

    [Fact]
    public void ShippedWithCoWork_PlanStartsWithNoSteps()
    {
        Assert.Equal("""{"steps":[]}""", CanvasPackages.ShippedWithCoWork().All[0].Kind.InitialState!.ToJsonString());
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

        Assert.Equal(["a frame kind has no actions: it changes its state instead"], e.Problems);
    }

    [Fact]
    public void Read_NothingAtAll_SaysEverythingThatsMissing()
    {
        var e = Assert.Throws<CanvasManifestException>(() => CanvasManifest.Read(new JsonObject(), new Dictionary<string, byte[]>(), shipsWithCoWork: false));

        Assert.Equal(7, e.Problems.Count);
    }
}
