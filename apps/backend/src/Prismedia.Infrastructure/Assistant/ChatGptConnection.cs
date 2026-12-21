using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Personal plan lifecycle. All provider traffic rechecks ownership and consent, including subsequent tool rounds.</summary>
public sealed class ChatGptConnection(PrismediaDbContext db, ICurrentUserContext user, ChatGptVault vault,
    ChatGptSignIns signIns, IHttpClientFactory clients, TimeProvider clock) : IChatGptConnection {
    private const string PermissionNeeded = "Allow plan usage in ChatGPT and sign in again.";
    private HttpClient Client() {
        var client = clients.CreateClient(ChatGptProtocol.Client);
        client.Timeout = TimeSpan.FromSeconds(18);
        return client;
    }

    private void RequireOwner() {
        if (!user.IsAuthenticated || !user.IsAdmin || user.IsSystem || user.UserId == Guid.Empty)
            throw new AssistantRunException("Personal ChatGPT connections require their administrator owner.");
    }

    private IQueryable<AssistantProviderRow> Mine() {
        RequireOwner();
        return db.AssistantProviders.Where(p => p.OwnerUserId == user.UserId && p.Kind == AssistantProviderKind.ChatGpt);
    }

    private async Task<AssistantProviderRow> Owned(Guid id, CancellationToken token) =>
        await Mine().SingleOrDefaultAsync(p => p.Id == id, token) ?? throw new AssistantRunException("ChatGPT connection not found.");

    private async Task Consent(ChatGptPermissions request, CancellationToken token) {
        RequireOwner();
        if (request is not { PersonalRuntime: true } || user.SessionId == Guid.Empty)
            throw new AssistantRunException("Confirm this is your personal, locally controlled installation.");
        if (!request.AllowAutomation && (request.Artwork || request.Frames))
            throw new AssistantRunException("Enable background use before allowing Vision.");
        if (request.AllowAutomation && !await db.AssistantAdmins().AnyAsync(u => u.Id == user.UserId, token))
            throw new AssistantRunException("Only an active administrator can enable background work.");
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ChatGptAccount>> ListAsync(CancellationToken token) {
        var rows = await Mine().AsNoTracking().OrderBy(p => p.CreatedAt).ToArrayAsync(token);
        if (rows.Length == 0) return [];
        using var held = await vault.LockAsync(token);
        return rows.Select(row => {
            var registration = vault.Read(row.Id);
            var connected = row.Enabled && registration?.Grant?.Authorized == true;
            return new ChatGptAccount(row.Id, registration?.Label ?? row.Name, connected, registration?.Paused == true,
                !connected ? (registration?.Grant is null ? ChatGptProtocol.Reconnect : PermissionNeeded) :
                registration!.Paused ? registration.PauseReason ?? ChatGptProtocol.Limit : registration.RetryAfter > clock.GetUtcNow() ? ChatGptProtocol.Unavailable : null);
        }).ToArray();
    }

    /// <inheritdoc />
    public async Task<ChatGptAuthorization> StartAsync(ChatGptStart request, Uri origin, CancellationToken token) {
        await Consent(request.Permissions, token);
        var local = origin.Scheme == Uri.UriSchemeHttp && origin.Host is "localhost" or "127.0.0.1";
        if ((!local && origin.Scheme != Uri.UriSchemeHttps) || origin.UserInfo.Length > 0)
            throw new AssistantRunException("Use HTTPS or open Assistant settings on localhost to connect ChatGPT.");
        using var held = await vault.LockAsync(token);
        var id = request.ProviderId ?? Guid.CreateVersion7();
        var saved = request.ProviderId.HasValue ? vault.Read((await Owned(id, token)).Id) : null;
        if (request.ProviderId.HasValue && saved == null)
            throw new AssistantRunException("The original registration is missing. Restore local storage or add a new ChatGPT account.");
        // The registered redirect is always loopback on the browser's computer. An HTTPS
        // installation never needs to expose an HTTP listener or redirect to a forwarded host.
        var port = local ? origin.Port : System.Security.Cryptography.RandomNumberGenerator.GetInt32(49152, 65536);
        var flow = new ChatGptAttempt(user.UserId, user.SessionId, id, request.Permissions, origin,
            $"http://127.0.0.1:{port}{IChatGptConnection.Callback}", ChatGptSignIns.Random(), ChatGptSignIns.Random(),
            saved?.ClientId, clock.GetUtcNow().AddMinutes(8));
        return new(ChatGptProtocol.Authorization(flow, signIns.Add(flow), vault.Host(), saved?.Grant is { Authorized: false }));
    }

    /// <inheritdoc />
    public Uri? Receive(string state, string? code, string? clientId, bool denied, int port) =>
        signIns.Receive(state, code, clientId, denied, port);

    /// <inheritdoc />
    public async Task<ChatGptResult> FinishAsync(ChatGptFinish request, CancellationToken token, Uri? origin = null) {
        using var held = await vault.LockAsync(token);
        var flow = request switch {
            { Receipt: { } receipt, CallbackUrl: null } => signIns.Take(receipt, user.UserId, user.SessionId),
            { Receipt: null, CallbackUrl: { } address } when origin?.Scheme == Uri.UriSchemeHttps =>
                signIns.TakeReturn(address, origin, user.UserId, user.SessionId),
            _ => throw new AssistantRunException("Return to the sign-in you started in Assistant settings.")
        };
        await Consent(flow.Permissions, token);
        var row = await Mine().SingleOrDefaultAsync(p => p.Id == flow.ProviderId, token);
        using var http = Client();
        var prior = vault.Read(flow.ProviderId);
        if (row is not null && (prior == null || prior.ClientId != flow.ClientId))
            throw new AssistantRunException("The saved account changed. Start sign-in again.");
        var registration = await ChatGptProtocol.ExchangeAsync(http, flow, prior, clock, token);
        if (row == null) {
            var now = clock.GetUtcNow();
            row = new AssistantProviderRow { Id = flow.ProviderId, Name = "ChatGPT · " + flow.ProviderId.ToString("N")[^6..],
                OwnerUserId = user.UserId, Kind = AssistantProviderKind.ChatGpt, CreatedAt = now };
            db.AssistantProviders.Add(row);
        }
        vault.Save(row.Id, registration);
        row.Enabled = registration.Grant?.Authorized == true;
        await Apply(row, flow.Permissions, CancellationToken.None);
        return new(row.Id, row.Enabled ? null : PermissionNeeded);
    }

    /// <inheritdoc />
    public async Task<ChatGptResult> UpdateAsync(Guid id, ChatGptPermissions request, bool resume, CancellationToken token) {
        await Consent(request, token);
        using var held = await vault.LockAsync(token);
        var row = await Owned(id, token);
        if (!row.Enabled || vault.Read(id) is not { Grant.Authorized: true } profile) throw new AssistantRunException(ChatGptProtocol.Reconnect);
        await Apply(row, request, token);
        if (resume) vault.Save(id, profile with { Paused = false, RetryAfter = null });
        return new(id, null);
    }

    private Task Apply(AssistantProviderRow row, ChatGptPermissions consent, CancellationToken token) {
        var categories = new List<AssistantEgressCategory> { AssistantEgressCategory.Metadata };
        if (consent.Attachments) categories.Add(AssistantEgressCategory.Attachments);
        if (consent.Dialogue) categories.Add(AssistantEgressCategory.TranscriptExcerpts);
        if (consent.Artwork) categories.Add(AssistantEgressCategory.Artwork);
        if (consent.Frames) categories.Add(AssistantEgressCategory.Frames);
        row.EgressJson = JsonSerializer.Serialize(categories.Select(c => c.ToCode()));
        row.AllowAutomation = consent.AllowAutomation;
        row.UpdatedAt = clock.GetUtcNow();
        return db.SaveChangesAsync(token);
    }

    /// <inheritdoc />
    public async Task<ChatGptResult> DisconnectAsync(Guid id, CancellationToken token) {
        using var held = await vault.LockAsync(token);
        var row = await Owned(id, token);
        signIns.Cancel(user.UserId);
        row.Enabled = row.AllowAutomation = false;
        row.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(token);
        var revoked = false;
        if (vault.Read(id) is { } profile) {
            using var http = Client();
            try { revoked = await ChatGptProtocol.RevokeAsync(http, profile, CancellationToken.None); }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
            finally { vault.Save(id, profile with { Grant = null, Paused = false, RetryAfter = null }); }
        }
        return new(id, revoked ? null : "Signed out locally. Disconnect Prismedia in ChatGPT settings to finish revoking access.");
    }

    private async Task<string> Access(AssistantProviderConnection provider, AssistantModelRole role, CancellationToken token) {
        using var held = await vault.LockAsync(token);
        var row = await Mine().AsNoTracking().FirstOrDefaultAsync(p => p.Id == provider.Id && p.Enabled, token);
        if (row is null || !provider.Egress.IsSubsetOf(EfAssistantProviderStore.Egress(row)) ||
            await db.DisabledAi().AnyAsync(token) || role != AssistantModelRole.Chat &&
            (!row.AllowAutomation || !await db.AssistantAdmins().AnyAsync(u => u.Id == user.UserId, token)))
            throw new AssistantRunException("ChatGPT access changed. Check the personal connection in Assistant settings.");
        var profile = vault.Read(row.Id);
        if (profile?.Grant?.Authorized != true) throw new AssistantRunException(ChatGptProtocol.Reconnect);
        if (profile.Paused) throw new AssistantRunException(profile.PauseReason ?? ChatGptProtocol.Limit);
        if (profile.RetryAfter > clock.GetUtcNow()) throw new AssistantRunException(ChatGptProtocol.Unavailable);
        if (profile.Grant.Expires <= clock.GetUtcNow().AddMinutes(2)) {
            using var http = Client();
            // Once a rotation begins it must be saved even if the original caller goes away.
            profile = await ChatGptProtocol.RenewAsync(http, profile, clock, CancellationToken.None);
            vault.Save(row.Id, profile);
            if (profile.Grant?.Authorized != true) throw new AssistantRunException(ChatGptProtocol.Reconnect);
        }
        return profile.Grant.Access;
    }

    internal async Task<HttpResponseMessage> SendAsync(AssistantProviderConnection provider, AssistantModelRole role,
        HttpRequestMessage request, CancellationToken token) {
        using var http = Client();
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await Access(provider, role, token));
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.IsSuccessStatusCode) return response;
        using (response) {
            string? code = null;
            try {
                var json = await response.Content.ReadFromJsonAsync<JsonElement>(token);
                if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty("error", out var error)
                    && error.ValueKind == JsonValueKind.Object && error.TryGetProperty("code", out var value)) code = value.ToString();
            } catch (JsonException) { }
            throw await FailureAsync(provider.Id, code, (int)response.StatusCode);
        }
    }

    internal async Task<AssistantRunException> FailureAsync(Guid id, string? code, int status) {
        var failure = ChatGptProtocol.Failure(code, status);
        if (failure.Pause || failure.Retry) {
            using var held = await vault.LockAsync(CancellationToken.None);
            if (vault.Read(id) is { Grant: not null } profile)
                vault.Save(id, profile with { Paused = profile.Paused || failure.Pause,
                    PauseReason = failure.Pause ? failure.Message : profile.PauseReason,
                    RetryAfter = failure.Retry ? clock.GetUtcNow().AddMinutes(2) : null });
        }
        return new(failure.Message);
    }
}
