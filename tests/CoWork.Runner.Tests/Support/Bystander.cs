using System.Diagnostics;

namespace CoWork.Runner.Tests.Support;

/// <summary>A program of the same user that no harness started (another agent's dev server, the person's own editor): stopping a harness
/// must leave it running.</summary>
public sealed class Bystander : IDisposable
{
    readonly Process _process;
    Bystander(Process process) => _process = process;

    public static Bystander Start()
    {
        var psi = new ProcessStartInfo("python3") { UseShellExecute = false, RedirectStandardInput = true };
        foreach (var a in new[] { "-I", "-c", "import sys; sys.stdin.read()" }) psi.ArgumentList.Add(a);
        return new Bystander(Process.Start(psi)!);
    }

    public bool IsRunning => !_process.HasExited;

    public void Dispose()
    {
        try { _process.Kill(); _process.WaitForExit(); } catch { }
        _process.Dispose();
    }
}
