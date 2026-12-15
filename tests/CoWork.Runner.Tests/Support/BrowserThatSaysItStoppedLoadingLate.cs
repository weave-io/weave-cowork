using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace CoWork.Runner.Tests.Support;

/// <summary>
/// A stand-in for Chrome that speaks just enough of the DevTools Protocol for Preview's click, and sends its events in an order real Chrome
/// sometimes does under load: the browser says the first page stopped loading (Page.frameStoppedLoading) only after the click's
/// Page.frameRequestedNavigation, which the page sends. Chrome sends the two from different processes, so nothing orders them. The page the
/// link goes to takes <see cref="SlowPage"/> to load; a read before then sees it half there (no title yet), as Chrome's does.
/// <see cref="Path"/> is what Preview starts as its browser: a script that says where the DevTools endpoint is, as Chrome does, and waits.
/// </summary>
public sealed class BrowserThatSaysItStoppedLoadingLate : IDisposable
{
    /// <summary>How long the first page's frameStoppedLoading waits for a click before the browser sends it anyway.</summary>
    static readonly TimeSpan BrowserLag = TimeSpan.FromSeconds(1);
    static readonly TimeSpan SlowPage = TimeSpan.FromSeconds(1.5);
    const string Session = "S", Frame = "F";

    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("cowork-fake-chromium-");
    readonly CancellationTokenSource _stop = new();
    readonly SemaphoreSlim _sending = new(1, 1);
    readonly TaskCompletionSource _clicked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    WebSocket? _ws;
    (string Title, string Url) _page = ("", "about:blank");

    /// <summary>Where the link on the first page goes.</summary>
    public string LinkTo { get; init; } = "http://localhost:3000/orders";
    public string Path => System.IO.Path.Combine(_folder.FullName, "chromium");

    public BrowserThatSaysItStoppedLoadingLate()
    {
        _listener.Start();
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        File.WriteAllText(Path, $"#!/bin/sh\necho 'DevTools listening on ws://127.0.0.1:{port}/devtools/browser/fake' >&2\nexec sleep 600\n");
        File.SetUnixFileMode(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        _ = Serve();
    }

    async Task Serve()
    {
        try
        {
            using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
            var stream = client.GetStream();
            var head = new StringBuilder(); var b = new byte[1];
            while (!head.ToString().EndsWith("\r\n\r\n") && await stream.ReadAsync(b, _stop.Token) == 1) head.Append((char)b[0]);
            var key = head.ToString().Split("\r\n").First(l => l.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))[18..].Trim();
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), _stop.Token);
            _ws = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true });
            var buffer = new byte[256 * 1024];
            while (_ws.State == WebSocketState.Open)
            {
                var message = new MemoryStream();
                WebSocketReceiveResult r;
                do { r = await _ws.ReceiveAsync(buffer, _stop.Token); message.Write(buffer, 0, r.Count); } while (!r.EndOfMessage);
                if (r.MessageType == WebSocketMessageType.Close) return;
                await Answer(JsonNode.Parse(message.ToArray())!.AsObject());
            }
        }
        catch { }
    }

    async Task Answer(JsonObject command)
    {
        var id = (int)command["id"]!;
        var args = command["params"] as JsonObject ?? new JsonObject();
        switch ((string)command["method"]!)
        {
            case "Target.createTarget": await Reply(id, new JsonObject { ["targetId"] = Frame }); break;
            case "Target.attachToTarget": await Reply(id, new JsonObject { ["sessionId"] = Session }); break;
            case "Page.getFrameTree": await Reply(id, new JsonObject { ["frameTree"] = new JsonObject { ["frame"] = new JsonObject { ["id"] = Frame } } }); break;
            case "Page.navigate":
                await Event("Page.frameStartedLoading");
                await Reply(id, new JsonObject { ["frameId"] = Frame });
                _page = ("Your account", (string)args["url"]!);
                await Event("Page.frameNavigated");
                await Event("Page.loadEventFired");
                // the browser hasn't said the page stopped loading yet: it says so once the click's navigation has been asked for, or a moment later
                Later(async () =>
                {
                    await Task.WhenAny(_clicked.Task, Task.Delay(BrowserLag, _stop.Token));
                    await Event("Page.frameStoppedLoading");
                });
                break;
            case "Runtime.evaluate" when ((string)args["expression"]!).Contains("el.click()"):
                await Event("Page.frameRequestedNavigation");
                await Reply(id, new JsonObject { ["result"] = new JsonObject { ["value"] = true } });
                _page = ("", LinkTo);
                _clicked.TrySetResult();
                Later(async () =>
                {
                    await Event("Page.frameStartedLoading");
                    await Task.Delay(SlowPage, _stop.Token);
                    _page = ("Orders", LinkTo);
                    await Event("Page.frameNavigated");
                    await Event("Page.loadEventFired");
                    await Event("Page.frameStoppedLoading");
                });
                break;
            case "Runtime.evaluate":
                var (title, url) = _page;
                await Reply(id, new JsonObject { ["result"] = new JsonObject { ["value"] = new JsonObject
                {
                    ["title"] = title, ["url"] = url, ["text"] = "", ["controls"] = new JsonArray(),
                } } });
                break;
            default: await Reply(id, new JsonObject()); break;
        }
    }

    void Later(Func<Task> events) => _ = Task.Run(async () => { try { await events(); } catch { } });

    Task Reply(int id, JsonObject result) => Send(new JsonObject { ["id"] = id, ["result"] = result, ["sessionId"] = Session });

    Task Event(string method) => Send(new JsonObject { ["method"] = method, ["params"] = new JsonObject { ["frameId"] = Frame }, ["sessionId"] = Session });

    async Task Send(JsonObject message)
    {
        await _sending.WaitAsync(_stop.Token);
        try { await _ws!.SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), WebSocketMessageType.Text, true, _stop.Token); }
        finally { _sending.Release(); }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _ws?.Dispose();
        try { _folder.Delete(recursive: true); } catch { }
    }
}
