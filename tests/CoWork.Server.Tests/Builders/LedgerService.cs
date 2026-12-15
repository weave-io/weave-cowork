using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using CoWork.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests;

/// <summary>
/// A connection package with its own connection service, for the connection protocol's tests: Ledger, Lumen Labs' invoicing system, which has
/// no MCP server. Its resource is a book (EU, US). find_invoices names its book; get_invoice, issue_credit_note and add_note name an invoice,
/// and its service says which book it's in; issue_credit_note always asks.
/// </summary>
public static class LedgerPackage
{
    public const string Id = "ledger";

    public static JsonObject Manifest(string version = "1.2.0") => JsonNode.Parse($$"""
        {
          "id": "ledger", "version": "{{version}}", "engines": { "cowork-connections": "^1" },
          "title": "Ledger", "publisher": "Lumen Labs Finance", "service": true,
          "resources": { "book": { "one": "book", "many": "books" } },
          "tools": [
            { "name": "find_invoices", "description": "Find invoices in a book", "input": { "type": "object", "properties": { "book": { "type": "string" } } },
              "resource": "/book", "writes": false, "words": ["find invoices in the {book} book", "Found invoices in the {book} book"] },
            { "name": "get_invoice", "description": "Read an invoice", "input": { "type": "object", "properties": { "invoice": { "type": "string" } } },
              "resource": { "lookup": "service" }, "writes": false },
            { "name": "issue_credit_note", "description": "Issue a credit note", "input": { "type": "object", "properties": { "invoice": { "type": "string" }, "amount": { "type": "number" }, "reason": { "type": "string" } } },
              "resource": { "lookup": "service" }, "writes": true, "asks": true, "whoAsked": "/reason",
              "words": ["issue a credit note for {invoice}", "Issued a credit note for {invoice}"] },
            { "name": "add_note", "description": "Add a note to an invoice", "input": { "type": "object", "properties": { "invoice": { "type": "string" }, "text": { "type": "string" } } },
              "resource": { "lookup": "service" }, "writes": true, "whoAsked": "/text" }
          ]
        }
        """)!.AsObject();

    /// <summary>An admin installs it: the answer has its service's one-time code.</summary>
    public static async Task<string> Install(Person admin, string version = "1.2.0")
    {
        var res = await ConnectionPackageZip.Install(admin, ConnectionPackageZip.Zip(Manifest(version)));
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("service").GetProperty("code").GetString()!;
    }
}

/// <summary>A pretend ledger-service: enrols with a code, connects to /hubs/connections, declares its connection.json, and answers Account,
/// Reach, Place and Call as Ledger would, remembering every call it was sent.</summary>
public sealed class FakeLedgerService : IAsyncDisposable
{
    public string Token = "";
    public HubConnection? Conn;
    public readonly ConcurrentQueue<ConnectionServiceCall> Calls = new();
    public readonly ConcurrentQueue<ConnectionServicePlace> Places = new();
    /// <summary>Which book each invoice is in.</summary>
    public readonly Dictionary<string, string> Books = new() { ["INV-2041"] = "eu", ["INV-2057"] = "eu", ["INV-3102"] = "us" };
    readonly TestApp _app;
    FakeLedgerService(TestApp app) { _app = app; }

    public static async Task<FakeLedgerService> Enrol(TestApp app, string code, bool connect = true, JsonObject? manifest = null, int protocol = ConnectionProtocol.Version)
    {
        var e = await app.CreateClient().PostAsJsonAsync(ConnectionProtocol.EnrolRoute, new ConnectionServiceEnrolRequest(code, "finance-box"));
        e.EnsureSuccessStatusCode();
        var s = new FakeLedgerService(app) { Token = (await e.Content.ReadFromJsonAsync<ConnectionServiceEnrolResponse>())!.Token };
        if (connect) Assert.True((await s.Connect(manifest, protocol)).Ok);
        return s;
    }

    /// <summary>Connects and declares (its own connection.json, unless told otherwise); returns what the server answered.</summary>
    public async Task<ConnectionServiceDeclared> Connect(JsonObject? manifest = null, int protocol = ConnectionProtocol.Version)
    {
        var conn = Conn = FakePool.HubFor(_app, ConnectionProtocol.Hub, Token);
        conn.On<ConnectionServiceAccountRequest, ConnectionServiceAccount>(ConnectionProtocol.Account, _ => new("Lumen Labs' Ledger, as svc-cowork", "svc-cowork"));
        conn.On<ConnectionServiceReachRequest, ConnectionServiceReach>(ConnectionProtocol.Reach, _ =>
            new([new("eu", "EU book", "EU"), new("us", "US book", "US")]));
        conn.On<ConnectionServicePlace, ConnectionServicePlaced>(ConnectionProtocol.Place, p =>
        {
            Places.Enqueue(p);
            var invoice = p.Arguments.TryGetProperty("invoice", out var i) ? i.GetString() ?? "" : "";
            return Books.TryGetValue(invoice, out var book) ? new([book]) : new([], $"There's no invoice {invoice}.");
        });
        conn.On<ConnectionServiceCall, ConnectionServiceResult>(ConnectionProtocol.Call, c =>
        {
            Calls.Enqueue(c);
            return c.Tool switch
            {
                "find_invoices" => new(true, "3 invoices.", JsonDocument.Parse("""
                    [{ "resource": "eu", "number": "INV-2041", "customer": "Kestrel Coffee" }, { "resource": "eu", "number": "INV-2057", "customer": "Fernhill Books" },
                     { "resource": "us", "number": "INV-3102", "customer": "Pinecrest Tools" }]
                    """).RootElement.Clone()),
                "get_invoice" => new(true, null, JsonDocument.Parse($$"""[{ "resource": "{{Books.GetValueOrDefault(c.Arguments.GetProperty("invoice").GetString() ?? "")}}", "number": "{{c.Arguments.GetProperty("invoice").GetString()}}" }]""").RootElement.Clone()),
                "issue_credit_note" => new(true, "Issued credit note CN-311."),
                _ => new(true, "Done."),
            };
        });
        await conn.StartAsync();
        try { return await conn.InvokeAsync<ConnectionServiceDeclared>(ConnectionProtocol.Declare, new ConnectionServiceDeclare(protocol, JsonDocument.Parse((manifest ?? LedgerPackage.Manifest()).ToJsonString()).RootElement.Clone())); }
        catch (Exception e) when (e is not Xunit.Sdk.XunitException) { return new ConnectionServiceDeclared(false, e.Message, 0, []); }
    }

    public async ValueTask DisposeAsync() { if (Conn is not null) await Conn.DisposeAsync(); }
}
