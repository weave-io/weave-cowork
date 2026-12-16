using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;

namespace CoWork.Server.Tests;

/// <summary>Canvas packages as an admin uploads them: a .zip of a canvas.json and its files. <see cref="ABoard"/> is Lumen Labs' Board, a
/// frame kind of cards in columns; the others change one thing about it.</summary>
public static class CanvasPackageZip
{
    public const string BoardState = """
        { "type": "object", "required": ["columns", "cards"], "additionalProperties": false,
          "properties": {
            "columns": { "type": "array", "items": { "type": "object", "required": ["id", "name"], "properties": { "id": { "type": "string" }, "name": { "type": "string" } } } },
            "cards": { "type": "array", "items": { "type": "object", "required": ["id", "text", "column"],
              "properties": { "id": { "type": "string" }, "text": { "type": "string", "maxLength": 200 }, "column": { "type": "string" }, "owner": { "type": "string" } } } } } }
        """;

    public static string BoardManifest(string version = "0.3.0", string id = "board") => $$"""
        {
          "id": "{{id}}", "version": "{{version}}", "engines": { "cowork-canvas": "^1" },
          "title": "Board", "publisher": "Lumen Labs", "summary": "Cards in columns, shared by the thread",
          "description": "Cards in columns. Open one with its name; write its state to add or move cards.",
          "icon": "./icon.svg",
          "input": { "type": "object", "properties": { "name": { "type": "string" } }, "required": ["name"] },
          "key": "/name",
          "state": { "$ref": "./state.schema.json", "maxBytes": 65536, "initial": { "columns": [{ "id": "todo", "name": "To do" }, { "id": "done", "name": "Done" }], "cards": [] } },
          "view": { "frame": "./index.html" },
          "reads": ["artifacts"]
        }
        """;

    public static Dictionary<string, string> BoardFiles(string version = "0.3.0", string id = "board") => new()
    {
        ["canvas.json"] = BoardManifest(version, id),
        ["state.schema.json"] = BoardState,
        ["index.html"] = "<!doctype html><html><head><link rel=\"stylesheet\" href=\"style.css\"></head><body><main id=\"board\"></main></body></html>",
        ["style.css"] = "main { display: flex; }",
        ["icon.svg"] = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"><rect x=\"3\" y=\"3\" width=\"18\" height=\"18\"/></svg>",
    };

    /// <summary>Board 0.3.0 by Lumen Labs, as a .zip.</summary>
    public static byte[] ABoard(string version = "0.3.0") => Zip(BoardFiles(version));

    /// <summary>Board with its files in one folder, board/, as zipping a folder makes it.</summary>
    public static byte[] ABoardInAFolder() => Zip(BoardFiles().ToDictionary(f => "board/" + f.Key, f => f.Value));

    /// <summary>A package whose canvas.json says <paramref name="manifest"/>, with Board's other files.</summary>
    public static byte[] ABoardWhoseManifestIs(string manifest)
    {
        var files = BoardFiles();
        files["canvas.json"] = manifest;
        return Zip(files);
    }

    /// <summary>Board's files under another id (plan, changes …).</summary>
    public static byte[] ABoardCalled(string id) => Zip(BoardFiles(id: id));

    public static byte[] Zip(IReadOnlyDictionary<string, string> files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, text) in files)
            {
                using var s = zip.CreateEntry(path).Open();
                s.Write(Encoding.UTF8.GetBytes(text));
            }
        return ms.ToArray();
    }

    /// <summary>The form an admin's browser sends: the .zip as <c>file</c>.</summary>
    public static MultipartFormDataContent Form(byte[] zip, string name = "board-0.3.0.zip")
    {
        var content = new ByteArrayContent(zip);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        return new MultipartFormDataContent { { content, "file", name } };
    }

    public static Task<HttpResponseMessage> Install(Person who, byte[] zip) => who.Http.PostAsync("/api/canvas-packages", Form(zip));
    public static Task<HttpResponseMessage> Check(Person who, byte[] zip) => who.Http.PostAsync("/api/canvas-packages/check", Form(zip));
    public static Task<HttpResponseMessage> Remove(Person who, string id = "board") => who.Http.DeleteAsync($"/api/canvas-packages/{id}");
}

/// <summary>The example packages in examples/canvas-packages, zipped as an admin would.</summary>
public static class ExamplePackages
{
    public static string Folder(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CoWork.slnx"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("No CoWork.slnx above the tests."), "examples", "canvas-packages", name);
    }

    /// <summary>The package of a canvas service example (examples/canvas-services/{name}/package), zipped as an admin would.</summary>
    public static byte[] ZippedService(string name)
    {
        var root = Path.Combine(Path.GetDirectoryName(Folder(name))!, "..", "canvas-services", name, "package");
        // a package that's built (Notes) may have its build's node_modules here on a dev machine: never part of the package
        return CanvasPackageZip.Zip(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(root, f).Replace('\\', '/').Split('/').Contains("node_modules"))
            .ToDictionary(f => $"{name}/{Path.GetRelativePath(root, f).Replace('\\', '/')}", File.ReadAllText));
    }

    public static byte[] Zipped(string name)
    {
        var root = Folder(name);
        // a package that's built (Notes) may have its build's node_modules here on a dev machine: never part of the package
        return CanvasPackageZip.Zip(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(root, f).Replace('\\', '/').Split('/').Contains("node_modules"))
            .ToDictionary(f => $"{name}/{Path.GetRelativePath(root, f).Replace('\\', '/')}", File.ReadAllText));
    }
}
