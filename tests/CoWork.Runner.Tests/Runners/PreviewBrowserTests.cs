using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using CoWork.Contracts;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Runners;

/// <summary>Preview's actions in the runner: a real headless Chromium against a small shop on loopback, as a sandbox's runner does it (its
/// loopback is the thread's own). Reading gives the page's title, address, text, links and buttons; clicking by words or selector gives the page
/// after; a screenshot is a PNG. The browser has started once before the first test (<see cref="ABrowserStartedOnce"/>).</summary>
public sealed class PreviewBrowserTests : IClassFixture<ABrowserStartedOnce>, IAsyncDisposable
{
    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource _stop = new();
    int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    static readonly TimeSpan SlowPage = TimeSpan.FromSeconds(3);

    const string Checkout = """
        <!doctype html><title>Lumen shop</title>
        <h1>Checkout</h1><p>Total $71.40</p>
        <button id="pay" onclick="document.querySelector('h1').textContent = 'Paid'">Pay $71.40</button>
        <a href="/orders">Your orders</a>
        """;
    const string Account = """<!doctype html><title>Your account</title><a href="/slow-orders">Your orders</a>""";
    const string Orders = "<!doctype html><title>Orders</title><h1>Your orders</h1><p>Order 1042 · $71.40</p>";

    public PreviewBrowserTests() { _listener.Start(); _ = Serve(); }

