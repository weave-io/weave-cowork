using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>The canvas registry finds a kind by its id, and the Canvas kinds view lists what a project's threads may open: in slice 1, the
/// built-in kinds, the same for every project.</summary>
public class CanvasKindsTests
{
    /// <summary>A kind a canvas package would bring (slice 3), drawn in a frame: it must not show up as a built-in.</summary>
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
    public void For_AnyProject_IsTheBuiltInKinds()
    {
        var kinds = new CanvasKinds(ARegistryOf(new ArtifactCanvas(), new APlanFrameKind()));

        Assert.Equal(["artifact"], kinds.For(projectId: 7).Select(d => d.Id));
    }

    [Fact]
    public void For_AThreadOutsideAProject_IsTheBuiltInKindsToo()
    {
        var kinds = new CanvasKinds(ARegistryOf(new ArtifactCanvas()));

        Assert.Equal(["artifact"], kinds.For(projectId: null).Select(d => d.Id));
    }

    [Fact]
    public async Task TheServer_KnowsTheArtifactKind()
    {
        await using var app = new TestApp();

        Assert.Equal(["artifact"], app.Services.GetRequiredService<CanvasKinds>().For(null).Select(d => d.Id));
    }
}
