using System.Runtime.Versioning;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>The key that signs artifact addresses is a file in the artifacts folder. Whoever reads it can sign an address for any artifact
/// version, so only the server's own user may read it: from the moment it is written, and a key an older build left open to others is closed on
/// start.</summary>
[UnsupportedOSPlatform("windows")]
public class ArtifactSigningKeyTests
{
    const UnixFileMode OwnerReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    const UnixFileMode ReadableByEveryone = OwnerReadWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    static string AFreshArtifactsFolder() => Path.Combine(Path.GetTempPath(), $"cowork-artifacts-{Guid.NewGuid():N}");
    static string SigningKeyIn(string artifacts) => Path.Combine(artifacts, ".key");

    /// <summary>A server that ran and stopped, leaving its database and folders for the next start.</summary>
    static TestApp AServerThatStopped() { var app = new TestApp(); app.Stop(); return app; }

    /// <summary>The signing key as a build before this fix left it: written with the default file mode, readable by every user on the machine.</summary>
    static byte[] AnOlderBuildsSigningKeyIn(string artifacts)
    {
        var key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        Directory.CreateDirectory(artifacts);
        File.WriteAllBytes(SigningKeyIn(artifacts), key);
        File.SetUnixFileMode(SigningKeyIn(artifacts), ReadableByEveryone);
        return key;
    }

    [UnixFact]
    public void SigningKey_WrittenInAFreshArtifactsFolder_IsReadableAndWritableByTheServersUserOnly()
    {
        var artifacts = AFreshArtifactsFolder();
        try
        {
            _ = new ArtifactSigner(new ArtifactStore(new ArtifactOptions(artifacts, null, null)));

            Assert.Equal(OwnerReadWrite, File.GetUnixFileMode(SigningKeyIn(artifacts)));
        }
        finally { Directory.Delete(artifacts, recursive: true); }
    }

    [UnixFact]
    public void Start_WithASigningKeyAnOlderBuildLeftReadableByOthers_MakesItReadableByTheServersUserOnly()
    {
        using var before = AServerThatStopped();
        AnOlderBuildsSigningKeyIn(before.ArtifactsDir);

        using var again = new TestApp(existingDb: before.DbPath, keyRing: before.KeyRingDir);

        Assert.Equal(OwnerReadWrite, File.GetUnixFileMode(SigningKeyIn(again.ArtifactsDir)));
    }

    [UnixFact]
    public void Start_WithASigningKeyAnOlderBuildLeftReadableByOthers_KeepsTheKey()
    {
        using var before = AServerThatStopped();
        var key = AnOlderBuildsSigningKeyIn(before.ArtifactsDir);

        using var again = new TestApp(existingDb: before.DbPath, keyRing: before.KeyRingDir);

        Assert.Equal(key, File.ReadAllBytes(SigningKeyIn(again.ArtifactsDir)));
    }
}
