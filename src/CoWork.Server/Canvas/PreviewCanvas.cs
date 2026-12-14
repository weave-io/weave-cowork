using CoWork.Contracts;
using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// The built-in Preview kind (pluggable canvas, slice 4): a dev server running on a loopback port in an agent's workspace, shown beside the
/// thread through the runner's tunnel and the server (<see cref="Previews"/>), on a host of its own. Like Changes, only an agent working in the
/// thread opens it (for its own workspace), it has no state and no versions past the first, and its body is live: an address signed for each
/// person who looks, and what the dev server answers now. The same agent and port in a thread is the same canvas. Reading it gives an agent the
/// address, the status and the page's title. Its actions (slice 5) are carried out by the agent's runner in a headless browser where the dev
/// server is (<see cref="Previews.Act"/>): read the page, click something on it, take a screenshot. What the page says and the picture go back
/// to the agent only; what's recorded (CanvasActed) is a line about it.
/// </summary>
public sealed class PreviewCanvas(Previews previews, Db db) : IWorkspaceCanvasKind, ILiveCanvasKind
{
    public const string Id = "preview";
    public const string TargetField = "target";

    public CanvasKindDeclaration Declaration { get; } = new(
        Id, "Preview",
        "A dev server you started in your workspace in this thread (npm run dev, a static server …), shown beside the thread so people can use it " +
        "while you work: it's relayed from your workspace, so it works without any port being open. Start the server first, listening on " +
        "localhost, then open it with its port (and a path, default /). Reading it tells you its address, what the server answered and the page's title. " +
        "To see the page as a person does, use its actions with cowork_canvas_act: read (its text, links and buttons), click (a link or button, by its " +
        "words or a CSS selector; then the page as it is after) and screenshot (the page, or one element). They run in a headless browser beside your dev server.",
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
        StateSchema: null,
        Actions:
        [
            new CanvasActionDeclaration("read", "Read the page: its title, address, visible text, and its links and buttons with a selector for each.",
                new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["path"] = PathProp() }, ["additionalProperties"] = false }, Asks: false),
            new CanvasActionDeclaration("click", "Click a link or button on the page, by its words or a CSS selector, then read the page as it is after.",
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["target"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 300, ["description"] = "The words on the link or button (\"Pay $71.40\"), or a CSS selector (#pay)." },
                        ["path"] = PathProp(),
                    },
                    ["required"] = new JsonArray("target"), ["additionalProperties"] = false,
                }, Asks: false),
            new CanvasActionDeclaration("screenshot", "Take a picture of the page (1280 by 800), or of one element on it.",
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["target"] = new JsonObject { ["type"] = "string", ["maxLength"] = 300, ["description"] = "Only this element: its words or a CSS selector (default: the page)." },
                        ["path"] = PathProp(),
                    },
                    ["additionalProperties"] = false,
                }, Asks: false),
        ],
        Viewers: [],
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

    static JsonObject PathProp() => new() { ["type"] = "string", ["pattern"] = "^/", ["maxLength"] = 400, ["description"] = "The page, like /checkout (default: the preview's own)." };

    public async Task<CanvasOutcome> Act(CanvasAct act, CancellationToken ct = default)
    {
        CanvasRow? row;
        using (var c = db.Open()) row = Canvases.Find(c, act.CanvasId);
        if (row is null || Previews.TargetOf(row) is not { } t) return new(false, "This preview has no port.");
        var path = (string?)act.Input?["path"] ?? t.Path;
        if (!path.StartsWith('/') || path.StartsWith("//") || path.Any(char.IsControl)) return new(false, "A path starts with /, like /checkout.");
        var target = ((string?)act.Input?["target"])?.Trim();
        var r = await previews.Act(t, act.Action, path, string.IsNullOrEmpty(target) ? null : target, ct);
        var where = $"localhost:{t.Port}{path}";
        var detail = Reading(r);
        if (!r.Ok) return new(false, r.Problem ?? $"Preview couldn't {act.Action} {where}.", detail);
        var page = $"{Short(r.Url) ?? where}{(string.IsNullOrEmpty(r.Title) ? "" : $", \"{r.Title}\"")}";
        return act.Action switch
        {
            "click" => new(true, $"Clicked \"{target}\" on {where}; the page is {page} now.", detail),
            "screenshot" => new(true, $"Took a picture of {(target is null ? page : $"\"{target}\" on {page}")}.", detail, r.Png),
            _ => new(true, $"Read {page}: {(r.Text ?? "").Length:N0} characters, {(r.Controls?.Length ?? 0) switch { 0 => "no links or buttons", 1 => "1 link or button", var n => $"{n} links and buttons" }}.", detail),
        };
    }

    /// <summary>The address as people read it: localhost:5173/checkout.</summary>
    static string? Short(string? url) => url is null ? null : System.Text.RegularExpressions.Regex.Replace(url, "^https?://", "");

    /// <summary>What the page says, for the agent: its title, address, text, and its links and buttons with their selectors.</summary>
    static string? Reading(PreviewActed r)
    {
        if (r.Url is null && r.Text is null) return null;
        var sb = new System.Text.StringBuilder();
        sb.Append($"page: {Short(r.Url)}{(string.IsNullOrEmpty(r.Title) ? "" : $" \"{r.Title}\"")}\n");
        if (!string.IsNullOrWhiteSpace(r.Text)) sb.Append($"text:\n{r.Text.Trim()}\n");
        if (r.Controls is { Length: > 0 } cs)
        {
            sb.Append("links and buttons:\n");
            foreach (var c in cs) sb.Append($"- {c.Kind} \"{c.Text}\"{(c.Href is null ? "" : $" → {c.Href}")} ({c.Selector})\n");
        }
        return sb.ToString().TrimEnd();
    }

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
