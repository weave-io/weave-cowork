using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>The canvas registry finds a kind by its id, and the Canvas kinds view lists what a project's threads may open: the built-in kinds,
/// and the kinds of the canvas packages that ship with CoWork, which every project has until packages are enabled per project.</summary>
public class CanvasKindsTests
{
    /// <summary>A kind from a canvas package an admin would install (slice 3), drawn in a frame: no project has it until it's enabled.</summary>
    sealed class APlanFrameKind : ICanvasKind
    {
        public CanvasKindDeclaration Declaration { get; } = new("plan", "Plan", "Steps to tick", "frame", new JsonObject(), new JsonObject(), [], []);
        public CanvasCheck CheckInput(JsonNode? input) => CanvasCheck.Fine;
        public CanvasCheck CheckState(JsonNode? state) => CanvasCheck.Fine;
        public Task<CanvasOutcome> Act(CanvasAct act, CancellationToken ct = default) => Task.FromResult(new CanvasOutcome(false, ""));
        public string Read(CanvasReading canvas) => "";
    }

    static CanvasRegistry ARegistryOf(params ICanvasKind[] kinds) => new(kinds);

    [Fact]
    public void Find_TheArtifactKind_IsTheBuiltInArtifact()
    {
        var registry = ARegistryOf(new ArtifactCanvas());

        Assert.IsType<ArtifactCanvas>(registry.Find("artifact"));
    }

    [Fact]
    public void Find_AKindNobodyDeclared_IsNothing()
    {
        Assert.Null(ARegistryOf(new ArtifactCanvas()).Find("plan"));
    }

    [Fact]
    public void For_AnyProject_LeavesOutAPackageNobodyEnabled()
    {
        var kinds = new CanvasKinds(ARegistryOf(new ArtifactCanvas(), new APlanFrameKind()));

        Assert.Equal(["artifact"], kinds.For(projectId: 7).Select(d => d.Id));
    }

    [Fact]
    public void For_AnyProject_HasThePackagesThatShipWithCoWork()
    {
        var kinds = new CanvasKinds(new CanvasRegistry([new ArtifactCanvas()], CanvasPackages.ShippedWithCoWork()));

        Assert.Equal(["artifact", "plan"], kinds.For(projectId: 7).Select(d => d.Id));
    }

    [Fact]
    public void For_AThreadOutsideAProject_IsTheBuiltInKindsToo()
    {
        var kinds = new CanvasKinds(ARegistryOf(new ArtifactCanvas()));

        Assert.Equal(["artifact"], kinds.For(projectId: null).Select(d => d.Id));
    }

    [Fact]
    public async Task TheServer_KnowsTheArtifactKindAndPlan()
    {
        await using var app = new TestApp();

        Assert.Equal(["artifact", "plan"], app.Services.GetRequiredService<CanvasKinds>().For(null).Select(d => d.Id));
    }

    [Fact]
    public async Task CanvasKindsRoute_ForAProject_GivesPlansSchemas()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var kinds = await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/canvas-kinds?projectId={w.ProjectId}");

        var plan = kinds.EnumerateArray().Single(k => k.GetProperty("id").GetString() == "plan");
        Assert.Equal(("frame", "name", "steps"), (plan.GetProperty("drawn").GetString(), plan.GetProperty("inputSchema").GetProperty("required")[0].GetString(),
            plan.GetProperty("stateSchema").GetProperty("required")[0].GetString()));
    }

    [Fact]
    public async Task CanvasKindsRoute_ForAProjectThePersonIsntIn_IsNotFound()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var lee = await w.App.Join(w.Alex, "lee", "Lee");

        var res = await lee.Http.GetAsync($"/api/canvas-kinds?projectId={w.ProjectId}");

        Assert.Equal(System.Net.HttpStatusCode.NotFound, res.StatusCode);
    }
}
