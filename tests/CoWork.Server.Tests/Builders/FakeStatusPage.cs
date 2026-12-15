using System.Net;

namespace CoWork.Server.Tests;

/// <summary>The status page an outgoing webhook calls, inside the test process: it keeps each request it was sent (with its body) and answers
/// with the statuses it's told, in turn (200 once they run out).</summary>
public sealed class FakeStatusPage : HttpMessageHandler
{
    public sealed record Sent(Uri Uri, Dictionary<string, string> Headers, string Body);
    public readonly List<Sent> Requests = new();
    public readonly Queue<HttpStatusCode> Answers = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        lock (Requests) Requests.Add(new Sent(request.RequestUri!, request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value)), body));
        return new HttpResponseMessage(Answers.TryDequeue(out var s) ? s : HttpStatusCode.OK);
    }
}
