using CoWork.Contracts;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Artifacts;

/// <summary>What cowork_show picks from a workspace to show as an artifact: a page and its folder, a single file otherwise, never anything
/// outside the workspace.</summary>
public class ArtifactPickTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "cowork-artifact-test-" + Guid.NewGuid().ToString("N"));
    readonly string _ws;
    public ArtifactPickTests() { _ws = Path.Combine(_root, "ws"); Directory.CreateDirectory(_ws); }
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    string Write(string rel, string text = "x")
    {
        var p = Path.Combine(_ws, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
        return p;
    }

    /// <summary>A report page in reports/tax-apis with its style and a chart, and what a page's folder shouldn't bring: a hidden file, a hidden
    /// folder and node_modules. Beside the folder, not in it: reports/other.html.</summary>
    void APageInAFolder()
    {
        Write("reports/tax-apis/index.html", "<title>T</title>");
        Write("reports/tax-apis/style.css"); Write("reports/tax-apis/img/chart.png");
        Write("reports/tax-apis/.env", "SECRET=1"); Write("reports/tax-apis/node_modules/x/index.js"); Write("reports/tax-apis/.cache/a");
        Write("reports/other.html");
    }

    /// <summary>A secret beside the workspace, outside it.</summary>
    string ASecretOutsideTheWorkspace()
    {
        var secret = Path.Combine(_root, "secret.txt");
        File.WriteAllText(secret, "no");
        return secret;
    }

    // ---- a page brings its folder -------------------------------------------------------------------------------------------------------

    [Fact]
    public void Pick_APageInAFolder_IsShownFromItsPathWithItselfAsTheEntry()
    {
        APageInAFolder();

        var (picked, error) = ArtifactFiles.Pick(_ws, "reports/tax-apis/index.html");

        Assert.Null(error);
        Assert.Equal(("reports/tax-apis/index.html", "index.html"), (picked!.Path, picked.Entry));
    }

    [Fact]
    public void Pick_APageInAFolder_BringsTheFolderButNothingHiddenAndNoNodeModules()
    {
        APageInAFolder();

        var (picked, _) = ArtifactFiles.Pick(_ws, "reports/tax-apis/index.html");

        Assert.Equal(new[] { "index.html", "style.css", "img/chart.png" }, picked!.Files.Select(f => f.Rel));
    }

    [Fact]
    public void Pick_APageByItsAbsolutePathInsideTheWorkspace_BringsTheSameFiles()
    {
        APageInAFolder();

        var (picked, _) = ArtifactFiles.Pick(_ws, Path.Combine(_ws, "reports/tax-apis/index.html"));

        Assert.Equal(new[] { "index.html", "style.css", "img/chart.png" }, picked!.Files.Select(f => f.Rel));
    }

    [Fact]
    public void Pick_APageByARoundaboutRelativePath_IsShownFromItsPlainPath()
    {
        APageInAFolder();

        var (picked, _) = ArtifactFiles.Pick(_ws, "./reports/../reports/tax-apis/index.html");

        Assert.Equal("reports/tax-apis/index.html", picked!.Path);
    }

    [Fact]
    public void Pick_APageAtTheTop_BringsOnlyItselfAsItsOwnEntry()
    {
        Write("README.md", "# Read me"); Write("src/tax.ts");

        var (top, _) = ArtifactFiles.Pick(_ws, "README.md");

        Assert.Equal(new[] { "README.md" }, top!.Files.Select(f => f.Rel));
        Assert.Equal("README.md", top.Entry);
    }

    [Fact]
    public void Pick_AFileThatIsNotAPage_IsShownFromItsPathWithItselfAsTheEntry()
    {
        Write("data/providers.csv", "a,b"); Write("data/other.csv");

        var (csv, _) = ArtifactFiles.Pick(_ws, "data/providers.csv");

        Assert.Equal(("data/providers.csv", "providers.csv"), (csv!.Path, csv.Entry));
    }

    [Fact]
    public void Pick_AFileThatIsNotAPage_BringsOnlyItself()
    {
        Write("data/providers.csv", "a,b"); Write("data/other.csv");

        var (csv, _) = ArtifactFiles.Pick(_ws, "data/providers.csv");

        Assert.Equal(new[] { "providers.csv" }, csv!.Files.Select(f => f.Rel));
    }

    // ---- nothing outside the workspace, and nothing missing, hidden or too big ----------------------------------------------------------

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("/etc/hostname")]
    public void Pick_APathOutsideTheWorkspace_IsRefused(string path)
    {
        ASecretOutsideTheWorkspace();

        Assert.Contains("isn't in your workspace", ArtifactFiles.Pick(_ws, path).Error);
    }

    [Fact]
    public void Pick_ALinkThatPointsOutsideTheWorkspace_IsRefused()
    {
        File.CreateSymbolicLink(Path.Combine(_ws, "link.txt"), ASecretOutsideTheWorkspace());

        Assert.Contains("points outside your workspace", ArtifactFiles.Pick(_ws, "link.txt").Error);
    }

    [Fact]
    public void Pick_APageWithALinkBesideItPointingOutside_DoesNotFollowTheLinkOut()
    {
        Write("ok/index.html");
        File.CreateSymbolicLink(Path.Combine(_ws, "ok", "leak.txt"), ASecretOutsideTheWorkspace());

        var (picked, _) = ArtifactFiles.Pick(_ws, "ok/index.html");

        Assert.Equal(new[] { "index.html" }, picked!.Files.Select(f => f.Rel));
    }

    [Fact]
    public void Pick_AFileThatIsNotThere_SaysThereIsNoFile()
    {
        Assert.Contains("There's no file at nope.html", ArtifactFiles.Pick(_ws, "nope.html").Error);
    }

    [Fact]
    public void Pick_AFolder_IsRefused()
    {
        Write("ok/index.html");

        Assert.Contains("is a folder", ArtifactFiles.Pick(_ws, "ok").Error);
    }

    [Fact]
    public void Pick_AHiddenFile_IsRefused()
    {
        Write(".env", "SECRET=1");

        Assert.Contains("is hidden", ArtifactFiles.Pick(_ws, ".env").Error);
    }

    [Fact]
    public void Pick_APageWhoseFolderIsTooBig_SaysHowBigItIsAndTheLimit()
    {
        Write("big/index.html");
        using (var f = File.Create(Path.Combine(_ws, "big", "video.bin"))) f.SetLength(ArtifactLimits.MaxBytes + 1);

        var big = ArtifactFiles.Pick(_ws, "big/index.html").Error;

        Assert.StartsWith("The folder big is 25.0 MB; cowork_show takes at most 25 MB.", big);
    }

    [Fact]
    public void Pick_AFolderTooBigOnAMachineWithADecimalComma_StillSaysTheSizeWithAPoint()
    {
        // the agent reads this answer, whatever language the runner's machine is set to
        Write("big/index.html");
        using (var f = File.Create(Path.Combine(_ws, "big", "video.bin"))) f.SetLength(ArtifactLimits.MaxBytes + 1);
        using var german = MachineCulture.German();

        var big = ArtifactFiles.Pick(_ws, "big/index.html").Error;

        Assert.StartsWith("The folder big is 25.0 MB;", big);
    }

    // ---- an answer the agent can act on --------------------------------------------------------------------------------------------------

    [Fact]
    public void Pick_AFileOutsideTheWorkspace_SaysExactlyWhereToWriteIt()
    {
        // in a person's run an agent wrote its report to /tmp/opencode/… and called cowork_show on it
        var ws = Path.GetFullPath(_ws);

        var answer = ArtifactFiles.Pick(_ws, "/tmp/opencode/tax-report.html").Error;

        Assert.Equal($"/tmp/opencode/tax-report.html isn't in your workspace ({ws}); cowork_show only shows files inside it. " +
            $"Write the file inside your workspace ({ws}), for example {Path.Combine(ws, "reports", "tax-report.html")}, then call cowork_show with that path.", answer);
    }

    [Fact]
    public void Pick_ARelativePathOutsideTheWorkspace_SuggestsTheSameNameUnderReports()
    {
        var ws = Path.GetFullPath(_ws);

        var answer = ArtifactFiles.Pick(_ws, "../secret.txt").Error;

        Assert.EndsWith($"for example {Path.Combine(ws, "reports", "secret.txt")}, then call cowork_show with that path.", answer);
    }

    [Fact]
    public void Pick_TheSuggestedPath_IsAccepted()
    {
        // following the answer works on the next call
        var ws = Path.GetFullPath(_ws);
        Write("reports/tax-report.html", "<title>Tax</title>");

        Assert.Null(ArtifactFiles.Pick(_ws, $"{ws}/reports/tax-report.html").Error);
    }
}
