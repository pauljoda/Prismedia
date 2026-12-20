using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;
using Prismedia.Contracts.Assistant;

namespace Prismedia.Infrastructure.Assistant;

internal sealed record ChatGptAttempt(Guid UserId, Guid SessionId, Guid ProviderId, ChatGptPermissions Permissions,
    Uri Origin, string Callback, string Nonce, string Verifier, string? ClientId, DateTimeOffset Deadline,
    string? Code = null, bool Returned = false);

/// <summary>Short-lived, single-use state. The redirect cannot finish authorization without the original session.</summary>
public sealed class ChatGptSignIns(TimeProvider clock) {
    private readonly Dictionary<string, ChatGptAttempt> pending = new(StringComparer.Ordinal);
    internal static string Random() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    internal void Cancel(Guid userId) {
        lock (pending) {
            foreach (var pair in pending.Where(p => p.Value.UserId == userId).ToArray()) pending.Remove(pair.Key);
        }
    }

    internal string Add(ChatGptAttempt attempt) {
        lock (pending) {
            foreach (var pair in pending.Where(p => p.Value.Deadline <= clock.GetUtcNow() || p.Value.UserId == attempt.UserId).ToArray())
                pending.Remove(pair.Key);
            var key = Random();
            pending.Add(key, attempt);
            return key;
        }
    }

    internal Uri? Receive(string state, string? code, string? clientId, bool denied, int port) {
        lock (pending) {
            if (!pending.TryGetValue(state, out var flow) || flow.Returned || flow.Origin.Port != port ||
                !pending.Remove(state) || flow.Deadline <= clock.GetUtcNow()) return null;
            var issued = clientId ?? flow.ClientId;
            if (issued == ChatGptProtocol.Register || string.IsNullOrWhiteSpace(issued) || issued.Length > 256 ||
                flow.ClientId != null && issued != flow.ClientId || code?.Length > 4096) denied = true;
            var receipt = Add(flow with { Code = denied ? null : code, ClientId = issued, Returned = true });
            return new Uri(flow.Origin, "/settings/assistant#chatgpt=" + receipt);
        }
    }

    internal ChatGptAttempt Take(string receipt, Guid user, Guid session) {
        lock (pending) {
            if (string.IsNullOrEmpty(receipt) || !pending.TryGetValue(receipt, out var flow) || !flow.Returned ||
                flow.UserId != user || flow.SessionId != session || !pending.Remove(receipt) || flow.Deadline <= clock.GetUtcNow())
                throw new Application.Assistant.AssistantRunException("Sign-in expired. Start again from the original Prismedia browser.");
            if (string.IsNullOrWhiteSpace(flow.Code)) throw new Application.Assistant.AssistantRunException("ChatGPT sign-in was declined or incomplete.");
            return flow;
        }
    }
}
