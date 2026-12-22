using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Prismedia.Application.Assistant;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Security;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>
/// Reaches the app's own commands over the API for a run, signed in as the run's person. The run
/// gets its own short-lived session, so every endpoint applies that person's permissions, library
/// access and adult-content limits exactly as it would for them; the session ends with the run.
/// </summary>
public sealed class LoopbackAssistantAppGateway(
    IHttpClientFactory clients,
    ICurrentUserContext user,
    ISecurityPersistence security,
    IConfiguration configuration) : IAssistantAppGateway {
    /// <summary>Configuration key for the API address the worker uses. Defaults to the API on this host.</summary>
    public const string ApiUrlKey = "PRISMEDIA_INTERNAL_API_URL";

    /// <summary>Path of the app action catalog.</summary>
    public const string CatalogPath = "/api/assistant/app-actions";

    /// <summary>Named HTTP client.</summary>
    public const string ClientName = "assistant-app";

    private const string DefaultApiUrl = "http://127.0.0.1:8008";
    private const string SessionClient = "Prismedia Assistant";
    private static readonly TimeSpan CatalogLifetime = TimeSpan.FromMinutes(10);
    private static readonly SemaphoreSlim CatalogLock = new(1, 1);
    private static (IReadOnlyList<AssistantAppAction> Actions, DateTimeOffset Expires)? _catalog;

    private string? _token;
    private Guid? _sessionId;

    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantAppAction>> CatalogAsync(CancellationToken cancellationToken) {
        if (_catalog is { } cached && cached.Expires > DateTimeOffset.UtcNow) return cached.Actions;
        await CatalogLock.WaitAsync(cancellationToken);
        try {
            if (_catalog is { } fresh && fresh.Expires > DateTimeOffset.UtcNow) return fresh.Actions;
            using var request = await RequestAsync(CatalogPath, cancellationToken);
            using var response = await Client().SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            var catalog = await response.Content.ReadFromJsonAsync<AssistantAppActionCatalog>(AssistantJson.Options, cancellationToken);
            var actions = catalog?.Actions ?? [];
            _catalog = (actions, DateTimeOffset.UtcNow + CatalogLifetime);
            return actions;
        } finally {
            CatalogLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<AssistantAppReadResult> ReadAsync(
        AssistantAppAction action, string pathAndQuery, JsonElement? body, CancellationToken cancellationToken) {
        if (!action.ReadOnly) throw new ArgumentException("Only read-only commands can run without approval.", nameof(action));
        using var request = await RequestAsync(pathAndQuery, cancellationToken);
        request.Method = new HttpMethod(action.Method);
        if (body is { } content) request.Content = JsonContent.Create(content);
        using var response = await Client().SendAsync(request, cancellationToken);
        return new AssistantAppReadResult((int)response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
    }

    /// <inheritdoc />
    public async Task ReleaseAsync(CancellationToken cancellationToken) {
        if (_sessionId is not { } sessionId) return;
        _sessionId = null;
        _token = null;
        await security.InvalidateSessionAsync(sessionId, user.UserId, cancellationToken);
    }

    private HttpClient Client() {
        var client = clients.CreateClient(ClientName);
        client.BaseAddress ??= new Uri(configuration[ApiUrlKey] is { Length: > 0 } url ? url : DefaultApiUrl);
        client.Timeout = TimeSpan.FromSeconds(30);
        return client;
    }

    private async Task<HttpRequestMessage> RequestAsync(string pathAndQuery, CancellationToken cancellationToken) {
        if (!pathAndQuery.StartsWith("/api/", StringComparison.Ordinal)) throw new ArgumentException("Only app API paths can be read.", nameof(pathAndQuery));
        var request = new HttpRequestMessage(HttpMethod.Get, pathAndQuery);
        request.Headers.Authorization = new AuthenticationHeaderValue(ApiAuthenticationProtocol.BearerScheme, await TokenAsync(cancellationToken));
        return request;
    }

    /// <summary>Opens the run's session on first use.</summary>
    private async Task<string> TokenAsync(CancellationToken cancellationToken) {
        if (_token is not null) return _token;
        if (!user.IsAuthenticated || user.IsSystem) throw new InvalidOperationException("Assistant app access needs the run's person.");
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var session = await security.CreateSessionAsync(user.UserId, UserAuthService.HashToken(token),
            new ClientIdentity(SessionClient, SessionClient, null, null), cancellationToken);
        _sessionId = session.Id;
        _token = token;
        return token;
    }
}
