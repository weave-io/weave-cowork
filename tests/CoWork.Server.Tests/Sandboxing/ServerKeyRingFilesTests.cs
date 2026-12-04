using System.Runtime.Versioning;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>The key ring that encrypts the server's secrets (the model provider's key) and signs the sign-in cookie is files under the data
/// folder. Only the server's own user may open them: the folder is created that way, and a folder or key file left open to others (made by hand,
/// a volume, an older build) is closed when the server starts.</summary>
[UnsupportedOSPlatform("windows")]
public class ServerKeyRingFilesTests
{
    const UnixFileMode OwnerOnlyFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    const UnixFileMode OwnerReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    const UnixFileMode OpenFolder = OwnerOnlyFolder | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
    const UnixFileMode ReadableByEveryone = OwnerReadWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    static string AKeyRingFolderOpenToEveryone()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cowork-keys-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        File.SetUnixFileMode(path, OpenFolder);
        return path;
    }

    /// <summary>A server that encrypted something (so its key ring holds a key) and stopped, its key's file then left readable by everyone.</summary>
    static (TestApp Before, string KeyFile) AStoppedServerWithAKeyReadableByEveryone()
    {
        var app = new TestApp();
        app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("a test").Protect("something");
        app.Stop();
        var key = Directory.GetFiles(app.KeyRingDir, "*.xml").Single();
        File.SetUnixFileMode(key, ReadableByEveryone);
        return (app, key);
    }

    [UnixFact]
    public void Start_OnAFreshDataFolder_CreatesTheKeyRingFolderForTheServersUserOnly()
    {
        using var app = new TestApp();

        Assert.Equal(OwnerOnlyFolder, File.GetUnixFileMode(app.KeyRingDir));
    }

    [UnixFact]
    public void Start_WithAKeyRingFolderOpenToOthers_MakesItTheServersUserOnly()
    {
        var keyRing = AKeyRingFolderOpenToEveryone();

        using var app = new TestApp(keyRing: keyRing);

        Assert.Equal(OwnerOnlyFolder, File.GetUnixFileMode(keyRing));
    }

    [UnixFact]
    public void Start_WithAKeyFileReadableByOthers_MakesItReadableByTheServersUserOnly()
    {
        var (before, key) = AStoppedServerWithAKeyReadableByEveryone();
        using var _ = before;

        using var again = new TestApp(existingDb: before.DbPath, keyRing: before.KeyRingDir);

        Assert.Equal(OwnerReadWrite, File.GetUnixFileMode(key));
    }
}
