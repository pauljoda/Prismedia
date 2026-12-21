using Prismedia.Contracts.Assistant;

namespace Prismedia.Application.Assistant;

/// <summary>Interactive, owner-scoped administration of personal ChatGPT plans.</summary>
public interface IChatGptConnection {
    /// <summary>Register a fixed local callback on the same listener as Prismedia.</summary>
    const string Callback = "/auth/chatgpt/callback";

    /// <summary>Show saved accounts without contacting OpenAI.</summary>
    Task<IReadOnlyList<ChatGptAccount>> ListAsync(CancellationToken token);
    /// <summary>Start browser authorization from local HTTP or the administrator’s HTTPS origin.</summary>
    Task<ChatGptAuthorization> StartAsync(ChatGptStart request, Uri origin, CancellationToken token);
    /// <summary>Exchange an untrusted browser redirect for a one-use receipt. No token exchange occurs here.</summary>
    Uri? Receive(string state, string? code, string? clientId, bool denied, int port);
    /// <summary>Complete the authorization only from the initiating browser session.</summary>
    Task<ChatGptResult> FinishAsync(ChatGptFinish request, CancellationToken token, Uri? origin = null);
    /// <summary>Change consent and optionally resume after the owner reviewed plan limits.</summary>
    Task<ChatGptResult> UpdateAsync(Guid id, ChatGptPermissions request, bool resume, CancellationToken token);
    /// <summary>Revoke renewable access and disable this provider without rerouting its conversations.</summary>
    Task<ChatGptResult> DisconnectAsync(Guid id, CancellationToken token);
}
