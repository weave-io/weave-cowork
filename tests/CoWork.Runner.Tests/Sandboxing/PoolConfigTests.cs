namespace CoWork.Runner.Tests.Sandboxing;

/// <summary>A pool's memory, as a person writes it when enrolling the pool.</summary>
public class PoolConfigTests
{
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
