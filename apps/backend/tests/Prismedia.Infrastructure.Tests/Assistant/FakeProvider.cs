using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Prismedia.Infrastructure.Tests.Assistant;

/// <summary>Answers streaming model requests on a loopback port, one at a time.</summary>
internal sealed class FakeProvider : IDisposable {
    private readonly HttpListener _listener = new();

    public FakeProvider(Func<JsonElement, IEnumerable<string>> reply) {
        using (var probe = new TcpListener(IPAddress.Loopback, 0)) {
            probe.Start();
            Endpoint = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/";
        }
        _listener.Prefixes.Add(Endpoint);
        _listener.Start();
        _ = AnswerAsync(reply);
    }

    public string Endpoint { get; }

    private async Task AnswerAsync(Func<JsonElement, IEnumerable<string>> reply) {
        while (true) {
            var context = await _listener.GetContextAsync();
            string answer;
            try {
                using var body = await JsonDocument.ParseAsync(context.Request.InputStream);
                answer = string.Concat(reply(body.RootElement).Select(Frame));
                context.Response.ContentType = "text/event-stream";
            } catch (Exception exception) {
                // Fail the request at once; an unanswered one would leave the SDK waiting.
                context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
                answer = exception.ToString();
            }
            await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(answer));
            context.Response.Close();
        }
    }

    private static string Frame(string data) {
        using var frame = JsonDocument.Parse(data);
        var name = frame.RootElement.TryGetProperty("type", out var type) ? $"event: {type.GetString()}\n" : "";
        return $"{name}data: {data}\n\n";
    }

    public void Dispose() => _listener.Close();
}
