using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CoWork.Contracts;

namespace CoWork.Runner;

/// <summary>
/// Preview's actions (the Workspace view's PreviewAct, decided 14 December 2026): the runner drives a headless Chromium against the dev server in
/// the thread's workspace, where the dev server is, so nothing runs on CoWork's server. Each action is a fresh browser, launched for it and
/// stopped after: it reads the page (its title, address, visible text, links and buttons), clicks what the agent names and reads the page after,
/// or takes a screenshot. In a sandbox the browser is the image's (chromium-headless-shell); on a person's machine it's the Chrome or Chromium
/// installed there (COWORK_CHROMIUM names it when it isn't found). It speaks the Chrome DevTools Protocol over a WebSocket: no other dependency.
/// The port is checked as for a preview tunnel (<see cref="PreviewPorts"/>).
/// </summary>
public static class PreviewBrowser
{
    static readonly string? TracePath = Environment.GetEnvironmentVariable("COWORK_PREVIEW_TRACE");
    internal static void Trace(string what) { if (TracePath is null) return; lock (TracePath) File.AppendAllText(TracePath, $"{DateTime.UtcNow:HH:mm:ss.fff} [{Environment.CurrentManagedThreadId}] {what}\n"); }
    public static TimeSpan Timeout = TimeSpan.FromSeconds(30);
    const int Width = 1280, Height = 800;

