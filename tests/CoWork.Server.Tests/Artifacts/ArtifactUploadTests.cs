using System.Net;
using CoWork.Contracts;
using Dapper;
using static CoWork.Server.Tests.Artifacts.ArtifactWorld;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A runner's upload for a cowork_show call: only the runner that was asked, for that request, with safe paths and within the size
/// limit; a refused upload leaves nothing behind.</summary>
public class ArtifactUploadTests
{
    static readonly (string, byte[]) ACsv = ("providers.csv", Utf8("a,b"));

    [Fact]
    public async Task Upload_ByTheRunnerAsked_IsOk()
    {
        await using var t = await ReviewerThread.AlexAsksForATable();
        var (call, collect) = await t.Show(new { path = "data/providers.csv" });

        var r = await t.Upload(collect, "data/providers.csv", "providers.csv", ACsv);
        await call;

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Upload_WithSomeoneElsesToken_IsUnauthorized()
    {
        await using var t = await ReviewerThread.AlexAsksForATable();
        var (call, collect) = await t.Show(new { path = "data/providers.csv" });

        var r = await Upload(t.W.App, t.W.Pool.Token, t.Thread, collect.RequestId, "data/providers.csv", "providers.csv", ACsv);
        await t.Upload(collect, "data/providers.csv", "providers.csv", ACsv); await call;

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Upload_ForARequestNobodyMade_IsNotFound()
    {
        await using var t = await ReviewerThread.AlexAsksForATable();

        var r = await Upload(t.W.App, t.Reviewer.Token, t.Thread, "nope", "data/providers.csv", "providers.csv", ACsv);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Upload_NamingAnUnsafePath_IsRefused()
    {
        await using var t = await ReviewerThread.AlexAsksForATable();
        var (call, collect) = await t.Show(new { path = "x/index.html" });

        var r = await t.Upload(collect, "x/index.html", "index.html", ("index.html", Utf8("hi")), ("../secret", Utf8("no")));
        await call;

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Upload_OverTheSizeLimit_IsRefused()
    {
        await using var t = await ReviewerThread.AlexAsksForATable();
        var (call, collect) = await t.Show(new { path = "big/index.html" });

        var r = await t.Upload(collect, "big/index.html", "index.html", ("index.html", Utf8("hi")), ("video.bin", new byte[ArtifactLimits.MaxBytes]));
        await call;

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Upload_Refused_LeavesNoVersion()
    {
        await using var t = await ReviewerThread.AlexAsksForATable();
        var (unsafeCall, unsafeCollect) = await t.Show(new { path = "x/index.html" });
        await t.Upload(unsafeCollect, "x/index.html", "index.html", ("index.html", Utf8("hi")), ("../secret", Utf8("no"))); await unsafeCall;

        var (bigCall, bigCollect) = await t.Show(new { path = "big/index.html" });
        await t.Upload(bigCollect, "big/index.html", "index.html", ("index.html", Utf8("hi")), ("video.bin", new byte[ArtifactLimits.MaxBytes])); await bigCall;

        Assert.Equal(0, t.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM artifact_versions"));
    }
}
