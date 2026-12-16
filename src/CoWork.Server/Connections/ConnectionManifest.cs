using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CoWork.Server;

/// <summary>Where a package's MCP server is: its name in the package (linear) and its address.</summary>
public sealed record PackageMcpServer(string Name, string Url);

/// <summary>How CoWork connects to the service as the company, by OAuth: its authorize page, its token endpoint, the scopes it asks for and
/// what the authorize page needs besides OAuth's own (Linear's <c>actor=app</c>).</summary>
public sealed record PackageOAuth(string Authorize, string Token, string Scopes, IReadOnlyDictionary<string, string> Extras);

/// <summary>A call to one of the service's own tools, as the company, and where its answer says what CoWork needs (JSON pointers). With
/// <see cref="FromIdToken"/>, the account is the sign-in's own (the OpenID Connect ID token's claims, <c>"from": "idToken"</c>), for a service
/// with no tool that says whom CoWork acts as.</summary>
public sealed record PackageAccountRule(string Tool, string Name, string Id, bool FromIdToken = false);

/// <summary>How the service lists what a connection reaches: the tool, its arguments, where the list is in its answer and, in each item, its id,
/// name and key; and, for a list in pages, where the next page's cursor is and which argument takes it.</summary>
public sealed record PackageListRule(string Tool, JsonObject Arguments, string Items, string Id, string Name, string? Key, string? Next, string? Cursor);

/// <summary>How a call names a resource: in these arguments (of these tools only, when <see cref="Tools"/> is given), as written, or, with a
/// <see cref="Pattern"/>, what its first group catches (LUM from LUM-142); a value the pattern doesn't match is one CoWork can't place.
/// <see cref="Lookup"/>: the argument names something the call can't place by itself (a file, by its id), so CoWork asks the service which
/// resource it's in first (decision 3, 15 December 2026).</summary>
public sealed record PackageNamedRule(IReadOnlyList<string>? Tools, IReadOnlyList<string> Arguments, Regex? Pattern, PackageLookup? Lookup = null);

/// <summary>A lookup: the service's own <see cref="Tool"/> ("server/tool"), called as the company with the value as its <see cref="With"/>
/// argument; <see cref="Read"/> (a JSON pointer) is where its answer says the resource's id. An answer with none there is account-wide (a file
/// outside every shared drive). The answer is kept for the task.</summary>
public sealed record PackageLookup(string Tool, string With, string Read);

/// <summary>How a result's object names a resource: its first field of these that has a value, as written, or what the pattern catches.
/// <see cref="AccountWideWhen"/>: an object with this field and none of <see cref="Fields"/> is in the account-wide resource (a file outside every
/// shared drive has a mimeType and no sharedDriveId).</summary>
public sealed record PackageResultRule(IReadOnlyList<string> Fields, Regex? Pattern, string? AccountWideWhen = null);

/// <summary>A package's one resource kind (Linear's team): its nouns, an example of how an agent names something in one, how the connection's
/// resources are listed, what a name may match (id, key, name, in that order), and how calls and results name one.
/// <see cref="AccountWide"/>, when the package declares it, says what the connection's account-wide resource stands for: everything in the
/// account that names no resource of this kind (Linear's projects and documents).</summary>
public sealed record PackageResource(string Kind, string One, string Many, string? Example, PackageListRule? List, IReadOnlyList<string> MatchedBy,
    IReadOnlyList<PackageNamedRule> Named, IReadOnlyList<PackageResultRule> InResults, Regex? InText, string? AccountWide = null);

/// <summary>Where who asked goes in a call people read: the argument it is added to, and, for a call that changes something rather than making
/// it (it has the <see cref="Editing"/> argument), only when the call sets that argument.</summary>
public sealed record PackageWhoAsked(string Into, string? Editing);

