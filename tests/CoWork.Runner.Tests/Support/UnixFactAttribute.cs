namespace CoWork.Runner.Tests.Support;

/// <summary>A fact about unix file modes. Windows has none to check, so it is skipped there.</summary>
public sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute() { if (OperatingSystem.IsWindows()) Skip = "Unix file modes don't exist on Windows."; }
}
