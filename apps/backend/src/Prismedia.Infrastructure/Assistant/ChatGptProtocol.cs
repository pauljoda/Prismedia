using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Prismedia.Application.Assistant;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>OpenAI public client and wire vocabulary. No configurable endpoint can receive these tokens.</summary>
internal static class ChatGptProtocol {
    internal const string Client = "PrismediaChatGpt";
    internal const string Register = "dynamic_agent_client";
    internal const string Direct = "chatgpt.tokens.use.direct";
    internal const string Resource = "https://api.openai.com/v1";
    internal const string Reconnect = "Sign in again to this ChatGPT account in Assistant settings.";
    internal const string Limit = "ChatGPT usage paused. Review usage in ChatGPT, then resume in Assistant settings.";
    internal const string Unavailable = "ChatGPT is temporarily unavailable. Try again later.";
    private const string Issuer = "https://auth.openai.com";
    private const string Accounts = Issuer + "/api/accounts";
    private const string Refresh = "refresh_token";
    internal const string ToolNamespace = "prismedia";
    internal const string FunctionCall = "function_call";
    internal const string FunctionResult = "function_call_output";
    internal const string Message = "message";
    internal const string Reasoning = "reasoning";
    internal const string Refusal = "refusal";
    internal const string SealedReasoning = "encrypted_content";
    internal const string Commentary = "commentary";
    internal const string FinalAnswer = "final_answer";
    internal const string OutputLimit = "max_output_tokens";
    internal const string TextDelta = "response.output_text.delta";
    internal const string RefusalDelta = "response.refusal.delta";
    internal const string ItemDone = "response.output_item.done";
    internal const string Completed = "response.completed";
    internal const string Failed = "response.failed";
    internal const string Incomplete = "response.incomplete";
    internal const string Listed = "list";

