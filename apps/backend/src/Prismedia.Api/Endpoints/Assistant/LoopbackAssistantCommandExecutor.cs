using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Prismedia.Api.Security;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Security;

namespace Prismedia.Api.Endpoints.Assistant;

/// <summary>
/// Runs an approved app command by calling this API with the approving person's own session, so
/// the command passes through exactly the middleware, permission filters and validation it would
/// meet from the app's screens. It only ever runs inside that person's approval request.
/// </summary>
internal sealed class LoopbackAssistantCommandExecutor(
    IHttpContextAccessor http,
    IServer server,
    AssistantAppActionCatalogBuilder catalog,
    IHttpClientFactory clients) : IAssistantCommandExecutor {
    private const string ApiPrefix = "/api/";
    private const string JsonMediaType = "application/json";
    private const int MaxMessageCharacters = 300;

    /// <inheritdoc />
    public async Task<AssistantCommandResult> ExecuteAsync(AssistantAppCommand command, CancellationToken cancellationToken) {
        if (http.HttpContext?.GetPrismediaAuth() is not { Token.Length: > 0 } auth) {
            return new AssistantCommandResult(false, StatusCodes.Status401Unauthorized, "Sign in again to approve this.");
        }
        if (!command.Path.StartsWith(ApiPrefix, StringComparison.Ordinal) || command.Path.Contains("..", StringComparison.Ordinal)) {
            return new AssistantCommandResult(false, StatusCodes.Status400BadRequest, "That is not an app command.");
        }

        // A saved card may predate a permission or tool change. Retired commands stay retired.
        var current = catalog.Catalog.Actions.FirstOrDefault(action => action.Id == command.ActionId && action.Method == command.Method);
        if (current is null) {
            return new AssistantCommandResult(false, StatusCodes.Status409Conflict, "This command is no longer available. Ask for a new preview.");
        }
        // A lookup's answer has nowhere to go from a card, so approving one would do nothing.
        if (current.ReadOnly) {
            return new AssistantCommandResult(false, StatusCodes.Status409Conflict, "This only looks something up, so nothing changed. Ask again to continue.");
        }

        using var request = new HttpRequestMessage(new HttpMethod(command.Method), command.Path);
        request.Headers.Authorization = new AuthenticationHeaderValue(ApiAuthenticationProtocol.BearerScheme, auth.Token);
        if (command.Body is { } body) request.Content = new StringContent(body.GetRawText(), Encoding.UTF8, JsonMediaType);

        var client = clients.CreateClient(nameof(LoopbackAssistantCommandExecutor));
        client.BaseAddress = BaseAddress();
        client.Timeout = TimeSpan.FromSeconds(60);
        using var response = await client.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        return response.IsSuccessStatusCode
            ? new AssistantCommandResult(true, (int)response.StatusCode, "Done.")
            : new AssistantCommandResult(false, (int)response.StatusCode, ProblemMessage(text) ?? $"The app refused this ({(int)response.StatusCode}).");
    }

    /// <summary>The address this API listens on, reached over loopback.</summary>
    private Uri BaseAddress() {
        var address = server.Features.Get<IServerAddressesFeature>()?.Addresses
            .FirstOrDefault(item => item.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) ?? "http://127.0.0.1:8008";
        var uri = new Uri(address.Replace("://+", "://127.0.0.1", StringComparison.Ordinal).Replace("://*", "://127.0.0.1", StringComparison.Ordinal));
        var host = uri.Host is "0.0.0.0" or "[::]" or "::" ? "127.0.0.1" : uri.Host;
        return new UriBuilder(uri.Scheme, host, uri.Port).Uri;
    }

    private static string? ProblemMessage(string text) {
        try {
            using var document = JsonDocument.Parse(text);
            // prism-vocab: external — ApiProblem and RFC 7807 message fields.
            foreach (var field in new[] { "message", "detail", "title" }) {
                if (document.RootElement.ValueKind == JsonValueKind.Object &&
                    document.RootElement.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String) {
                    var message = value.GetString()!;
                    return message.Length > MaxMessageCharacters ? message[..MaxMessageCharacters] : message;
                }
            }
        } catch (JsonException) {
            // Not JSON; fall back to the status code.
        }
        return null;
    }
}
