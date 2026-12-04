using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Sandboxing;

/// <summary>The pools a machine serves, kept in a private file beside the runner's (it holds each pool's token), and a pool's memory, as a
/// person writes it when enrolling the pool.</summary>
public class PoolConfigTests
{
    const UnixFileMode OwnerReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    static PoolConfig APoolConfig() => new(new RunnerConfig(Path.Combine(Path.GetTempPath(), $"cw-{Guid.NewGuid():N}", "agents.json")));
    static SavedPool Pool01() => new("http://localhost:5880", 1, "pool-01", "pool-token", 4, 2048);

    /// <summary>pools.json as a runner that wrote it with the default file mode left it: readable by every user on the machine.</summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    static PoolConfig AnOlderRunnersPoolsReadableByEveryone()
    {
        var cfg = APoolConfig();
        Directory.CreateDirectory(Path.GetDirectoryName(cfg.Path)!);
        File.WriteAllText(cfg.Path, """[{ "server": "http://localhost:5880", "poolId": 1, "name": "pool-01", "token": "pool-token", "slots": 4, "memoryMb": 2048 }]""");
        File.SetUnixFileMode(cfg.Path, OwnerReadWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        return cfg;
    }

    [UnixFact, System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Add_APool_LeavesTheFileReadableAndWritableByItsOwnerOnly()
    {
        var cfg = APoolConfig();

        cfg.Add(Pool01());

        Assert.Equal(OwnerReadWrite, File.GetUnixFileMode(cfg.Path));
    }

    [UnixFact, System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Add_TheFirstPool_CreatesTheConfigFolderForItsOwnerOnly()
    {
        var cfg = APoolConfig();

        cfg.Add(Pool01());

        Assert.Equal(OwnerReadWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(cfg.Path)!));
    }

    [UnixFact, System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Load_AFileAnOlderRunnerLeftReadableByOthers_MakesItReadableByItsOwnerOnly()
    {
        var cfg = AnOlderRunnersPoolsReadableByEveryone();

        cfg.Load();

        Assert.Equal(OwnerReadWrite, File.GetUnixFileMode(cfg.Path));
    }

    [UnixFact, System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Load_AFileAnOlderRunnerLeftReadableByOthers_KeepsItsPools()
    {
        var cfg = AnOlderRunnersPoolsReadableByEveryone();

        var pools = cfg.Load();

        Assert.Equal("pool-token", Assert.Single(pools).Token);
    }

    [Theory]
    [InlineData("1500M", 1500L)]
    [InlineData("2G", 2048L)]
    [InlineData("2gb", 2048L)]
    [InlineData("512", 512L)]
    public void MemoryMb_ASize_IsReadInMegabytes(string size, long megabytes) => Assert.Equal(megabytes, PoolConfig.MemoryMb(size));

    [Theory]
    [InlineData("lots")]
    [InlineData("-1M")]
    public void MemoryMb_SomethingThatIsNotASize_IsNotRead(string size) => Assert.Null(PoolConfig.MemoryMb(size));
}