    // prism-vocab: external
    internal static string Authorization(ChatGptAttempt flow, string state, string host, bool reconsent) {
        var fields = new Dictionary<string, string> {
            ["client_id"] = flow.ClientId ?? Register, ["ext_agent_host_id"] = host,
            ["response_type"] = "code", ["redirect_uri"] = flow.Callback,
            ["scope"] = "openid profile email offline_access resource.invoke " + Direct,
            ["resource"] = Resource, ["state"] = state, ["nonce"] = flow.Nonce,
            ["code_challenge_method"] = "S256",
            ["code_challenge"] = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(flow.Verifier)))
        };
        if (flow.ClientId is null) fields["agent_name_hint"] = "Prismedia";
        if (reconsent) fields["prompt"] = "consent";
        return Accounts + "/authorize?" + string.Join("&", fields.Select(f => f.Key + "=" + Uri.EscapeDataString(f.Value)));
    }

    internal static async Task<ChatGptRegistration> ExchangeAsync(HttpClient http, ChatGptAttempt flow, ChatGptRegistration? original,
        TimeProvider clock, CancellationToken token) {
        var client = flow.ClientId!;
        using var response = await http.PostAsync(Accounts + "/oauth/token", new FormUrlEncodedContent(new Dictionary<string, string> {
            ["grant_type"] = "authorization_code", ["client_id"] = client, ["code"] = flow.Code!,
            ["code_verifier"] = flow.Verifier, ["redirect_uri"] = flow.Callback, ["resource"] = Resource
        }), token);
        if (!response.IsSuccessStatusCode) throw new AssistantRunException("OpenAI declined the exchange. Start sign-in again.");
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(token);
        var identity = json.GetProperty("id_token").GetString();
        var keys = new JsonWebKeySet(await http.GetStringAsync(Issuer + "/.well-known/jwks.json", token));
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(identity, new TokenValidationParameters {
            ValidIssuer = Issuer, ValidAudience = client, ValidateIssuerSigningKey = true, ValidateIssuer = true,
            ValidateAudience = true, IgnoreTrailingSlashWhenValidatingAudience = false, ValidateLifetime = true,
            RequireExpirationTime = true, RequireSignedTokens = true, ClockSkew = TimeSpan.FromSeconds(30),
            IssuerSigningKeys = keys.GetSigningKeys(), ValidAlgorithms = [SecurityAlgorithms.RsaSha256]
        });
        if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt ||
            !jwt.TryGetPayloadValue<string>("nonce", out var nonce) || nonce != flow.Nonce || string.IsNullOrWhiteSpace(jwt.Subject) ||
            original != null && (original.Subject != jwt.Subject || original.ClientId != client))
            throw new AssistantRunException("The ChatGPT identity did not match this sign-in. No connection was changed.");
        var label = jwt.TryGetPayloadValue<string>("email", out var email) && !string.IsNullOrWhiteSpace(email) ? email : "ChatGPT";
        var grant = json.TryGetProperty(Refresh, out _) ? Parse(json, clock, null) : null;
        return new(client, jwt.Subject, label, grant);
    }

    internal static async Task<ChatGptRegistration> RenewAsync(HttpClient http, ChatGptRegistration account, TimeProvider clock, CancellationToken token) {
        using var response = await http.PostAsync(Accounts + "/oauth/token", new FormUrlEncodedContent(new Dictionary<string, string> {
            ["grant_type"] = Refresh, ["client_id"] = account.ClientId, [Refresh] = account.Grant!.Refresh, ["resource"] = Resource
        }), token);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(token);
        if (!response.IsSuccessStatusCode) {
            if (json.TryGetProperty("error", out var error) && error.ToString() is "invalid_grant" or "invalid_refresh_token"
                or "token_expired" or "refresh_token_expired" or "refresh_token_invalidated" or "refresh_token_reused")
                return account with { Grant = null };
            throw new AssistantRunException(Unavailable);
        }
        return account with { Grant = Parse(json, clock, account.Grant) };
    }

    private static ChatGptGrant Parse(JsonElement json, TimeProvider clock, ChatGptGrant? previous) {
        var access = json.GetProperty("access_token").GetString();
        var refresh = json.GetProperty(Refresh).GetString();
        var scope = json.TryGetProperty("scope", out var scopes) ? scopes.GetString() : previous?.Scope;
        var seconds = json.GetProperty("expires_in").GetInt32();
        if (string.IsNullOrWhiteSpace(access) || string.IsNullOrWhiteSpace(refresh) || string.IsNullOrWhiteSpace(scope) || seconds <= 0)
            throw new AssistantRunException(Reconnect);
        return new(access, refresh, json.TryGetProperty("id_token", out var id) ? id.GetString() : previous?.Identity,
            scope, clock.GetUtcNow().AddSeconds(seconds));
    }

    internal static async Task<bool> RevokeAsync(HttpClient http, ChatGptRegistration account, CancellationToken token) {
        if (account.Grant is null) return true;
        using var response = await http.PostAsync(Accounts + "/oauth/revoke", new FormUrlEncodedContent(new Dictionary<string, string> {
            ["token"] = account.Grant.Refresh, ["token_type_hint"] = Refresh, ["client_id"] = account.ClientId
        }), token);
        return response.IsSuccessStatusCode;
    }

    internal static (string Message, bool Pause, bool Retry) Failure(string? code, int status) => code switch {
        "subscription_sharing_usage_limit_exceeded" => (Limit, true, false),
        "subscription_sharing_user_not_eligible" => ("This account or workspace is not eligible for ChatGPT plan usage.", true, false),
        "subscription_sharing_usage_unavailable" or "subscription_sharing_user_unavailable" => (Unavailable, false, true),
        "subscription_sharing_unsupported_capability" => ("This ChatGPT model does not support this request. Choose another model.", false, false),
        _ when status is 401 or 403 => (Reconnect, true, false),
        _ when status is 429 or >= 500 => (Unavailable, false, true),
        _ => ("ChatGPT could not complete this request. Check the selected model.", false, false)
    };
}
