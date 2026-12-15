using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace CoWork.Server.Tests;

/// <summary>Connection packages as an admin's browser sends them: a .zip with connection.json (and an icon), as a form's file.</summary>
public static class ConnectionPackageZip
{
    /// <summary>Lumen Labs' own tracker, a package over a hosted MCP server at <paramref name="url"/> (a <see cref="FakeLinear"/>, whose tools it
    /// reads as Linear's package does): its resource is a board, listed by list_teams, and its account comes from get_workspace.</summary>
    public static JsonObject ATrackerPackage(string url, string id = "tracker") => new()
    {
        ["id"] = id, ["version"] = "1.0.0", ["engines"] = new JsonObject { ["cowork-connections"] = "^1" }, ["title"] = "Tracker", ["publisher"] = "Lumen Labs IT",
        ["summary"] = "Lumen Labs' own issue tracker",
        ["connect"] = new JsonObject
        {
            ["oauth"] = new JsonObject { ["authorize"] = url + "/oauth/authorize", ["token"] = url + "/oauth/token", ["scopes"] = "read,write", ["extras"] = new JsonObject { ["actor"] = "app" } },
            ["says"] = "Sign in as CoWork's account in the tracker",
        },
        ["mcp"] = new JsonArray(new JsonObject { ["name"] = "tracker", ["url"] = url + "/mcp" }),
        ["account"] = new JsonObject { ["tool"] = "get_workspace", ["name"] = "/name", ["id"] = "/id" },
        ["resources"] = new JsonObject
        {
            ["board"] = new JsonObject
            {
                ["list"] = new JsonObject { ["tool"] = "list_teams", ["items"] = "/teams", ["id"] = "/id", ["name"] = "/name", ["key"] = "/key" },
                ["named"] = new JsonArray(new JsonObject { ["arguments"] = new JsonArray("team") }),
            },
        },
    };

    public static byte[] Zip(JsonObject manifest, string? icon = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"><circle cx=\"12\" cy=\"12\" r=\"9\"/></svg>")
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, string text) { using var s = zip.CreateEntry(path).Open(); s.Write(Encoding.UTF8.GetBytes(text)); }
            Add("connection.json", manifest.ToJsonString());
            if (icon is not null) Add("icon.svg", icon);
        }
        return ms.ToArray();
    }

    static MultipartFormDataContent Form(byte[] zip)
    {
        var file = new ByteArrayContent(zip);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        return new MultipartFormDataContent { { file, "file", "package.zip" } };
    }

    /// <summary><paramref name="who"/> checks what a package declares, before installing it.</summary>
    public static Task<HttpResponseMessage> Check(Person who, byte[] zip) => who.Http.PostAsync("/api/connection-packages/check", Form(zip));

    /// <summary><paramref name="who"/> installs a package.</summary>
    public static Task<HttpResponseMessage> Install(Person who, byte[] zip) => who.Http.PostAsync("/api/connection-packages", Form(zip));

    public static Task<HttpResponseMessage> Remove(Person who, string id) => who.Http.DeleteAsync($"/api/connection-packages/{id}");
}