    /// <summary>Where Chromium is: COWORK_CHROMIUM, else the usual names on PATH, else the usual places on macOS. Null when there's none.</summary>
    public static string? Find()
    {
        if (Environment.GetEnvironmentVariable("COWORK_CHROMIUM") is { Length: > 0 } named) return File.Exists(named) ? named : null;
        string[] names = ["chromium-headless-shell", "headless_shell", "chromium", "chromium-browser", "google-chrome", "google-chrome-stable", "chrome"];
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var n in names)
                if (File.Exists(Path.Combine(dir, n))) return Path.Combine(dir, n);
        foreach (var mac in new[] { "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", "/Applications/Chromium.app/Contents/MacOS/Chromium" })
            if (File.Exists(mac)) return mac;
        return null;
    }

    /// <param name="machine">The machine's name, as the runner enrolled it (alex-laptop), for what to say when it has no browser.</param>
    /// <param name="findChromium">Where Chromium is (default <see cref="Find"/>).</param>
    /// <param name="timeout">How long the whole action may take, the browser's start included (default <see cref="Timeout"/>).</param>
    public static async Task<PreviewActed> Act(PreviewAct r, string? workspace, int? harnessPid, bool sandbox, Action<string> log, string? machine = null,
        Func<string?>? findChromium = null, TimeSpan? timeout = null)
    {
        var budget = timeout ?? Timeout;
        if (r.Port is < 1 or > 65535) return new(false, "That isn't a port.");
        if (r.Action is not ("read" or "click" or "screenshot")) return new(false, $"Preview has no action called {r.Action}.");
        if (r.Action == "click" && string.IsNullOrWhiteSpace(r.Target)) return new(false, "Say what to click: a CSS selector, or the words on the link or button.");
        if (!sandbox && await PreviewPorts.Refusal(r.Port, workspace, harnessPid) is { } why) return new(false, why);
        var chromium = (findChromium ?? Find)();
        if (chromium is null)
            return new(false, sandbox
                ? "This sandbox's image has no browser for Preview's actions: an admin gives the agent the -browser image (deploy/sandbox/build.sh --browser)."
                : $"Preview's actions need Chrome or Chromium on {machine ?? "the machine this agent's runner runs on"}: install one, or set COWORK_CHROMIUM to its path.");
        Trace($"ACT {r.Action} {r.Target} {r.Path} port={r.Port} chromium={chromium}");
        var path = string.IsNullOrWhiteSpace(r.Path) ? "/" : r.Path.StartsWith('/') ? r.Path : "/" + r.Path;
        var url = $"http://localhost:{r.Port}{path}";
        var profile = Directory.CreateTempSubdirectory("cowork-preview-");
        Process? browser = null;
        // the first start of a browser on a busy machine is slow (6 to 15 s on a fresh CI runner, 0.1 s the next time): when the time runs out
        // before the page was asked for, it's the browser that didn't start, not the page that didn't load
        var asked = false;
        try
        {
            using var cts = new CancellationTokenSource(budget);
            string endpoint;
            try { (browser, endpoint) = await Launch(chromium, profile.FullName, noSandbox: sandbox, cts.Token); }
            catch (InvalidOperationException e) when (!sandbox && e.Message.Contains("No usable sandbox"))
            {
                // Ubuntu 23.10+ lets only browsers it knows use user namespaces (AppArmor), so a Chromium it doesn't know can't sandbox itself.
                // The page is the agent's own dev server, which already runs as this person in the workspace: without Chromium's sandbox it can do
                // no more than the dev server can.
                log($"thread {r.ThreadId}: {chromium} can't sandbox itself here; running it without its sandbox for the workspace's own page");
                (browser, endpoint) = await Launch(chromium, profile.FullName, noSandbox: true, cts.Token);
            }
            Trace($"launched {endpoint}");
            await using var cdp = await Cdp.Connect(endpoint, cts.Token);
            Trace("connected");
            var target = (string)(await cdp.Send("Target.createTarget", new JsonObject { ["url"] = "about:blank" }, null, cts.Token))["targetId"]!;
            var session = (string)(await cdp.Send("Target.attachToTarget", new JsonObject { ["targetId"] = target, ["flatten"] = true }, null, cts.Token))["sessionId"]!;
            await cdp.Send("Page.enable", new JsonObject(), session, cts.Token);
            await cdp.Send("Emulation.setDeviceMetricsOverride", new JsonObject { ["width"] = Width, ["height"] = Height, ["deviceScaleFactor"] = 1, ["mobile"] = false }, session, cts.Token);
            var loaded = cdp.Next("Page.loadEventFired", session);
            asked = true;
            var nav = await cdp.Send("Page.navigate", new JsonObject { ["url"] = url }, session, cts.Token);
            if ((string?)nav["errorText"] is { Length: > 0 } err) return new(false, $"Nothing answered at localhost:{r.Port}{path} ({err}).");
            await loaded.WaitAsync(cts.Token); Trace("loaded");

            if (r.Action == "click")
            {
                // a click that navigates loads a page; one that doesn't changes this one: either way, read it once it has settled. A navigation
                // the click asks for (a link asks before the click returns; a script may ask a moment later) is followed until the page's frame
                // stops loading, as a page that loads, one that answers 204 and a download all end: read before then, it's a page half there.
                var frame = (string?)nav["frameId"];
                var navigating = cdp.Next("Page.frameRequestedNavigation", session, e => (string?)e["frameId"] == frame);
                var settled = cdp.Next("Page.frameStoppedLoading", session, e => (string?)e["frameId"] == frame && navigating.IsCompleted);
                var clicked = await Eval(cdp, session, $"({Js.Find})({JsonSerializer.Serialize(r.Target)})", cts.Token);
                if (clicked is not JsonValue v || !v.TryGetValue<bool>(out var ok) || !ok)
                    return await Reading(cdp, session, cts.Token) with { Ok = false, Problem = $"There's nothing on the page that \"{r.Target}\" names. Its links and buttons are below." };
                if (await Task.WhenAny(navigating, Task.Delay(TimeSpan.FromSeconds(1.5), cts.Token)) == navigating)
                {
                    await settled.WaitAsync(cts.Token);
                    await Task.Delay(200, cts.Token);
                }
            }
            Trace("reading");
            var read = await Reading(cdp, session, cts.Token); Trace($"read title={read.Title} url={read.Url}");
            if (r.Action != "screenshot") return read;

            var shot = new JsonObject { ["format"] = "png" };
            if (!string.IsNullOrWhiteSpace(r.Target))
            {
                if (await Eval(cdp, session, $"({Js.Rect})({JsonSerializer.Serialize(r.Target)})", cts.Token) is not JsonObject rect)
                    return read with { Ok = false, Problem = $"There's nothing on the page that \"{r.Target}\" names, so there's nothing to take a picture of." };
                shot["clip"] = new JsonObject { ["x"] = rect["x"]!.DeepClone(), ["y"] = rect["y"]!.DeepClone(), ["width"] = rect["width"]!.DeepClone(), ["height"] = rect["height"]!.DeepClone(), ["scale"] = 1 };
                shot["captureBeyondViewport"] = true;
            }
            var png = (string?)(await cdp.Send("Page.captureScreenshot", shot, session, cts.Token))["data"];
            if (png is null) return read with { Ok = false, Problem = "The browser took no picture." };
            if (png.Length * 3L / 4 > PreviewActed.MaxPngBytes) return read with { Ok = false, Problem = "The picture is too big to send; take one of a part of the page (target)." };
            return read with { Png = png };
        }
        catch (OperationCanceledException)
        {
            Trace($"TIMEOUT asked={asked}");
            return new(false, asked
                ? $"The page at localhost:{r.Port}{path} didn't load within {Seconds(budget)}."
                : $"The browser didn't start within {Seconds(budget)}, so the page wasn't asked for. Try again: a busy machine starts it slowly the first time.");
        }
        catch (Exception e)
        {
            log($"thread {r.ThreadId}: preview {r.Action} on localhost:{r.Port} failed: {e.Message}");
            return new(false, $"The browser couldn't {r.Action} the page: {e.Message}");
        }
        finally
        {
            if (browser is { HasExited: false }) try { browser.Kill(entireProcessTree: true); await browser.WaitForExitAsync(); } catch { }
            browser?.Dispose();
            try { profile.Delete(recursive: true); } catch { }
        }
    }

    static string Seconds(TimeSpan t) => t.TotalSeconds is var s && Math.Round(s) == 1 ? "1 second" : $"{s:0} seconds";

    /// <summary>Starts Chromium headless with its own profile and a debugging port it picks; returns it and its DevTools address.</summary>
    static async Task<(Process, string)> Launch(string chromium, string profile, bool noSandbox, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(chromium) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in new[] { "--headless", "--remote-debugging-port=0", $"--user-data-dir={profile}", "--no-first-run", "--no-default-browser-check",
            "--disable-gpu", "--disable-extensions", "--disable-background-networking", "--mute-audio", "--hide-scrollbars", $"--window-size={Width},{Height}", "about:blank" })
            psi.ArgumentList.Add(a);
        // in a CoWork sandbox the container (gVisor) is the sandbox, and Chromium's own needs namespaces it hasn't; its /dev/shm is small
        if (noSandbox) { psi.ArgumentList.Insert(0, "--no-sandbox"); psi.ArgumentList.Insert(0, "--disable-dev-shm-usage"); }
        Trace("starting " + string.Join(' ', psi.ArgumentList));
        var p = Process.Start(psi) ?? throw new InvalidOperationException("Chromium didn't start.");
        var endpoint = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var said = new StringBuilder();
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) { endpoint.TrySetException(new InvalidOperationException($"Chromium stopped: {said.ToString().Trim()}")); return; }
            said.AppendLine(e.Data); Trace("chromium: " + e.Data);
            if (Regex.Match(e.Data, @"DevTools listening on (ws://\S+)") is { Success: true } m) endpoint.TrySetResult(m.Groups[1].Value);
        };
        p.OutputDataReceived += (_, _) => { };
        p.BeginErrorReadLine(); p.BeginOutputReadLine();
        try { return (p, await endpoint.Task.WaitAsync(ct)); }
        catch { try { p.Kill(entireProcessTree: true); } catch { } p.Dispose(); throw; }
    }

    static async Task<JsonNode?> Eval(Cdp cdp, string session, string expression, CancellationToken ct)
    {
        var r = await cdp.Send("Runtime.evaluate", new JsonObject { ["expression"] = expression, ["returnByValue"] = true, ["awaitPromise"] = true }, session, ct);
        if (r["exceptionDetails"] is JsonObject ex) throw new InvalidOperationException((string?)ex["exception"]?["description"] ?? (string?)ex["text"] ?? "the page's script failed");
        return r["result"]?["value"]?.DeepClone();
    }

    static async Task<PreviewActed> Reading(Cdp cdp, string session, CancellationToken ct)
    {
        var page = await Eval(cdp, session, $"({Js.Read})({PreviewActed.MaxText}, {PreviewActed.MaxControls})", ct) as JsonObject ?? new JsonObject();
        var controls = (page["controls"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(c => new PreviewControl((string?)c["kind"] ?? "link", (string?)c["text"] ?? "", (string?)c["selector"] ?? "", (string?)c["href"])).ToArray();
        return new PreviewActed(true, null, (string?)page["title"], (string?)page["url"], (string?)page["text"], controls);
    }

    /// <summary>The scripts run in the page: what it says, and how to find what an agent names.</summary>
    static class Js
    {
        // a CSS selector that finds the element again: its id, else its tag and place under the nearest parent with an id (or the body)
        const string Path = @"function path(el) {
          const parts = []
          for (let e = el; e && e.nodeType === 1 && e !== document.body; e = e.parentElement) {
            if (e.id && /^[A-Za-z][\w-]*$/.test(e.id)) { parts.unshift('#' + e.id); return parts.join(' > ') }
            let i = 1; for (let s = e.previousElementSibling; s; s = s.previousElementSibling) if (s.tagName === e.tagName) i++
            parts.unshift(e.tagName.toLowerCase() + ':nth-of-type(' + i + ')')
          }
          return ['body'].concat(parts).join(' > ')
        }";
        const string Visible = "function visible(e) { const r = e.getBoundingClientRect(); const s = getComputedStyle(e); return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none' }";
        const string Controls = "'a[href], button, [role=button], input[type=submit], input[type=button], summary'";
        const string Words = "function words(e) { return ((e.innerText || e.value || e.getAttribute('aria-label') || e.title || '') + '').replace(/\\s+/g, ' ').trim() }";

        public const string Read = "(maxText, maxControls) => { " + Path + Visible + Words + @"
          const controls = [...document.querySelectorAll(" + Controls + @")].filter(visible).slice(0, maxControls).map(e => ({
            kind: e.tagName === 'A' ? 'link' : 'button', text: words(e).slice(0, 120), selector: path(e), href: e.tagName === 'A' ? e.getAttribute('href') : null }))
          const text = (document.body ? document.body.innerText : '').replace(/\n{3,}/g, '\n\n').trim()
          return { title: document.title, url: location.href, text: text.slice(0, maxText), controls }
        }";

        // what the agent names: a CSS selector, else the visible words of a link or button (the same words first, then words that contain them)
        const string Pick = "function pick(target) { let el = null; try { el = document.querySelector(target) } catch { } if (el) return el; " +
            "const want = target.replace(/\\s+/g, ' ').trim().toLowerCase(); const all = [...document.querySelectorAll(" + Controls + ")].filter(visible); " +
            "return all.find(e => words(e).toLowerCase() === want) || all.find(e => words(e).toLowerCase().includes(want)) || null }";

        public const string Find = "(target) => { " + Visible + Words + Pick + @"
          const el = pick(target)
          if (!el) return false
          el.scrollIntoView({ block: 'center' }); el.click()
          return true
        }";

        public const string Rect = "(target) => { " + Visible + Words + Pick + @"
          const el = pick(target)
          if (!el) return null
          el.scrollIntoView({ block: 'center' })
          const r = el.getBoundingClientRect()
          return { x: r.left + scrollX, y: r.top + scrollY, width: Math.max(1, r.width), height: Math.max(1, r.height) }
        }";
    }
}

