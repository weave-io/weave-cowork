using System.Text.Json;
using System.Threading.Channels;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using YDotNet.Document;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>What the shared document tests share: Lumen Labs with Alex, Rosa and Sam; Rosa's thread in #checkout-app, in which Rosa opens the
/// document "split.ts" (code), and each of them with a browser connected. A browser's editor is a Yjs document (<see cref="Editor"/>) whose
/// changes go to the app hub as edits (Edit document), and that hears everyone else's (canvas-update). The server's clock moves only when a test
/// moves it, so an edit is recorded only when a test says so.</summary>
sealed class SplitPaymentsSpec : IAsyncDisposable
{
    public TestApp App { get; private init; } = null!;
    public MovableClock Clock { get; private init; } = null!;
    public Person Alex { get; private init; } = null!;
    public Person Rosa { get; private init; } = null!;
    public Person Sam { get; private init; } = null!;
    public long Channel { get; private init; }
    public long Thread { get; private init; }
    public long Document { get; private init; }
    public Browser RosasBrowser { get; private init; } = null!;
    public Browser SamsBrowser { get; private init; } = null!;
    public SharedDocuments Docs => App.Services.GetRequiredService<SharedDocuments>();
    public Canvases Canvases => App.Services.GetRequiredService<Canvases>();

    public static async Task<SplitPaymentsSpec> OpenedByRosa()
    {
        var clock = new MovableClock();
        var app = new TestApp(services: s => s.AddSingleton<TimeProvider>(clock));
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa"); var sam = await app.Join(alex, "sam", "Sam");
        var channel = await alex.Channel("checkout-app");
        var thread = (await rosa.Post(channel, "Let's write the split payments spec together")).GetProperty("id").GetInt64();
        await sam.Post(channel, "I'm in", thread);
        var document = app.Services.GetRequiredService<Canvases>().Open(thread, new CanvasActor(rosa.Id), DocumentCanvas.Id,
            JsonSerializer.SerializeToNode(new { format = "code", language = "ts", source = new { kind = "cowork" } }), "split.ts").CanvasId;
        var w = new SplitPaymentsSpec
        {
            App = app, Clock = clock, Alex = alex, Rosa = rosa, Sam = sam, Channel = channel, Thread = thread, Document = document,
            RosasBrowser = await Browser.Of(rosa, channel), SamsBrowser = await Browser.Of(sam, channel),
        };
        return w;
    }

    /// <summary>Rosa's thread's document, as the Shared documents view has it (what's been recorded).</summary>
    public string RecordedText(long? canvas = null)
    {
        using var c = App.Sql();
        return DocumentText.Code(SharedDocuments.State(c, canvas ?? Document));
    }

    public List<StoredEvent> Edits => App.Events("DocumentEdited");

    /// <summary>CoWork archives Rosa's thread, as its timers do for a quiet one: from then on it's read only.</summary>
    public void ArchiveTheThread() => App.Services.GetRequiredService<IEventStore>().Append(ctx =>
    {
        var batch = new Batch();
        Assert.Null(ThreadCommands.ArchiveThread(ctx, batch, Thread, null, "quiet"));
        return batch.Events;
    });

    public async ValueTask DisposeAsync()
    {
        await RosasBrowser.DisposeAsync(); await SamsBrowser.DisposeAsync();
        App.Dispose();
    }

    /// <summary>One person's browser: its hub connection, and the edits it heard (canvas-update), in order.</summary>
    public sealed class Browser : IAsyncDisposable
    {
        public required HubConnection Hub { get; init; }
        public Channel<(long Canvas, long By, byte[] Update)> Heard { get; } = System.Threading.Channels.Channel.CreateUnbounded<(long, long, byte[])>();

        public static async Task<Browser> Of(Person who, long channel)
        {
            var b = new Browser { Hub = who.Hub() };
            b.Hub.On<JsonElement>("canvas-update", p => b.Heard.Writer.TryWrite((p.GetProperty("canvasId").GetInt64(), p.GetProperty("by").GetInt64(),
                Convert.FromBase64String(p.GetProperty("update").GetString()!))));
            await b.Hub.StartAsync();
            await b.Hub.InvokeAsync("Subscribe", channel);          // a round trip: the server has put the browser in its channels' groups
            return b;
        }

        public async Task<(long Canvas, long By, byte[] Update)> NextHeard()
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            return await Heard.Reader.ReadAsync(cts.Token);
        }

        public Task Edit(long canvas, byte[] update) => Hub.InvokeAsync("Edit", canvas, Convert.ToBase64String(update));

        public async Task<(byte[] State, int Version)> Open(long canvas)
        {
            var r = await Hub.InvokeAsync<JsonElement>("OpenDocument", canvas);
            return (Convert.FromBase64String(r.GetProperty("state").GetString()!), r.GetProperty("version").GetInt32());
        }

        public ValueTask DisposeAsync() => Hub.DisposeAsync();
    }
}

/// <summary>A browser's code editor as Yjs keeps it: typing at the end of the text gives the update it sends.</summary>
sealed class Editor : IDisposable
{
    readonly Doc _doc = new();

    public static Editor Empty() => new();

    public static Editor From(byte[] state) { var e = new Editor(); e.Receive(state); return e; }

    public byte[] Type(string text)
    {
        var code = _doc.Text(DocumentText.CodeName);
        byte[] before;
        using (var tx = _doc.ReadTransaction()) before = tx.StateVectorV1();
        using (var tx = _doc.WriteTransaction()) code.Insert(tx, code.Length(tx), text);
        using (var tx = _doc.ReadTransaction()) return tx.StateDiffV1(before);
    }

    public void Receive(byte[] update) { using var tx = _doc.WriteTransaction(); tx.ApplyV1(update); }

    public string Text
    {
        get { var code = _doc.Text(DocumentText.CodeName); using var tx = _doc.ReadTransaction(); return code.String(tx); }
    }

    public void Dispose() => _doc.Dispose();
}
