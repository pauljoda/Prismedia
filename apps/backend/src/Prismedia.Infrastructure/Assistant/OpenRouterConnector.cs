using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>
/// OpenRouter sign-in with PKCE. The verifier stays in this process for ten minutes, matching the
/// lifetime of OpenRouter's approval codes; the issued key is returned once and never logged.
/// </summary>
public sealed class OpenRouterConnector(IHttpClientFactory http, TimeProvider clock) : IOpenRouterConnector {
    /// <summary>How long an approval may take.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, (string Verifier, DateTimeOffset Expires)> pending = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public OpenRouterConnectionStart Start(Uri? callbackUrl) {
        var now = clock.GetUtcNow();
        foreach (var expired in pending.Where(item => item.Value.Expires <= now).Select(item => item.Key)) pending.TryRemove(expired, out _);
        var state = Base64Url(RandomNumberGenerator.GetBytes(24));
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        pending[state] = (verifier, now + Lifetime);

        // prism-vocab: external
        var query = new Dictionary<string, string?> {
            ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256",
            ["key_label"] = OpenRouterApi.AppTitle,
            ["state"] = state
        };
        // Without a return address OpenRouter shows the code for the person to paste, which is the
        // only way back to a server on a plain-HTTP LAN address.
        if (callbackUrl is not null) query["callback_url"] = callbackUrl.AbsoluteUri;
        return new OpenRouterConnectionStart(AddQuery(OpenRouterApi.AuthorizePage.AbsoluteUri, query), state);
    }

    /// <inheritdoc />
    public async Task<string?> ExchangeAsync(string state, string code, CancellationToken cancellationToken) {
        if (!pending.TryRemove(state, out var entry) || entry.Expires <= clock.GetUtcNow()) return null;
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(OpenRouterApi.ApiBase, "auth/keys")) {
            // prism-vocab: external
            Content = JsonContent.Create(new Dictionary<string, string> {
                ["code"] = code, ["code_verifier"] = entry.Verifier, ["code_challenge_method"] = "S256"
            })
        };
        OpenRouterApi.Attribute(request);
        using var response = await http.CreateClient(nameof(OpenRouterConnector)).SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) {
            throw new HttpRequestException("OpenRouter did not accept the approval code. Start again.", null, response.StatusCode);
        }
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        // prism-vocab: external
        return json.RootElement.TryGetProperty("key", out var key) && key.GetString() is { Length: > 0 } value
            ? value
            : throw new HttpRequestException("OpenRouter did not return a key.");
    }

    private static string AddQuery(string url, IReadOnlyDictionary<string, string?> values) {
        var pairs = string.Join('&', values.Where(item => item.Value is not null)
            .Select(item => Uri.EscapeDataString(item.Key) + "=" + Uri.EscapeDataString(item.Value!)));
        return url + (url.Contains('?') ? '&' : '?') + pairs;
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
