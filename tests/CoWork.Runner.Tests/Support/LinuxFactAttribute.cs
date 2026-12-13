namespace CoWork.Runner.Tests.Support;

/// <summary>A fact about Linux process groups (the runner starts each harness with setsid there), skipped elsewhere.</summary>
public sealed class LinuxFactAttribute : FactAttribute
{
    public LinuxFactAttribute() { if (!OperatingSystem.IsLinux()) Skip = "Process groups made with setsid are Linux only."; }
}
