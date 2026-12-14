namespace CoWork.Server.Tests.Hosting;

/// <summary>The updater's own token: the server writes it to its data folder at start, readable only by the server's user, and keeps it.</summary>
public class UpdaterTokenTests
{
    const UnixFileMode OwnerReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    [UnixFact]
    public void Start_WithNoUpdaterToken_WritesOneOnlyTheServersUserCanRead()
    {
        using var app = new TestApp();

        Assert.Equal(OwnerReadWrite, File.GetUnixFileMode(app.UpdaterTokenPath));
    }

    [Fact]
    public void Start_WithAnUpdaterToken_KeepsIt()
    {
        using var before = new TestApp();
        var token = File.ReadAllText(before.UpdaterTokenPath);
        before.Stop();

        using var again = new TestApp(existingDb: before.DbPath);

        Assert.Equal(token, File.ReadAllText(again.UpdaterTokenPath));
    }

    [Fact]
    public void Is_TheTokenInTheFile_IsTheUpdater()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cowork-updater-{Guid.NewGuid():N}.token");
        try
        {
            var token = new UpdaterToken(path);

            Assert.True(token.Is(File.ReadAllText(path)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Is_AnyOtherToken_IsNotTheUpdater()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cowork-updater-{Guid.NewGuid():N}.token");
        try
        {
            var token = new UpdaterToken(path);

            Assert.False(token.Is("0123456789abcdef"));
        }
        finally { File.Delete(path); }
    }
}