/// <summary>A small Chrome DevTools Protocol client: commands with their answers by id, and the next event of a kind.</summary>
sealed class Cdp : IAsyncDisposable
{
    readonly ClientWebSocket _ws = new();
    readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _pending = new();
    readonly ConcurrentDictionary<(string Method, string? Session), List<(TaskCompletionSource Done, Func<JsonObject, bool>? Where)>> _waiting = new();
    readonly CancellationTokenSource _stop = new();
    int _next;
    Task? _reading;

    public static async Task<Cdp> Connect(string endpoint, CancellationToken ct)
    {
        var c = new Cdp();
        c._ws.Options.KeepAliveInterval = TimeSpan.Zero;
        await c._ws.ConnectAsync(new Uri(endpoint), ct);
        c._reading = Task.Run(c.Read);
        return c;
    }

    /// <summary>A task that completes at the next event of <paramref name="method"/> (asked for before the command that causes it), or the next
    /// one whose parameters <paramref name="where"/> accepts. Events are seen one at a time in the order the browser sent them, so
    /// <paramref name="where"/> may ask whether an earlier event's task has completed.</summary>
    public Task Next(string method, string? session, Func<JsonObject, bool>? where = null)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var list = _waiting.GetOrAdd((method, session), _ => []);
        lock (list) list.Add((tcs, where));
        return tcs.Task;
    }

    public async Task<JsonObject> Send(string method, JsonObject args, string? session, CancellationToken ct)
    {
        var id = Interlocked.Increment(ref _next);
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        var msg = new JsonObject { ["id"] = id, ["method"] = method, ["params"] = args };
        if (session is not null) msg["sessionId"] = session;
        PreviewBrowser.Trace($"-> {id} {method} {session}");
        await _ws.SendAsync(Encoding.UTF8.GetBytes(msg.ToJsonString()), WebSocketMessageType.Text, true, ct);
        using var reg = ct.Register(() => tcs.TrySetCanceled());
        return await tcs.Task;
    }

    async Task Read()
    {
        var buffer = new byte[64 * 1024];
        var message = new MemoryStream();
        try
        {
            while (_ws.State == WebSocketState.Open && !_stop.IsCancellationRequested)
            {
                var r = await _ws.ReceiveAsync(buffer, _stop.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                message.Write(buffer, 0, r.Count);
                if (!r.EndOfMessage) continue;
                var node = JsonNode.Parse(message.ToArray()) as JsonObject;
                message.SetLength(0);
                if (node is null) continue;
                PreviewBrowser.Trace((int?)node["id"] is { } tid ? $"<- {tid} {(node["error"] is null ? "ok" : node["error"]!.ToJsonString())}" : $"<- {node["method"]} {node["sessionId"]} {(node["params"] as JsonObject)?["frameId"]} {(node["params"] as JsonObject)?["frame"]?["url"]}");
                if ((int?)node["id"] is { } id && _pending.TryRemove(id, out var tcs))
                {
                    if (node["error"] is JsonObject err) tcs.TrySetException(new InvalidOperationException((string?)err["message"] ?? "the browser refused it"));
                    else tcs.TrySetResult(node["result"] as JsonObject ?? new JsonObject());
                }
                else if ((string?)node["method"] is { } method && _waiting.TryGetValue((method, (string?)node["sessionId"]), out var list))
                {
                    var args = node["params"] as JsonObject ?? new JsonObject();
                    List<TaskCompletionSource> now;
                    lock (list) { now = [.. list.Where(w => w.Where?.Invoke(args) ?? true).Select(w => w.Done)]; list.RemoveAll(w => now.Contains(w.Done)); }
                    foreach (var w in now) w.TrySetResult();
                }
            }
        }
        catch { }
        foreach (var p in _pending.Values) p.TrySetException(new InvalidOperationException("The browser went away."));
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        try { if (_ws.State == WebSocketState.Open) await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); } catch { }
        _ws.Dispose();
        if (_reading is not null) try { await _reading; } catch { }
    }
}
