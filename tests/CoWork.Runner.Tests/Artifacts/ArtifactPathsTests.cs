namespace CoWork.Runner.Tests.Artifacts;

/// <summary>
/// Whether a path cowork_show is given is in the thread's workspace, on whatever machine the runner is on: '/' on Linux and macOS, '\' and
/// either case on Windows. None of these need symlinks, so they run on every machine.
/// </summary>
public class ArtifactPathsTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "cowork-artifact-paths-" + Guid.NewGuid().ToString("N"));
    readonly string _ws;
    public ArtifactPathsTests() { _ws = Path.Combine(_root, "ws"); Directory.CreateDirectory(_ws); }
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    string AFileAt(params string[] parts)
    {
        var p = Path.Combine(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, "x");
        return p;
    }

    [Fact]
    public void Pick_AFileGivenByItsFullPathWithTheMachinesSeparators_IsPicked()
    {
        var full = AFileAt(_ws, "data", "providers.csv");

        var (picked, error) = ArtifactFiles.Pick(_ws, full);

        Assert.Equal((null, "data/providers.csv"), (error, picked?.Path));
    }

    [Fact]
    public void Pick_AFileInAFolderBesideTheWorkspaceWhoseNameStartsTheSame_IsRefused()
    {
        var beside = AFileAt(_root, "ws-other", "secret.txt");

        var (_, error) = ArtifactFiles.Pick(_ws, beside);

        Assert.Contains("isn't in your workspace", error);
    }

    [Fact]
    public void Pick_AFileOutsideTheWorkspace_SuggestsAPathInTheWorkspaceWithTheMachinesSeparators()
    {
        var (_, error) = ArtifactFiles.Pick(_ws, "../secret.txt");

        Assert.Contains($"for example {Path.Combine(Path.GetFullPath(_ws), "reports", "secret.txt")}, then", error);
    }
}