/// <summary>A call to one of the service's tools, its arguments with <c>{id}</c> and <c>{text}</c> standing for the document's id and text.</summary>
public sealed record PackageCall(string Tool, JsonObject Arguments)
{
    public JsonObject With(string id, string? text = null)
    {
        JsonNode? Fill(JsonNode? n) => n switch
        {
            JsonValue v when v.TryGetValue<string>(out var s) => s == "{id}" ? id : s == "{text}" ? text ?? "" : s.Replace("{id}", id).Replace("{text}", text ?? ""),
            JsonObject o => new JsonObject(o.Select(kv => KeyValuePair.Create(kv.Key, Fill(kv.Value)))),
            JsonArray a => new JsonArray(a.Select(Fill).ToArray()),
            _ => n?.DeepClone(),
        };
        return (JsonObject)Fill(Arguments)!;
    }
}

/// <summary>How a package's kind opens one kind of document by its id (writing together): an issue, a page. <see cref="Pattern"/> matches its
/// id and gives, as its first group, how it names its resource (a team's key); <see cref="Read"/> is the tool that reads it and the pointers to
/// its title, text, revision, address and fields; <see cref="Write"/> saves its text (none: read only here); <see cref="Note"/> leaves a note
/// people in the service read (a comment naming who edited it).</summary>
public sealed record PackageDocumentRule(string Kind, string Noun, string? Example, Regex? Pattern, PackageCall Read, string Title, string Text, string? Revision,
    string? Url, IReadOnlyList<(string Label, string Pointer)> Fields, PackageCall? Write, PackageCall? Note);

/// <summary>What a call would do and what it did, for asks and the thread's rows: the first pair whose arguments the call has.</summary>
public sealed record PackageWords(IReadOnlyList<(string Now, string Past)> Choices);

/// <summary>One tool a service package declares, which its connection service carries out: its name, what it's for (for agents), the JSON
/// schema of its arguments, how a call names its resource (an argument, <see cref="Resource"/>, a JSON pointer like /book; or the service says,
/// <see cref="PlacedByService"/>; or neither: it names none), whether it writes, and whether it <see cref="Asks"/> whoever answers for the agent
/// every task, even where the project may write.</summary>
public sealed record PackageTool(string Name, string Description, JsonObject Input, string? Resource, bool PlacedByService, bool Writes, bool Asks);

/// <summary>
/// A connection package (Connections; ideas/connection-packages): one connection kind, declared in <c>connection.json</c>. Everything in it is
/// data CoWork's own code reads (<see cref="PackageRules"/>, <see cref="PackageKind"/>); no package code runs on the server. A package over a
/// hosted MCP server has <see cref="OAuth"/>, <see cref="Mcp"/> and <see cref="Account"/>; a <see cref="Service"/> package has none of them and
/// declares its <see cref="Tools"/>, which its connection service carries out (<see cref="ServiceKind"/>).
/// </summary>
public sealed record ConnectionPackage(string Id, string Version, string Title, string? Publisher, string? Summary, string Says, string SetupNote,
    string Connected, PackageOAuth? OAuth, IReadOnlyList<PackageMcpServer> Mcp, PackageAccountRule? Account, PackageResource Resource,
    bool UnknownWrites, IReadOnlyDictionary<string, PackageWhoAsked> WhoAsked, IReadOnlyDictionary<string, PackageWords> Words, string? Icon,
    bool ShipsWithCoWork, bool Service = false, IReadOnlyList<PackageTool>? Tools = null, IReadOnlyDictionary<string, PackageDocumentRule>? Documents = null)
{
    /// <summary>How people see a service package's connection service: its id and "-service" (ledger-service).</summary>
    public string ServiceName => $"{Id}-service";

    /// <summary>Its icon as a data address, for an image or a mask (never run as a document), or null.</summary>
    public string? IconData => Icon is null ? null : "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(Icon));

    /// <summary>The package with every address it declares moved to <paramref name="origin"/> (scheme, host and port), keeping each path: how
    /// a check points a package at a stand-in for its service.</summary>
    public ConnectionPackage At(string origin)
    {
        var o = new Uri(origin.TrimEnd('/') + "/");
        string Move(string url) { var u = new Uri(url); return new Uri(o, u.PathAndQuery.TrimStart('/')).ToString(); }
        return this with
        {
            OAuth = OAuth is null ? null : OAuth with { Authorize = Move(OAuth.Authorize), Token = Move(OAuth.Token) },
            Mcp = Mcp.Select(m => m with { Url = Move(m.Url) }).ToList(),
        };
    }
}

