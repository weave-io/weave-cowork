using System.Diagnostics;

namespace CoWork.Runner.Tests.Support;

/// <summary>This machine's Chromium, started once before a class's tests use it, so each test's time is the action's and not the machine's. The
/// first start of a browser on a fresh CI runner, with every test class starting at once, took 6 to 15 s on GitHub's hosted runners (0.1 s the
/// next time) and sometimes more than an action's 30 s, which failed whichever test came first. It prints the empty page and exits; this waits
/// for that exit, two minutes at most.</summary>
public sealed class ABrowserStartedOnce : IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        if (PreviewBrowser.Find() is not { } chromium) return;
        var profile = Directory.CreateTempSubdirectory("cowork-preview-warm-");
        var psi = new ProcessStartInfo(chromium) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in new[] { "--headless", "--no-sandbox", "--disable-gpu", "--disable-dev-shm-usage", $"--user-data-dir={profile.FullName}", "--dump-dom", "about:blank" })
            psi.ArgumentList.Add(a);
        using var browser = Process.Start(psi)!;
        _ = browser.StandardError.ReadToEndAsync();
        _ = browser.StandardOutput.ReadToEndAsync();
        using var cap = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try { await browser.WaitForExitAsync(cap.Token); }
        catch (OperationCanceledException) { browser.Kill(entireProcessTree: true); }
        try { profile.Delete(recursive: true); } catch (IOException) { }
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
