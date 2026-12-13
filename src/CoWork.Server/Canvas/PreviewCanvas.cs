using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// The built-in Preview kind (pluggable canvas, slice 4): a dev server running on a loopback port in an agent's workspace, shown beside the
/// thread through the runner's tunnel and the server (<see cref="Previews"/>), on a host of its own. Like Changes, only an agent working in the
/// thread opens it (for its own workspace), it has no state and no versions past the first, and its body is live: an address signed for each
/// person who looks, and what the dev server answers now. The same agent and port in a thread is the same canvas. Reading it gives an agent the
/// address, the status and the page's title; reading the page, clicking and screenshots are actions, which come with slice 5.
/// </summary>
public sealed class PreviewCanvas(Previews previews) : IWorkspaceCanvasKind, ILiveCanvasKind
{
    public const string Id = "preview";
    public const string TargetField = "target";

    public CanvasKindDeclaration Declaration { get; } = new(
        Id, "Preview",
        "A dev server you started in your workspace in this thread (npm run dev, a static server …), shown beside the thread so people can use it " +
        "while you work: it's relayed from your workspace, so it works without any port being open. Start the server first, listening on " +
        "localhost, then open it with its port (and a path, default /). Reading it tells you its address, what the server answered and the page's title.",
        CanvasKindDeclaration.BuiltIn,
        new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["port"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 65535, ["description"] = "The port your dev server listens on, on localhost, like 5173." },
                ["path"] = new JsonObject { ["type"] = "string", ["description"] = "The page to open first, like /checkout (default /)." },
            },
            ["required"] = new JsonArray("port"),
        },
        StateSchema: null, Actions: [], Viewers: [],
        Key: "/" + TargetField,
        Summary: "A dev server in the thread's workspace, relayed through its runner");

    public CanvasCheck CheckInput(JsonNode? input)
    {
        if (input is not JsonObject o || o["port"] is not JsonValue v || !v.TryGetValue<int>(out var port) || port is < 1 or > 65535)
            return CanvasCheck.Refused("Preview opens with the port your dev server listens on, on localhost: { \"port\": 5173 }.");
        if (o["path"] is { } p && (p is not JsonValue pv || !pv.TryGetValue<string>(out var path) || !path.StartsWith('/') || path.StartsWith("//") || path.Length > 400 || path.Any(char.IsControl)))
            return CanvasCheck.Refused("A preview's path starts with /, like /checkout.");
        return CanvasCheck.Fine;
    }

    public CanvasCheck CheckState(JsonNode? state) =>
        state is null ? CanvasCheck.Fine : CanvasCheck.Refused("Preview has no state: it shows your dev server as it is.");

    public Task<CanvasOutcome> Act(CanvasAct act, CancellationToken ct = default) =>
        Task.FromResult(new CanvasOutcome(false, $"Preview has no actions yet, so it can't {act.Action}."));

    public JsonObject Stamp(JsonObject input, long agentId)
    {
        input[IWorkspaceCanvasKind.AgentField] = agentId;
        input[TargetField] = $"{agentId}:{(int)input["port"]!}";
        return input;
    }

    public string TitleFor(JsonNode input, string? branch) => $"localhost:{(int)input["port"]!}";

    public string Read(CanvasReading canvas) => $"\"{canvas.Title}\": a dev server in the workspace, live.";

    public async Task<string> ReadLive(CanvasRow canvas, CancellationToken ct = default)
    {
        if (Previews.TargetOf(canvas) is not { } t) return "This preview has no port.";
        var (status, title, waiting, problem) = await previews.Probe(t);
        var where = $"localhost:{t.Port}{(t.Path == "/" ? "" : t.Path)}";
        if (waiting is not null) return $"{where}: waiting for {waiting}, so it can't be shown now.";
        if (problem is not null) return $"{where}: {problem}";
        return $"{where} answers {status} {(System.Net.HttpStatusCode)status!}{(title is null ? "" : $", page title \"{title}\"")}. People in the thread see it beside the thread.";
    }
}