/// <summary>Why a connection.json can't be used: each problem, in words its author can act on.</summary>
public sealed class ConnectionManifestException(string package, IReadOnlyList<string> problems)
    : Exception($"The connection package {package} can't be used: {string.Join("; ", problems)}.")
{
    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>
/// Reads and checks a connection package's <c>connection.json</c> (ideas/connection-packages/README.md, "A connection package"). Every field is
/// checked when it is read, so a kind CoWork has is a kind whose rules it can apply. The format's version is
/// <c>engines.cowork-connections</c>; this server reads <c>^1</c>.
/// </summary>
public static class ConnectionManifest
{
    public const int Format = 1;
    public const int MostIconBytes = 16 * 1024;
    public static readonly TimeSpan PatternTimeout = TimeSpan.FromMilliseconds(100);
    static readonly string[] Matchable = ["id", "key", "name"];

    public static ConnectionPackage Read(JsonNode? manifest, IReadOnlyDictionary<string, byte[]> files, bool shipsWithCoWork)
    {
        var problems = new List<string>();
        var m = manifest as JsonObject;
        if (m is null) problems.Add("connection.json is a JSON object");
        static string? S(JsonNode? o, string key) => o?[key] is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0 ? s.Trim() : null;
        string? Str(string key) => S(m, key);
        Regex? Pattern(string? text, string where)
        {
            if (text is null) return null;
            try
            {
                var r = new Regex(text, RegexOptions.CultureInvariant, PatternTimeout);
                if (r.GetGroupNumbers().Length < 2) problems.Add($"{where} has a group, (…), that catches the resource's name");
                return r;
            }
            catch (ArgumentException) { problems.Add($"{where} is a regular expression"); return null; }
        }
        static IReadOnlyList<string> Strings(JsonNode? n) =>
            n is JsonArray a ? a.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "").Where(s => s.Length > 0).ToList() : [];
        bool Pointer(string? p) => p is not null && (p.Length == 0 || p.StartsWith('/'));
        bool IsUrl(string? u) => Uri.TryCreate(u, UriKind.Absolute, out var x) && x.Scheme is "https" or "http";

        var id = Str("id");
        if (id is null || !Regex.IsMatch(id, "^[a-z][a-z0-9-]{1,39}$")) problems.Add("\"id\" is a short name in lower case, like linear");
        var version = Str("version") ?? "";
        if (!Regex.IsMatch(version, @"^\d+\.\d+\.\d+$")) problems.Add("\"version\" is like 1.0.0");
        var engine = S(m?["engines"], "cowork-connections");
        if (engine is null || !Regex.IsMatch(engine, $@"^\^?{Format}(\.\d+){{0,2}}$")) problems.Add($"\"engines\" says {{ \"cowork-connections\": \"^{Format}\" }}: this server reads version {Format} of the format");
        var title = Str("title");
        if (title is null) problems.Add("\"title\" names the service for people, like Linear");
        else if (title.Length > 40) problems.Add("\"title\" is at most 40 characters");
        var summary = Str("summary");
        if (summary is { Length: > 120 }) problems.Add("\"summary\" is one line for people, at most 120 characters");
        var publisher = Str("publisher");
        if (publisher is { Length: > 60 }) problems.Add("\"publisher\" is at most 60 characters");
        // a package with its own connection service: no OAuth, MCP server or account tool; it declares its tools, and its service says the rest
        var service = m?["service"] is JsonValue sv && sv.TryGetValue<bool>(out var isService) && isService;

        // connect: as the company
        var connect = m?["connect"] as JsonObject;
        var oauth = connect?["oauth"] as JsonObject;
        PackageOAuth? auth = null;
        if (service) { if (oauth is not null) problems.Add("a package with \"service\": true has no \"connect.oauth\": its service keeps its own credential"); }
        else if (oauth is null) problems.Add("\"connect.oauth\" says how CoWork connects as the company: its \"authorize\" page, \"token\" endpoint and \"scopes\"");
        else
        {
            var (a, t) = (S(oauth, "authorize"), S(oauth, "token"));
            if (!IsUrl(a)) problems.Add("\"connect.oauth.authorize\" is the service's authorize page, an https address");
            if (!IsUrl(t)) problems.Add("\"connect.oauth.token\" is the service's token endpoint, an https address");
            var extras = new Dictionary<string, string>(StringComparer.Ordinal);
            if (oauth["extras"] is JsonObject ex)
                foreach (var (k, v) in ex)
                    if (v is JsonValue jv && jv.TryGetValue<string>(out var s)) extras[k] = s;
                    else problems.Add($"\"connect.oauth.extras.{k}\" is a string");
            auth = new PackageOAuth(a ?? "", t ?? "", S(oauth, "scopes") ?? "", extras);
        }
        var says = S(connect, "says") ?? (service ? $"Through {id}-service, which holds its own credential" : "Connects as the company; agents act through it as CoWork");
        var setupNote = S(connect, "setupNote") ?? (service ? $"{id}-service holds its own credential, so there's nothing to enter here."
            : $"Make an OAuth application in {title} first, with {{callback}} as its callback URL. Then enter its client ID and secret here.");
        var connected = S(connect, "connected") ?? (service ? $"Through {id}-service · {{account}}" : "{account} · acts as CoWork");

        // its MCP servers
        var mcp = new List<PackageMcpServer>();
        if (service) { if (m?["mcp"] is not null) problems.Add("a package with \"service\": true has no \"mcp\": its service carries out its tools"); }
        else if (m?["mcp"] is not JsonArray servers || servers.Count == 0) problems.Add("\"mcp\" lists the service's hosted MCP servers: [{ \"name\", \"url\" }]");
        else
            foreach (var s in servers)
            {
                var (name, url) = (S(s, "name"), S(s, "url"));
                if (name is null || !Regex.IsMatch(name, "^[a-z][a-z0-9-]{0,39}$") || !IsUrl(url)) { problems.Add("each of \"mcp\" has a \"name\" in lower case and a \"url\""); continue; }
                mcp.Add(new PackageMcpServer(name, url!));
            }
        if (mcp.Select(s => s.Name).Distinct().Count() != mcp.Count) problems.Add("each of \"mcp\" has a name of its own");
        // a tool CoWork calls itself, on one of the servers: "server/tool", or a plain name on the first
        bool OnAServer(string? reference) => reference is { Length: > 0 } r && (r.IndexOf('/') is var slash && (slash < 0 || (slash > 0 && mcp.Any(s => s.Name == r[..slash]) && slash < r.Length - 1)));

        // the account
        var account = m?["account"] as JsonObject;
        var fromIdToken = S(account, "from") == "idToken";
        var accountRule = new PackageAccountRule(S(account, "tool") ?? "", S(account, "name") ?? "", S(account, "id") ?? "", fromIdToken);
        if (!service && fromIdToken && !(auth?.Scopes.Split(' ', ',').Contains("openid") ?? false))
            problems.Add("\"account\" comes from the sign-in (\"from\": \"idToken\"), so \"connect.oauth.scopes\" asks for openid");
        if (!service && !fromIdToken && account is not null && accountRule.Tool.Length > 0 && !OnAServer(accountRule.Tool))
            problems.Add($"\"account.tool\" is a tool on one of \"mcp\": \"server/tool\", or a plain name on the first");
        if (!service && (account is null || (!fromIdToken && accountRule.Tool.Length == 0) || !Pointer(accountRule.Name) || !Pointer(accountRule.Id)))
            problems.Add("\"account\" names the tool that says which account CoWork acts in, and where its answer has the account's \"name\" and \"id\" (JSON pointers, like /name)");

        // its resource
        PackageResource? resource = null;
        var resources = (m?["resources"] as JsonObject)?.Where(p => p.Key != "accountWide").ToList() ?? [];
        if (resources.Count != 1 || resources[0].Value is not JsonObject r) problems.Add("\"resources\" declares one kind of resource, like \"team\"");
        else
        {
            var kind = resources[0].Key;
            var (one, many) = (S(r, "one") ?? kind, S(r, "many") ?? kind + "s");
            var list = r["list"] as JsonObject;
            var listRule = new PackageListRule(S(list, "tool") ?? "", list?["arguments"] as JsonObject is { } la ? (JsonObject)la.DeepClone() : new JsonObject(),
                S(list, "items") ?? "", S(list, "id") ?? "", S(list, "name") ?? "", S(list, "key"), S(list, "next"), S(list, "cursor"));
            if (!service && (list is null || listRule.Tool.Length == 0 || !Pointer(listRule.Items) || !Pointer(listRule.Id) || !Pointer(listRule.Name)))
                problems.Add($"\"resources.{kind}.list\" names the tool that lists them, and where its answer has the list (\"items\") and each one's \"id\" and \"name\" (JSON pointers)");
            if (!service && list is not null && listRule.Tool.Length > 0 && !OnAServer(listRule.Tool))
                problems.Add($"\"resources.{kind}.list.tool\" is a tool on one of \"mcp\": \"server/tool\", or a plain name on the first");
            if ((listRule.Next is null) != (listRule.Cursor is null)) problems.Add($"\"resources.{kind}.list\" has both \"next\" (where the next page's cursor is) and \"cursor\" (the argument that takes it), or neither");
            var matchedBy = Strings(r["matchedBy"]);
            if (matchedBy.Count == 0) matchedBy = Matchable;
            if (matchedBy.Any(b => !Matchable.Contains(b))) problems.Add($"\"resources.{kind}.matchedBy\" lists id, key or name");
            var named = new List<PackageNamedRule>();
            foreach (var (n, i) in (r["named"] as JsonArray ?? []).Select((n, i) => (n, i)))
            {
                var args = Strings(n?["arguments"]);
                if (args.Count == 0) { problems.Add($"\"resources.{kind}.named[{i}]\" lists the \"arguments\" that name a {one}"); continue; }
                var only = n?["tools"] is null ? null : Strings(n["tools"]);
                PackageLookup? lookup = null;
                if (n?["lookup"] is { } l)
                {
                    lookup = new PackageLookup(S(l, "tool") ?? "", S(l, "with") ?? "", S(l, "read") ?? "");
                    if (service || !OnAServer(lookup.Tool) || lookup.With.Length == 0 || !Pointer(lookup.Read) || lookup.Read.Length == 0)
                        problems.Add($"\"resources.{kind}.named[{i}].lookup\" names the tool that says which {one} the value is in (\"server/tool\"), the argument it takes the value as (\"with\") and where its answer has the {one}'s id (\"read\", a JSON pointer)");
                    if (S(n, "pattern") is not null) problems.Add($"\"resources.{kind}.named[{i}]\" has a pattern or a lookup, not both");
                }
                named.Add(new PackageNamedRule(only, args, Pattern(S(n, "pattern"), $"\"resources.{kind}.named[{i}].pattern\""), lookup));
            }
            var inResults = new List<PackageResultRule>();
            foreach (var (n, i) in (r["inResults"] as JsonArray ?? []).Select((n, i) => (n, i)))
            {
                var fields = Strings(n?["fields"]);
                if (fields.Count == 0) { problems.Add($"\"resources.{kind}.inResults[{i}]\" lists the \"fields\" that name a {one}"); continue; }
                inResults.Add(new PackageResultRule(fields, Pattern(S(n, "pattern"), $"\"resources.{kind}.inResults[{i}].pattern\""), S(n, "accountWideWhen")));
            }
            var accountWide = m?["resources"]?["accountWide"];
            if (accountWide is not null && S(accountWide, "says") is null) problems.Add("\"resources.accountWide.says\" says what the account-wide resource stands for: what names no " + one);
            resource = new PackageResource(kind, one, many, S(r, "example"), service ? null : listRule, matchedBy, named, inResults, Pattern(S(r, "inText"), $"\"resources.{kind}.inText\""),
                S(accountWide, "says"));
        }

        // writes, who asked, words
        var writes = m?["writes"] as JsonObject;
        if (writes is not null && S(writes, "from") is { } from && from != "readOnlyHint") problems.Add("\"writes.from\" is readOnlyHint, what the tool's own server says");
        var unknown = S(writes, "unknown") ?? "write";
        if (unknown is not ("write" or "read")) problems.Add("\"writes.unknown\" is write or read: what a tool that says nothing does");
        var whoAsked = new Dictionary<string, PackageWhoAsked>(StringComparer.Ordinal);
        foreach (var (tool, w) in m?["whoAsked"] as JsonObject ?? [])
        {
            var into = w is JsonValue ? S(new JsonObject { ["v"] = w.DeepClone() }, "v") : S(w, "into");
            var editing = w is JsonObject ? S(w, "editing") : null;
            if (!Pointer(into) || into!.Length < 2 || into.IndexOf('/', 1) > 0 || (editing is not null && (!Pointer(editing) || editing.IndexOf('/', 1) > 0)))
            { problems.Add($"\"whoAsked.{tool}\" says which argument who asked goes into: \"/body\", or {{ \"into\": \"/description\", \"editing\": \"/id\" }}"); continue; }
            whoAsked[tool] = new PackageWhoAsked(into[1..], editing?[1..]);
        }
        var words = new Dictionary<string, PackageWords>(StringComparer.Ordinal);
        foreach (var (tool, w) in m?["words"] as JsonObject ?? [])
        {
            static (string, string)? Pair(JsonNode? p) => p is JsonArray { Count: 2 } a && a[0] is JsonValue x && x.TryGetValue<string>(out var now) && a[1] is JsonValue y && y.TryGetValue<string>(out var past) ? (now, past) : null;
            var choices = Pair(w) is { } single ? [single] : (w as JsonArray ?? []).Select(Pair).ToList();
            if (choices.Count == 0 || choices.Any(c => c is null)) { problems.Add($"\"words.{tool}\" is [\"what it would do\", \"what it did\"], or a list of them"); continue; }
            words[tool] = new PackageWords(choices.Select(c => c!.Value).ToList());
        }

        // a service package's tools: each says how a call names its resource, whether it writes, where who asked goes and its words
        var tools = new List<PackageTool>();
        if (!service && m?["tools"] is not null) problems.Add("only a package with \"service\": true declares \"tools\": a hosted MCP server lists its own");
        if (service && (m?["tools"] is not JsonArray declared || declared.Count == 0)) problems.Add("\"tools\" lists what its service carries out: [{ \"name\", \"description\", \"input\", \"resource\", \"writes\" }]");
        foreach (var (n, i) in (service ? m?["tools"] as JsonArray ?? [] : []).Select((n, i) => (n, i)))
        {
            var name = S(n, "name");
            var at = $"\"tools[{i}]\"";
            if (name is null || !Regex.IsMatch(name, "^[a-z][a-z0-9_]{0,63}$")) { problems.Add($"{at} has a \"name\" in lower case, like find_invoices"); continue; }
            at = $"\"tools.{name}\"";
            if (tools.Any(x => x.Name == name)) { problems.Add($"{at} is declared twice"); continue; }
            var description = S(n, "description");
            if (description is null) problems.Add($"{at} has a \"description\": what it does, for agents");
            var input = n?["input"] as JsonObject;
            if (input is null) problems.Add($"{at} has an \"input\": the JSON schema of its arguments");
            else if (input.ContainsKey("$ref")) problems.Add($"{at}.input is the schema itself: a schema in another file isn't supported yet");
            string? pointer = null; var placed = false;
            switch (n?["resource"])
            {
                case null: break;
                case JsonValue v when v.TryGetValue<string>(out var ptr) && Pointer(ptr) && ptr.Length > 1 && ptr.IndexOf('/', 1) < 0: pointer = ptr[1..]; break;
                case JsonObject o when S(o, "lookup") == "service": placed = true; break;
                default: problems.Add($"{at}.resource is the argument that names its {resource?.One ?? "resource"} (\"/book\"), or {{ \"lookup\": \"service\" }}"); break;
            }
            if (n?["writes"] is not JsonValue wv || !wv.TryGetValue<bool>(out var writesTool)) { problems.Add($"{at}.writes is true or false"); writesTool = true; }
            var asks = n?["asks"] is JsonValue av && av.TryGetValue<bool>(out var a) && a;
            if (asks && !writesTool) problems.Add($"{at} asks, so it writes: say \"writes\": true");
            if (n?["whoAsked"] is { } wa)
            {
                var into = S(new JsonObject { ["v"] = wa.DeepClone() }, "v");
                if (!Pointer(into) || into!.Length < 2 || into.IndexOf('/', 1) > 0) problems.Add($"{at}.whoAsked is the argument who asked goes into, like \"/reason\"");
                else whoAsked[name] = new PackageWhoAsked(into[1..], null);
            }
            if (n?["words"] is { } tw)
            {
                static (string, string)? Pair(JsonNode? p) => p is JsonArray { Count: 2 } a && a[0] is JsonValue x && x.TryGetValue<string>(out var now) && a[1] is JsonValue y && y.TryGetValue<string>(out var past) ? (now, past) : null;
                var choices = Pair(tw) is { } single ? [single] : (tw as JsonArray ?? []).Select(Pair).ToList();
                if (choices.Count == 0 || choices.Any(c => c is null)) problems.Add($"{at}.words is [\"what it would do\", \"what it did\"], or a list of them");
                else words[name] = new PackageWords(choices.Select(c => c!.Value).ToList());
            }
            tools.Add(new PackageTool(name, description ?? "", (JsonObject?)input?.DeepClone() ?? new JsonObject(), pointer, placed, writesTool, asks));
        }

        // documents it opens by their id (writing together): an issue's description, a page read only here
        var documents = new Dictionary<string, PackageDocumentRule>(StringComparer.Ordinal);
        foreach (var (kind, d) in m?["documents"] as JsonObject ?? [])
        {
            var at = $"\"documents.{kind}\"";
            if (!Regex.IsMatch(kind, "^[a-z][a-z0-9-]{0,31}$")) { problems.Add($"{at}: a document kind is named in lower case, like issue"); continue; }
            PackageCall? Call(string field)
            {
                if (d?[field] is not JsonObject c) return null;
                if (S(c, "tool") is not { } tool) { problems.Add($"{at}.{field} names the tool it calls"); return null; }
                return new PackageCall(tool, (c["arguments"] as JsonObject)?.DeepClone().AsObject() ?? new JsonObject());
            }
            var read = Call("read");
            if (read is null) { problems.Add($"{at}.read is the tool that reads one by its id: {{ \"tool\": \"get_issue\", \"arguments\": {{ \"id\": \"{{id}}\" }}, \"text\": \"/description\" }}"); continue; }
            var rd = (JsonObject)d!["read"]!;
            var text = S(rd, "text"); var titleAt = S(rd, "title") ?? "/title";
            if (!Pointer(text)) { problems.Add($"{at}.read.text is the pointer to its text in what the tool answers, like \"/description\""); continue; }
            Regex? pattern = null;
            if (S(d, "pattern") is { } p) try { pattern = new Regex(p, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)); } catch (ArgumentException) { problems.Add($"{at}.pattern isn't a regular expression"); }
            var fields = (rd["fields"] as JsonObject ?? []).Select(kv => (kv.Key, (string?)kv.Value ?? "")).Where(f => Pointer(f.Item2)).ToList();
            documents[kind] = new PackageDocumentRule(kind, S(d, "noun") ?? kind, S(d, "example"), pattern, read, titleAt, text!, S(rd, "revision"), S(rd, "url"), fields, Call("write"), Call("note"));
        }

        string? icon = null;
        if (files.TryGetValue("icon.svg", out var svg))
        {
            if (svg.Length > MostIconBytes) problems.Add($"icon.svg is at most {MostIconBytes / 1024} KB");
            else icon = Encoding.UTF8.GetString(svg);
        }

        if (problems.Count > 0) throw new ConnectionManifestException(id ?? "?", problems);
        return new ConnectionPackage(id!, version, title!, publisher, summary, says, setupNote, connected, auth, mcp, service ? null : accountRule, resource!,
            unknown == "write", whoAsked, words, icon, shipsWithCoWork, service, tools, documents);
    }

    /// <summary>Reads connection.json's bytes.</summary>
    public static ConnectionPackage Read(IReadOnlyDictionary<string, byte[]> files, bool shipsWithCoWork)
    {
        if (!files.TryGetValue("connection.json", out var json)) throw new ConnectionManifestException("?", ["there's no connection.json at the package's root"]);
        JsonNode? node;
        try { node = JsonNode.Parse(json); }
        catch (JsonException e) { throw new ConnectionManifestException("?", [$"connection.json isn't JSON ({e.Message})"]); }
        return Read(node, files, shipsWithCoWork);
    }
}
