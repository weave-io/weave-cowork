using System.Text;

namespace CoWork.Server;

/// <summary>
/// Package files (docs/architecture/model/contexts/artifacts.c4, origin.packageFiles): a frame kind's page and its own files, served on the
/// artifact origin at short-lived signed addresses (<c>/a/canvas/{package}~{version}~{expires}~{signature}/{path}</c>), with the same page
/// sandbox as an artifact's page (a CSP sandbox allowing scripts, connect-src 'none'; the canvas host frames it with sandbox="allow-scripts").
/// Its page gets the canvas SDK (Canvas/Sdk/cowork-canvas.js) inline at the top of its head, so <c>cowork.connect()</c> is there before the
/// package's own scripts run, and the theme is applied before the first paint.
/// </summary>
public sealed class CanvasFrames(CanvasPackages packages, ArtifactSigner signer, ArtifactOptions opts, Artifacts artifacts)
{
    public static readonly string Sdk = Load("CoWork.Server.CanvasSdk.cowork-canvas.js");
    static readonly byte[] SdkTag = Encoding.UTF8.GetBytes("<script data-cowork=\"canvas-sdk\">\n" + Sdk + "</script>\n");

    static string Load(string name)
    {
        using var s = typeof(CanvasFrames).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"{name} isn't embedded.");
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    public static void Map(WebApplication app) =>
        app.MapGet("/a/canvas/{token}/{**path}", (string token, string? path, HttpContext ctx, CanvasFrames f) => f.Serve(token, path, ctx));

    /// <summary>The signed address of a frame kind's page, or null for a kind that isn't drawn in a frame.</summary>
    public string? Address(CanvasKindDeclaration kind) => Address(kind, signer, opts);

    public static string? Address(CanvasKindDeclaration kind, ArtifactSigner signer, ArtifactOptions opts) =>
        kind.Package is { } p && kind.Frame is { } frame
            ? $"{opts.Origin ?? ""}/a/canvas/{signer.PackageToken(p.Id, p.Version)}/{string.Join('/', frame.Split('/').Select(Uri.EscapeDataString))}"
            : null;

    private IResult Serve(string token, string? path, HttpContext ctx)
    {
        if (opts.Origin is { } origin && !Artifacts.SameHost(ctx.Request, origin)) return Results.NotFound();       // on the artifact origin only, once one is set
        if (signer.VerifyPackage(token) is not { } t) return Results.NotFound();
        var package = packages.Find(t.Package);
        if (package is null || package.Ref.Version != t.Version) return Results.NotFound();
        var file = string.IsNullOrEmpty(path) ? package.Kind.Frame : path;
        if (!ArtifactKinds.SafePath(file) || !package.Files.TryGetValue(file!, out var bytes)) return Results.NotFound();
        var type = ArtifactKinds.ContentType(file!);
        artifacts.Harden(ctx.Response, type);
        if (type.StartsWith("text/html", StringComparison.Ordinal)) return Results.Bytes(WithSdk(bytes), type);
        // the frame has an opaque origin, so its own style sheets and fonts are fetched across origins
        if (type.StartsWith("font/", StringComparison.Ordinal) || type.StartsWith("text/css", StringComparison.Ordinal)) ctx.Response.Headers.AccessControlAllowOrigin = "*";
        return Results.Bytes(bytes, type);
    }

    /// <summary>The page with the SDK right after its opening <c>&lt;head&gt;</c> tag (before anything the package loads), or at its start.</summary>
    public static byte[] WithSdk(byte[] html)
    {
        var text = Encoding.Latin1.GetString(html);
        var head = System.Text.RegularExpressions.Regex.Match(text, @"<head(?=[\s>])[^>]*>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var at = head.Success ? head.Index + head.Length : 0;
        return [.. html.AsSpan(0, at), .. SdkTag, .. html.AsSpan(at)];
    }
}