    async Task Serve()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _listener.AcceptTcpClientAsync(_stop.Token); } catch { return; }
            _ = Task.Run(async () =>
            {
                using (c)
                {
                    var s = c.GetStream(); var head = new StringBuilder(); var b = new byte[1];
                    while (!head.ToString().EndsWith("\r\n\r\n") && await s.ReadAsync(b) == 1) head.Append((char)b[0]);
                    var path = head.ToString().Split(' ').ElementAtOrDefault(1) ?? "/";
                    var body = Encoding.UTF8.GetBytes(path.StartsWith("/orders") || path.StartsWith("/slow-orders") ? Orders : path == "/account" ? Account : path == "/favicon.ico" ? "" : Checkout);
                    await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {(path == "/favicon.ico" ? "404 Not Found" : "200 OK")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
                    await s.FlushAsync();
                    // a dev server that takes its time: the page's address is known (its headers are in) well before the page is
                    if (path.StartsWith("/slow-orders")) await Task.Delay(SlowPage, _stop.Token);
                    await s.WriteAsync(body);
                }
            });
        }
    }

    Task<PreviewActed> Act(string action, string? target = null, string path = "/checkout") =>
        PreviewBrowser.Act(new PreviewAct(7, Port, path, action, target), workspace: null, harnessPid: null, sandbox: true, _ => { });

    [ChromiumFact]
    public async Task Read_GivesThePagesTitleAddressAndText()
    {
        var page = await Act("read");

        Assert.True(page.Ok, page.Problem);
        Assert.Equal(("Lumen shop", $"http://localhost:{Port}/checkout"), (page.Title, page.Url));
        Assert.Contains("Total $71.40", page.Text);
    }

    [ChromiumFact]
    public async Task Read_ListsItsLinksAndButtons_WithASelectorForEach()
    {
        var page = await Act("read");

        Assert.Equal([("button", "Pay $71.40", "#pay"), ("link", "Your orders", "body > a:nth-of-type(1)")], page.Controls!.Select(c => (c.Kind, c.Text, c.Selector)));
    }

    [ChromiumFact]
    public async Task Click_AButtonByItsWords_GivesThePageAfter()
    {
        var page = await Act("click", "Pay $71.40");

        Assert.True(page.Ok, page.Problem);
        Assert.StartsWith("Paid", page.Text);
    }

    [ChromiumFact]
    public async Task Click_ALinkByItsWords_FollowsIt()
    {
        var page = await Act("click", "your orders");

        Assert.Equal(("Orders", $"http://localhost:{Port}/orders"), (page.Title, page.Url));
    }

    [ChromiumFact]
    public async Task Click_ALinkToAPageThatTakesItsTime_GivesThatPageOnceItHasLoaded()
    {
        var page = await Act("click", "your orders", path: "/account");

        Assert.Equal(("Orders", $"http://localhost:{Port}/slow-orders"), (page.Title, page.Url));
    }

    [UnixFact]
    public async Task Click_WhenTheBrowserSaysTheFirstPageStoppedLoadingOnlyAfterTheClick_GivesThePageTheLinkGoesTo()
    {
        using var browser = new BrowserThatSaysItStoppedLoadingLate { LinkTo = $"http://localhost:{Port}/orders" };

        var page = await PreviewBrowser.Act(new PreviewAct(7, Port, "/account", "click", "Your orders"), workspace: null, harnessPid: null, sandbox: true, _ => { },
            findChromium: () => browser.Path);

        Assert.Equal(("Orders", $"http://localhost:{Port}/orders"), (page.Title, page.Url));
    }

    [ChromiumFact]
    public async Task Click_OnSomethingThatIsntThere_SaysSo_WithThePage()
    {
        var page = await Act("click", "Place order");

        Assert.Equal((false, "There's nothing on the page that \"Place order\" names. Its links and buttons are below.", 2), (page.Ok, page.Problem, page.Controls?.Length ?? 0));
    }

    [ChromiumFact]
    public async Task Screenshot_IsAPng()
    {
        var page = await Act("screenshot");

        Assert.StartsWith("iVBORw0KGgo", page.Png);
    }

    [ChromiumFact]
    public async Task Screenshot_OfOneElement_IsSmallerThanThePage()
    {
        var whole = await Act("screenshot");
        var button = await Act("screenshot", "#pay");

        Assert.True(button.Png!.Length < whole.Png!.Length / 4, $"{button.Png.Length} vs {whole.Png.Length}");
    }

    [LinuxFact]
    public async Task OnAPersonsMachineWithoutABrowser_ItSaysWhichMachineNeedsOne()
    {
        // the shop is served by this process, so the workspace is where this process runs: its port passes the check
        var page = await PreviewBrowser.Act(new PreviewAct(7, Port, "/", "read"), Directory.GetCurrentDirectory(), harnessPid: null, sandbox: false, _ => { },
            machine: "alex-laptop", findChromium: () => null);

        Assert.Equal("Preview's actions need Chrome or Chromium on alex-laptop: install one, or set COWORK_CHROMIUM to its path.", page.Problem);
    }

    [UnixFact, UnsupportedOSPlatform("windows")]
    public async Task ABrowserThatDoesntStartInTime_SaysTheBrowserDidntStart_NotThatThePageDidntLoad()
    {
        var neverReady = ABrowserThatNeverSaysItIsListening();

        var page = await PreviewBrowser.Act(new PreviewAct(7, Port, "/", "read"), workspace: null, harnessPid: null, sandbox: true, _ => { },
            findChromium: () => neverReady, timeout: TimeSpan.FromSeconds(1));

        Assert.Equal((false, "The browser didn't start within 1 second, so the page wasn't asked for. Try again: a busy machine starts it slowly the first time."),
            (page.Ok, page.Problem));
    }

    [UnsupportedOSPlatform("windows")]
    static string ABrowserThatNeverSaysItIsListening()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("cowork-preview-browser-").FullName, "chromium");
        File.WriteAllText(path, "#!/bin/sh\nexec sleep 60\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    [Fact]
    public async Task InASandboxWithoutABrowser_ItSaysWhichImageHasOne()
    {
        var page = await PreviewBrowser.Act(new PreviewAct(7, Port, "/", "read"), workspace: null, harnessPid: null, sandbox: true, _ => { }, findChromium: () => null);

        Assert.Equal("This sandbox's image has no browser for Preview's actions: an admin gives the agent the -browser image (deploy/sandbox/build.sh --browser).", page.Problem);
    }

    [Fact]
    public async Task OnAPersonsMachine_APortNotServedFromTheWorkspace_IsRefused()
    {
        var workspace = Directory.CreateTempSubdirectory("cowork-preview-ws-").FullName;

        var page = await PreviewBrowser.Act(new PreviewAct(7, Port, "/", "read"), workspace, harnessPid: null, sandbox: false, _ => { });

        Assert.False(page.Ok);
        Directory.Delete(workspace);
    }

    public async ValueTask DisposeAsync() { _stop.Cancel(); _listener.Stop(); await Task.CompletedTask; }
}
